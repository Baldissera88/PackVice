namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.IO;
    using System.Runtime.InteropServices;
    using Microsoft.Win32;
    using Microsoft.Win32.SafeHandles;

    // Registry.dat of a package: a registry hive file with the machine keys of the app. Windows only, because only Windows
    // writes hive files (RegLoadAppKey).
    public static class MsixRegistryHive
    {
        public const string FileName = "Registry.dat";
        const int AllAccess = 0xF003F;

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        static extern int RegLoadAppKeyW(string file, out SafeRegistryHandle key, int access, int options, int reserved);

        public static bool Supported { get { return Environment.OSVersion.Platform == PlatformID.Win32NT; } }

        // Where a captured value goes in the hive, or null when it does not go in (only HKLM\SOFTWARE does).
        public static string HivePath(CapturedRegistry r)
        {
            if (r.Root != "HKLM" || r.Key == null) return null;
            if (!r.Key.Equals("SOFTWARE", StringComparison.OrdinalIgnoreCase) && !r.Key.StartsWith(@"SOFTWARE\", StringComparison.OrdinalIgnoreCase)) return null;
            string rest = r.Key.Length > 9 ? r.Key.Substring(9) : "";
            string path = @"REGISTRY\MACHINE\SOFTWARE";
            if (r.View32) path += @"\WOW6432Node";
            return rest.Length == 0 ? path : path + "\\" + rest;
        }

        public static void Write(string file, IList<CapturedRegistry> values)
        {
            if (!Supported) throw new PlatformNotSupportedException("Registry.dat can only be written on Windows.");
            if (File.Exists(file)) File.Delete(file);
            SafeRegistryHandle handle;
            int error = RegLoadAppKeyW(file, out handle, AllAccess, 0, 0);
            if (error != 0) throw new Win32Exception(error);
            using (handle)
            using (RegistryKey root = RegistryKey.FromHandle(handle))
            {
                foreach (CapturedRegistry r in values)
                {
                    string path = HivePath(r);
                    if (path == null) continue;
                    using (RegistryKey k = root.CreateSubKey(path))
                    {
                        if (r.Type == "key" || r.Name == null) continue;
                        switch (r.Type)
                        {
                            case "dword": k.SetValue(r.Name, (int)r.Value, RegistryValueKind.DWord); break;
                            case "qword": k.SetValue(r.Name, (long)r.Value, RegistryValueKind.QWord); break;
                            case "multi": k.SetValue(r.Name, (string[])r.Value, RegistryValueKind.MultiString); break;
                            case "binary": k.SetValue(r.Name, (byte[])r.Value, RegistryValueKind.Binary); break;
                            case "expand": k.SetValue(r.Name, (string)r.Value, RegistryValueKind.ExpandString); break;
                            default: k.SetValue(r.Name, (string)r.Value, RegistryValueKind.String); break;
                        }
                    }
                }
            }
            // The log files that Windows keeps next to a hive do not belong in the package.
            foreach (string log in new string[] { file + ".LOG", file + ".LOG1", file + ".LOG2" })
                try { File.Delete(log); }
                catch (Exception) { }
        }
    }
}
