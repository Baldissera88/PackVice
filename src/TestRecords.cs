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
        // How the commands ran. null in an old record: the default run, as SYSTEM.
        public bool? AsSystem, Run32Bit;

        // The test ran as Intune runs a package of this context.
        public bool RanAs(InstallContext context)
        {
            return (AsSystem ?? true) == (context == InstallContext.System);
        }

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
            // The clock of this PC decides which test is the newer one; the clock of a test machine can be far off.
            r.StartedUtc = rep.HostStartedUtc ?? started ?? now;
            r.EndedUtc = rep.HostEndedUtc ?? ended ?? now;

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
            return Compute(Content(contentFolder), p);
        }

        // The relative path (with /) and the SHA-256 in hex of every file, sorted. It can be kept, so a fingerprint can be
        // made again after the commands or rules changed without reading the files again.
        public static List<KeyValuePair<string, string>> Content(string contentFolder)
        {
            if (string.IsNullOrEmpty(contentFolder) || !Directory.Exists(contentFolder))
                throw new DirectoryNotFoundException("The content folder was not found.");
            string root = Path.GetFullPath(contentFolder).TrimEnd('\\', '/');

            List<KeyValuePair<string, string>> files = new List<KeyValuePair<string, string>>();
            foreach (string f in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                files.Add(new KeyValuePair<string, string>(f.Substring(root.Length + 1).Replace('\\', '/'), f));
            files.Sort(delegate (KeyValuePair<string, string> a, KeyValuePair<string, string> b) { return string.CompareOrdinal(a.Key, b.Key); });

            using (SHA256 sha = SHA256.Create())
            {
                for (int i = 0; i < files.Count; i++)
                {
                    using (FileStream s = new FileStream(files[i].Value, FileMode.Open, FileAccess.Read, FileShare.Read))
                        files[i] = new KeyValuePair<string, string>(files[i].Key, Hex(sha.ComputeHash(s)));
                }
            }
            return files;
        }

        // The same from a list that Content made.
        public static string Compute(List<KeyValuePair<string, string>> content, AppPackage p)
        {
            if (content == null) throw new ArgumentNullException("content");
            if (p == null) throw new ArgumentNullException("p");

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
                b.Write(content.Count);
                foreach (KeyValuePair<string, string> f in content)
                {
                    b.Write(f.Key);
                    b.Write(Bytes(f.Value));
                }
                b.Write(Normalize(p.InstallCommand));
                b.Write(Normalize(p.UninstallCommand));
                b.Write(rules.Count);
                foreach (string rule in rules) b.Write(rule);
                b.Write(p.Context.ToString());
                b.Flush();
                return Prefix + Hex(sha.ComputeHash(m.ToArray()));
            }
        }

        static string Hex(byte[] data)
        {
            StringBuilder hex = new StringBuilder(data.Length * 2);
            foreach (byte x in data) hex.Append(x.ToString("x2", CultureInfo.InvariantCulture));
            return hex.ToString();
        }

        static byte[] Bytes(string hex)
        {
            byte[] b = new byte[hex.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = byte.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            return b;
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
