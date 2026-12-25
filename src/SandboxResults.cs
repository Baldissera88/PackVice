namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    public sealed class SandboxStep
    {
        public string Name, Command, Output, Error;
        public int? ExitCode;
        public DateTime? StartedUtc, EndedUtc;
        public bool TimedOut, AsSystem, Bit32;
        // The number of the uninstall attempt in a sandbox that waits for the button (1, 2, ...). 0: not an attempt.
        public int Attempt;
        // detect steps only
        public bool? Detected;

        public bool IsDetect { get { return Name != null && Name.StartsWith("detect", StringComparison.Ordinal); } }

        public double Seconds
        {
            get { return StartedUtc.HasValue && EndedUtc.HasValue ? (EndedUtc.Value - StartedUtc.Value).TotalSeconds : 0; }
        }
    }

    // A new entry of the Uninstall key that appeared during the install.
    public sealed class SandboxArpEntry
    {
        public string KeyPath, DisplayName, DisplayVersion, Publisher, UninstallString, QuietUninstallString, ProductCode;
        public bool View32;
    }

    public enum SandboxOutcome { Passed, PassedWithWarnings, Failed, Incomplete }

    public sealed class SandboxVerdict
    {
        public SandboxOutcome Outcome;
        // One sentence for every failed point.
        public List<string> Problems = new List<string>();
        public List<string> Notes = new List<string>();
        // Things that do not fail the test but need a look, like entries that stay after the uninstall.
        public List<string> Warnings = new List<string>();

        // Passed, with or without warnings.
        public bool IsPass { get { return Outcome == SandboxOutcome.Passed || Outcome == SandboxOutcome.PassedWithWarnings; } }

        public string Headline
        {
            get
            {
                switch (Outcome)
                {
                    case SandboxOutcome.Passed: return "Passed";
                    case SandboxOutcome.PassedWithWarnings: return "Passed with warnings";
                    case SandboxOutcome.Failed: return "Failed";
                    default: return "Not finished";
                }
            }
        }
    }

    public sealed class SandboxReport
    {
        public string Folder;
        public int Version;
        // steps.json was read
        public bool Valid;
        // done.flag is there
        public bool Done;
        public List<SandboxStep> Steps = new List<SandboxStep>();
        public List<SandboxArpEntry> ArpNew = new List<SandboxArpEntry>();
        // New entries that are still there after the uninstall
        public List<SandboxArpEntry> ArpLeft = new List<SandboxArpEntry>();
        // Paths relative to the results folder
        public List<string> Logs = new List<string>();
        public string Error;
        // When the run started and ended by the clock of this PC. null for a report that was only read from disk.
        public DateTime? HostStartedUtc, HostEndedUtc;
        // right (the default, also for old results), wait or none: what the person chose for the uninstall
        public string Mode = "right";
        // The sandbox window was closed before Finish. The report ends where the sandbox stopped.
        public bool Closed;

        public bool WaitMode { get { return string.Equals(Mode, "wait", StringComparison.OrdinalIgnoreCase); } }

        // The step by name. With attempts it is the last one.
        public SandboxStep Step(string name)
        {
            SandboxStep found = null;
            foreach (SandboxStep s in Steps) if (string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)) found = s;
            return found;
        }

        // The step of one attempt (an uninstall and its detection after it).
        public SandboxStep StepFor(string name, int attempt)
        {
            SandboxStep found = null;
            foreach (SandboxStep s in Steps) if (string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase) && s.Attempt == attempt) found = s;
            return found;
        }

        // The uninstall steps in the order they ran: one without a button, or one for every press of Uninstall now.
        public List<SandboxStep> Uninstalls()
        {
            List<SandboxStep> l = new List<SandboxStep>();
            foreach (SandboxStep s in Steps) if (string.Equals(s.Name, "uninstall", StringComparison.OrdinalIgnoreCase)) l.Add(s);
            return l;
        }

        public string LogPath(string relative)
        {
            return Folder == null ? relative : Path.Combine(Folder, relative);
        }

        static bool Passes(int code, List<ReturnCode> codes)
        {
            ReturnCodeKind k = KindOf(code, codes);
            return k == ReturnCodeKind.Success || k == ReturnCodeKind.SoftReboot || k == ReturnCodeKind.HardReboot;
        }

        public static ReturnCodeKind KindOf(int code, List<ReturnCode> codes)
        {
            if (codes == null) codes = AppPackage.StandardReturnCodes();
            foreach (ReturnCode c in codes) if (c.Code == code) return c.Kind;
            return ReturnCodeKind.Failed;
        }

        // What an exit code means: the return code kind, and a hint for the common MSI codes.
        public static string Meaning(int code, List<ReturnCode> codes)
        {
            string kind;
            switch (KindOf(code, codes))
            {
                case ReturnCodeKind.Success: kind = "success"; break;
                case ReturnCodeKind.SoftReboot: kind = "success, a restart is wanted"; break;
                case ReturnCodeKind.HardReboot: kind = "success, a restart is required"; break;
                case ReturnCodeKind.Retry: kind = "Intune would retry later"; break;
                default: kind = "failed"; break;
            }
            string hint = Hint(code);
            return hint == null ? kind : kind + ". " + hint;
        }

        public static string Hint(int code)
        {
            switch (code)
            {
                case 1602: return "The user cancelled the installation.";
                case 1603: return "Fatal error during the installation. Open the MSI log and look for the line with return value 3.";
                case 1605: return "The product is not installed, so there is nothing to remove.";
                case 1618: return "Another installation is already running.";
                case 1619: return "The MSI file could not be opened. Check the path and that the file is not damaged.";
                case 1620: return "The MSI file could not be opened as an installation package.";
                case 1638: return "Another version of this product is already installed.";
                case 1641: return "The installer started a restart.";
                case 1707: return "The installation finished.";
                case 3010: return "A restart is needed to finish.";
                case -1: return "The command did not return an exit code.";
            }
            return null;
        }

        public SandboxVerdict Verdict(List<ReturnCode> codes)
        {
            SandboxVerdict v = new SandboxVerdict();
            SandboxStep install = Step("install");
            if (install == null)
            {
                if (!Done && !Valid && string.IsNullOrEmpty(Error))
                {
                    v.Outcome = SandboxOutcome.Incomplete;
                    v.Problems.Add("The test has not finished yet.");
                    return v;
                }
                v.Outcome = SandboxOutcome.Failed;
                v.Problems.Add(Closed ? "The Windows Sandbox window was closed before the install ran."
                    : string.IsNullOrEmpty(Error)
                    ? "The sandbox ended before the install ran."
                    : "The test stopped before the install ran: " + Error);
                return v;
            }

            bool installOk = false;
            if (install.TimedOut) v.Problems.Add("The install did not finish in time and was stopped.");
            else if (!install.ExitCode.HasValue) v.Problems.Add("The install did not return an exit code.");
            else if (!Passes(install.ExitCode.Value, codes))
                v.Problems.Add("The install ended with exit code " + install.ExitCode.Value.ToString(CultureInfo.InvariantCulture) + " (" + Meaning(install.ExitCode.Value, codes) + ").");
            else installOk = true;

            SandboxStep detect = Step("detect-install");
            if (installOk)
            {
                if (detect == null) v.Problems.Add("The detection rule was not checked after the install.");
                else if (detect.Detected != true)
                    v.Problems.Add("Installed, but the detection rule did not find the app. Check the rule, or use one of the new uninstall entries below.");
            }

            SandboxStep uninstall = Step("uninstall");
            if (uninstall == null)
            {
                if (string.Equals(Mode, "none", StringComparison.OrdinalIgnoreCase)) v.Notes.Add("The uninstall was not tested, because you chose not to uninstall.");
                else if (WaitMode) v.Notes.Add(Closed ? "The uninstall was not tested: the sandbox was closed before you tried it." : "The uninstall was not tested: you finished without uninstalling.");
                else v.Notes.Add("The uninstall was not tested.");
            }
            else
            {
                if (uninstall.TimedOut) v.Problems.Add("The uninstall did not finish in time and was stopped.");
                else if (!uninstall.ExitCode.HasValue) v.Problems.Add("The uninstall did not return an exit code.");
                else if (!Passes(uninstall.ExitCode.Value, codes))
                    v.Problems.Add("The uninstall ended with exit code " + uninstall.ExitCode.Value.ToString(CultureInfo.InvariantCulture) + " (" + Meaning(uninstall.ExitCode.Value, codes) + ").");
                SandboxStep after = StepFor("detect-uninstall", uninstall.Attempt);
                if (after != null && after.Detected == true)
                    v.Problems.Add("Uninstalled, but the detection rule still finds the app. The rule may match something that stays behind, or the uninstall left the app in place.");
            }

            // The earlier attempts of a sandbox that waited: the report is about the last one.
            List<SandboxStep> all = Uninstalls();
            for (int i = 0; i + 1 < all.Count; i++)
            {
                SandboxStep a = all[i];
                SandboxStep ad = StepFor("detect-uninstall", a.Attempt);
                string what = a.TimedOut ? "stopped after the time limit" : a.ExitCode.HasValue ? "exit code " + a.ExitCode.Value.ToString(CultureInfo.InvariantCulture) : "no exit code";
                string left = ad == null ? "" : ad.Detected == true ? ", the app was still detected" : ", the app was not detected afterwards";
                v.Notes.Add("Earlier attempt " + (a.Attempt > 0 ? a.Attempt.ToString(CultureInfo.InvariantCulture) : (i + 1).ToString(CultureInfo.InvariantCulture)) + ": " + what + left + ".");
            }
            if (Closed && uninstall != null) v.Notes.Add("The Windows Sandbox window was closed before you finished. This report ends there.");
            if (!string.IsNullOrEmpty(Error)) v.Notes.Add("The sandbox script reported: " + Error);
            foreach (SandboxArpEntry e in ArpLeft)
            {
                string name = string.IsNullOrEmpty(e.DisplayName) ? e.KeyPath : e.DisplayName;
                // The name of many apps has the version in it already.
                if (!string.IsNullOrEmpty(e.DisplayName) && !string.IsNullOrEmpty(e.DisplayVersion) && e.DisplayName.IndexOf(e.DisplayVersion, StringComparison.OrdinalIgnoreCase) < 0) name += " " + e.DisplayVersion;
                v.Warnings.Add("Left behind after the uninstall: " + name + ".");
            }
            if (v.Problems.Count > 0) v.Outcome = SandboxOutcome.Failed;
            else v.Outcome = v.Warnings.Count > 0 ? SandboxOutcome.PassedWithWarnings : SandboxOutcome.Passed;
            return v;
        }
    }

    // What the sandbox is doing now (status.json).
    public sealed class SandboxLive
    {
        public string Step, State;
        public DateTime? Utc;
        // The uninstall attempt of a sandbox that waits, 0 before the first.
        public int Attempt;

        // The sandbox has installed and waits for the person to uninstall or finish.
        public bool IsWaiting { get { return Step == "waiting-uninstall"; } }

        public string Text
        {
            get
            {
                string tail = Attempt > 1 && Step != "waiting-uninstall" && Step != "logs" && Step != "done" ? " (attempt " + Attempt.ToString(CultureInfo.InvariantCulture) + ")" : "";
                switch (Step)
                {
                    case "waiting-uninstall": return "The app is installed and the sandbox waits for you";
                    case "copy": return "Copying the package";
                    case "arp-before": return "Reading the installed apps";
                    case "install": return "Installing";
                    case "detect-install": return "Checking the detection rule";
                    case "arp-after": return "Reading the installed apps again";
                    case "uninstall": return "Uninstalling" + tail;
                    case "detect-uninstall": return "Checking the detection rule again" + tail;
                    case "arp-after-uninstall": return "Looking for what the uninstall left behind" + tail;
                    case "logs": return "Collecting logs";
                    case "done": return "Done";
                }
                return Step ?? "";
            }
        }
    }

    public static class SandboxResults
    {
        public const string StepsFile = "steps.json";
        public const string DoneFile = "done.flag";
        public const string StatusFile = "status.json";

        // Reads the results folder of a run. Never throws for a missing or broken file: the report says what is missing.
        public static SandboxReport Read(string folder)
        {
            SandboxReport r = new SandboxReport();
            r.Folder = folder;
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return r;
            r.Done = File.Exists(Path.Combine(folder, DoneFile));
            string stepsPath = Path.Combine(folder, StepsFile);
            if (!File.Exists(stepsPath))
            {
                if (r.Done) r.Error = "The sandbox ended without writing a result.";
                return r;
            }
            Dictionary<string, object> d;
            try
            {
                bool complete;
                string text = File.ReadAllText(stepsPath, Encoding.UTF8);
                d = Json.Parse(text, out complete) as Dictionary<string, object>;
                if (!complete) d = null;
            }
            catch (Exception) { d = null; }
            if (d == null)
            {
                r.Error = "The result file of the sandbox could not be read.";
                return r;
            }
            r.Valid = true;
            long? ver = Json.Long(Json.Get(d, "version"));
            r.Version = ver.HasValue ? (int)ver.Value : 0;
            r.Error = Json.Text(Json.Get(d, "error"));
            string mode = Json.Text(Json.Get(d, "mode"));
            if (string.Equals(mode, "wait", StringComparison.OrdinalIgnoreCase) || string.Equals(mode, "none", StringComparison.OrdinalIgnoreCase)) r.Mode = mode.ToLowerInvariant();
            foreach (object o in List(Json.Get(d, "steps")))
            {
                Dictionary<string, object> s = o as Dictionary<string, object>;
                if (s == null) continue;
                SandboxStep st = new SandboxStep();
                st.Name = Json.Text(Json.Get(s, "name"));
                if (string.IsNullOrEmpty(st.Name)) continue;
                st.Command = Json.Text(Json.Get(s, "command"));
                st.Output = Json.Text(Json.Get(s, "output"));
                st.Error = Json.Text(Json.Get(s, "error"));
                long? code = Json.Long(Json.Get(s, "exitCode"));
                if (code.HasValue) st.ExitCode = unchecked((int)code.Value);
                st.StartedUtc = Time(Json.Get(s, "startedUtc"));
                st.EndedUtc = Time(Json.Get(s, "endedUtc"));
                st.TimedOut = Flag(Json.Get(s, "timedOut")) == true;
                st.AsSystem = Flag(Json.Get(s, "asSystem")) == true;
                st.Bit32 = Flag(Json.Get(s, "bit32")) == true;
                st.Detected = Flag(Json.Get(s, "detected"));
                long? attempt = Json.Long(Json.Get(s, "attempt"));
                if (attempt.HasValue && attempt.Value > 0 && attempt.Value < 1000) st.Attempt = (int)attempt.Value;
                r.Steps.Add(st);
            }
            ReadEntries(Json.Get(d, "arpNew"), r.ArpNew);
            ReadEntries(Json.Get(d, "arpLeft"), r.ArpLeft);
            foreach (object o in List(Json.Get(d, "logs")))
            {
                string l = Json.Text(o);
                if (!string.IsNullOrEmpty(l) && SafeRelative(l)) r.Logs.Add(l);
            }
            return r;
        }

        static void ReadEntries(object list, List<SandboxArpEntry> into)
        {
            foreach (object o in List(list))
            {
                Dictionary<string, object> a = o as Dictionary<string, object>;
                if (a == null) continue;
                SandboxArpEntry e = new SandboxArpEntry();
                e.KeyPath = Json.Text(Json.Get(a, "keyPath"));
                if (string.IsNullOrEmpty(e.KeyPath)) continue;
                e.View32 = Flag(Json.Get(a, "view32")) == true;
                e.DisplayName = Json.Text(Json.Get(a, "displayName"));
                e.DisplayVersion = Json.Text(Json.Get(a, "displayVersion"));
                e.Publisher = Json.Text(Json.Get(a, "publisher"));
                e.UninstallString = Json.Text(Json.Get(a, "uninstallString"));
                e.QuietUninstallString = Json.Text(Json.Get(a, "quietUninstallString"));
                e.ProductCode = Json.Text(Json.Get(a, "productCode"));
                into.Add(e);
            }
        }

        // The live step from status.json, or null.
        public static SandboxLive ReadStatus(string folder)
        {
            try
            {
                string path = Path.Combine(folder, StatusFile);
                if (!File.Exists(path)) return null;
                Dictionary<string, object> d = Json.Parse(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
                if (d == null) return null;
                SandboxLive s = new SandboxLive();
                s.Step = Json.Text(Json.Get(d, "step"));
                s.State = Json.Text(Json.Get(d, "state"));
                s.Utc = Time(Json.Get(d, "utc"));
                long? attempt = Json.Long(Json.Get(d, "attempt"));
                if (attempt.HasValue && attempt.Value > 0 && attempt.Value < 1000) s.Attempt = (int)attempt.Value;
                return s;
            }
            catch (Exception) { return null; }
        }

        public static bool IsDone(string folder)
        {
            return !string.IsNullOrEmpty(folder) && File.Exists(Path.Combine(folder, DoneFile));
        }

        // Log names come from the sandbox, so they may not leave the results folder.
        static bool SafeRelative(string l)
        {
            if (Path.IsPathRooted(l) || l.IndexOf(':') >= 0) return false;
            foreach (string part in l.Split('\\', '/')) if (part == "..") return false;
            return true;
        }

        static IEnumerable<object> List(object o)
        {
            List<object> l = o as List<object>;
            if (l != null) return l;
            return new object[0];
        }

        static bool? Flag(object o)
        {
            if (o == null) return null;
            if (o is bool) return (bool)o;
            string s = Json.Text(o);
            if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
            if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return false;
            return null;
        }

        static DateTime? Time(object o)
        {
            string s = Json.Text(o);
            DateTime t;
            if (s != null && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) return t;
            return null;
        }
    }
}

namespace PackVice
{
    public static class SandboxArpExtensions
    {
        // The new uninstall entry as an installed app, so InstalledAppRules and UninstallGuess can work on it.
        public static InstalledApp ToInstalledApp(this SandboxArpEntry e)
        {
            InstalledApp a = new InstalledApp();
            a.Name = e.DisplayName;
            a.Version = e.DisplayVersion;
            a.Publisher = e.Publisher;
            a.KeyPath = e.KeyPath;
            string path = e.KeyPath ?? "";
            int i = path.LastIndexOf('\\');
            a.KeyName = i >= 0 ? path.Substring(i + 1) : path;
            a.View32 = e.View32;
            a.Scope = path.StartsWith("HKEY_CURRENT_USER", System.StringComparison.OrdinalIgnoreCase) ? InstalledScope.User : InstalledScope.Machine;
            a.UninstallString = e.UninstallString;
            a.QuietUninstallString = e.QuietUninstallString;
            a.IsMsi = !string.IsNullOrEmpty(e.ProductCode);
            a.ProductCode = e.ProductCode;
            return a;
        }
    }
}
