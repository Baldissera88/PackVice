namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // May this package be published? Only after a passed test of exactly this package, unless the person may and does
    // publish without one.
    public static class TestGate
    {
        // Where the setting is. Tests replace it.
        public static ISettingStore Store = new PrefsSettingStore();

        // Policy TestGate = 1: nobody publishes without a passed test.
        public static bool Locked { get { return Policy.IsOn(PolicyNames.TestGate); } }

        public static bool OverrideAllowed
        {
            get
            {
                string v = Store.Get(PrefKeys.PublishWithoutTest);
                return !Locked && (v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase));
            }
        }

        // Allowed with Overridden true: there is no passed test, but publishing without one is allowed. The window asks first;
        // whoever publishes then calls RecordOverride. fingerprint null: the package could not be read.
        // context: how the package installs. Only a test that ran the same way counts.
        public static GateResult Check(string fingerprint, ITestRecordStore store, InstallContext context)
        {
            GateResult g = new GateResult();
            List<TestRecord> all = fingerprint == null || store == null ? new List<TestRecord>() : store.All(fingerprint);
            TestRecord r = Deciding(all.FindAll(delegate (TestRecord x) { return x.RanAs(context); }));
            g.Record = r;
            if (r != null && r.PassesGate)
            {
                g.Allowed = true;
                g.Reason = "Tested: passed " + (r.Outcome == TestRecord.PassedWithWarnings ? "with warnings " : "")
                    + "in " + TestEnvironments.Name(r.Environment) + " on " + Day(r) + " (this exact package).";
                return g;
            }
            string what = r == null ? "Not tested." : "The last test of this exact package failed (" + Day(r) + ").";
            if (r == null && all.Exists(delegate (TestRecord x) { return x.PassesGate && !x.RanAs(context); }))
                what = context == InstallContext.System ? "Not tested as SYSTEM, as Intune runs it." : "Not tested as the signed-in user, as Intune runs it.";
            if (OverrideAllowed)
            {
                g.Allowed = g.Overridden = true;
                g.Reason = what + " You can publish without a passed test.";
            }
            else g.Reason = what + " Publish needs a passed test of this exact package.";
            return g;
        }

        // The newest record that settles it: a failed test, or a complete passed one. A later run that did not get that far,
        // such as one without the uninstall, takes nothing back.
        static TestRecord Deciding(List<TestRecord> all)
        {
            TestRecord best = null;
            foreach (TestRecord r in all)
            {
                if (r.Outcome != TestRecord.Failed && !r.PassesGate) continue;
                if (best == null || r.StartedUtc >= best.StartedUtc) best = r;
            }
            return best;
        }

        static string Day(TestRecord r)
        {
            return r.StartedUtc.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);
        }

        // Where published-without-a-test is written down. Tests replace it.
        public static string OverrideLog = Path.Combine(TestRecordStore.DefaultFolder(), "overrides.log");

        public static void RecordOverride(string fingerprint, string appName)
        {
            Usage.Count(UsageCounters.GateOverride);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(OverrideLog));
                File.AppendAllText(OverrideLog, LibraryJson.Utc(DateTime.UtcNow) + "\t" + Environment.UserName + "\t"
                    + (appName ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ') + "\t" + (fingerprint ?? "") + "\r\n", new UTF8Encoding(false));
            }
            catch (Exception) { }
        }
    }

    // What is inside an .intunewin, for its fingerprint. Unpacking takes a while, so the file list is kept by the SHA-256
    // of the .intunewin in intunewin-index.json.
    public static class IntuneWinContent
    {
        const int Keep = 30;
        static readonly object Gate = new object();

        // Replaced in tests.
        public static string IndexFile = Path.Combine(TestRecordStore.DefaultFolder(), "intunewin-index.json");

        public static List<KeyValuePair<string, string>> Read(string intunewin, Action<string> log)
        {
            if (string.IsNullOrEmpty(intunewin) || !File.Exists(intunewin)) throw new FileNotFoundException("That file is not there.");
            string sha = LibraryStore.HashFile(intunewin);
            Dictionary<string, object> index = ReadIndex();
            List<KeyValuePair<string, string>> list = FromIndex(Json.Get(index, sha ?? "") as List<object>);
            if (list != null) return list;

            string temp = Path.Combine(Path.Combine(Path.GetTempPath(), "PackVice"), "gate-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(temp);
                IntuneWin.Extract(intunewin, temp, log ?? delegate { });
                list = PackageFingerprint.Content(temp);
            }
            finally
            {
                try { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
                catch (Exception) { }
            }
            if (sha != null) Remember(sha, list);
            return list;
        }

        // The fingerprint of an .intunewin with the commands, rules and context of the package.
        public static string Fingerprint(string intunewin, AppPackage p, Action<string> log)
        {
            return PackageFingerprint.Compute(Read(intunewin, log), p);
        }

        static Dictionary<string, object> ReadIndex()
        {
            try
            {
                if (File.Exists(IndexFile)) return Json.Parse(File.ReadAllText(IndexFile, Encoding.UTF8)) as Dictionary<string, object>;
            }
            catch (Exception) { }
            return null;
        }

        // [path, hash, path, hash, ...], or null when the entry is not usable.
        static List<KeyValuePair<string, string>> FromIndex(List<object> flat)
        {
            if (flat == null || flat.Count % 2 != 0) return null;
            List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
            for (int i = 0; i < flat.Count; i += 2)
            {
                string path = Json.Text(flat[i]), hash = Json.Text(flat[i + 1]);
                if (path == null || hash == null || hash.Length != 64) return null;
                foreach (char c in hash) if (!Uri.IsHexDigit(c)) return null;
                list.Add(new KeyValuePair<string, string>(path, hash));
            }
            return list;
        }

        static void Remember(string sha, List<KeyValuePair<string, string>> list)
        {
            if (Settings.ReadOnly && IndexFile.StartsWith(TestRecordStore.DefaultFolder(), StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                lock (Gate)
                {
                    List<KeyValuePair<string, List<KeyValuePair<string, string>>>> all = new List<KeyValuePair<string, List<KeyValuePair<string, string>>>>();
                    Dictionary<string, object> old = ReadIndex();
                    if (old != null)
                        foreach (KeyValuePair<string, object> e in old)
                        {
                            List<KeyValuePair<string, string>> l = FromIndex(e.Value as List<object>);
                            if (l != null && e.Key != sha) all.Add(new KeyValuePair<string, List<KeyValuePair<string, string>>>(e.Key, l));
                        }
                    while (all.Count >= Keep) all.RemoveAt(0);
                    all.Add(new KeyValuePair<string, List<KeyValuePair<string, string>>>(sha, list));
                    JsonWriter w = new JsonWriter(true);
                    w.Begin(null);
                    foreach (KeyValuePair<string, List<KeyValuePair<string, string>>> e in all)
                    {
                        w.BeginArray(e.Key);
                        foreach (KeyValuePair<string, string> f in e.Value)
                        {
                            w.Str(null, f.Key);
                            w.Str(null, f.Value);
                        }
                        w.End();
                    }
                    w.End();
                    Directory.CreateDirectory(Path.GetDirectoryName(IndexFile));
                    SafeIo.WriteAtomic(IndexFile, w.ToString(), new UTF8Encoding(false));
                }
            }
            catch (Exception) { }
        }
    }
}
