// Copies of old versions in the version cache: the project, the version and the file of a copy.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace SolidWorksGit
{
    /// <summary>A copy of an old version that Version History wrote into the version cache:
    /// versions\&lt;project key&gt;\&lt;short hash&gt;\&lt;folders&gt;\&lt;name&gt;@&lt;short hash&gt;.&lt;extension&gt;</summary>
    public sealed class VersionCopy
    {
        /// <summary>The project folder.</summary>
        public string Root;
        /// <summary>The full hash of the version.</summary>
        public string Commit;
        /// <summary>The file in the project, with "/" separators.</summary>
        public string Rel;

        public string Short { get { return Commit.Substring(0, 7); } }

        const string SourceFileName = ".source";

        /// <summary>Writes the project folder and the full hash next to the copies of one version.
        /// Identify reads this file first.</summary>
        public static void WriteSource(string commitFolder, string root, string commit)
        {
            try
            {
                string file = Path.Combine(commitFolder, SourceFileName);
                if (File.Exists(file)) return;
                Directory.CreateDirectory(commitFolder);
                File.WriteAllText(file, root + "\n" + commit + "\n", new UTF8Encoding(false));
            }
            catch (Exception ex)
            {
                Paths.Log("WriteSource: " + ex.Message);
            }
        }

        /// <summary>"folder/upper@a1b2c3d.SLDPRT" + "a1b2c3d" gives "folder/upper.SLDPRT".
        /// Gives null if the name does not end with "@" + shortHash.</summary>
        public static string OriginalName(string versionRel, string shortHash)
        {
            string name = FileKinds.NameOf(versionRel);
            string dir = versionRel.Substring(0, versionRel.Length - name.Length);
            string ext = Path.GetExtension(name);
            string stem = name.Substring(0, name.Length - ext.Length);
            string tail = "@" + shortHash;
            if (stem.Length <= tail.Length || !stem.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) return null;
            return dir + stem.Substring(0, stem.Length - tail.Length) + ext;
        }

        /// <summary>Finds the project, the version and the file of a copy in the version cache.
        /// knownRoots are the project folders of the settings. Identify uses them for copies without the source file
        /// (copies from version 1.1.0). Gives null if the path is not a copy, or if the project or the version is not found.</summary>
        public static VersionCopy Identify(string copyPath, IEnumerable<string> knownRoots)
        {
            if (!Paths.IsInVersionCache(copyPath)) return null;
            string full = Path.GetFullPath(copyPath);
            string[] parts = full.Substring(Paths.VersionsFull.Length + 1).Split('\\');
            if (parts.Length < 3) return null;
            string key = parts[0], shortHash = parts[1];
            string rel = OriginalName(string.Join("/", parts, 2, parts.Length - 2), shortHash);
            if (rel == null) return null;

            string root = null, commit = null;
            try
            {
                string source = Path.Combine(Paths.Versions, key, shortHash, SourceFileName);
                if (File.Exists(source))
                {
                    string[] lines = File.ReadAllLines(source, Encoding.UTF8);
                    if (lines.Length >= 2)
                    {
                        root = lines[0].Trim();
                        commit = lines[1].Trim();
                    }
                }
            }
            catch (Exception) { }

            if (string.IsNullOrEmpty(root) || !Directory.Exists(root) || GitRepo.FindRoot(root) == null)
            {
                root = null;
                foreach (string candidate in knownRoots ?? new string[0])
                {
                    if (string.IsNullOrEmpty(candidate) || !Directory.Exists(candidate)) continue;
                    string found = GitRepo.FindRoot(candidate);
                    if (found == null) continue;
                    if (Paths.RepoKey(found) == key || Paths.RepoKey(new GitRepo(candidate).Root) == key)
                    {
                        root = found;
                        break;
                    }
                }
            }
            if (root == null) return null;

            var repo = new GitRepo(root);
            if (string.IsNullOrEmpty(commit) || !commit.StartsWith(shortHash, StringComparison.OrdinalIgnoreCase))
                commit = repo.ResolveCommit(shortHash);
            if (commit == null || repo.BlobOf(commit, rel) == null) return null;
            return new VersionCopy { Root = repo.Root, Commit = commit, Rel = rel };
        }
    }
}
