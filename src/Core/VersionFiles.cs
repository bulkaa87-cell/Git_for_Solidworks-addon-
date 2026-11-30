// File work for old versions that needs no SOLIDWORKS: find the copy of a reference, restore a version.
using System;
using System.Collections.Generic;
using System.IO;

namespace SolidWorksGit
{
    public static class VersionFiles
    {
        /// <summary>Finds the copy with the same file name. If there are more, it takes the copy
        /// whose relative path is the end of the stored reference.</summary>
        public static string FindCopy(string reference, Dictionary<string, string> copies)
        {
            string name = Path.GetFileName(reference);
            string norm = reference.Replace('\\', '/');
            string best = null;
            int bestScore = -1;
            foreach (var kv in copies)
            {
                if (!string.Equals(FileKinds.NameOf(kv.Key), name, StringComparison.OrdinalIgnoreCase)) continue;
                int score = norm.EndsWith("/" + kv.Key, StringComparison.OrdinalIgnoreCase) ? kv.Key.Length : 0;
                if (score > bestScore)
                {
                    best = kv.Value;
                    bestScore = score;
                }
            }
            return best;
        }

        /// <summary>Makes an old version the current file. First it saves the current file as a version.
        /// isOpen tells if SOLIDWORKS has the file open (then the restore stops).</summary>
        public static bool Restore(GitRepo repo, IUserUi ui, CommitInfo commit, FileChange file, Func<string, bool> isOpen)
        {
            string full = repo.Full(file.Path);
            string name = FileKinds.NameOf(file.Path);
            if (isOpen != null && isOpen(full))
            {
                ui.Info("Close " + name + " in SOLIDWORKS first. Also close the assemblies and drawings that use it. Then try again.");
                return false;
            }
            if (File.Exists(full))
                repo.SaveVersion(new[] { file.Path }, file.Path, "before the restore of version " + commit.Short);

            byte[] bytes = repo.ReadBlob(file.ShowSha);
            if (File.Exists(full)) File.SetAttributes(full, FileAttributes.Normal);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllBytes(full, bytes);

            SaveResult r = repo.SaveVersion(new[] { file.Path }, file.Path,
                "restore version " + commit.Short + " of " + commit.Time.ToString("yyyy-MM-dd HH:mm"));
            if (r.NoChange)
            {
                ui.Info(name + " is already the same as version " + commit.Short + ".");
                return false;
            }
            ui.Status("Git: " + name + " is now the same as version " + commit.Short + " (new version " + r.Hash + ").");
            return true;
        }
    }
}
