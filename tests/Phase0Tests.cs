namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    // The shared parts of 4.0: the command line, the registries, the package fingerprint and the test record.
    public static class Phase0Tests
    {
        sealed class EchoCommand : ICliCommand
        {
            public CliContext Seen;
            public int Code;
            public Exception Throws;
            public bool ReadOnlySeen;

            public string Name { get { return "test"; } }
            public string Usage { get { return "test --app <id>"; } }

            public int Run(CliContext c)
            {
                Seen = c;
                ReadOnlySeen = Settings.ReadOnly;
                if (Throws != null) throw Throws;
                c.Job.Progress(10, "A progress line");
                c.Out.WriteLine("Done with \u00c6");
                c.Data["name"] = "R\u00f8d";
                c.Data["count"] = 2;
                c.Data["list"] = new List<string>(new string[] { "a", "b" });
                c.Data["none"] = null;
                return Code;
            }
        }

        public static void Run()
        {
            string work = Path.Combine(Path.GetTempPath(), "pv-phase0-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            string oldLog = Cli.LogFolder;
            Func<string, ICliCommand> oldCreate = CliRegistry.Create;
            try
            {
                Cli.LogFolder = Path.Combine(work, "Logs");
                Verbs();
                Parsing();
                Envelope();
                HelpAndVersion();
                Log(Cli.LogFolder);
                Registries();
                Fingerprint(work);
                Records();
                Routes();
            }
            finally
            {
                Cli.LogFolder = oldLog;
                CliRegistry.Create = oldCreate;
                try { Directory.Delete(work, true); }
                catch (IOException) { }
            }
        }

        static void Verbs()
        {
            foreach (string v in CliRegistry.Verbs) T.Check(Cli.IsCommand(new string[] { v }), "cli: verb " + v);
            T.Check(Cli.IsCommand(new string[] { "--json", "TEST" }), "cli: --json before the verb, any case");
            T.Check(Cli.IsCommand(new string[] { "help" }) && Cli.IsCommand(new string[] { "--version" }) && Cli.IsCommand(new string[] { "--help" }), "cli: help and version");
            T.Check(!Cli.IsCommand(new string[0]) && !Cli.IsCommand(null), "cli: no arguments open the window");
            T.Check(!Cli.IsCommand(new string[] { @"C:\x\Example Notes.msi" }), "cli: a file opens the window");
            T.Check(!Cli.IsCommand(new string[] { "--to", "sandbox", "test" }), "cli: window options open the window");
            T.Check(!Cli.IsCommand(new string[] { "--shot", "a.png" }), "cli: a screenshot run is not a command");
            T.Check(!Cli.IsCommand(new string[] { "--apply-update" }), "cli: the update helper is not a command");
            T.Check(!Cli.ConsoleBuild, "cli: the tests are not the console build");
        }

        static void Parsing()
        {
            CliContext c = Cli.Parse(new string[] { "watch", "run", "--app", "example-notes", "--dry-run", "--Json", "--uninstall=--silent", "--install", "setup.exe /S", "--assign", "tail", "--last" });
            T.Equal("run,tail", string.Join(",", c.Positional.ToArray()), "cli: positional arguments without the verb");
            T.Equal("example-notes", c.Options["APP"], "cli: --key value, key in any case");
            T.Equal("true", c.Options["dry-run"], "cli: a flag");
            T.Equal("--silent", c.Options["uninstall"], "cli: --key=value with a value that starts with --");
            T.Equal("setup.exe /S", c.Options["install"], "cli: a value with spaces");
            T.Equal("true", c.Options["assign"], "cli: a flag takes no value");
            T.Equal("true", c.Options["last"], "cli: a key at the end");
            T.Check(c.Json && !c.Options.ContainsKey("json"), "cli: --json is not an option");
            c = Cli.Parse(new string[] { "--json", "doc", "--", "--x" });
            T.Check(c.Json && c.Positional.Count == 1 && c.Positional[0] == "--x", "cli: -- ends the options");
        }

        static int Call(out string output, out string error, params string[] args)
        {
            StringWriter o = new StringWriter(), e = new StringWriter();
            int code = Cli.Run(args, o, e, CancellationToken.None);
            output = o.ToString().Trim();
            error = e.ToString().Trim();
            return code;
        }

        static Dictionary<string, object> Answer(string text)
        {
            return Json.Parse(text) as Dictionary<string, object>;
        }

        static void Envelope()
        {
            EchoCommand echo = new EchoCommand();
            CliRegistry.Create = delegate (string verb) { return verb == "test" ? echo : null; };
            string o, e;

            int code = Call(out o, out e, "test", "--app", "x", "--json");
            T.Equal(CliExit.Ok, code, "cli: exit code of the command");
            T.Check(o.IndexOf('\n') < 0 && e.Length == 0, "cli: one line, nothing on stderr");
            foreach (char ch in o) if (ch > 126) { T.Check(false, "cli: the JSON is ASCII"); break; }
            Dictionary<string, object> d = Answer(o);
            T.Equal("ok,code,command,message,data", string.Join(",", new List<string>(d.Keys).ToArray()), "cli: envelope keys");
            T.Equal(true, d["ok"], "cli: ok");
            T.Equal(0L, Json.Long(d["code"]), "cli: code");
            T.Equal("test", Json.Text(d["command"]), "cli: command");
            T.Equal("Done with \u00c6", Json.Text(d["message"]), "cli: message holds what was written, not the progress");
            Dictionary<string, object> data = (Dictionary<string, object>)d["data"];
            T.Equal("R\u00f8d", Json.Text(data["name"]), "cli: text in data");
            T.Equal(2L, Json.Long(data["count"]), "cli: number in data");
            T.Equal(2, ((List<object>)data["list"]).Count, "cli: list in data");
            T.Check(data.ContainsKey("none") && data["none"] == null, "cli: null in data");
            T.Equal("x", echo.Seen.Options["app"], "cli: the command sees its options");
            T.Check(!echo.ReadOnlySeen || Settings.ReadOnly, "cli: only the snapshot turns settings read only");

            echo.Code = CliExit.GateBlocked;
            code = Call(out o, out e, "--json", "test");
            d = Answer(o);
            T.Check(code == 3 && d["ok"].Equals(false) && Json.Long(d["code"]) == 3, "cli: a failed command");

            echo.Code = CliExit.Ok;
            code = Call(out o, out e, "test");
            T.Equal("A progress line|Done with \u00c6", o.Replace("\r", "").Replace('\n', '|'), "cli: plain lines without --json");

            echo.Throws = new InvalidOperationException("It broke.");
            code = Call(out o, out e, "test");
            T.Check(code == CliExit.Failed && o.Length == 0 && e.Contains("It broke."), "cli: an exception is exit code 1 on stderr");
            code = Call(out o, out e, "test", "--json");
            T.Check(code == CliExit.Failed && Json.Text(Answer(o)["message"]).Contains("It broke."), "cli: an exception in the envelope");
            echo.Throws = new OperationCanceledException();
            T.Equal(CliExit.Cancelled, Call(out o, out e, "test"), "cli: cancelled is exit code 6");

            code = Call(out o, out e, "build", "--json");
            T.Check(code == CliExit.Usage && Json.Text(Answer(o)["message"]).Contains("not available in this build"), "cli: a missing class");
            code = Call(out o, out e, "frobnicate");
            T.Check(code == CliExit.Usage && e.Contains("Unknown command: frobnicate"), "cli: an unknown command");
        }

        static void HelpAndVersion()
        {
            CliRegistry.Create = CliRegistry.CreateByName;
            string o, e;
            T.Equal(CliExit.Ok, Call(out o, out e, "--version"), "cli: --version");
            T.Equal("PackVice " + AppInfo.Version, o, "cli: the version line");
            Call(out o, out e, "--version", "--json");
            T.Equal(AppInfo.Version, Json.Text(((Dictionary<string, object>)Answer(o)["data"])["version"]), "cli: version in data");

            T.Equal(CliExit.Ok, Call(out o, out e, "help"), "cli: help");
            foreach (string v in CliRegistry.Verbs) T.Check(o.Contains("  " + v), "cli: help lists " + v);
            T.Equal(CliExit.Ok, Call(out o, out e), "cli: no arguments give help");
            T.Check(o.Contains("Usage: PackVice"), "cli: help text");
            Call(out o, out e, "help", "--json");
            Dictionary<string, object> data = (Dictionary<string, object>)Answer(o)["data"];
            T.Equal(CliRegistry.Verbs.Length, ((List<object>)data["commands"]).Count, "cli: help --json lists every command");
            Call(out o, out e, "watch", "--help", "--json");
            data = (Dictionary<string, object>)Answer(o)["data"];
            T.Equal(1, ((List<object>)data["commands"]).Count, "cli: <command> --help is about that command");
        }

        static void Log(string folder)
        {
            string line = Cli.LogLine("Hello ]LOG]!> there", 3, new DateTime(2026, 1, 2, 3, 4, 5, 6), TimeSpan.FromHours(1), 7);
            T.Equal("<![LOG[Hello ] LOG]!> there]LOG]!><time=\"03:04:05.006-060\" date=\"01-02-2026\" component=\"PackVice\" context=\"\" type=\"3\" thread=\"7\" file=\"\">", line, "cli: CMTrace line");
            string[] files = Directory.GetFiles(folder, "cli-????????.log");
            T.Check(files.Length >= 1, "cli: the log file is there");
            string text = File.ReadAllText(files[0]);
            T.Check(text.Contains("command test, options: app"), "cli: the command and the option names are logged");
            T.Check(!text.Contains("setup.exe"), "cli: option values are not logged");
        }

        // The pages and settings sections are window code that is not built into the tests, so their classes are looked
        // up in the sources.
        static void Registries()
        {
            CliRegistry.Create = CliRegistry.CreateByName;
            T.Equal(CliRegistry.Classes.Length, CliRegistry.Verbs.Length, "cli registry: a verb for every class");
            foreach (string verb in CliRegistry.Verbs)
            {
                ICliCommand c = CliRegistry.CreateByName(verb);
                T.Check(c != null, "cli registry: class of " + verb);
                if (c == null) continue;
                T.Equal(verb, c.Name, "cli registry: name of " + verb);
                T.Check(c.Usage.StartsWith(verb, StringComparison.Ordinal), "cli registry: usage of " + verb);
            }

            string d = Directory.GetCurrentDirectory();
            if (!Directory.Exists(Path.Combine(d, "src"))) { T.Skip("sources not found"); return; }
            StringBuilder all = new StringBuilder();
            foreach (string f in Directory.GetFiles(Path.Combine(d, "src"), "*.cs")) all.Append(File.ReadAllText(f)).Append('\n');
            string source = all.ToString();
            foreach (PageInfo p in PageRegistry.All)
                T.Check(Regex.IsMatch(source, @"\bclass " + p.ClassName + @"\s*:\s*ToolPage\b"), "registry: page class " + p.ClassName);
            foreach (string name in SettingsRegistry.Sections)
                T.Check(Regex.IsMatch(source, @"\bclass " + name + @"\s*:\s*ISettingsSection\b"), "registry: settings class " + name);

            T.Equal("CapturePage", PageRegistry.Find(PageIds.Capture).ClassName, "registry: Capture an install");
            T.Equal(PageGroups.Build, PageRegistry.Find(PageIds.Capture).Group, "registry: capture is in Build");
            T.Equal("WatchPage", PageRegistry.Find(PageIds.Watch).ClassName, "registry: Update watch");
            T.Equal(PageGroups.Intune, PageRegistry.Find(PageIds.Watch).Group, "registry: watch is in Intune");
            T.Equal(PolicyNames.DisableUpdateWatch, PageRegistry.Find(PageIds.Watch).HiddenByPolicy, "registry: watch policy");
        }

        static string Make(string work, string name, string[] order)
        {
            string folder = Path.Combine(work, name);
            foreach (string f in order)
            {
                string path = Path.Combine(folder, f);
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, "content of " + Path.GetFileName(f));
            }
            return folder;
        }

        static AppPackage Package()
        {
            AppPackage p = new AppPackage();
            p.InstallCommand = "setup.exe /S\r\necho done";
            p.UninstallCommand = "uninstall.exe /S";
            AppRule file = new AppRule();
            file.Kind = RuleKind.File;
            file.Path = @"C:\Program Files\Example Notes";
            file.FileOrFolder = "notes.exe";
            p.Detection.Add(file);
            AppRule script = new AppRule();
            script.Kind = RuleKind.Script;
            script.ScriptText = "if ($true)\r\n{ 'yes' }";
            p.Detection.Add(script);
            return p;
        }

        static void Fingerprint(string work)
        {
            string sub = "data" + Path.DirectorySeparatorChar;
            string a = Make(work, "a", new string[] { "setup.exe", "b.txt", sub + "c.txt" });
            string b = Make(work, "b", new string[] { sub + "c.txt", "b.txt", "setup.exe" });
            AppPackage p = Package();
            string first = PackageFingerprint.Compute(a, p);
            T.Check(Regex.IsMatch(first, "^pv1:[0-9a-f]{64}$"), "fingerprint: form " + first);
            T.Equal(first, PackageFingerprint.Compute(b, p), "fingerprint: the order the files were written in does not count");
            T.Equal(first, PackageFingerprint.Compute(a + Path.DirectorySeparatorChar, p), "fingerprint: a separator at the end does not count");

            AppPackage q = Package();
            q.InstallCommand = "  setup.exe /S\necho done\r\n";
            q.Detection[1].ScriptText = "if ($true)\n{ 'yes' }";
            q.Detection.Reverse();
            q.Name = "Another name";
            q.Version = "9.9";
            T.Equal(first, PackageFingerprint.Compute(a, q), "fingerprint: line ends, rule order and names do not count");

            q = Package();
            q.InstallCommand = "setup.exe /quiet";
            T.Check(PackageFingerprint.Compute(a, q) != first, "fingerprint: the install command counts");
            q = Package();
            q.UninstallCommand = null;
            T.Check(PackageFingerprint.Compute(a, q) != first, "fingerprint: the uninstall command counts");
            q = Package();
            q.Detection[0].FileOrFolder = "notes2.exe";
            T.Check(PackageFingerprint.Compute(a, q) != first, "fingerprint: a changed rule counts");
            q = Package();
            q.Detection.RemoveAt(1);
            T.Check(PackageFingerprint.Compute(a, q) != first, "fingerprint: a removed rule counts");
            q = Package();
            q.Context = InstallContext.User;
            T.Check(PackageFingerprint.Compute(a, q) != first, "fingerprint: the context counts");

            File.WriteAllText(Path.Combine(b, "b.txt"), "changed");
            T.Check(PackageFingerprint.Compute(b, p) != first, "fingerprint: a changed file counts");
            File.Move(Path.Combine(a, "b.txt"), Path.Combine(a, "d.txt"));
            T.Check(PackageFingerprint.Compute(a, p) != first, "fingerprint: a renamed file counts");

            bool thrown = false;
            try { PackageFingerprint.Compute(Path.Combine(work, "missing"), p); }
            catch (DirectoryNotFoundException) { thrown = true; }
            T.Check(thrown, "fingerprint: a missing folder throws");
        }

        static SandboxStep Step(string name, int? exit, bool? detected, int attempt, int minute)
        {
            SandboxStep s = new SandboxStep();
            s.Name = name;
            s.ExitCode = exit;
            s.Detected = detected;
            s.Attempt = attempt;
            s.StartedUtc = new DateTime(2026, 1, 2, 10, minute, 0, DateTimeKind.Utc);
            s.EndedUtc = s.StartedUtc.Value.AddSeconds(30);
            return s;
        }

        static SandboxReport Report(int installExit, bool found, int? uninstallExit, bool stillThere)
        {
            SandboxReport r = new SandboxReport();
            r.Folder = "results";
            r.Valid = true;
            r.Done = true;
            r.Steps.Add(Step("install", installExit, null, 0, 1));
            r.Steps.Add(Step("detect-install", 0, found, 0, 2));
            if (uninstallExit.HasValue)
            {
                r.Steps.Add(Step("uninstall", uninstallExit, null, 0, 3));
                r.Steps.Add(Step("detect-uninstall", 0, stillThere, 0, 4));
            }
            return r;
        }

        static TestRecord Record(SandboxReport r)
        {
            return TestRecord.FromReport(r, r.Verdict(null), "pv1:abc", "sandbox");
        }

        static void Records()
        {
            TestRecord t = Record(Report(0, true, 0, false));
            T.Check(t.Outcome == "passed" && t.PassesGate, "record: a good run passes the gate");
            T.Check(t.Fingerprint == "pv1:abc" && t.Environment == "sandbox" && t.ResultsFolder == "results" && t.PackViceVersion == AppInfo.Version, "record: facts");
            T.Check(t.InstallExit == 0 && t.UninstallExit == 0 && t.DetectedAfterInstall == true && t.DetectedAfterUninstall == false, "record: steps");
            T.Equal(new DateTime(2026, 1, 2, 10, 1, 0, DateTimeKind.Utc), t.StartedUtc, "record: start of the first step");
            T.Equal(new DateTime(2026, 1, 2, 10, 4, 30, DateTimeKind.Utc), t.EndedUtc, "record: end of the last step");
            T.Check(Record(Report(3010, true, 0, false)).PassesGate, "record: a restart code passes");

            SandboxReport left = Report(0, true, 0, false);
            SandboxArpEntry entry = new SandboxArpEntry();
            entry.KeyPath = "HKEY_LOCAL_MACHINE\\SOFTWARE\\Example";
            entry.DisplayName = "Example Notes";
            left.ArpLeft.Add(entry);
            t = Record(left);
            T.Check(t.Outcome == "passed-with-warnings" && t.PassesGate && t.Leftovers.Count == 1 && t.Leftovers[0] == "Example Notes" && t.Warnings.Count == 1, "record: warnings and leftovers");

            t = Record(Report(1603, false, 0, false));
            T.Check(t.Outcome == "failed" && !t.PassesGate && t.Problems.Count > 0 && t.InstallExit == 1603, "record: a failed install");
            T.Check(!Record(Report(0, false, 0, false)).PassesGate, "record: not detected");
            T.Check(!Record(Report(0, true, 1603, false)).PassesGate, "record: a failed uninstall");
            T.Check(!Record(Report(0, true, 0, true)).PassesGate, "record: still detected after the uninstall");
            t = Record(Report(0, true, null, false));
            T.Check(t.Outcome == "passed" && !t.PassesGate && !t.UninstallExit.HasValue && !t.DetectedAfterUninstall.HasValue, "record: no uninstall does not pass the gate");

            SandboxReport empty = new SandboxReport();
            t = Record(empty);
            T.Check(t.Outcome == "incomplete" && !t.PassesGate && t.StartedUtc > DateTime.MinValue, "record: a run that has not finished");

            SandboxReport two = Report(0, true, 1603, true);
            two.Steps[2].Attempt = two.Steps[3].Attempt = 1;
            two.Steps.Add(Step("uninstall", 0, null, 2, 5));
            two.Steps.Add(Step("detect-uninstall", 0, false, 2, 6));
            T.Check(Record(two).PassesGate, "record: the last uninstall attempt counts");
        }

        static void Routes()
        {
            T.Equal(PageIds.Analyze, FileRoutes.PageFor(@"C:\x\Example.msix"), "routes: msix");
            T.Equal(PageIds.Analyze, FileRoutes.PageFor(@"C:\x\Example.APPX"), "routes: appx");
            T.Equal(PageIds.Capture, FileRoutes.PageFor(@"C:\x\Example.pvcap"), "routes: pvcap");
            T.Equal(PageIds.Settings, FileRoutes.PageFor(@"C:\x\Example.pvblueprint"), "routes: pvblueprint");
        }
    }
}
