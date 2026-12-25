namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // The test records of this user: one file per fingerprint in %LOCALAPPDATA%\PackVice\Tests, and a copy in the folder of
    // the library app, where the Library page reads them.
    public sealed class TestRecordStore : ITestRecordStore
    {
        const int Keep = 50;
        static readonly object Gate = new object();
        static ITestRecordStore standard;

        readonly string folder;
        readonly Func<LibraryStore> library;

        public TestRecordStore(string folder) : this(folder, null) { }

        // library null: no copy and no change in the library.
        public TestRecordStore(string folder, Func<LibraryStore> library)
        {
            this.folder = folder;
            this.library = library;
        }

        public static string DefaultFolder()
        {
            return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PackVice"), "Tests");
        }

        // The store of this user. Tests replace it.
        public static ITestRecordStore Default
        {
            get
            {
                if (standard == null)
                    standard = new TestRecordStore(DefaultFolder(), delegate
                    {
                        Func<LibraryStore> make = LibraryHooks.StoreFactory;
                        return make == null ? null : make();
                    });
                return standard;
            }
            set { standard = value; }
        }

        // A record with the results folder of one that is there replaces it: it is the same run.
        public void Save(TestRecord r)
        {
            if (r == null) throw new ArgumentNullException("r");
            string file = FileOf(r.Fingerprint);
            if (file == null) throw new ArgumentException("The record has no fingerprint.");
            lock (Gate)
            {
                List<TestRecord> all = All(r.Fingerprint);
                if (!string.IsNullOrEmpty(r.ResultsFolder))
                    all.RemoveAll(delegate (TestRecord x) { return string.Equals(x.ResultsFolder, r.ResultsFolder, StringComparison.OrdinalIgnoreCase); });
                all.Add(r);
                all.Sort(delegate (TestRecord a, TestRecord b) { return a.StartedUtc.CompareTo(b.StartedUtc); });
                if (all.Count > Keep) all.RemoveRange(0, all.Count - Keep);
                Directory.CreateDirectory(folder);
                JsonWriter w = new JsonWriter();
                w.Begin(null);
                w.BeginArray("records");
                foreach (TestRecord x in all) TestRecordJson.Write(w, null, x);
                w.End();
                w.End();
                SafeIo.WriteAtomic(file, w.ToString(), new UTF8Encoding(false));
            }
            CopyToLibrary(r);
        }

        public TestRecord Newest(string fingerprint)
        {
            List<TestRecord> all = All(fingerprint);
            return all.Count == 0 ? null : all[all.Count - 1];
        }

        // Oldest first.
        public List<TestRecord> All(string fingerprint)
        {
            List<TestRecord> list = new List<TestRecord>();
            string file = FileOf(fingerprint);
            if (file == null || !File.Exists(file)) return list;
            try
            {
                Dictionary<string, object> d = Json.Parse(File.ReadAllText(file, Encoding.UTF8)) as Dictionary<string, object>;
                List<object> records = Json.Get(d, "records") as List<object>;
                if (records != null)
                    foreach (object o in records)
                    {
                        TestRecord r = TestRecordJson.Read(o as Dictionary<string, object>);
                        if (r != null && r.Fingerprint == fingerprint) list.Add(r);
                    }
            }
            // A file that cannot be read is like no test at all.
            catch (Exception) { list.Clear(); }
            list.Sort(delegate (TestRecord a, TestRecord b) { return a.StartedUtc.CompareTo(b.StartedUtc); });
            return list;
        }

        // Only the characters of "pv1:" and hex, so a fingerprint can never name a file elsewhere.
        string FileOf(string fingerprint)
        {
            if (string.IsNullOrEmpty(fingerprint) || fingerprint.Length > 100) return null;
            foreach (char c in fingerprint) if (!(c == ':' || c >= '0' && c <= '9' || c >= 'a' && c <= 'z')) return null;
            return Path.Combine(folder, fingerprint.Replace(':', '-') + ".json");
        }

        // <app folder>\tests\<version>-<first 8 of the fingerprint>.json, and "passed" or "failed" on the version.
        void CopyToLibrary(TestRecord r)
        {
            if (library == null || string.IsNullOrEmpty(r.LibraryAppId) || string.IsNullOrEmpty(r.Version)) return;
            try
            {
                LibraryStore lib = library();
                if (lib == null) return;
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    LibraryApp app = lib.Load(r.LibraryAppId);
                    if (app == null) return;
                    LibraryVersion v = app.Find(r.Version);
                    if (v == null) return;
                    string tests = Path.Combine(lib.FolderOf(app), "tests");
                    Directory.CreateDirectory(tests);
                    string hex = r.Fingerprint.Substring(r.Fingerprint.IndexOf(':') + 1);
                    JsonWriter w = new JsonWriter();
                    TestRecordJson.Write(w, null, r);
                    SafeIo.WriteAtomic(Path.Combine(tests, FilePart(v.Version) + "-" + hex.Substring(0, Math.Min(8, hex.Length)) + ".json"), w.ToString(), new UTF8Encoding(false));

                    string mark = r.Outcome == TestRecord.Failed ? "failed" : r.Outcome == TestRecord.Incomplete ? null : "passed";
                    if (mark == null || v.Sandbox == mark) return;
                    v.Sandbox = mark;
                    try
                    {
                        lib.Save(app);
                        return;
                    }
                    catch (LibraryConflictException) { }
                }
            }
            // The record itself is saved; a library on a share that is away does not lose it.
            catch (Exception) { }
        }

        static string FilePart(string version)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in version ?? "") b.Append(char.IsLetterOrDigit(c) || c == '.' || c == '_' ? c : '_');
            return b.Length == 0 ? "version" : b.ToString();
        }

        // The word for the Test column of the Library: from the records in the app folder, else fallback.
        public static string LibraryText(string appFolder, string version, string fallback)
        {
            try
            {
                string tests = Path.Combine(appFolder, "tests");
                if (Directory.Exists(tests))
                {
                    TestRecord newest = null;
                    foreach (string f in Directory.GetFiles(tests, "*.json"))
                    {
                        TestRecord r = TestRecordJson.Read(Json.Parse(File.ReadAllText(f, Encoding.UTF8)) as Dictionary<string, object>);
                        if (r == null || !string.Equals(r.Version, version, StringComparison.OrdinalIgnoreCase)) continue;
                        if (newest == null || r.StartedUtc > newest.StartedUtc) newest = r;
                    }
                    if (newest != null) return Label(newest.Outcome);
                }
            }
            catch (Exception) { }
            return fallback ?? "";
        }

        public static string Label(string outcome)
        {
            switch (outcome)
            {
                case TestRecord.Passed: return "passed";
                case TestRecord.PassedWithWarnings: return "warnings";
                case TestRecord.Failed: return "failed";
                default: return "not finished";
            }
        }
    }

    // A test record as JSON.
    public static class TestRecordJson
    {
        public static void Write(JsonWriter w, string key, TestRecord r)
        {
            w.Begin(key);
            w.Str("fingerprint", r.Fingerprint);
            w.Str("intunewinSha256", r.IntuneWinSha256);
            w.Str("environment", r.Environment);
            w.Str("outcome", r.Outcome);
            w.Str("startedUtc", LibraryJson.Utc(r.StartedUtc));
            w.Str("endedUtc", LibraryJson.Utc(r.EndedUtc));
            if (r.InstallExit.HasValue) w.Num("installExit", (long)r.InstallExit.Value);
            if (r.UninstallExit.HasValue) w.Num("uninstallExit", (long)r.UninstallExit.Value);
            if (r.DetectedAfterInstall.HasValue) w.Bool("detectedAfterInstall", r.DetectedAfterInstall.Value);
            if (r.DetectedAfterUninstall.HasValue) w.Bool("detectedAfterUninstall", r.DetectedAfterUninstall.Value);
            Texts(w, "problems", r.Problems);
            Texts(w, "warnings", r.Warnings);
            Texts(w, "leftovers", r.Leftovers);
            w.Str("resultsFolder", r.ResultsFolder);
            w.Str("packViceVersion", r.PackViceVersion);
            w.Str("libraryAppId", r.LibraryAppId);
            w.Str("version", r.Version);
            if (r.AsSystem.HasValue) w.Bool("asSystem", r.AsSystem.Value);
            if (r.Run32Bit.HasValue) w.Bool("run32Bit", r.Run32Bit.Value);
            w.End();
        }

        static void Texts(JsonWriter w, string key, List<string> list)
        {
            w.BeginArray(key);
            foreach (string s in list) w.Str(null, s);
            w.End();
        }

        // null when this is not a record.
        public static TestRecord Read(Dictionary<string, object> d)
        {
            if (d == null) return null;
            TestRecord r = new TestRecord();
            r.Fingerprint = Json.Text(Json.Get(d, "fingerprint"));
            r.Outcome = Json.Text(Json.Get(d, "outcome"));
            if (string.IsNullOrEmpty(r.Fingerprint) || string.IsNullOrEmpty(r.Outcome)) return null;
            r.IntuneWinSha256 = Json.Text(Json.Get(d, "intunewinSha256"));
            r.Environment = Json.Text(Json.Get(d, "environment"));
            r.StartedUtc = Time(Json.Get(d, "startedUtc"));
            r.EndedUtc = Time(Json.Get(d, "endedUtc"));
            r.InstallExit = Number(Json.Get(d, "installExit"));
            r.UninstallExit = Number(Json.Get(d, "uninstallExit"));
            r.DetectedAfterInstall = Json.Get(d, "detectedAfterInstall") as bool?;
            r.DetectedAfterUninstall = Json.Get(d, "detectedAfterUninstall") as bool?;
            Texts(Json.Get(d, "problems"), r.Problems);
            Texts(Json.Get(d, "warnings"), r.Warnings);
            Texts(Json.Get(d, "leftovers"), r.Leftovers);
            r.ResultsFolder = Json.Text(Json.Get(d, "resultsFolder"));
            r.PackViceVersion = Json.Text(Json.Get(d, "packViceVersion"));
            r.LibraryAppId = Json.Text(Json.Get(d, "libraryAppId"));
            r.Version = Json.Text(Json.Get(d, "version"));
            r.AsSystem = Json.Get(d, "asSystem") as bool?;
            r.Run32Bit = Json.Get(d, "run32Bit") as bool?;
            return r;
        }

        static void Texts(object o, List<string> into)
        {
            List<object> l = o as List<object>;
            if (l == null) return;
            foreach (object x in l)
            {
                string s = Json.Text(x);
                if (s != null) into.Add(s);
            }
        }

        static int? Number(object o)
        {
            long? n = Json.Long(o);
            return n.HasValue ? (int?)unchecked((int)n.Value) : null;
        }

        static DateTime Time(object o)
        {
            DateTime t;
            if (DateTime.TryParse(Json.Text(o), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) return t;
            return DateTime.MinValue;
        }
    }

    // Makes the record of a run.
    public static class TestRecorder
    {
        // The fingerprint of what a prepared run tests, taken before it starts. null when the files cannot be read.
        public static string TryFingerprint(SandboxRun prepared, Action<string> log)
        {
            try { return PackageFingerprint.Compute(prepared.ContentFolder ?? prepared.Options.Package.SourceFolder, prepared.Options.Package); }
            catch (Exception ex)
            {
                if (log != null) log("This test is not recorded for the publish check: " + ex.Message);
                return null;
            }
        }

        // otherUninstall: an uninstall command that is not the one of the package was tried, so the uninstall of the package
        // is not proven and the record does not open the gate.
        public static TestRecord From(SandboxReport rep, SandboxOptions o, string fingerprint, TestEnvKind kind, bool otherUninstall)
        {
            AppPackage p = o.Package;
            TestRecord r = TestRecord.FromReport(rep, rep.Verdict(p.ReturnCodes), fingerprint, TestEnvironments.Key(kind));
            r.LibraryAppId = p.LibraryAppId;
            r.Version = p.Version;
            r.AsSystem = o.AsSystem;
            r.Run32Bit = o.Run32Bit;
            if (rep.Closed && r.Outcome != TestRecord.Failed) r.Outcome = TestRecord.Incomplete;
            // A test that never got to the install says nothing about the package, so it takes no earlier pass back.
            if (rep.Step("install") == null) r.Outcome = TestRecord.Incomplete;
            if (otherUninstall)
            {
                r.UninstallExit = null;
                r.DetectedAfterUninstall = null;
                r.Warnings.Add("Another uninstall command than the one of the package was used.");
                if (r.Outcome != TestRecord.Failed) r.Outcome = TestRecord.Incomplete;
            }
            return r;
        }

        // A kept .intunewin is what gets published, so it is what is tested, not the source folder, which may have changed.
        public static void PreferBuild(AppPackage p)
        {
            if (!string.IsNullOrEmpty(p.IntuneWinPath) && File.Exists(p.IntuneWinPath)) p.SourceFolder = null;
        }

        // Saves in TestRecordStore.Default. null when it could not be saved.
        public static TestRecord TrySave(SandboxReport rep, SandboxOptions o, string fingerprint, TestEnvKind kind, bool otherUninstall, Action<string> log)
        {
            try
            {
                TestRecord r = From(rep, o, fingerprint, kind, otherUninstall);
                // The .intunewin that was tested, when the test was of one.
                string win = o.Package.IntuneWinPath;
                bool fromWin = string.IsNullOrEmpty(o.Package.SourceFolder) || !Directory.Exists(o.Package.SourceFolder);
                if (fromWin && !string.IsNullOrEmpty(win) && File.Exists(win)) r.IntuneWinSha256 = LibraryStore.HashFile(win);
                TestRecordStore.Default.Save(r);
                return r;
            }
            catch (Exception ex)
            {
                if (log != null) log("The test record was not saved: " + ex.Message);
                return null;
            }
        }
    }
}
