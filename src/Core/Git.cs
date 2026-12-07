// Git layer of the add-in: it runs git.exe and reads its output.
// This file has no SOLIDWORKS code, so the offline tests use it directly.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace SolidWorksGit
{
    /// <summary>The result of one git command.</summary>
    public sealed class GitResult
    {
        public int ExitCode;
        public string Out;
        public byte[] OutBytes;
        public string Err;
        public bool Ok { get { return ExitCode == 0; } }
    }

    /// <summary>A git command failed. The message is ready to show to the user.</summary>
    public sealed class GitException : Exception
    {
        public GitException(string message) : base(message) { }
    }

    /// <summary>Finds and runs git.exe.</summary>
    public static class Git
    {
        static string exe;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        /// <summary>Full path of git.exe, or null if Git is not installed.</summary>
        public static string Exe
        {
            get
            {
                if (exe == null) exe = FindGit();
                return exe;
            }
        }

        static string FindGit()
        {
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string part in path.Split(';'))
            {
                string dir = part.Trim().Trim('"');
                if (dir.Length == 0) continue;
                try
                {
                    string candidate = Path.Combine(dir, "git.exe");
                    if (File.Exists(candidate)) return candidate;
                }
                catch (ArgumentException) { }
            }
            string[] known =
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Git\cmd\git.exe"),
                @"C:\Program Files\Git\cmd\git.exe",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Git\cmd\git.exe"),
            };
            foreach (string k in known)
            {
                if (File.Exists(k)) return k;
            }
            return null;
        }

        /// <summary>Quotes one argument with the rules of CommandLineToArgvW.</summary>
        public static string Quote(string arg)
        {
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '\n', '\v', '"' }) < 0) return arg;
            var sb = new StringBuilder("\"");
            int slashes = 0;
            foreach (char c in arg)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"')
                {
                    sb.Append('\\', slashes * 2 + 1);
                    sb.Append('"');
                }
                else
                {
                    sb.Append('\\', slashes);
                    sb.Append(c);
                }
                slashes = 0;
            }
            sb.Append('\\', slashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        /// <summary>Runs git in workDir. The add-in adds options that make the output easy to read.
        /// env gives more environment variables (for example the author and the date of a commit).</summary>
        public static GitResult Run(string workDir, IEnumerable<string> args, bool binaryOut = false, int timeoutMs = 120000,
                                    IDictionary<string, string> env = null)
        {
            if (Exe == null)
                throw new GitException("Git is not installed. Install Git for Windows (https://git-scm.com), then try again.");
            if (!Directory.Exists(workDir))
                throw new GitException("The folder does not exist (moved or deleted?):\n" + workDir);

            var all = new List<string>
            {
                "-c", "core.quotepath=off",
                "-c", "core.safecrlf=false",
                "-c", "color.ui=false",
                "-c", "log.showSignature=false",
                "--literal-pathspecs",
            };
            all.AddRange(args);

            var psi = new ProcessStartInfo(Exe, string.Join(" ", all.Select(Quote)));
            psi.WorkingDirectory = workDir;
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardErrorEncoding = Utf8;
            psi.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
            psi.EnvironmentVariables["GIT_OPTIONAL_LOCKS"] = "0";
            if (env != null)
            {
                foreach (var kv in env) psi.EnvironmentVariables[kv.Key] = kv.Value;
            }

            using (Process p = Process.Start(psi))
            {
                Task<string> errTask = p.StandardError.ReadToEndAsync();
                var buffer = new MemoryStream();
                Task copyTask = p.StandardOutput.BaseStream.CopyToAsync(buffer);
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch (Exception) { }
                    throw new GitException("Git did not stop in " + (timeoutMs / 1000) + " s: git " + string.Join(" ", args));
                }
                copyTask.Wait();
                errTask.Wait();
                p.WaitForExit();

                var r = new GitResult();
                r.ExitCode = p.ExitCode;
                r.Err = errTask.Result.Trim();
                if (binaryOut) r.OutBytes = buffer.ToArray();
                else r.Out = Utf8.GetString(buffer.ToArray());
                return r;
            }
        }

        public static GitResult Run(string workDir, params string[] args)
        {
            return Run(workDir, (IEnumerable<string>)args);
        }

        /// <summary>Runs git and throws a GitException if git fails.</summary>
        public static string Must(string workDir, params string[] args)
        {
            GitResult r = Run(workDir, args);
            if (!r.Ok) throw new GitException(FailText(args, r));
            return r.Out;
        }

        public static string FailText(IEnumerable<string> args, GitResult r)
        {
            string text = (r.Err ?? "").Trim();
            if (text.Length == 0) text = (r.Out ?? "").Trim();
            if (text.Length > 1500) text = text.Substring(0, 1500) + " ...";
            return "Git stopped with an error (git " + args.FirstOrDefault() + ", exit code " + r.ExitCode + "):\n\n" + text;
        }

        /// <summary>Removes the C-style quotes that git puts on unusual paths.</summary>
        public static string Unquote(string s)
        {
            if (s.Length < 2 || s[0] != '"' || s[s.Length - 1] != '"') return s;
            var bytes = new List<byte>();
            for (int i = 1; i < s.Length - 1; i++)
            {
                char c = s[i];
                if (c != '\\')
                {
                    bytes.AddRange(Utf8.GetBytes(c.ToString()));
                    continue;
                }
                char n = s[++i];
                if (n >= '0' && n <= '7')
                {
                    int v = Convert.ToInt32(s.Substring(i, 3), 8);
                    bytes.Add((byte)v);
                    i += 2;
                }
                else if (n == 't') bytes.Add(9);
                else if (n == 'n') bytes.Add(10);
                else if (n == 'r') bytes.Add(13);
                else bytes.AddRange(Utf8.GetBytes(n.ToString()));
            }
            return Utf8.GetString(bytes.ToArray());
        }
    }

    /// <summary>One changed file in a commit, from "git log --raw".</summary>
    public sealed class FileChange
    {
        public char Status;      // A = new, M = changed, D = deleted, T = type change
        public string Path;      // relative path with "/"
        public string OldSha;
        public string NewSha;

        /// <summary>The blob that shows this file. For a deleted file it is the old blob.</summary>
        public string ShowSha { get { return Status == 'D' ? OldSha : NewSha; } }
    }

    /// <summary>A name on a commit: a branch, the current branch, a tag, or a branch on the server.</summary>
    public sealed class RefLabel
    {
        public string Name;
        public string Kind;   // "current", "branch", "remote", "tag", "detached"
    }

    /// <summary>One commit for the history view.</summary>
    public sealed class CommitInfo
    {
        public string Hash;
        public string[] Parents;
        public DateTime Time;
        public string Author;
        public string Subject;
        public List<FileChange> Files = new List<FileChange>();
        public List<RefLabel> Refs = new List<RefLabel>();
        public string Short { get { return Hash.Length >= 7 ? Hash.Substring(0, 7) : Hash; } }
    }

    /// <summary>One file in the working folder for the "now" row of the history view.</summary>
    public sealed class WorkFile
    {
        public string Path;   // relative path with "/"
        public char State;    // ' ' = same as the last version, 'M' = changed, '?' = not in a version yet
    }

    /// <summary>One file in the tree of a commit.</summary>
    public sealed class TreeEntry
    {
        public string Path;
        public string Sha;
    }

    /// <summary>The result of SaveVersion.</summary>
    public sealed class SaveResult
    {
        public bool NoChange;
        public string Hash;
        public string Subject;
        public List<FileChange> Changes = new List<FileChange>();
    }

    /// <summary>A git repository on disk.</summary>
    public sealed partial class GitRepo
    {
        public readonly string Root;
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public GitRepo(string root)
        {
            Root = Path.GetFullPath(root).TrimEnd('\\');
        }

        /// <summary>The root of the repository that holds dir, or null.</summary>
        public static string FindRoot(string dir)
        {
            if (!Directory.Exists(dir)) return null;
            // --show-cdup gives "../../" from dir to the root. Thus the root keeps the
            // spelling of dir, also when the folder is a junction or a mapped drive.
            GitResult r = Git.Run(dir, "rev-parse", "--show-cdup");
            if (!r.Ok)
            {
                if (r.Err.IndexOf("dubious ownership", StringComparison.OrdinalIgnoreCase) >= 0)
                    throw new GitException(Git.FailText(new[] { "rev-parse" }, r));
                return null;
            }
            string up = r.Out.Trim().Replace('/', '\\');
            return Path.GetFullPath(Path.Combine(dir, up.Length == 0 ? "." : up)).TrimEnd('\\');
        }

        public const string GitAttributes =
            "# SOLIDWORKS and other CAD files are binary: no line-end changes, no text diff, no merge.\n" +
            "*.[sS][lL][dD][pP][rR][tT] binary\n" +
            "*.[sS][lL][dD][aA][sS][mM] binary\n" +
            "*.[sS][lL][dD][dD][rR][wW] binary\n" +
            "*.[sS][lL][dD][lL][fF][pP] binary\n" +
            "*.[sS][lL][dD][bB][lL][kK] binary\n" +
            "*.[sS][lL][dD][dD][rR][tT] binary\n" +
            "*.[pP][rR][tT][dD][oO][tT] binary\n" +
            "*.[aA][sS][mM][dD][oO][tT] binary\n" +
            "*.[dD][rR][wW][dD][oO][tT] binary\n" +
            "*.[eE][pP][rR][tT] binary\n" +
            "*.[eE][aA][sS][mM] binary\n" +
            "*.[eE][dD][rR][wW] binary\n" +
            "*.[sS][tT][lL] binary\n" +
            "*.[pP][dD][fF] binary\n" +
            "*.[xX][lL][sS][xX] binary\n";

        public const string GitIgnore =
            "# Lock files that SOLIDWORKS makes next to open documents\n" +
            "~$*\n" +
            "# SOLIDWORKS backup and auto-recover files\n" +
            "Backup*of *\n" +
            "AutoRecover*of *\n" +
            "*.swbak\n" +
            "# Windows\n" +
            "Thumbs.db\n" +
            "desktop.ini\n";

        /// <summary>Makes a new repository in dir with the SOLIDWORKS settings files and a first commit.</summary>
        public static GitRepo Init(string dir)
        {
            Git.Must(dir, "init", "-q");
            var repo = new GitRepo(FindRoot(dir) ?? dir);
            var files = new List<string>();
            string attr = Path.Combine(repo.Root, ".gitattributes");
            string ign = Path.Combine(repo.Root, ".gitignore");
            if (!File.Exists(attr)) { File.WriteAllText(attr, GitAttributes, Utf8); files.Add(".gitattributes"); }
            if (!File.Exists(ign)) { File.WriteAllText(ign, GitIgnore, Utf8); files.Add(".gitignore"); }
            if (files.Count > 0)
            {
                var add = new List<string> { "add", "--" };
                add.AddRange(files);
                repo.MustRun(add);
                repo.CommitWithMessage("Start the version history", null);
            }
            return repo;
        }

        public string MustRun(IEnumerable<string> args)
        {
            GitResult r = Git.Run(Root, args);
            if (!r.Ok) throw new GitException(Git.FailText(args, r));
            return r.Out;
        }

        /// <summary>The relative path with "/" separators, or null if fullPath is not in this repository.</summary>
        public string Rel(string fullPath)
        {
            string full;
            try { full = Path.GetFullPath(fullPath); }
            catch (Exception) { return null; }
            if (!full.StartsWith(Root + "\\", StringComparison.OrdinalIgnoreCase)) return null;
            string rel = full.Substring(Root.Length + 1).Replace('\\', '/');
            if (rel.StartsWith(".git/", StringComparison.OrdinalIgnoreCase)) return null;
            return rel;
        }

        public string Full(string rel)
        {
            return Path.Combine(Root, rel.Replace('/', '\\'));
        }

        public bool HasCommits()
        {
            return Git.Run(Root, "rev-parse", "--verify", "-q", "HEAD").Ok;
        }

        public bool HasRemote(string name)
        {
            GitResult r = Git.Run(Root, "remote");
            if (!r.Ok) return false;
            return r.Out.Split('\n').Any(l => l.Trim() == name);
        }

        /// <summary>Adds the files and makes one commit with the files that changed.
        /// Other staged files of the user stay staged and do not go into the commit.</summary>
        public SaveResult SaveVersion(IList<string> rels, string mainRel, string note)
        {
            var result = new SaveResult();
            if (rels.Count == 0) { result.NoChange = true; return result; }

            var add = new List<string> { "add", "--" };
            add.AddRange(rels);
            MustRun(add);

            var diff = new List<string> { "diff", "--cached", "--no-renames", "--name-status", "-z", "--" };
            diff.AddRange(rels);
            string[] parts = MustRun(diff).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i + 1 < parts.Length; i += 2)
            {
                var c = new FileChange();
                c.Status = parts[i][0];
                c.Path = parts[i + 1];
                result.Changes.Add(c);
            }
            if (result.Changes.Count == 0) { result.NoChange = true; return result; }

            result.Subject = MakeSubject(result.Changes, mainRel, note);
            bool first = !HasCommits();
            CommitWithMessage(result.Subject, first ? null : rels);
            result.Hash = MustRun(new[] { "rev-parse", "--short", "HEAD" }).Trim();
            return result;
        }

        static string FileName(string rel)
        {
            int i = rel.LastIndexOf('/');
            return i < 0 ? rel : rel.Substring(i + 1);
        }

        public static string MakeSubject(List<FileChange> changes, string mainRel, string note)
        {
            FileChange main = changes.FirstOrDefault(c => string.Equals(c.Path, mainRel, StringComparison.OrdinalIgnoreCase));
            if (main == null) main = changes[0];
            string name = FileName(main.Path);
            int more = changes.Count - 1;
            note = (note ?? "").Trim();
            string subject;
            if (note.Length > 0) subject = name + ": " + note;
            else if (main.Status == 'D') subject = "Remove " + name;
            else subject = "Save " + name;
            if (more == 1) subject += " (and 1 more file)";
            else if (more > 1) subject += " (and " + more + " more files)";
            return subject;
        }

        /// <summary>Commits with a message from a temporary UTF-8 file.
        /// If onlyPaths is not null, the commit holds only these paths.</summary>
        public void CommitWithMessage(string message, IList<string> onlyPaths)
        {
            string msgFile = Path.GetTempFileName();
            try
            {
                File.WriteAllText(msgFile, message + "\n", Utf8);
                var args = new List<string> { "commit", "-q", "-F", msgFile };
                if (onlyPaths != null)
                {
                    args.Add("--only");
                    args.Add("--");
                    args.AddRange(onlyPaths);
                }
                MustRun(args);
            }
            finally
            {
                try { File.Delete(msgFile); } catch (Exception) { }
            }
        }

        /// <summary>The commits that touch the paths (all commits if paths is null), newest first.
        /// allBranches = true also gives the commits of the other branches, the tags and the server branches.
        /// With paths, git rewrites the parents to the nearest shown commit (--parents), so the tree stays connected.</summary>
        public List<CommitInfo> Log(IList<string> paths, int max, bool allBranches = false)
        {
            var list = new List<CommitInfo>();
            if (!HasCommits()) return list;
            // A merge shows the files that the merged branch brings (the diff to the first parent).
            // With paths, git then also lists merges that do not touch the paths: the loop below removes them.
            var args = new List<string>
            {
                "log", "--max-count=" + max, "--date-order", "--parents", "--raw", "--no-abbrev", "--no-renames",
                "--diff-merges=first-parent", "--decorate=full", "--format=%x1e%H%x1f%P%x1f%at%x1f%an%x1f%D%x1f%s",
            };
            if (allBranches)
            {
                args.Add("--branches");
                args.Add("--tags");
                args.Add("--remotes");
                args.Add("HEAD");
            }
            if (paths != null)
            {
                if (paths.Count == 0) return list;
                args.Add("--");
                args.AddRange(paths);
            }
            string text = MustRun(args);
            foreach (string record in text.Split('\x1e'))
            {
                if (record.Trim().Length == 0) continue;
                string[] lines = record.Split('\n');
                string[] head = lines[0].Split('\x1f');
                if (head.Length < 6) continue;
                var c = new CommitInfo();
                c.Hash = head[0];
                c.Parents = head[1].Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                c.Time = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(long.Parse(head[2])).ToLocalTime();
                c.Author = head[3];
                c.Refs = ParseRefs(head[4]);
                c.Subject = head[5].TrimEnd('\r');
                for (int i = 1; i < lines.Length; i++)
                {
                    string line = lines[i].TrimEnd('\r');
                    if (!line.StartsWith(":")) continue;
                    int tab = line.IndexOf('\t');
                    if (tab < 0) continue;
                    string[] meta = line.Substring(1, tab - 1).Split(' ');
                    if (meta.Length < 5) continue;
                    var f = new FileChange();
                    f.OldSha = meta[2];
                    f.NewSha = meta[3];
                    f.Status = meta[4][0];
                    f.Path = Git.Unquote(line.Substring(tab + 1));
                    if (c.Files.All(x => x.Path != f.Path)) c.Files.Add(f);
                }
                list.Add(c);
            }
            if (paths != null) RemoveEmptyMerges(list);
            return list;
        }

        /// <summary>Removes the versions without a file of the paths: these are merges (after --parents rewrote their
        /// parents, a merge can also have only one parent). The children of a removed version get its parents,
        /// so the tree stays connected.</summary>
        static void RemoveEmptyMerges(List<CommitInfo> list)
        {
            var removed = list.Where(c => c.Files.Count == 0)
                              .ToDictionary(c => c.Hash, c => c.Parents);
            if (removed.Count == 0) return;
            list.RemoveAll(c => removed.ContainsKey(c.Hash));
            foreach (CommitInfo c in list)
            {
                var parents = new List<string>();
                var todo = new Queue<string>(c.Parents);
                var seen = new HashSet<string>();
                while (todo.Count > 0)
                {
                    string p = todo.Dequeue();
                    if (!seen.Add(p)) continue;
                    string[] up;
                    if (removed.TryGetValue(p, out up)) foreach (string u in up) todo.Enqueue(u);
                    else parents.Add(p);
                }
                c.Parents = parents.ToArray();
            }
        }

        /// <summary>The files in the working folder: the tracked files and the new files that git does not ignore.</summary>
        public List<WorkFile> WorkingFiles(IList<string> paths)
        {
            var state = new Dictionary<string, char>(StringComparer.Ordinal);
            var args = new List<string> { "status", "--porcelain=v1", "-z", "--untracked-files=all", "--no-renames" };
            if (paths != null) { args.Add("--"); args.AddRange(paths); }
            string[] entries = MustRun(args).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string e in entries)
            {
                if (e.Length < 4) continue;
                string xy = e.Substring(0, 2);
                string p = e.Substring(3);
                if (xy == "??" || xy[0] == 'A') state[p] = '?';
                else if (xy[1] == 'D' || xy[0] == 'D') state[p] = 'D';
                else state[p] = 'M';
            }

            var list = new List<WorkFile>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (HasCommits())
            {
                var ls = new List<string> { "ls-files", "-z" };
                if (paths != null) { ls.Add("--"); ls.AddRange(paths); }
                foreach (string p in MustRun(ls).Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!seen.Add(p)) continue;
                    char s;
                    if (!state.TryGetValue(p, out s)) s = ' ';
                    if (s == 'D') continue;
                    var w = new WorkFile();
                    w.Path = p;
                    w.State = s;
                    list.Add(w);
                }
            }
            foreach (var kv in state)
            {
                if (kv.Value != '?' || !seen.Add(kv.Key)) continue;
                var w = new WorkFile();
                w.Path = kv.Key;
                w.State = '?';
                list.Add(w);
            }
            return list;
        }

        /// <summary>All files in the tree of a commit.</summary>
        public List<TreeEntry> ListTree(string commit)
        {
            var list = new List<TreeEntry>();
            string text = MustRun(new[] { "ls-tree", "-r", "-z", "--full-tree", commit });
            foreach (string e in text.Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int tab = e.IndexOf('\t');
                if (tab < 0) continue;
                string[] meta = e.Substring(0, tab).Split(' ');
                if (meta.Length < 3 || meta[1] != "blob") continue;
                var t = new TreeEntry();
                t.Sha = meta[2];
                t.Path = e.Substring(tab + 1);
                list.Add(t);
            }
            return list;
        }

        /// <summary>The bytes of one blob.</summary>
        public byte[] ReadBlob(string sha)
        {
            GitResult r = Git.Run(Root, new[] { "cat-file", "blob", sha }, true);
            if (!r.Ok) throw new GitException(Git.FailText(new[] { "cat-file" }, r));
            return r.OutBytes;
        }

        /// <summary>The blob of a path in a commit, or null if the commit does not have the path.</summary>
        public string BlobOf(string commit, string rel)
        {
            GitResult r = Git.Run(Root, "rev-parse", "-q", "--verify", commit + ":" + rel);
            return r.Ok ? r.Out.Trim() : null;
        }

        /// <summary>True if the repository has the object (for example a blob).</summary>
        public bool HasObject(string id)
        {
            return !string.IsNullOrEmpty(id) && id != "-" && Git.Run(Root, "cat-file", "-e", id).Ok;
        }

        /// <summary>Sends the current branch to the remote. Git can ask for a password in its own window.</summary>
        public GitResult Push(string remote)
        {
            return Git.Run(Root, new[] { "push", "-q", remote, "HEAD" }, false, 300000);
        }
    }
}
