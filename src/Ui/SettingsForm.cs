// The settings window: the settings of the add-in, and the settings of one project (repository).
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SolidWorksGit
{
    public sealed class SettingsForm : ThemedForm
    {
        readonly GitRepo repo;
        readonly ComboBox theme = new ComboBox(), pictures = new ComboBox();
        readonly NumericUpDown versions = new NumericUpDown();
        readonly CheckBox allBranches = new CheckBox(), askNote = new CheckBox(), includeRefs = new CheckBox(),
                          warnOutside = new CheckBox(), autoPush = new CheckBox();
        readonly TextBox projectName = new TextBox(), authorName = new TextBox(), authorEmail = new TextBox(), remoteUrl = new TextBox();
        readonly Label sizeLabel = new Label(), busyLabel = new Label();
        readonly ProgressBar busy = new ProgressBar();
        Button testButton, cleanButton;

        public SettingsForm(GitRepo repo)
        {
            this.repo = repo;
            Text = "Git for SOLIDWORKS Settings";
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            Settings s = Settings.Current;
            int w = Dpi.S(560);
            var general = new GroupBox { Text = "General", Left = Dpi.S(12), Top = Dpi.S(10), Width = w };
            int y = Dpi.S(24);
            y = Row(general, y, "Color theme:", theme);
            theme.DropDownStyle = ComboBoxStyle.DropDownList;
            theme.Items.AddRange(new object[] { "Auto (follow SOLIDWORKS)", "Light", "Dark" });
            theme.SelectedIndex = s.Theme == "Light" ? 1 : s.Theme == "Dark" ? 2 : 0;
            y = Row(general, y, "Picture size:", pictures);
            pictures.DropDownStyle = ComboBoxStyle.DropDownList;
            pictures.Items.AddRange(new object[] { "Small", "Medium", "Large" });
            pictures.SelectedIndex = s.PictureSize == "Small" ? 0 : s.PictureSize == "Large" ? 2 : 1;
            y = Row(general, y, "Versions to show:", versions);
            versions.Minimum = 20;
            versions.Maximum = 5000;
            versions.Increment = 50;
            versions.Value = Math.Max(20, Math.Min(5000, s.MaxVersions));
            y = Check(general, y, allBranches, "Show the versions of all branches in Version History", s.AllBranches);
            y = Check(general, y, askNote, "Ask for a note at each Save Version", s.AlwaysAskNote);
            y = Check(general, y, includeRefs, "A version also holds the files that the document uses (parts of an assembly)", s.IncludeReferences);
            y = Check(general, y, warnOutside, "Warn when a document uses files outside the project folder", s.WarnOutside);
            y = Check(general, y, autoPush, "Send each new version to the server (the remote \"origin\")", s.AutoPush);
            general.Height = y + Dpi.S(8);
            Controls.Add(general);
            int top = general.Bottom + Dpi.S(10);

            if (repo != null)
            {
                ProjectEntry entry = s.Find(repo.Root);
                var project = new GroupBox { Text = "Project", Left = Dpi.S(12), Top = top, Width = w };
                y = Dpi.S(24);
                projectName.Text = entry != null ? entry.Name : Path.GetFileName(repo.Root);
                y = Row(project, y, "Name in the list:", projectName);
                var folder = new LinkLabel { Text = repo.Root, AutoSize = false, AutoEllipsis = true, Left = Dpi.S(150), Top = y + Dpi.S(3), Width = w - Dpi.S(165), Height = Dpi.S(20) };
                folder.LinkClicked += (o, e) => Process.Start("explorer.exe", "\"" + repo.Root + "\"");
                project.Controls.Add(new Label { Text = "Folder:", Left = Dpi.S(12), Top = y + Dpi.S(3), Width = Dpi.S(135) });
                project.Controls.Add(folder);
                y += Dpi.S(30);
                authorName.Text = repo.GetLocalConfig("user.name") ?? "";
                y = Row(project, y, "Author name:", authorName);
                y = Hint(project, y, "Empty = the Git default: " + (Global("user.name") ?? "(not set)"));
                authorEmail.Text = repo.GetLocalConfig("user.email") ?? "";
                y = Row(project, y, "Author e-mail:", authorEmail);
                y = Hint(project, y, "Empty = the Git default: " + (Global("user.email") ?? "(not set)"));
                remoteUrl.Text = repo.RemoteUrl("origin") ?? "";
                remoteUrl.Width = w - Dpi.S(260);
                y = Row(project, y, "Server address:", remoteUrl);
                testButton = new Button { Text = "Test", Left = w - Dpi.S(100), Top = y - Dpi.S(31), Width = Dpi.S(85), Height = Dpi.S(26) };
                testButton.Click += (o, e) => TestServer();
                project.Controls.Add(testButton);
                y = Hint(project, y, "For example https://server/user/project.git. Empty = no server.");
                sizeLabel.SetBounds(Dpi.S(150), y + Dpi.S(4), w - Dpi.S(265), Dpi.S(20));
                project.Controls.Add(new Label { Text = "History:", Left = Dpi.S(12), Top = y + Dpi.S(4), Width = Dpi.S(135) });
                project.Controls.Add(sizeLabel);
                cleanButton = new Button { Text = "Clean Up", Left = w - Dpi.S(100), Top = y, Width = Dpi.S(85), Height = Dpi.S(26) };
                cleanButton.Click += (o, e) => CleanUp();
                project.Controls.Add(cleanButton);
                y += Dpi.S(32);
                var ignore = new Button { Text = "Edit the ignore list (.gitignore)", Left = Dpi.S(150), Top = y, Width = Dpi.S(230), Height = Dpi.S(26) };
                ignore.Click += (o, e) => EditIgnore();
                project.Controls.Add(ignore);
                y += Dpi.S(34);
                busy.SetBounds(Dpi.S(12), y, Dpi.S(130), Dpi.S(16));
                busy.Style = ProgressBarStyle.Marquee;
                busy.Visible = false;
                busyLabel.SetBounds(Dpi.S(150), y, w - Dpi.S(165), Dpi.S(34));
                busyLabel.Tag = "gray";
                project.Controls.Add(busy);
                project.Controls.Add(busyLabel);
                y += Dpi.S(36);
                project.Height = y;
                Controls.Add(project);
                top = project.Bottom + Dpi.S(10);
                ShowSize();
            }

            var save = new Button { Text = "Save", Left = Dpi.S(12) + w - Dpi.S(190), Top = top, Width = Dpi.S(90), Height = Dpi.S(30) };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, Left = Dpi.S(12) + w - Dpi.S(90), Top = top, Width = Dpi.S(90), Height = Dpi.S(30) };
            save.Click += (o, e) => SaveAll();
            Controls.Add(save);
            Controls.Add(cancel);
            AcceptButton = save;
            CancelButton = cancel;
            ClientSize = new Size(w + Dpi.S(24), top + Dpi.S(44));
        }

        static string Global(string key)
        {
            // Not the current folder of the process: in SOLIDWORKS it can be a folder that does not exist any more.
            GitResult r = Git.Run(Path.GetTempPath(), "config", "--global", "--get", key);
            return r.Ok ? r.Out.Trim() : null;
        }

        static int Row(Control parent, int y, string label, Control input)
        {
            parent.Controls.Add(new Label { Text = label, Left = Dpi.S(12), Top = y + Dpi.S(4), Width = Dpi.S(135) });
            input.Left = Dpi.S(150);
            input.Top = y;
            if (input.Width < Dpi.S(150) || input is ComboBox || input is NumericUpDown) input.Width = input is TextBox ? parent.Width - Dpi.S(165) : Dpi.S(230);
            parent.Controls.Add(input);
            return y + Dpi.S(31);
        }

        static int Hint(Control parent, int y, string text)
        {
            parent.Controls.Add(new Label { Text = text, Tag = "gray", AutoSize = false, AutoEllipsis = true, Left = Dpi.S(150), Top = y - Dpi.S(6), Width = parent.Width - Dpi.S(165), Height = Dpi.S(18) });
            return y + Dpi.S(14);
        }

        static int Check(Control parent, int y, CheckBox box, string text, bool value)
        {
            box.Text = text;
            box.Checked = value;
            box.AutoSize = true;
            box.Left = Dpi.S(12);
            box.Top = y;
            parent.Controls.Add(box);
            return y + Dpi.S(26);
        }

        void ShowSize()
        {
            long bytes = repo.HistorySize();
            int count = repo.CommitCount();
            sizeLabel.Text = (bytes >= 0 ? (bytes / 1048576.0).ToString("0.0") + " MB" : "?") + ", " + count + (count == 1 ? " version" : " versions");
        }

        void Busy(string text)
        {
            busy.Visible = text != null;
            busyLabel.Text = text ?? "";
            testButton.Enabled = cleanButton.Enabled = text == null;
        }

        void TestServer()
        {
            string url = remoteUrl.Text.Trim();
            if (url.Length == 0)
            {
                busyLabel.Text = "Type the server address first.";
                return;
            }
            Busy("Connecting to the server...");
            Task.Run(() =>
            {
                GitResult r = Git.Run(repo.Root, new[] { "ls-remote", "--heads", url }, false, 60000);
                return r;
            }).ContinueWith(t =>
            {
                GitResult r = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
                BeginInvoke(new Action(() =>
                {
                    Busy(null);
                    if (r != null && r.Ok) busyLabel.Text = "The server answers. Address and login are correct.";
                    else busyLabel.Text = "The server does not answer: " + (r != null ? (r.Err.Length > 0 ? r.Err : "exit code " + r.ExitCode) : t.Exception.GetBaseException().Message);
                }));
            });
        }

        void CleanUp()
        {
            long before = repo.HistorySize();
            Busy("Packing the history. This can take some minutes for a large project...");
            Task.Run(() => repo.CleanUp()).ContinueWith(t =>
            {
                GitResult r = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
                BeginInvoke(new Action(() =>
                {
                    Busy(null);
                    long after = repo.HistorySize();
                    busyLabel.Text = r != null && r.Ok
                        ? "Done: " + (before / 1048576.0).ToString("0.0") + " MB before, " + (after / 1048576.0).ToString("0.0") + " MB now."
                        : "Git stopped with an error: " + (r != null ? r.Err : t.Exception.GetBaseException().Message);
                    ShowSize();
                }));
            });
        }

        void EditIgnore()
        {
            string file = Path.Combine(repo.Root, ".gitignore");
            if (!File.Exists(file)) File.WriteAllText(file, GitRepo.GitIgnore);
            Process.Start("notepad.exe", "\"" + file + "\"");
        }

        void SaveAll()
        {
            try
            {
                Settings s = Settings.Current;
                s.Theme = theme.SelectedIndex == 1 ? "Light" : theme.SelectedIndex == 2 ? "Dark" : "Auto";
                s.PictureSize = pictures.SelectedIndex == 0 ? "Small" : pictures.SelectedIndex == 2 ? "Large" : "Medium";
                s.MaxVersions = (int)versions.Value;
                s.AllBranches = allBranches.Checked;
                s.AlwaysAskNote = askNote.Checked;
                s.IncludeReferences = includeRefs.Checked;
                s.WarnOutside = warnOutside.Checked;
                s.AutoPush = autoPush.Checked;
                if (repo != null)
                {
                    s.Touch(repo.Root, false);
                    s.Find(repo.Root).Name = string.IsNullOrWhiteSpace(projectName.Text) ? Path.GetFileName(repo.Root) : projectName.Text.Trim();
                    repo.SetLocalConfig("user.name", authorName.Text);
                    repo.SetLocalConfig("user.email", authorEmail.Text);
                    repo.SetRemoteUrl("origin", remoteUrl.Text);
                }
                s.Save();
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, Paths.Product, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
