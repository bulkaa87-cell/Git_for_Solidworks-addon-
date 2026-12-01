// Parts from branches: one file for each branch in a folder, for an assembly of the parts of all branches.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SolidWorksGit
{
    /// <summary>The file of one branch in the folder of the parts.</summary>
    public sealed class BranchPart
    {
        public string Branch;
        /// <summary>The file name in the folder, for example "Upper_shell.SLDPRT".</summary>
        public string FileName;
    }

    public static class BranchExport
    {
        /// <summary>The SOLIDWORKS parts in the newest versions of the branches, as relative paths.
        /// The part that most branches have comes first.</summary>
        public static List<string> PartFiles(GitRepo repo)
        {
            var count = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (BranchInfo b in repo.Branches())
            {
                foreach (TreeEntry t in repo.ListTree(b.Hash))
                {
                    if (!FileKinds.IsPart(t.Path)) continue;
                    int n;
                    count.TryGetValue(t.Path, out n);
                    count[t.Path] = n + 1;
                }
            }
            return count.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase).Select(kv => kv.Key).ToList();
        }

        /// <summary>The branches whose newest version has the file. The current branch comes first.</summary>
        public static List<string> BranchesWith(GitRepo repo, string rel)
        {
            return repo.Branches()
                .Where(b => repo.BlobOf(b.Hash, rel) != null)
                .OrderByDescending(b => b.IsCurrent)
                .Select(b => b.Name)
                .ToList();
        }

        /// <summary>A file name from a text. The characters that Windows or SOLIDWORKS do not accept
        /// ("/", "\", ":", "*", "?", quotes, "&lt;", "&gt;", "|" and "@") become "_".</summary>
        public static string SafeFileName(string text)
        {
            var bad = new HashSet<char>(Path.GetInvalidFileNameChars()) { '@' };
            var sb = new StringBuilder();
            foreach (char ch in (text ?? "").Trim()) sb.Append(bad.Contains(ch) ? '_' : ch);
            string s = sb.ToString().Trim().TrimEnd('.', ' ');
            return s.Length == 0 ? "part" : s;
        }

        /// <summary>The file name of the part of each branch: prefix + branch name + extension.
        /// Two equal names get "_2", "_3" and so on.</summary>
        public static List<BranchPart> PlanNames(IList<string> branches, string prefix, string extension)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var list = new List<BranchPart>();
            foreach (string b in branches)
            {
                string stem = SafeFileName((prefix ?? "") + b);
                string name = stem + extension;
                for (int i = 2; !used.Add(name); i++) name = stem + "_" + i + extension;
                list.Add(new BranchPart { Branch = b, FileName = name });
            }
            return list;
        }

        /// <summary>The file name of the assembly: prefix + name + ".SLDASM". The default name is "assembly".</summary>
        public static string AssemblyFileName(string prefix, string name)
        {
            name = (name ?? "").Trim();
            if (name.EndsWith(".sldasm", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 7);
            return SafeFileName((prefix ?? "") + (name.Length == 0 ? "assembly" : name)) + ".SLDASM";
        }

        /// <summary>Writes the file of each branch into the folder. progress gets the number of written files.
        /// Returns the full paths.</summary>
        public static List<string> WriteParts(GitRepo repo, string rel, IList<BranchPart> plan, string folder, Action<int> progress)
        {
            Directory.CreateDirectory(folder);
            var paths = new List<string>();
            for (int i = 0; i < plan.Count; i++)
            {
                string sha = repo.BlobOf("refs/heads/" + plan[i].Branch, rel);
                if (sha == null) throw new GitException("Branch '" + plan[i].Branch + "' does not have the file " + rel + ".");
                string target = Path.Combine(folder, plan[i].FileName);
                if (File.Exists(target)) File.SetAttributes(target, FileAttributes.Normal);
                File.WriteAllBytes(target, repo.ReadBlob(sha));
                paths.Add(target);
                if (progress != null) progress(i + 1);
            }
            return paths;
        }
    }
}
