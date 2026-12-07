// Makes the demo project for the screenshots in docs/images with the running SOLIDWORKS:
// a camera mount (base plate, post, clamp, assembly) with versions, two branches, a merge and a milestone.
// The documents get windows, so that SOLIDWORKS saves the preview pictures.
// Usage: DocsDemo.exe <images folder> [--force]
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SolidWorksGit;

static class DocsDemo
{
    static ISldWorks sw;
    static string root, partTpl, asmTpl;
    static GitRepo repo;

    sealed class QuietUi : IUserUi
    {
        public bool Ask(string t) { return true; }
        public void Info(string t) { Console.WriteLine("info: " + t); }
        public void Warn(string t) { Console.WriteLine("warn: " + t); }
        public void Error(string t) { Console.WriteLine("error: " + t); }
        public void Status(string t) { }
        public string AskNote(string f) { return ""; }
        public string AskText(string title, string text, string initial, Func<string, string> check) { return initial; }
    }

    sealed class NoHost : IHistoryHost
    {
        public void OpenCurrent(string p) { }
        public void OpenVersion(GitRepo r, string c, string rel) { }
        public bool RestoreVersion(GitRepo r, CommitInfo c, FileChange f, IUserUi ui) { return false; }
        public bool BeforeFilesChange(GitRepo r, IUserUi ui, out List<string> reopen) { reopen = null; return true; }
        public void AfterFilesChange(GitRepo r, List<string> reopen) { }
        public string OpenDocumentNamed(IEnumerable<string> names) { return null; }
        public string MakeAssembly(string assemblyPath, IList<string> parts) { return "The demo makes no assembly."; }
        public void UpdateBranchParts(GitRepo r, IUserUi ui) { }
    }

