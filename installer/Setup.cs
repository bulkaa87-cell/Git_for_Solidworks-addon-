// Git for SOLIDWORKS installer: one exe with the add-in files inside (the resource payload.zip).
//
//   Setup.exe                         the install window (Windows asks for administrator rights)
//   Setup.exe /S [/D=<folder>]        install without a window
//   Setup.exe /uninstall [/S]         remove the add-in (the installer copies itself as Uninstall.exe)
//   /nostartup                        do not load the add-in when SOLIDWORKS starts
//   /test                             test mode: no administrator rights; all registry keys go below
//                                     HKCU\Software\SolidWorksGitSetupTest, so the real registration stays as it is
//
// Exit codes: 0 = done, 1 = error, 2 = cancelled, 3 = SOLIDWORKS uses the add-in file.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Git for SOLIDWORKS Setup")]
[assembly: AssemblyProduct("Git for SOLIDWORKS")]
[assembly: AssemblyVersion("1.4.2.0")]
[assembly: AssemblyFileVersion("1.4.2.0")]

namespace SolidWorksGitSetup
{
    static class Product
    {
        public const string Name = "Git for SOLIDWORKS";
        public const string Version = "1.4.2";
        public const string Publisher = "Git for SOLIDWORKS contributors";
        public const string Clsid = "{48FA153D-FB2C-476A-9898-96FD32B377BA}";
        public const string ProgId = "SolidWorksGit.Addin";
        public const string ClassName = "SolidWorksGit.Addin";
        public const string Description = "Save versions of SOLIDWORKS files in Git with one click, with branches and a version tree with pictures.";
        public const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\SolidWorksGit";
        public const string TestRoot = @"Software\SolidWorksGitSetupTest";
        public static string DefaultFolder { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git for SOLIDWORKS"); } }
    }

    sealed class Options
    {
        public bool Silent, Uninstall, Test, Screenshot, Startup = true;
        public string Folder;

        public static Options Parse(string[] args)
        {
            var o = new Options();
            foreach (string a in args)
            {
                string x = a.Trim();
                if (x.Equals("/S", StringComparison.OrdinalIgnoreCase) || x.Equals("/quiet", StringComparison.OrdinalIgnoreCase)) o.Silent = true;
                else if (x.Equals("/uninstall", StringComparison.OrdinalIgnoreCase)) o.Uninstall = true;
                else if (x.Equals("/test", StringComparison.OrdinalIgnoreCase)) o.Test = true;
                else if (x.Equals("/nostartup", StringComparison.OrdinalIgnoreCase)) o.Startup = false;
                else if (x.StartsWith("/D=", StringComparison.OrdinalIgnoreCase)) o.Folder = x.Substring(3).Trim('"');
            }
            return o;
        }
    }

    /// <summary>The registry roots: HKLM and HKCU, or two test keys below HKCU.</summary>
    sealed class Registries : IDisposable
    {
        public readonly RegistryKey Machine, User;
        readonly bool test;

        public Registries(bool test)
        {
            this.test = test;
            if (test)
            {
                RegistryKey cu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
                Machine = cu.CreateSubKey(Product.TestRoot + @"\Machine");
                User = cu.CreateSubKey(Product.TestRoot + @"\User");
            }
            else
            {
                Machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                User = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            }
        }

        public void Dispose()
        {
            Machine.Dispose();
            User.Dispose();
        }

