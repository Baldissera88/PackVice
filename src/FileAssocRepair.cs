namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.InteropServices;
    using Microsoft.Win32;

    // Windows can be told to open .msi or .exe files with PackVice, for example by "Always use this app" in the
    // "How do you want to open this file?" question. Then installers no longer run on a double-click. This finds that
    // choice for the current user and removes it, so Windows goes back to its own default.
    public static class FileAssocRepair
    {
        public static readonly string[] Extensions = { ".msi", ".exe", ".msp", ".mst", ".bat", ".cmd", ".ps1" };

        const string FileExts = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\";

        // Replaced in tests: returns the ProgId of a UserChoice key path under HKCU, or null.
        public static Func<string, string> ReadProgId = delegate (string path)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(path))
                {
                    object v = k == null ? null : k.GetValue("ProgId");
                    return v == null ? null : v.ToString();
                }
            }
            catch (Exception) { return null; }
        };

        public static Action<string> DeleteKey = delegate (string path)
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(path, false); } catch (Exception) { }
        };

        [DllImport("shell32.dll")]
        static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

        public static bool IsPackVice(string progId)
        {
            if (string.IsNullOrEmpty(progId)) return false;
            return progId.IndexOf("PackVice", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static IEnumerable<string> ChoiceKeys(string ext)
        {
            yield return FileExts + ext + @"\UserChoice";
            yield return FileExts + ext + @"\UserChoiceLatest";
        }

        // The extensions that Windows opens with PackVice for this user.
        public static List<string> Hijacked()
        {
            List<string> l = new List<string>();
            foreach (string ext in Extensions)
            {
                foreach (string key in ChoiceKeys(ext))
                {
                    if (IsPackVice(ReadProgId(key))) { l.Add(ext); break; }
                }
            }
            return l;
        }

        // Removes the user's choice for these extensions, so Windows uses its own default again.
        public static void Repair(IEnumerable<string> exts)
        {
            foreach (string ext in exts)
                foreach (string key in ChoiceKeys(ext))
                    if (IsPackVice(ReadProgId(key))) DeleteKey(key);
            NotifyShell();
        }

        // Tells Explorer that file associations or menus changed.
        public static void NotifyShell()
        {
            try { SHChangeNotify(0x08000000, 0x1000, IntPtr.Zero, IntPtr.Zero); } catch (Exception) { }
        }
    }
}
