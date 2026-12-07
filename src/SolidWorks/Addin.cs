// The SOLIDWORKS add-in: the "Git" tab, the Git menu, and the commands.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SolidWorks.Interop.swpublished;

[assembly: ComVisible(false)]
[assembly: System.Reflection.AssemblyTitle("Git for SOLIDWORKS")]
[assembly: System.Reflection.AssemblyProduct("Git for SOLIDWORKS")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.4.4.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("1.4.4")]

namespace SolidWorksGit
{
    [ComVisible(true)]
    [Guid(Addin.ClassId)]
    [ProgId("SolidWorksGit.Addin")]
    [ClassInterface(ClassInterfaceType.AutoDispatch)]
    public sealed class Addin : ISwAddin
    {
        public const string ClassId = "48FA153D-FB2C-476A-9898-96FD32B377BA";
        const int GroupId = 48153;
        const int IdSave = 1, IdSaveNote = 2, IdHistory = 3, IdBranches = 4, IdSettings = 5;
        const string Title = "Git";

        ISldWorks sw;
        ICommandManager cmdMgr;
        SwUi ui;
        HistoryForm history;
        bool warnedPush;
        int solidWorksYear;
        // A hidden window on the SOLIDWORKS main thread. A call from another thread (for example a macro
        // or a program in another process) goes through it to the main thread, where windows work.
        Control mainThread;

        /// <summary>Returns true if the call is not on the SOLIDWORKS main thread. Then it sends the call there.</summary>
        bool SendToMainThread(Action call)
        {
            if (mainThread == null || !mainThread.InvokeRequired) return false;
            mainThread.BeginInvoke(call);
            return true;
        }

        public bool ConnectToSW(object ThisSW, int Cookie)
        {
            try
            {
                mainThread = new Control();
                IntPtr unused = mainThread.Handle;
                sw = (ISldWorks)ThisSW;
                ui = new SwUi(sw);
                int major;
                if (int.TryParse((sw.RevisionNumber() ?? "").Split('.')[0], out major)) solidWorksYear = major + 1992;
                ReadTheme();
                sw.SetAddinCallbackInfo2(0, this, Cookie);
                cmdMgr = sw.GetCommandManager(Cookie);
                AddCommands();
                return true;
            }
            catch (Exception ex)
            {
                Paths.Log("ConnectToSW: " + ex);
                return false;
            }
        }

        void ReadTheme()
        {
            if (solidWorksYear > 2000) Theme.ReadSolidWorksTheme(solidWorksYear);
        }

        public bool DisconnectFromSW()
        {
            try
            {
                if (history != null && !history.IsDisposed)
                {
                    // Close() sends WM_CLOSE and waits. If the window is on another thread, post it instead.
                    if (history.InvokeRequired) history.BeginInvoke(new Action(history.Close));
                    else history.Close();
                }
                history = null;
                if (cmdMgr != null) cmdMgr.RemoveCommandGroup(GroupId);
            }
            catch (Exception ex)
            {
                Paths.Log("DisconnectFromSW: " + ex);
            }
            if (cmdMgr != null) Marshal.ReleaseComObject(cmdMgr);
            cmdMgr = null;
            if (sw != null) Marshal.ReleaseComObject(sw);
            sw = null;
            if (mainThread != null) mainThread.Dispose();
            mainThread = null;
            GC.Collect();
            GC.WaitForPendingFinalizers();
            return true;
        }

        static string[] IconFiles(string kind)
        {
            string dir = Path.Combine(Path.GetDirectoryName(typeof(Addin).Assembly.Location), "icons");
            var sizes = new[] { 20, 32, 40, 64, 96, 128 };
            string[] files = sizes.Select(s => Path.Combine(dir, kind + "_" + s + ".png")).ToArray();
            return files.All(File.Exists) ? files : null;
        }

