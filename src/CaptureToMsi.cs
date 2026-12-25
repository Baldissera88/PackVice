namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    public sealed class CaptureMsiResult
    {
        public MsiProject Project;
        // What the MSI does not carry over, in plain words.
        public List<string> Warnings = new List<string>();
    }

    // The ticked parts of a capture as the project of an MSI.
    public static class CaptureToMsi
    {
        public static CaptureMsiResult Make(CaptureData d, string productName, string manufacturer, string version, string upgradeCode)
        {
            CaptureMsiResult result = new CaptureMsiResult();
            MsiProject p = new MsiProject();
            result.Project = p;
            p.ProductName = productName;
            p.Manufacturer = manufacturer;
            p.Version = version;
            p.UpgradeCode = upgradeCode;
            p.Is64Bit = d.Is64Bit;

            Dictionary<string, PackageFile> files = new Dictionary<string, PackageFile>(StringComparer.OrdinalIgnoreCase);
            foreach (CapturedFile f in d.Files)
            {
                if (!f.Selected || f.Fixed || string.IsNullOrEmpty(f.Stored)) continue;
                CaptureToken t = CaptureTokens.Find(f.Token);
                if (t == null || t.MsiDirectory == null) continue;
                PackageFile file = new PackageFile(Path.Combine(d.FilesFolder, f.Stored), f.Relative);
                file.Root = t.Name;
                p.Files.Add(file);
                files[f.Token + "|" + f.Relative] = file;
            }

            foreach (CapturedShortcut s in d.Shortcuts)
            {
                if (!s.Selected) continue;
                PackageFile target = FindFile(d, files, s.Target);
                if (target == null)
                {
                    result.Warnings.Add("The shortcut " + s.Name + " is left out: " + (string.IsNullOrEmpty(s.Target) ? "its program is not known." : "its program is not in the package (" + s.Target + ")."));
                    continue;
                }
                ShortcutSpec spec = new ShortcutSpec();
                spec.Root = target.Root;
                spec.RelativePath = target.RelativePath;
                spec.Name = s.Name;
                spec.Arguments = string.IsNullOrEmpty(s.Arguments) ? null : Escape(s.Arguments);
                spec.Desktop = s.Token == "Desktop" || s.Token == "UserDesktop";
                spec.StartMenu = !spec.Desktop;
                int slash = s.Relative.LastIndexOf('\\');
                if (spec.StartMenu && slash > 0) spec.Folder = s.Relative.Substring(0, slash);
                if (!p.Shortcuts.Exists(delegate (ShortcutSpec x)
                {
                    return x.Desktop == spec.Desktop && string.Equals(x.Name, spec.Name, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Folder, spec.Folder, StringComparison.OrdinalIgnoreCase);
                }))
                    p.Shortcuts.Add(spec);
            }

            foreach (CapturedRegistry r in d.Registry)
            {
                if (!r.Selected || r.Fixed || r.Root != "HKLM") continue;
                RegistrySpec spec = Value(d, r);
                if (spec == null) result.Warnings.Add("The registry value " + CaptureFilters.RegistryText(r) + " is left out: an MSI cannot write it" + (r.Type == "qword" ? " (64-bit number)." : "."));
                else if (spec.Key.Length > 255 || (spec.Name != null && spec.Name.Length > 255)) result.Warnings.Add("The registry value " + CaptureFilters.RegistryText(r) + " is left out: its name is too long.");
                else p.Registry.Add(spec);
            }

            foreach (CapturedService s in d.Services)
            {
                if (!s.Selected) continue;
                string exe, arguments;
                SplitImagePath(d, s.ImagePath, out exe, out arguments);
                PackageFile program = FindFile(d, files, exe);
                if (program == null)
                {
                    result.Warnings.Add("The service " + s.Name + " is left out: its program is not in the package (" + exe + ").");
                    continue;
                }
                ServiceSpec spec = new ServiceSpec();
                spec.Root = program.Root;
                spec.RelativePath = program.RelativePath;
                spec.Name = s.Name;
                spec.DisplayName = Plain(s.DisplayName) ? Escape(s.DisplayName) : null;
                spec.Description = Plain(s.Description) ? Escape(s.Description) : null;
                spec.Arguments = string.IsNullOrEmpty(arguments) ? null : Escape(arguments);
                spec.StartType = s.Start < 2 || s.Start > 4 ? 3 : s.Start;
                spec.ServiceType = s.Type == 32 ? 32 : 16;
                spec.ErrorControl = s.ErrorControl < 0 || s.ErrorControl > 3 ? 1 : s.ErrorControl;
                spec.Dependencies = s.Dependencies ?? new string[0];
                string account = s.Account ?? "";
                if (account.Length > 0 && !account.Equals("LocalSystem", StringComparison.OrdinalIgnoreCase))
                {
                    if (account.StartsWith(@"NT AUTHORITY\", StringComparison.OrdinalIgnoreCase) || account.StartsWith(@"NT SERVICE\", StringComparison.OrdinalIgnoreCase)) spec.StartName = account;
                    else result.Warnings.Add("The service " + s.Name + " ran as " + account + ". The MSI installs it as LocalSystem, because the password is not known.");
                }
                p.Services.Add(spec);
            }
            return result;
        }

        // A name that is not a pointer into a DLL ("@file.dll,-1").
        static bool Plain(string s)
        {
            return !string.IsNullOrEmpty(s) && s[0] != '@';
        }

        static PackageFile FindFile(CaptureData d, Dictionary<string, PackageFile> files, string path)
        {
            string token, rel;
            PackageFile f;
            if (!CaptureTokens.Split(d.Roots, path, out token, out rel)) return null;
            return files.TryGetValue(token + "|" + rel, out f) ? f : null;
        }

        // The program and the arguments of a service command line.
        public static void SplitImagePath(CaptureData d, string image, out string exe, out string arguments)
        {
            string s = (image ?? "").Trim();
            if (s.StartsWith(@"\??\", StringComparison.Ordinal)) s = s.Substring(4);
            string windows = Root(d, "Windows", @"C:\Windows");
            s = Replace(s, "%SystemRoot%", windows);
            s = Replace(s, "%windir%", windows);
            s = Replace(s, "%ProgramFiles(x86)%", Root(d, "ProgramFiles", @"C:\Program Files (x86)"));
            s = Replace(s, "%ProgramFiles%", Root(d, "ProgramFiles64", @"C:\Program Files"));
            s = Replace(s, "%ProgramData%", Root(d, "CommonAppData", @"C:\ProgramData"));
            if (s.StartsWith("\""))
            {
                int end = s.IndexOf('"', 1);
                exe = end < 0 ? s.Substring(1) : s.Substring(1, end - 1);
                arguments = end < 0 ? "" : s.Substring(end + 1).Trim();
                return;
            }
            int at = -1;
            while ((at = s.IndexOf(".exe", at + 1, StringComparison.OrdinalIgnoreCase)) >= 0)
                if (at + 4 == s.Length || s[at + 4] == ' ') break;
            int cut = at >= 0 ? at + 4 : s.IndexOf(' ') >= 0 ? s.IndexOf(' ') : s.Length;
            exe = s.Substring(0, cut);
            arguments = s.Substring(cut).Trim();
        }

        static string Root(CaptureData d, string name, string fallback)
        {
            string v;
            return d.Roots.TryGetValue(name, out v) ? v : fallback;
        }

        static string Replace(string s, string find, string with)
        {
            int i = s.IndexOf(find, StringComparison.OrdinalIgnoreCase);
            return i < 0 ? s : s.Substring(0, i) + with + s.Substring(i + find.Length);
        }

        // [ and ] mean a property to Windows Installer.
        public static string Escape(string s)
        {
            if (s == null) return null;
            StringBuilder b = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '[') b.Append(@"[\[]");
                else if (c == ']') b.Append(@"[\]]");
                else b.Append(c);
            }
            return b.ToString();
        }

        // Escaped, and with the standard folders as their properties, so the value follows the folders of the PC.
        static string Text(CaptureData d, string s)
        {
            string r = Escape(s);
            foreach (string name in new string[] { "ProgramFiles", "ProgramFiles64", "CommonAppData" })
            {
                string root;
                if (!d.Roots.TryGetValue(name, out root) || root.Length == 0) continue;
                string find = root.TrimEnd('\\') + "\\";
                int at = 0;
                while ((at = r.IndexOf(find, at, StringComparison.OrdinalIgnoreCase)) >= 0)
                {
                    string property = "[" + CaptureTokens.Find(name).MsiDirectory + "]";
                    r = r.Substring(0, at) + property + r.Substring(at + find.Length);
                    at += property.Length;
                }
            }
            return r;
        }

        // The row for one captured value, or null when an MSI cannot write it.
        public static RegistrySpec Value(CaptureData d, CapturedRegistry r)
        {
            RegistrySpec s = new RegistrySpec();
            s.Root = r.Root == "HKCU" ? 1 : 2;
            s.Key = Escape(r.Key);
            s.View32 = r.View32;
            // + - * mean something of their own as a name.
            if (r.Name == "+" || r.Name == "-" || r.Name == "*") return null;
            s.Name = r.Name == null ? null : Escape(r.Name);
            switch (r.Type)
            {
                case "key":
                    s.Name = "+";
                    break;
                case "sz":
                    string text = Text(d, (string)r.Value);
                    s.Value = text.StartsWith("#", StringComparison.Ordinal) ? "#" + text : text;
                    break;
                case "expand":
                    s.Value = "#%" + Text(d, (string)r.Value);
                    break;
                case "dword":
                    s.Value = "#" + ((int)r.Value).ToString(CultureInfo.InvariantCulture);
                    break;
                case "multi":
                    List<string> parts = new List<string>();
                    foreach (string x in (string[])r.Value) parts.Add(Text(d, x));
                    s.Value = "[~]" + string.Join("[~]", parts.ToArray()) + "[~]";
                    break;
                case "binary":
                    StringBuilder hex = new StringBuilder("#x");
                    foreach (byte b in (byte[])r.Value) hex.Append(b.ToString("X2", CultureInfo.InvariantCulture));
                    s.Value = hex.ToString();
                    break;
                default:
                    return null;
            }
            return s;
        }
    }
}
