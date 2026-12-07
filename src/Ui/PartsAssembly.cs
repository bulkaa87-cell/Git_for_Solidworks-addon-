// "Parts and Assembly from Branches": one part file for each branch in a folder, and an assembly with these parts.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace SolidWorksGit
{
    public static class PartsAssembly
    {
        /// <summary>The default folder: next to the project folder, "&lt;project&gt; - assembly".</summary>
        public static string DefaultFolder(GitRepo repo)
        {
            string parent = Path.GetDirectoryName(repo.Root);
            return Path.Combine(string.IsNullOrEmpty(parent) ? repo.Root : parent, Path.GetFileName(repo.Root) + " - assembly");
        }

        /// <summary>Writes the part file of each branch into the folder and makes the assembly of these parts.
        /// ask gets the question before files are replaced. progress gets (done, total).
        /// Returns null if all is done, "" if the user cancels, else the reason of the stop.</summary>
        public static string Make(GitRepo repo, IHistoryHost host, string rel, IList<BranchPart> plan, string assemblyFileName,
                                  string folder, Func<string, bool> ask, Action<int, int> progress, out string assemblyPath)
        {
            assemblyPath = null;
            if (plan == null || plan.Count == 0) return "Select one or more branches.";
            if (string.IsNullOrWhiteSpace(folder)) return "Type or select a folder.";
            string dir;
            try { dir = Path.GetFullPath(folder.Trim()).TrimEnd('\\'); }
            catch (Exception) { return "The folder name is not correct: " + folder; }
            if (string.Equals(dir, repo.Root, StringComparison.OrdinalIgnoreCase) || repo.Rel(Path.Combine(dir, "x")) != null)
                return "Select a folder outside the project folder. A switch between branches must not change the parts of the assembly.";

            assemblyPath = Path.Combine(dir, assemblyFileName);
            var names = plan.Select(p => p.FileName).Concat(new[] { assemblyFileName }).ToList();
            string open = host.OpenDocumentNamed(names);
            if (open != null)
                return "SOLIDWORKS has a document with the same name open:\n\n" + open + "\n\n" +
                       "SOLIDWORKS cannot open two documents with the same name. Close this document, then try again.";
            var existing = names.Where(n => File.Exists(Path.Combine(dir, n))).ToList();
            if (existing.Count > 0 && !ask("These files are in the folder already:\n\n" + string.Join("\n", existing.Take(12)) +
                                           (existing.Count > 12 ? "\n..." : "") + "\n\nReplace them?"))
                return "";

            int total = plan.Count + 1;
            List<string> parts = BranchExport.WriteParts(repo, rel, plan, dir, n => { if (progress != null) progress(n, total); });
            // A new version of a branch later updates its part file in this folder.
            AssemblyLinks.Record(repo, rel, plan, parts);
            string why = host.MakeAssembly(assemblyPath, parts);
            if (why != null) return why;
            if (progress != null) progress(total, total);
            return null;
        }
    }

    /// <summary>The window of "Parts and Assembly from Branches": the part, the branches, the names and the folder.</summary>
    public sealed class PartsAssemblyForm : ThemedForm
    {
        sealed class Item
        {
            public BranchPart Part;
            public override string ToString() { return Part.Branch + "   →   " + Part.FileName; }
        }

        readonly GitRepo repo;
        readonly IHistoryHost host;
        readonly ComboBox fileBox = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
        readonly CheckedListBox branchList = new CheckedListBox { CheckOnClick = true, IntegralHeight = false };
        readonly TextBox prefixBox = new TextBox();
        readonly TextBox nameBox = new TextBox { Text = "assembly" };
        readonly TextBox folderBox = new TextBox();
        readonly Label assemblyLabel = new Label { Tag = "gray", AutoEllipsis = true };
        readonly ProgressBar bar = new ProgressBar { Visible = false };
        readonly Button make = new Button { Text = "Make" };
        readonly Button cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel };
        List<string> branchesOfFile = new List<string>();

        /// <summary>After OK: the saved assembly.</summary>
        public string AssemblyPath { get; private set; }
        public int PartCount { get; private set; }

        public PartsAssemblyForm(GitRepo repo, IHistoryHost host, List<string> files, string preferredRel)
        {
            this.repo = repo;
            this.host = host;
            Text = "Parts and Assembly from Branches";
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            int x = Dpi.S(12), lw = Dpi.S(118), ix = Dpi.S(136), iw = Dpi.S(392), y = Dpi.S(12);
            Controls.Add(new Label
            {
                Text = "Writes one part file for each branch into a folder, and makes an assembly with these parts. " +
                       "Each part stays at the place it has in its own file. The project and its branches do not change.",
                Left = x, Top = y, Width = Dpi.S(516), Height = Dpi.S(48),
            });
            y += Dpi.S(54);
            y = Row("Part:", fileBox, x, lw, ix, iw, y);
            AddLabel("Branches:", x, y, lw);
            branchList.SetBounds(ix, y, iw, Dpi.S(150));
            Controls.Add(branchList);
            y += Dpi.S(158);
            y = Row("Name prefix:", prefixBox, x, lw, ix, iw, y);
            y = Row("Assembly name:", nameBox, x, lw, ix, iw, y);
            assemblyLabel.SetBounds(ix, y - Dpi.S(6), iw, Dpi.S(20));
            Controls.Add(assemblyLabel);
            y += Dpi.S(18);
            AddLabel("Folder:", x, y, lw);
            folderBox.SetBounds(ix, y, iw - Dpi.S(92), Dpi.S(24));
            folderBox.Text = PartsAssembly.DefaultFolder(repo);
            var browse = new Button { Text = "Browse..." };
            browse.SetBounds(ix + iw - Dpi.S(84), y - Dpi.S(1), Dpi.S(84), Dpi.S(26));
            Controls.Add(folderBox);
            Controls.Add(browse);
            y += Dpi.S(38);
            bar.SetBounds(x, y, Dpi.S(516), Dpi.S(14));
            Controls.Add(bar);
            y += Dpi.S(22);
            make.SetBounds(Dpi.S(352), y, Dpi.S(84), Dpi.S(28));
            cancel.SetBounds(Dpi.S(444), y, Dpi.S(84), Dpi.S(28));
            Controls.Add(make);
            Controls.Add(cancel);
            AcceptButton = make;
            CancelButton = cancel;
            ClientSize = new Size(Dpi.S(540), y + Dpi.S(40));

            fileBox.Items.AddRange(files.Cast<object>().ToArray());
            int pick = preferredRel == null ? -1 : files.FindIndex(f => string.Equals(f, preferredRel, StringComparison.OrdinalIgnoreCase));
            fileBox.SelectedIndex = pick >= 0 ? pick : 0;
            branchesOfFile = BranchExport.BranchesWith(repo, Rel);
            fileBox.SelectedIndexChanged += (s, e) =>
            {
                branchesOfFile = BranchExport.BranchesWith(repo, Rel);
                FillBranches(false);
            };
            prefixBox.TextChanged += (s, e) => FillBranches(true);
            nameBox.TextChanged += (s, e) => ShowAssemblyName();
            browse.Click += (s, e) => Browse();
            make.Click += (s, e) => MakeNow();
            FillBranches(false);
        }

        int Row(string label, Control input, int x, int lw, int ix, int iw, int y)
        {
            AddLabel(label, x, y, lw);
            input.SetBounds(ix, y, iw, Dpi.S(24));
            Controls.Add(input);
            return y + Dpi.S(32);
        }

        void AddLabel(string text, int x, int y, int width)
        {
            Controls.Add(new Label { Text = text, Left = x, Top = y + Dpi.S(3), Width = width, Height = Dpi.S(20) });
        }

        string Rel { get { return fileBox.SelectedItem as string; } }

        /// <summary>Fills the list of the branches that have the part, with the file name of each part.
        /// keepChecks = true keeps the branches that the user unchecked.</summary>
        void FillBranches(bool keepChecks)
        {
            var off = new HashSet<string>(StringComparer.Ordinal);
            if (keepChecks)
            {
                for (int i = 0; i < branchList.Items.Count; i++)
                    if (!branchList.GetItemChecked(i)) off.Add(((Item)branchList.Items[i]).Part.Branch);
            }
            branchList.Items.Clear();
            if (Rel != null)
            {
                foreach (BranchPart p in BranchExport.PlanNames(branchesOfFile, prefixBox.Text.Trim(), Path.GetExtension(Rel)))
                    branchList.Items.Add(new Item { Part = p }, !off.Contains(p.Branch));
            }
            ShowAssemblyName();
        }

        void ShowAssemblyName()
        {
            assemblyLabel.Text = "File: " + BranchExport.AssemblyFileName(prefixBox.Text.Trim(), nameBox.Text);
        }

        void Browse()
        {
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Select the folder for the parts and the assembly.";
                try
                {
                    string start = folderBox.Text.Trim();
                    if (Directory.Exists(start)) dlg.SelectedPath = start;
                    else if (Directory.Exists(Path.GetDirectoryName(start))) dlg.SelectedPath = Path.GetDirectoryName(start);
                }
                catch (Exception) { }
                if (dlg.ShowDialog(this) == DialogResult.OK) folderBox.Text = dlg.SelectedPath;
            }
        }

        void MakeNow()
        {
            var plan = new List<BranchPart>();
            for (int i = 0; i < branchList.Items.Count; i++)
                if (branchList.GetItemChecked(i)) plan.Add(((Item)branchList.Items[i]).Part);
            string assemblyFile = BranchExport.AssemblyFileName(prefixBox.Text.Trim(), nameBox.Text);
            make.Enabled = false;
            cancel.Enabled = false;
            bar.Value = 0;
            bar.Visible = true;
            Cursor = Cursors.WaitCursor;
            string why;
            string path = null;
            try
            {
                why = PartsAssembly.Make(repo, host, Rel, plan, assemblyFile, folderBox.Text,
                    q => MessageBox.Show(this, q, Paths.Product, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes,
                    (done, total) =>
                    {
                        bar.Maximum = total;
                        bar.Value = Math.Min(done, total);
                        bar.Update();
                    },
                    out path);
            }
            catch (Exception ex)
            {
                Paths.Log("Parts and Assembly: " + ex);
                why = ex.Message;
            }
            finally
            {
                Cursor = Cursors.Default;
                make.Enabled = true;
                cancel.Enabled = true;
            }
            if (why == null)
            {
                AssemblyPath = path;
                PartCount = plan.Count;
                DialogResult = DialogResult.OK;
                return;
            }
            bar.Visible = false;
            if (why.Length > 0) MessageBox.Show(this, why, Paths.Product, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
