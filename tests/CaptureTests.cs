namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Text;
    using System.Threading;

    public static class CaptureTests
    {
        // A file system of full paths.
        sealed class FakeScan : IFileScan
        {
            public readonly Dictionary<string, SnapshotFile> Files = new Dictionary<string, SnapshotFile>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> Links = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public readonly HashSet<string> Denied = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            public void Put(string path, long size, long time)
            {
                SnapshotFile f = new SnapshotFile();
                f.Size = size;
                f.ModifiedTicks = time;
                Files[path] = f;
            }

            public IList<ScanEntry> List(string folder)
            {
                if (Denied.Contains(folder)) throw new UnauthorizedAccessException("denied");
                Dictionary<string, ScanEntry> found = new Dictionary<string, ScanEntry>(StringComparer.OrdinalIgnoreCase);
                string prefix = folder + "\\";
                foreach (KeyValuePair<string, SnapshotFile> f in Files)
                {
                    if (!f.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    string rest = f.Key.Substring(prefix.Length);
                    int slash = rest.IndexOf('\\');
                    ScanEntry e = new ScanEntry();
                    e.Name = slash < 0 ? rest : rest.Substring(0, slash);
                    e.IsFolder = slash >= 0;
                    e.IsLink = Links.Contains(prefix + e.Name);
                    e.Size = f.Value.Size;
                    e.ModifiedTicks = f.Value.ModifiedTicks;
                    found[e.Name] = e;
                }
                return new List<ScanEntry>(found.Values);
            }
        }

        sealed class FakeCaptureReg : IRegReader, IRegExpandNames
        {
            readonly Dictionary<string, Dictionary<string, object>> keys = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
            readonly HashSet<string> expand = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            static string Id(RegHive hive, string path, bool view32) { return hive + "|" + view32 + "|" + path; }

            public void Key(RegHive hive, string path, bool view32)
            {
                string[] parts = path.Split('\\');
                for (int i = 1; i <= parts.Length; i++)
                {
                    string id = Id(hive, string.Join("\\", parts, 0, i), view32);
                    if (!keys.ContainsKey(id)) keys[id] = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                }
            }

            public void Set(RegHive hive, string path, bool view32, string name, object value)
            {
                Key(hive, path, view32);
                keys[Id(hive, path, view32)][name] = value;
            }

            public void Expands(RegHive hive, string path, bool view32, string name) { expand.Add(Id(hive, path, view32) + "|" + name); }

            public string Computer { get { return null; } }

            public string[] SubKeys(RegHive hive, string path, bool view32)
            {
                if (!keys.ContainsKey(Id(hive, path, view32))) return null;
                string prefix = Id(hive, path, view32) + "\\";
                List<string> subs = new List<string>();
                foreach (string k in keys.Keys)
                    if (k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && k.IndexOf('\\', prefix.Length) < 0) subs.Add(k.Substring(prefix.Length));
                return subs.ToArray();
            }

            public Dictionary<string, object> Values(RegHive hive, string path, bool view32)
            {
                Dictionary<string, object> v;
                return keys.TryGetValue(Id(hive, path, view32), out v) ? new Dictionary<string, object>(v, StringComparer.OrdinalIgnoreCase) : null;
            }

            public ICollection<string> ExpandNames(RegHive hive, string path, bool view32)
            {
                List<string> n = new List<string>();
                Dictionary<string, object> v = Values(hive, path, view32);
                if (v != null)
                    foreach (string name in v.Keys) if (expand.Contains(Id(hive, path, view32) + "|" + name)) n.Add(name);
                return n;
            }

            public void Dispose() { }
        }

        static Dictionary<string, string> Roots()
        {
            Dictionary<string, string> r = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            r["ProgramFiles64"] = @"C:\Program Files";
            r["ProgramFiles"] = @"C:\Program Files (x86)";
            r["CommonFiles64"] = @"C:\Program Files\Common Files";
            r["CommonFiles"] = @"C:\Program Files (x86)\Common Files";
            r["System64"] = @"C:\Windows\System32";
            r["System"] = @"C:\Windows\SysWOW64";
            r["Windows"] = @"C:\Windows";
            r["CommonAppData"] = @"C:\ProgramData";
            r["ProgramMenu"] = @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs";
            r["Desktop"] = @"C:\Users\Public\Desktop";
            r["UserProfile"] = @"C:\Users\tester";
            r["AppData"] = @"C:\Users\tester\AppData\Roaming";
            r["LocalAppData"] = @"C:\Users\tester\AppData\Local";
            r["UserProgramMenu"] = @"C:\Users\tester\AppData\Roaming\Microsoft\Windows\Start Menu\Programs";
            r["UserDesktop"] = @"C:\Users\tester\Desktop";
            return r;
        }

        const string Exe = @"C:\Program Files\Example\Notes\notes.exe";
        const string Menu = @"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Example\Notes.lnk";
        const RegHive Lm = RegHive.LocalMachine;

        static FakeScan BaseFiles()
        {
            FakeScan s = new FakeScan();
            s.Put(@"C:\Program Files\Common Files\old.dll", 1, 1);
            s.Put(@"C:\Windows\System32\kernel.dll", 10, 1);
            s.Put(@"C:\ProgramData\Vendor\settings.ini", 5, 1);
            s.Put(@"C:\Users\tester\AppData\Local\junk.dat", 5, 1);
            return s;
        }

        static FakeCaptureReg BaseReg()
        {
            FakeCaptureReg r = new FakeCaptureReg();
            r.Key(Lm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", false);
            r.Set(Lm, @"SOFTWARE\Vendor", false, "Kept", "same");
            r.Set(Lm, @"SOFTWARE\Vendor", false, "Count", 1);
            r.Key(Lm, "SOFTWARE", true);
            r.Key(Lm, @"SYSTEM\CurrentControlSet\Services\Spooler", false);
            r.Key(RegHive.CurrentUser, "Software", false);
            return r;
        }

        static CaptureSnapshot Snap(FakeScan s, FakeCaptureReg r)
        {
            return CaptureSnapshot.Take(s, r, Roots(), true, CancellationToken.None);
        }

        static void Install(FakeScan s, FakeCaptureReg r)
        {
            s.Put(Exe, 100, 2);
            s.Put(@"C:\Program Files\Example\Notes\help\notes.chm", 20, 2);
            s.Put(@"C:\Program Files\Example\Notes\svc.exe", 30, 2);
            s.Put(@"C:\Program Files\Example\Notes\install.log", 3, 2);
            s.Put(@"C:\Program Files (x86)\Example\tool.exe", 7, 2);
            s.Put(@"C:\Program Files\Common Files\Example\shared.dll", 4, 2);
            s.Put(@"C:\Windows\System32\example.dll", 4, 2);
            s.Put(@"C:\Windows\System32\kernel.dll", 11, 2);
            s.Put(@"C:\ProgramData\Vendor\settings.ini", 6, 2);
            s.Put(@"C:\Users\tester\AppData\Local\Temp\x.bin", 6, 2);
            s.Put(@"C:\Users\tester\AppData\Roaming\Example\user.cfg", 6, 2);
            s.Put(Menu, 1, 2);
            s.Put(@"C:\ProgramData\Microsoft\Windows\Start Menu\Programs\Example\Uninstall Notes.lnk", 1, 2);
            s.Put(@"C:\Users\Public\Desktop\Notes.lnk", 1, 2);

            r.Set(Lm, @"SOFTWARE\Vendor", false, "Count", 2);
            r.Set(Lm, @"SOFTWARE\Example", false, "InstallDir", @"C:\Program Files\Example\Notes\");
            r.Set(Lm, @"SOFTWARE\Example", false, "Path", @"%ProgramFiles%\Example");
            r.Expands(Lm, @"SOFTWARE\Example", false, "Path");
            r.Set(Lm, @"SOFTWARE\Example", false, "List", new string[] { "a", "[b]" });
            r.Set(Lm, @"SOFTWARE\Example", false, "Blob", new byte[] { 0, 255, 16 });
            r.Set(Lm, @"SOFTWARE\Example", false, "Big", 5000000000L);
            r.Set(Lm, @"SOFTWARE\Example", false, "", "#1 [x]");
            r.Key(Lm, @"SOFTWARE\Example\Empty", false);
            r.Set(Lm, @"SOFTWARE\Example32", true, "Mode", "x86");
            r.Set(Lm, @"SOFTWARE\Classes\.exn", false, "", "Example.Note");
            r.Set(Lm, @"SOFTWARE\Classes\.exn", true, "", "Example.Note");
            r.Set(Lm, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Example", false, "DisplayName", "Example Notes");
            r.Set(Lm, @"SYSTEM\CurrentControlSet\Services\ExampleSvc", false, "ImagePath", "\"C:\\Program Files\\Example\\Notes\\svc.exe\" /run");
            r.Set(Lm, @"SYSTEM\CurrentControlSet\Services\ExampleSvc", false, "Type", 16);
            r.Set(Lm, @"SYSTEM\CurrentControlSet\Services\ExampleSvc", false, "Start", 2);
            r.Set(Lm, @"SYSTEM\CurrentControlSet\Services\ExampleSvc", false, "DependOnService", new string[] { "Tcpip" });
            r.Set(Lm, @"SYSTEM\CurrentControlSet\Services\ExampleSvc\Parameters", false, "Port", 80);
            r.Set(Lm, @"SYSTEM\CurrentControlSet\Services\ExampleDrv", false, "ImagePath", @"system32\drivers\x.sys");
            r.Set(Lm, @"SYSTEM\CurrentControlSet\Services\ExampleDrv", false, "Type", 1);
            r.Set(Lm, @"SYSTEM\CurrentControlSet\Services\Spooler", false, "Start", 4);
            r.Set(RegHive.CurrentUser, @"Software\Example", false, "Theme", "dark");
        }

        static CaptureData Captured()
        {
            FakeScan s = BaseFiles();
            FakeCaptureReg r = BaseReg();
            CaptureSnapshot before = Snap(s, r);
            Install(s, r);
            return CaptureDiff.Compare(before, Snap(s, r));
        }

        static CapturedFile File_(CaptureData d, string path)
        {
            return d.Files.Find(delegate (CapturedFile f) { return string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase); });
        }

        static CapturedRegistry Reg(CaptureData d, string key, string name)
        {
            return d.Registry.Find(delegate (CapturedRegistry r) { return r.Key.EndsWith(key, StringComparison.OrdinalIgnoreCase) && r.Name == name; });
        }

        public static void Run()
        {
            Tokens();
            Snapshots();
            Diff();
            Filters();
            SaveAndLoad();
            ToMsi();
            MsiTables();
            Snapshotcommand();
            Runner();
            Script();
        }

        static void Tokens()
        {
            string token, rel;
            Dictionary<string, string> roots = Roots();
            T.Check(CaptureTokens.Split(roots, @"C:\Program Files\Common Files\A\b.dll", out token, out rel) && token == "CommonFiles64" && rel == @"A\b.dll", "tokens: the longest root wins");
            T.Check(CaptureTokens.Split(roots, @"c:\program files (x86)\a.exe", out token, out rel) && token == "ProgramFiles", "tokens: the case does not count");
            T.Check(!CaptureTokens.Split(roots, @"C:\Program Files Other\a.exe", out token, out rel), "tokens: a folder with a longer name is another folder");
            T.Check(CaptureTokens.Split(roots, Menu, out token, out rel) && token == "ProgramMenu" && rel == @"Example\Notes.lnk", "tokens: the Start menu");
            T.Equal(@"[ProgramFiles64]\Example\Notes\notes.exe", CaptureTokens.Show(roots, Exe), "tokens: shown");
            T.Equal("ProgramFiles64Folder", CaptureTokens.Find("ProgramFiles64").MsiDirectory, "tokens: the MSI folder");
            T.Equal("ProgramFilesX64", CaptureTokens.Find("ProgramFiles64").VfsFolder, "tokens: the MSIX folder");
            T.Check(CaptureTokens.Find("AppData").PerUser && CaptureTokens.Find("AppData").MsiDirectory == null, "tokens: per user");
        }

        static void Snapshots()
        {
            FakeScan s = BaseFiles();
            s.Put(@"C:\Users\tester\Application Data\loop.txt", 1, 1);
            s.Links.Add(@"C:\Users\tester\Application Data");
            s.Put(@"C:\ProgramData\Locked\a.txt", 1, 1);
            s.Denied.Add(@"C:\ProgramData\Locked");
            FakeCaptureReg r = BaseReg();
            r.Set(Lm, @"SOFTWARE\WOW6432Node\Vendor", false, "x", "y");
            r.Set(Lm, @"SOFTWARE\Vendor", false, "Env", "%TEMP%");
            r.Expands(Lm, @"SOFTWARE\Vendor", false, "Env");
            CaptureSnapshot a = Snap(s, r);
            T.Check(a.Files.ContainsKey(@"C:\Program Files\Common Files\old.dll"), "snapshot: a root inside another root is read");
            T.Check(!a.Files.ContainsKey(@"C:\Users\tester\Application Data\loop.txt"), "snapshot: a junction is not followed");
            T.Check(a.Problems.Count == 1 && a.Problems[0].Contains("Locked"), "snapshot: a folder that cannot be read is a problem");
            T.Check(!a.Keys.ContainsKey(SnapshotKey.Id("HKLM", false, @"SOFTWARE\WOW6432Node")), "snapshot: the 32-bit keys are read once");

            string dir = MsiTools.TempDir();
            try
            {
                string file = Path.Combine(dir, "a.pvsnap");
                a.Save(file);
                CaptureSnapshot b = CaptureSnapshot.Load(file);
                T.Equal(a.Files.Count, b.Files.Count, "snapshot file: files");
                T.Equal(a.Keys.Count, b.Keys.Count, "snapshot file: keys");
                SnapshotKey k = b.Keys[SnapshotKey.Id("HKLM", false, @"SOFTWARE\Vendor")];
                T.Check(k.Expand.Contains("Env") && (string)k.Values["Env"] == "%TEMP%" && (int)k.Values["Count"] == 1, "snapshot file: values and their kinds");
                T.Equal(@"C:\Program Files", b.Roots["ProgramFiles64"], "snapshot file: roots");
                File.WriteAllText(file, "no");
                bool threw = false;
                try { CaptureSnapshot.Load(file); }
                catch (Exception) { threw = true; }
                T.Check(threw, "snapshot file: another file is refused");
            }
            finally { MsiTools.Cleanup(dir); }
        }

        static void Diff()
        {
            CaptureData d = Captured();
            CapturedFile exe = File_(d, Exe);
            T.Check(exe != null && exe.Change == "added" && exe.Token == "ProgramFiles64" && exe.Relative == @"Example\Notes\notes.exe" && exe.Selected, "diff: an added program");
            T.Check(File_(d, @"C:\Program Files\Common Files\old.dll") == null, "diff: what did not change is not listed");
            CapturedFile ini = File_(d, @"C:\ProgramData\Vendor\settings.ini");
            T.Check(ini != null && ini.Change == "changed" && ini.Selected, "diff: a changed file");
            T.Equal(CaptureFilters.ChangedSystem, File_(d, @"C:\Windows\System32\kernel.dll").Reason, "diff: a changed Windows file is left out");
            T.Check(File_(d, @"C:\Windows\System32\example.dll").Selected, "diff: a new system file is kept");
            T.Equal(3, d.Shortcuts.Count, "diff: shortcuts are not files");
            T.Check(File_(d, Menu) == null, "diff: a .lnk in the Start menu is a shortcut");
            T.Equal("Uninstall shortcut", d.Shortcuts.Find(delegate (CapturedShortcut s) { return s.Name == "Uninstall Notes"; }).Reason, "diff: the uninstall shortcut is left out");

            T.Check(Reg(d, "Vendor", "Count") != null && Reg(d, "Vendor", "Count").Change == "changed", "diff: a changed value");
            T.Check(Reg(d, "Vendor", "Kept") == null, "diff: an unchanged value is not listed");
            T.Equal("expand", Reg(d, @"SOFTWARE\Example", "Path").Type, "diff: REG_EXPAND_SZ");
            T.Equal("multi", Reg(d, @"SOFTWARE\Example", "List").Type, "diff: REG_MULTI_SZ");
            T.Equal("key", Reg(d, @"Example\Empty", null).Type, "diff: a new empty key");
            T.Check(Reg(d, "Example32", "Mode").View32, "diff: the 32-bit view");
            T.Equal(1, d.Registry.FindAll(delegate (CapturedRegistry r) { return r.Key.EndsWith(@"Classes\.exn", StringComparison.Ordinal); }).Count, "diff: a key that both views share is listed once");

            T.Equal(1, d.Services.Count, "diff: one service");
            CapturedService sv = d.Services[0];
            T.Check(sv.Name == "ExampleSvc" && sv.Start == 2 && sv.Type == 16 && sv.Dependencies.Length == 1 && sv.Selected, "diff: the service");
            T.Check(d.Problems.Exists(delegate (string p) { return p.Contains("ExampleDrv"); }), "diff: a driver is named as not captured");
        }

        static void Filters()
        {
            CaptureData d = Captured();
            T.Equal("Temp folder", File_(d, @"C:\Users\tester\AppData\Local\Temp\x.bin").Reason, "filters: temp");
            T.Equal("Log file", File_(d, @"C:\Program Files\Example\Notes\install.log").Reason, "filters: a log");
            CapturedFile user = File_(d, @"C:\Users\tester\AppData\Roaming\Example\user.cfg");
            T.Check(user.Reason == CaptureFilters.PerUserFile && user.Fixed && !user.Selected, "filters: per-user files cannot be ticked");
            CapturedRegistry cu = Reg(d, @"Software\Example", "Theme");
            T.Check(cu.Reason == CaptureFilters.PerUserSetting && cu.Fixed, "filters: per-user settings cannot be ticked");
            T.Equal("Uninstall entry of the setup", Reg(d, @"Uninstall\Example", "DisplayName").Reason, "filters: the uninstall entry");
            T.Equal("Windows service data", Reg(d, @"Services\ExampleSvc", "ImagePath").Reason, "filters: the service key");
            T.Equal("Windows service data", Reg(d, @"Services\Spooler", "Start").Reason, "filters: a change to another service");
            T.Check(Reg(d, @"ExampleSvc\Parameters", "Port").Selected, "filters: the settings of a new service stay");

            T.Check(CaptureFilters.MatchesUser("example32", @"HKLM\SOFTWARE\Example32\Mode"), "filters: a part of the text");
            T.Check(CaptureFilters.MatchesUser(@"*\notes.chm", @"[ProgramFiles64]\Example\Notes\help\notes.chm"), "filters: a pattern");
            T.Check(!CaptureFilters.MatchesUser(@"*.chm", @"a.chm.bak") && !CaptureFilters.MatchesUser("  ", "x"), "filters: a pattern matches the whole text");
            CaptureFilters.Apply(d, new string[] { "*.chm", "Example32", "ExampleSvc" });
            T.Equal(CaptureFilters.Yours, File_(d, @"C:\Program Files\Example\Notes\help\notes.chm").Reason, "filters: your list, files");
            T.Equal(CaptureFilters.Yours, Reg(d, "Example32", "Mode").Reason, "filters: your list, registry");
            T.Equal(CaptureFilters.Yours, d.Services[0].Reason, "filters: your list, services");
        }

        // The captured data with copies of the files, as the test machine leaves it.
        internal static CaptureData WithFiles(string dir)
        {
            CaptureData d = Captured();
            string files = Path.Combine(dir, "files");
            Directory.CreateDirectory(files);
            d.FilesFolder = files;
            int n = 0;
            foreach (CapturedFile f in d.Files)
            {
                f.Stored = null;
                if (!CaptureFilters.KeepCopy(f)) continue;
                f.Stored = "f" + (++n).ToString("D6") + Path.GetExtension(f.Relative.Replace('\\', '/'));
                File.WriteAllText(Path.Combine(files, f.Stored), f.Path);
            }
            CaptureFilters.Apply(d, null);
            string links = "[";
            foreach (CapturedShortcut s in d.Shortcuts)
                links += (links.Length > 1 ? "," : "") + "{\"path\":" + JsonWriter.Quote(s.Path) + ",\"target\":" + JsonWriter.Quote(Exe) + ",\"arguments\":\"\"}";
            CaptureFile.MergeShortcuts(d, links + "]");
            return d;
        }

        static void SaveAndLoad()
        {
            string dir = MsiTools.TempDir();
            try
            {
                CaptureData d = WithFiles(dir);
                d.SetupFile = "notes-setup.exe";
                d.Silent = true;
                File_(d, Exe).Selected = false;
                string pvcap = Path.Combine(dir, "notes.pvcap");
                CaptureFile.Save(d, pvcap);
                CaptureData e = CaptureFile.Load(pvcap, Path.Combine(dir, "out"));
                T.Equal(CaptureFile.ToJson(d), CaptureFile.ToJson(e), "capture file: round trip");
                T.Check(!File_(e, Exe).Selected, "capture file: ticks are kept");
                T.Equal(Exe, File.ReadAllText(Path.Combine(e.FilesFolder, File_(e, Exe).Stored)), "capture file: the copies");
                CapturedRegistry blob = Reg(e, @"SOFTWARE\Example", "Blob");
                T.Check(blob.Value is byte[] && ((byte[])blob.Value)[1] == 255, "capture file: binary values");
                T.Equal(5000000000L, Reg(e, @"SOFTWARE\Example", "Big").Value, "capture file: 64-bit numbers");

                string folder = Path.Combine(dir, "folder");
                Directory.CreateDirectory(folder);
                foreach (CapturedShortcut s in d.Shortcuts) s.Target = null;
                CaptureFile.SaveFolder(d, folder);
                File.WriteAllText(Path.Combine(folder, CaptureFile.ShortcutsFile), "{\"path\":" + JsonWriter.Quote(Menu) + ",\"target\":\"C:\\\\x.exe\"}");
                CaptureData f = CaptureFile.LoadFolder(folder);
                T.Equal(@"C:\x.exe", f.Shortcuts.Find(delegate (CapturedShortcut s) { return s.Path == Menu; }).Target, "capture folder: shortcuts.json is read, also one object");

                d.Files[0].Relative = @"..\..\evil.exe";
                bool refused = false;
                try { CaptureFile.FromJson(CaptureFile.ToJson(d)); }
                catch (InvalidDataException) { refused = true; }
                T.Check(refused, "capture file: a name that leaves its folder is refused");
                d.Files[0].Relative = "a.exe";
                d.Files[0].Stored = @"..\a.exe";
                refused = false;
                try { CaptureFile.FromJson(CaptureFile.ToJson(d)); }
                catch (InvalidDataException) { refused = true; }
                T.Check(refused, "capture file: a copy name with a folder is refused");
            }
            finally { MsiTools.Cleanup(dir); }
        }

        static CaptureMsiResult Project(CaptureData d)
        {
            return CaptureToMsi.Make(d, "Example Notes", "Example Software", "4.2.1", "{11111111-2222-3333-4444-555555555555}");
        }

        static void ToMsi()
        {
            string dir = MsiTools.TempDir();
            try
            {
                CaptureData d = WithFiles(dir);
                CaptureMsiResult r = Project(d);
                MsiProject p = r.Project;
                T.Check(p.Files.Exists(delegate (PackageFile f) { return f.Root == "ProgramFiles64" && f.RelativePath == @"Example\Notes\notes.exe"; }), "to msi: a file under its folder");
                T.Check(!p.Files.Exists(delegate (PackageFile f) { return f.RelativePath.Contains("user.cfg") || f.RelativePath.EndsWith(".log"); }), "to msi: left-out files stay out");
                T.Equal(2, p.Shortcuts.Count, "to msi: the Start menu and desktop shortcuts");
                T.Check(p.Shortcuts.Exists(delegate (ShortcutSpec s) { return s.StartMenu && s.Folder == "Example" && s.Root == "ProgramFiles64"; }), "to msi: the Start menu folder");
                T.Check(p.Shortcuts.Exists(delegate (ShortcutSpec s) { return s.Desktop && !s.StartMenu; }), "to msi: the desktop shortcut");
                T.Check(!p.Registry.Exists(delegate (RegistrySpec s) { return s.Root != 2; }), "to msi: no per-user values");
                Func<string, RegistrySpec> value = delegate (string name) { return p.Registry.Find(delegate (RegistrySpec s) { return s.Key == @"SOFTWARE\Example" && s.Name == name; }); };
                T.Equal("[ProgramFiles64Folder]Example\\Notes\\", value("InstallDir").Value, "to msi: a standard folder in a value");
                T.Equal("#%%ProgramFiles%\\Example", value("Path").Value, "to msi: expandable text");
                T.Equal(@"[~]a[~][\[]b[\]][~]", value("List").Value, "to msi: several texts, brackets escaped");
                T.Equal("#x00FF10", value("Blob").Value, "to msi: binary");
                T.Equal(@"##1 [\[]x[\]]", value(null) == null ? p.Registry.Find(delegate (RegistrySpec s) { return s.Key == @"SOFTWARE\Example" && s.Name == ""; }).Value : value(null).Value, "to msi: a text that starts with #");
                T.Check(value("Big") == null && r.Warnings.Exists(delegate (string w) { return w.Contains("64-bit number"); }), "to msi: a 64-bit number is named as left out");
                T.Equal("+", p.Registry.Find(delegate (RegistrySpec s) { return s.Key == @"SOFTWARE\Example\Empty"; }).Name, "to msi: an empty key");
                T.Equal("#2", p.Registry.Find(delegate (RegistrySpec s) { return s.Name == "Count"; }).Value, "to msi: a number");
                T.Check(p.Registry.Find(delegate (RegistrySpec s) { return s.Name == "Mode"; }).View32, "to msi: the 32-bit view");
                T.Equal(1, p.Services.Count, "to msi: the service");
                ServiceSpec sv = p.Services[0];
                T.Check(sv.RelativePath == @"Example\Notes\svc.exe" && sv.Arguments == "/run" && sv.StartType == 2 && sv.StartName == null, "to msi: the service program and arguments");

                d.Services[0].Account = @".\svcuser";
                T.Check(Project(d).Warnings.Exists(delegate (string w) { return w.Contains("LocalSystem"); }), "to msi: an account with a password is named");
                d.Shortcuts[0].Target = @"C:\Windows\notepad.exe";
                T.Check(Project(d).Warnings.Exists(delegate (string w) { return w.Contains("notepad.exe"); }), "to msi: a shortcut to another program is named");

                string exe, args;
                CaptureToMsi.SplitImagePath(d, @"%SystemRoot%\System32\svchost.exe -k netsvcs", out exe, out args);
                T.Check(exe == @"C:\Windows\System32\svchost.exe" && args == "-k netsvcs", "image path: variables and arguments");
                CaptureToMsi.SplitImagePath(d, @"C:\Program Files\A B\s.exe", out exe, out args);
                T.Check(exe == @"C:\Program Files\A B\s.exe" && args == "", "image path: spaces without quotes");

                MsiBuilder.Validate(p);
                p.Files[0].Root = "AppData";
                bool refused = false;
                try { MsiBuilder.Validate(p); }
                catch (ArgumentException) { refused = true; }
                T.Check(refused, "msi: a per-user folder is refused");
            }
            finally { MsiTools.Cleanup(dir); }
        }

        static void MsiTables()
        {
            if (!MsiTools.HaveMsiTools) { T.Skip("msi tables of a capture (msitools)"); return; }
            string dir = MsiTools.TempDir();
            try
            {
                CaptureData d = WithFiles(dir);
                MsiProject p = Project(d).Project;
                string msi = Path.Combine(dir, "capture.msi");
                string work = Path.Combine(dir, "work");
                MsiBuilder.Build(p, new MsibuildWriter(msi), new GcabCab(), work, delegate { });
                string tables = MsiTools.Run("msiinfo", "tables", msi);
                foreach (string t in new string[] { "Registry", "ServiceInstall", "ServiceControl", "Shortcut" })
                    T.Check(tables.Contains(t), "msi: table " + t);
                string dirs = MsiTools.Run("msiinfo", "export", msi, "Directory");
                T.Check(dirs.Contains("ProgramFiles64Folder") && dirs.Contains("ProgramFilesFolder") && dirs.Contains("CommonAppDataFolder") && dirs.Contains("System64Folder"), "msi: standard folders");
                string reg = MsiTools.Run("msiinfo", "export", msi, "Registry");
                T.Check(reg.Contains(@"SOFTWARE\Example") && reg.Contains("#x00FF10") && reg.Contains("[~]a[~]"), "msi: registry rows");
                string si = MsiTools.Run("msiinfo", "export", msi, "ServiceInstall");
                T.Check(si.Contains("ExampleSvc") && si.Contains("Tcpip[~][~]") && si.Contains("/run"), "msi: the service");
                T.Check(MsiTools.Run("msiinfo", "export", msi, "ServiceControl").Contains("\t163\t"), "msi: the service is started, stopped and removed");
                string seq = MsiTools.Run("msiinfo", "export", msi, "InstallExecuteSequence");
                foreach (string a in new string[] { "RemoveRegistryValues", "WriteRegistryValues", "StopServices", "DeleteServices", "InstallServices", "StartServices" })
                    T.Check(seq.Contains(a), "msi: action " + a);
                // Each component: its attributes by name of the key path.
                string comps = MsiTools.Run("msiinfo", "export", msi, "Component");
                T.Check(comps.Contains("\t260\t") && comps.Contains("\t4\t"), "msi: registry components of both views");
                T.Check(comps.Contains("\t264\t") && comps.Contains("\t0\t"), "msi: a counted system file and a 32-bit file");

                // A plain package has none of the new tables or actions.
                MsiProject plain = new MsiProject();
                plain.ProductName = "Plain";
                plain.Manufacturer = "Example";
                plain.UpgradeCode = "{11111111-2222-3333-4444-555555555556}";
                plain.Files.Add(p.Files[0]);
                plain.Files[0].Root = null;
                string msi2 = Path.Combine(dir, "plain.msi");
                MsiBuilder.Build(plain, new MsibuildWriter(msi2), new GcabCab(), Path.Combine(dir, "work2"), delegate { });
                string t2 = MsiTools.Run("msiinfo", "tables", msi2);
                T.Check(!t2.Contains("Registry") && !t2.Contains("Service"), "msi: no new tables without registry or services");
                T.Check(!MsiTools.Run("msiinfo", "export", msi2, "InstallExecuteSequence").Contains("Services"), "msi: no new actions either");
            }
            finally { MsiTools.Cleanup(dir); }
        }

        static void Snapshotcommand()
        {
            string dir = MsiTools.TempDir();
            Func<CliContext, CaptureSnapshot> take = CliCaptureSnapshot.Take;
            string log = Cli.LogFolder;
            try
            {
                Cli.LogFolder = dir;
                // A real folder stands in for Program Files.
                string pf = Path.Combine(dir, "pf");
                Directory.CreateDirectory(Path.Combine(pf, "App"));
                Dictionary<string, string> roots = new Dictionary<string, string>();
                roots["ProgramFiles64"] = pf;
                CliCaptureSnapshot.Take = delegate (CliContext c) { return CaptureSnapshot.Take(new LocalFileScan(), BaseReg(), roots, true, c.Cancel); };
                string before = Path.Combine(dir, "before.pvsnap"), after = Path.Combine(dir, "after.pvsnap"), outFolder = Path.Combine(dir, "capture");
                StringWriter o = new StringWriter(), e = new StringWriter();
                T.Equal(CliExit.Ok, Cli.Run(new string[] { "capture-snapshot", "--out", before }, o, e, CancellationToken.None), "cli: snapshot");
                File.WriteAllText(Path.Combine(Path.Combine(pf, "App"), "a.txt"), "new");
                Cli.Run(new string[] { "capture-snapshot", "--out", after }, o, e, CancellationToken.None);
                T.Equal(CliExit.Ok, Cli.Run(new string[] { "capture-snapshot", "--diff", before, after, "--out", outFolder }, o, e, CancellationToken.None), "cli: diff");
                CaptureData d = CaptureFile.LoadFolder(outFolder);
                T.Check(d.Files.Count == 1 && d.Files[0].Stored == "f000001.txt" && d.Files[0].Selected, "cli: the diff keeps a copy");
                T.Equal("new", File.ReadAllText(Path.Combine(Path.Combine(outFolder, "files"), "f000001.txt")), "cli: the content of the copy");
                T.Check(File.Exists(Path.Combine(outFolder, "shortcut-paths.txt")), "cli: the list of shortcuts");
                T.Equal(CliExit.Usage, Cli.Run(new string[] { "capture-snapshot", "--diff", before, "--out", outFolder }, o, e, CancellationToken.None), "cli: diff needs two files");
                T.Equal(CliExit.Usage, Cli.Run(new string[] { "capture-snapshot" }, o, e, CancellationToken.None), "cli: --out is needed");
            }
            finally
            {
                CliCaptureSnapshot.Take = take;
                Cli.LogFolder = log;
                MsiTools.Cleanup(dir);
            }
        }

        sealed class FakeEnv : ITestEnvironment
        {
            public bool Ready = true, Started;
            public TestEnvKind Kind { get { return TestEnvKind.HyperV; } }
            public string Title { get { return "Hyper-V: Example (Clean)"; } }
            public TestEnvStatus Check() { TestEnvStatus s = new TestEnvStatus(); s.Ready = Ready; s.Problem = "The VM was not found."; return s; }
            public void Start(TestEnvRun run, IJob job) { Started = true; }
            public bool IsAlive(TestEnvRun run) { return true; }
            public void Stop(TestEnvRun run) { }
            public void ShowWindow(TestEnvRun run) { }
        }

        static void Runner()
        {
            string dir = MsiTools.TempDir();
            Func<string, ITestEnvironment> create = TestEnvironments.Create;
            Action<TestEnvRun> fallback = CaptureRunner.StartWindowsSandbox;
            try
            {
                string setup = Path.Combine(dir, "setup & more.exe");
                File.WriteAllText(setup, "x");
                File.WriteAllText(Path.Combine(dir, "data.cab"), "y");
                string self = Path.Combine(dir, "self.bin");
                File.WriteAllText(self, "exe");
                CaptureOptions o = new CaptureOptions();
                o.SetupPath = setup;
                o.Arguments = "/S";
                string root = Path.Combine(MsiTools.TempDir(), "runs");
                TestEnvRun run = CaptureRunner.Prepare(o, root, self, null);
                T.Check(File.Exists(Path.Combine(run.PackageFolder, "setup & more.exe")) && !File.Exists(Path.Combine(run.PackageFolder, "data.cab")), "prepare: only the setup file");
                T.Equal("exe", File.ReadAllText(Path.Combine(run.ToolsFolder, "PackVice.exe")), "prepare: PackVice goes along");
                T.Check(File.ReadAllBytes(Path.Combine(run.ToolsFolder, "run.ps1"))[0] == 0xEF, "prepare: run.ps1 has a byte order mark");
                Dictionary<string, object> config = Json.Parse(File.ReadAllText(Path.Combine(run.ToolsFolder, "config.json"))) as Dictionary<string, object>;
                T.Check(Json.Text(config["setup"]) == "setup & more.exe" && Json.Text(config["arguments"]) == "/S", "prepare: config.json");
                string wsb = File.ReadAllText(Path.Combine(run.RunFolder, "PackVice.wsb"));
                T.Check(wsb.Contains("run.ps1") && wsb.Contains("Package"), "prepare: the .wsb");

                o.CopyFolder = true;
                o.Environment = "hyperv";
                TestEnvRun hv = CaptureRunner.Prepare(o, root, self, null);
                T.Check(File.Exists(Path.Combine(hv.PackageFolder, "data.cab")) && !File.Exists(Path.Combine(hv.RunFolder, "PackVice.wsb")), "prepare: the folder, no .wsb for Hyper-V");

                TestEnvironments.Create = delegate { return null; };
                TestEnvRun started = null;
                CaptureRunner.StartWindowsSandbox = delegate (TestEnvRun r) { started = r; };
                T.Check(CaptureRunner.Start(run, null) == null && started == run, "start: Windows Sandbox without an environment");
                string problem = null;
                try { CaptureRunner.Start(hv, null); }
                catch (InvalidOperationException ex) { problem = ex.Message; }
                T.Check(problem != null && problem.Contains("Hyper-V"), "start: Hyper-V needs its environment");
                FakeEnv env = new FakeEnv();
                TestEnvironments.Create = delegate (string key) { return env; };
                T.Check(CaptureRunner.Start(hv, null) == env && env.Started && hv.Title == env.Title, "start: through the environment");
                env.Ready = false;
                problem = null;
                try { CaptureRunner.Start(hv, null); }
                catch (InvalidOperationException ex) { problem = ex.Message; }
                T.Equal("The VM was not found.", problem, "start: the problem of the environment");

                problem = null;
                try { CaptureRunner.Read(run, o, null); }
                catch (InvalidOperationException ex) { problem = ex.Message; }
                T.Check(problem != null && problem.Contains("without a capture"), "read: nothing came back");
                File.WriteAllText(Path.Combine(run.ResultsFolder, CaptureScripts.ErrorFile), "Nobody is signed in.");
                try { CaptureRunner.Read(run, o, null); }
                catch (InvalidOperationException ex) { problem = ex.Message; }
                T.Check(problem.Contains("Nobody is signed in."), "read: what the machine said");
                File.Delete(Path.Combine(run.ResultsFolder, CaptureScripts.ErrorFile));
                string folder = Path.Combine(run.ResultsFolder, "capture");
                Directory.CreateDirectory(folder);
                CaptureFile.SaveFolder(Captured(), folder);
                CaptureData d = CaptureRunner.Read(run, o, new string[] { "notes.exe" });
                T.Check(d.SetupFile == "setup & more.exe" && File_(d, Exe).Reason == CaptureFilters.Yours, "read: the setup and your exclusions");

                // Hyper-V: the networking policy and a time limit longer than the wait, and the reason when it gives up.
                Func<string, object> policy = Policy.Source;
                try
                {
                    Policy.Source = delegate (string n) { return n == PolicyNames.DisableSandboxNetworking ? (object)1 : null; };
                    TestEnvRun off = CaptureRunner.Prepare(o, root, self, null);
                    HyperVConfig machineConfig = new HyperVConfig();
                    machineConfig.Vm = "Win11-Test";
                    HyperVEnvironment vm = new HyperVEnvironment(machineConfig);
                    vm.ReadFacts = delegate { HyperVFacts f = new HyperVFacts(); f.Elevated = true; return f; };
                    vm.Launch = delegate { return delegate { return false; }; };
                    vm.Start(off, null);
                    string script = File.ReadAllText(Path.Combine(off.RunFolder, HyperVScripts.HostFile));
                    T.Check(script.Contains("$networking = $false"), "hyper-v capture: the policy turns networking off");
                    int at = script.IndexOf("$maxMinutes = ", StringComparison.Ordinal) + "$maxMinutes = ".Length;
                    T.Check(int.Parse(script.Substring(at, script.IndexOf('\r', at) - at)) >= 180, "hyper-v capture: at least three hours");
                    SandboxReport ended = new SandboxReport();
                    T.Check(CaptureRunner.Failure(vm, off, ended) == null, "hyper-v capture: no reason yet");
                    Directory.CreateDirectory(Path.Combine(off.ResultsFolder, "_host"));
                    File.WriteAllText(Path.Combine(off.ResultsFolder, "_host", "status.json"), "{\"ok\":false,\"error\":\"The checkpoint was not found.\"}");
                    T.Equal("The checkpoint was not found.", CaptureRunner.Failure(vm, off, ended), "hyper-v capture: the real error");
                }
                finally { Policy.Source = policy; }

                // Old run folders go, the new one stays.
                string many = Path.Combine(dir, "many");
                for (int i = 0; i < 14; i++) Directory.CreateDirectory(Path.Combine(many, "20200101-0000" + i.ToString("00") + "-aaaaaa"));
                TestEnvRun latest = CaptureRunner.Prepare(o, many, self, null);
                T.Check(Directory.GetDirectories(many).Length == 10 && Directory.Exists(latest.RunFolder), "prepare: keeps ten runs");
            }
            finally
            {
                TestEnvironments.Create = create;
                CaptureRunner.StartWindowsSandbox = fallback;
                MsiTools.Cleanup(dir);
            }
        }

        static void Script()
        {
            string s = CaptureScripts.Run();
            int copy = s.IndexOf("'capture-copy'", StringComparison.Ordinal), before = s.IndexOf("'--out', $beforeFile", StringComparison.Ordinal);
            int setup = s.IndexOf("$process = Start-Setup", StringComparison.Ordinal), after = s.IndexOf("'--out', $afterFile", StringComparison.Ordinal);
            int diff = s.IndexOf("'--diff'", StringComparison.Ordinal), done = s.IndexOf("'done.flag'", StringComparison.Ordinal);
            T.Check(copy >= 0 && before > copy && setup > before && after > setup && diff > after && done > diff, "script: the order of the steps");
            T.Check(s.Contains(SandboxRequests.FinishFile) && s.Contains(CaptureScripts.ErrorFile) && s.Contains("shortcuts.json"), "script: the files of the run");
            T.Check(!s.Contains("\n\n") || s.Contains("\r\n"), "script: Windows line ends");
            T.Equal("Waiting for you to finish the setup", CaptureScripts.StepText(CaptureScripts.StepWaiting), "script: the step text");
        }
    }
}
