// The links between the part files of "Parts and Assembly from Branches" and their branches.
// When a branch gets a new version of the part, the add-in writes the new part file into the folder of the assembly.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace SolidWorksGit
{
    /// <summary>One part file in the folder of an assembly from branches.</summary>
    public sealed class AssemblyLink
    {
        /// <summary>The full path of the part file, for example "C:\Work\Wing - assembly\Upper_shell.SLDPRT".</summary>
        public string Path;
        /// <summary>The file in the project, relative to the project folder.</summary>
        public string Rel;
        public string Branch;
        /// <summary>The git blob of the part that is in the file now.</summary>
        public string Blob;
    }

    /// <summary>The list of links is in the .git folder of the project: it is not part of a version, and each computer has its own.</summary>
    public static class AssemblyLinks
    {
        const string FileName = "solidworks-git-assemblies.txt";

        static string ListFile(GitRepo repo)
        {
            return System.IO.Path.Combine(repo.Root, ".git", FileName);
        }

        public static List<AssemblyLink> Read(GitRepo repo)
        {
            var list = new List<AssemblyLink>();
            string file = ListFile(repo);
            if (!File.Exists(file)) return list;
            foreach (string line in File.ReadAllLines(file, Encoding.UTF8))
            {
                string[] f = line.Split('\t');
                if (f.Length != 4) continue;
                list.Add(new AssemblyLink { Path = f[0], Rel = f[1], Branch = f[2], Blob = f[3] });
            }
            return list;
        }

        static void Write(GitRepo repo, List<AssemblyLink> links)
        {
            string file = ListFile(repo);
            // An empty list stays as a file: the add-in does not look for an old folder again (see Adopt).
            File.WriteAllLines(file, links.Select(l => l.Path + "\t" + l.Rel + "\t" + l.Branch + "\t" + l.Blob), new UTF8Encoding(false));
        }

        /// <summary>Adds the written part files. A link with the same path goes away.</summary>
        public static void Record(GitRepo repo, string rel, IList<BranchPart> plan, IList<string> paths)
        {
            if (!Directory.Exists(System.IO.Path.Combine(repo.Root, ".git"))) return;
            var links = Read(repo);
            for (int i = 0; i < plan.Count; i++)
            {
                string p = System.IO.Path.GetFullPath(paths[i]);
                links.RemoveAll(l => string.Equals(l.Path, p, StringComparison.OrdinalIgnoreCase));
                string blob = repo.BlobOf("refs/heads/" + plan[i].Branch, rel);
                if (blob != null) links.Add(new AssemblyLink { Path = p, Rel = rel, Branch = plan[i].Branch, Blob = blob });
            }
            Write(repo, links);
        }

        /// <summary>The links whose branch has another version of the part now. The links of deleted
        /// part files go away from the list. A deleted branch or a branch without the part keeps its link.</summary>
        public static List<AssemblyLink> Stale(GitRepo repo)
        {
            if (!File.Exists(ListFile(repo))) Adopt(repo);
            var links = Read(repo);
            if (links.Count == 0) return links;
            int before = links.Count;
            links.RemoveAll(l => !File.Exists(l.Path));
            if (links.Count != before) Write(repo, links);
            var stale = new List<AssemblyLink>();
            foreach (AssemblyLink l in links)
            {
                string blob = repo.BlobOf("refs/heads/" + l.Branch, l.Rel);
                if (blob != null && blob != l.Blob) stale.Add(l);
            }
            return stale;
        }

        /// <summary>Writes the newest version of the branch into the part file and records it.
        /// write gets the path and the bytes. It returns false if the file stays as it is.</summary>
        public static bool Update(GitRepo repo, AssemblyLink link, Func<string, byte[], bool> write)
        {
            string blob = repo.BlobOf("refs/heads/" + link.Branch, link.Rel);
            if (blob == null || blob == link.Blob) return false;
            if (!write(link.Path, repo.ReadBlob(blob))) return false;
            var links = Read(repo);
            foreach (AssemblyLink l in links)
                if (string.Equals(l.Path, link.Path, StringComparison.OrdinalIgnoreCase)) l.Blob = blob;
            Write(repo, links);
            link.Blob = blob;
            return true;
        }

        /// <summary>One time for each project: links the part files of an assembly folder from version 1.3 to 1.4.3,
        /// which did not record the links. The folder is the default folder, and the file names are the branch names.
        /// A file with bytes that the project does not have gets the newest version of its branch.</summary>
        public static void Adopt(GitRepo repo)
        {
            if (!Directory.Exists(System.IO.Path.Combine(repo.Root, ".git"))) return;
            var links = new List<AssemblyLink>();
            string folder = PartsAssembly.DefaultFolder(repo);
            if (Directory.Exists(folder))
            {
                foreach (string rel in BranchExport.PartFiles(repo))
                {
                    foreach (BranchPart bp in BranchExport.PlanNames(BranchExport.BranchesWith(repo, rel), "", System.IO.Path.GetExtension(rel)))
                    {
                        string p = System.IO.Path.GetFullPath(System.IO.Path.Combine(folder, bp.FileName));
                        if (!File.Exists(p) || links.Any(l => string.Equals(l.Path, p, StringComparison.OrdinalIgnoreCase))) continue;
                        string blob = FileBlob(p);
                        if (!repo.HasObject(blob)) blob = "-";
                        links.Add(new AssemblyLink { Path = p, Rel = rel, Branch = bp.Branch, Blob = blob });
                    }
                }
            }
            Write(repo, links);
        }

        /// <summary>The git blob ID of a file, also of a file that SOLIDWORKS has open.</summary>
        public static string FileBlob(string path)
        {
            byte[] bytes;
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var ms = new MemoryStream())
            {
                fs.CopyTo(ms);
                bytes = ms.ToArray();
            }
            using (var sha = System.Security.Cryptography.SHA1.Create())
            {
                byte[] head = Encoding.ASCII.GetBytes("blob " + bytes.Length + "\0");
                sha.TransformBlock(head, 0, head.Length, null, 0);
                sha.TransformFinalBlock(bytes, 0, bytes.Length);
                return string.Concat(sha.Hash.Select(x => x.ToString("x2")));
            }
        }

        /// <summary>The part files of the branch follow its new name.</summary>
        public static void RenameBranch(GitRepo repo, string oldName, string newName)
        {
            var links = Read(repo);
            if (!links.Any(l => l.Branch == oldName)) return;
            foreach (AssemblyLink l in links)
                if (l.Branch == oldName) l.Branch = newName;
            Write(repo, links);
        }

        /// <summary>The plain file write for a part file that SOLIDWORKS does not have open.</summary>
        public static bool WriteFile(string path, byte[] bytes)
        {
            if (File.Exists(path)) File.SetAttributes(path, FileAttributes.Normal);
            File.WriteAllBytes(path, bytes);
            return true;
        }
    }
}
