// Live test with the running SOLIDWORKS. The test makes its own documents in a test folder.
// They are not visible (DocumentVisible false), and the test closes them at the end.
// Usage: LiveTest.exe <work folder>
using System;
using System.Collections.Generic;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SolidWorksGit;

static class LiveTest
{
    static int failures;
    static ISldWorks sw;
    static string work, stamp;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
        if (!ok) failures++;
    }

    sealed class RecordingUi : IUserUi
    {
        public readonly List<string> Boxes = new List<string>();
        public readonly List<string> Statuses = new List<string>();
        public bool Ask(string t) { Boxes.Add("ask: " + t); return true; }
        public void Info(string t) { Boxes.Add("info: " + t); }
        public void Warn(string t) { Boxes.Add("warn: " + t); }
        public void Error(string t) { Boxes.Add("error: " + t); }
        public void Status(string t) { Statuses.Add(t); }
        public string AskNote(string f) { return ""; }
        public readonly List<string> Texts = new List<string>();
        public string AskText(string title, string text, string initial, Func<string, string> check)
        {
            Texts.Add(title + ": " + text);
            return initial;
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        stamp = DateTime.Now.ToString("HHmmss");
        work = Path.Combine(args[0], "live-" + stamp);
        string dir = Path.Combine(work, "Тест крило");
        Directory.CreateDirectory(dir);
        System.Environment.SetEnvironmentVariable("SOLIDWORKSGIT_DATA", Path.Combine(work, "appdata"));

        sw = (ISldWorks)Marshal.GetActiveObject("SldWorks.Application");
        Console.WriteLine("SOLIDWORKS " + sw.RevisionNumber() + ", documents in memory: " + sw.GetDocumentCount());
        // The test changes DocumentVisible for some seconds: never run it while somebody works in SOLIDWORKS.
        var open = (sw.GetDocuments() as object[] ?? new object[0]).Cast<ModelDoc2>().Where(d => d.Visible).ToList();
        if (open.Count > 0 && !args.Contains("--force"))
        {
            Console.WriteLine("SKIP: SOLIDWORKS has " + open.Count + " open document(s): " + string.Join(", ", open.Select(d => d.GetTitle())) +
                              ". Close them (or use --force), then run the live test again.");
            return 100;
        }
        int part = (int)swDocumentTypes_e.swDocPART, asm = (int)swDocumentTypes_e.swDocASSEMBLY;
        bool visPart = sw.GetDocumentVisible(part), visAsm = sw.GetDocumentVisible(asm);
        sw.DocumentVisible(false, part);
        sw.DocumentVisible(false, asm);
        try
        {
            Run(dir, args[0]);
        }
        catch (Exception ex)
        {
            Check(false, "exception: " + ex);
        }
        finally
        {
            sw.DocumentVisible(visPart, part);
            sw.DocumentVisible(visAsm, asm);
            CloseTestDocs();
            Console.WriteLine("documents in memory after the test: " + sw.GetDocumentCount());
        }
        Console.WriteLine(failures == 0 ? "ALL PASSED" : failures + " FAILED");
        return failures;
    }

    static void Run(string dir, string outDir)
    {
        var ui = new RecordingUi();
        // SOLIDWORKS cannot open two documents with the same name: the names are unique for each run.
        string partName = "box-" + stamp, asmName = "box assembly-" + stamp;
        string partPath = Path.Combine(dir, partName + ".SLDPRT");
        string asmPath = Path.Combine(dir, asmName + ".SLDASM");
        ModelDoc2 p = NewBox(partPath, 0.020);
        ModelDoc2 a = NewAssembly(asmPath, partPath);
        Check(Math.Abs(Thickness(ComponentOf(a)) - 0.020) < 1e-7, "test assembly: the box is 20 mm thick");

        // 1. Save Version on the assembly makes the repository and version 1.
        SaveResult r1;
        GitRepo repo = VersionSaver.SaveDocument(sw, a, ui, false, out r1);
        Check(repo != null && ui.Boxes.Count == 1 && ui.Boxes[0].StartsWith("ask:"), "the add-in asks one question before it makes a repository");
        Check(r1 != null && !r1.NoChange && r1.Changes.Count == 2,
              "version 1 holds the assembly and the part: " + (r1 == null ? "null" : string.Join(", ", r1.Changes.Select(c => c.Status + " " + c.Path))));

        // 2. Change the part (20 -> 40 mm) and save from the assembly.
        SetDepth(p, 0.040);
        ui.Boxes.Clear();
        SaveResult r2;
        VersionSaver.SaveDocument(sw, a, ui, false, out r2);
        Check(r2 != null && !r2.NoChange && r2.Changes.Any(c => c.Path == partName + ".SLDPRT"),
              "version 2 holds the changed part: " + (r2 == null ? "null" : string.Join(", ", r2.Changes.Select(c => c.Status + " " + c.Path))));
        Check(ui.Boxes.Count == 0, "no message box after a good save: " + string.Join(" | ", ui.Boxes));
        Check(ui.Statuses.Count == 2 && ui.Statuses[1].StartsWith("Git: version "), "status bar text: " + ui.Statuses.LastOrDefault());

        // 3. A second save without changes.
        ui.Boxes.Clear();
        Console.WriteLine("      dirty before the third save: assembly " + a.GetSaveFlag() + ", part " + p.GetSaveFlag());
        string sumA = Sum(asmPath), sumP = Sum(partPath);
        SaveResult r3;
        VersionSaver.SaveDocument(sw, a, ui, false, out r3);
        Console.WriteLine("      third save: " + (r3 == null ? "null" : r3.NoChange ? "no change" : string.Join(", ", r3.Changes.Select(c => c.Status + " " + c.Path))) +
                          "; file bytes changed: assembly " + (Sum(asmPath) != sumA) + ", part " + (Sum(partPath) != sumP));
        Check(r3 != null && r3.NoChange && ui.Boxes.Count == 1 && ui.Boxes[0].StartsWith("info: Nothing changed"),
              "a save without changes is a no-op with one message: " + string.Join(" | ", ui.Boxes));

        // 4. Open version 1 of the assembly: its component must be the copy of version 1.
        List<CommitInfo> log = repo.Log(null, 10);
        CommitInfo c1 = log.Last(c => c.Files.Any(f => f.Path == asmName + ".SLDASM"));
        string copy = VersionOpener.Extract(sw, repo, c1.Hash, asmName + ".SLDASM");
        Check(File.Exists(copy) && Path.GetFileName(copy) == asmName + "@" + c1.Short + ".SLDASM", "the copy has the version name: " + Path.GetFileName(copy));
        List<string> refs = SwDocs.Dependencies(sw, copy, false, false);
        Check(refs.Count == 1 && Path.GetFileName(refs[0]).Equals(partName + "@" + c1.Short + ".SLDPRT", StringComparison.OrdinalIgnoreCase),
              "the copied assembly uses the copied part: " + string.Join(", ", refs));
        ModelDoc2 old = VersionOpener.OpenFile(sw, copy, true);
        Check(old != null && old.IsOpenedReadOnly(), "SOLIDWORKS opens the old assembly read-only");
        Component2 oldComp = ComponentOf(old);
        Check(oldComp.GetPathName().StartsWith(Paths.Versions, StringComparison.OrdinalIgnoreCase), "the old component comes from the version folder: " + oldComp.GetPathName());
        Check(Math.Abs(Thickness(oldComp) - 0.020) < 1e-7, "version 1 of the box is 20 mm thick: " + Thickness(oldComp) * 1000);
        Check(Math.Abs(Thickness(ComponentOf(a)) - 0.040) < 1e-7, "the current box stays 40 mm thick: " + Thickness(ComponentOf(a)) * 1000);

        // 5. Open version 1 of the part alone (the copy is there already).
        string partCopy = VersionOpener.Extract(sw, repo, c1.Hash, partName + ".SLDPRT");
        Check(File.Exists(partCopy), "the copy of the part: " + Path.GetFileName(partCopy));

        // 6. Restore is refused while the part is open.
        FileChange partV1 = c1.Files.First(f => f.Path == partName + ".SLDPRT");
        ui.Boxes.Clear();
        bool refused = !VersionOpener.Restore(sw, repo, ui, c1, partV1);
        Check(refused && ui.Boxes.Count == 1 && ui.Boxes[0].Contains("Close " + partName + ".SLDPRT"), "Restore asks to close the open part: " + string.Join(" | ", ui.Boxes));

        // 7. Close the documents, then restore version 1 of the part.
        CloseTestDocs();
        ui.Boxes.Clear();
        bool restored = VersionOpener.Restore(sw, repo, ui, c1, partV1);
        Check(restored && File.ReadAllBytes(partPath).SequenceEqual(repo.ReadBlob(partV1.NewSha)), "Restore writes version 1 of the part: " + string.Join(" | ", ui.Boxes));
        ModelDoc2 back = VersionOpener.OpenFile(sw, partPath, false);
        Check(Math.Abs(PartThickness(back) - 0.020) < 1e-7, "the restored part is 20 mm thick: " + PartThickness(back) * 1000);

        // 8. The pictures of the versions.
        Thumb t1 = ThumbCache.ForBlob(repo, partV1.NewSha, partName + ".SLDPRT", 128);
        Check(t1 != null, "Windows gives a picture of version 1 of the part" + (t1 != null && t1.IsIcon ? " (icon only)" : ""));
        if (t1 != null) t1.Image.Save(Path.Combine(outDir, "live-thumb-v1.png"), ImageFormat.Png);

        // 9. Branches while SOLIDWORKS has the documents open: the host saves and closes them, git changes the files.
        CloseTestDocs();
        var host = new SwHistoryHost(sw);
        string main = repo.CurrentBranch();
        VersionOpener.OpenFile(sw, asmPath, false);
        Check(VersionOpener.DocumentsIn(sw, repo.Root).Count >= 2, "the assembly and its part are in memory");
        repo.CreateBranch("lighter", null);
        ui.Boxes.Clear();
        bool switched = BranchActions.Switch(null, repo, host, ui, "lighter");
        Check(switched && repo.CurrentBranch() == "lighter", "switch to 'lighter' with open documents: " + string.Join(" | ", ui.Boxes));
        Check(ui.Boxes.Count >= 1 && ui.Boxes[0].Contains("close the documents"), "the add-in asks to close the documents of the project");
        Check(VersionOpener.DocumentsIn(sw, repo.Root).Any(d => d.Visible && string.Equals(d.GetPathName(), asmPath, StringComparison.OrdinalIgnoreCase)),
              "after the switch, the add-in opens the assembly again");
        CloseTestDocs();

        ModelDoc2 pb = VersionOpener.OpenFile(sw, partPath, false);
        AddBox(pb, 0.020, 0.010);
        pb.EditRebuild3();
        SaveResult rb;
        VersionSaver.SaveDocument(sw, pb, ui, false, out rb);
        Check(rb != null && !rb.NoChange && repo.CurrentBranch() == "lighter", "a version on branch 'lighter' (part 30 mm)");

        ui.Boxes.Clear();
        bool backOnMain = BranchActions.Switch(null, repo, host, ui, main);
        CloseTestDocs();
        ModelDoc2 pm = VersionOpener.OpenFile(sw, partPath, false);
        Check(backOnMain && Math.Abs(PartThickness(pm) - 0.020) < 1e-7, "back on '" + main + "': the part in the folder is 20 mm again: " + PartThickness(pm) * 1000);

        ui.Boxes.Clear();
        bool merged = BranchActions.Merge(null, repo, host, ui, "lighter");
        CloseTestDocs();
        ModelDoc2 pmerged = VersionOpener.OpenFile(sw, partPath, false);
        Check(merged && Math.Abs(PartThickness(pmerged) - 0.030) < 1e-7 && repo.Log(null, 1)[0].Parents.Length == 2,
              "merge 'lighter' into '" + main + "': the part is 30 mm, the newest version is a merge: " + string.Join(" | ", ui.Boxes));
        CloseTestDocs();

        // 10. A nested assembly: top = sub (with part P) + part Q. The old top must use the old P inside the old sub.
        string pPath = Path.Combine(dir, "nested-p-" + stamp + ".SLDPRT"), qPath = Path.Combine(dir, "nested-q-" + stamp + ".SLDPRT");
        string subPath = Path.Combine(dir, "nested-sub-" + stamp + ".SLDASM"), topPath = Path.Combine(dir, "nested-top-" + stamp + ".SLDASM");
        ModelDoc2 pp = NewBox(pPath, 0.010);
        NewBox(qPath, 0.015);
        NewAssembly(subPath, pPath);
        ModelDoc2 top = NewAssemblyMany(topPath, new[] { subPath, qPath });
        ui.Boxes.Clear();
        SaveResult n1;
        VersionSaver.SaveDocument(sw, top, ui, false, out n1);
        Check(n1 != null && !n1.NoChange && n1.Changes.Count == 4, "nested: version 1 holds top, sub, P and Q: " + (n1 == null ? "null" : string.Join(", ", n1.Changes.Select(c => c.Path))));
        AddBox(pp, 0.010, 0.010);   // P: 10 -> 20 mm
        pp.EditRebuild3();
        SaveResult n2;
        VersionSaver.SaveDocument(sw, top, ui, false, out n2);
        Check(n2 != null && !n2.NoChange && n2.Changes.Any(c => c.Path.StartsWith("nested-p-")), "nested: version 2 holds the changed P");

        CommitInfo nv1 = repo.Log(null, 20).First(c => c.Hash.StartsWith(n1.Hash));
        string topCopy = VersionOpener.Extract(sw, repo, nv1.Hash, Path.GetFileName(topPath));
        ModelDoc2 oldTop = VersionOpener.OpenFile(sw, topCopy, true);
        var all = ((object[])((AssemblyDoc)oldTop).GetComponents(false)).Cast<Component2>().ToList();
        Component2 oldP = all.FirstOrDefault(c => Path.GetFileName(c.GetPathName()).StartsWith("nested-p-"));
        Component2 oldSub = all.FirstOrDefault(c => Path.GetFileName(c.GetPathName()).StartsWith("nested-sub-"));
        Check(oldSub != null && oldSub.GetPathName().StartsWith(Paths.Versions, StringComparison.OrdinalIgnoreCase),
              "nested: the old top uses the copy of the sub-assembly: " + (oldSub == null ? "none" : oldSub.GetPathName()));
        Check(oldP != null && oldP.GetPathName().StartsWith(Paths.Versions, StringComparison.OrdinalIgnoreCase) && Math.Abs(Thickness(oldP) - 0.010) < 1e-7,
              "nested: P inside the old sub is the old copy, 10 mm: " + (oldP == null ? "none" : oldP.GetPathName() + ", " + Thickness(oldP) * 1000 + " mm"));
        CloseTestDocs();

        // 11. Save Version on a changed old version of a part: the add-in makes a new branch from that version,
        //     saves the part into the project folder and makes a version on the new branch.
        string srcName = "branch-src-" + stamp;
        string srcPath = Path.Combine(dir, srcName + ".SLDPRT");
        string mainBranch = repo.CurrentBranch();
        ModelDoc2 sp = NewBox(srcPath, 0.010);
        SaveResult s1;
        VersionSaver.SaveDocument(sw, sp, ui, false, out s1);
        AddBox(sp, 0.010, 0.010);   // 10 -> 20 mm
        sp.EditRebuild3();
        SaveResult s2;
        VersionSaver.SaveDocument(sw, sp, ui, false, out s2);
        Check(s1 != null && !s1.NoChange && s2 != null && !s2.NoChange, "old version to branch: versions 1 (10 mm) and 2 (20 mm) of the part");
        CloseTestDocs();
        string sv1 = repo.ResolveCommit(s1.Hash);
        string srcCopy = VersionOpener.Extract(sw, repo, sv1, srcName + ".SLDPRT");
        ModelDoc2 oldSrc = VersionOpener.OpenFile(sw, srcCopy, true);
        Check(oldSrc != null && oldSrc.IsOpenedReadOnly() && Math.Abs(PartThickness(oldSrc) - 0.010) < 1e-7, "version 1 of the part opens read-only, 10 mm");
        AddBox(oldSrc, 0.010, 0.030);   // the old version: 10 -> 40 mm
        oldSrc.EditRebuild3();
        ui.Boxes.Clear();
        ui.Texts.Clear();
        SaveResult s3;
        GitRepo sr = VersionSaver.SaveDocument(sw, oldSrc, ui, false, out s3);
        string newBranch = repo.CurrentBranch();
        Check(ui.Texts.Count == 1 && ui.Texts[0].Contains("is version " + sv1.Substring(0, 7)), "the add-in asks for the name of the new branch: " + string.Join(" | ", ui.Texts));
        Check(sr != null && s3 != null && !s3.NoChange && newBranch == srcName + "-" + sv1.Substring(0, 7),
              "Save Version on the old version makes branch '" + newBranch + "' with a version: " + string.Join(" | ", ui.Boxes));
        CommitInfo s3c = repo.Log(null, 1)[0];
        Check(s3c.Parents.Length == 1 && s3c.Parents[0] == sv1, "the new version comes directly after version 1");
        var nowDoc = VersionOpener.OpenDocument(sw, srcPath);
        Check(nowDoc != null && !nowDoc.IsOpenedReadOnly() && Math.Abs(PartThickness(nowDoc) - 0.040) < 1e-7,
              "the open document is now the project file, not read-only, 40 mm: " + (nowDoc == null ? "not open" : nowDoc.GetPathName()));
        Check(ReadShared(srcPath).SequenceEqual(repo.ReadBlob(repo.BlobOf("HEAD", srcName + ".SLDPRT"))), "the file in the folder is the new version");
        ui.Boxes.Clear();
        bool backToMain = BranchActions.Switch(null, repo, host, ui, mainBranch);
        CloseTestDocs();
        ModelDoc2 sm = VersionOpener.OpenFile(sw, srcPath, false);
        Check(backToMain && Math.Abs(PartThickness(sm) - 0.020) < 1e-7, "branch '" + mainBranch + "' keeps version 2 (20 mm): " + PartThickness(sm) * 1000);
        CloseTestDocs();

        // 12. Parts and Assembly from Branches: one part file for each branch, and an assembly with the parts, fixed.
        string exportDir = Path.Combine(work, "export " + stamp);
        List<BranchPart> exportPlan = BranchExport.PlanNames(new[] { mainBranch, newBranch }, "T_", ".SLDPRT");
        string assemblyOut;
        string why = PartsAssembly.Make(repo, host, srcName + ".SLDPRT", exportPlan, "T_assembly-" + stamp + ".SLDASM", exportDir, q => true, null, out assemblyOut);
        Check(why == null && File.Exists(assemblyOut), "Parts and Assembly saves the assembly: " + (why ?? assemblyOut));
        Check(exportPlan.All(ep => File.Exists(Path.Combine(exportDir, ep.FileName))), "one part file for each branch: " + string.Join(", ", exportPlan.Select(ep => ep.FileName)));
        ModelDoc2 asmDoc = why == null ? VersionOpener.OpenDocument(sw, assemblyOut) : null;
        Component2[] comps = asmDoc == null ? new Component2[0] : ((object[])((AssemblyDoc)asmDoc).GetComponents(true)).Cast<Component2>().ToArray();
        Check(comps.Length == 2 && comps.All(cc => cc.IsFixed()), "the assembly has the 2 parts, fixed: " + string.Join(", ", comps.Select(cc => cc.Name2 + (cc.IsFixed() ? " fixed" : " free"))));
        double[] thick = comps.Select(cc => Thickness(cc)).OrderBy(t => t).ToArray();
        Check(thick.Length == 2 && Math.Abs(thick[0] - 0.020) < 1e-7 && Math.Abs(thick[1] - 0.040) < 1e-7,
              "the parts of the 2 branches: 20 mm and 40 mm: " + string.Join(", ", thick.Select(t => t * 1000)));
        Check(repo.CurrentBranch() == mainBranch && repo.ChangedTrackedFiles().Count == 0, "Parts and Assembly does not change the project");

        // 13. A new version of a branch updates its part in the open assembly from branches.
        string mainPart = Path.Combine(exportDir, exportPlan[0].FileName);
        ModelDoc2 edit = VersionOpener.OpenFile(sw, srcPath, false);
        AddBox(edit, 0.020, 0.005);   // branch main: 20 -> 25 mm
        edit.EditRebuild3();
        ui.Boxes.Clear();
        SaveResult s4;
        VersionSaver.SaveDocument(sw, edit, ui, false, out s4);
        Check(s4 != null && !s4.NoChange, "branch '" + mainBranch + "' gets version 3 (25 mm)");
        AssemblySync.Run(sw, repo, ui);
        Check(ui.Boxes.Count == 0, "the update of the assembly parts gives no warning: " + string.Join(" | ", ui.Boxes));
        Check(ReadShared(mainPart).SequenceEqual(repo.ReadBlob(repo.BlobOf("HEAD", srcName + ".SLDPRT"))), "the part file of the branch in the assembly folder is the new version");
        asmDoc = VersionOpener.OpenDocument(sw, assemblyOut);
        comps = asmDoc == null ? new Component2[0] : ((object[])((AssemblyDoc)asmDoc).GetComponents(true)).Cast<Component2>().ToArray();
        thick = comps.Select(cc => Thickness(cc)).OrderBy(t => t).ToArray();
        Check(thick.Length == 2 && Math.Abs(thick[0] - 0.025) < 1e-7 && Math.Abs(thick[1] - 0.040) < 1e-7,
              "the open assembly shows the new part: 25 mm and 40 mm: " + string.Join(", ", thick.Select(t => t * 1000)));
        CloseTestDocs();
    }

    /// <summary>The bytes of a file that SOLIDWORKS can hold open for writing.</summary>
    static byte[] ReadShared(string path)
    {
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var ms = new MemoryStream())
        {
            fs.CopyTo(ms);
            return ms.ToArray();
        }
    }

    /// <summary>The path of a document, or null if SOLIDWORKS closed it while the test held the object.</summary>
    static string PathOf(object o)
    {
        try
        {
            var d = o as ModelDoc2;
            return d != null ? d.GetPathName() : null;
        }
        catch (Exception) { return null; }
    }

    static ModelDoc2 NewAssemblyMany(string path, string[] parts)
    {
        string tpl = sw.GetUserPreferenceStringValue((int)swUserPreferenceStringValue_e.swDefaultTemplateAssembly);
        var m = (ModelDoc2)sw.NewDocument(tpl, 0, 0, 0);
        if (m == null) throw new Exception("NewDocument failed: " + tpl);
        created.Add(m);
        var t = new List<double>();
        for (int i = 0; i < parts.Length; i++) t.AddRange(new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0.15 * i, 0, 0, 1, 0, 0, 0 });
        var added = ((AssemblyDoc)m).AddComponents3(parts, t.ToArray(), parts.Select(p => "").ToArray()) as object[];
        if (added == null || added.Length != parts.Length) throw new Exception("AddComponents3 failed");
        int e = 0, w = 0;
        if (!m.Extension.SaveAs3(path, 0, (int)swSaveAsOptions_e.swSaveAsOptions_Silent, null, null, ref e, ref w))
            throw new Exception("save as failed: " + e);
        return m;
    }

    static ModelDoc2 NewBox(string path, double depth)
    {
        string tpl = sw.GetUserPreferenceStringValue((int)swUserPreferenceStringValue_e.swDefaultTemplatePart);
        var m = (ModelDoc2)sw.NewDocument(tpl, 0, 0, 0);
        if (m == null) throw new Exception("NewDocument failed: " + tpl);
        created.Add(m);
        // A sketch in a document without a window is not reliable (RPC_E_SERVERFAULT). Thus the test
        // makes the box body with the modeler and adds it as a feature.
        AddBox(m, 0, depth);
        int e = 0, w = 0;
        if (!m.Extension.SaveAs3(path, 0, (int)swSaveAsOptions_e.swSaveAsOptions_Silent, null, null, ref e, ref w))
            throw new Exception("save as failed: " + e);
        return m;
    }

    static ModelDoc2 NewAssembly(string path, string partPath)
    {
        string tpl = sw.GetUserPreferenceStringValue((int)swUserPreferenceStringValue_e.swDefaultTemplateAssembly);
        var m = (ModelDoc2)sw.NewDocument(tpl, 0, 0, 0);
        if (m == null) throw new Exception("NewDocument failed: " + tpl);
        created.Add(m);
        // AddComponent5 needs an active window. AddComponents3 also works in an assembly without a window.
        var transform = new double[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 };
        var added = ((AssemblyDoc)m).AddComponents3(new[] { partPath }, transform, new[] { "" }) as object[];
        if (added == null || added.Length != 1) throw new Exception("AddComponents3 failed");
        int e = 0, w = 0;
        if (!m.Extension.SaveAs3(path, 0, (int)swSaveAsOptions_e.swSaveAsOptions_Silent, null, null, ref e, ref w))
            throw new Exception("save as failed: " + e);
        return m;
    }

    /// <summary>Adds a box 100 x 50 mm from z0 to z0 + height.</summary>
    static void AddBox(ModelDoc2 m, double z0, double height)
    {
        var modeler = (Modeler)sw.GetModeler();
        Body2 body = modeler.CreateBodyFromBox3(new double[] { 0.05, 0.025, z0, 0, 0, 1, 0.1, 0.05, height });
        if (body == null) throw new Exception("CreateBodyFromBox3 failed");
        object feature = ((PartDoc)m).CreateFeatureFromBody3(body, false, (int)swCreateFeatureBodyOpts_e.swCreateFeatureBodyCheck);
        if (feature == null) throw new Exception("CreateFeatureFromBody3 failed");
    }

    /// <summary>Version 2: a second box on top. The part is then 40 mm thick.</summary>
    static void SetDepth(ModelDoc2 m, double depth)
    {
        AddBox(m, 0.020, depth - 0.020);
        m.EditRebuild3();
    }

    static Component2 ComponentOf(ModelDoc2 asmDoc)
    {
        var comps = (object[])((AssemblyDoc)asmDoc).GetComponents(true);
        return (Component2)comps[0];
    }

    static string Sum(string path)
    {
        // SOLIDWORKS keeps an open document file open for writing. Thus share read AND write.
        using (var sha = System.Security.Cryptography.SHA1.Create())
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            return BitConverter.ToString(sha.ComputeHash(fs));
    }

    static double Smallest(double[] box)
    {
        return new[] { box[3] - box[0], box[4] - box[1], box[5] - box[2] }.Min();
    }

    static double Thickness(Component2 c)
    {
        return Smallest((double[])c.GetBox(false, false));
    }

    static double PartThickness(ModelDoc2 m)
    {
        var bodies = (object[])((PartDoc)m).GetBodies2((int)swBodyType_e.swSolidBody, true);
        var all = new double[] { 1e9, 1e9, 1e9, -1e9, -1e9, -1e9 };
        foreach (object o in bodies)
        {
            var b = (double[])((Body2)o).GetBodyBox();
            for (int i = 0; i < 3; i++)
            {
                all[i] = Math.Min(all[i], b[i]);
                all[i + 3] = Math.Max(all[i + 3], b[i + 3]);
            }
        }
        return Smallest(all);
    }

    static readonly List<ModelDoc2> created = new List<ModelDoc2>();

    /// <summary>Closes only the documents of this test: assemblies first, then parts.</summary>
    static void CloseTestDocs()
    {
        // A new document that the test could not save has no path. Close it by its own title.
        foreach (ModelDoc2 d in created)
        {
            try
            {
                if (string.IsNullOrEmpty(d.GetPathName())) sw.CloseDoc(d.GetTitle());
            }
            catch (Exception) { }
        }
        for (int pass = 0; pass < 2; pass++)
        {
            var docs = sw.GetDocuments() as object[];
            if (docs == null) return;
            foreach (object o in docs)
            {
                // The test documents and the copies of old versions (the version folder is below the work folder).
                // Full paths on both sides: SOLIDWORKS keeps a path as it was given (also with 8.3 names).
                string path = PathOf(o);
                if (path == null || !VersionOpener.FullPath(path).StartsWith(VersionOpener.FullPath(work), StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    var d = (ModelDoc2)o;
                    if (pass == 0 && d.GetType() != (int)swDocumentTypes_e.swDocASSEMBLY) continue;
                    sw.CloseDoc(d.GetTitle());
                }
                catch (Exception) { }   // closed already with its assembly
            }
        }
    }
}
