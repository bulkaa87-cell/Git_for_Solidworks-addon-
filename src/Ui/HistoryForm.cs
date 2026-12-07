// The Version History window: projects, branches, search, and the tree of versions with pictures.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SolidWorksGit
{
    public sealed class HistoryForm : ThemedForm
    {
        GitRepo repo;
        readonly IHistoryHost host;
        List<string> docScope;
        string docName, docRoot;

        readonly ToolStrip bar1 = new ToolStrip(), bar2 = new ToolStrip();
        readonly ToolStripComboBox projectBox = new ToolStripComboBox(), branchBox = new ToolStripComboBox(), scopeBox = new ToolStripComboBox();
        readonly ToolStripDropDownButton projectMenu = new ToolStripDropDownButton("Project"), branchMenu = new ToolStripDropDownButton("Branch");
        readonly ToolStripButton allButton = new ToolStripButton("All branches"), refreshButton = new ToolStripButton("Refresh"),
                                 settingsButton = new ToolStripButton("Settings");
        readonly ToolStripTextBox searchBox = new ToolStripTextBox();
        readonly TimelineView view = new TimelineView();
        readonly StatusStrip strip = new StatusStrip();
        readonly ToolStripStatusLabel statusLabel = new ToolStripStatusLabel();
        readonly ToolStripProgressBar progress = new ToolStripProgressBar();
        readonly ContextMenuStrip cardMenu = new ContextMenuStrip(), rowMenu = new ContextMenuStrip();
        readonly ThumbLoader loader;
        readonly Dictionary<string, Thumb> pictures = new Dictionary<string, Thumb>();
        readonly FormUi ui;
        readonly Timer searchTimer = new Timer { Interval = 350 };

        List<CommitInfo> commits = new List<CommitInfo>();
        List<WorkFile> nowFiles = new List<WorkFile>();
        string headHash, currentBranch;
        string baseStatus = "";
        bool updating;
        Card menuCard;
        Row menuRow;

        /// <summary>True while the window loads pictures (for the tests).</summary>
        public bool PicturesLoading { get { return loader.Done < loader.Total; } }
        /// <summary>The rows on the screen (for the tests).</summary>
        public List<Row> Rows { get { return view.Rows; } }
        public GitRepo Repo { get { return repo; } }
        public IUserUi Ui { get { return ui; } }

        /// <summary>Scrolls the tree to the row (for the tests and the screenshots).</summary>
        public void ScrollToRow(int index)
        {
            if (index >= 0 && index < view.Rows.Count) view.AutoScrollPosition = new Point(0, view.Rows[index].Top);
        }

        public HistoryForm(GitRepo repo, IHistoryHost host, List<string> docScope, string docName)
        {
            this.host = host;
            ui = new FormUi(this);
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.None;
            Text = "Version History";
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            int u = view.ThumbPx;
            Size = new Size(Math.Max(Dpi.S(900), u * 8), Math.Max(Dpi.S(640), u * 6));
            MinimumSize = new Size(Dpi.S(620), Dpi.S(420));
            KeyPreview = true;

            BuildBars();
            BuildMenus();
            progress.Visible = false;
            progress.Size = new Size(Dpi.S(160), Dpi.S(16));
            statusLabel.Spring = true;
            statusLabel.TextAlign = ContentAlignment.MiddleLeft;
            strip.Items.Add(statusLabel);
            strip.Items.Add(progress);

            view.Dock = DockStyle.Fill;
            view.EmptyText = "No versions yet. Click Save Version in SOLIDWORKS to make the first version.";
            view.CardOpen += OpenCard;
            view.CardMenu += (c, p) => { menuCard = c; PrepareCardMenu(c); cardMenu.Show(p); };
            view.RowMenu += (r, p) => { menuRow = r; if (PrepareRowMenu(r)) rowMenu.Show(p); };
            Controls.Add(view);
            Controls.Add(bar2);
            Controls.Add(bar1);
            Controls.Add(strip);

            KeyDown += (s, e) => { if (e.KeyCode == Keys.F5) Reload(); };
            searchTimer.Tick += (s, e) => { searchTimer.Stop(); BuildRows(true); };
            loader = new ThumbLoader(this, PictureReady);
            ShowRepo(repo, docScope, docName, false);
        }

        // ---------------------------------------------------------------- tool bars and menus

        void BuildBars()
        {
            foreach (ToolStrip b in new[] { bar1, bar2 })
            {
                b.GripStyle = ToolStripGripStyle.Hidden;
                b.Padding = new Padding(Dpi.S(6), Dpi.S(3), Dpi.S(6), Dpi.S(3));
                b.Dock = DockStyle.Top;
            }
            projectBox.DropDownStyle = ComboBoxStyle.DropDownList;
            projectBox.AutoSize = false;
            projectBox.Width = Dpi.S(300);
            projectBox.ComboBox.DropDownWidth = Dpi.S(520);
            projectBox.ToolTipText = "The project (a folder with a version history)";
            projectBox.SelectedIndexChanged += (s, e) => { if (!updating) ProjectSelected(); };
            branchBox.DropDownStyle = ComboBoxStyle.DropDownList;
            branchBox.AutoSize = false;
            branchBox.Width = Dpi.S(190);
            branchBox.ToolTipText = "The current branch. Select another branch to switch to it.";
            branchBox.SelectedIndexChanged += (s, e) => { if (!updating) BranchSelected(); };
            settingsButton.Click += (s, e) => OpenSettings();
            bar1.Items.AddRange(new ToolStripItem[]
            {
                new ToolStripLabel("Project:"), projectBox, projectMenu, new ToolStripSeparator(),
                new ToolStripLabel("Branch:"), branchBox, branchMenu, new ToolStripSeparator(), settingsButton,
            });

            scopeBox.DropDownStyle = ComboBoxStyle.DropDownList;
            scopeBox.AutoSize = false;
            scopeBox.Width = Dpi.S(240);
            scopeBox.Items.Add("This document and the files it uses");
            scopeBox.Items.Add("All files in the project");
            scopeBox.SelectedIndexChanged += (s, e) => { if (!updating) Reload(); };
            allButton.CheckOnClick = true;
            allButton.Checked = Settings.Current.AllBranches;
            allButton.ToolTipText = "Show the versions of all branches, not only of the current branch";
            allButton.CheckedChanged += (s, e) =>
            {
                if (updating) return;
                Settings.Current.AllBranches = allButton.Checked;
                Settings.Current.Save();
                Reload();
            };
            searchBox.AutoSize = false;
            searchBox.Width = Dpi.S(220);
            searchBox.ToolTipText = "Find versions by note, file name, branch, milestone, author or version ID";
            searchBox.TextChanged += (s, e) => { searchTimer.Stop(); searchTimer.Start(); };
            refreshButton.Click += (s, e) => Reload();
            refreshButton.ToolTipText = "Read the history again (F5)";
            bar2.Items.AddRange(new ToolStripItem[]
            {
                new ToolStripLabel("Show:"), scopeBox, allButton, new ToolStripSeparator(),
                new ToolStripLabel("Find:"), searchBox, new ToolStripSeparator(), refreshButton,
            });
        }

        void BuildMenus()
        {
            projectMenu.DropDownItems.Add("Add Project Folder...", null, (s, e) => AddProject());
            projectMenu.DropDownItems.Add("Rename in the List...", null, (s, e) => RenameProject());
            projectMenu.DropDownItems.Add("Remove from the List", null, (s, e) => RemoveProject());
            projectMenu.DropDownItems.Add(new ToolStripSeparator());
            projectMenu.DropDownItems.Add("Send to the Server", null, (s, e) => SendToServer());
            projectMenu.DropDownItems.Add("Get from the Server", null, (s, e) => GetFromServer());
            projectMenu.DropDownItems.Add(new ToolStripSeparator());
            projectMenu.DropDownItems.Add("Open the Folder", null, (s, e) => Process.Start("explorer.exe", "\"" + repo.Root + "\""));
            projectMenu.DropDownItems.Add("Project Settings...", null, (s, e) => OpenSettings());

            branchMenu.DropDownOpening += (s, e) => FillBranchMenu();
            branchMenu.DropDownItems.Add("(loading)");

            cardMenu.Items.Add(new ToolStripMenuItem("Open", null, (s, e) => OpenCard(menuCard)) { Name = "open" });
            cardMenu.Items.Add(new ToolStripMenuItem("Compare with the Current File", null, (s, e) => CompareCard(menuCard)) { Name = "compare" });
            cardMenu.Items.Add(new ToolStripMenuItem("Restore This Version...", null, (s, e) => RestoreCard(menuCard)) { Name = "restore" });
            cardMenu.Items.Add(new ToolStripSeparator());
            cardMenu.Items.Add(new ToolStripMenuItem("Save a Copy As...", null, (s, e) => SaveCopy(menuCard)) { Name = "copy" });
            cardMenu.Items.Add(new ToolStripMenuItem("Show in Folder", null, (s, e) => ShowInFolder(menuCard)) { Name = "folder" });
            cardMenu.Items.Add(new ToolStripMenuItem("Save a Version of This File...", null, (s, e) => SaveFromHistory(new List<string> { menuCard.Rel }, menuCard.Name)) { Name = "savefile" });
            cardMenu.Items.Add(new ToolStripSeparator { Name = "sep2" });
            cardMenu.Items.Add(new ToolStripMenuItem("New Branch from This Version...", null, (s, e) => Run(() =>
                BranchActions.NewBranch(this, repo, host, ui, menuCard.Row.Commit.Hash, "version " + menuCard.Row.Commit.Short))) { Name = "branch" });
            cardMenu.Items.Add(new ToolStripMenuItem("Delete This Version...", null, (s, e) => DeleteVersion(menuCard.Row.Commit)) { Name = "delete" });
            ((ToolStripMenuItem)cardMenu.Items["open"]).Font = new Font(cardMenu.Font, FontStyle.Bold);
        }

        void FillBranchMenu()
        {
            branchMenu.DropDownItems.Clear();
            List<BranchInfo> branches;
            try { branches = repo.Branches(); }
            catch (Exception ex) { branchMenu.DropDownItems.Add(ex.Message); return; }
            string current = repo.CurrentBranch();
            var others = branches.Where(b => b.Name != current).ToList();

            branchMenu.DropDownItems.Add("New Branch...", null, (s, e) => Run(() => BranchActions.NewBranch(this, repo, host, ui, null, "the current version")));
            var merge = new ToolStripMenuItem("Merge into '" + (current ?? "HEAD") + "'");
            foreach (BranchInfo b in others)
            {
                string name = b.Name;
                merge.DropDownItems.Add(name, null, (s, e) => Run(() => BranchActions.Merge(this, repo, host, ui, name)));
            }
            merge.Enabled = others.Count > 0 && current != null;
            branchMenu.DropDownItems.Add(merge);
            if (current != null)
                branchMenu.DropDownItems.Add("Rename '" + current + "'...", null, (s, e) => Run(() => BranchActions.Rename(this, repo, ui, current)));
            var delete = new ToolStripMenuItem("Delete");
            HashSet<string> empty;
            try { empty = repo.EmptyBranches(); }
            catch (Exception ex) { Paths.Log("Branch menu: " + ex); empty = new HashSet<string>(); }
            foreach (BranchInfo b in others)
            {
                string name = b.Name;
                delete.DropDownItems.Add(name + (empty.Contains(name) ? "   (empty)" : ""), null, (s, e) => Run(() => BranchActions.Delete(this, repo, ui, name)));
            }
            delete.Enabled = others.Count > 0;
            branchMenu.DropDownItems.Add(delete);
            branchMenu.DropDownItems.Add(new ToolStripSeparator());
            branchMenu.DropDownItems.Add("Manage Branches...", null, (s, e) => ManageBranches());
            branchMenu.DropDownItems.Add("Parts and Assembly from Branches...", null, (s, e) => Run(() =>
                BranchActions.MakePartsAndAssembly(this, repo, host, ui, docScope != null ? docScope.FirstOrDefault(FileKinds.IsPart) : null)));
            if (repo.MergeInProgress())
            {
                branchMenu.DropDownItems.Add(new ToolStripSeparator());
                branchMenu.DropDownItems.Add("Continue Open Merge...", null, (s, e) => Run(() =>
                    BranchActions.ResolveConflicts(this, repo, ui, repo.MergeHeadName() ?? "the other branch", repo.CurrentBranch() ?? "HEAD", repo.Conflicts())));
                branchMenu.DropDownItems.Add("Cancel Open Merge", null, (s, e) => Run(() => { repo.AbortMerge(); return true; }));
            }
            Theme.ApplyStrip(bar1, Theme.Current);
        }

        void PrepareCardMenu(Card c)
        {
            cardMenu.Items["compare"].Visible = !c.Row.IsNow;
            cardMenu.Items["restore"].Visible = !c.Row.IsNow;
            cardMenu.Items["folder"].Visible = c.Row.IsNow;
            cardMenu.Items["savefile"].Visible = c.Row.IsNow && c.Status != ' ';
            cardMenu.Items["sep2"].Visible = !c.Row.IsNow;
            cardMenu.Items["branch"].Visible = !c.Row.IsNow;
            cardMenu.Items["delete"].Visible = !c.Row.IsNow;
            Theme.ApplyStrip(cardMenu, Theme.Current);
        }

        bool PrepareRowMenu(Row r)
        {
            rowMenu.Items.Clear();
            if (r.IsNow)
            {
                var save = new ToolStripMenuItem("Save a Version of All Changed and New Files...", null, (s, e) => SaveFromHistory(null, "all changed and new files"));
                save.Enabled = nowFiles.Any(f => f.State != ' ');
                rowMenu.Items.Add(save);
                rowMenu.Items.Add("Open the Folder", null, (s, e) => Process.Start("explorer.exe", "\"" + repo.Root + "\""));
            }
            else
            {
                CommitInfo c = r.Commit;
                rowMenu.Items.Add("New Branch from This Version...", null, (s, e) => Run(() =>
                    BranchActions.NewBranch(this, repo, host, ui, c.Hash, "version " + c.Short)));
                rowMenu.Items.Add("Add Milestone...", null, (s, e) => Run(() => BranchActions.AddMilestone(this, repo, ui, c)));
                rowMenu.Items.Add("Delete This Version...", null, (s, e) => DeleteVersion(c));
                foreach (RefLabel lab in c.Refs)
                {
                    string name = lab.Name;
                    if (lab.Kind == "branch")
                    {
                        rowMenu.Items.Add(new ToolStripSeparator());
                        rowMenu.Items.Add("Switch to '" + name + "'", null, (s, e) => Run(() => BranchActions.Switch(this, repo, host, ui, name)));
                        rowMenu.Items.Add("Merge '" + name + "' into '" + (currentBranch ?? "HEAD") + "'", null, (s, e) => Run(() => BranchActions.Merge(this, repo, host, ui, name)));
                        if (name != currentBranch)
                            rowMenu.Items.Add("Delete Branch '" + name + "'...", null, (s, e) => Run(() => BranchActions.Delete(this, repo, ui, name)));
                    }
                    else if (lab.Kind == "tag")
                    {
                        rowMenu.Items.Add(new ToolStripSeparator());
                        rowMenu.Items.Add("Delete Milestone '" + name + "'", null, (s, e) => Run(() =>
                        {
                            if (!ui.Ask("Delete milestone '" + name + "'? The version stays.")) return false;
                            repo.DeleteTag(name);
                            return true;
                        }));
                    }
                }
                rowMenu.Items.Add(new ToolStripSeparator());
                rowMenu.Items.Add("Copy the Version ID", null, (s, e) => Clipboard.SetText(c.Hash));
            }
            Theme.ApplyStrip(rowMenu, Theme.Current);
            return true;
        }

        /// <summary>Runs a command that can change the history, then reads the history again.</summary>
        void Run(Func<bool> action)
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                if (action()) Reload();
            }
            catch (Exception ex)
            {
                Paths.Log("History command: " + ex);
                MessageBox.Show(this, ex.Message, Paths.Product, MessageBoxButtons.OK, MessageBoxIcon.Error);
                Reload();
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        // ---------------------------------------------------------------- projects

        /// <summary>Shows another repository or document in the open window.</summary>
        public void ShowRepo(GitRepo repo, List<string> docScope, string docName)
        {
            ShowRepo(repo, docScope, docName, true);
        }

        void ShowRepo(GitRepo repo, List<string> docScope, string docName, bool reload)
        {
            this.repo = repo;
            this.docScope = docScope;
            this.docName = docName;
            docRoot = docScope != null ? repo.Root : null;
            Settings.Current.Touch(repo.Root);
            updating = true;
            scopeBox.Enabled = docScope != null;
            scopeBox.SelectedIndex = docScope != null ? 0 : 1;
            updating = false;
            if (reload) Reload();
        }

        bool DocMode { get { return scopeBox.SelectedIndex == 0 && docScope != null && docRoot == repo.Root; } }

        void FillProjects()
        {
            updating = true;
            projectBox.Items.Clear();
            foreach (ProjectEntry p in Settings.Current.Projects) projectBox.Items.Add(p);
            ProjectEntry cur = Settings.Current.Find(repo.Root);
            if (cur != null) projectBox.SelectedItem = cur;
            updating = false;
        }

        void ProjectSelected()
        {
            var p = projectBox.SelectedItem as ProjectEntry;
            if (p == null || string.Equals(p.Path, repo.Root, StringComparison.OrdinalIgnoreCase)) return;
            string root = Directory.Exists(p.Path) ? GitRepo.FindRoot(p.Path) : null;
            if (root == null)
            {
                if (ui.Ask("The folder of project '" + p.Name + "' has no version history now:\n\n" + p.Path + "\n\nRemove it from the list?"))
                    Settings.Current.Remove(p.Path);
                FillProjects();
                return;
            }
            bool sameAsDocument = docRoot != null && string.Equals(root, docRoot, StringComparison.OrdinalIgnoreCase);
            ShowRepo(new GitRepo(root), sameAsDocument ? docScope : null, sameAsDocument ? docName : null);
        }

        void AddProject()
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Select the project folder. If it has no version history, the add-in makes one.";
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    string root = GitRepo.FindRoot(dlg.SelectedPath);
                    if (root == null)
                    {
                        if (!ui.Ask("This folder has no version history:\n\n" + dlg.SelectedPath + "\n\nMake a version history (a Git repository) in this folder?")) return;
                        root = GitRepo.Init(dlg.SelectedPath).Root;
                    }
                    ShowRepo(new GitRepo(root), null, null);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, Paths.Product, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        void RenameProject()
        {
            ProjectEntry p = Settings.Current.Find(repo.Root);
            using (var f = new TextPrompt("Rename Project", "Name of the project in the list:", p != null ? p.Name : Path.GetFileName(repo.Root), n => null))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                Settings.Current.Rename(repo.Root, f.Value);
                Reload();
            }
        }

        void RemoveProject()
        {
            if (!ui.Ask("Remove project '" + Path.GetFileName(repo.Root) + "' from the list?\n\nThe folder and its version history stay on the disk.")) return;
            Settings.Current.Remove(repo.Root);
            ProjectEntry next = Settings.Current.Projects.FirstOrDefault(p => Directory.Exists(p.Path) && GitRepo.FindRoot(p.Path) != null);
            if (next != null) ShowRepo(new GitRepo(GitRepo.FindRoot(next.Path)), null, null);
            else FillProjects();
        }

        bool networkBusy;

        /// <summary>Runs slow work (the network) on a background thread with a busy progress bar.</summary>
        void RunInBackground(string text, Func<GitResult> work, Action<GitResult> done)
        {
            networkBusy = true;
            statusLabel.Text = text;
            progress.Style = ProgressBarStyle.Marquee;
            progress.Visible = true;
            bar1.Enabled = bar2.Enabled = false;
            System.Threading.Tasks.Task.Run(work).ContinueWith(t =>
            {
                GitResult r = t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion
                    ? t.Result
                    : new GitResult { ExitCode = -1, Out = "", Err = t.Exception != null ? t.Exception.GetBaseException().Message : "cancelled" };
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        networkBusy = false;
                        progress.Style = ProgressBarStyle.Blocks;
                        progress.Visible = false;
                        bar1.Enabled = bar2.Enabled = true;
                        UpdateProgress();
                        done(r);
                    }));
                }
                catch (Exception) { }  // the window is closed
            });
        }

        bool HasServer()
        {
            if (repo.HasRemote("origin")) return true;
            ui.Info("This project has no server. Set the server address in Project Settings first.");
            return false;
        }

        void SendToServer()
        {
            if (!HasServer()) return;
            RunInBackground("Sending all branches and milestones to the server...", () => repo.PushAll("origin"), r =>
            {
                if (r.Ok) statusLabel.Text = "All branches and milestones are on the server now.";
                else ui.Error("Git cannot send the versions to the server.\n\n" + Git.FailText(new[] { "push" }, r));
            });
        }

        void GetFromServer()
        {
            if (!HasServer()) return;
            string branch = repo.CurrentBranch();
            if (branch == null)
            {
                ui.Info("Switch to a branch first.");
                return;
            }
            RunInBackground("Getting the new versions from the server...", () => repo.Fetch("origin"), r =>
            {
                if (!r.Ok)
                {
                    ui.Error("Git cannot get the versions from the server.\n\n" + Git.FailText(new[] { "fetch" }, r));
                    return;
                }
                if (!repo.HasRemoteBranch("origin", branch))
                {
                    ui.Info("The server has no branch '" + branch + "'. Use Send to the Server to put it there.");
                    Reload();
                    return;
                }
                if (repo.CountMissing("origin/" + branch, "HEAD") == 0)
                {
                    Reload();
                    statusLabel.Text = "The project has all versions of the server already.";
                    return;
                }
                Run(() => BranchActions.Merge(this, repo, host, ui, "origin/" + branch, true));
            });
        }

        void OpenSettings()
        {
            using (var f = new SettingsForm(repo))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
            }
            ApplyTheme();
            view.SetPictureSize(Settings.Current.PicturePixels);
            pictures.Clear();
            updating = true;
            allButton.Checked = Settings.Current.AllBranches;
            updating = false;
            Reload();
        }

        // ---------------------------------------------------------------- branches

        void FillBranches()
        {
            updating = true;
            branchBox.Items.Clear();
            foreach (BranchInfo b in repo.Branches()) branchBox.Items.Add(b.Name);
            if (currentBranch != null)
            {
                if (!branchBox.Items.Contains(currentBranch)) branchBox.Items.Add(currentBranch);
                branchBox.SelectedItem = currentBranch;
            }
            else
            {
                branchBox.Items.Add("(no branch)");
                branchBox.SelectedIndex = branchBox.Items.Count - 1;
            }
            updating = false;
        }

        void BranchSelected()
        {
            string target = branchBox.SelectedItem as string;
            if (target == null || target == currentBranch || target == "(no branch)") return;
            // A switch changes the files in the folder: ask first (a mouse wheel can also change the selection).
            if (ui.Ask("Switch to branch '" + target + "'?\n\nThe files in the project folder change to the newest version of '" + target + "'."))
                Run(() => BranchActions.Switch(this, repo, host, ui, target));
            FillBranches();
        }

        void ManageBranches()
        {
            using (var f = new BranchManagerForm(repo, host, ui))
            {
                f.ShowDialog(this);
                if (f.Changed) Reload();
            }
        }

        // ---------------------------------------------------------------- reading the history

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyTheme();
            Reload();
        }

        /// <summary>Puts the window where it was the last time, if that place is on a screen.</summary>
        public bool RestoreSavedBounds()
        {
            string[] v = (Settings.Current.HistoryBounds ?? "").Split(',');
            int x, y, w, h;
            if (v.Length != 4 || !int.TryParse(v[0], out x) || !int.TryParse(v[1], out y) || !int.TryParse(v[2], out w) || !int.TryParse(v[3], out h))
                return false;
            var r = new Rectangle(x, y, Math.Max(MinimumSize.Width, w), Math.Max(MinimumSize.Height, h));
            if (!Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(r.X + 40, r.Y + 10, 200, 40)))) return false;
            StartPosition = FormStartPosition.Manual;
            Bounds = r;
            return true;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (WindowState == FormWindowState.Normal && Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(Bounds)))
            {
                Settings.Current.HistoryBounds = Left + "," + Top + "," + Width + "," + Height;
                Settings.Current.Save();
            }
            base.OnFormClosing(e);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            loader.Stop();
            searchTimer.Dispose();
            foreach (Thumb t in pictures.Values)
            {
                if (t != null && t.Image != null) t.Image.Dispose();
            }
            pictures.Clear();
            base.OnFormClosed(e);
        }

        public void ApplyTheme()
        {
            Palette p = Theme.Current;
            Theme.Apply(this);
            Theme.ApplyStrip(cardMenu, p);
            Theme.ApplyStrip(rowMenu, p);
            view.SetPalette(p);
        }

        public void Reload()
        {
            if (!IsHandleCreated) return;
            Cursor = Cursors.WaitCursor;
            try
            {
                Settings s = Settings.Current;
                IList<string> paths = DocMode ? docScope : null;
                currentBranch = repo.CurrentBranch();
                headHash = repo.HeadHash();
                commits = repo.Log(paths, s.MaxVersions, s.AllBranches);
                nowFiles = repo.WorkingFiles(paths);
                FillProjects();
                FillBranches();
                ProjectEntry pe = s.Find(repo.Root);
                Text = "Version History - " + (pe != null ? pe.Name : Path.GetFileName(repo.Root)) + (DocMode && docName != null ? " - " + docName : "");
                BuildRows(false);
                // A branch can have a new version now (merge, delete, get from the server).
                try { host.UpdateBranchParts(repo, ui); }
                catch (Exception ex) { Paths.Log("Update branch parts: " + ex); }
            }
            catch (Exception ex)
            {
                Paths.Log("Reload: " + ex);
                statusLabel.Text = "Error: " + ex.Message;
                MessageBox.Show(this, ex.Message, Paths.Product, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        static bool Matches(CommitInfo c, string q)
        {
            StringComparison ic = StringComparison.OrdinalIgnoreCase;
            if (c.Subject.IndexOf(q, ic) >= 0 || c.Hash.StartsWith(q, ic) || c.Author.IndexOf(q, ic) >= 0) return true;
            if (c.Refs.Any(r => r.Name.IndexOf(q, ic) >= 0)) return true;
            return c.Files.Any(f => f.Path.IndexOf(q, ic) >= 0);
        }

        void BuildRows(bool keepScroll)
        {
            string q = searchBox.Text.Trim();
            List<CommitInfo> shown = q.Length == 0 ? commits : commits.Where(c => Matches(c, q)).ToList();
            var rows = new List<Row> { NowRow(nowFiles) };
            foreach (CommitInfo c in shown) rows.Add(CommitRow(c));

            var hashes = new List<string> { GraphLayout.NowHash };
            var parents = new List<string[]> { headHash != null ? new[] { headHash } : new string[0] };
            foreach (CommitInfo c in shown)
            {
                hashes.Add(c.Hash);
                parents.Add(c.Parents);
            }
            List<GraphRow> graph;
            int lanes = GraphLayout.Compute(hashes, parents, out graph);
            for (int i = 0; i < rows.Count; i++) rows[i].Graph = graph[i];
            view.SetRows(rows, lanes, keepScroll);

            int branches = commits.SelectMany(c => c.Refs).Count(r => r.Kind == "branch" || r.Kind == "current");
            baseStatus = shown.Count + (shown.Count == 1 ? " version" : " versions") +
                         (q.Length > 0 ? " found" : "") +
                         (Settings.Current.AllBranches ? ", " + Math.Max(1, branches) + (branches == 1 ? " branch" : " branches") : ", branch " + (currentBranch ?? "HEAD")) +
                         ". Double-click a picture to open the file. Right-click for more commands.";

            var todo = new List<Card>();
            foreach (Row r in rows)
            {
                foreach (Card c in r.Cards)
                {
                    Thumb t;
                    if (pictures.TryGetValue(c.Key, out t))
                    {
                        c.Thumb = t;
                        c.NoPicture = t == null;
                    }
                    else todo.Add(c);
                }
            }
            loader.Load(repo, todo, view.ThumbPx > 128 ? 256 : 128, view.ThumbPx);
            UpdateProgress();
        }

        static bool Hidden(string rel)
        {
            return FileKinds.NameOf(rel).StartsWith(".");
        }

        static int CompareRel(string a, string b)
        {
            int ra = FileKinds.Rank(a), rb = FileKinds.Rank(b);
            if (ra != rb) return ra.CompareTo(rb);
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        const int MaxCardsPerRow = 60;

        Row NowRow(List<WorkFile> files)
        {
            var row = new Row { IsNow = true, Title = "Now: the files in the folder" + (currentBranch != null ? " (branch " + currentBranch + ")" : "") };
            var list = files.Where(f => !Hidden(f.Path)).ToList();
            // The changed and the new files first: they are the ones that need a Save Version.
            list.Sort((a, b) => a.State == ' ' && b.State != ' ' ? 1 : a.State != ' ' && b.State == ' ' ? -1 : CompareRel(a.Path, b.Path));
            int changed = list.Count(f => f.State != ' ');
            foreach (WorkFile f in list.Take(MaxCardsPerRow))
            {
                string full = repo.Full(f.Path);
                long ticks = 0;
                try { ticks = File.GetLastWriteTimeUtc(full).Ticks; } catch (Exception) { }
                row.Cards.Add(new Card
                {
                    Row = row, Rel = f.Path, Name = FileKinds.NameOf(f.Path), Status = f.State,
                    FullPath = full, Key = "file:" + full + ":" + ticks,
                });
            }
            if (changed == 0) row.Detail = "All files are the same as in the last version.";
            else if (changed == 1) row.Detail = "1 file is not in a version yet. Click Save Version in SOLIDWORKS to keep it.";
            else row.Detail = changed + " files are not in a version yet. Click Save Version in SOLIDWORKS to keep them.";
            if (list.Count > MaxCardsPerRow) row.Detail += "  (" + (list.Count - MaxCardsPerRow) + " more files are not shown.)";
            return row;
        }

        Row CommitRow(CommitInfo c)
        {
            var row = new Row { Commit = c, Title = c.Subject };
            var files = c.Files.Where(f => !Hidden(f.Path)).ToList();
            files.Sort((a, b) => CompareRel(a.Path, b.Path));
            foreach (FileChange f in files.Take(MaxCardsPerRow))
            {
                row.Cards.Add(new Card
                {
                    Row = row, Rel = f.Path, Name = FileKinds.NameOf(f.Path), Status = f.Status,
                    Change = f, Key = "blob:" + f.ShowSha,
                });
            }
            row.Detail = c.Short + "    " + c.Author + "    " + files.Count + (files.Count == 1 ? " file" : " files");
            if (files.Count > MaxCardsPerRow) row.Detail += " (" + (files.Count - MaxCardsPerRow) + " are not shown)";
            if (c.Parents.Length > 1) row.Detail += "    merge";
            return row;
        }

        void PictureReady(Card card, Thumb t, int generation)
        {
            if (IsDisposed) return;
            if (!pictures.ContainsKey(card.Key)) pictures[card.Key] = t;
            card.Thumb = t;
            card.NoPicture = t == null;
            if (generation == loader.Generation) loader.Done++;
            UpdateProgress();
            view.Invalidate();
        }

        void UpdateProgress()
        {
            if (networkBusy) return;
            bool busy = loader.Done < loader.Total;
            progress.Visible = busy;
            if (busy)
            {
                progress.Maximum = Math.Max(1, loader.Total);
                progress.Value = Math.Min(loader.Done, loader.Total);
                statusLabel.Text = "Loading pictures: " + loader.Done + " of " + loader.Total + ".  " + baseStatus;
            }
            else
            {
                statusLabel.Text = baseStatus;
            }
        }

        // ---------------------------------------------------------------- cards

        void OpenCard(Card c)
        {
            if (c == null) return;
            Cursor = Cursors.WaitCursor;
            try
            {
                if (c.Row.IsNow)
                {
                    host.OpenCurrent(c.FullPath);
                    return;
                }
                if (c.Status != 'D' && OpenBranchFile(c)) return;
                string commit = c.Row.Commit.Hash;
                if (c.Status == 'D')
                {
                    if (c.Row.Commit.Parents.Length == 0) return;
                    commit = c.Row.Commit.Parents[0];
                }
                statusLabel.Text = "Opening " + c.Name + " of version " + commit.Substring(0, 7) + "...";
                host.OpenVersion(repo, commit, c.Rel);
                UpdateProgress();
            }
            catch (Exception ex)
            {
                Paths.Log("Open: " + ex);
                UpdateProgress();
                MessageBox.Show(this, ex.Message, Paths.Product, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = Cursors.Default;
            }
        }

        /// <summary>The newest version of a branch: open the file of the branch, so that changes continue the branch.
        /// The current branch: open the file in the folder. Another branch: ask to switch to it first.
        /// Returns false to open a read-only copy of the version.</summary>
        bool OpenBranchFile(Card c)
        {
            if (c.Row.Commit.Refs.Any(r => r.Kind == "current"))
            {
                host.OpenCurrent(repo.Full(c.Rel));
                return true;
            }
            RefLabel branch = c.Row.Commit.Refs.FirstOrDefault(r => r.Kind == "branch");
            if (branch == null) return false;
            string name = branch.Name;
            DialogResult answer = MessageBox.Show(this,
                "This is the newest version of branch '" + name + "'.\n\n" +
                "Yes: switch to branch '" + name + "' and open " + c.Name + ". Your changes then continue this branch.\n" +
                "No: open a read-only copy of the version.",
                Paths.Product, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (answer == DialogResult.Cancel) return true;
            if (answer == DialogResult.No) return false;
            string full = repo.Full(c.Rel);
            Run(() =>
            {
                if (!BranchActions.Switch(this, repo, host, ui, name)) return false;
                if (File.Exists(full)) host.OpenCurrent(full);
                return true;
            });
            return true;
        }

        /// <summary>Makes a version from the history window: of some files (rels), or of all changed and new files (rels = null).
        /// It takes the files as they are on the disk, for example an exported STEP or PDF file.</summary>
        void SaveFromHistory(List<string> rels, string what)
        {
            using (var f = new TextPrompt("Save a Version", "Note for the version of " + what + " (you can leave it empty). " +
                                          "The version holds the files as they are on the disk: use Save Version in SOLIDWORKS for unsaved changes.",
                                          "", n => null))
            {
                if (f.ShowDialog(this) != DialogResult.OK) return;
                string note = f.Value;
                Run(() =>
                {
                    if (repo.MergeInProgress())
                    {
                        ui.Info("A merge is not finished. In the Branch menu, click Continue Open Merge or Cancel Open Merge.");
                        return false;
                    }
                    string hash;
                    if (rels != null)
                    {
                        SaveResult r = repo.SaveVersion(rels, rels[0], note);
                        hash = r.NoChange ? null : r.Hash;
                    }
                    else hash = repo.SaveEverything(note);
                    if (hash == null)
                    {
                        ui.Info("Nothing changed since the last version. The add-in did not make a new version.");
                        return false;
                    }
                    statusLabel.Text = "Git: version " + hash + " saved.";
                    return true;
                });
            }
        }

        void CompareCard(Card c)
        {
            if (c == null || c.Row.IsNow) return;
            string current = repo.Full(c.Rel);
            string leftTitle = "Version " + c.Row.Commit.Short + " (" + c.Row.Commit.Time.ToString("yyyy-MM-dd HH:mm") + ")\n" + c.Row.Commit.Subject;
            string rightTitle = File.Exists(current) ? "Now: the file in the folder" : "Now: the folder has no such file";
            using (var f = new CompareForm(repo, c.Name, leftTitle, c.Change.ShowSha, rightTitle, File.Exists(current) ? current : null))
                f.ShowDialog(this);
        }

        void RestoreCard(Card c)
        {
            if (c == null || c.Row.IsNow) return;
            string text = "Make version " + c.Row.Commit.Short + " of " + c.Name + " the current file?\n\n" +
                          "Version: " + c.Row.Commit.Time.ToString("yyyy-MM-dd HH:mm") + "  " + c.Row.Commit.Subject + "\n\n" +
                          "First, the add-in saves the current file as a version. Thus you can go back to it.";
            if (c.Status == 'D') text += "\n\nThis version deletes the file. The add-in restores the last version before the delete.";
            if (MessageBox.Show(this, text, Paths.Product, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Run(() => host.RestoreVersion(repo, c.Row.Commit, c.Change, ui));
        }

        /// <summary>Deletes a version from the history. The later versions keep their files.</summary>
        void DeleteVersion(CommitInfo c)
        {
            if (c == null) return;
            string why;
            try { why = repo.CannotDeleteVersion(c.Hash); }
            catch (Exception ex) { why = ex.Message; }
            if (why != null)
            {
                MessageBox.Show(this, why, Paths.Product, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            string files = string.Join("\n", c.Files.Take(8).Select(f => "    " + FileKinds.NameOf(f.Path))) + (c.Files.Count > 8 ? "\n    ..." : "");
            string text = "Delete version " + c.Short + " from the history?\n\n" +
                          c.Time.ToString("yyyy-MM-dd HH:mm") + "  " + c.Subject + "\n" + files + "\n\n" +
                          "The later versions keep their files. The files in the folder do not change. " +
                          "A branch that ends with this version moves to the version before it.";
            RefLabel current = c.Refs.FirstOrDefault(r => r.Kind == "current");
            if (current != null)
                text += "\n\nThis is the newest version of the current branch '" + current.Name + "'. After the delete, " +
                        "the Now row shows the files of this version as NOT SAVED. Save Version can save them again.";
            List<string> empty;
            try { empty = repo.BranchesEmptyAfterDelete(c.Hash); }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, Paths.Product, MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            text += "\n\nYou cannot undo this.";
            if (MessageBox.Show(this, text, Paths.Product, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            Run(() =>
            {
                repo.DeleteVersion(c.Hash);
                var deleted = new List<string>();
                foreach (string b in empty)
                {
                    string q = "Branch '" + b + "' is empty now: another branch has all its versions.\n\n" +
                               "Delete the branch '" + b + "'? No version goes away.";
                    if (MessageBox.Show(this, q, Paths.Product, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) continue;
                    GitResult r = repo.DeleteBranch(b, true);
                    if (!r.Ok) throw new GitException(Git.FailText(new[] { "branch", "-D", b }, r));
                    deleted.Add(b);
                }
                ui.Status("Git: version " + c.Short + " is deleted from the history" +
                          (deleted.Count > 0 ? ", also the branch" + (deleted.Count > 1 ? "es " : " ") + string.Join(", ", deleted) : "") + ".");
                return true;
            });
        }

        void SaveCopy(Card c)
        {
            if (c == null) return;
            string ext = Path.GetExtension(c.Name);
            using (var dlg = new SaveFileDialog())
            {
                dlg.FileName = c.Row.IsNow ? c.Name : FileKinds.VersionName(c.Name, c.Row.Commit.Short);
                dlg.Filter = (ext.Length > 0 ? ext.TrimStart('.').ToUpperInvariant() + " file (*" + ext + ")|*" + ext + "|" : "") + "All files (*.*)|*.*";
                dlg.OverwritePrompt = true;
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    if (c.Row.IsNow)
                    {
                        // SOLIDWORKS keeps an open document file open for writing. Thus share read AND write.
                        using (var src = new FileStream(c.FullPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                        using (var dst = new FileStream(dlg.FileName, FileMode.Create, FileAccess.Write))
                            src.CopyTo(dst);
                    }
                    else File.WriteAllBytes(dlg.FileName, repo.ReadBlob(c.Change.ShowSha));
                    statusLabel.Text = "Saved a copy: " + dlg.FileName;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, Paths.Product, MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        static void ShowInFolder(Card c)
        {
            if (c == null || c.FullPath == null) return;
            Process.Start("explorer.exe", "/select,\"" + c.FullPath + "\"");
        }

        /// <summary>Messages with this window as the owner.</summary>
        sealed class FormUi : IUserUi
        {
            readonly HistoryForm form;
            public FormUi(HistoryForm form) { this.form = form; }
            public bool Ask(string text) { return MessageBox.Show(form, text, Paths.Product, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes; }
            public void Info(string text) { MessageBox.Show(form, text, Paths.Product, MessageBoxButtons.OK, MessageBoxIcon.Information); }
            public void Warn(string text) { MessageBox.Show(form, text, Paths.Product, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            public void Error(string text) { MessageBox.Show(form, text, Paths.Product, MessageBoxButtons.OK, MessageBoxIcon.Error); }
            public void Status(string text) { form.statusLabel.Text = text; }
            public string AskNote(string fileName) { return ""; }
            public string AskText(string title, string text, string initial, Func<string, string> check)
            {
                using (var f = new TextPrompt(title, text, initial, check))
                    return f.ShowDialog(form) == DialogResult.OK ? f.Value : null;
            }
        }
    }
}