        void AddCommands()
        {
            // Always make the group and the tab again. With the saved state of an older version (other buttons),
            // SOLIDWORKS keeps the old buttons and the new ones do not show (seen after an update from 3 to 5 buttons).
            const bool ignorePrevious = true;
            const bool hasRegistryData = false;

            int errors = 0;
            CommandGroup grp = cmdMgr.CreateCommandGroup2(GroupId, Title, "Git version history",
                "Save versions of SOLIDWORKS files in Git", -1, ignorePrevious, ref errors);
            string[] toolbarIcons = IconFiles("toolbar");
            string[] mainIcons = IconFiles("main");
            if (toolbarIcons != null) grp.IconList = toolbarIcons;
            if (mainIcons != null) grp.MainIconList = mainIcons;

            // The CommandManager shows the tool tip text below the button. Thus the tool tip is the short name.
            int both = (int)(swCommandItemType_e.swMenuItem | swCommandItemType_e.swToolbarItem);
            int iSave = grp.AddCommandItem2("Save Version", -1,
                "Save the active document and the files it uses, and make a Git version",
                "Save Version", 0, "OnSave", "EnableWithDocument", IdSave, both);
            int iNote = grp.AddCommandItem2("Save Version with Note", -1,
                "Save the active document and make a Git version with a note",
                "Save Version with Note", 1, "OnSaveNote", "EnableWithDocument", IdSaveNote, both);
            int iHistory = grp.AddCommandItem2("Version History", -1,
                "Show the versions with pictures, the branches and the projects. Double-click a picture to open that version",
                "Version History", 2, "OnHistory", "EnableAlways", IdHistory, both);
            int iBranches = grp.AddCommandItem2("Branches", -1,
                "Make, switch, merge, rename and delete the branches of the project",
                "Branches", 3, "OnBranches", "EnableAlways", IdBranches, both);
            int iSettings = grp.AddCommandItem2("Git Settings", -1,
                "The settings of the add-in and of the project: theme, server, author, pictures",
                "Git Settings", 4, "OnSettings", "EnableAlways", IdSettings, both);
            grp.HasToolbar = true;
            grp.HasMenu = true;
            grp.ShowInDocumentType = (int)(swDocTemplateTypes_e.swDocTemplateTypeNONE | swDocTemplateTypes_e.swDocTemplateTypePART |
                                           swDocTemplateTypes_e.swDocTemplateTypeASSEMBLY | swDocTemplateTypes_e.swDocTemplateTypeDRAWING);
            grp.Activate();

            int[] cmdIds = { grp.get_CommandID(iSave), grp.get_CommandID(iNote), grp.get_CommandID(iHistory),
                             grp.get_CommandID(iBranches), grp.get_CommandID(iSettings) };
            int textBelow = (int)swCommandTabButtonTextDisplay_e.swCommandTabButton_TextBelow;
            int[] styles = cmdIds.Select(x => textBelow).ToArray();
            int[] docTypes = { (int)swDocumentTypes_e.swDocPART, (int)swDocumentTypes_e.swDocASSEMBLY, (int)swDocumentTypes_e.swDocDRAWING };
            foreach (int type in docTypes)
            {
                CommandTab tab = cmdMgr.GetCommandTab(type, Title);
                if (tab != null && (!hasRegistryData || ignorePrevious))
                {
                    cmdMgr.RemoveCommandTab(tab);
                    tab = null;
                }
                if (tab == null)
                {
                    tab = cmdMgr.AddCommandTab(type, Title);
                    CommandTabBox box = tab.AddCommandTabBox();
                    box.AddCommands(cmdIds, styles);
                }
            }
        }

        // ---- Callbacks. SOLIDWORKS calls them by name. ----

        public int EnableWithDocument()
        {
            try { return sw != null && sw.ActiveDoc != null ? 1 : 0; }
            catch (Exception) { return 0; }
        }

        public int EnableAlways()
        {
            return 1;
        }

        public void OnSave()
        {
            if (SendToMainThread(OnSave)) return;
            Save(false);
        }

        public void OnSaveNote()
        {
            if (SendToMainThread(OnSaveNote)) return;
            Save(true);
        }

        bool identityOk;

        /// <summary>Git writes a name and an e-mail address into each version. If git has none on this computer,
        /// the add-in asks for the name one time (no account is necessary). Returns false if the user cancels.</summary>
        bool EnsureIdentity(string dir)
        {
            if (identityOk) return true;
            try
            {
                if (!GitIdentity.IsSet(dir))
                {
                    using (var f = new IdentityForm(GitIdentity.Global("user.name") ?? System.Environment.UserName, GitIdentity.Global("user.email")))
                    {
                        if (f.ShowDialog(ui.Owner) != DialogResult.OK) return false;
                        GitIdentity.SaveGlobal(f.AuthorName, f.AuthorEmail);
                        ui.Status("Git: the versions get the name " + f.AuthorName + " <" + f.AuthorEmail + ">. Change it in Git Settings.");
                    }
                }
                identityOk = true;
            }
            catch (Exception ex)
            {
                // For example, Git is not installed: the command shows its own message.
                Paths.Log("Identity: " + ex.Message);
            }
            return true;
        }

        void Save(bool withNote)
        {
            try
            {
                var active = sw.ActiveDoc as ModelDoc2;
                string activePath = active != null ? active.GetPathName() : null;
                if (!string.IsNullOrEmpty(activePath) && !EnsureIdentity(Path.GetDirectoryName(activePath))) return;
                SaveResult result;
                GitRepo repo = VersionSaver.SaveActive(sw, ui, withNote, out result);
                if (repo == null) return;
                AssemblySync.Run(sw, repo, ui);
                // Also without a new version: Save Version on an old version can make a new branch.
                if (history != null && !history.IsDisposed) history.Reload();
                if (result == null || result.NoChange) return;
                if (Settings.Current.AutoPush && repo.HasRemote("origin")) StartPush(repo);
            }
            catch (Exception ex)
            {
                Fail("Save", ex);
            }
        }

