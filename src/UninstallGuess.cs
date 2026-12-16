namespace PackVice
{
    using System;
    using System.Text.RegularExpressions;

    // A silent uninstall command from the uninstall string of an installed app.
    public static class UninstallGuess
    {
        static readonly Regex MsiCodeInText = new Regex(@"\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}", RegexOptions.Compiled);
        static readonly Regex InnoName = new Regex(@"^unins\d*\.exe$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex NsisName = new Regex(@"^(uninst[^\\/]*|uninstall[^\\/]*)\.exe$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string For(InstalledApp a, out string note)
        {
            if (a == null)
            {
                note = "No app.";
                return null;
            }
            return FromStrings(a.UninstallString, a.QuietUninstallString, a.IsMsi ? a.ProductCode : null, out note);
        }

        public static string FromStrings(string uninstall, string quiet, string productCode, out string note)
        {
            note = null;
            if (!string.IsNullOrEmpty(productCode))
            {
                note = "Windows Installer app: removed by its product code.";
                return MsiRemove(productCode);
            }
            string code = MsiCodeFrom(uninstall);
            if (code != null)
            {
                note = "Windows Installer app: removed by its product code.";
                return MsiRemove(code);
            }
            if (!string.IsNullOrEmpty(quiet))
            {
                note = "The app gives its own quiet uninstall command.";
                return quiet.Trim();
            }
            if (string.IsNullOrEmpty(uninstall))
            {
                note = "The app has no uninstall string. Remove it with a script, or test another way.";
                return null;
            }
            uninstall = uninstall.Trim();
            string exe, args;
            Split(uninstall, out exe, out args);
            string file = FileName(exe);
            string lowerArgs = args.ToLowerInvariant();

            if (file.Equals("update.exe", StringComparison.OrdinalIgnoreCase) && lowerArgs.Contains("--uninstall"))
            {
                note = "Squirrel app: the uninstall runs silent with -s.";
                return Quote(exe) + " --uninstall -s";
            }
            if (exe.IndexOf("Package Cache", StringComparison.OrdinalIgnoreCase) >= 0 && lowerArgs.Contains("/uninstall"))
            {
                note = "WiX Burn bundle: the uninstall runs quiet.";
                return Quote(exe) + " " + args.Trim() + " /quiet /norestart";
            }
            // Chrome, Edge, Brave and Vivaldi: ...\Installer\setup.exe --uninstall. Without --force-uninstall it asks first.
            if (file.Equals("setup.exe", StringComparison.OrdinalIgnoreCase) && lowerArgs.Contains("--uninstall")
                && (exe.IndexOf("\\Installer\\", StringComparison.OrdinalIgnoreCase) >= 0 || exe.IndexOf("/Installer/", StringComparison.OrdinalIgnoreCase) >= 0))
            {
                note = "Chromium-based browser: the uninstall runs without asking with --force-uninstall.";
                return Quote(exe) + " " + args.Trim() + (lowerArgs.Contains("--force-uninstall") ? "" : " --force-uninstall");
            }
            if (InnoName.IsMatch(file))
            {
                note = "Inno Setup uninstaller.";
                return Quote(exe) + " /VERYSILENT /SUPPRESSMSGBOXES /NORESTART";
            }
            if (exe.IndexOf("InstallShield", StringComparison.OrdinalIgnoreCase) >= 0
                || (file.Equals("setup.exe", StringComparison.OrdinalIgnoreCase) && (lowerArgs.Contains("-remove") || lowerArgs.Contains("/remove") || lowerArgs.Contains("-uninst"))))
            {
                note = "InstallShield uninstaller. It may need a response file made with -r, then -s -f1<file>. Test it in the Sandbox.";
                return uninstall;
            }
            if (NsisName.IsMatch(file))
            {
                note = "NSIS uninstaller. It can return before it has finished; test it in the Sandbox.";
                return Quote(exe) + " /S";
            }
            note = "The uninstall string is not recognised and may show a window. Test it in the Sandbox.";
            return uninstall;
        }

        public static string MsiRemove(string productCode)
        {
            return "msiexec /x " + productCode.ToUpperInvariant() + " /qn /norestart";
        }

        // The product code of "MsiExec.exe /I{code}" or "/X{code}", or null.
        public static string MsiCodeFrom(string uninstall)
        {
            if (string.IsNullOrEmpty(uninstall)) return null;
            if (uninstall.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) < 0) return null;
            Match m = MsiCodeInText.Match(uninstall);
            return m.Success ? m.Value.ToUpperInvariant() : null;
        }

        // Splits "C:\Program Files\App\unins000.exe /SILENT" and "\"C:\x y\a.exe\" /S" into the program and the arguments.
        public static void Split(string command, out string exe, out string args)
        {
            command = (command ?? "").Trim();
            exe = command;
            args = "";
            if (command.Length == 0) return;
            if (command[0] == '"')
            {
                int close = command.IndexOf('"', 1);
                if (close > 0)
                {
                    exe = command.Substring(1, close - 1);
                    args = command.Substring(close + 1).Trim();
                    return;
                }
                exe = command.Substring(1);
                return;
            }
            int i = 0;
            while (i < command.Length)
            {
                int dot = command.IndexOf(".exe", i, StringComparison.OrdinalIgnoreCase);
                if (dot < 0) break;
                int end = dot + 4;
                if (end == command.Length || char.IsWhiteSpace(command[end]))
                {
                    exe = command.Substring(0, end);
                    args = command.Substring(end).Trim();
                    return;
                }
                i = end;
            }
            int sp = command.IndexOf(' ');
            if (sp > 0)
            {
                exe = command.Substring(0, sp);
                args = command.Substring(sp + 1).Trim();
            }
        }

        static string FileName(string exe)
        {
            int i = Math.Max(exe.LastIndexOf('\\'), exe.LastIndexOf('/'));
            return i >= 0 ? exe.Substring(i + 1) : exe;
        }

        static string Quote(string exe)
        {
            return "\"" + exe + "\"";
        }
    }
}
