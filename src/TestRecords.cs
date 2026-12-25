namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;

    // What one test of one package showed. Outcome: passed, passed-with-warnings, failed or incomplete.
    public sealed class TestRecord
    {
        public const string Passed = "passed", PassedWithWarnings = "passed-with-warnings", Failed = "failed", Incomplete = "incomplete";

        public string Fingerprint, IntuneWinSha256, Environment, Outcome;
        public DateTime StartedUtc, EndedUtc;
        public int? InstallExit, UninstallExit;
        public bool? DetectedAfterInstall, DetectedAfterUninstall;
        public List<string> Problems = new List<string>(), Warnings = new List<string>(), Leftovers = new List<string>();
        public string ResultsFolder, PackViceVersion, LibraryAppId, Version;

        // The install worked and was detected, the uninstall ran and worked, and the app was not detected after it.
        // Whether an exit code worked is in Outcome, which the verdict decided with the return codes of the package.
        public bool PassesGate
        {
            get
            {
                return (Outcome == Passed || Outcome == PassedWithWarnings)
                    && InstallExit.HasValue && DetectedAfterInstall == true
                    && UninstallExit.HasValue && DetectedAfterUninstall == false;
            }
        }

        public static string OutcomeText(SandboxOutcome o)
        {
            switch (o)
            {
                case SandboxOutcome.Passed: return Passed;
                case SandboxOutcome.PassedWithWarnings: return PassedWithWarnings;
                case SandboxOutcome.Failed: return Failed;
                default: return Incomplete;
            }
        }

        // IntuneWinSha256, LibraryAppId and Version are not in a report: the caller sets them.
        public static TestRecord FromReport(SandboxReport rep, SandboxVerdict v, string fingerprint, string env)
        {
            if (rep == null) throw new ArgumentNullException("rep");
            if (v == null) throw new ArgumentNullException("v");
            TestRecord r = new TestRecord();
            r.Fingerprint = fingerprint;
            r.Environment = env;
            r.Outcome = OutcomeText(v.Outcome);
            r.ResultsFolder = rep.Folder;
            r.PackViceVersion = AppInfo.Version;

            DateTime? started = null, ended = null;
            foreach (SandboxStep s in rep.Steps)
            {
                if (s.StartedUtc.HasValue && (!started.HasValue || s.StartedUtc.Value < started.Value)) started = s.StartedUtc;
                if (s.EndedUtc.HasValue && (!ended.HasValue || s.EndedUtc.Value > ended.Value)) ended = s.EndedUtc;
            }
            DateTime now = DateTime.UtcNow;
            r.StartedUtc = started ?? now;
            r.EndedUtc = ended ?? now;

            SandboxStep install = rep.Step("install");
            if (install != null) r.InstallExit = install.ExitCode;
            SandboxStep detect = rep.Step("detect-install");
            if (detect != null) r.DetectedAfterInstall = detect.Detected;
            // The last uninstall attempt and the check that belongs to it.
            SandboxStep uninstall = rep.Step("uninstall");
            if (uninstall != null)
            {
                r.UninstallExit = uninstall.ExitCode;
                SandboxStep after = rep.StepFor("detect-uninstall", uninstall.Attempt);
                if (after != null) r.DetectedAfterUninstall = after.Detected;
            }

            r.Problems.AddRange(v.Problems);
            r.Warnings.AddRange(v.Warnings);
            foreach (SandboxArpEntry e in rep.ArpLeft) r.Leftovers.Add(string.IsNullOrEmpty(e.DisplayName) ? e.KeyPath : e.DisplayName);
            return r;
        }
    }

    public interface ITestRecordStore
    {
        void Save(TestRecord r);
        // The record that started last, or null.
        TestRecord Newest(string fingerprint);
        List<TestRecord> All(string fingerprint);
    }

    // The answer of the test gate to "may this package be published?"
    public sealed class GateResult
    {
        public bool Allowed, Overridden;
        public string Reason;
        public TestRecord Record;
    }

    // Names a package by what is in it: the files, the commands, the detection rules and the install context.
    // The .intunewin cannot do that, because it is encrypted with a new key every time it is made.
    public static class PackageFingerprint
    {
        public const string Prefix = "pv1:";

        // "pv1:" and 64 hex digits. Throws DirectoryNotFoundException when the content folder is not there.
        public static string Compute(string contentFolder, AppPackage p)
        {
            if (p == null) throw new ArgumentNullException("p");
            if (string.IsNullOrEmpty(contentFolder) || !Directory.Exists(contentFolder))
                throw new DirectoryNotFoundException("The content folder was not found.");
            string root = Path.GetFullPath(contentFolder).TrimEnd('\\', '/');

            List<KeyValuePair<string, string>> files = new List<KeyValuePair<string, string>>();
            foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                files.Add(new KeyValuePair<string, string>(f.Substring(root.Length + 1).Replace('\\', '/'), f));
            files.Sort(delegate (KeyValuePair<string, string> a, KeyValuePair<string, string> b) { return string.CompareOrdinal(a.Key, b.Key); });

            // Intune wants every detection rule to match, so their order says nothing.
            List<string> rules = new List<string>();
            foreach (AppRule rule in p.Detection)
            {
                AppRule r = rule.Clone();
                if (r.ScriptText != null) r.ScriptText = Normalize(r.ScriptText);
                JsonWriter w = new JsonWriter(true);
                LibraryJson.WriteRule(w, null, r);
                rules.Add(w.ToString());
            }
            rules.Sort(StringComparer.Ordinal);

            using (SHA256 sha = SHA256.Create())
            using (MemoryStream m = new MemoryStream())
            using (BinaryWriter b = new BinaryWriter(m, new UTF8Encoding(false)))
            {
                // Every text is written with its length before it, so no two packages give the same bytes.
                b.Write(files.Count);
                foreach (KeyValuePair<string, string> f in files)
                {
                    b.Write(f.Key);
                    using (FileStream s = new FileStream(f.Value, FileMode.Open, FileAccess.Read, FileShare.Read))
                        b.Write(sha.ComputeHash(s));
                }
                b.Write(Normalize(p.InstallCommand));
                b.Write(Normalize(p.UninstallCommand));
                b.Write(rules.Count);
                foreach (string rule in rules) b.Write(rule);
                b.Write(p.Context.ToString());
                b.Flush();

                StringBuilder hex = new StringBuilder(Prefix);
                foreach (byte x in sha.ComputeHash(m.ToArray())) hex.Append(x.ToString("x2", CultureInfo.InvariantCulture));
                return hex.ToString();
            }
        }

        // One kind of line end, no spaces at the end of a line, nothing blank before or after.
        static string Normalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            string[] lines = s.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++) lines[i] = lines[i].TrimEnd();
            return string.Join("\n", lines).Trim();
        }
    }
}
