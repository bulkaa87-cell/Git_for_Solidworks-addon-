// Branches, merges, tags, repository settings and the remote server.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SolidWorksGit
{
    public sealed class BranchInfo
    {
        public string Name;
        public string Hash;
        public bool IsCurrent;
        public DateTime Time;
        public string Subject;

        public override string ToString() { return Name; }
    }

    public sealed class TagInfo
    {
        public string Name;
        public string Hash;
    }

    /// <summary>A file that both branches changed. The two blobs give the two pictures.</summary>
    public sealed class ConflictInfo
    {
        public string Path;
        public string OursSha;     // null if the current branch deleted the file
        public string TheirsSha;   // null if the other branch deleted the file
    }

    public sealed class MergeResult
    {
        public bool UpToDate;
        public string Hash;
        public List<ConflictInfo> Conflicts = new List<ConflictInfo>();
    }

    public sealed partial class GitRepo
    {
        /// <summary>Reads %D of "git log --decorate=full".</summary>
        public static List<RefLabel> ParseRefs(string decoration)
        {
            var list = new List<RefLabel>();
            if (string.IsNullOrEmpty(decoration)) return list;
            foreach (string raw in decoration.Split(new[] { ", " }, StringSplitOptions.RemoveEmptyEntries))
            {
                string d = raw.Trim();
                if (d.StartsWith("HEAD -> "))
                {
                    list.Insert(0, new RefLabel { Name = Short(d.Substring(8)), Kind = "current" });
                }
                else if (d == "HEAD")
                {
                    list.Insert(0, new RefLabel { Name = "HEAD", Kind = "detached" });
                }
                else if (d.StartsWith("tag: "))
                {
                    list.Add(new RefLabel { Name = Short(d.Substring(5)), Kind = "tag" });
                }
                else if (d.StartsWith("refs/heads/"))
                {
                    list.Add(new RefLabel { Name = d.Substring(11), Kind = "branch" });
                }
                else if (d.StartsWith("refs/remotes/"))
                {
                    if (d.EndsWith("/HEAD")) continue;
                    list.Add(new RefLabel { Name = d.Substring(13), Kind = "remote" });
                }
            }
            return list;
        }

        static string Short(string refName)
        {
            if (refName.StartsWith("refs/heads/")) return refName.Substring(11);
            if (refName.StartsWith("refs/tags/")) return refName.Substring(10);
            if (refName.StartsWith("refs/remotes/")) return refName.Substring(13);
            return refName;
        }

        /// <summary>The current branch, or null if HEAD is not on a branch.</summary>
        public string CurrentBranch()
        {
            GitResult r = Git.Run(Root, "symbolic-ref", "--short", "-q", "HEAD");
            return r.Ok ? r.Out.Trim() : null;
        }

        public string HeadHash()
        {
            GitResult r = Git.Run(Root, "rev-parse", "-q", "--verify", "HEAD");
            return r.Ok ? r.Out.Trim() : null;
        }

        public List<BranchInfo> Branches()
        {
            var list = new List<BranchInfo>();
            string text = MustRun(new[] { "for-each-ref", "refs/heads",
                "--format=%(refname:short)%1f%(objectname)%1f%(HEAD)%1f%(committerdate:unix)%1f%(subject)" });
            foreach (string line in text.Split('\n'))
            {
                string[] f = line.TrimEnd('\r').Split('\x1f');
                if (f.Length < 5 || f[0].Length == 0) continue;
                long t;
                long.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out t);
                list.Add(new BranchInfo
                {
                    Name = f[0],
                    Hash = f[1],
                    IsCurrent = f[2].Trim() == "*",
                    Time = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(t).ToLocalTime(),
                    Subject = f[4],
                });
            }
            return list;
        }

        /// <summary>Gives null if the name is a good new branch name, else the reason.</summary>
        public string CheckNewBranchName(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return "Type a name.";
            if (!Git.Run(Root, "check-ref-format", "--branch", name).Ok)
                return "Git does not accept this name. Do not use spaces, \"..\", \"~\", \"^\", \":\", \"?\", \"*\", \"[\" or \"\\\".";
            if (Branches().Any(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase)))
                return "A branch with this name exists already.";
            return null;
        }

        /// <summary>A free branch name from a text: "Part 1 (copy)-a1b2c3d" gives "Part-1-copy-a1b2c3d".
        /// If the name exists, it adds "-2", "-3" and so on.</summary>
        public string SuggestBranchName(string text)
        {
            var sb = new StringBuilder();
            foreach (char ch in text ?? "")
                sb.Append(char.IsLetterOrDigit(ch) || ch == '_' || ch == '-' || ch == '.' ? ch : '-');
            string name = Regex.Replace(sb.ToString(), "[-.]{2,}", "-").Trim('-', '.');
            if (name.Length == 0) name = "branch";
            string candidate = name;
            for (int i = 2; i < 100 && CheckNewBranchName(candidate) != null; i++)
                candidate = name + "-" + i;
            return candidate;
        }

        /// <summary>The full hash of a version (a short hash, a branch or a tag), or null.</summary>
        public string ResolveCommit(string rev)
        {
            if (string.IsNullOrEmpty(rev)) return null;
            GitResult r = Git.Run(Root, "rev-parse", "-q", "--verify", rev + "^{commit}");
            return r.Ok ? r.Out.Trim() : null;
        }

        public void CreateBranch(string name, string startHash)
        {
            MustRun(new[] { "branch", name.Trim(), string.IsNullOrEmpty(startHash) ? "HEAD" : startHash });
        }

        /// <summary>Changes the files in the folder to the newest version of the branch.
        /// The caller first closes the documents and saves the changes as a version.</summary>
        public void SwitchBranch(string name)
        {
            MustRun(new[] { "switch", "-q", name });
        }

        public void RenameBranch(string oldName, string newName)
        {
            MustRun(new[] { "branch", "-m", oldName, newName.Trim() });
            AssemblyLinks.RenameBranch(this, oldName, newName.Trim());
        }

        /// <summary>Deletes a branch. Without force, git refuses a branch whose versions are not merged.</summary>
        public GitResult DeleteBranch(string name, bool force)
        {
            return Git.Run(Root, "branch", force ? "-D" : "-d", name);
        }

        /// <summary>Tracked files with changes that are not in a version yet.</summary>
        public List<string> ChangedTrackedFiles()
        {
            var list = new List<string>();
            string text = MustRun(new[] { "status", "--porcelain=v1", "-z", "-uno", "--no-renames" });
            foreach (string e in text.Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (e.Length > 3) list.Add(e.Substring(3));
            }
            return list;
        }

        /// <summary>Makes one version of all changed tracked files. Returns the short hash, or null if nothing changed.</summary>
        public string SaveAllChanges(string subject)
        {
            MustRun(new[] { "add", "-u" });
            if (Git.Run(Root, "diff", "--cached", "--quiet").Ok) return null;
            CommitWithMessage(subject, null);
            return MustRun(new[] { "rev-parse", "--short", "HEAD" }).Trim();
        }

        /// <summary>Makes one version of all changed, new and deleted files (git add -A; the ignore list applies).
        /// Returns the short hash, or null if nothing changed.</summary>
        public string SaveEverything(string note)
        {
            MustRun(new[] { "add", "-A" });
            string names = MustRun(new[] { "diff", "--cached", "--name-only", "-z" });
            int count = names.Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries).Length;
            if (count == 0) return null;
            note = (note ?? "").Trim();
            string subject = "Save " + count + (count == 1 ? " file" : " files") + (note.Length > 0 ? ": " + note : "");
            CommitWithMessage(subject, null);
            return MustRun(new[] { "rev-parse", "--short", "HEAD" }).Trim();
        }

        public bool MergeInProgress()
        {
            return Git.Run(Root, "rev-parse", "-q", "--verify", "MERGE_HEAD").Ok;
        }

        /// <summary>Merges a branch into the current branch with a merge commit.
        /// If both branches changed the same file, the result has the conflicts and the merge stays open.</summary>
        public MergeResult Merge(string branch, bool allowFastForward = false)
        {
            var result = new MergeResult();
            GitResult r = Git.Run(Root, "merge", allowFastForward ? "--ff" : "--no-ff", "--no-commit", branch);
            if (r.Ok && (r.Out + r.Err).IndexOf("Already up to date", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                result.UpToDate = true;
                return result;
            }
            if (r.Ok && !MergeInProgress())
            {
                // A fast-forward: git moved the branch, there is nothing to commit.
                result.Hash = MustRun(new[] { "rev-parse", "--short", "HEAD" }).Trim();
                return result;
            }
            result.Conflicts = Conflicts();
            if (result.Conflicts.Count > 0) return result;
            if (!r.Ok) throw new GitException(Git.FailText(new[] { "merge" }, r));
            string current = CurrentBranch() ?? "HEAD";
            CommitWithMessage("Merge branch '" + branch + "' into " + current, null);
            result.Hash = MustRun(new[] { "rev-parse", "--short", "HEAD" }).Trim();
            return result;
        }

        /// <summary>The files with a conflict, from the stages in the index (2 = ours, 3 = theirs).</summary>
        public List<ConflictInfo> Conflicts()
        {
            var map = new Dictionary<string, ConflictInfo>(StringComparer.Ordinal);
            string text = MustRun(new[] { "ls-files", "-u", "-z" });
            foreach (string e in text.Split(new[] { '\0' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int tab = e.IndexOf('\t');
                if (tab < 0) continue;
                string[] meta = e.Substring(0, tab).Split(' ');
                if (meta.Length < 3) continue;
                string path = e.Substring(tab + 1);
                ConflictInfo c;
                if (!map.TryGetValue(path, out c)) map[path] = c = new ConflictInfo { Path = path };
                if (meta[2] == "2") c.OursSha = meta[1];
                if (meta[2] == "3") c.TheirsSha = meta[1];
            }
            return map.Values.OrderBy(c => c.Path, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>Keeps one side of a conflict: the file of the current branch, or the file of the other branch.</summary>
        public void Resolve(ConflictInfo c, bool takeTheirs)
        {
            string sha = takeTheirs ? c.TheirsSha : c.OursSha;
            if (sha == null)
            {
                MustRun(new[] { "rm", "-q", "--", c.Path });
                return;
            }
            MustRun(new[] { "checkout", takeTheirs ? "--theirs" : "--ours", "--", c.Path });
            MustRun(new[] { "add", "--", c.Path });
        }

        public string FinishMerge(string message)
        {
            if (Conflicts().Count > 0) throw new GitException("Some files still have a conflict. Select a version for each file.");
            CommitWithMessage(message, null);
            return MustRun(new[] { "rev-parse", "--short", "HEAD" }).Trim();
        }

        public void AbortMerge()
        {
            MustRun(new[] { "merge", "--abort" });
        }

        public string MergeMessage(string branch)
        {
            return "Merge branch '" + branch + "' into " + (CurrentBranch() ?? "HEAD");
        }

        /// <summary>The name of the branch that an open merge brings, or null.</summary>
        public string MergeHeadName()
        {
            GitResult r = Git.Run(Root, "name-rev", "--name-only", "--no-undefined", "--refs=refs/heads/*", "--refs=refs/remotes/*",
                                  "--exclude=*/HEAD", "MERGE_HEAD");
            if (!r.Ok) return null;
            string n = r.Out.Trim();
            int tilde = n.IndexOfAny(new[] { '~', '^' });
            if (tilde > 0) n = n.Substring(0, tilde);
            return n.StartsWith("remotes/") ? n.Substring(8) : n;
        }

        /// <summary>Sends all branches and milestones to the remote.</summary>
        public GitResult PushAll(string remote)
        {
            GitResult r = Git.Run(Root, new[] { "push", "-q", "--all", remote }, false, 600000);
            if (!r.Ok) return r;
            return Git.Run(Root, new[] { "push", "-q", "--tags", remote }, false, 600000);
        }

        /// <summary>Gets the new versions from the remote (git fetch). The files in the folder do not change.</summary>
        public GitResult Fetch(string remote)
        {
            return Git.Run(Root, new[] { "fetch", "-q", "--prune", remote }, false, 600000);
        }

        /// <summary>True if the remote has a branch with this name (after a fetch).</summary>
        public bool HasRemoteBranch(string remote, string branch)
        {
            return Git.Run(Root, "rev-parse", "-q", "--verify", "refs/remotes/" + remote + "/" + branch).Ok;
        }

        /// <summary>The number of versions in 'from' that 'to' does not have.</summary>
        public int CountMissing(string from, string to)
        {
            GitResult r = Git.Run(Root, "rev-list", "--count", to + ".." + from);
            int n;
            return r.Ok && int.TryParse(r.Out.Trim(), out n) ? n : 0;
        }

        public List<TagInfo> Tags()
        {
            var list = new List<TagInfo>();
            string text = MustRun(new[] { "for-each-ref", "refs/tags", "--format=%(refname:short)%1f%(objectname)%1f%(*objectname)" });
            foreach (string line in text.Split('\n'))
            {
                string[] f = line.TrimEnd('\r').Split('\x1f');
                if (f.Length < 3 || f[0].Length == 0) continue;
                list.Add(new TagInfo { Name = f[0], Hash = f[2].Length > 0 ? f[2] : f[1] });
            }
            return list;
        }

        public string CheckNewTagName(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return "Type a name.";
            if (!Git.Run(Root, "check-ref-format", "refs/tags/" + name).Ok)
                return "Git does not accept this name. Do not use spaces, \"..\", \"~\", \"^\", \":\", \"?\", \"*\", \"[\" or \"\\\".";
            if (Tags().Any(t => t.Name == name)) return "A milestone with this name exists already.";
            return null;
        }

        public void CreateTag(string name, string hash, string message)
        {
            if (string.IsNullOrWhiteSpace(message)) MustRun(new[] { "tag", name.Trim(), hash });
            else MustRun(new[] { "tag", "-a", name.Trim(), "-m", message.Trim(), hash });
        }

        public void DeleteTag(string name)
        {
            MustRun(new[] { "tag", "-d", name });
        }

        /// <summary>Why a version cannot go away from the history, or null.</summary>
        public string CannotDeleteVersion(string commit)
        {
            string full = ResolveCommit(commit);
            if (full == null) return "Version " + commit + " is not in this project.";
            string shortHash = full.Substring(0, 7);
            if (CurrentBranch() == null) return "Switch to a branch first.";
            if (MergeInProgress()) return "A merge is not finished. In the Branch menu, click Continue Open Merge or Cancel Open Merge.";
            string[] parents = ParentsOf(full);
            if (parents.Length == 0) return "Version " + shortHash + " is the first version of the history. It cannot go away.";
            if (parents.Length > 1) return "Version " + shortHash + " is a merge of two branches. A merge version cannot go away.";
            string tags = MustRun(new[] { "tag", "--points-at", full }).Trim();
            if (tags.Length > 0)
                return "Version " + shortHash + " has the milestone '" + tags.Split('\n')[0].Trim() + "'. Delete the milestone first (right-click the version).";
            string remote = MustRun(new[] { "branch", "-r", "--contains", full }).Trim();
            if (remote.Length > 0)
                return "Version " + shortHash + " is on the server already (" + remote.Split('\n')[0].Trim() + "). " +
                       "Other people can have it, thus the add-in does not delete it.";
            return null;
        }

        /// <summary>The branches that end with this version and have no own version after the delete: each then
        /// shows only versions that another branch has too. The current branch is never in the list. If no other
        /// branch has the version before, one of the branches stays (the current branch, else the first name).</summary>
        public List<string> BranchesEmptyAfterDelete(string commit)
        {
            var result = new List<string>();
            string target = ResolveCommit(commit);
            if (target == null) return result;
            string[] parents = ParentsOf(target);
            if (parents.Length != 1) return result;
            List<string> ending = BranchNames("--points-at", target);
            if (ending.Count == 0) return result;
            string current = CurrentBranch();
            bool parentElsewhere = BranchNames("--contains", parents[0]).Any(b => !ending.Contains(b));
            string keep = parentElsewhere ? null : (ending.Contains(current) ? current : ending[0]);
            foreach (string b in ending)
                if (b != keep && b != current) result.Add(b);
            return result;
        }

        /// <summary>The empty branches: each version of such a branch is in another branch too, thus the branch has
        /// no own version. Two branches that end with the same version are both empty.</summary>
        public HashSet<string> EmptyBranches()
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            List<BranchInfo> all = Branches();
            if (all.Count < 2) return result;
            foreach (BranchInfo b in all)
            {
                var args = new List<string> { "rev-list", "-n", "1", b.Hash };
                args.AddRange(all.Where(o => o.Name != b.Name).Select(o => "^" + o.Hash).Distinct());
                if (MustRun(args).Trim().Length == 0) result.Add(b.Name);
            }
            return result;
        }

        List<string> BranchNames(string filter, string commit)
        {
            return MustRun(new[] { "for-each-ref", filter, commit, "--format=%(refname:short)", "refs/heads" })
                .Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).OrderBy(l => l, StringComparer.OrdinalIgnoreCase).ToList();
        }

        string[] ParentsOf(string full)
        {
            string[] parts = MustRun(new[] { "rev-list", "--parents", "-n", "1", full }).Trim()
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            return parts.Skip(1).ToArray();
        }

        /// <summary>Deletes a version from the history. Each later version keeps its own files: git writes the same
        /// snapshot again with a new parent. Thus only this version goes away. The branches and the milestones of the
        /// later versions move to the new versions. A branch that ends with this version moves to the version before it.
        /// The files in the folder do not change. Returns the number of later versions that git wrote again.</summary>
        public int DeleteVersion(string commit)
        {
            string why = CannotDeleteVersion(commit);
            if (why != null) throw new GitException(why);
            string target = ResolveCommit(commit);
            string parent = ParentsOf(target)[0];

            // The branches and the milestones that have the version in their history: name, object, type, commit.
            var refs = new List<string[]>();
            string text = MustRun(new[] { "for-each-ref", "--contains", target,
                "--format=%(refname)%1f%(objectname)%1f%(objecttype)%1f%(*objectname)", "refs/heads", "refs/tags" });
            foreach (string line in text.Split('\n'))
            {
                string[] f = line.TrimEnd('\r').Split('\x1f');
                if (f.Length < 4 || f[0].Length == 0) continue;
                refs.Add(new[] { f[0], f[1], f[2], f[2] == "tag" ? f[3] : f[1] });
            }

            // The later versions, parents first. Each keeps its snapshot (tree), author, dates and note.
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { { target, parent } };
            int count = 0;
            List<string> tips = refs.Select(r => r[3]).Where(t => !string.Equals(t, target, StringComparison.OrdinalIgnoreCase)).Distinct().ToList();
            if (tips.Count > 0)
            {
                var args = new List<string> { "rev-list", "--topo-order", "--reverse", "--parents", "--ancestry-path" };
                args.AddRange(tips);
                args.Add("^" + target);
                foreach (string line in MustRun(args).Split('\n'))
                {
                    string[] parts = line.Trim().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length == 0) continue;
                    var parents = new List<string>();
                    foreach (string p in parts.Skip(1))
                    {
                        string np;
                        if (!map.TryGetValue(p, out np)) np = p;
                        if (!parents.Contains(np, StringComparer.OrdinalIgnoreCase)) parents.Add(np);
                    }
                    map[parts[0]] = CopyCommit(parts[0], parents);
                    count++;
                }
            }

            // Move the branches and the milestones.
            string head = CurrentBranch();
            bool headMoved = false;
            foreach (string[] r in refs)
            {
                string to;
                if (!map.TryGetValue(r[3], out to)) continue;
                if (r[2] == "tag")
                {
                    // A milestone with a note (an annotated tag): git makes it again on the new version.
                    string name = r[0].Substring("refs/tags/".Length);
                    string note = MustRun(new[] { "tag", "-l", "--format=%(contents)", name });
                    WithMessageFile(note, file => MustRun(new[] { "tag", "-f", "-a", name, "-F", file, to }));
                }
                else
                {
                    MustRun(new[] { "update-ref", "-m", "delete version " + target.Substring(0, 7), r[0], to, r[1] });
                }
                if (head != null && r[0] == "refs/heads/" + head) headMoved = true;
            }
            // The index follows the new HEAD. The files in the folder stay as they are.
            if (headMoved) MustRun(new[] { "reset", "-q" });
            return count;
        }

        /// <summary>Writes a commit again with other parents: the same tree, author, committer, dates and message.</summary>
        string CopyCommit(string commit, IList<string> parents)
        {
            string raw = MustRun(new[] { "cat-file", "commit", commit });
            int split = raw.IndexOf("\n\n", StringComparison.Ordinal);
            string headers = split < 0 ? raw : raw.Substring(0, split);
            string message = split < 0 ? "" : raw.Substring(split + 2);
            string tree = null;
            var env = new Dictionary<string, string>();
            foreach (string h in headers.Split('\n'))
            {
                if (h.StartsWith("tree ")) tree = h.Substring(5).Trim();
                else if (h.StartsWith("author ")) Person(h.Substring(7), "AUTHOR", env);
                else if (h.StartsWith("committer ")) Person(h.Substring(10), "COMMITTER", env);
            }
            if (tree == null) throw new GitException("Git cannot read version " + commit + ".");
            string result = null;
            WithMessageFile(message, file =>
            {
                var args = new List<string> { "commit-tree", tree };
                foreach (string p in parents)
                {
                    args.Add("-p");
                    args.Add(p);
                }
                args.Add("-F");
                args.Add(file);
                GitResult r = Git.Run(Root, args, false, 120000, env);
                if (!r.Ok) throw new GitException(Git.FailText(args, r));
                result = r.Out.Trim();
                return result;
            });
            return result;
        }

        /// <summary>"Name &lt;mail&gt; 1733000000 +0100" gives GIT_AUTHOR_NAME, GIT_AUTHOR_EMAIL and GIT_AUTHOR_DATE
        /// (or the COMMITTER values).</summary>
        static void Person(string value, string who, Dictionary<string, string> env)
        {
            int lt = value.IndexOf('<'), gt = value.LastIndexOf('>');
            if (lt < 0 || gt < lt) return;
            env["GIT_" + who + "_NAME"] = value.Substring(0, lt).Trim();
            env["GIT_" + who + "_EMAIL"] = value.Substring(lt + 1, gt - lt - 1);
            env["GIT_" + who + "_DATE"] = value.Substring(gt + 1).Trim();
        }

        static void WithMessageFile(string message, Func<string, string> action)
        {
            string file = Path.GetTempFileName();
            try
            {
                File.WriteAllText(file, message, new UTF8Encoding(false));
                action(file);
            }
            finally
            {
                try { File.Delete(file); } catch (Exception) { }
            }
        }

        /// <summary>A value of the settings of this repository only (git config --local), or null.</summary>
        public string GetLocalConfig(string key)
        {
            GitResult r = Git.Run(Root, "config", "--local", "--get", key);
            return r.Ok ? r.Out.Trim() : null;
        }

        /// <summary>The value that git uses (local, then global, then system), or null.</summary>
        public string GetConfig(string key)
        {
            GitResult r = Git.Run(Root, "config", "--get", key);
            return r.Ok ? r.Out.Trim() : null;
        }

        /// <summary>Sets a value for this repository only. An empty value removes it.</summary>
        public void SetLocalConfig(string key, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                if (GetLocalConfig(key) != null) MustRun(new[] { "config", "--local", "--unset", key });
            }
            else
            {
                MustRun(new[] { "config", "--local", key, value.Trim() });
            }
        }

        public string RemoteUrl(string name)
        {
            GitResult r = Git.Run(Root, "remote", "get-url", name);
            return r.Ok ? r.Out.Trim() : null;
        }

        /// <summary>Adds, changes or (with an empty url) removes a remote.</summary>
        public void SetRemoteUrl(string name, string url)
        {
            url = (url ?? "").Trim();
            bool has = HasRemote(name);
            if (url.Length == 0)
            {
                if (has) MustRun(new[] { "remote", "remove", name });
                return;
            }
            MustRun(has ? new[] { "remote", "set-url", name, url } : new[] { "remote", "add", name, url });
        }

        /// <summary>Asks the server for its branches. The result tells if the address and the login are correct.</summary>
        public GitResult TestRemote(string name)
        {
            return Git.Run(Root, new[] { "ls-remote", "--heads", name }, false, 60000);
        }

        public string GitDir()
        {
            string d = MustRun(new[] { "rev-parse", "--git-dir" }).Trim().Replace('/', '\\');
            return Path.IsPathRooted(d) ? d : Path.Combine(Root, d);
        }

        /// <summary>The size of the history on disk (the .git folder) in bytes.</summary>
        public long HistorySize()
        {
            try
            {
                return new DirectoryInfo(GitDir()).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
            }
            catch (Exception)
            {
                return -1;
            }
        }

        /// <summary>Packs the history to use less disk space (git gc).</summary>
        public GitResult CleanUp()
        {
            return Git.Run(Root, new[] { "gc", "--quiet" }, false, 600000);
        }

        public int CommitCount()
        {
            GitResult r = Git.Run(Root, "rev-list", "--count", "--all");
            int n;
            return r.Ok && int.TryParse(r.Out.Trim(), out n) ? n : 0;
        }
    }
}
