// The settings of the add-in and the list of projects. File: <data folder>\settings.ini (key=value lines).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace SolidWorksGit
{
    /// <summary>One project = one folder with a Git repository.</summary>
    public sealed class ProjectEntry
    {
        public string Path;
        public string Name;
        public DateTime LastUsed;

        public override string ToString()
        {
            return Name + "    " + Path;
        }
    }

    public sealed class Settings
    {
        public const int MaxProjects = 30;

        /// <summary>Auto (follow SOLIDWORKS, then Windows), Light or Dark.</summary>
        public string Theme = "Auto";
        /// <summary>Send each new version to the remote "origin" if the project has one.</summary>
        public bool AutoPush = true;
        /// <summary>Save Version also asks for a note.</summary>
        public bool AlwaysAskNote;
        /// <summary>A version also holds the files that the document uses (parts of an assembly, models of a drawing).</summary>
        public bool IncludeReferences = true;
        /// <summary>Warn one time if the document uses files outside the project folder.</summary>
        public bool WarnOutside = true;
        /// <summary>The number of versions that the history window reads.</summary>
        public int MaxVersions = 300;
        /// <summary>Small, Medium or Large pictures in the history window.</summary>
        public string PictureSize = "Medium";
        /// <summary>The history window shows the versions of all branches, not only of the current branch.</summary>
        public bool AllBranches = true;
        public string LastProject;
        /// <summary>The position and size of the history window: "x,y,width,height", or null.</summary>
        public string HistoryBounds;
        public readonly List<ProjectEntry> Projects = new List<ProjectEntry>();

        static Settings current;

        public static string FilePath { get { return System.IO.Path.Combine(Paths.AppData, "settings.ini"); } }

        /// <summary>The settings of this session. The first call reads the file.</summary>
        public static Settings Current
        {
            get
            {
                if (current == null) current = Load();
                return current;
            }
        }

        public static void Reload() { current = Load(); }

        public int PicturePixels
        {
            get
            {
                if (PictureSize == "Small") return 96;
                if (PictureSize == "Large") return 168;
                return 124;
            }
        }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath))
                {
                    // Version 1.0 kept only the last repository.
                    string old = System.IO.Path.Combine(Paths.AppData, "last-repository.txt");
                    if (File.Exists(old))
                    {
                        string root = File.ReadAllText(old, Encoding.UTF8).Trim();
                        if (root.Length > 0) { s.LastProject = root; s.Touch(root, false); }
                    }
                    return s;
                }
                foreach (string raw in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();
                    switch (key)
                    {
                        case "Theme": s.Theme = val == "Light" || val == "Dark" ? val : "Auto"; break;
                        case "AutoPush": s.AutoPush = Bool(val, true); break;
                        case "AlwaysAskNote": s.AlwaysAskNote = Bool(val, false); break;
                        case "IncludeReferences": s.IncludeReferences = Bool(val, true); break;
                        case "WarnOutside": s.WarnOutside = Bool(val, true); break;
                        case "MaxVersions":
                            int n;
                            if (int.TryParse(val, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) s.MaxVersions = Math.Max(20, Math.Min(5000, n));
                            break;
                        case "PictureSize": s.PictureSize = val == "Small" || val == "Large" ? val : "Medium"; break;
                        case "AllBranches": s.AllBranches = Bool(val, true); break;
                        case "LastProject": s.LastProject = val; break;
                        case "HistoryBounds": s.HistoryBounds = val; break;
                        case "Project":
                            string[] p = val.Split('|');
                            if (p.Length >= 1 && p[0].Length > 0)
                            {
                                long ticks = 0;
                                if (p.Length >= 3) long.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks);
                                s.Projects.Add(new ProjectEntry
                                {
                                    Path = p[0],
                                    Name = p.Length >= 2 && p[1].Length > 0 ? p[1] : System.IO.Path.GetFileName(p[0]),
                                    LastUsed = ticks > 0 ? new DateTime(ticks, DateTimeKind.Utc) : DateTime.MinValue,
                                });
                            }
                            break;
                    }
                }
            }
            catch (Exception ex)
            {
                Paths.Log("Settings.Load: " + ex.Message);
            }
            return s;
        }

        static bool Bool(string v, bool fallback)
        {
            if (string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) || v == "1") return true;
            if (string.Equals(v, "false", StringComparison.OrdinalIgnoreCase) || v == "0") return false;
            return fallback;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Paths.AppData);
                var sb = new StringBuilder();
                sb.AppendLine("# Git for SOLIDWORKS settings. The add-in writes this file.");
                sb.AppendLine("Theme=" + Theme);
                sb.AppendLine("AutoPush=" + (AutoPush ? "true" : "false"));
                sb.AppendLine("AlwaysAskNote=" + (AlwaysAskNote ? "true" : "false"));
                sb.AppendLine("IncludeReferences=" + (IncludeReferences ? "true" : "false"));
                sb.AppendLine("WarnOutside=" + (WarnOutside ? "true" : "false"));
                sb.AppendLine("MaxVersions=" + MaxVersions.ToString(CultureInfo.InvariantCulture));
                sb.AppendLine("PictureSize=" + PictureSize);
                sb.AppendLine("AllBranches=" + (AllBranches ? "true" : "false"));
                if (!string.IsNullOrEmpty(LastProject)) sb.AppendLine("LastProject=" + LastProject);
                if (!string.IsNullOrEmpty(HistoryBounds)) sb.AppendLine("HistoryBounds=" + HistoryBounds);
                foreach (ProjectEntry p in Projects)
                {
                    sb.AppendLine("Project=" + p.Path + "|" + (p.Name ?? "").Replace("|", "/") + "|" +
                                  p.LastUsed.ToUniversalTime().Ticks.ToString(CultureInfo.InvariantCulture));
                }
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Delete(FilePath);
                File.Move(tmp, FilePath);
            }
            catch (Exception ex)
            {
                Paths.Log("Settings.Save: " + ex.Message);
            }
        }

        public ProjectEntry Find(string root)
        {
            return Projects.FirstOrDefault(p => string.Equals(p.Path, root, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>Adds the project or marks it as used now. The newest project is first.</summary>
        public ProjectEntry Touch(string root, bool save = true)
        {
            ProjectEntry e = Find(root);
            if (e == null)
            {
                e = new ProjectEntry { Path = root, Name = System.IO.Path.GetFileName(root.TrimEnd('\\')) };
                if (string.IsNullOrEmpty(e.Name)) e.Name = root;
            }
            else
            {
                Projects.Remove(e);
            }
            e.LastUsed = DateTime.UtcNow;
            Projects.Insert(0, e);
            while (Projects.Count > MaxProjects) Projects.RemoveAt(Projects.Count - 1);
            LastProject = root;
            if (save) Save();
            return e;
        }

        public void Remove(string root)
        {
            ProjectEntry e = Find(root);
            if (e != null) Projects.Remove(e);
            if (string.Equals(LastProject, root, StringComparison.OrdinalIgnoreCase))
                LastProject = Projects.Count > 0 ? Projects[0].Path : null;
            Save();
        }

        public void Rename(string root, string name)
        {
            ProjectEntry e = Find(root) ?? Touch(root, false);
            e.Name = string.IsNullOrWhiteSpace(name) ? System.IO.Path.GetFileName(root) : name.Trim();
            Save();
        }
    }
}
