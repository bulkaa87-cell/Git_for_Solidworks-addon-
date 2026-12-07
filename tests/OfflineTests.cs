// Offline tests: the Git layer, the pictures and the history window. SOLIDWORKS is not necessary.
// Usage: OfflineTests.exe <work folder>
// The work folder gets a test repository, the picture cache and the screenshots history-*.png.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using SolidWorksGit;

static class OfflineTests
{
    static int failures;

    static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "ok    " : "FAIL  ") + what);
        if (!ok) failures++;
    }

    static byte[] RandomBytes(int size, int seed)
    {
        var r = new Random(seed);
        var b = new byte[size];
        r.NextBytes(b);
        b[0] = 0;  // a NUL byte: git sees a binary file
        return b;
    }

    sealed class RecordingUi : IUserUi
    {
        public readonly List<string> Boxes = new List<string>();
        public readonly List<string> Statuses = new List<string>();
        public bool Yes = true;
        public bool Ask(string t) { Boxes.Add("ask: " + t); return Yes; }
        public void Info(string t) { Boxes.Add("info: " + t); }
        public void Warn(string t) { Boxes.Add("warn: " + t); }
        public void Error(string t) { Boxes.Add("error: " + t); }
        public void Status(string t) { Statuses.Add(t); }
        public string AskNote(string f) { return ""; }
        public string AskText(string title, string text, string initial, Func<string, string> check)
        {
            Boxes.Add("text: " + title);
            return initial;
        }
    }

    sealed class FakeHost : IHistoryHost
    {
        public readonly List<string> Calls = new List<string>();
        public void OpenCurrent(string p) { Calls.Add("current " + p); }
        public void OpenVersion(GitRepo repo, string commit, string rel) { Calls.Add("version " + commit.Substring(0, 7) + " " + rel); }
        public bool RestoreVersion(GitRepo repo, CommitInfo c, FileChange f, IUserUi ui) { Calls.Add("restore " + c.Short + " " + f.Path); return false; }
        public bool BeforeFilesChange(GitRepo repo, IUserUi ui, out List<string> reopen) { Calls.Add("before"); reopen = new List<string> { "doc" }; return true; }
        public void AfterFilesChange(GitRepo repo, List<string> reopen) { Calls.Add("after " + (reopen == null ? 0 : reopen.Count)); }
        /// <summary>A file name that SOLIDWORKS "has open" in another folder.</summary>
        public string OpenName;
        public string OpenDocumentNamed(IEnumerable<string> names)
        {
            return OpenName != null && names.Contains(OpenName, StringComparer.OrdinalIgnoreCase) ? @"D:\other\" + OpenName : null;
        }
        public void UpdateBranchParts(GitRepo r, IUserUi ui) { }
        public string MakeAssembly(string assemblyPath, IList<string> parts)
        {
            Calls.Add("assembly " + Path.GetFileName(assemblyPath) + " " + parts.Count);
            return null;
        }
    }

    [STAThread]
    static int Main(string[] args)
    {
        string work = Path.Combine(args[0], "offline-" + DateTime.Now.ToString("HHmmss"));
        Directory.CreateDirectory(work);
        Environment.SetEnvironmentVariable("SOLIDWORKSGIT_DATA", Path.Combine(work, "appdata"));
        Console.WriteLine("git: " + Git.Exe);
        Console.WriteLine("work: " + work);

        TestGitLayer(work);
        TestHelpers();
        TestBranches(work);
        TestVersionCopy(work);
        TestPartsAssembly(work);
        TestDeleteVersion(work);
        TestIdentity(work);
        TestGraph();
        TestSettingsAndTheme(work);
        TestWindowWithoutPictures(work);
        TestServer(work);
        TestLargeHistory(work);
        TestPicturesAndWindow(work, args[0]);

        Console.WriteLine(failures == 0 ? "ALL PASSED" : failures + " FAILED");
        return failures;
    }

    static void TestGitLayer(string work)
    {
        // A folder name with Cyrillic letters, spaces and brackets.
        string dir = Path.Combine(work, "Проєкт крило [v1]");
        Directory.CreateDirectory(dir);
        var ui = new RecordingUi();

        Check(GitRepo.FindRoot(dir) == null, "FindRoot: a plain folder has no repository");
        GitRepo repo = GitRepo.Init(dir);
        Check(File.Exists(Path.Combine(dir, ".gitattributes")) && File.Exists(Path.Combine(dir, ".gitignore")), "Init writes .gitattributes and .gitignore");
        Check(repo.HasCommits(), "Init makes the first commit");
        // Path.GetFullPath also makes short 8.3 names (ANONYM~1) long, as FindRoot does.
        Check(string.Equals(GitRepo.FindRoot(dir), Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase), "FindRoot gives the folder: " + GitRepo.FindRoot(dir));
        string sub = Path.Combine(dir, "деталі");
        Directory.CreateDirectory(sub);
        Check(string.Equals(GitRepo.FindRoot(sub), Path.GetFullPath(dir), StringComparison.OrdinalIgnoreCase), "FindRoot from a subfolder gives the root");

        string part = Path.Combine(sub, "обшивка верх.SLDPRT");
        string asm = Path.Combine(dir, "wing_assembly.SLDASM");
        byte[] v1 = RandomBytes(300000, 1);
        File.WriteAllBytes(part, v1);
        File.WriteAllBytes(asm, RandomBytes(100000, 2));
        Check(repo.Rel(part) == "деталі/обшивка верх.SLDPRT", "Rel gives a relative path with /");
        Check(repo.Rel(Path.Combine(work, "x.SLDPRT")) == null, "Rel gives null outside the repository");
        var rels = new List<string> { repo.Rel(asm), repo.Rel(part) };

        SaveResult r1 = repo.SaveVersion(rels, repo.Rel(asm), null);
        Check(!r1.NoChange && r1.Changes.Count == 2, "first SaveVersion commits 2 files");
        Check(r1.Subject == "Save wing_assembly.SLDASM (and 1 more file)", "subject: " + r1.Subject);
        Check(r1.Hash != null && r1.Hash.Length >= 7, "SaveVersion gives the short hash " + r1.Hash);

        Check(repo.SaveVersion(rels, repo.Rel(asm), null).NoChange, "SaveVersion without changes makes no commit");

        byte[] v2 = RandomBytes(310000, 3);
        File.WriteAllBytes(part, v2);
        SaveResult r3 = repo.SaveVersion(rels, repo.Rel(asm), "додав стрингери");
        Check(r3.Changes.Count == 1 && r3.Changes[0].Status == 'M', "only the changed part goes into the commit");
        Check(r3.Subject == "обшивка верх.SLDPRT: додав стрингери", "subject with a note: " + r3.Subject);

        List<CommitInfo> log = repo.Log(null, 100);
        Check(log.Count == 3, "Log has 3 commits (start, v1, v2): " + log.Count);
        Check(log[0].Subject == r3.Subject, "Log: newest first, subject in UTF-8");
        FileChange newest = log[0].Files.Single();
        Check(newest.Path == "деталі/обшивка верх.SLDPRT", "Log: the path is in UTF-8");
        Check(repo.ReadBlob(newest.NewSha).SequenceEqual(v2), "ReadBlob gives the same bytes (binary safe)");
        FileChange older = log[1].Files.First(f => f.Path.EndsWith(".SLDPRT"));
        Check(repo.ReadBlob(older.NewSha).SequenceEqual(v1), "the old version has the old bytes");
        Check(repo.BlobOf(log[1].Hash, newest.Path) == older.NewSha, "BlobOf finds the blob of a path in a commit");
        Check(repo.Log(new[] { repo.Rel(asm) }, 100).Count == 1, "Log with a path gives only its commits");
        Check(log.Last().Files.Count == 0 || log.Last().Files.All(f => f.Path.StartsWith(".")), "the first commit holds only the settings files");

        // The other staged files of the user stay staged and do not go into the version.
        File.WriteAllText(Path.Combine(dir, "notes.txt"), "x");
        Git.Must(dir, "add", "notes.txt");
        File.WriteAllBytes(asm, RandomBytes(100500, 4));
        SaveResult r4 = repo.SaveVersion(rels, repo.Rel(asm), null);
        Check(r4.Changes.Count == 1 && r4.Changes[0].Path == "wing_assembly.SLDASM", "the version holds only the document files");
        Check(Git.Must(dir, "diff", "--cached", "--name-only").Trim() == "notes.txt", "the staged file of the user stays staged");
        Git.Must(dir, "reset", "-q", "notes.txt");

        // Working files.
        File.WriteAllBytes(part, RandomBytes(320000, 5));
        File.WriteAllBytes(Path.Combine(dir, "rib.SLDPRT"), RandomBytes(1000, 6));
        File.WriteAllText(Path.Combine(dir, "~$rib.SLDPRT"), "lock");
        File.WriteAllText(Path.Combine(dir, "Backup (1) of rib.SLDPRT"), "backup");
        List<WorkFile> wf = repo.WorkingFiles(null);
        Check(wf.Any(w => w.Path == "деталі/обшивка верх.SLDPRT" && w.State == 'M'), "WorkingFiles: a changed file is M");
        Check(wf.Any(w => w.Path == "rib.SLDPRT" && w.State == '?'), "WorkingFiles: a new file is ?");
        Check(wf.Any(w => w.Path == "wing_assembly.SLDASM" && w.State == ' '), "WorkingFiles: an unchanged file has no mark");
        Check(!wf.Any(w => w.Path.Contains("~$") || w.Path.StartsWith("Backup")), "WorkingFiles: lock and backup files are ignored");
        List<WorkFile> scoped = repo.WorkingFiles(new[] { repo.Rel(asm) });
        Check(scoped.Count == 1 && scoped[0].Path == "wing_assembly.SLDASM", "WorkingFiles with a path");

        // Restore without SOLIDWORKS: the current file goes into a version first.
        CommitInfo v1Commit = log[1];
        FileChange v1Part = v1Commit.Files.First(f => f.Path.EndsWith(".SLDPRT"));
        int before = repo.Log(null, 100).Count;
        bool restored = VersionFiles.Restore(repo, ui, v1Commit, v1Part, null);
        Check(restored && File.ReadAllBytes(part).SequenceEqual(v1), "Restore writes the old bytes");
        List<CommitInfo> after = repo.Log(null, 100);
        Check(after.Count == before + 2, "Restore makes 2 versions (the current file, then the restore)");
        Check(after[1].Subject.Contains("before the restore of version " + v1Commit.Short), "subject 1: " + after[1].Subject);
        Check(after[0].Subject.Contains("restore version " + v1Commit.Short), "subject 2: " + after[0].Subject);
        Check(!VersionFiles.Restore(repo, ui, v1Commit, v1Part, null) && ui.Boxes.Last().Contains("already the same"), "Restore of the same version is a no-op");
        Check(!VersionFiles.Restore(repo, ui, v1Commit, v1Part, p => true) && ui.Boxes.Last().Contains("Close "), "Restore stops when the file is open");

        // Push to a bare repository as the server.
        string bare = Path.Combine(work, "server.git");
        Git.Must(work, "init", "--bare", "-q", bare);
        Git.Must(dir, "remote", "add", "origin", bare);
        Check(repo.HasRemote("origin"), "HasRemote");
        GitResult pr = repo.Push("origin");
        Check(pr.Ok, "Push to a bare repository " + pr.Err);
        string head = Git.Must(dir, "rev-parse", "HEAD").Trim();
        Check(Git.Must(bare, "rev-parse", "HEAD").Trim() == head, "the server has the same newest version");
    }

    static void TestHelpers()
    {
        var copies = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "a/x.SLDPRT", @"C:\c\a\x@1.SLDPRT" },
            { "b/x.SLDPRT", @"C:\c\b\x@1.SLDPRT" },
            { "y.SLDPRT", @"C:\c\y@1.SLDPRT" },
        };
        Check(VersionFiles.FindCopy(@"D:\old\proj\b\x.SLDPRT", copies) == @"C:\c\b\x@1.SLDPRT", "FindCopy uses the end of the path");
        Check(VersionFiles.FindCopy(@"D:\moved\Y.sldprt", copies) == @"C:\c\y@1.SLDPRT", "FindCopy ignores the case and the old folder");
        Check(VersionFiles.FindCopy(@"D:\old\z.SLDPRT", copies) == null, "FindCopy: no copy");
        List<RefLabel> refs = GitRepo.ParseRefs("HEAD -> refs/heads/main, tag: refs/tags/v1, refs/remotes/origin/main, refs/remotes/origin/HEAD, refs/heads/variant");
        Check(refs.Count == 4 && refs[0].Kind == "current" && refs[0].Name == "main" && refs.Any(r => r.Kind == "tag" && r.Name == "v1") &&
              refs.Any(r => r.Kind == "remote" && r.Name == "origin/main") && refs.Any(r => r.Kind == "branch" && r.Name == "variant"),
              "ParseRefs reads the current branch, a tag, a server branch and a branch");
        Check(FileKinds.VersionName("a/b/upper.SLDPRT", "abc1234") == "a/b/upper@abc1234.SLDPRT", "VersionName");
        Check(Git.Quote(@"C:\a b\") == "\"C:\\a b\\\\\"", "Quote doubles a backslash at the end");
        Check(Git.Quote("say \"hi\"") == "\"say \\\"hi\\\"\"", "Quote escapes quotes");
        Check(Git.Unquote("\"\\320\\237\\321\\200\"") == "Пр", "Unquote reads octal UTF-8");
        Check(Paths.RepoKey(@"C:\A") == Paths.RepoKey(@"c:\a"), "RepoKey ignores the case");
        var ch = new List<FileChange> { new FileChange { Status = 'D', Path = "x/old.SLDPRT" } };
        Check(GitRepo.MakeSubject(ch, "x/old.SLDPRT", null) == "Remove old.SLDPRT", "subject of a delete");
    }

    static void TestBranches(string work)
    {
        string dir = Path.Combine(work, "branches");
        Directory.CreateDirectory(dir);
        GitRepo repo = GitRepo.Init(dir);
        string part = Path.Combine(dir, "rib.SLDPRT"), asm = Path.Combine(dir, "box.SLDASM");
        File.WriteAllBytes(part, RandomBytes(5000, 11));
        File.WriteAllBytes(asm, RandomBytes(5000, 12));
        var rels = new List<string> { "box.SLDASM", "rib.SLDPRT" };
        repo.SaveVersion(rels, "box.SLDASM", "first");
        string main = repo.CurrentBranch();
        Check(main == "master" || main == "main", "CurrentBranch after init: " + main);

        Check(repo.CheckNewBranchName("bad name") != null, "a branch name with a space is refused");
        Check(repo.CheckNewBranchName(main) != null, "an existing branch name is refused");
        Check(repo.CheckNewBranchName("lighter-rib") == null, "a good branch name is accepted");

        // A branch with a changed part, then back to main: the folder has the main file again.
        repo.CreateBranch("lighter-rib", null);
        repo.SwitchBranch("lighter-rib");
        byte[] light = RandomBytes(4000, 13);
        File.WriteAllBytes(part, light);
        repo.SaveVersion(rels, "rib.SLDPRT", "lighter rib");
        byte[] mainPart = repo.ReadBlob(repo.BlobOf(main, "rib.SLDPRT"));
        repo.SwitchBranch(main);
        Check(File.ReadAllBytes(part).SequenceEqual(mainPart), "SwitchBranch puts the files of the branch into the folder");
        Check(repo.Branches().Count == 2 && repo.Branches().Single(b => b.IsCurrent).Name == main, "Branches lists 2 branches, the current one is marked");

        // All branches in the log, with labels.
        List<CommitInfo> all = repo.Log(null, 50, true);
        Check(all.Any(c => c.Subject.Contains("lighter rib")) && repo.Log(null, 50, false).All(c => !c.Subject.Contains("lighter rib")),
              "Log with all branches shows the versions of the other branch, Log without does not");
        Check(all.Any(c => c.Refs.Any(r => r.Kind == "current" && r.Name == main)) && all.Any(c => c.Refs.Any(r => r.Kind == "branch" && r.Name == "lighter-rib")),
              "the log has the labels of the current branch and of the other branch");

        // Merge without a conflict (main did not change the part): a merge commit with 2 parents.
        var host = new FakeHost();
        var ui = new RecordingUi();
        bool merged = BranchActions.Merge(null, repo, host, ui, "lighter-rib");
        CommitInfo mc = repo.Log(null, 1)[0];
        Check(merged && mc.Parents.Length == 2 && File.ReadAllBytes(part).SequenceEqual(light), "Merge brings the part of the branch and makes a merge commit");
        Check(host.Calls.Contains("before") && host.Calls.Contains("after 1"), "Merge closes the documents before and opens them again after");

        // A conflict: both branches change the assembly.
        repo.CreateBranch("variant", null);
        byte[] mainAsm = RandomBytes(5100, 14), variantAsm = RandomBytes(5200, 15);
        File.WriteAllBytes(asm, mainAsm);
        repo.SaveVersion(rels, "box.SLDASM", "main change");
        repo.SwitchBranch("variant");
        File.WriteAllBytes(asm, variantAsm);
        repo.SaveVersion(rels, "box.SLDASM", "variant change");
        repo.SwitchBranch(main);
        MergeResult conflict = repo.Merge("variant");
        Check(conflict.Conflicts.Count == 1 && conflict.Conflicts[0].Path == "box.SLDASM" && conflict.Conflicts[0].OursSha != null && conflict.Conflicts[0].TheirsSha != null,
              "a conflict for the assembly, with both versions");
        Check(repo.MergeInProgress(), "the merge stays open while there is a conflict");
        repo.Resolve(conflict.Conflicts[0], true);
        string hash = repo.FinishMerge(repo.MergeMessage("variant"));
        Check(hash != null && File.ReadAllBytes(asm).SequenceEqual(variantAsm) && !repo.MergeInProgress(), "take the other version, then finish the merge");

        // A conflict that the user cancels: the files stay as before.
        repo.CreateBranch("cancel-me", null);
        File.WriteAllBytes(asm, RandomBytes(5300, 16));
        repo.SaveVersion(rels, "box.SLDASM", "main again");
        byte[] before = File.ReadAllBytes(asm);
        repo.SwitchBranch("cancel-me");
        File.WriteAllBytes(asm, RandomBytes(5400, 17));
        repo.SaveVersion(rels, "box.SLDASM", "other again");
        repo.SwitchBranch(main);
        Check(repo.Merge("cancel-me").Conflicts.Count == 1, "second conflict");
        repo.AbortMerge();
        Check(!repo.MergeInProgress() && File.ReadAllBytes(asm).SequenceEqual(before), "AbortMerge puts the files back");

        // Switch with changes: BranchActions asks, saves a version, then switches.
        File.WriteAllBytes(part, RandomBytes(4100, 18));
        ui.Boxes.Clear();
        int count = repo.Log(null, 100).Count;
        bool switched = BranchActions.Switch(null, repo, host, ui, "variant");
        Check(switched && repo.CurrentBranch() == "variant" && ui.Boxes.Count == 1 && ui.Boxes[0].StartsWith("ask:"), "Switch with changes asks one question and switches");
        repo.SwitchBranch(main);
        Check(repo.Log(null, 100).Count == count + 1, "Switch saved the changes as a version on the old branch first");
        ui.Yes = false;
        File.WriteAllBytes(part, RandomBytes(4200, 19));
        Check(!BranchActions.Switch(null, repo, host, ui, "variant") && repo.CurrentBranch() == main, "Switch with changes and No: nothing changes");
        repo.SaveAllChanges("keep the test change");
        ui.Yes = true;

        // Rename and delete.
        repo.RenameBranch("lighter-rib", "rib-v2");
        Check(repo.Branches().Any(b => b.Name == "rib-v2") && !repo.Branches().Any(b => b.Name == "lighter-rib"), "RenameBranch");
        Check(repo.DeleteBranch("rib-v2", false).Ok, "a merged branch can be deleted");
        Check(!repo.DeleteBranch("cancel-me", false).Ok, "a branch with versions that are not merged needs force");
        Check(BranchActions.Delete(null, repo, ui, "cancel-me") && !repo.Branches().Any(b => b.Name == "cancel-me"), "BranchActions.Delete asks again and then forces");
        Check(!BranchActions.Delete(null, repo, ui, main), "the current branch cannot be deleted");

        // A version of all changed and new files (for example an exported STEP file).
        File.WriteAllText(Path.Combine(dir, "export.STEP"), "ISO-10303-21;");
        File.WriteAllBytes(part, RandomBytes(4300, 20));
        string all2 = repo.SaveEverything("exports");
        Check(all2 != null && repo.Log(null, 1)[0].Subject == "Save 2 files: exports" && repo.Log(null, 1)[0].Files.Count == 2,
              "SaveEverything makes one version of the changed part and the new STEP file");
        Check(repo.SaveEverything("again") == null, "SaveEverything without changes gives null");

        // Milestones (tags).
        Check(repo.CheckNewTagName("submitted") == null && repo.CheckNewTagName("a b") != null, "tag names");
        repo.CreateTag("submitted", repo.HeadHash(), null);
        Check(repo.Log(null, 1)[0].Refs.Any(r => r.Kind == "tag" && r.Name == "submitted"), "the milestone is on the newest version");
        repo.DeleteTag("submitted");
        Check(repo.Tags().Count == 0, "DeleteTag");

        // Repository settings and the server address.
        repo.SetLocalConfig("user.name", "Test Author");
        Check(repo.GetLocalConfig("user.name") == "Test Author", "SetLocalConfig");
        repo.SetLocalConfig("user.name", "");
        Check(repo.GetLocalConfig("user.name") == null, "an empty value removes the local setting");
        string bare = Path.Combine(work, "branches-server.git");
        Git.Must(work, "init", "--bare", "-q", bare);
        repo.SetRemoteUrl("origin", bare);
        Check(repo.RemoteUrl("origin") == bare && repo.TestRemote("origin").Ok, "SetRemoteUrl and TestRemote");
        repo.SetRemoteUrl("origin", "");
        Check(!repo.HasRemote("origin"), "an empty server address removes the remote");
        Check(repo.HistorySize() > 0 && repo.CleanUp().Ok, "HistorySize and CleanUp");
    }

    /// <summary>Save Version on an old version: the add-in finds the project, the full hash and the file of the copy,
    /// and suggests a free branch name.</summary>
    static void TestVersionCopy(string work)
    {
        string dir = Path.Combine(work, "Копії версій (v2)");
        Directory.CreateDirectory(Path.Combine(dir, "деталі"));
        GitRepo repo = GitRepo.Init(dir);
        string rel = "деталі/обшивка 1.SLDPRT";
        File.WriteAllBytes(repo.Full(rel), RandomBytes(5000, 11));
        SaveResult v1 = repo.SaveVersion(new List<string> { rel }, rel, null);
        File.WriteAllBytes(repo.Full(rel), RandomBytes(5000, 12));
        repo.SaveVersion(new List<string> { rel }, rel, null);

        string full1 = repo.ResolveCommit(v1.Hash);
        Check(full1 != null && full1.Length == 40 && full1.StartsWith(v1.Hash), "ResolveCommit gives the full hash of " + v1.Hash);
        Check(repo.ResolveCommit("0000000") == null, "ResolveCommit: an unknown hash gives null");
        string shortHash = full1.Substring(0, 7);

        Check(VersionCopy.OriginalName("a/b/upper@" + shortHash + ".SLDPRT", shortHash) == "a/b/upper.SLDPRT", "OriginalName removes @hash");
        Check(VersionCopy.OriginalName("upper.SLDPRT", shortHash) == null, "OriginalName: a name without @hash gives null");
        Check(VersionCopy.OriginalName("@" + shortHash + ".SLDPRT", shortHash) == null, "OriginalName: a name with only @hash gives null");

        // A copy as version 1.1.0 wrote it: without the source file. The project list of the settings has the project.
        string folder = Path.Combine(Paths.Versions, Paths.RepoKey(repo.Root), shortHash);
        string copyPath = Path.Combine(folder, "деталі", "обшивка 1@" + shortHash + ".SLDPRT");
        Directory.CreateDirectory(Path.GetDirectoryName(copyPath));
        File.WriteAllBytes(copyPath, repo.ReadBlob(repo.BlobOf(full1, rel)));
        Check(VersionCopy.Identify(copyPath, new string[0]) == null, "Identify: a copy of an unknown project gives null");
        VersionCopy c = VersionCopy.Identify(copyPath, new[] { Path.Combine(work, "missing"), dir });
        Check(c != null && string.Equals(c.Root, repo.Root, StringComparison.OrdinalIgnoreCase) && c.Commit == full1 && c.Rel == rel,
              "Identify with the project list: " + (c == null ? "null" : c.Root + " | " + c.Commit + " | " + c.Rel));

        // Version 1.2.0 writes the source file next to the copies: the project list is not necessary.
        VersionCopy.WriteSource(folder, repo.Root, full1);
        c = VersionCopy.Identify(copyPath, null);
        Check(c != null && c.Commit == full1 && c.Rel == rel && c.Short == shortHash, "Identify with the source file");
        Check(VersionCopy.Identify(Path.Combine(work, "x@" + shortHash + ".SLDPRT"), null) == null, "Identify: a file outside the version cache gives null");
        Check(VersionCopy.Identify(Path.Combine(folder, "деталі", "other@" + shortHash + ".SLDPRT"), null) == null,
              "Identify: a file that is not in the version gives null");

        // The suggested name of the new branch.
        string s1 = repo.SuggestBranchName("Part 1 (copy)-" + shortHash);
        Check(s1 == "Part-1-copy-" + shortHash, "SuggestBranchName: " + s1);
        repo.CreateBranch(s1, full1);
        string s2 = repo.SuggestBranchName("Part 1 (copy)-" + shortHash);
        Check(s2 == s1 + "-2", "SuggestBranchName adds -2 to a name that exists: " + s2);
        string s3 = repo.SuggestBranchName("обшивка верх");
        Check(s3 == "обшивка-верх" && repo.CheckNewBranchName(s3) == null, "SuggestBranchName keeps Cyrillic letters: " + s3);
        Check(repo.SuggestBranchName("???") == "branch", "SuggestBranchName: a text without letters gives 'branch'");
    }

    /// <summary>Parts and Assembly from Branches: one part file for each branch, the assembly through the host.</summary>
    static void TestPartsAssembly(string work)
    {
        string dir = Path.Combine(work, "Крило гілки");
        Directory.CreateDirectory(dir);
        GitRepo repo = GitRepo.Init(dir);
        string rel = "Part1.SLDPRT";
        byte[] a = RandomBytes(4000, 21), b = RandomBytes(4000, 22), c = RandomBytes(4000, 23);
        File.WriteAllBytes(repo.Full(rel), a);
        repo.SaveVersion(new List<string> { rel }, rel, null);
        string main = repo.CurrentBranch();
        repo.CreateBranch("Upper_shell", null);
        repo.CreateBranch("feature/lower@2", null);
        repo.SwitchBranch("Upper_shell");
        File.WriteAllBytes(repo.Full(rel), b);
        repo.SaveVersion(new List<string> { rel }, rel, null);
        repo.SwitchBranch("feature/lower@2");
        File.WriteAllBytes(repo.Full(rel), c);
        repo.SaveVersion(new List<string> { rel }, rel, null);
        repo.SwitchBranch(main);
        File.WriteAllBytes(repo.Full("rib.SLDPRT"), RandomBytes(3000, 24));
        repo.SaveVersion(new List<string> { "rib.SLDPRT" }, "rib.SLDPRT", null);

        List<string> files = BranchExport.PartFiles(repo);
        Check(files.Count == 2 && files[0] == rel, "PartFiles: the part of all branches comes first: " + string.Join(", ", files));
        List<string> with = BranchExport.BranchesWith(repo, rel);
        Check(with.Count == 3 && with[0] == main, "BranchesWith: 3 branches have " + rel + ", the current branch first: " + string.Join(", ", with));
        Check(BranchExport.BranchesWith(repo, "rib.SLDPRT").Count == 1, "BranchesWith: only one branch has rib.SLDPRT");
        Check(BranchExport.SafeFileName("feature/lower@2") == "feature_lower_2", "SafeFileName replaces / and @: " + BranchExport.SafeFileName("feature/lower@2"));
        Check(BranchExport.AssemblyFileName("W_", "") == "W_assembly.SLDASM" && BranchExport.AssemblyFileName("", "wing.sldasm") == "wing.SLDASM",
              "AssemblyFileName: " + BranchExport.AssemblyFileName("W_", "") + ", " + BranchExport.AssemblyFileName("", "wing.sldasm"));
        List<BranchPart> plan = BranchExport.PlanNames(new[] { main, "Upper_shell", "feature/lower@2", "feature_lower_2" }, "W_", ".SLDPRT");
        Check(plan[1].FileName == "W_Upper_shell.SLDPRT" && plan[2].FileName == "W_feature_lower_2.SLDPRT" && plan[3].FileName == "W_feature_lower_2_2.SLDPRT",
              "PlanNames: prefix, safe and unique names: " + string.Join(", ", plan.Select(p => p.FileName)));

        var host = new FakeHost();
        string folder = Path.Combine(work, "Крило гілки - assembly");
        Check(PartsAssembly.DefaultFolder(repo).EndsWith("\\Крило гілки - assembly"), "DefaultFolder is next to the project: " + PartsAssembly.DefaultFolder(repo));
        List<BranchPart> three = plan.Take(3).ToList();
        string asmPath;
        string why = PartsAssembly.Make(repo, host, rel, three, "W_assembly.SLDASM", folder, q => true, null, out asmPath);
        Check(why == null && asmPath == Path.Combine(Path.GetFullPath(folder), "W_assembly.SLDASM"), "Make: no error: " + why);
        Check(File.ReadAllBytes(Path.Combine(folder, three[0].FileName)).SequenceEqual(a) &&
              File.ReadAllBytes(Path.Combine(folder, three[1].FileName)).SequenceEqual(b) &&
              File.ReadAllBytes(Path.Combine(folder, three[2].FileName)).SequenceEqual(c), "Make writes the part file of each branch");
        Check(host.Calls.Contains("assembly W_assembly.SLDASM 3"), "Make asks SOLIDWORKS for the assembly of 3 parts: " + string.Join(" | ", host.Calls));
        Check(repo.CurrentBranch() == main && repo.ChangedTrackedFiles().Count == 0, "Make does not change the project");

        bool asked = false;
        why = PartsAssembly.Make(repo, host, rel, three, "W_assembly.SLDASM", folder, q => { asked = true; return false; }, null, out asmPath);
        Check(asked && why == "", "Make asks before it replaces files, and No cancels");
        host.OpenName = "W_Upper_shell.SLDPRT";
        why = PartsAssembly.Make(repo, host, rel, three, "W_assembly.SLDASM", folder, q => true, null, out asmPath);
        Check(why != null && why.Contains("same name"), "Make stops if SOLIDWORKS has a document with the same name open");
        host.OpenName = null;
        why = PartsAssembly.Make(repo, host, rel, three, "W_assembly.SLDASM", Path.Combine(dir, "out"), q => true, null, out asmPath);
        Check(why != null && why.Contains("outside the project"), "Make refuses a folder in the project");
        why = PartsAssembly.Make(repo, host, rel, new List<BranchPart>(), "W_assembly.SLDASM", folder, q => true, null, out asmPath);
        Check(why == "Select one or more branches.", "Make without branches gives a message");

        // Links: a new version of a branch updates its part file in the folder of the assembly.
        Check(AssemblyLinks.Read(repo).Count == 3 && AssemblyLinks.Stale(repo).Count == 0, "Make records 3 links, none is stale");
        repo.SwitchBranch("Upper_shell");
        byte[] b2 = RandomBytes(4000, 25);
        File.WriteAllBytes(repo.Full(rel), b2);
        repo.SaveVersion(new List<string> { rel }, rel, null);
        List<AssemblyLink> stale = AssemblyLinks.Stale(repo);
        Check(stale.Count == 1 && stale[0].Branch == "Upper_shell", "A new version of Upper_shell makes its link stale: " + stale.Count);
        Check(!AssemblyLinks.Update(repo, stale[0], (p, bytes) => false) && AssemblyLinks.Stale(repo).Count == 1,
              "A refused write keeps the link stale");
        Check(AssemblyLinks.Update(repo, stale[0], AssemblyLinks.WriteFile) &&
              File.ReadAllBytes(Path.Combine(folder, three[1].FileName)).SequenceEqual(b2) &&
              File.ReadAllBytes(Path.Combine(folder, three[0].FileName)).SequenceEqual(a) &&
              AssemblyLinks.Stale(repo).Count == 0, "Update writes the new part of Upper_shell only, and the link is current");
        repo.SwitchBranch(main);
        repo.RenameBranch("Upper_shell", "Upper_skin");
        Check(AssemblyLinks.Read(repo).Count(l => l.Branch == "Upper_skin") == 1, "A renamed branch keeps its link");
        File.Delete(Path.Combine(folder, three[2].FileName));
        Check(AssemblyLinks.Stale(repo).Count == 0 && AssemblyLinks.Read(repo).Count == 2, "The link of a deleted part file goes away");
        repo.RenameBranch("Upper_skin", "Upper_shell");

        // An assembly folder of an older version: the add-in links it one time.
        string old = PartsAssembly.DefaultFolder(repo);
        if (Directory.Exists(old)) Directory.Delete(old, true);
        Directory.CreateDirectory(old);
        File.WriteAllBytes(Path.Combine(old, main + ".SLDPRT"), a);                 // the newest version of main
        File.WriteAllBytes(Path.Combine(old, "Upper_shell.SLDPRT"), b);             // an old version of Upper_shell
        File.WriteAllBytes(Path.Combine(old, "feature_lower_2.SLDPRT"), RandomBytes(4000, 26));   // bytes that the project does not have
        File.Delete(Path.Combine(repo.Root, ".git", "solidworks-git-assemblies.txt"));
        Check(AssemblyLinks.FileBlob(Path.Combine(old, main + ".SLDPRT")) == repo.BlobOf(main, rel), "FileBlob gives the git blob ID");
        stale = AssemblyLinks.Stale(repo);
        Check(AssemblyLinks.Read(repo).Count == 3 && stale.Count == 2 && !stale.Any(l => l.Branch == main),
              "Adopt links the 3 files of the old folder, 2 are stale: " + string.Join(", ", stale.Select(l => l.Branch)));
        foreach (AssemblyLink l in stale) AssemblyLinks.Update(repo, l, AssemblyLinks.WriteFile);
        Check(File.ReadAllBytes(Path.Combine(old, "Upper_shell.SLDPRT")).SequenceEqual(b2) &&
              File.ReadAllBytes(Path.Combine(old, "feature_lower_2.SLDPRT")).SequenceEqual(c) && AssemblyLinks.Stale(repo).Count == 0,
              "Update writes the newest versions into the old folder");
        File.Delete(Path.Combine(old, "Upper_shell.SLDPRT"));
        AssemblyLinks.Stale(repo);
        File.WriteAllBytes(Path.Combine(old, "Upper_shell.SLDPRT"), b);
        Check(AssemblyLinks.Stale(repo).Count == 0, "Adopt runs one time only");
    }

    static string Show(GitRepo repo, string rev, string format)
    {
        return Git.Must(repo.Root, "log", "-1", "--format=" + format, rev).Trim();
    }

    /// <summary>Delete a version: the later versions keep their snapshots, authors and dates; the branches move.</summary>
    static void TestDeleteVersion(string work)
    {
        string dir = Path.Combine(work, "Видалення версій");
        Directory.CreateDirectory(dir);
        GitRepo repo = GitRepo.Init(dir);
        string root = repo.ResolveCommit("HEAD");
        string rel = "p.SLDPRT";
        byte[] v1 = RandomBytes(3000, 31), v2 = RandomBytes(3000, 32), v3 = RandomBytes(3000, 33), v4 = RandomBytes(3000, 34);
        File.WriteAllBytes(repo.Full(rel), v1);
        string c1 = repo.ResolveCommit(repo.SaveVersion(new List<string> { rel }, rel, "one").Hash);
        File.WriteAllBytes(repo.Full(rel), v2);
        string c2 = repo.ResolveCommit(repo.SaveVersion(new List<string> { rel }, rel, "two").Hash);
        File.WriteAllBytes(repo.Full(rel), v3);
        string c3 = repo.ResolveCommit(repo.SaveVersion(new List<string> { rel }, rel, "three").Hash);
        string main = repo.CurrentBranch();
        repo.CreateBranch("side", c2);
        repo.SwitchBranch("side");
        File.WriteAllBytes(repo.Full(rel), v4);
        string c4 = repo.ResolveCommit(repo.SaveVersion(new List<string> { rel }, rel, "four").Hash);
        repo.SwitchBranch(main);
        string tree3 = Show(repo, c3, "%T"), tree4 = Show(repo, c4, "%T");
        string who3 = Show(repo, c3, "%an|%ae|%at|%cn|%ce|%ct|%B");

        Check(repo.CannotDeleteVersion(root) != null, "the first version of the history cannot go away");
        repo.CreateTag("milestone-1", c1, null);
        string tagWhy = repo.CannotDeleteVersion(c1);
        Check(tagWhy != null && tagWhy.Contains("milestone"), "a version with a milestone cannot go away: " + tagWhy);
        Check(repo.CannotDeleteVersion(c2) == null, "a version in the middle can go away");

        // Delete version 2: main (3) and side (4) come after it.
        int n = repo.DeleteVersion(c2);
        string m = repo.ResolveCommit(main), s = repo.ResolveCommit("side");
        Check(n == 2 && m != c3 && s != c4, "DeleteVersion writes the 2 later versions again: " + n);
        Check(Show(repo, m, "%P") == c1 && Show(repo, s, "%P") == c1, "the later versions now come after version 1");
        Check(Show(repo, m, "%T") == tree3 && Show(repo, s, "%T") == tree4, "the later versions keep their files (the same snapshots)");
        Check(Show(repo, m, "%an|%ae|%at|%cn|%ce|%ct|%B") == who3, "the later version keeps its author, dates and note");
        Check(File.ReadAllBytes(repo.Full(rel)).SequenceEqual(v3) && repo.ChangedTrackedFiles().Count == 0, "the files in the folder do not change");
        Check(repo.ResolveCommit("milestone-1") == c1, "the milestone stays on version 1");
        Check(!Git.Must(repo.Root, "log", "--all", "--format=%H").Contains(c2), "no branch has version 2 any more");

        // Delete the newest version of the current branch: the branch moves back, the file stays as it is.
        n = repo.DeleteVersion(m);
        Check(n == 0 && repo.ResolveCommit(main) == c1, "the current branch moves to the version before the deleted one");
        Check(File.ReadAllBytes(repo.Full(rel)).SequenceEqual(v3) && repo.ChangedTrackedFiles().Contains(rel),
              "the file of the deleted version stays in the folder, as a change that is not in a version");
        Check(repo.ResolveCommit("side") == s, "the other branch does not change");

        // Branches that end with a version and have no other own version: the add-in deletes them with it.
        Git.Must(repo.Root, "checkout", "-q", "--", rel);
        repo.SwitchBranch("side");
        File.WriteAllBytes(repo.Full(rel), v1);
        string c5 = repo.ResolveCommit(repo.SaveVersion(new List<string> { rel }, rel, "five").Hash);
        repo.CreateBranch("copy-a", c5);
        repo.CreateBranch("copy-b", c5);
        List<string> empty = repo.BranchesEmptyAfterDelete(c5);
        Check(empty.Count == 2 && empty.Contains("copy-a") && empty.Contains("copy-b"),
              "the branches that end with the version are empty after the delete, the current one stays: " + string.Join(",", empty));
        repo.SwitchBranch(main);
        empty = repo.BranchesEmptyAfterDelete(c5);
        Check(empty.Count == 2 && !empty.Contains("copy-a"),
              "one branch (the first name) stays if no other branch has the version before: " + string.Join(",", empty));
        HashSet<string> marks = repo.EmptyBranches();
        Check(marks.Contains("copy-a") && marks.Contains("copy-b") && marks.Contains("side") && marks.Contains(main) && marks.Count == 4,
              "EmptyBranches: 3 branches end with the same version, side has main's version 1: " + string.Join(",", marks));
        repo.CreateBranch("tip-of-side", s);
        empty = repo.BranchesEmptyAfterDelete(c5);
        Check(empty.Count == 3, "all branches that end with the version are empty if another branch has the version before: " + string.Join(",", empty));
        Check(repo.BranchesEmptyAfterDelete(c1).Count == 0, "no branch ends with version 1: no branch is empty");
        int before = repo.Branches().Count;
        repo.DeleteVersion(c5);
        foreach (string b in empty) Check(repo.DeleteBranch(b, true).Ok, "delete the empty branch " + b);
        Check(repo.Branches().Count == before - 3 && repo.ResolveCommit("side") == null && repo.ResolveCommit("tip-of-side") == s,
              "the 3 branches of version 5 are gone, tip-of-side keeps version 4");
    }

    /// <summary>The name and the e-mail address for the versions: with an empty global git configuration.</summary>
    static void TestIdentity(string work)
    {
        string oldGlobal = Environment.GetEnvironmentVariable("GIT_CONFIG_GLOBAL");
        string oldNoSystem = Environment.GetEnvironmentVariable("GIT_CONFIG_NOSYSTEM");
        string cfg = Path.Combine(work, "empty-global.gitconfig");
        File.WriteAllText(cfg, "");
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", cfg);
        Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");
        try
        {
            string dir = Path.Combine(work, "без імені");
            Directory.CreateDirectory(dir);
            Check(!GitIdentity.IsSet(dir), "IsSet: an empty git configuration has no name");
            string local = GitIdentity.LocalEmail("Іван Петренко");
            Check(local.EndsWith(".local") && local.IndexOf('@') > 0 && GitIdentity.CheckEmail(local) == null, "LocalEmail without Latin letters: " + local);
            Check(GitIdentity.LocalEmail("Jane Doe").StartsWith("jane.doe@"), "LocalEmail: " + GitIdentity.LocalEmail("Jane Doe"));
            Check(GitIdentity.CheckEmail("name") != null && GitIdentity.CheckEmail("a b@c") != null && GitIdentity.CheckEmail("a@b.c") == null, "CheckEmail");
            GitIdentity.SaveGlobal("Test User", local);
            Check(GitIdentity.IsSet(dir) && GitIdentity.Global("user.name") == "Test User", "SaveGlobal writes the name for all projects");
            GitRepo repo = GitRepo.Init(dir);
            Check(repo.HasCommits() && Show(repo, "HEAD", "%an <%ae>") == "Test User <" + local + ">", "the first version has the new name: " + Show(repo, "HEAD", "%an <%ae>"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", oldGlobal);
            Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", oldNoSystem);
        }
    }

    static void TestGraph()
    {
        // m3 merges b1 into m2. Display order (newest first): m3, b1, m2, m1.
        var hashes = new List<string> { GraphLayout.NowHash, "m3", "b1", "m2", "m1" };
        var parents = new List<string[]> { new[] { "m3" }, new[] { "m2", "b1" }, new[] { "m1" }, new[] { "m1" }, new string[0] };
        List<GraphRow> rows;
        int lanes = GraphLayout.Compute(hashes, parents, out rows);
        Check(lanes == 2, "graph: 2 lanes for one branch: " + lanes);
        Check(rows[0].Lane == 0 && rows[1].Lane == 0 && rows[2].Lane == 1 && rows[3].Lane == 0 && rows[4].Lane == 0,
              "graph: main in lane 0, the branch in lane 1: " + string.Join(",", rows.Select(r => r.Lane)));
        Check(rows[0].Down.Count == 1 && rows[0].Down[0].Dashed, "graph: a dashed line from Now to the current version");
        Check(rows[1].Down.Count == 2 && rows[1].Down.Any(e => e.FromNode && e.To == 1), "graph: the merge has a line to the branch");
        Check(rows[3].Down.Any(e => e.From == 1 && e.ToNode && e.To == 0), "graph: the branch line ends at the common parent");
        // Parents that are not in the list are ignored (a search result or a limit).
        lanes = GraphLayout.Compute(new[] { "a", "c" }, new List<string[]> { new[] { "b" }, new string[0] }, out rows);
        Check(rows[0].Down.Count == 0, "graph: no line to a version that is not shown");
    }

    static void TestSettingsAndTheme(string work)
    {
        var s = new Settings();
        s.Theme = "Dark";
        s.AutoPush = false;
        s.MaxVersions = 1234;
        s.PictureSize = "Large";
        s.Touch(Path.Combine(work, "p1"), false);
        s.Touch(Path.Combine(work, "p2"), false);
        s.Rename(Path.Combine(work, "p1"), "Wing box");
        Settings t = Settings.Load();
        Check(t.Theme == "Dark" && !t.AutoPush && t.MaxVersions == 1234 && t.PictureSize == "Large" && t.PicturePixels == 168, "settings: save and load");
        Check(t.Projects.Count == 2 && t.Projects[0].Path == Path.Combine(work, "p2") && t.Find(Path.Combine(work, "p1")).Name == "Wing box",
              "settings: the project list keeps the order (last used first) and the names");
        t.Remove(Path.Combine(work, "p1"));
        Check(Settings.Load().Projects.Count == 1, "settings: remove a project");
        for (int i = 0; i < 40; i++) t.Touch(Path.Combine(work, "many" + i), false);
        Check(t.Projects.Count == Settings.MaxProjects, "settings: the list keeps at most " + Settings.MaxProjects + " projects");

        Settings.Reload();
        Settings.Current.Theme = "Light";
        Check(!Theme.IsDark, "theme: Light");
        Settings.Current.Theme = "Dark";
        Check(Theme.IsDark, "theme: Dark");
        Settings.Current.Theme = "Auto";
        Theme.SolidWorksThemeId = 3;
        Check(Theme.IsDark, "theme: Auto follows the dark SOLIDWORKS theme");
        Theme.SolidWorksThemeId = 0;
        Check(!Theme.IsDark, "theme: Auto follows the light SOLIDWORKS theme");
        Theme.SolidWorksThemeId = -1;
    }

    /// <summary>The history window and the branch window on the test repository of TestBranches.
    /// It needs no SOLIDWORKS pictures, so it also runs in CI.</summary>
    static void TestWindowWithoutPictures(string work)
    {
        var repo = new GitRepo(Path.Combine(work, "branches"));
        var host = new FakeHost();
        foreach (string theme in new[] { "Light", "Dark" })
        {
            Settings.Current.Theme = theme;
            Settings.Current.AllBranches = true;
            var form = new HistoryForm(repo, host, null, null);
            form.Location = new Point(-6000, -6000);
            form.Show();
            DateTime end = DateTime.Now.AddSeconds(20);
            while ((form.Rows.Count == 0 || form.PicturesLoading) && DateTime.Now < end)
            {
                Application.DoEvents();
                System.Threading.Thread.Sleep(20);
            }
            int merges = form.Rows.Count(r => r.Commit != null && r.Commit.Parents.Length == 2);
            int maxLane = form.Rows.Max(r => r.Graph != null ? r.Graph.Lane : 0);
            Check(form.Rows.Count > 5 && merges >= 2 && maxLane >= 1 && !form.PicturesLoading,
                  "history window (" + theme + "): " + form.Rows.Count + " rows, " + merges + " merges, lanes up to " + maxLane);
            using (var bmp = new Bitmap(form.Width, form.Height)) form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
            form.Close();
        }
        using (var bf = new BranchManagerForm(repo, host, new RecordingUi()))
        {
            bf.StartPosition = FormStartPosition.Manual;
            bf.Location = new Point(-6000, -6000);
            bf.Show();
            Application.DoEvents();
            Check(bf.Controls.OfType<ListView>().Single().Items.Count == repo.Branches().Count, "the branch window lists all branches");
            bf.Close();
        }
        CommitInfo old = repo.Log(null, 50).Last(c => c.Files.Any(f => f.Path == "rib.SLDPRT"));
        using (var cf = new CompareForm(repo, "rib.SLDPRT", "old", old.Files.First(f => f.Path == "rib.SLDPRT").ShowSha, "now", repo.Full("rib.SLDPRT")))
        {
            cf.StartPosition = FormStartPosition.Manual;
            cf.Location = new Point(-6000, -6000);
            cf.Show();
            for (int i = 0; i < 20; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
            Check(cf.Visible, "the compare window opens without SOLIDWORKS pictures");
            cf.Close();
        }
        using (var sf = new SettingsForm(repo))
        {
            sf.StartPosition = FormStartPosition.Manual;
            sf.Location = new Point(-6000, -6000);
            sf.Show();
            Application.DoEvents();
            Check(sf.Controls.OfType<GroupBox>().Count() == 2, "the settings window has the General and the Project group");
            sf.Close();
        }
        Settings.Current.Theme = "Auto";
    }

    /// <summary>A history with 400 versions and 4 branches: the log, the tree layout and the window must stay fast.</summary>
    static void TestLargeHistory(string work)
    {
        string dir = Path.Combine(work, "large");
        Directory.CreateDirectory(dir);
        GitRepo repo = GitRepo.Init(dir);
        // Make the commits with git directly (fast): 4 files, 400 commits, a branch every 100 commits.
        var rnd = new Random(7);
        string main = repo.CurrentBranch();
        for (int i = 0; i < 400; i++)
        {
            if (i % 100 == 50) { Git.Must(dir, "checkout", "-q", "-b", "b" + i); }
            if (i % 100 == 75) { Git.Must(dir, "checkout", "-q", main); Git.Must(dir, "merge", "-q", "--no-ff", "--no-edit", "b" + (i - 25)); }
            string f = Path.Combine(dir, "part" + (i % 4) + ".SLDPRT");
            var bytes = new byte[2000];
            rnd.NextBytes(bytes);
            bytes[0] = 0;
            File.WriteAllBytes(f, bytes);
            Git.Must(dir, "add", "-A");
            Git.Must(dir, "commit", "-q", "-m", "version " + i);
        }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        List<CommitInfo> log = repo.Log(null, 300, true);
        long logMs = sw.ElapsedMilliseconds;
        sw.Restart();
        var hashes = log.Select(c => c.Hash).ToList();
        var parents = log.Select(c => c.Parents).ToList();
        List<GraphRow> rows;
        int lanes = GraphLayout.Compute(hashes, parents, out rows);
        long graphMs = sw.ElapsedMilliseconds;
        Check(log.Count == 300 && logMs < 5000, "Log of 300 versions in " + logMs + " ms");
        Check(graphMs < 500 && lanes >= 2, "tree layout of 300 versions in " + graphMs + " ms, " + lanes + " lanes");

        Settings.Current.MaxVersions = 300;
        Settings.Current.AllBranches = true;
        sw.Restart();
        var form = new HistoryForm(repo, new FakeHost(), null, null);
        form.Location = new Point(-6000, -6000);
        form.Show();
        while (form.Rows.Count == 0 && sw.ElapsedMilliseconds < 20000) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
        long openMs = sw.ElapsedMilliseconds;
        form.ScrollToRow(250);
        Application.DoEvents();
        Check(form.Rows.Count == 301 && openMs < 8000, "the window shows " + (form.Rows.Count - 1) + " versions in " + openMs + " ms");
        form.Close();
    }

    /// <summary>Two computers (A and B) with one server: send, get, fast-forward, conflict.</summary>
    static void TestServer(string work)
    {
        string server = Path.Combine(work, "two-computers.git"), a = Path.Combine(work, "computer A"), b = Path.Combine(work, "computer B");
        Git.Must(work, "init", "--bare", "-q", server);
        Directory.CreateDirectory(a);
        GitRepo ra = GitRepo.Init(a);
        File.WriteAllBytes(Path.Combine(a, "wing.SLDPRT"), RandomBytes(3000, 31));
        ra.SaveVersion(new[] { "wing.SLDPRT" }, "wing.SLDPRT", "first wing");
        ra.CreateBranch("idea", null);
        ra.CreateTag("v1", ra.HeadHash(), null);
        ra.SetRemoteUrl("origin", server);
        Check(ra.PushAll("origin").Ok, "PushAll sends the branches and the milestones");
        Check(Git.Must(server, "branch", "--list").Contains("idea") && Git.Must(server, "tag").Contains("v1"), "the server has the branch 'idea' and the milestone 'v1'");

        Git.Must(work, "clone", "-q", server, b);
        var rb = new GitRepo(b);
        File.WriteAllBytes(Path.Combine(b, "wing.SLDPRT"), RandomBytes(3100, 32));
        rb.SaveVersion(new[] { "wing.SLDPRT" }, "wing.SLDPRT", "longer wing (computer B)");
        Check(rb.PushAll("origin").Ok, "computer B sends a new version");

        string branch = ra.CurrentBranch();
        Check(ra.Fetch("origin").Ok && ra.HasRemoteBranch("origin", branch), "Fetch gets the server branches");
        Check(ra.CountMissing("origin/" + branch, "HEAD") == 1, "computer A misses 1 version");
        var host = new FakeHost();
        var ui = new RecordingUi();
        bool got = BranchActions.Merge(null, ra, host, ui, "origin/" + branch, true);
        CommitInfo newest = ra.Log(null, 1)[0];
        Check(got && newest.Subject.Contains("computer B") && newest.Parents.Length == 1, "Get from the Server: a fast-forward, no merge commit");
        Check(File.ReadAllBytes(Path.Combine(a, "wing.SLDPRT")).SequenceEqual(File.ReadAllBytes(Path.Combine(b, "wing.SLDPRT"))), "computer A has the file of computer B");

        // Both computers change the same file: a conflict.
        File.WriteAllBytes(Path.Combine(a, "wing.SLDPRT"), RandomBytes(3200, 33));
        ra.SaveVersion(new[] { "wing.SLDPRT" }, "wing.SLDPRT", "A change");
        File.WriteAllBytes(Path.Combine(b, "wing.SLDPRT"), RandomBytes(3300, 34));
        rb.SaveVersion(new[] { "wing.SLDPRT" }, "wing.SLDPRT", "B change");
        rb.PushAll("origin");
        ra.Fetch("origin");
        MergeResult r = ra.Merge("origin/" + branch, true);
        Check(r.Conflicts.Count == 1 && r.Conflicts[0].Path == "wing.SLDPRT", "a conflict when both computers changed the file");
        Check(ra.MergeHeadName() != null && ra.MergeHeadName().Contains(branch), "MergeHeadName: " + ra.MergeHeadName());
        ra.AbortMerge();
        Check(!ra.MergeInProgress(), "the conflict can be cancelled");
    }

    static void TestPicturesAndWindow(string work, string outDir)
    {
        // Sample SOLIDWORKS files with previews: SOLIDWORKSGIT_SAMPLES, else the demo project of tests/DocsDemo.cs.
        string src = System.Environment.GetEnvironmentVariable("SOLIDWORKSGIT_SAMPLES");
        if (string.IsNullOrEmpty(src))
            src = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.CommonDocuments), @"Git for SOLIDWORKS demo\Camera mount");
        List<string> samples = Directory.Exists(src) ? Directory.GetFiles(src).Where(FileKinds.IsSolidWorks).OrderBy(f => f).ToList() : new List<string>();
        List<string> parts = samples.Where(FileKinds.IsPart).ToList();
        if (parts.Count < 3)
        {
            Console.WriteLine("skip  pictures: set SOLIDWORKSGIT_SAMPLES to a folder with 3 or more SOLIDWORKS parts (now: " + src + ")");
            return;
        }
        string dir = Path.Combine(work, "Picture demo");
        string model = Path.Combine(dir, "Model");
        Directory.CreateDirectory(model);
        foreach (string f in samples) File.Copy(f, Path.Combine(model, Path.GetFileName(f)));
        string a = Path.GetFileName(parts[0]), b = Path.GetFileName(parts[1]), c = Path.GetFileName(parts[2]);
        Func<string, string> M = n => Path.Combine(model, n);

        // The Windows picture of a real SOLIDWORKS file.
        Thumb t = ThumbCache.ForFile(M(a), 128);
        Check(t != null && !t.IsIcon, "Windows gives a preview picture of a SOLIDWORKS part (not an icon)");

        GitRepo repo = GitRepo.Init(dir);
        var all = Directory.GetFiles(model).Select(f => repo.Rel(f)).ToList();
        repo.SaveVersion(all, "Model/" + a, "first version of all files");
        File.Copy(M(b), M(a), true);
        repo.SaveVersion(all, "Model/" + a, "a new " + a);
        string main = repo.CurrentBranch();
        // A branch, a merge without a conflict, a milestone, and one more branch for the conflict below.
        repo.CreateBranch("variant", null);
        repo.SwitchBranch("variant");
        File.Copy(M(c), M(b), true);
        repo.SaveVersion(all, "Model/" + b, "a new " + b + " on the branch");
        repo.SwitchBranch(main);
        MergeResult merged = repo.Merge("variant");
        Check(merged.Conflicts.Count == 0 && merged.Hash != null, "demo: the branch merges without a conflict");
        repo.CreateTag("submitted", repo.HeadHash(), null);
        repo.CreateBranch("fin-test", null);
        repo.SwitchBranch("fin-test");
        File.Copy(parts[0], M(a), true);
        repo.SaveVersion(all, "Model/" + a, "the first " + a + " again");
        repo.SwitchBranch(main);
        File.Copy(M(c), M(a), true);   // a change that is not in a version: NOT SAVED

        // Blob pictures through the cache.
        CommitInfo first = repo.Log(null, 10).Last(x => x.Files.Count > 2);
        FileChange oldFile = first.Files.First(f => f.Path == "Model/" + a);
        Thumb bt = ThumbCache.ForBlob(repo, oldFile.NewSha, a, 128);
        Check(bt != null && !bt.IsIcon, "the picture of an old version (blob) is a preview");
        Check(File.Exists(Path.Combine(Paths.Thumbs, oldFile.NewSha + "-128.png")), "the blob picture is in the cache");
        Check(!Directory.Exists(Path.Combine(Paths.Thumbs, "tmp")) || Directory.GetFiles(Path.Combine(Paths.Thumbs, "tmp")).Length == 0, "no temporary blob files stay");

        var host = new FakeHost();
        Settings.Current.AllBranches = true;
        HistoryForm f1 = Render(repo, host, null, null, Path.Combine(outDir, "history-light.png"), "Light");
        Check(f1.Rows.Any(r => r.Commit != null && r.Commit.Parents.Length == 2) && f1.Rows.Any(r => r.Graph != null && r.Graph.Lane > 0),
              "the window shows the merge and a second lane");
        Render(repo, host, null, null, Path.Combine(outDir, "history-dark.png"), "Dark");
        Settings.Current.PictureSize = "Small";
        Render(repo, host, null, null, Path.Combine(outDir, "history-graph-dark.png"), "Dark", 1);
        Settings.Current.PictureSize = "Medium";
        var scope = new List<string> { "Model/" + c };
        HistoryForm f2 = Render(repo, host, scope, c, Path.Combine(outDir, "history-document.png"), "Light");
        Check(f2 != null && f2.Rows.Count == 1 + 1, "document scope: the now row and the 1 version that touches the file: " + (f2 == null ? 0 : f2.Rows.Count));

        // The merge window with the two pictures of a conflict.
        repo.SaveAllChanges("another " + a);
        MergeResult conflict = repo.Merge("fin-test");
        Check(conflict.Conflicts.Count == 1, "demo: a conflict for " + a);
        if (conflict.Conflicts.Count == 1)
        {
            Settings.Current.Theme = "Dark";
            using (var mf = new MergeForm(repo, conflict.Conflicts, main, "fin-test"))
            {
                mf.StartPosition = FormStartPosition.Manual;
                mf.Location = new Point(-6000, -6000);
                mf.Show();
                DateTime end = DateTime.Now.AddSeconds(5);
                while (DateTime.Now < end) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                using (var bmp = new Bitmap(mf.Width, mf.Height))
                {
                    mf.DrawToBitmap(bmp, new Rectangle(0, 0, mf.Width, mf.Height));
                    bmp.Save(Path.Combine(outDir, "merge-dark.png"), ImageFormat.Png);
                }
                mf.Close();
            }
            repo.AbortMerge();
            Check(!repo.MergeInProgress(), "demo: the merge is cancelled");
        }
        Settings.Current.Theme = "Auto";
    }

    static HistoryForm Render(GitRepo repo, IHistoryHost host, List<string> scope, string docName, string png, string theme, int scrollRow = 0)
    {
        Settings.Current.Theme = theme;
        var form = new HistoryForm(repo, host, scope, docName);
        form.Location = new Point(-6000, -6000);
        form.Show();
        DateTime end = DateTime.Now.AddSeconds(20);
        // First the window reads the history (Rows), then it loads the pictures.
        while ((form.Rows.Count == 0 || form.PicturesLoading) && DateTime.Now < end)
        {
            Application.DoEvents();
            System.Threading.Thread.Sleep(20);
        }
        Application.DoEvents();
        Check(!form.PicturesLoading, "the window loads all pictures in 20 s (" + Path.GetFileName(png) + ")");
        int cards = form.Rows.Sum(r => r.Cards.Count);
        int withPicture = form.Rows.Sum(r => r.Cards.Count(c => c.Thumb != null && !c.Thumb.IsIcon));
        Check(cards > 0 && withPicture == cards, "every card has a preview picture: " + withPicture + " of " + cards);
        if (scrollRow > 0)
        {
            form.ScrollToRow(scrollRow);
            Application.DoEvents();
        }
        using (var bmp = new Bitmap(form.Width, form.Height))
        {
            form.DrawToBitmap(bmp, new Rectangle(0, 0, form.Width, form.Height));
            bmp.Save(png, ImageFormat.Png);
        }
        Console.WriteLine("      screenshot: " + png);
        form.Close();
        return form;
    }
}