        /// <summary>The install folder from the Apps and Features entry, or null. It only reads: in test mode it must
        /// not make the test keys (the window and the screenshot read this before any install).</summary>
        public static string InstalledFolder(bool test)
        {
            try
            {
                using (RegistryKey baseKey = RegistryKey.OpenBaseKey(test ? RegistryHive.CurrentUser : RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = baseKey.OpenSubKey((test ? Product.TestRoot + @"\Machine\" : "") + Product.UninstallKey))
                    return k != null ? k.GetValue("InstallLocation") as string : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    static class Installer
    {
        static string ClassesClsid { get { return @"SOFTWARE\Classes\CLSID\" + Product.Clsid; } }

        /// <summary>Copies the files and registers the add-in. progress gets (percent, text).</summary>
        public static void Install(Options o, Action<int, string> progress)
        {
            string folder = o.Folder ?? Product.DefaultFolder;
            string dll = Path.Combine(folder, "SolidWorksGit.dll");
            if (File.Exists(dll) && IsLocked(dll))
                throw new SetupException(3, "SOLIDWORKS uses the add-in file now:\n" + dll + "\n\nClose SOLIDWORKS, then try again.");

            progress(2, "Copying the files...");
            Directory.CreateDirectory(folder);
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
            {
                if (s == null) throw new SetupException(1, "The installer has no files inside. Build it with build.ps1.");
                using (var zip = new ZipArchive(s, ZipArchiveMode.Read))
                {
                    long total = Math.Max(1, zip.Entries.Sum(e => e.Length)), done = 0;
                    foreach (ZipArchiveEntry e in zip.Entries)
                    {
                        if (e.FullName.EndsWith("/")) continue;
                        string target = Path.Combine(folder, e.FullName.Replace('/', '\\'));
                        Directory.CreateDirectory(Path.GetDirectoryName(target));
                        using (Stream src = e.Open())
                        using (var dst = new FileStream(target, FileMode.Create, FileAccess.Write))
                            src.CopyTo(dst);
                        done += e.Length;
                        progress(2 + (int)(70 * done / total), "Copying " + e.FullName + "...");
                    }
                }
            }
            string uninstaller = Path.Combine(folder, "Uninstall.exe");
            if (!string.Equals(Application.ExecutablePath, uninstaller, StringComparison.OrdinalIgnoreCase))
                File.Copy(Application.ExecutablePath, uninstaller, true);

            progress(75, "Registering the add-in...");
            using (var reg = new Registries(o.Test))
            {
                RegisterCom(reg.Machine, dll);
                using (RegistryKey k = reg.Machine.CreateSubKey(@"SOFTWARE\SolidWorks\Addins\" + Product.Clsid))
                {
                    k.SetValue(null, o.Startup ? 1 : 0, RegistryValueKind.DWord);
                    k.SetValue("Title", Product.Name);
                    k.SetValue("Description", Product.Description);
                }
                using (RegistryKey k = reg.User.CreateSubKey(@"Software\SolidWorks\AddInsStartup\" + Product.Clsid))
                    k.SetValue(null, o.Startup ? 1 : 0, RegistryValueKind.DWord);

                progress(90, "Adding the add-in to Apps and Features...");
                long kb = new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024;
                using (RegistryKey k = reg.Machine.CreateSubKey(Product.UninstallKey))
                {
                    k.SetValue("DisplayName", Product.Name);
                    k.SetValue("DisplayVersion", Product.Version);
                    k.SetValue("Publisher", Product.Publisher);
                    k.SetValue("InstallLocation", folder);
                    k.SetValue("DisplayIcon", uninstaller + ",0");
                    k.SetValue("UninstallString", "\"" + uninstaller + "\" /uninstall" + (o.Test ? " /test" : ""));
                    k.SetValue("QuietUninstallString", "\"" + uninstaller + "\" /uninstall /S" + (o.Test ? " /test" : ""));
                    k.SetValue("EstimatedSize", (int)kb, RegistryValueKind.DWord);
                    k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                    k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                }
            }
            progress(100, "Done.");
        }

        static void RegisterCom(RegistryKey machine, string dll)
        {
            AssemblyName name = AssemblyName.GetAssemblyName(dll);
            string codeBase = "file:///" + dll.Replace('\\', '/');
            using (RegistryKey k = machine.CreateSubKey(@"SOFTWARE\Classes\" + Product.ProgId)) k.SetValue(null, Product.ProgId);
            using (RegistryKey k = machine.CreateSubKey(@"SOFTWARE\Classes\" + Product.ProgId + @"\CLSID")) k.SetValue(null, Product.Clsid);
            using (RegistryKey k = machine.CreateSubKey(ClassesClsid)) k.SetValue(null, Product.ProgId);
            using (RegistryKey k = machine.CreateSubKey(ClassesClsid + @"\ProgId")) k.SetValue(null, Product.ProgId);
            using (machine.CreateSubKey(ClassesClsid + @"\Implemented Categories\{62C8FE65-4EBB-45E7-B440-6E39B2CDBF29}")) { }
            foreach (string sub in new[] { @"\InprocServer32", @"\InprocServer32\" + name.Version })
            {
                using (RegistryKey k = machine.CreateSubKey(ClassesClsid + sub))
                {
                    if (sub == @"\InprocServer32")
                    {
                        k.SetValue(null, "mscoree.dll");
                        k.SetValue("ThreadingModel", "Both");
                    }
                    k.SetValue("Class", Product.ClassName);
                    k.SetValue("Assembly", name.FullName);
                    k.SetValue("RuntimeVersion", "v4.0.30319");
                    k.SetValue("CodeBase", codeBase);
                }
            }
        }

        /// <summary>Removes the registration and the files. A file that SOLIDWORKS uses goes away at the next restart of Windows.</summary>
        public static bool Uninstall(Options o, Action<int, string> progress)
        {
            string folder = o.Folder ?? Registries.InstalledFolder(o.Test) ?? Path.GetDirectoryName(Application.ExecutablePath);
            progress(10, "Removing the registration...");
            using (var reg = new Registries(o.Test))
            {
                DeleteTree(reg.Machine, ClassesClsid);
                DeleteTree(reg.Machine, @"SOFTWARE\Classes\" + Product.ProgId);
                DeleteTree(reg.Machine, @"SOFTWARE\SolidWorks\Addins\" + Product.Clsid);
                DeleteTree(reg.User, @"Software\SolidWorks\AddInsStartup\" + Product.Clsid);
                DeleteTree(reg.Machine, Product.UninstallKey);
            }
            if (o.Test)
            {
                using (RegistryKey cu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64))
                    DeleteTree(cu, Product.TestRoot);
            }
            progress(50, "Removing the files...");
            bool later = false;
            if (Directory.Exists(folder) && File.Exists(Path.Combine(folder, "SolidWorksGit.dll")))
            {
                // Compare full paths: GetFullPath also makes short 8.3 names (ANONYM~1) long.
                string self = Path.GetFullPath(Application.ExecutablePath);
                bool selfInside = string.Equals(Path.GetDirectoryName(self), Path.GetFullPath(folder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
                foreach (string f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                {
                    if (string.Equals(Path.GetFullPath(f), self, StringComparison.OrdinalIgnoreCase)) continue;
                    try { File.Delete(f); }
                    catch (Exception)
                    {
                        MoveFileEx(f, null, 4);  // MOVEFILE_DELAY_UNTIL_REBOOT
                        later = true;
                    }
                }
                foreach (string d in Directory.GetDirectories(folder, "*", SearchOption.AllDirectories).OrderByDescending(x => x.Length))
                {
                    try { Directory.Delete(d); } catch (Exception) { }
                }
                if (selfInside)
                {
                    // The running Uninstall.exe cannot delete itself: a hidden command does it two seconds later.
                    Process.Start(new ProcessStartInfo("cmd.exe", "/c ping 127.0.0.1 -n 3 > nul & del /f /q \"" + self + "\" & rd \"" + folder + "\"")
                    {
                        CreateNoWindow = true,
                        WindowStyle = ProcessWindowStyle.Hidden,
                        UseShellExecute = false,
                    });
                }
                else
                {
                    try { Directory.Delete(folder); } catch (Exception) { }
                }
            }
            progress(100, "Done.");
            return later;
        }

        static void DeleteTree(RegistryKey root, string sub)
        {
            try { root.DeleteSubKeyTree(sub, false); } catch (Exception) { }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileEx(string existing, string newName, int flags);

        public static bool IsLocked(string file)
        {
            try
            {
                using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                return false;
            }
            catch (IOException) { return true; }
            catch (UnauthorizedAccessException) { return false; }
        }

        public static List<string> SolidWorksVersions()
        {
            var list = new List<string>();
            try
            {
                using (RegistryKey lm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey sw = lm.OpenSubKey(@"SOFTWARE\SolidWorks"))
                {
                    if (sw != null)
                        foreach (string n in sw.GetSubKeyNames())
                        {
                            if (!n.StartsWith("SOLIDWORKS 20", StringComparison.OrdinalIgnoreCase)) continue;
                            // Only versions whose program folder exists: an uninstall can leave the key.
                            using (RegistryKey setup = sw.OpenSubKey(n + @"\Setup"))
                            {
                                string folder = setup != null ? setup.GetValue("SolidWorks Folder") as string : null;
                                if (folder != null && File.Exists(Path.Combine(folder, "SLDWORKS.exe"))) list.Add(n);
                            }
                        }
                }
            }
            catch (Exception) { }
            list.Sort();
            return list;
        }

        public static string FindGit()
        {
            foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try
                {
                    string p = Path.Combine(dir.Trim().Trim('"'), "git.exe");
                    if (dir.Trim().Length > 0 && File.Exists(p)) return p;
                }
                catch (ArgumentException) { }
            }
            string known = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Git\cmd\git.exe");
            return File.Exists(known) ? known : null;
        }

        public static bool SolidWorksRuns()
        {
            return Process.GetProcessesByName("SLDWORKS").Length > 0;
        }
    }

    sealed class SetupException : Exception
    {
        public readonly int Code;
        public SetupException(int code, string message) : base(message) { Code = code; }
    }

    /// <summary>The install and uninstall window.</summary>
    sealed class SetupForm : Form
    {
        readonly Options o;
        readonly Panel page = new Panel { Dock = DockStyle.Fill, Padding = new Padding(18) };
        readonly Button next = new Button(), cancel = new Button();
        readonly TextBox folder = new TextBox();
        readonly CheckBox startup = new CheckBox();
        readonly ProgressBar bar = new ProgressBar();
        readonly Label status = new Label();
        public int Result = 2;
        readonly float k;

        int S(float v) { return (int)Math.Round(v * k); }

        public SetupForm(Options o)
        {
            this.o = o;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) k = Math.Max(1f, g.DpiX / 96f);
            Text = Product.Name + " " + Product.Version + (o.Uninstall ? " - Uninstall" : " - Setup") + (o.Test && !o.Screenshot ? " (test mode)" : "");
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(S(560), S(390));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            var header = new Panel { Dock = DockStyle.Top, Height = S(74), BackColor = Color.FromArgb(37, 37, 40) };
            header.Paint += (s, e) => PaintHeader(e.Graphics, header.ClientRectangle);
            var bottom = new Panel { Dock = DockStyle.Bottom, Height = S(52), BackColor = Color.FromArgb(240, 240, 240) };
            next.SetBounds(S(560 - 210), S(12), S(95), S(30));
            cancel.SetBounds(S(560 - 105), S(12), S(90), S(30));
            cancel.Text = "Cancel";
            cancel.Click += (s, e) => Close();
            bottom.Controls.AddRange(new Control[] { next, cancel });
            Controls.Add(page);
            Controls.Add(header);
            Controls.Add(bottom);
            AcceptButton = next;
            CancelButton = cancel;
            if (o.Uninstall) ShowUninstallPage(); else ShowWelcomePage();
        }

        void PaintHeader(Graphics g, Rectangle r)
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            // The fork sign of the add-in: blue line, orange nodes.
            float x = S(22), y = S(14), u = S(1.4f);
            using (var p = new Pen(Color.FromArgb(66, 142, 222), S(3.5f)))
            {
                g.DrawLine(p, x + 10 * u, y + 30 * u, x + 10 * u, y + 6 * u);
                g.DrawBezier(p, x + 10 * u, y + 24 * u, x + 10 * u, y + 15 * u, x + 24 * u, y + 16 * u, x + 24 * u, y + 8 * u);
            }
            foreach (PointF n in new[] { new PointF(10, 6), new PointF(24, 8), new PointF(10, 29) })
                using (var b = new SolidBrush(Color.FromArgb(240, 96, 48))) g.FillEllipse(b, x + (n.X - 4.6f) * u, y + (n.Y - 4.6f) * u, 9.2f * u, 9.2f * u);
            using (var f = new Font("Segoe UI", 15f, FontStyle.Bold))
                TextRenderer.DrawText(g, Product.Name, f, new Point(S(80), S(12)), Color.White);
            TextRenderer.DrawText(g, "Version " + Product.Version + ". Versions, branches and a version tree with pictures for SOLIDWORKS.",
                Font, new Point(S(82), S(44)), Color.FromArgb(200, 200, 200));
        }

        Label AddText(string text, int y, int h, bool bold = false)
        {
            var l = new Label { Text = text, Left = S(18), Top = y, Width = S(524), Height = h, AutoSize = false };
            if (bold) l.Font = new Font(Font, FontStyle.Bold);
            page.Controls.Add(l);
            return l;
        }

        void ShowWelcomePage()
        {
            page.Controls.Clear();
            int y = S(10);
            AddText("This installs the SOLIDWORKS add-in. It adds the Git tab: Save Version, Save Version with Note, " +
                    "Version History, Branches and Git Settings.", y, S(36));
            y += S(42);
            List<string> sw = Installer.SolidWorksVersions();
            AddText("SOLIDWORKS: " + (sw.Count > 0 ? string.Join(", ", sw) : "not found. The add-in needs SOLIDWORKS 2016 or later."), y, S(20));
            y += S(22);
            string git = Installer.FindGit();
            if (git != null)
            {
                AddText("Git: " + git, y, S(20));
            }
            else
            {
                AddText("Git: not found. The add-in needs Git for Windows.", y, S(20)).ForeColor = Color.FromArgb(200, 60, 40);
                var link = new LinkLabel { Text = "Download Git for Windows (git-scm.com)", Left = S(18), Top = y + S(20), AutoSize = true };
                link.LinkClicked += (s, e) => Process.Start("https://git-scm.com/download/win");
                page.Controls.Add(link);
                y += S(20);
            }
            y += S(30);
            AddText("Install folder:", y, S(20));
            y += S(22);
            folder.SetBounds(S(18), y, S(420), S(24));
            folder.Text = o.Folder ?? Registries.InstalledFolder(o.Test) ?? Product.DefaultFolder;
            var browse = new Button { Text = "Browse...", Left = S(446), Top = y - S(1), Width = S(96), Height = S(27) };
            browse.Click += (s, e) =>
            {
                using (var d = new FolderBrowserDialog { SelectedPath = folder.Text })
                    if (d.ShowDialog(this) == DialogResult.OK) folder.Text = Path.Combine(d.SelectedPath, "Git for SOLIDWORKS");
            };
            page.Controls.Add(folder);
            page.Controls.Add(browse);
            y += S(36);
            startup.Text = "Load the add-in when SOLIDWORKS starts";
            startup.Checked = o.Startup;
            startup.SetBounds(S(18), y, S(400), S(24));
            page.Controls.Add(startup);
            y += S(32);
            if (!o.Screenshot && Installer.SolidWorksRuns())
            {
                AddText("SOLIDWORKS is running. Close it before you update the add-in. A new install works after the next start of SOLIDWORKS.", y, S(36))
                    .ForeColor = Color.FromArgb(180, 110, 0);
            }
            next.Text = "Install";
            next.Click -= InstallClick;
            next.Click += InstallClick;
        }

        void InstallClick(object sender, EventArgs e)
        {
            o.Folder = folder.Text.Trim();
            o.Startup = startup.Checked;
            Run(() => { Installer.Install(o, Report); return false; },
                "Git for SOLIDWORKS is installed.\n\nStart (or restart) SOLIDWORKS. Then open a part, an assembly or a drawing: " +
                "the Git tab is in the CommandManager. If the tab is not there, open Tools > Add-Ins and select Git for SOLIDWORKS.\n\n" +
                "To remove the add-in, use Windows Settings > Apps, or run Uninstall.exe in the install folder.");
        }

        void ShowUninstallPage()
        {
            page.Controls.Clear();
            string installed = o.Folder ?? Registries.InstalledFolder(o.Test) ?? Path.GetDirectoryName(Application.ExecutablePath);
            AddText("This removes the Git for SOLIDWORKS add-in from this computer:", S(10), S(20));
            AddText(installed, S(34), S(20), true);
            AddText("Your projects and their version histories (the .git folders) stay on the disk. " +
                    "The pictures and copies of old versions in %LOCALAPPDATA%\\SolidWorksGit also stay; you can delete that folder.", S(64), S(54));
            if (Installer.SolidWorksRuns())
                AddText("SOLIDWORKS is running. Close it first, else Windows removes the add-in file at the next restart.", S(124), S(36))
                    .ForeColor = Color.FromArgb(180, 110, 0);
            next.Text = "Remove";
            next.Click += (s, e) => Run(() => Installer.Uninstall(o, Report),
                "Git for SOLIDWORKS is removed. Restart SOLIDWORKS.");
        }

        void Report(int percent, string text)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => Report(percent, text)));
                return;
            }
            bar.Value = Math.Max(0, Math.Min(100, percent));
            status.Text = text;
        }

        /// <summary>Runs the work on a background thread with a progress bar. The work returns true if a restart of Windows is necessary.</summary>
        void Run(Func<bool> work, string doneText)
        {
            page.Controls.Clear();
            bar.SetBounds(S(18), S(40), S(524), S(22));
            status.SetBounds(S(18), S(70), S(524), S(40));
            page.Controls.Add(bar);
            page.Controls.Add(status);
            next.Enabled = cancel.Enabled = false;
            var t = new Thread(() =>
            {
                string error = null;
                bool reboot = false;
                try { reboot = work(); }
                catch (SetupException ex) { error = ex.Message; Result = ex.Code; }
                catch (Exception ex) { error = ex.Message; Result = 1; }
                BeginInvoke(new Action(() =>
                {
                    page.Controls.Clear();
                    if (error == null)
                    {
                        Result = 0;
                        AddText(doneText + (reboot ? "\n\nSome files are in use. Windows removes them at the next restart." : ""), S(10), S(200));
                    }
                    else
                    {
                        AddText("The setup stopped with an error:", S(10), S(20), true);
                        AddText(error, S(34), S(200));
                    }
                    next.Text = "Close";
                    next.Enabled = true;
                    next.Click += (s, e) => Close();
                    cancel.Visible = false;
                }));
            });
            t.IsBackground = true;
            t.Start();
        }
    }

    static class Program
    {
        static bool IsAdmin()
        {
            using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        [STAThread]
        static int Main(string[] args)
        {
            Options o = Options.Parse(args);
            string shot = args.Where(a => a.StartsWith("/screenshot=", StringComparison.OrdinalIgnoreCase)).Select(a => a.Substring(12).Trim('"')).FirstOrDefault();
            if (shot != null)
            {
                // For the documentation and the tests: draw the window into a PNG file, off the screen.
                o.Test = true;
                o.Screenshot = true;
                Application.EnableVisualStyles();
                using (var f = new SetupForm(o))
                {
                    f.StartPosition = FormStartPosition.Manual;
                    f.Location = new Point(-6000, -6000);
                    f.Show();
                    for (int i = 0; i < 10; i++) { Application.DoEvents(); Thread.Sleep(20); }
                    using (var bmp = new Bitmap(f.Width, f.Height))
                    {
                        f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
                        bmp.Save(shot, System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
                return 0;
            }
            if (!o.Test && !IsAdmin())
            {
                // HKEY_LOCAL_MACHINE and Program Files need administrator rights: start again elevated.
                try
                {
                    var psi = new ProcessStartInfo(Application.ExecutablePath, string.Join(" ", args.Select(a => a.Contains(" ") ? "\"" + a + "\"" : a)))
                    {
                        UseShellExecute = true,
                        Verb = "runas",
                    };
                    Process p = Process.Start(psi);
                    p.WaitForExit();
                    return p.ExitCode;
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    if (!o.Silent) MessageBox.Show("The setup needs administrator rights.", Product.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return 2;
                }
            }
            if (o.Silent)
            {
                try
                {
                    if (o.Uninstall) Installer.Uninstall(o, (p, t) => { });
                    else Installer.Install(o, (p, t) => { });
                    return 0;
                }
                catch (SetupException ex)
                {
                    Console.Error.WriteLine(ex.Message);
                    return ex.Code;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex.Message);
                    return 1;
                }
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var f = new SetupForm(o))
            {
                Application.Run(f);
                return f.Result;
            }
        }
    }
}