        void Fail(string where, Exception ex)
        {
            Paths.Log(where + ": " + ex);
            ui.Error(ex is GitException ? ex.Message : "The add-in stopped with an error:\n\n" + ex.Message + "\n\nLog: " + Paths.LogFile);
        }

        /// <summary>Sends the new version to the server in the background.
        /// A timer on the SOLIDWORKS thread reads the result.</summary>
        void StartPush(GitRepo repo)
        {
            Task<GitResult> task = Task.Run(() => repo.Push("origin"));
            Timer timer = null;
            timer = new Timer { Interval = 500 };
            timer.Tick += (s, e) =>
            {
                if (!task.IsCompleted) return;
                timer.Stop();
                timer.Dispose();
                GitResult r = task.Status == TaskStatus.RanToCompletion ? task.Result : null;
                if (r != null && r.Ok)
                {
                    ui.Status("Git: the version is also on the server (origin).");
                    return;
                }
                string why = r != null ? Git.FailText(new[] { "push" }, r) : task.Exception.GetBaseException().Message;
                Paths.Log("Push: " + why);
                if (!warnedPush)
                {
                    warnedPush = true;
                    ui.Warn("The version is saved on this computer. But Git cannot send it to the server (origin).\n\n" + why +
                            "\n\nThe add-in does not show this message again until SOLIDWORKS starts again.");
                }
                else
                {
                    ui.Status("Git: the version is saved on this computer, but not on the server. Log: " + Paths.LogFile);
                }
            };
            timer.Start();
        }

        /// <summary>The project of the active document. Without a document: the last project.
        /// scope and docName are set only for a document in a project.</summary>
        GitRepo FindProject(bool askFolder, out List<string> scope, out string docName)
        {
            scope = null;
            docName = null;
            var doc = sw.ActiveDoc as ModelDoc2;
            string path = doc != null ? doc.GetPathName() : null;
            if (!string.IsNullOrEmpty(path) && !Paths.IsInVersionCache(path))
            {
                string root = GitRepo.FindRoot(Path.GetDirectoryName(path));
                if (root == null)
                {
                    // The Settings command (askFolder = false) opens the general settings without a message.
                    if (askFolder) ui.Info(Path.GetFileName(path) + " has no version history yet.\n\nClick Save Version to make the first version.");
                    return null;
                }
                var repo = new GitRepo(root);
                scope = SwDocs.ScopeOf(sw, repo, path);
                docName = Path.GetFileName(path);
                return repo;
            }
            string last = Settings.Current.LastProject;
            if (!string.IsNullOrEmpty(last) && Directory.Exists(last) && GitRepo.FindRoot(last) != null)
                return new GitRepo(GitRepo.FindRoot(last));
            if (!askFolder) return null;
            using (var dlg = new FolderBrowserDialog())
            {
                dlg.Description = "Select the folder with the version history.";
                if (dlg.ShowDialog(ui.Owner) != DialogResult.OK) return null;
                string root = GitRepo.FindRoot(dlg.SelectedPath);
                if (root == null)
                {
                    if (!ui.Ask("This folder has no version history:\n\n" + dlg.SelectedPath + "\n\nMake a version history (a Git repository) in this folder?"))
                        return null;
                    root = GitRepo.Init(dlg.SelectedPath).Root;
                }
                return new GitRepo(root);
            }
        }

        public void OnHistory()
        {
            if (SendToMainThread(OnHistory)) return;
            try
            {
                ReadTheme();
                List<string> scope;
                string docName;
                GitRepo repo = FindProject(true, out scope, out docName);
                if (repo == null) return;
                EnsureIdentity(repo.Root);
                Settings.Current.Touch(repo.Root);
                if (history != null && !history.IsDisposed)
                {
                    history.ShowRepo(repo, scope, docName);
                    if (history.WindowState == FormWindowState.Minimized) history.WindowState = FormWindowState.Normal;
                    history.Activate();
                    return;
                }
                history = new HistoryForm(repo, new SwHistoryHost(sw), scope, docName);
                IWin32Window owner = ui.Owner;
                if (!history.RestoreSavedBounds())
                {
                    System.Drawing.Rectangle frame = owner != null ? WindowRect(owner.Handle) : Screen.PrimaryScreen.WorkingArea;
                    history.Location = new System.Drawing.Point(
                        frame.Left + Math.Max(0, (frame.Width - history.Width) / 2),
                        frame.Top + Math.Max(0, (frame.Height - history.Height) / 2));
                }
                history.Show(owner);
            }
            catch (Exception ex)
            {
                Fail("History", ex);
            }
        }

