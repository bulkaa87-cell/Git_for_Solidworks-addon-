// Small windows: a text prompt, the merge window with pictures, the branch manager, and the branch actions.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace SolidWorksGit
{
    /// <summary>What the windows ask SOLIDWORKS to do.</summary>
    public interface IHistoryHost
    {
        void OpenCurrent(string fullPath);
        void OpenVersion(GitRepo repo, string commit, string rel);
        bool RestoreVersion(GitRepo repo, CommitInfo commit, FileChange file, IUserUi ui);
        /// <summary>Before git changes the files (switch, merge): close the open documents of the project.
        /// Returns false if the user cancels. reopen gets the documents to open again after the change.</summary>
        bool BeforeFilesChange(GitRepo repo, IUserUi ui, out List<string> reopen);
        void AfterFilesChange(GitRepo repo, List<string> reopen);
        /// <summary>The path of an open document with one of these file names (in any folder), or null.</summary>
        string OpenDocumentNamed(IEnumerable<string> fileNames);
        /// <summary>Makes and saves an assembly with the parts at the origin, fixed. The assembly stays open.
        /// Returns null, or the reason of a failure.</summary>
        string MakeAssembly(string assemblyPath, IList<string> partPaths);
        /// <summary>After a change of the branches: writes the new versions of the parts into the folders of the assemblies from branches.</summary>
        void UpdateBranchParts(GitRepo repo, IUserUi ui);
    }

    static class Dpi
    {
        static float k = -1;
        public static float Scale
        {
            get
            {
                if (k < 0) using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) k = Math.Max(1f, g.DpiX / 96f);
                return k;
            }
        }
        public static int S(float v) { return (int)Math.Round(v * Scale); }
    }

    /// <summary>Asks for one line of text. The check gives an error text or null.</summary>
    public sealed class TextPrompt : ThemedForm
    {
        readonly TextBox box = new TextBox();
        readonly Label error = new Label();
        readonly CheckBox option;
        readonly Func<string, string> check;

        public string Value { get { return box.Text.Trim(); } }
        public bool OptionChecked { get { return option != null && option.Checked; } }

        public TextPrompt(string title, string label, string initial, Func<string, string> check, string optionText = null, bool optionValue = false)
        {
            this.check = check;
            Text = title;
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            int y = Dpi.S(12);
            // The label gets the height of its text (a long text has 3 or more lines).
            int labH = Math.Max(Dpi.S(34), TextRenderer.MeasureText(label, Font, new Size(Dpi.S(436), int.MaxValue), TextFormatFlags.WordBreak).Height + Dpi.S(4));
            var lab = new Label { Text = label, AutoSize = false, Left = Dpi.S(12), Top = y, Width = Dpi.S(436), Height = labH };
            y += labH + Dpi.S(2);
            box.SetBounds(Dpi.S(12), y, Dpi.S(436), Dpi.S(24));
            box.Text = initial ?? "";
            box.MaxLength = 200;
            y += Dpi.S(30);
            error.SetBounds(Dpi.S(12), y, Dpi.S(436), Dpi.S(34));
            error.ForeColor = Color.FromArgb(220, 60, 50);
            error.Tag = "keep";
            Controls.AddRange(new Control[] { lab, box, error });
            y += Dpi.S(34);
            if (optionText != null)
            {
                option = new CheckBox { Text = optionText, Checked = optionValue, AutoSize = true, Left = Dpi.S(12), Top = y };
                Controls.Add(option);
                y += Dpi.S(28);
            }
            var ok = new Button { Text = "OK" };
            ok.SetBounds(Dpi.S(272), y, Dpi.S(84), Dpi.S(28));
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
            cancel.SetBounds(Dpi.S(364), y, Dpi.S(84), Dpi.S(28));
            ok.Click += (s, e) =>
            {
                string err = check != null ? check(Value) : null;
                if (err != null)
                {
                    error.Text = err;
                    box.Focus();
                    return;
                }
                DialogResult = DialogResult.OK;
            };
            Controls.AddRange(new Control[] { ok, cancel });
            AcceptButton = ok;
            CancelButton = cancel;
            ClientSize = new Size(Dpi.S(460), y + Dpi.S(40));
            Shown += (s, e) => { box.Focus(); box.SelectAll(); };
            box.TextChanged += (s, e) => error.Text = "";
        }
    }

    /// <summary>The files that both branches changed, with the picture of each version.
    /// The user selects the version to keep for each file.</summary>
    public sealed class MergeForm : ThemedForm
    {
        readonly List<ConflictInfo> conflicts;
        readonly Dictionary<ConflictInfo, RadioButton> theirsButtons = new Dictionary<ConflictInfo, RadioButton>();
        readonly List<Tuple<PictureBox, string, string>> pictures = new List<Tuple<PictureBox, string, string>>();  // box, blob, file name
        readonly GitRepo repo;
        Thread loader;
        volatile bool closing;

        /// <summary>For each conflict: true = take the file of the other branch.</summary>
        public Dictionary<ConflictInfo, bool> Choices
        {
            get { return conflicts.ToDictionary(c => c, c => theirsButtons[c].Checked); }
        }

        public MergeForm(GitRepo repo, List<ConflictInfo> conflicts, string current, string other)
        {
            this.repo = repo;
            this.conflicts = conflicts;
            Text = "Merge '" + other + "' into '" + current + "'";
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            int pic = Dpi.S(150);
            Size = new Size(Dpi.S(720), Math.Min(Dpi.S(760), Dpi.S(190) + conflicts.Count * (pic + Dpi.S(56))));

            var top = new Label
            {
                Dock = DockStyle.Top,
                Height = Dpi.S(52),
                Padding = new Padding(Dpi.S(10), Dpi.S(8), Dpi.S(10), 0),
                Text = "Both branches changed these files. Git cannot combine two versions of a CAD file. " +
                       "Select the version to keep for each file. Then click Finish Merge.",
            };
            var list = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                Padding = new Padding(Dpi.S(10)),
            };
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = Dpi.S(48), Tag = "panel" };
            var finish = new Button { Text = "Finish Merge", DialogResult = DialogResult.OK };
            var cancel = new Button { Text = "Cancel Merge", DialogResult = DialogResult.Cancel };
            finish.SetBounds(Dpi.S(10), Dpi.S(10), Dpi.S(130), Dpi.S(28));
            cancel.SetBounds(Dpi.S(150), Dpi.S(10), Dpi.S(130), Dpi.S(28));
            bottom.Controls.AddRange(new Control[] { finish, cancel });

            foreach (ConflictInfo c in conflicts)
            {
                var item = new Panel { Width = Dpi.S(660), Height = pic + Dpi.S(50), Margin = new Padding(0, 0, 0, Dpi.S(8)) };
                var name = new Label { Text = c.Path, AutoSize = false, Left = 0, Top = 0, Width = Dpi.S(660), Height = Dpi.S(20), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
                string fileName = FileKinds.NameOf(c.Path);
                MakeSide(item, 0, pic, c.OursSha, fileName, "Keep the version of '" + current + "'", true);
                RadioButton theirs = MakeSide(item, Dpi.S(330), pic, c.TheirsSha, fileName, "Take the version of '" + other + "'", false);
                theirsButtons[c] = theirs;
                item.Controls.Add(name);
                list.Controls.Add(item);
            }
            Controls.Add(list);
            Controls.Add(top);
            Controls.Add(bottom);
            AcceptButton = finish;
            CancelButton = cancel;
        }

        RadioButton MakeSide(Panel item, int x, int pic, string sha, string fileName, string text, bool isChecked)
        {
            var box = new PictureBox
            {
                Left = x, Top = Dpi.S(22), Width = pic, Height = pic,
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.FromArgb(236, 236, 238),
                BorderStyle = BorderStyle.FixedSingle,
            };
            var radio = new RadioButton { Text = sha == null ? text + " (deleted)" : text, AutoSize = true, Left = x, Top = Dpi.S(26) + pic, Checked = isChecked };
            // Each file has its own pair of radio buttons: put each pair in its own container.
            var group = new Panel { Left = x, Top = 0, Width = Dpi.S(320), Height = item.Height, Tag = "keep", BackColor = Color.Transparent };
            box.Left = 0;
            radio.Left = 0;
            group.Controls.Add(box);
            group.Controls.Add(radio);
            item.Controls.Add(group);
            if (sha != null) pictures.Add(Tuple.Create(box, sha, fileName));
            return radio;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            var work = pictures.ToList();
            loader = new Thread(() =>
            {
                foreach (var kv in work)
                {
                    if (closing) return;
                    Thumb t = null;
                    try { t = ThumbCache.ForBlob(repo, kv.Item2, kv.Item3, 256); }
                    catch (Exception ex) { Paths.Log("Merge picture: " + ex.Message); }
                    if (t == null || closing) continue;
                    PictureBox box = kv.Item1;
                    Image img = t.Image;
                    try { BeginInvoke(new Action(() => { if (!box.IsDisposed) box.Image = img; })); }
                    catch (Exception) { return; }
                }
            });
            loader.IsBackground = true;
            loader.SetApartmentState(ApartmentState.STA);
            loader.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            closing = true;
            base.OnFormClosed(e);
        }
    }

    /// <summary>Two large pictures side by side: an old version and the current file (or two versions).</summary>
    public sealed class CompareForm : ThemedForm
    {
        readonly PictureBox left = new PictureBox(), right = new PictureBox();
        volatile bool closing;

        /// <summary>A side is (title, blob sha or null, file path or null, file name).</summary>
        public CompareForm(GitRepo repo, string fileName, string leftTitle, string leftSha, string rightTitle, string rightPath)
        {
            Text = "Compare - " + fileName;
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            int pic = Dpi.S(380);
            ClientSize = new Size(pic * 2 + Dpi.S(36), pic + Dpi.S(70));
            foreach (var side in new[] { Tuple.Create(left, leftTitle, 0), Tuple.Create(right, rightTitle, pic + Dpi.S(24)) })
            {
                var title = new Label { Text = side.Item2, Left = Dpi.S(12) + side.Item3, Top = Dpi.S(10), Width = pic, Height = Dpi.S(36), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
                PictureBox box = side.Item1;
                box.SetBounds(Dpi.S(12) + side.Item3, Dpi.S(50), pic, pic);
                box.SizeMode = PictureBoxSizeMode.Zoom;
                box.BackColor = Color.FromArgb(236, 236, 238);
                box.BorderStyle = BorderStyle.FixedSingle;
                Controls.Add(title);
                Controls.Add(box);
            }
            var t = new Thread(() =>
            {
                Thumb a = null, b = null;
                try { a = leftSha != null ? ThumbCache.ForBlob(repo, leftSha, fileName, 256) : null; } catch (Exception ex) { Paths.Log("Compare: " + ex.Message); }
                try { b = rightPath != null ? ThumbCache.ForFile(rightPath, 256) : null; } catch (Exception ex) { Paths.Log("Compare: " + ex.Message); }
                if (closing) return;
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        if (a != null) left.Image = a.Image;
                        if (b != null) right.Image = b.Image;
                    }));
                }
                catch (Exception) { }
            });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);
            Shown += (s, e) => t.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            closing = true;
            base.OnFormClosed(e);
        }
    }

    /// <summary>The list of branches with the commands for them.</summary>
    public sealed class BranchManagerForm : ThemedForm
    {
        readonly GitRepo repo;
        readonly IHistoryHost host;
        readonly IUserUi ui;
        readonly ListView list = new ListView();
        public bool Changed;

        public BranchManagerForm(GitRepo repo, IHistoryHost host, IUserUi ui)
        {
            this.repo = repo;
            this.host = host;
            this.ui = ui;
            Text = "Branches - " + System.IO.Path.GetFileName(repo.Root);
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            MinimizeBox = false;
            Size = new Size(Dpi.S(720), Dpi.S(420));

            list.View = View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.Columns.Add("Branch", Dpi.S(240));
            list.ShowItemToolTips = true;
            list.Columns.Add("Newest version", Dpi.S(130));
            list.Columns.Add("Note", Dpi.S(230));
            list.Dock = DockStyle.Fill;
            list.OwnerDraw = true;
            list.DrawColumnHeader += (s, e) =>
            {
                Palette p = Theme.Current;
                using (var b = new SolidBrush(p.Panel)) e.Graphics.FillRectangle(b, e.Bounds);
                TextRenderer.DrawText(e.Graphics, e.Header.Text, Font, Rectangle.Inflate(e.Bounds, -Dpi.S(4), 0), p.Text,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left);
            };
            list.DrawItem += (s, e) => { e.DrawDefault = true; };
            list.DrawSubItem += (s, e) => { e.DrawDefault = true; };
            list.DoubleClick += (s, e) => Run(SwitchSelected);

            var side = new FlowLayoutPanel { Dock = DockStyle.Right, Width = Dpi.S(170), FlowDirection = FlowDirection.TopDown, Padding = new Padding(Dpi.S(8)) };
            side.Controls.Add(MakeButton("Switch To", () => Run(SwitchSelected)));
            side.Controls.Add(MakeButton("New Branch...", () => Run(() => BranchActions.NewBranch(this, repo, host, ui, null, "the current version"))));
            side.Controls.Add(MakeButton("Merge into Current...", () => Run(() => { string b = SelectedName(); return b != null && BranchActions.Merge(this, repo, host, ui, b); })));
            side.Controls.Add(MakeButton("Rename...", () => Run(() => { string b = SelectedName(); return b != null && BranchActions.Rename(this, repo, ui, b); })));
            side.Controls.Add(MakeButton("Delete...", () => Run(() => { string b = SelectedName(); return b != null && BranchActions.Delete(this, repo, ui, b); })));
            side.Controls.Add(MakeButton("Parts and Assembly...", () => Run(() => BranchActions.MakePartsAndAssembly(this, repo, host, ui, null))));
            var close = MakeButton("Close", Close);
            close.DialogResult = DialogResult.Cancel;
            side.Controls.Add(close);
            CancelButton = close;

            Controls.Add(list);
            Controls.Add(side);
            Fill();
        }

        Button MakeButton(string text, Action click)
        {
            var b = new Button { Text = text, Width = Dpi.S(150), Height = Dpi.S(30), Margin = new Padding(0, 0, 0, Dpi.S(6)) };
            b.Click += (s, e) => click();
            return b;
        }

        string SelectedName()
        {
            if (list.SelectedItems.Count == 0)
            {
                ui.Info("Select a branch in the list first.");
                return null;
            }
            return (string)list.SelectedItems[0].Tag;
        }

        bool SwitchSelected()
        {
            string b = SelectedName();
            return b != null && BranchActions.Switch(this, repo, host, ui, b);
        }

        void Run(Func<bool> action)
        {
            try
            {
                Cursor = Cursors.WaitCursor;
                if (action()) Changed = true;
            }
            catch (Exception ex)
            {
                Paths.Log("Branches: " + ex);
                MessageBox.Show(this, ex.Message, Paths.Product, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                Cursor = Cursors.Default;
                Fill();
            }
        }

        void Fill()
        {
            list.Items.Clear();
            HashSet<string> empty;
            try { empty = repo.EmptyBranches(); }
            catch (Exception ex) { Paths.Log("Branches: " + ex); empty = new HashSet<string>(); }
            foreach (BranchInfo b in repo.Branches().OrderByDescending(x => x.IsCurrent).ThenByDescending(x => x.Time))
            {
                var item = new ListViewItem((b.IsCurrent ? "● " : "    ") + b.Name + (empty.Contains(b.Name) ? "   (empty)" : "")) { Tag = b.Name };
                if (empty.Contains(b.Name))
                    item.ToolTipText = "Empty branch: another branch has all its versions.";
                item.SubItems.Add(b.Time.ToString("yyyy-MM-dd HH:mm"));
                item.SubItems.Add(b.Subject);
                if (b.IsCurrent) item.Font = new Font(list.Font, FontStyle.Bold);
                list.Items.Add(item);
            }
            list.Columns[2].Width = -2;  // the note column fills the rest of the list
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (list.Columns.Count > 2) list.Columns[2].Width = -2;
        }
    }

    /// <summary>The branch commands. The history window and the Branches window both use them.</summary>
    public static class BranchActions
    {
        /// <summary>Closes the documents of the project and keeps the changed files as a version.</summary>
        static bool Prepare(GitRepo repo, IHistoryHost host, IUserUi ui, string what, out List<string> reopen)
        {
            reopen = null;
            if (repo.MergeInProgress())
            {
                ui.Info("A merge is not finished. In Version History, open the Branch menu and click Continue Open Merge or Cancel Open Merge.");
                return false;
            }
            if (!host.BeforeFilesChange(repo, ui, out reopen)) return false;
            List<string> changed = repo.ChangedTrackedFiles();
            if (changed.Count > 0)
            {
                string branch = repo.CurrentBranch() ?? "HEAD";
                string names = string.Join("\n", changed.Take(10)) + (changed.Count > 10 ? "\n..." : "");
                if (!ui.Ask("These files have changes that are not in a version:\n\n" + names + "\n\n" +
                            "Save them as a version on branch '" + branch + "' before you " + what + "?\n" +
                            "If you click No, nothing changes."))
                {
                    host.AfterFilesChange(repo, reopen);
                    return false;
                }
                repo.SaveAllChanges("Save the changes before: " + what);
            }
            return true;
        }

        public static bool Switch(IWin32Window owner, GitRepo repo, IHistoryHost host, IUserUi ui, string branch)
        {
            if (branch == repo.CurrentBranch()) return false;
            List<string> reopen;
            if (!Prepare(repo, host, ui, "switch to branch '" + branch + "'", out reopen)) return false;
            try
            {
                repo.SwitchBranch(branch);
            }
            finally
            {
                host.AfterFilesChange(repo, reopen);
            }
            ui.Status("Git: the files in the folder are now branch '" + branch + "'.");
            return true;
        }

        public static bool NewBranch(IWin32Window owner, GitRepo repo, IHistoryHost host, IUserUi ui, string startHash, string startText)
        {
            using (var f = new TextPrompt("New Branch", "Name of the new branch. It starts from " + startText + ".",
                                          "", repo.CheckNewBranchName, "Switch to the new branch now", true))
            {
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
                repo.CreateBranch(f.Value, startHash);
                if (f.OptionChecked) Switch(owner, repo, host, ui, f.Value);
                else ui.Status("Git: branch '" + f.Value + "' is made.");
                return true;
            }
        }

        /// <summary>One part file for each branch in a folder, and an assembly with these parts.
        /// Returns false: the project does not change.</summary>
        public static bool MakePartsAndAssembly(IWin32Window owner, GitRepo repo, IHistoryHost host, IUserUi ui, string preferredRel)
        {
            List<string> files = BranchExport.PartFiles(repo);
            if (files.Count == 0)
            {
                ui.Info("The branches of this project have no SOLIDWORKS part.");
                return false;
            }
            using (var f = new PartsAssemblyForm(repo, host, files, preferredRel))
            {
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
                ui.Status("Git: " + f.PartCount + (f.PartCount == 1 ? " part" : " parts") + " and the assembly " +
                          Path.GetFileName(f.AssemblyPath) + " are in " + Path.GetDirectoryName(f.AssemblyPath) + ".");
            }
            return false;
        }

        /// <summary>Merges a branch into the current branch. fromServer = true: the branch is the server copy
        /// of the current branch (Get from the Server), and a fast-forward is allowed.</summary>
        public static bool Merge(IWin32Window owner, GitRepo repo, IHistoryHost host, IUserUi ui, string branch, bool fromServer = false)
        {
            string current = repo.CurrentBranch();
            if (current == null)
            {
                ui.Info("Switch to a branch first.");
                return false;
            }
            if (branch == current)
            {
                ui.Info("Select another branch. A branch cannot merge into itself.");
                return false;
            }
            string question = fromServer
                ? "The server has " + repo.CountMissing(branch, "HEAD") + " new version(s) of '" + current + "'. Get them now?\n\n" +
                  "The files in the project folder change. If you and the server changed the same file, you select the version to keep."
                : "Merge branch '" + branch + "' into '" + current + "'?\n\n" +
                  "The versions of '" + branch + "' come into '" + current + "'. " +
                  "If both branches changed the same file, you select the version to keep.";
            if (!ui.Ask(question)) return false;
            List<string> reopen;
            if (!Prepare(repo, host, ui, fromServer ? "get the versions from the server" : "merge branch '" + branch + "'", out reopen)) return false;
            try
            {
                MergeResult r = repo.Merge(branch, fromServer);
                if (r.UpToDate)
                {
                    ui.Info("'" + current + "' has all versions of '" + branch + "' already. There is nothing to merge.");
                    return false;
                }
                if (r.Conflicts.Count == 0)
                {
                    ui.Status("Git: branch '" + branch + "' is merged into '" + current + "' (version " + r.Hash + ").");
                    return true;
                }
                return ResolveConflicts(owner, repo, ui, branch, current, r.Conflicts);
            }
            finally
            {
                host.AfterFilesChange(repo, reopen);
            }
        }

        public static bool ResolveConflicts(IWin32Window owner, GitRepo repo, IUserUi ui, string branch, string current, List<ConflictInfo> conflicts)
        {
            using (var f = new MergeForm(repo, conflicts, current, branch))
            {
                if (f.ShowDialog(owner) == DialogResult.OK)
                {
                    foreach (var kv in f.Choices) repo.Resolve(kv.Key, kv.Value);
                    string hash = repo.FinishMerge(repo.MergeMessage(branch));
                    ui.Status("Git: branch '" + branch + "' is merged into '" + current + "' (version " + hash + ").");
                    return true;
                }
            }
            repo.AbortMerge();
            ui.Status("Git: the merge is cancelled. The files are the same as before.");
            return false;
        }

        public static bool Rename(IWin32Window owner, GitRepo repo, IUserUi ui, string branch)
        {
            Func<string, string> check = n => n == branch ? null : repo.CheckNewBranchName(n);
            using (var f = new TextPrompt("Rename Branch", "New name for branch '" + branch + "':", branch, check))
            {
                if (f.ShowDialog(owner) != DialogResult.OK || f.Value == branch) return false;
                repo.RenameBranch(branch, f.Value);
                ui.Status("Git: branch '" + branch + "' is now '" + f.Value + "'.");
                return true;
            }
        }

        public static bool Delete(IWin32Window owner, GitRepo repo, IUserUi ui, string branch)
        {
            if (branch == repo.CurrentBranch())
            {
                ui.Info("You cannot delete the current branch. Switch to another branch first.");
                return false;
            }
            if (!ui.Ask("Delete branch '" + branch + "'?")) return false;
            GitResult r = repo.DeleteBranch(branch, false);
            if (!r.Ok)
            {
                if (!ui.Ask("Branch '" + branch + "' has versions that no other branch has. " +
                            "If you delete the branch, you cannot find these versions in Version History again.\n\nDelete it all the same?"))
                    return false;
                r = repo.DeleteBranch(branch, true);
                if (!r.Ok) throw new GitException(Git.FailText(new[] { "branch" }, r));
            }
            ui.Status("Git: branch '" + branch + "' is deleted.");
            return true;
        }

        public static bool AddMilestone(IWin32Window owner, GitRepo repo, IUserUi ui, CommitInfo c)
        {
            using (var f = new TextPrompt("Add Milestone", "A milestone is a name for version " + c.Short + " (for example \"submitted\" or \"v1\"):",
                                          "", repo.CheckNewTagName))
            {
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
                repo.CreateTag(f.Value, c.Hash, null);
                ui.Status("Git: milestone '" + f.Value + "' is on version " + c.Short + ".");
                return true;
            }
        }
    }
}