    [STAThread]
    static int Main(string[] args)
    {
        string images = args[0];
        Directory.CreateDirectory(images);
        string data = Path.Combine(Path.GetTempPath(), "gfs-docs-data-" + DateTime.Now.Ticks);
        System.Environment.SetEnvironmentVariable("SOLIDWORKSGIT_DATA", data);
        // The pictures are public: git must not show the name and e-mail of this computer's user.
        Directory.CreateDirectory(data);
        string emptyConfig = Path.Combine(data, "empty.gitconfig");
        File.WriteAllText(emptyConfig, "");
        System.Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", emptyConfig);
        System.Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");
        sw = (ISldWorks)Marshal.GetActiveObject("SldWorks.Application");
        var dirty = (sw.GetDocuments() as object[] ?? new object[0]).Cast<ModelDoc2>().Where(d => d.GetSaveFlag()).ToList();
        if (dirty.Count > 0 && !args.Contains("--force"))
        {
            Console.WriteLine("SKIP: SOLIDWORKS has documents with unsaved changes.");
            return 100;
        }
        partTpl = sw.GetUserPreferenceStringValue((int)swUserPreferenceStringValue_e.swDefaultTemplatePart);
        asmTpl = sw.GetUserPreferenceStringValue((int)swUserPreferenceStringValue_e.swDefaultTemplateAssembly);
        sw.DocumentVisible(true, (int)swDocumentTypes_e.swDocPART);
        sw.DocumentVisible(true, (int)swDocumentTypes_e.swDocASSEMBLY);

        root = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonDocuments), "Git for SOLIDWORKS demo", "Camera mount");
        if (Directory.Exists(root)) DeleteFolder(root);
        Directory.CreateDirectory(root);
        try
        {
            imagesDir = images;   // the merge window picture is taken during the build, at the real conflict
            Build();
            Screenshots(images);
        }
        finally
        {
            CloseDemoDocs();
        }
        Console.WriteLine("demo: " + root);
        return 0;
    }

    /// <summary>Deletes the contents of the folder. The folder itself stays: SOLIDWORKS can use it as its current folder.</summary>
    static void DeleteFolder(string dir)
    {
        foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
        foreach (string f in Directory.GetFiles(dir)) File.Delete(f);
        foreach (string d in Directory.GetDirectories(dir)) Directory.Delete(d, true);
    }

    static string P(string name) { return Path.Combine(root, name); }

    // The parts grow along -Z: the isometric view of the part template here shows -Z as "up".
    static void Box(ModelDoc2 m, double w, double l, double h, double z0)
    {
        var modeler = (Modeler)sw.GetModeler();
        Body2 body = modeler.CreateBodyFromBox3(new double[] { 0, 0, -z0, 0, 0, -1, w, l, h });
        ((PartDoc)m).CreateFeatureFromBody3(body, false, (int)swCreateFeatureBodyOpts_e.swCreateFeatureBodyCheck);
    }

    static void Cylinder(ModelDoc2 m, double r, double h)
    {
        var modeler = (Modeler)sw.GetModeler();
        var body = (Body2)modeler.CreateBodyFromCyl(new double[] { 0, 0, 0, 0, 0, -1, r, h });
        ((PartDoc)m).CreateFeatureFromBody3(body, false, (int)swCreateFeatureBodyOpts_e.swCreateFeatureBodyCheck);
    }

    static void Save(ModelDoc2 m, string path)
    {
        // A second click on the same standard view flips to the opposite side. A new document can already
        // show the isometric view, so go to the front view first: then the isometric view is always the same.
        m.ShowNamedView2("*Front", 1);
        m.ShowNamedView2("*Isometric", 7);
        m.ViewZoomtofit2();
        m.GraphicsRedraw2();
        if (File.Exists(path)) File.Delete(path);
        int e = 0, w = 0;
        if (!m.Extension.SaveAs3(path, 0, (int)swSaveAsOptions_e.swSaveAsOptions_Silent, null, null, ref e, ref w))
            throw new Exception("SaveAs3 failed: " + path + " error " + e);
        sw.CloseDoc(m.GetTitle());
    }

    static void Base(double thickness)
    {
        var m = (ModelDoc2)sw.NewDocument(partTpl, 0, 0, 0);
        Box(m, 0.12, 0.08, thickness, 0);
        Box(m, 0.03, 0.08, 0.012, thickness);   // a rib across the plate
        Save(m, P("base plate.SLDPRT"));
    }

    static void Post(double height)
    {
        var m = (ModelDoc2)sw.NewDocument(partTpl, 0, 0, 0);
        Cylinder(m, 0.009, height);
        Save(m, P("post.SLDPRT"));
    }

    static void Clamp(double width)
    {
        var m = (ModelDoc2)sw.NewDocument(partTpl, 0, 0, 0);
        Box(m, width, 0.03, 0.006, 0);
        Box(m, 0.006, 0.03, 0.03, 0.006);
        Save(m, P("camera clamp.SLDPRT"));
    }

    static double baseT = 0.008, postH = 0.06;

    static void Assembly()
    {
        var m = (ModelDoc2)sw.NewDocument(asmTpl, 0, 0, 0);
        string[] parts = { P("base plate.SLDPRT"), P("post.SLDPRT"), P("camera clamp.SLDPRT") };
        double[] z = { 0, baseT + 0.012, baseT + 0.012 + postH };
        var t = new List<double>();
        foreach (double zz in z) t.AddRange(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, -zz, 1, 0, 0, 0 });
        ((AssemblyDoc)m).AddComponents3(parts, t.ToArray(), new[] { "", "", "" });
        m.ForceRebuild3(false);
        Save(m, P("camera mount.SLDASM"));
    }

    static readonly string[] All = { "base plate.SLDPRT", "post.SLDPRT", "camera clamp.SLDPRT", "camera mount.SLDASM" };

    static void Version(string main, string note)
    {
        SaveResult r = repo.SaveVersion(All, main, note);
        Console.WriteLine((r.NoChange ? "no change: " : r.Hash + " ") + r.Subject);
    }

    static void Build()
    {
        Git.Must(root, "init", "-q");
        Git.Must(root, "config", "--local", "user.name", "Demo User");
        Git.Must(root, "config", "--local", "user.email", "demo@example.com");
        repo = GitRepo.Init(root);
        Settings.Current.Touch(repo.Root);
        Settings.Current.Rename(repo.Root, "Camera mount");

        Base(baseT); Post(postH); Clamp(0.04); Assembly();
        Version("camera mount.SLDASM", "first layout");
        baseT = 0.012; Base(baseT); Assembly();
        Version("base plate.SLDPRT", "thicker base plate");

        string main = repo.CurrentBranch();
        repo.CreateBranch("tall-post", null);
        repo.SwitchBranch("tall-post");
        postH = 0.09; Post(postH); Assembly();
        Version("post.SLDPRT", "taller post for the big camera");

        repo.SwitchBranch(main);
        postH = 0.06;
        Clamp(0.06); Assembly();
        Version("camera clamp.SLDPRT", "wider clamp");

        MergeResult m = repo.Merge("tall-post");
        if (m.Conflicts.Count > 0)
        {
            mergeConflicts = m.Conflicts;
            MergeShot();
            foreach (ConflictInfo c in m.Conflicts) repo.Resolve(c, false);
            postH = 0.09;
            Assembly();   // the assembly of the merge: the wide clamp on the tall post
            Git.Must(root, "add", "--", "camera mount.SLDASM");
            repo.FinishMerge(repo.MergeMessage("tall-post"));
        }
        repo.CreateTag("review-1", repo.HeadHash(), null);

        repo.CreateBranch("light-base", null);
        repo.SwitchBranch("light-base");
        baseT = 0.005; Base(baseT); Assembly();
        Version("base plate.SLDPRT", "thinner base plate (test)");
        repo.SwitchBranch(main);
        baseT = 0.012;
        Clamp(0.065);   // a change that is not in a version yet
    }

    static List<ConflictInfo> mergeConflicts;
    static string imagesDir;

    static void MergeShot()
    {
        if (imagesDir == null) return;
        Settings.Current.Theme = "Dark";
        using (var f = new MergeForm(repo, mergeConflicts, repo.CurrentBranch(), "tall-post"))
        {
            Shot(f, Path.Combine(imagesDir, "merge-dark.png"), 4000);
        }
    }

    static void Shot(Form f, string png, int waitMs)
    {
        f.StartPosition = FormStartPosition.Manual;
        f.Location = new Point(-6000, -6000);
        f.Show();
        DateTime end = DateTime.Now.AddMilliseconds(waitMs);
        while (DateTime.Now < end) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
        using (var bmp = new Bitmap(f.Width, f.Height))
        {
            f.DrawToBitmap(bmp, new Rectangle(0, 0, f.Width, f.Height));
            bmp.Save(png, ImageFormat.Png);
        }
        Console.WriteLine("image: " + png);
        f.Close();
    }

    static void History(string theme, string png, string size, int scrollRow)
    {
        Settings.Current.Theme = theme;
        Settings.Current.PictureSize = size;
        Settings.Current.AllBranches = true;
        var form = new HistoryForm(repo, new NoHost(), null, null);
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(-6000, -6000);
        form.Show();
        DateTime end = DateTime.Now.AddSeconds(30);
        while ((form.Rows.Count == 0 || form.PicturesLoading) && DateTime.Now < end)
        {
            Application.DoEvents();
            System.Threading.Thread.Sleep(20);
        }
        if (scrollRow > 0) form.ScrollToRow(scrollRow);
        for (int i = 0; i < 10; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
        using (var bmp = new Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
            bmp.Save(png, ImageFormat.Png);
        }
        Console.WriteLine("image: " + png + " (" + form.Rows.Count + " rows)");
        form.Close();
    }

    static void Screenshots(string images)
    {
        imagesDir = images;
        History("Dark", Path.Combine(images, "history-dark.png"), "Medium", 0);
        History("Light", Path.Combine(images, "history-light.png"), "Medium", 0);
        History("Dark", Path.Combine(images, "history-graph-dark.png"), "Small", 1);
        Settings.Current.Theme = "Dark";
        Settings.Current.PictureSize = "Medium";
        using (var f = new BranchManagerForm(repo, new NoHost(), new QuietUi())) Shot(f, Path.Combine(images, "branches-dark.png"), 300);
        using (var f = new SettingsForm(repo)) Shot(f, Path.Combine(images, "settings-dark.png"), 300);
        CommitInfo first = repo.Log(null, 50).First(c => c.Subject.Contains("first layout"));
        FileChange asm = first.Files.First(f => f.Path == "camera mount.SLDASM");
        using (var f = new CompareForm(repo, "camera mount.SLDASM", "Version " + first.Short + " (" + first.Time.ToString("yyyy-MM-dd HH:mm") + ")\n" + first.Subject,
                                       asm.ShowSha, "Now: the file in the folder", repo.Full(asm.Path)))
            Shot(f, Path.Combine(images, "compare-dark.png"), 3000);
    }

    static void CloseDemoDocs()
    {
        var docs = sw.GetDocuments() as object[];
        if (docs == null) return;
        foreach (object o in docs)
        {
            var d = (ModelDoc2)o;
            if (d.GetPathName().StartsWith(root, StringComparison.OrdinalIgnoreCase)) sw.CloseDoc(d.GetTitle());
        }
    }
}
