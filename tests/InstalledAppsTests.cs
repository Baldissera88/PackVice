namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    // Shared by the WP4 tests: fixture folders and temporary folders.
    internal static class Wp4Fixtures
    {
        public static string Dir(params string[] parts)
        {
            string p = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "fixtures");
            foreach (string s in parts) p = Path.Combine(p, s);
            return p;
        }

        public static string Temp()
        {
            string d = Path.Combine(Path.GetTempPath(), "pv-wp4-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(d);
            return d;
        }

        public static void Delete(string dir)
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }

        public static void CopyTree(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(to, d.Substring(from.Length).TrimStart(Path.DirectorySeparatorChar)));
            foreach (string f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
                File.Copy(f, Path.Combine(to, f.Substring(from.Length).TrimStart(Path.DirectorySeparatorChar)), true);
        }
    }

    // A registry in memory.
    internal sealed class FakeReg : IRegReader
    {
        readonly Dictionary<string, Dictionary<string, object>> keys = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> broken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly string computer;
        public int Reads;

        public FakeReg(string computer) { this.computer = computer; }

        public string Computer { get { return computer; } }

        static string Id(RegHive h, bool v32, string path)
        {
            return h + "|" + (v32 ? "32" : "64") + "|" + (path ?? "").Trim('\\');
        }

        public void Add(RegHive h, bool v32, string path, params object[] nameValue)
        {
            Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i + 1 < nameValue.Length; i += 2) d[(string)nameValue[i]] = nameValue[i + 1];
            keys[Id(h, v32, path)] = d;
            // the parents exist too
            string p = path;
            while (p.IndexOf('\\') > 0)
            {
                p = p.Substring(0, p.LastIndexOf('\\'));
                if (!keys.ContainsKey(Id(h, v32, p))) keys[Id(h, v32, p)] = new Dictionary<string, object>();
            }
            if (!keys.ContainsKey(Id(h, v32, ""))) keys[Id(h, v32, "")] = new Dictionary<string, object>();
        }

        public void Break(RegHive h, bool v32, string path)
        {
            broken.Add(Id(h, v32, path));
        }

        public string[] SubKeys(RegHive hive, string path, bool view32)
        {
            string id = Id(hive, view32, path);
            if (broken.Contains(id)) throw new UnauthorizedAccessException("Access is denied.");
            if (!keys.ContainsKey(id)) return null;
            string prefix = id + (id.EndsWith("|") ? "" : "\\");
            List<string> names = new List<string>();
            foreach (string k in keys.Keys)
            {
                if (!k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || k.Length == prefix.Length) continue;
                string rest = k.Substring(prefix.Length);
                if (rest.IndexOf('\\') < 0) names.Add(rest);
            }
            return names.ToArray();
        }

        public Dictionary<string, object> Values(RegHive hive, string path, bool view32)
        {
            Reads++;
            string id = Id(hive, view32, path);
            if (broken.Contains(id)) throw new UnauthorizedAccessException("Access is denied.");
            Dictionary<string, object> d;
            return keys.TryGetValue(id, out d) ? d : null;
        }

        public void Dispose() { }
    }

    public static class InstalledAppsTests
    {
        const string U = RegPaths.Uninstall;
        const string Code = "{6F1C2A40-5B7D-4E19-9A3C-0D8E1F2B3C4D}";

        public static void Run()
        {
            ListsAllScopes();
            MsiFacts();
            SystemComponentsAndUpdates();
            BrokenValues();
            ProblemsAreReported();
            RemoteUsersHive();
            LimitIsAppliedAndReset();
            DetectionRules();
            PackageForPublish();
            CsvExport();
            ErrorTexts();
        }

        static FakeReg Machine()
        {
            FakeReg r = new FakeReg(null);
            r.Add(RegHive.LocalMachine, false, U + "\\" + Code,
                "DisplayName", "Example Notes", "DisplayVersion", "4.2.0", "Publisher", "Example Software", "WindowsInstaller", 1,
                "UninstallString", "MsiExec.exe /X" + Code, "InstallDate", "20261201", "EstimatedSize", 48213, "InstallLocation", @"C:\Program Files\Example Notes");
            r.Add(RegHive.LocalMachine, true, U + "\\SampleSync",
                "DisplayName", "Sample Sync", "DisplayVersion", "1.0.3", "Publisher", "Example Software",
                "UninstallString", "\"C:\\Program Files (x86)\\Sample Sync\\unins000.exe\"");
            r.Add(RegHive.CurrentUser, false, U + "\\DemoViewer",
                "DisplayName", "Demo Viewer", "DisplayVersion", "2.0", "UninstallString", @"C:\Users\alex\AppData\Local\Demo Viewer\uninstall.exe");
            return r;
        }

        static InstalledApp Find(List<InstalledApp> l, string name)
        {
            foreach (InstalledApp a in l) if (a.Name == name) return a;
            return null;
        }

        static void ListsAllScopes()
        {
            List<string> problems = new List<string>();
            List<InstalledApp> apps = InstalledAppsReader.Read(Machine(), false, problems);
            T.Equal(3, apps.Count, "installed: three apps");
            T.Equal("Demo Viewer", apps[0].Name, "installed: sorted by name (first)");
            T.Equal("Example Notes", apps[1].Name, "installed: sorted by name (second)");
            T.Equal("Sample Sync", apps[2].Name, "installed: sorted by name (third)");
            InstalledApp sync = Find(apps, "Sample Sync");
            T.Check(sync.View32 && sync.Scope == InstalledScope.Machine, "installed: the 32-bit view is marked");
            T.Equal("HKEY_LOCAL_MACHINE\\" + U + "\\SampleSync", sync.KeyPath, "installed: the key path has no Wow6432Node");
            InstalledApp demo = Find(apps, "Demo Viewer");
            T.Check(demo.Scope == InstalledScope.User && demo.KeyPath.StartsWith("HKEY_CURRENT_USER\\"), "installed: HKCU entry is user scope");
            T.Equal(0, problems.Count, "installed: no problems");
            T.Check(Find(InstalledAppsReader.Read(Machine(), false, null), "Example Notes") != null, "installed: null problems list is accepted");
        }

        static void MsiFacts()
        {
            InstalledApp a = Find(InstalledAppsReader.Read(Machine(), false, new List<string>()), "Example Notes");
            T.Check(a.IsMsi, "installed: MSI flag from WindowsInstaller");
            T.Equal(Code, a.ProductCode, "installed: product code from the key name");
            T.Equal("2026-12-01", a.InstallDate, "installed: install date is readable");
            T.Equal(48213L, a.EstimatedSizeKB, "installed: size in KB");
            T.Equal("Example Software", a.Publisher, "installed: publisher");
            InstalledApp s = Find(InstalledAppsReader.Read(Machine(), false, new List<string>()), "Sample Sync");
            T.Check(!s.IsMsi && s.ProductCode == null, "installed: an EXE app has no product code");
        }

        static void SystemComponentsAndUpdates()
        {
            FakeReg r = Machine();
            r.Add(RegHive.LocalMachine, false, U + "\\Runtime",
                "DisplayName", "Example Runtime", "SystemComponent", 1);
            r.Add(RegHive.LocalMachine, false, U + "\\KB5000001",
                "DisplayName", "Update for Example Notes (KB5000001)", "ParentKeyName", "Example Notes");
            r.Add(RegHive.LocalMachine, false, U + "\\Roll",
                "DisplayName", "Example Rollup", "ReleaseType", "Update Rollup");
            List<InstalledApp> apps = InstalledAppsReader.Read(r, false, new List<string>());
            T.Check(Find(apps, "Example Runtime").SystemComponent, "installed: system component flag");
            T.Check(Find(apps, "Update for Example Notes (KB5000001)").IsUpdate, "installed: ParentKeyName marks an update");
            T.Check(Find(apps, "Example Rollup").IsUpdate, "installed: ReleaseType marks an update");
            T.Check(!Find(apps, "Example Notes").IsUpdate && !Find(apps, "Example Notes").SystemComponent, "installed: a normal app is neither");
        }

        static void BrokenValues()
        {
            FakeReg r = new FakeReg(null);
            r.Add(RegHive.LocalMachine, false, U + "\\NoName", "DisplayVersion", "1.0");
            r.Add(RegHive.LocalMachine, false, U + "\\EmptyName", "DisplayName", "   ");
            r.Add(RegHive.LocalMachine, false, U + "\\BinaryName", "DisplayName", new byte[] { 1, 2, 3 });
            r.Add(RegHive.LocalMachine, false, U + "\\Odd",
                "DisplayName", "Demo Viewer", "DisplayVersion", 7, "EstimatedSize", "abc", "SystemComponent", "yes", "InstallDate", "last week",
                "Publisher", new string[] { "a", "b" }, "UninstallString", new byte[0]);
            r.Add(RegHive.LocalMachine, false, U + "\\NegativeSize", "DisplayName", "Sample Sync", "EstimatedSize", -5);
            List<InstalledApp> apps = InstalledAppsReader.Read(r, false, new List<string>());
            T.Equal(2, apps.Count, "broken: only entries with a text DisplayName are listed");
            InstalledApp odd = Find(apps, "Demo Viewer");
            T.Equal("7", odd.Version, "broken: a number version is read as text");
            T.Equal(0L, odd.EstimatedSizeKB, "broken: a text size is 0");
            T.Check(!odd.SystemComponent, "broken: a text SystemComponent is false");
            T.Equal("last week", odd.InstallDate, "broken: an odd date is kept as it is");
            T.Check(odd.Publisher == null && odd.UninstallString == null, "broken: wrong types give null");
            T.Equal(0L, Find(apps, "Sample Sync").EstimatedSizeKB, "broken: a negative size is 0");
        }

        static void ProblemsAreReported()
        {
            FakeReg r = Machine();
            r.Break(RegHive.LocalMachine, false, U + "\\" + Code);
            List<string> problems = new List<string>();
            List<InstalledApp> apps = InstalledAppsReader.Read(r, false, problems);
            T.Equal(2, apps.Count, "problems: the unreadable key is skipped");
            T.Equal(1, problems.Count, "problems: one problem");
            T.Check(problems.Count > 0 && problems[0].IndexOf("administrator", StringComparison.OrdinalIgnoreCase) >= 0, "problems: access denied says administrator");

            FakeReg all = Machine();
            all.Break(RegHive.LocalMachine, false, U);
            all.Break(RegHive.LocalMachine, true, U);
            problems = new List<string>();
            apps = InstalledAppsReader.Read(all, false, problems);
            T.Equal(1, apps.Count, "problems: HKCU is still read when HKLM is not");
            T.Equal(2, problems.Count, "problems: HKLM 64 and 32 are listed");
        }

        static void RemoteUsersHive()
        {
            FakeReg r = new FakeReg("PC-DEMO-01");
            r.Add(RegHive.LocalMachine, false, U + "\\" + Code, "DisplayName", "Example Notes", "WindowsInstaller", 1);
            string sid = "S-1-5-21-1111-2222-3333-1001";
            r.Add(RegHive.Users, false, sid + "\\" + U + "\\DemoViewer", "DisplayName", "Demo Viewer", "DisplayVersion", "2.0");
            r.Add(RegHive.Users, false, sid + "_Classes\\" + U + "\\Hidden", "DisplayName", "Hidden");
            r.Add(RegHive.Users, false, ".DEFAULT\\" + U + "\\Hidden2", "DisplayName", "Hidden 2");
            r.Add(RegHive.Users, false, "S-1-5-18\\" + U + "\\Hidden3", "DisplayName", "Hidden 3");
            List<InstalledApp> without = InstalledAppsReader.Read(r, false, new List<string>());
            T.Equal(1, without.Count, "remote: without users only the machine keys");
            List<InstalledApp> apps = InstalledAppsReader.Read(r, true, new List<string>());
            T.Equal(2, apps.Count, "remote: with users the profile keys too, not _Classes or system accounts");
            InstalledApp demo = Find(apps, "Demo Viewer");
            T.Equal(sid, demo.UserSid, "remote: the SID is kept");
            T.Equal("HKEY_USERS\\" + sid + "\\" + U + "\\DemoViewer", demo.KeyPath, "remote: the key path of a user app");
            T.Equal("PC-DEMO-01", demo.Computer, "remote: the computer name is kept");
            T.Equal("PC-DEMO-01", Find(apps, "Example Notes").Computer, "remote: machine apps carry it too");
        }

        sealed class Filtered : IRegReader, IValueFilter
        {
            public string[] Last;
            public List<string[]> History = new List<string[]>();
            public string Computer { get { return null; } }
            public void Limit(string[] names) { Last = names; History.Add(names); }
            public string[] SubKeys(RegHive hive, string path, bool view32) { return null; }
            public Dictionary<string, object> Values(RegHive hive, string path, bool view32) { return null; }
            public void Dispose() { }
        }

        static void LimitIsAppliedAndReset()
        {
            Filtered f = new Filtered();
            InstalledAppsReader.Read(f, false, new List<string>());
            T.Equal(2, f.History.Count, "limit: set before and cleared after the read");
            T.Check(f.History[0] != null && Array.IndexOf(f.History[0], "DisplayName") >= 0 && f.History[1] == null, "limit: the names are the ones the list needs");
        }

        static void DetectionRules()
        {
            List<InstalledApp> apps = InstalledAppsReader.Read(Machine(), false, new List<string>());
            string note;
            AppRule msi = InstalledAppRules.Detection(Find(apps, "Example Notes"), out note);
            T.Check(msi.Kind == RuleKind.MsiProductCode && msi.ProductCode == Code && note == null, "rule: MSI gives a product code rule");

            AppRule reg = InstalledAppRules.Detection(Find(apps, "Sample Sync"), out note);
            T.Check(reg.Kind == RuleKind.Registry, "rule: an EXE app gives a registry rule");
            T.Equal("HKEY_LOCAL_MACHINE\\" + U + "\\SampleSync", reg.KeyPath, "rule: key path");
            T.Check(reg.Check32On64, "rule: 32-bit app sets Check32On64");
            T.Check(reg.ValueName == "DisplayVersion" && reg.RegistryCheck == RegistryCheck.Version && reg.Op == CompareOp.GreaterThanOrEqual && reg.Value == "1.0.3", "rule: version compare on DisplayVersion");

            FakeReg r = new FakeReg(null);
            r.Add(RegHive.LocalMachine, false, U + "\\Odd", "DisplayName", "Odd App", "DisplayVersion", "build 12 beta");
            r.Add(RegHive.LocalMachine, false, U + "\\Single", "DisplayName", "Single", "DisplayVersion", "7");
            r.Add(RegHive.LocalMachine, false, U + "\\None", "DisplayName", "None");
            List<InstalledApp> odd = InstalledAppsReader.Read(r, false, new List<string>());
            foreach (string n in new string[] { "Odd App", "Single", "None" })
            {
                AppRule e = InstalledAppRules.Detection(Find(odd, n), out note);
                T.Check(e.RegistryCheck == RegistryCheck.Exists && e.Value == null && note != null, "rule: " + n + " falls back to Exists with a note");
                T.Check(!e.Check32On64, "rule: " + n + " is 64-bit");
            }

            AppRule user = InstalledAppRules.Detection(Find(apps, "Demo Viewer"), out note);
            T.Check(user.KeyPath.StartsWith("HKEY_CURRENT_USER\\" + U), "rule: a user app uses HKEY_CURRENT_USER");
            T.Check(note != null && note.IndexOf("user context", StringComparison.OrdinalIgnoreCase) >= 0, "rule: a user app gets the user context note");
            T.Check(InstalledAppRules.Detection(null, out note) == null, "rule: null app gives no rule");
        }

        static void PackageForPublish()
        {
            List<InstalledApp> apps = InstalledAppsReader.Read(Machine(), false, new List<string>());
            AppPackage p = InstalledAppRules.ToPackage(Find(apps, "Example Notes"));
            T.Equal("Example Notes", p.Name, "package: name");
            T.Equal("Example Software", p.Publisher, "package: publisher");
            T.Equal("msiexec /x " + Code + " /qn /norestart", p.UninstallCommand, "package: uninstall command");
            T.Equal(1, p.Detection.Count, "package: one detection rule");
            T.Check(p.IsMsi && p.ProductCode == Code, "package: MSI facts");
            AppPackage user = InstalledAppRules.ToPackage(Find(apps, "Demo Viewer"));
            T.Check(user.Context == InstallContext.User, "package: a user app installs in the user context");
            T.Equal("x64", p.Architectures, "package: a 64-bit app is for x64");
            InstalledApp a32 = new InstalledApp();
            a32.Name = "Example 32";
            a32.View32 = true;
            a32.Computer = "PC-DEMO-01";
            AppPackage p32 = InstalledAppRules.ToPackage(a32);
            T.Equal("x64,x86", p32.Architectures, "package: a 32-bit app is offered to x64 and x86 devices");
            T.Check(p32.Notes != null && p32.Notes.IndexOf("PC-DEMO-01", StringComparison.Ordinal) < 0, "package: the computer name does not go into the notes");
        }

        static void CsvExport()
        {
            List<InstalledApp> apps = new List<InstalledApp>();
            InstalledApp a = new InstalledApp();
            a.Name = "=cmd|calc";
            a.Version = "1.0";
            a.Publisher = "Example, Software";
            a.KeyPath = "HKEY_LOCAL_MACHINE\\x";
            a.UninstallString = "\"C:\\a b\\u.exe\" /S";
            apps.Add(a);
            string csv = InstalledAppsReader.Csv(apps, ",");
            string[] lines = csv.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            T.Check(lines[0].StartsWith("Name,Version,Publisher"), "csv: header row");
            T.Check(lines[1].StartsWith("'=cmd|calc,"), "csv: a formula cell is defused");
            T.Check(lines[1].Contains("\"Example, Software\""), "csv: a comma is quoted");
            T.Check(lines[1].Contains("\"\"C:\\a b\\u.exe\"\" /S"), "csv: quotes are doubled");
            string semi = InstalledAppsReader.Csv(apps, ";");
            T.Check(semi.Split(new string[] { "\r\n" }, StringSplitOptions.None)[0].StartsWith("Name;Version;Publisher"), "csv: separator is used");

            string dir = Wp4Fixtures.Temp();
            try
            {
                string path = Path.Combine(dir, "apps.csv");
                InstalledAppsReader.ExportCsv(path, apps, ";");
                byte[] b = File.ReadAllBytes(path);
                T.Check(b.Length > 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF, "csv: the file has a UTF-8 byte order mark");
            }
            finally { Wp4Fixtures.Delete(dir); }
        }

        static void ErrorTexts()
        {
            string denied = RegReadErrors.Explain(new UnauthorizedAccessException(), "PC-DEMO-01", true);
            T.Check(denied.Contains("administrator on PC-DEMO-01"), "errors: access denied names the PC");
            string rpc = RegReadErrors.Explain(new InvalidOperationException("The RPC server is unavailable."), "PC-DEMO-01", true);
            T.Check(rpc.Contains("Windows Management Instrumentation (WMI-In)"), "errors: RPC unavailable names the firewall rule");
            string rr = RegReadErrors.Explain(new IOException("The network path was not found."), "PC-DEMO-01", false);
            T.Check(rr.Contains("Remote Registry"), "errors: Remote Registry stopped");
            T.Check(RegReadErrors.Explain(new TimeoutException(), "PC-DEMO-01", true).Contains("timed out"), "errors: timeout");
            T.Check(RegReadErrors.Explain(new InvalidOperationException("odd"), "PC-DEMO-01", true).Contains("odd"), "errors: other errors keep their text");
        }
    }
}
