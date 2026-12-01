// Folders, the error log, the settings file, and the user interface contract.
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SolidWorksGit
{
    /// <summary>The messages that the add-in shows to the user.
    /// The add-in uses message boxes. The tests use a recorder.</summary>
    public interface IUserUi
    {
        bool Ask(string text);
        void Info(string text);
        void Warn(string text);
        void Error(string text);
        void Status(string text);
        /// <summary>Returns the note, or null if the user cancels.</summary>
        string AskNote(string fileName);
        /// <summary>Asks for one line of text. check gives an error text or null.
        /// Returns the text, or null if the user cancels.</summary>
        string AskText(string title, string text, string initial, Func<string, string> check);
    }

    public static class Paths
    {
        public const string Product = "Git for SOLIDWORKS";

        /// <summary>%LOCALAPPDATA%\SolidWorksGit. The tests set SOLIDWORKSGIT_DATA to use another folder.</summary>
        public static string AppData
        {
            get
            {
                string over = Environment.GetEnvironmentVariable("SOLIDWORKSGIT_DATA");
                if (!string.IsNullOrEmpty(over)) return over;
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SolidWorksGit");
            }
        }

        /// <summary>Old versions that the user opens from the history.</summary>
        public static string Versions { get { return Path.Combine(AppData, "versions"); } }

        /// <summary>Pictures of old versions.</summary>
        public static string Thumbs { get { return Path.Combine(AppData, "thumbs"); } }

        public static string LogFile { get { return Path.Combine(AppData, "log.txt"); } }

        public static bool IsInVersionCache(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            try
            {
                // GetFullPath on both sides: it also makes short 8.3 names (ANONYM~1) long.
                return Path.GetFullPath(path).StartsWith(VersionsFull + "\\", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        /// <summary>The version cache folder as Path.GetFullPath gives it (long names, no "\" at the end).</summary>
        public static string VersionsFull { get { return Path.GetFullPath(Versions).TrimEnd('\\'); } }

        /// <summary>A short key for a repository folder (8 hex characters).</summary>
        public static string RepoKey(string root)
        {
            using (var sha = SHA1.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(root.ToLowerInvariant()));
                return BitConverter.ToString(h, 0, 4).Replace("-", "").ToLowerInvariant();
            }
        }

        /// <summary>Writes a line to the error log. The log stays below 1 MB.</summary>
        public static void Log(string text)
        {
            try
            {
                Directory.CreateDirectory(AppData);
                var info = new FileInfo(LogFile);
                if (info.Exists && info.Length > 1024 * 1024) info.Delete();
                File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text + Environment.NewLine, Encoding.UTF8);
            }
            catch (Exception) { }
        }
    }

    public static class FileKinds
    {
        public static bool IsPart(string path) { return HasExt(path, ".sldprt"); }
        public static bool IsAssembly(string path) { return HasExt(path, ".sldasm"); }
        public static bool IsDrawing(string path) { return HasExt(path, ".slddrw"); }

        public static bool IsSolidWorks(string path)
        {
            return IsPart(path) || IsAssembly(path) || IsDrawing(path);
        }

        static bool HasExt(string path, string ext)
        {
            return path.EndsWith(ext, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Sort order for the cards: assemblies, parts, drawings, then the other files.</summary>
        public static int Rank(string path)
        {
            if (IsAssembly(path)) return 0;
            if (IsPart(path)) return 1;
            if (IsDrawing(path)) return 2;
            return 3;
        }

        public static string NameOf(string rel)
        {
            int i = rel.LastIndexOfAny(new[] { '/', '\\' });
            return i < 0 ? rel : rel.Substring(i + 1);
        }

        /// <summary>"folder/upper.SLDPRT" + "a1b2c3d" gives "folder/upper@a1b2c3d.SLDPRT".</summary>
        public static string VersionName(string rel, string shortHash)
        {
            string name = NameOf(rel);
            string dir = rel.Substring(0, rel.Length - name.Length);
            string ext = Path.GetExtension(name);
            string stem = name.Substring(0, name.Length - ext.Length);
            return dir + stem + "@" + shortHash + ext;
        }
    }
}