        public void OnBranches()
        {
            if (SendToMainThread(OnBranches)) return;
            try
            {
                ReadTheme();
                List<string> scope;
                string docName;
                GitRepo repo = FindProject(true, out scope, out docName);
                if (repo == null) return;
                EnsureIdentity(repo.Root);
                using (var f = new BranchManagerForm(repo, new SwHistoryHost(sw), ui))
                {
                    f.ShowDialog(ui.Owner);
                    if (f.Changed && history != null && !history.IsDisposed) history.Reload();
                }
            }
            catch (Exception ex)
            {
                Fail("Branches", ex);
            }
        }

        public void OnSettings()
        {
            if (SendToMainThread(OnSettings)) return;
            try
            {
                ReadTheme();
                List<string> scope;
                string docName;
                GitRepo repo = FindProject(false, out scope, out docName);
                using (var f = new SettingsForm(repo))
                {
                    if (f.ShowDialog(ui.Owner) != DialogResult.OK) return;
                }
                if (history != null && !history.IsDisposed)
                {
                    history.ApplyTheme();
                    history.Reload();
                }
            }
            catch (Exception ex)
            {
                Fail("Settings", ex);
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        static System.Drawing.Rectangle WindowRect(IntPtr hwnd)
        {
            RECT r;
            if (!GetWindowRect(hwnd, out r)) return Screen.PrimaryScreen.WorkingArea;
            return System.Drawing.Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
        }
    }

    /// <summary>A window handle as an owner for message boxes and windows.</summary>
    sealed class WindowHandle : IWin32Window
    {
        public WindowHandle(IntPtr handle) { Handle = handle; }
        public IntPtr Handle { get; private set; }
    }

    /// <summary>Message boxes over the SOLIDWORKS window, and text in the status bar.</summary>
    sealed class SwUi : IUserUi
    {
        readonly ISldWorks sw;

        public SwUi(ISldWorks sw) { this.sw = sw; }

        public IWin32Window Owner
        {
            get
            {
                try
                {
                    var frame = sw.Frame() as IFrame;
                    return frame != null ? new WindowHandle(new IntPtr(frame.GetHWndx64())) : null;
                }
                catch (Exception) { return null; }
            }
        }

        public bool Ask(string text)
        {
            return MessageBox.Show(Owner, text, Paths.Product, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }

        public void Info(string text) { MessageBox.Show(Owner, text, Paths.Product, MessageBoxButtons.OK, MessageBoxIcon.Information); }
        public void Warn(string text) { MessageBox.Show(Owner, text, Paths.Product, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        public void Error(string text) { MessageBox.Show(Owner, text, Paths.Product, MessageBoxButtons.OK, MessageBoxIcon.Error); }

        public void Status(string text)
        {
            try
            {
                var frame = sw.Frame() as IFrame;
                if (frame != null) frame.SetStatusBarText(text);
            }
            catch (Exception) { }
        }

        public string AskNote(string fileName)
        {
            using (var f = new NoteForm(fileName))
                return f.ShowDialog(Owner) == DialogResult.OK ? f.Note : null;
        }

        public string AskText(string title, string text, string initial, Func<string, string> check)
        {
            using (var f = new TextPrompt(title, text, initial, check))
                return f.ShowDialog(Owner) == DialogResult.OK ? f.Value : null;
        }
    }

    /// <summary>The windows of the add-in call SOLIDWORKS through this class.</summary>
    sealed class SwHistoryHost : IHistoryHost
    {
        readonly ISldWorks sw;

        public SwHistoryHost(ISldWorks sw) { this.sw = sw; }

        public void OpenCurrent(string fullPath)
        {
            VersionOpener.OpenFile(sw, fullPath, false);
        }

        public void OpenVersion(GitRepo repo, string commit, string rel)
        {
            VersionOpener.OpenVersion(sw, repo, commit, rel);
        }

        public bool RestoreVersion(GitRepo repo, CommitInfo commit, FileChange file, IUserUi ui)
        {
            return VersionOpener.Restore(sw, repo, ui, commit, file);
        }

        public bool BeforeFilesChange(GitRepo repo, IUserUi ui, out List<string> reopen)
        {
            return VersionOpener.CloseProjectDocuments(sw, repo, ui, out reopen);
        }

        public void AfterFilesChange(GitRepo repo, List<string> reopen)
        {
            VersionOpener.ReopenDocuments(sw, reopen);
        }

        public string OpenDocumentNamed(IEnumerable<string> fileNames)
        {
            return VersionOpener.OpenDocumentNamed(sw, fileNames);
        }

        public string MakeAssembly(string assemblyPath, IList<string> partPaths)
        {
            return AssemblyMaker.Make(sw, assemblyPath, partPaths);
        }

        public void UpdateBranchParts(GitRepo repo, IUserUi ui)
        {
            AssemblySync.Run(sw, repo, ui);
        }
    }
}
