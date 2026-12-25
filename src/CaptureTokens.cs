namespace PackVice
{
    using System;
    using System.Collections.Generic;

    // One standard folder of Windows: where it is in an MSI and in an MSIX.
    public sealed class CaptureToken
    {
        public readonly string Name, MsiDirectory, VfsFolder;
        // A folder of the user who ran the setup: it cannot go into a package for the whole PC.
        public readonly bool PerUser;

        public CaptureToken(string name, string msiDirectory, string vfsFolder, bool perUser)
        {
            Name = name;
            MsiDirectory = msiDirectory;
            VfsFolder = vfsFolder;
            PerUser = perUser;
        }
    }

    // A path as a standard folder and the rest of it, such as ProgramFiles64 and "Example\app.exe".
    public static class CaptureTokens
    {
        public static readonly CaptureToken[] All =
        {
            new CaptureToken("ProgramFiles64", "ProgramFiles64Folder", "ProgramFilesX64", false),
            new CaptureToken("ProgramFiles", "ProgramFilesFolder", "ProgramFilesX86", false),
            new CaptureToken("CommonFiles64", "CommonFiles64Folder", "ProgramFilesCommonX64", false),
            new CaptureToken("CommonFiles", "CommonFilesFolder", "ProgramFilesCommonX86", false),
            new CaptureToken("CommonAppData", "CommonAppDataFolder", "Common AppData", false),
            new CaptureToken("ProgramMenu", "ProgramMenuFolder", null, false),
            new CaptureToken("Desktop", "DesktopFolder", null, false),
            new CaptureToken("System64", "System64Folder", "SystemX64", false),
            new CaptureToken("System", "SystemFolder", "SystemX86", false),
            new CaptureToken("Windows", "WindowsFolder", "Windows", false),
            new CaptureToken("UserProgramMenu", null, null, true),
            new CaptureToken("UserDesktop", null, null, true),
            new CaptureToken("AppData", null, null, true),
            new CaptureToken("LocalAppData", null, null, true),
            new CaptureToken("UserProfile", null, null, true)
        };

        public static CaptureToken Find(string name)
        {
            foreach (CaptureToken t in All) if (string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) return t;
            return null;
        }

        // The token of the longest root that holds the path, and the path under it. False when no root holds it.
        public static bool Split(IDictionary<string, string> roots, string path, out string token, out string relative)
        {
            token = null;
            relative = null;
            if (string.IsNullOrEmpty(path) || roots == null) return false;
            int best = -1;
            foreach (KeyValuePair<string, string> r in roots)
            {
                string root = (r.Value ?? "").TrimEnd('\\', '/');
                if (root.Length == 0 || root.Length <= best || path.Length <= root.Length + 1) continue;
                if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                if (path[root.Length] != '\\' && path[root.Length] != '/') continue;
                best = root.Length;
                token = r.Key;
                relative = path.Substring(root.Length + 1).Replace('/', '\\');
            }
            return token != null;
        }

        // "[ProgramFiles64]\Example\app.exe", or the path as it is.
        public static string Show(IDictionary<string, string> roots, string path)
        {
            string token, rel;
            return Split(roots, path, out token, out rel) ? "[" + token + "]\\" + rel : path;
        }

        // The standard folders of this PC.
        public static Dictionary<string, string> ThisPc()
        {
            Dictionary<string, string> r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            string windows = Folder(Environment.SpecialFolder.Windows);
            string pf = Env("ProgramFiles", Folder(Environment.SpecialFolder.ProgramFiles));
            string pf86 = Env("ProgramFiles(x86)", "");
            string pf64 = Env("ProgramW6432", "");
            if (pf86.Length > 0)
            {
                Add(r, "ProgramFiles64", pf64.Length > 0 ? pf64 : pf);
                Add(r, "ProgramFiles", pf86);
                Add(r, "CommonFiles64", (pf64.Length > 0 ? pf64 : pf) + @"\Common Files");
                Add(r, "CommonFiles", pf86 + @"\Common Files");
                Add(r, "System64", windows + @"\System32");
                Add(r, "System", windows + @"\SysWOW64");
            }
            else
            {
                Add(r, "ProgramFiles", pf);
                Add(r, "CommonFiles", pf + @"\Common Files");
                Add(r, "System", windows + @"\System32");
            }
            Add(r, "Windows", windows);
            Add(r, "CommonAppData", Folder(Environment.SpecialFolder.CommonApplicationData));
            Add(r, "ProgramMenu", Folder(Environment.SpecialFolder.CommonPrograms));
            Add(r, "Desktop", Folder(Environment.SpecialFolder.CommonDesktopDirectory));
            Add(r, "UserProfile", Folder(Environment.SpecialFolder.UserProfile));
            Add(r, "AppData", Folder(Environment.SpecialFolder.ApplicationData));
            Add(r, "LocalAppData", Folder(Environment.SpecialFolder.LocalApplicationData));
            Add(r, "UserProgramMenu", Folder(Environment.SpecialFolder.Programs));
            Add(r, "UserDesktop", Folder(Environment.SpecialFolder.DesktopDirectory));
            return r;
        }

        static void Add(Dictionary<string, string> r, string name, string path)
        {
            if (!string.IsNullOrEmpty(path)) r[name] = path;
        }

        static string Folder(Environment.SpecialFolder f)
        {
            return Environment.GetFolderPath(f);
        }

        static string Env(string name, string fallback)
        {
            string v = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrEmpty(v) ? fallback : v;
        }
    }
}
