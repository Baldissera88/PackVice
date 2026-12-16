using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace PackVice
{
    // Makes a first AppPackage from a setup file: name, publisher, version, silent commands and a detection rule where one is known.
    public static class PackageGuess
    {
        // How an MSI is read. Tests replace it, because msi.dll is only on Windows.
        public static Func<string, IMsiSource> OpenMsi = delegate (string path) { return MsiDbSource.Open(path, null); };

        public static AppPackage FromSetupFile(string path)
        {
            if (string.IsNullOrEmpty(path)) throw new ArgumentException("No setup file was given.");
            if (!File.Exists(path)) throw new FileNotFoundException("The setup file was not found.", path);
            string full = Path.GetFullPath(path);
            AppPackage p = new AppPackage();
            p.SourceFolder = Path.GetDirectoryName(full);
            p.SetupFile = Path.GetFileName(full);
            string ext = Path.GetExtension(full).ToLowerInvariant();
            if (ext == ".msi") FromMsi(p, full);
            else if (ScriptCompiler.IsScript(full)) FromScript(p, full);
            else FromExe(p, full);
            return p;
        }

        static string Quote(string name)
        {
            return "\"" + name + "\"";
        }

        static void FromMsi(AppPackage p, string full)
        {
            Dictionary<string, string> props = new Dictionary<string, string>(StringComparer.Ordinal);
            string template = "";
            using (IMsiSource s = OpenMsi(full))
            {
                if (s.Tables().Contains("Property"))
                {
                    MsiTable t = s.Load("Property");
                    int ci = -1, vi = -1;
                    for (int i = 0; i < t.Columns.Count; i++)
                    {
                        if (t.Columns[i].Name == "Property") ci = i;
                        if (t.Columns[i].Name == "Value") vi = i;
                    }
                    if (ci >= 0 && vi >= 0)
                        foreach (object[] r in t.Rows)
                            if (r[ci] != null) props[Convert.ToString(r[ci])] = r[vi] == null ? "" : Convert.ToString(r[vi]);
                }
                SummaryInfo sum = s.Summary();
                if (sum != null && sum.Template != null) template = sum.Template;
            }
            p.IsMsi = true;
            p.Name = Prop(props, "ProductName");
            if (string.IsNullOrEmpty(p.Name)) p.Name = Path.GetFileNameWithoutExtension(full);
            p.Publisher = Prop(props, "Manufacturer");
            p.Version = Prop(props, "ProductVersion");
            p.ProductCode = Prop(props, "ProductCode");
            p.UpgradeCode = Prop(props, "UpgradeCode");
            p.InstallCommand = "msiexec /i " + Quote(p.SetupFile) + " /qn /norestart";
            if (!string.IsNullOrEmpty(p.ProductCode))
            {
                p.UninstallCommand = "msiexec /x " + p.ProductCode + " /qn /norestart";
                p.Detection.Add(AppRule.MsiCode(p.ProductCode));
            }
            string platform = template.Split(';')[0];
            p.Architectures = platform.IndexOf("64", StringComparison.OrdinalIgnoreCase) >= 0 ? "x64" : "x64,x86";
        }

        static string Prop(Dictionary<string, string> d, string name)
        {
            string v;
            return d.TryGetValue(name, out v) && !string.IsNullOrEmpty(v) ? v : null;
        }

        static void FromScript(AppPackage p, string full)
        {
            p.Name = Path.GetFileNameWithoutExtension(full);
            string name = p.SetupFile;
            switch (Path.GetExtension(full).ToLowerInvariant())
            {
                case ".ps1":
                    p.InstallCommand = "powershell.exe -ExecutionPolicy Bypass -NoProfile -File " + Quote(name);
                    break;
                case ".bat":
                case ".cmd":
                    p.InstallCommand = "cmd.exe /c " + Quote(name);
                    break;
                case ".vbs":
                case ".js":
                case ".wsf":
                    p.InstallCommand = "cscript.exe //B //Nologo " + Quote(name);
                    break;
                default:
                    p.InstallCommand = Quote(name);
                    break;
            }
        }

        static string Clean(string s)
        {
            if (s == null) return null;
            s = s.Trim();
            return s.Length == 0 ? null : s;
        }

        static void FromExe(AppPackage p, string full)
        {
            string file = p.SetupFile;
            VersionFields v = VersionFields.FromFile(full);
            p.Name = Clean(v.ProductName) ?? Clean(v.FileDescription) ?? Path.GetFileNameWithoutExtension(full);
            p.Publisher = Clean(v.CompanyName);
            p.Version = Clean(v.ProductVersion) ?? Clean(v.FileVersion);
            if (p.Version == "0.0.0.0") p.Version = null;

            PeInfo pe = Analyzer.ReadPe(full);
            string quoted = file.IndexOf(' ') >= 0 ? Quote(file) : file;
            p.InstallCommand = quoted;
            if (!pe.IsPe) return;
            if (pe.Is64Bit) p.Architectures = "x64";
            if (pe.IsDll) return;
            InstallerGuess g = Analyzer.GuessInstaller(full, pe);
            if (g.Type == "Unknown") return;
            string install = FirstCommand(g.SilentInstall, file, quoted);
            if (install != null) p.InstallCommand = install;
            p.UninstallCommand = FirstCommand(g.SilentUninstall, file, quoted);
            p.Notes = "Installer type: " + g.Type + " (" + g.Confidence + " confidence).";
        }

        // The first line of an analyzer command, without the remark in brackets at the end. Null when it has a placeholder.
        static string FirstCommand(string text, string file, string quoted)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string line = text.Replace("\r\n", "\n").Split('\n')[0];
            line = Regex.Replace(line, @"\s{2,}\(.*\)\s*$", "").Trim();
            if (line.Length == 0 || line.IndexOf('<') >= 0 || line.StartsWith("Try ", StringComparison.Ordinal)) return null;
            if (line.StartsWith(file + " ", StringComparison.Ordinal)) line = quoted + line.Substring(file.Length);
            return line;
        }
    }

    // Called once at start-up (StartupHooks in Ui.Registry.cs).
    public static class ClassicHooks
    {
        public static void Init()
        {
            Services.GuessPackage = PackageGuess.FromSetupFile;
        }
    }
}
