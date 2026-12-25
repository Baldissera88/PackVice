namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Text.RegularExpressions;

    // What a capture leaves out: the noise of Windows itself, what cannot go into a package, and the person's own list.
    public static class CaptureFilters
    {
        public const string PerUserFile = "Per-user file (not in the package)";
        public const string PerUserSetting = "Per-user setting (not in the package)";
        public const string ChangedSystem = "Changed Windows file";
        public const string Yours = "Your exclusion";
        public const string NotKept = "No copy was kept";

        struct Rule
        {
            public readonly string Pattern, Reason;
            // The reason is so sure that no copy of the file is kept.
            public readonly bool Drop;
            public Rule(string pattern, string reason, bool drop) { Pattern = pattern; Reason = reason; Drop = drop; }
        }

        // Matched against "[Token]\rest\of\path". * is any text. A pattern without * is the start of the path.
        static readonly Rule[] FileRules =
        {
            new Rule(@"[Windows]\Temp\", "Temp folder", true),
            new Rule(@"[LocalAppData]\Temp\", "Temp folder", true),
            new Rule(@"[LocalAppData]\PackVice\", "PackVice", true),
            new Rule(@"[Windows]\SoftwareDistribution\", "Windows Update", true),
            new Rule(@"[CommonAppData]\USOPrivate\", "Windows Update", true),
            new Rule(@"[CommonAppData]\USOShared\", "Windows Update", true),
            new Rule(@"[CommonAppData]\Microsoft\Windows Defender*", "Microsoft Defender", true),
            new Rule(@"[ProgramFiles64]\Windows Defender*", "Microsoft Defender", true),
            new Rule(@"[ProgramFiles]\Windows Defender*", "Microsoft Defender", true),
            new Rule(@"[ProgramFiles]\Microsoft\Edge*", "Microsoft Edge update", true),
            new Rule(@"[ProgramFiles64]\Microsoft\Edge*", "Microsoft Edge update", true),
            new Rule(@"[CommonAppData]\Microsoft\EdgeUpdate\", "Microsoft Edge update", true),
            new Rule(@"[ProgramFiles64]\WindowsApps\", "Store app", true),
            new Rule(@"[CommonAppData]\Package Cache\", "Setup cache", false),
            new Rule(@"[LocalAppData]\Package Cache\", "Setup cache", false),
            new Rule(@"[CommonAppData]\Microsoft\Windows\", "Windows data", false),
            new Rule(@"[CommonAppData]\Microsoft\Search\", "Windows data", true),
            new Rule(@"[CommonAppData]\Microsoft\Diagnosis\", "Windows data", true),
            new Rule(@"[CommonAppData]\Microsoft\Network\", "Windows data", true),
            new Rule(@"[CommonAppData]\Microsoft\Crypto\", "Windows data", true),
            new Rule(@"[CommonAppData]\Microsoft\Windows NT\", "Windows data", false),
            new Rule(@"[CommonAppData]\regid.1991-06.com.microsoft\", "Windows data", false),
            new Rule(@"[LocalAppData]\Microsoft\", "Windows profile data", true),
            new Rule(@"[LocalAppData]\Packages\", "Windows profile data", true),
            new Rule(@"[AppData]\Microsoft\", "Windows profile data", false),
            new Rule(@"[UserProfile]\NTUSER.DAT*", "Windows profile data", true),
            new Rule(@"[System64]\DriverStore\", "Driver (not supported)", false),
            new Rule(@"[System64]\drivers\", "Driver (not supported)", false),
            new Rule(@"[System]\drivers\", "Driver (not supported)", false),
            new Rule(@"[System64]\LogFiles\", "Windows log", true),
            new Rule(@"[System64]\winevt\", "Windows log", true),
            new Rule(@"[System64]\sru\", "Windows data", true),
            new Rule(@"[System64]\config\", "Windows data", true),
            new Rule(@"[System64]\wbem\", "Windows data", false),
            new Rule(@"[System]\wbem\", "Windows data", false),
            new Rule(@"[System64]\spool\", "Printing data", false),
            new Rule(@"[System64]\Tasks\", "Scheduled task (not converted)", false),
            new Rule(@"*.log", "Log file", false),
            new Rule(@"*.etl", "Log file", false),
            new Rule(@"*.tmp", "Temp file", false),
            new Rule(@"*\desktop.ini", "Folder settings", false),
            new Rule(@"*\thumbs.db", "Folder settings", false)
        };

        // Matched against "HKLM\SOFTWARE\..." (the 32-bit view without WOW6432Node).
        static readonly Rule[] RegistryRules =
        {
            new Rule(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\", "Uninstall entry of the setup", false),
            new Rule(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Installer\", "Windows Installer data", false),
            new Rule(@"HKLM\SOFTWARE\Classes\Installer\", "Windows Installer data", false),
            new Rule(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\", "Windows servicing", false),
            new Rule(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\", "Windows Update", false),
            new Rule(@"HKLM\SOFTWARE\Microsoft\WindowsUpdate\", "Windows Update", false),
            new Rule(@"HKLM\SOFTWARE\Microsoft\Windows Defender*", "Microsoft Defender", false),
            new Rule(@"HKLM\SOFTWARE\Microsoft\EdgeUpdate\", "Microsoft Edge update", false),
            new Rule(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\SharedDLLs", "Shared file count", false),
            new Rule(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Component*", "Windows data", false),
            new Rule(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Diagnostics\", "Windows data", false),
            new Rule(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\", "Windows data", false),
            new Rule(@"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Group Policy\", "Windows data", false),
            new Rule(@"HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\", "Windows data", false),
            new Rule(@"HKLM\SOFTWARE\Microsoft\Cryptography\", "Windows data", false),
            new Rule(@"HKLM\SOFTWARE\Microsoft\SystemCertificates\", "Certificate store", false),
            new Rule(@"HKLM\SOFTWARE\Microsoft\Tracing\", "Windows data", false),
            new Rule(@"HKLM\SOFTWARE\Microsoft\RADAR\", "Windows data", false),
            new Rule(@"HKLM\SOFTWARE\Microsoft\Reliability Analysis\", "Windows data", false),
            new Rule(@"HKCU\Software\Microsoft\", "Windows user settings", false),
            new Rule(@"HKCU\Software\Classes\Local Settings\", "Windows user settings", false),
            new Rule(@"HKCU\Software\PackVice", "PackVice", false),
            new Rule(@"HKLM\SYSTEM\CurrentControlSet\Services\", "Windows service data", false)
        };

        public static string FileText(CapturedFile f)
        {
            return "[" + f.Token + "]\\" + f.Relative;
        }

        public static string RegistryText(CapturedRegistry r)
        {
            return r.Root + "\\" + r.Key + (string.IsNullOrEmpty(r.Name) ? "" : "\\" + r.Name);
        }

        static bool Match(string pattern, string text)
        {
            if (pattern.IndexOf('*') < 0) return text.StartsWith(pattern, StringComparison.OrdinalIgnoreCase);
            return Regex.IsMatch(text, "^" + Regex.Escape(pattern).Replace(@"\*", ".*") + (pattern.StartsWith("*", StringComparison.Ordinal) ? "$" : ""), RegexOptions.IgnoreCase);
        }

        // A line of the person's list: with * it matches the whole text, without it any part of it.
        public static bool MatchesUser(string line, string text)
        {
            string p = (line ?? "").Trim();
            if (p.Length == 0 || text == null) return false;
            if (p.IndexOf('*') < 0) return text.IndexOf(p, StringComparison.OrdinalIgnoreCase) >= 0;
            return Regex.IsMatch(text, "^" + Regex.Escape(p).Replace(@"\*", ".*") + "$", RegexOptions.IgnoreCase);
        }

        static string UserReason(IEnumerable<string> user, string text, string path)
        {
            if (user == null) return null;
            foreach (string line in user)
                if (MatchesUser(line, text) || MatchesUser(line, path)) return Yours;
            return null;
        }

        // Whether a copy of an added or changed file is worth keeping.
        public static bool KeepCopy(CapturedFile f)
        {
            string text = FileText(f);
            foreach (Rule r in FileRules) if (r.Drop && Match(r.Pattern, text)) return false;
            return true;
        }

        public static void Judge(CapturedFile f, IEnumerable<string> user)
        {
            string text = FileText(f);
            f.Reason = null;
            f.Fixed = f.Stored == null;
            foreach (Rule r in FileRules)
                if (Match(r.Pattern, text)) { f.Reason = r.Reason; break; }
            CaptureToken t = CaptureTokens.Find(f.Token);
            if (t != null && t.PerUser)
            {
                if (f.Reason == null) f.Reason = PerUserFile;
                f.Fixed = true;
            }
            if (f.Reason == null && f.Change == "changed" && (f.Token == "System64" || f.Token == "System" || f.Token == "Windows")) f.Reason = ChangedSystem;
            if (f.Reason == null) f.Reason = UserReason(user, text, f.Path);
            if (f.Reason == null && f.Stored == null) f.Reason = NotKept;
            f.Selected = f.Reason == null;
        }

        public static void Judge(CapturedRegistry r, IEnumerable<string> user)
        {
            string text = RegistryText(r);
            r.Reason = null;
            r.Fixed = false;
            // A new source of the event log is part of the app, though it is under Services.
            bool eventSource = text.StartsWith(@"HKLM\SYSTEM\CurrentControlSet\Services\EventLog\Application\", StringComparison.OrdinalIgnoreCase) && r.Change == "added";
            // The settings of a new service, apart from what the service entry itself writes.
            bool serviceData = r.Change == "added" && IsServiceParameters(r.Key);
            if (!eventSource && !serviceData)
                foreach (Rule rule in RegistryRules)
                    if (Match(rule.Pattern, text)) { r.Reason = rule.Reason; break; }
            if (r.Root == "HKCU")
            {
                if (r.Reason == null) r.Reason = PerUserSetting;
                r.Fixed = true;
            }
            if (r.Reason == null) r.Reason = UserReason(user, text, null);
            r.Selected = r.Reason == null;
        }

        static bool IsServiceParameters(string key)
        {
            string[] p = (key ?? "").Split('\\');
            return p.Length > 4 && p[0].Equals("SYSTEM", StringComparison.OrdinalIgnoreCase) && p[2].Equals("Services", StringComparison.OrdinalIgnoreCase)
                && p[4].Equals("Parameters", StringComparison.OrdinalIgnoreCase);
        }

        public static void Judge(CapturedShortcut s, IEnumerable<string> user)
        {
            s.Reason = null;
            s.Fixed = false;
            if (s.Name != null && s.Name.IndexOf("uninstall", StringComparison.OrdinalIgnoreCase) >= 0) s.Reason = "Uninstall shortcut";
            if (s.Reason == null) s.Reason = UserReason(user, "[" + s.Token + "]\\" + s.Relative, s.Path);
            s.Selected = s.Reason == null;
        }

        public static void Judge(CapturedService s, IEnumerable<string> user)
        {
            s.Reason = UserReason(user, s.Name, s.ImagePath);
            s.Fixed = false;
            s.Selected = s.Reason == null;
        }

        // Judges everything again, such as after the exclusions changed. Ticks made by hand are lost.
        public static void Apply(CaptureData data, IEnumerable<string> user)
        {
            foreach (CapturedFile f in data.Files) Judge(f, user);
            foreach (CapturedRegistry r in data.Registry) Judge(r, user);
            foreach (CapturedShortcut s in data.Shortcuts) Judge(s, user);
            foreach (CapturedService s in data.Services) Judge(s, user);
        }
    }
}
