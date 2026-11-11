using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("PackVice")]
[assembly: System.Reflection.AssemblyDescription("MSI, MST, EXE and Intune packaging tool")]
[assembly: System.Reflection.AssemblyCompany("Daniel L. Baldissera")]
[assembly: System.Reflection.AssemblyProduct("PackVice")]
[assembly: System.Reflection.AssemblyCopyright("Copyright (c) 2026 Daniel L. Baldissera. MIT license.")]
[assembly: System.Reflection.AssemblyVersion("0.0.2.0")]
[assembly: System.Reflection.AssemblyFileVersion("0.0.2.0")]
[assembly: System.Reflection.AssemblyInformationalVersion("0.0.2")]

namespace PackVice
{
    public static class AppInfo
    {
        public const string Name = "PackVice";
        public const string Version = "0.0.2";
        public const string Author = "Daniel L. Baldissera";
        public const string Repo = "https://github.com/Baldissera88/PackVice";
    }

    public static class Settings
    {
        const string Key = @"Software\PackVice";

        public static string Get(string name, string fallback)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Key))
                {
                    object v = k == null ? null : k.GetValue(name);
                    return v == null ? fallback : v.ToString();
                }
            }
            catch { return fallback; }
        }

        public static void Set(string name, string value)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(Key))
                    k.SetValue(name, value ?? "");
            }
            catch { }
        }
    }

    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main(string[] args)
        {
            if (Environment.OSVersion.Platform == PlatformID.Win32NT && Environment.OSVersion.Version.Major >= 6)
                try { SetProcessDPIAware(); } catch { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm(args));
        }
    }
}
