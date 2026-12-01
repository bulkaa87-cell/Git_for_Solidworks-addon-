// The name and the e-mail address that git writes into each version.
using System;
using System.IO;
using System.Text;

namespace SolidWorksGit
{
    public static class GitIdentity
    {
        /// <summary>True if git has a name and an e-mail address for new versions in this folder
        /// (the settings of the project, of the Windows user and of the computer).</summary>
        public static bool IsSet(string dir)
        {
            string d = !string.IsNullOrEmpty(dir) && Directory.Exists(dir) ? dir : Path.GetTempPath();
            return Value(d, "user.name") != null && Value(d, "user.email") != null;
        }

        /// <summary>A value of the global git settings (of this Windows user), or null.</summary>
        public static string Global(string key)
        {
            GitResult r = Git.Run(Path.GetTempPath(), "config", "--global", "--get", key);
            string v = r.Ok ? r.Out.Trim() : "";
            return v.Length > 0 ? v : null;
        }

        static string Value(string dir, string key)
        {
            GitResult r = Git.Run(dir, "config", "--get", key);
            string v = r.Ok ? r.Out.Trim() : "";
            return v.Length > 0 ? v : null;
        }

        /// <summary>Writes the name and the e-mail address into the global git settings: they are then for all projects.</summary>
        public static void SaveGlobal(string name, string email)
        {
            Git.Must(Path.GetTempPath(), "config", "--global", "user.name", name.Trim());
            Git.Must(Path.GetTempPath(), "config", "--global", "user.email", email.Trim());
        }

        /// <summary>An address without an online account: "name@computer.local". Git needs an e-mail address
        /// in each version, but it does not check it. Thus no registration is necessary.</summary>
        public static string LocalEmail(string name)
        {
            string user = Ascii(name);
            if (user.Length == 0) user = Ascii(Environment.UserName);
            if (user.Length == 0) user = "user";
            string host = Ascii(Environment.MachineName);
            if (host.Length == 0) host = "computer";
            return user + "@" + host + ".local";
        }

        static string Ascii(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in (s ?? "").Trim().ToLowerInvariant())
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '_') sb.Append(c);
                else if (c == ' ') sb.Append('.');
            }
            return sb.ToString().Trim('.');
        }

        /// <summary>Gives null if the e-mail address is good for git, else the reason.</summary>
        public static string CheckEmail(string email)
        {
            email = (email ?? "").Trim();
            if (email.Length == 0) return "Type an e-mail address.";
            if (email.IndexOf('@') <= 0 || email.IndexOf('@') == email.Length - 1) return "An e-mail address has the form name@example.com.";
            if (email.IndexOfAny(new[] { ' ', '<', '>', '\t' }) >= 0) return "An e-mail address has no spaces and no < or >.";
            return null;
        }
    }
}
