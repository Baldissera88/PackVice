namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Text;
    using System.Threading;

    // The test environments, the runner, the test records and the publish gate.
    public static class TestEnvTests
    {
        sealed class FakeEnvironment : ITestEnvironment
        {
            public TestEnvKind FakeKind = TestEnvKind.WindowsSandbox;
            public string NotReady;
            // Writes into Results when the run starts.
            public Action<TestEnvRun> Script;
            public bool Alive = true;
            public int Starts, Stops;
            public TestEnvRun Run;
            public bool CloseWhenDone;

            public TestEnvKind Kind { get { return FakeKind; } }
            public string Title { get { return "Fake"; } }
            public TestEnvStatus Check()
            {
                TestEnvStatus s = new TestEnvStatus();
                s.Ready = NotReady == null;
                s.Problem = NotReady;
                return s;
            }
            public void Start(TestEnvRun run, IJob job)
            {
                Starts++;
                Run = run;
                CloseWhenDone = ((SandboxOptions)run.State).CloseWhenDone;
                if (Script != null) Script(run);
            }
            public bool IsAlive(TestEnvRun run) { return Alive; }
            public void Stop(TestEnvRun run) { Stops++; }
            public void ShowWindow(TestEnvRun run) { }
        }

        sealed class Job : IJob
        {
            public CancellationTokenSource Source = new CancellationTokenSource();
            public CancellationToken Cancel { get { return Source.Token; } }
            public void Log(string text) { }
            public void Progress(int percent, string text) { }
        }

        public static void Run()
        {
            string work = Path.Combine(Path.GetTempPath(), "pv-testenv-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            Func<string, object> oldPolicy = Policy.Source;
            ISettingStore oldStore = TestGate.Store;
            ITestRecordStore oldRecords = TestRecordStore.Default;
            string oldRoot = TestRunner.Root, oldIndex = IntuneWinContent.IndexFile, oldLog = TestGate.OverrideLog, oldSecret = HyperVPassword.FilePath;
            Func<DateTime> oldClock = TestRunner.Clock;
            Action<int, CancellationToken> oldSleep = TestRunner.Sleep;
            Func<LibraryStore> oldFactory = LibraryHooks.StoreFactory;
            try
            {
                Policy.Source = delegate { return null; };
                TestRunner.Root = Path.Combine(work, "runs");
                TestGate.OverrideLog = Path.Combine(work, "overrides.log");
                IntuneWinContent.IndexFile = Path.Combine(work, "intunewin-index.json");
                HyperVPassword.FilePath = Path.Combine(work, "secret.bin");
                Evaluate();
                Quoting();
                HostScript(work);
                HyperVStarts(work);
                Records(work);
                Gate(work);
                Runner(work);
                Library(work);
                IntuneWinFingerprint(work);
                Command(work);
                ReviewFixes(work);
            }
            finally
            {
                Policy.Source = oldPolicy;
                TestGate.Store = oldStore;
                TestRecordStore.Default = oldRecords;
                TestRunner.Root = oldRoot;
                TestRunner.Clock = oldClock;
                TestRunner.Sleep = oldSleep;
                IntuneWinContent.IndexFile = oldIndex;
                TestGate.OverrideLog = oldLog;
                HyperVPassword.FilePath = oldSecret;
                LibraryHooks.StoreFactory = oldFactory;
                try { Directory.Delete(work, true); }
                catch (IOException) { }
            }
        }

        static HyperVFacts Good()
        {
            HyperVFacts f = new HyperVFacts();
            f.Installed = true;
            f.ModulePresent = true;
            f.HyperVAdmin = true;
            f.VmFound = true;
            f.CheckpointFound = true;
            f.HasPassword = true;
            return f;
        }

        static HyperVConfig Config()
        {
            HyperVConfig c = new HyperVConfig();
            c.Vm = "Win11-Test";
            c.Checkpoint = "Clean";
            c.User = "tester";
            return c;
        }

        static void Eval(HyperVStatus want, Action<HyperVFacts> facts, Action<HyperVConfig> config, string what)
        {
            HyperVFacts f = Good();
            HyperVConfig c = Config();
            if (facts != null) facts(f);
            if (config != null) config(c);
            T.Equal(want, HyperVCheck.Evaluate(f, c), "hyper-v check: " + what);
        }

        static void Evaluate()
        {
            Eval(HyperVStatus.Ready, null, null, "all there");
            Eval(HyperVStatus.TurnedOff, delegate (HyperVFacts f) { f.DisabledByPolicy = true; f.Installed = false; }, null, "policy first");
            Eval(HyperVStatus.NotInstalled, delegate (HyperVFacts f) { f.Installed = false; }, null, "not installed");
            Eval(HyperVStatus.NoModule, delegate (HyperVFacts f) { f.ModulePresent = false; }, null, "no module");
            Eval(HyperVStatus.NoAccess, delegate (HyperVFacts f) { f.HyperVAdmin = false; f.VmFound = null; }, null, "no rights");
            Eval(HyperVStatus.Ready, delegate (HyperVFacts f) { f.HyperVAdmin = false; f.Elevated = true; }, null, "as administrator");
            Eval(HyperVStatus.Ready, delegate (HyperVFacts f) { f.HyperVAdmin = false; f.CanElevate = true; f.VmFound = null; f.CheckpointFound = null; }, null, "Windows can ask");
            Eval(HyperVStatus.NoVmChosen, null, delegate (HyperVConfig c) { c.Vm = ""; }, "no VM chosen");
            Eval(HyperVStatus.VmNotFound, delegate (HyperVFacts f) { f.VmFound = false; }, null, "VM not found");
            Eval(HyperVStatus.NoCheckpointChosen, null, delegate (HyperVConfig c) { c.Checkpoint = null; }, "no checkpoint chosen");
            Eval(HyperVStatus.CheckpointNotFound, delegate (HyperVFacts f) { f.CheckpointFound = false; }, null, "checkpoint not found");
            Eval(HyperVStatus.NoUser, null, delegate (HyperVConfig c) { c.User = ""; }, "no user");
            Eval(HyperVStatus.NoPassword, delegate (HyperVFacts f) { f.HasPassword = false; }, null, "no password");
            string copy;
            T.Equal("Hyper-V is not installed.", HyperVCheck.Explain(HyperVStatus.NotInstalled, "a\\b", out copy), "hyper-v check: words");
            T.Equal(HyperVCheck.EnableCommand, copy, "hyper-v check: command");
            T.Equal("Run PackVice as administrator, or join the Hyper-V Administrators group.", HyperVCheck.Explain(HyperVStatus.NoAccess, "EX\\o'brien", out copy), "hyper-v check: rights words");
            T.Check(copy.Contains("S-1-5-32-578") && copy.Contains("'EX\\o''brien'"), "hyper-v check: rights command");
            T.Equal("No user name for the VM.", HyperVCheck.Explain(HyperVStatus.NoUser, "", out copy), "hyper-v check: user words");
            T.Check(copy == null, "hyper-v check: nothing to copy");
        }

        static void Quoting()
        {
            T.Equal("'plain $x `n \"y\"'", HyperVScripts.Quote("plain $x `n \"y\""), "quote: nothing expands");
            T.Equal("'o''brien'", HyperVScripts.Quote("o'brien"), "quote: single quote");
            T.Equal("'a\u2019\u2019b\u2018\u2018'", HyperVScripts.Quote("a\u2019b\u2018"), "quote: typographic quotes");
            T.Equal("''", HyperVScripts.Quote(null), "quote: null");
            bool threw = false;
            try { HyperVScripts.Quote("a\nb"); }
            catch (InvalidOperationException) { threw = true; }
            T.Check(threw, "quote: no line break");
        }

        static void HostScript(string work)
        {
            HyperVScriptOptions o = new HyperVScriptOptions();
            o.Vm = "Win'11; Remove-Item C:\\";
            o.Checkpoint = "Clean";
            o.User = @".\tester";
            o.RunFolder = @"C:\Users\x\AppData\Local\PackVice\Sandbox\run";
            o.PackageFolder = @"C:\Packages\Example's Notes";
            o.PasswordFile = @"C:\secret.bin";
            o.Networking = false;
            string s = HyperVScripts.Host(o);
            T.Check(s.Contains("$vmName = 'Win''11; Remove-Item C:\\'\r\n"), "host script: VM name stays text");
            T.Check(s.Contains("$packageFolder = 'C:\\Packages\\Example''s Notes'"), "host script: package folder");
            T.Check(s.Contains("$networking = $false") && s.Contains("$revert = $true"), "host script: switches");
            string[] order = { "Restore-Machine\r\n\r\n", "Disconnect-VMNetworkAdapter", "Start-VM -VM", "New-PSSession -VMId", "Copy-Item -ToSession $session -LiteralPath $_.FullName -Destination 'C:\\PackVice\\Tools'",
                "Invoke-Command -Session $session -AsJob", "$done = Copy-Results", "Save-Text (Join-Path $results 'done.flag')", "} finally {" };
            int at = 0;
            foreach (string step in order)
            {
                int i = s.IndexOf(step, at, StringComparison.Ordinal);
                T.Check(i >= 0, "host script: step in order: " + step);
                if (i >= 0) at = i;
            }
            T.Check(s.Contains("ProtectedData]::Unprotect") && s.Contains("'" + HyperVProtector.EntropyText + "'"), "host script: opens the protected file");
            T.Check(!s.Contains("\n\n\n") && s.Replace("\r\n", "").IndexOf('\n') < 0, "host script: Windows line ends");
            T.Check(!s.Contains("ConvertTo-SecureString") && !s.Contains("-AsPlainText"), "host script: no plain password");
            T.Check(typeof(HyperVScriptOptions).GetField("Password") == null, "host script: is never given the password");

            SandboxOptions so = new SandboxOptions();
            so.Package = Package(work, "script");
            so.CloseWhenDone = true;
            T.Check(SandboxScripts.Config(so).Contains("\"closeWhenDone\": true"), "config: sandbox may close");
            so.Target = TestEnvKind.HyperV;
            T.Check(SandboxScripts.Config(so).Contains("\"closeWhenDone\": false"), "config: a virtual machine never shuts down");
            SandboxRun run = SandboxRunner.Prepare(so, Path.Combine(work, "prep"), null);
            T.Check(run.WsbPath == null && Directory.GetFiles(run.RunFolder, "*.wsb").Length == 0, "prepare: no .wsb for Hyper-V");
            T.Check(File.Exists(Path.Combine(run.ToolsFolder, "run.ps1")), "prepare: the scripts are there");
        }

        static void HyperVStarts(string work)
        {
            HyperVEnvironment env = new HyperVEnvironment(Config());
            T.Equal("Hyper-V: Win11-Test (Clean)", env.Title, "hyper-v: title");
            HyperVFacts facts = Good();
            env.ReadFacts = delegate { return facts; };
            ProcessStartInfo seen = null;
            bool running = true;
            env.Launch = delegate (ProcessStartInfo p) { seen = p; return delegate { return running; }; };
            SandboxOptions so = new SandboxOptions();
            so.Package = Package(work, "hv");
            so.Target = TestEnvKind.HyperV;
            TestEnvRun run = TestRunner.NewRun(env, SandboxRunner.Prepare(so, Path.Combine(work, "hv-runs"), null));
            T.Check(env.Check().Ready, "hyper-v: ready");
            env.Start(run, null);
            T.Check(!seen.UseShellExecute && string.IsNullOrEmpty(seen.Verb) && seen.Arguments.Contains("host.ps1"), "hyper-v: allowed starts without asking");
            T.Check(File.Exists(Path.Combine(run.RunFolder, "host.ps1")), "hyper-v: script written");
            T.Check(env.IsAlive(run), "hyper-v: alive while the script runs");
            Directory.CreateDirectory(Path.Combine(run.ResultsFolder, "_host"));
            File.WriteAllText(Path.Combine(Path.Combine(run.ResultsFolder, "_host"), "status.json"), "{\"ok\":false,\"stage\":\"vm\",\"error\":\"The VM was not found.\"}");
            T.Equal("The VM was not found.", env.Failure(run), "hyper-v: reason from the script");

            int waits = 0;
            env.Sleep = delegate { if (++waits == 2) running = false; };
            env.Stop(run);
            T.Check(File.Exists(Path.Combine(run.RunFolder, HyperVScripts.StopFile)) && !running, "hyper-v: stop asks the script");
            env.Stop(run);
            T.Equal(2, waits, "hyper-v: stop twice is harmless");

            // A script that stopped on an error ends the watch with its reason.
            using (EnvironmentWatch watch = new EnvironmentWatch(env, run, 30, false))
            {
                SandboxReport got = null;
                watch.Finished += delegate (SandboxReport r) { got = r; };
                for (int i = 0; i < SandboxWatch.ClosedPolls; i++) watch.Poll();
                T.Check(got != null && got.Error == "The VM was not found." && !got.Closed, "hyper-v: watch ends with the reason");
                T.Check(got != null && got.Verdict(null).Outcome == SandboxOutcome.Failed, "hyper-v: that is a failed test");
            }

            facts = Good();
            facts.HyperVAdmin = false;
            facts.CanElevate = true;
            env.Check();
            env.Start(run, null);
            T.Check(seen.UseShellExecute && seen.Verb == "runas", "hyper-v: otherwise Windows asks");
        }

        static AppPackage Package(string work, string name)
        {
            string folder = Path.Combine(work, "pkg-" + name);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "setup.msi"), "content of " + name);
            AppPackage p = new AppPackage();
            p.Name = "Example " + name;
            p.Version = "1.0";
            p.SourceFolder = folder;
            p.SetupFile = "setup.msi";
            p.InstallCommand = "msiexec /i setup.msi /qn";
            p.UninstallCommand = "msiexec /x {11111111-2222-3333-4444-555555555555} /qn";
            p.Detection.Add(AppRule.MsiCode("{11111111-2222-3333-4444-555555555555}"));
            return p;
        }

        static TestRecord Record(string fp, string outcome, bool complete, DateTime start, string folder)
        {
            TestRecord r = new TestRecord();
            r.Fingerprint = fp;
            r.Outcome = outcome;
            r.Environment = "sandbox";
            r.StartedUtc = start;
            r.EndedUtc = start.AddMinutes(1);
            r.InstallExit = 0;
            r.DetectedAfterInstall = true;
            if (complete)
            {
                r.UninstallExit = 0;
                r.DetectedAfterUninstall = false;
            }
            r.ResultsFolder = folder;
            return r;
        }

        static void Records(string work)
        {
            TestRecordStore store = new TestRecordStore(Path.Combine(work, "records"));
            string fp = "pv1:" + new string('a', 64);
            DateTime t = new DateTime(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);
            T.Check(store.Newest(fp) == null && store.All(fp).Count == 0, "store: empty");
            TestRecord r = Record(fp, TestRecord.PassedWithWarnings, true, t, "one");
            r.Warnings.Add("Left \u00c6 behind");
            r.Leftovers.Add("Example");
            r.IntuneWinSha256 = "AB";
            r.Version = "1.0";
            store.Save(r);
            store.Save(Record(fp, TestRecord.Failed, false, t.AddHours(1), "two"));
            TestRecord back = store.All(fp)[0];
            T.Check(back.Outcome == TestRecord.PassedWithWarnings && back.StartedUtc == t && back.UninstallExit == 0 && back.DetectedAfterUninstall == false, "store: round trip");
            T.Check(back.Warnings[0] == "Left \u00c6 behind" && back.Leftovers[0] == "Example" && back.IntuneWinSha256 == "AB" && back.Version == "1.0", "store: round trip of texts");
            T.Check(store.Newest(fp).ResultsFolder == "two" && store.Newest(fp).UninstallExit == null, "store: newest, and no value stays no value");
            store.Save(Record(fp, TestRecord.Passed, true, t.AddHours(2), "two"));
            T.Equal(2, store.All(fp).Count, "store: the same run is saved once");
            bool threw = false;
            try { store.Save(Record("..\\evil", TestRecord.Passed, true, t, "x")); }
            catch (ArgumentException) { threw = true; }
            T.Check(threw && store.All("../x").Count == 0, "store: a fingerprint cannot name another file");
        }

        static void Gate(string work)
        {
            TestRecordStore store = new TestRecordStore(Path.Combine(work, "gate"));
            MemorySettingStore settings = new MemorySettingStore();
            TestGate.Store = settings;
            string fp = "pv1:" + new string('b', 64);
            DateTime t = new DateTime(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);

            GateResult g = TestGate.Check(fp, store, InstallContext.System);
            T.Check(!g.Allowed && !g.Overridden && g.Reason == "Not tested. Publish needs a passed test of this exact package.", "gate: on by default");
            settings.Set(PrefKeys.PublishWithoutTest, "1");
            g = TestGate.Check(fp, store, InstallContext.System);
            T.Check(g.Allowed && g.Overridden && g.Reason.StartsWith("Not tested.", StringComparison.Ordinal), "gate: the setting allows");
            Policy.Source = delegate (string n) { return n == PolicyNames.TestGate ? (object)1 : null; };
            g = TestGate.Check(fp, store, InstallContext.System);
            T.Check(!g.Allowed && TestGate.Locked && !TestGate.OverrideAllowed, "gate: policy 1 beats the setting");
            Policy.Source = delegate (string n) { return n == PolicyNames.TestGate ? (object)0 : null; };
            T.Check(TestGate.Check(fp, store, InstallContext.System).Allowed, "gate: policy 0 lets the person choose");
            Policy.Source = delegate { return null; };
            settings.Set(PrefKeys.PublishWithoutTest, "0");

            store.Save(Record(fp, TestRecord.Passed, true, t, "a"));
            g = TestGate.Check(fp, store, InstallContext.System);
            T.Check(g.Allowed && !g.Overridden && g.Record != null && g.Reason.StartsWith("Tested: passed in Windows Sandbox on 24 Dec 2026", StringComparison.Ordinal), "gate: passed: " + g.Reason);
            store.Save(Record(fp, TestRecord.Passed, false, t.AddHours(1), "b"));
            T.Check(TestGate.Check(fp, store, InstallContext.System).Allowed, "gate: a later run without uninstall takes nothing back");
            store.Save(Record(fp, TestRecord.Failed, false, t.AddHours(2), "c"));
            g = TestGate.Check(fp, store, InstallContext.System);
            T.Check(!g.Allowed && g.Reason.StartsWith("The last test of this exact package failed", StringComparison.Ordinal), "gate: a later failure blocks");
            T.Check(!TestGate.Check(null, store, InstallContext.System).Allowed, "gate: no fingerprint, no pass");
            T.Check(!TestGate.Check("pv1:" + new string('c', 64), store, InstallContext.System).Allowed, "gate: another package");

            TestGate.RecordOverride(fp, "Example\tNotes\r\n");
            string log = File.ReadAllText(TestGate.OverrideLog);
            T.Check(log.Contains("Example Notes") && log.Contains(fp), "gate: an override is written down");
        }

        static void Write(TestEnvRun run, string name, string text)
        {
            File.WriteAllText(Path.Combine(run.ResultsFolder, name), text, new UTF8Encoding(false));
        }

        static void Passing(TestEnvRun run)
        {
            Write(run, "status.json", "{\"step\":\"done\",\"state\":\"done\"}");
            Write(run, "steps.json", "{\"version\":2,\"mode\":\"right\",\"steps\":[{\"name\":\"install\",\"exitCode\":0,\"startedUtc\":\"2026-12-24T10:00:00Z\"},"
                + "{\"name\":\"detect-install\",\"detected\":true},{\"name\":\"uninstall\",\"exitCode\":0},{\"name\":\"detect-uninstall\",\"detected\":false}],\"arpNew\":[],\"arpLeft\":[],\"logs\":[]}");
            Write(run, "done.flag", "done");
        }

        static void Runner(string work)
        {
            TestRecordStore store = new TestRecordStore(Path.Combine(work, "run-records"));
            TestRecordStore.Default = store;
            DateTime now = DateTime.UtcNow;
            int sleeps = 0;
            TestRunner.Clock = delegate { return now; };
            TestRunner.Sleep = delegate (int ms, CancellationToken c) { sleeps++; now = now.AddMilliseconds(ms); };

            FakeEnvironment env = new FakeEnvironment();
            env.Script = Passing;
            SandboxOptions o = new SandboxOptions();
            o.Package = Package(work, "run");
            string fp = PackageFingerprint.Compute(o.Package.SourceFolder, o.Package);
            SandboxReport rep = TestRunner.RunToEnd(env, o, null);
            T.Check(rep.Done && rep.Verdict(null).IsPass, "runner: passed");
            T.Check(env.Starts == 1 && env.Stops == 1, "runner: started and stopped");
            T.Check(env.CloseWhenDone && !o.CloseWhenDone, "runner: the sandbox closes itself, the options stay");
            T.Check(store.Newest(fp) != null && store.Newest(fp).PassesGate && TestGate.Check(fp, store, InstallContext.System).Allowed, "runner: the record opens the gate");

            // Never done: the time limit of the watch ends it.
            env = new FakeEnvironment();
            // The watch counts its time limit from the real time it was made.
            now = DateTime.UtcNow;
            sleeps = 0;
            o.Package = Package(work, "slow");
            o.TimeoutMinutes = 1;
            rep = TestRunner.RunToEnd(env, o, null);
            T.Check(!rep.Done && rep.Error == "The sandbox did not finish in time." && env.Stops == 1, "runner: time limit");
            T.Check(sleeps > 300 && sleeps < 400, "runner: after the step time and ten minutes (" + sleeps + ")");

            // The environment disappears after it has reported.
            env = new FakeEnvironment();
            // The watch counts its time limit from the real time it was made.
            now = DateTime.UtcNow;
            env.Script = delegate (TestEnvRun r) { Write(r, "status.json", "{\"step\":\"install\",\"state\":\"running\"}"); };
            env.Alive = false;
            sleeps = 0;
            rep = TestRunner.RunToEnd(env, o, null);
            T.Check(rep.Closed && !rep.Done && sleeps < SandboxWatch.ClosedPolls, "runner: a closed window ends the test");

            env = new FakeEnvironment();
            // The watch counts its time limit from the real time it was made.
            now = DateTime.UtcNow;
            env.FakeKind = TestEnvKind.HyperV;
            env.Alive = false;
            rep = TestRunner.RunToEnd(env, o, null);
            T.Check(!rep.Closed && rep.Error == "The test in the virtual machine ended without a result.", "runner: a virtual machine that stops");
            T.Check(!env.CloseWhenDone, "runner: a virtual machine is not told to shut down");

            env = new FakeEnvironment();
            // The watch counts its time limit from the real time it was made.
            now = DateTime.UtcNow;
            env.NotReady = "The VM was not found.";
            string said = null;
            try { TestRunner.RunToEnd(env, o, null); }
            catch (TestEnvironmentException ex) { said = ex.Message; }
            T.Check(said == "The VM was not found." && env.Starts == 0, "runner: not ready");

            env = new FakeEnvironment();
            // The watch counts its time limit from the real time it was made.
            now = DateTime.UtcNow;
            Job job = new Job();
            env.Script = delegate { job.Source.Cancel(); };
            bool cancelled = false;
            try { TestRunner.RunToEnd(env, o, job); }
            catch (OperationCanceledException) { cancelled = true; }
            T.Check(cancelled && env.Stops == 1, "runner: cancel stops the environment");

            o.Uninstall = UninstallMode.Wait;
            bool refused = false;
            try { TestRunner.RunToEnd(new FakeEnvironment(), o, null); }
            catch (InvalidOperationException) { refused = true; }
            T.Check(refused, "runner: Wait mode is refused");

            // Another uninstall command than the package's does not prove the package.
            TestRecord other = TestRecorder.From(rep, o, "pv1:aa", TestEnvKind.WindowsSandbox, true);
            T.Check(!other.PassesGate && other.UninstallExit == null, "record: another uninstall command");
            T.Check(TestEnvironments.CreateDefault("sandbox") is SandboxEnvironment && TestEnvironments.CreateDefault("x") == null, "environments: by key");

            SandboxEnvironment box = new SandboxEnvironment();
            int left = 3;
            box.Running = delegate { return left-- > 0; };
            box.Sleep = delegate { };
            TestEnvRun tr = new TestEnvRun();
            tr.State = true;
            box.Stop(tr);
            box.Stop(tr);
            T.Equal(-1, left, "sandbox: waits once for a closing sandbox");
        }

        static void Library(string work)
        {
            LibraryStore lib = new LibraryStore(Path.Combine(work, "library"));
            AppPackage p = Package(work, "lib");
            LibraryApp app = lib.FromPackage(p);
            lib.Save(app);
            TestRecordStore store = new TestRecordStore(Path.Combine(work, "lib-records"), delegate { return lib; });
            string fp = "pv1:" + new string('d', 64);
            TestRecord r = Record(fp, TestRecord.Passed, true, DateTime.UtcNow, "r1");
            r.LibraryAppId = app.Id;
            r.Version = "1.0";
            store.Save(r);
            LibraryApp back = lib.Load(app.Id);
            T.Equal("passed", back.Find("1.0").Sandbox, "library: the version is marked");
            T.Check(File.Exists(Path.Combine(Path.Combine(lib.FolderOf(back), "tests"), "1.0-dddddddd.json")), "library: a copy of the record");
            T.Equal("passed", TestRecordStore.LibraryText(lib.FolderOf(back), "1.0", null), "library: the column");
            r = Record(fp, TestRecord.Failed, false, DateTime.UtcNow.AddMinutes(1), "r2");
            r.LibraryAppId = app.Id;
            r.Version = "1.0";
            store.Save(r);
            T.Equal("failed", lib.Load(app.Id).Find("1.0").Sandbox, "library: marked failed");
            T.Equal("", TestRecordStore.LibraryText(lib.FolderOf(back), "9.9", null), "library: a version without a test");
        }

        static void IntuneWinFingerprint(string work)
        {
            AppPackage p = Package(work, "win");
            string win = IntuneWin.Create(p.SourceFolder, "setup.msi", Path.Combine(work, "out"), delegate { });
            string want = PackageFingerprint.Compute(p.SourceFolder, p);
            T.Equal(want, IntuneWinContent.Fingerprint(win, p, null), "intunewin: the same fingerprint as its source folder");
            T.Check(File.Exists(IntuneWinContent.IndexFile), "intunewin: the list is kept");
            T.Equal(want, IntuneWinContent.Fingerprint(win, p, null), "intunewin: the same from the kept list");
            File.WriteAllText(IntuneWinContent.IndexFile, "not json");
            T.Equal(want, IntuneWinContent.Fingerprint(win, p, null), "intunewin: a broken index is made again");
            p.UninstallCommand = "other.exe /S";
            T.Check(IntuneWinContent.Fingerprint(win, p, null) != want, "intunewin: the commands count");
        }

        static void ReviewFixes(string work)
        {
            Policy.Source = delegate { return null; };
            MemorySettingStore settings = new MemorySettingStore();
            TestGate.Store = settings;
            TestRecordStore store = new TestRecordStore(Path.Combine(work, "review"));
            DateTime t = new DateTime(2026, 12, 24, 10, 0, 0, DateTimeKind.Utc);
            string fp = "pv1:" + new string('e', 64);

            // A test that never got to the install is not a failed test.
            SandboxOptions o = new SandboxOptions();
            o.Package = Package(work, "review");
            SandboxReport none = new SandboxReport();
            none.Done = true;
            none.Error = "The VM was not found.";
            none.HostStartedUtc = t.AddHours(1);
            none.HostEndedUtc = t.AddHours(2);
            TestRecord r = TestRecorder.From(none, o, fp, TestEnvKind.HyperV, false);
            T.Equal(TestRecord.Incomplete, r.Outcome, "review: no install step is incomplete");
            T.Check(r.StartedUtc == t.AddHours(1) && r.EndedUtc == t.AddHours(2) && r.AsSystem == true && r.Run32Bit == true, "review: host times and how it ran");
            store.Save(Record(fp, TestRecord.Passed, true, t, "pass"));
            store.Save(r);
            T.Check(TestGate.Check(fp, store, InstallContext.System).Allowed, "review: it takes no earlier pass back");

            // The guest clock does not order the records.
            SandboxReport guest = new SandboxReport();
            SandboxStep step = new SandboxStep();
            step.Name = "install";
            step.StartedUtc = t.AddYears(3);
            guest.Steps.Add(step);
            guest.HostStartedUtc = t;
            T.Check(TestRecorder.From(guest, o, fp, TestEnvKind.WindowsSandbox, false).StartedUtc == t, "review: the host clock wins");

            // The context the test ran in.
            string user = "pv1:" + new string('f', 64);
            r = Record(user, TestRecord.Passed, true, t, "old");
            store.Save(r);
            T.Check(store.Newest(user).AsSystem == null, "review: an old record has no context");
            T.Check(TestGate.Check(user, store, InstallContext.System).Allowed, "review: and counts as SYSTEM");
            GateResult g = TestGate.Check(user, store, InstallContext.User);
            T.Check(!g.Allowed && g.Record == null && g.Reason.StartsWith("Not tested as the signed-in user", StringComparison.Ordinal), "review: a SYSTEM run does not pass a user package: " + g.Reason);
            r = Record(user, TestRecord.Passed, true, t.AddHours(1), "new");
            r.AsSystem = false;
            r.Run32Bit = false;
            store.Save(r);
            T.Check(store.Newest(user).AsSystem == false && store.Newest(user).Run32Bit == false, "review: context round trip");
            T.Check(TestGate.Check(user, store, InstallContext.User).Allowed, "review: a user run passes a user package");

            // A kept build is what is tested.
            AppPackage p = Package(work, "prefer");
            p.IntuneWinPath = Path.Combine(work, "none.intunewin");
            TestRecorder.PreferBuild(p);
            T.Check(p.SourceFolder != null, "review: no build, the folder is tested");
            p.IntuneWinPath = Path.Combine(p.SourceFolder, "setup.msi");
            TestRecorder.PreferBuild(p);
            T.Check(p.SourceFolder == null, "review: the build is tested");

            // Nobody to answer a UAC question.
            HyperVEnvironment vm = new HyperVEnvironment(Config());
            HyperVFacts facts = Good();
            facts.HyperVAdmin = facts.Elevated = false;
            facts.CanElevate = true;
            vm.ReadFacts = delegate { return facts; };
            T.Check(vm.Check().Ready, "review: with a person there Windows can ask");
            vm.Unattended = true;
            TestEnvStatus status = vm.Check();
            T.Check(!status.Ready && status.Problem.Contains("unattended") && status.CopyText != null, "review: unattended needs the rights: " + status.Problem);
            facts.HyperVAdmin = true;
            T.Check(vm.Check().Ready, "review: unattended with the rights");

            // --version without a value is not "the latest".
            foreach (string[] args in new string[][] { new string[] { "test", "--app", "x", "--version" }, new string[] { "publish", "--app", "x", "--mode", "new", "--version=" },
                new string[] { "doc", "--app", "x", "--version", "" }, new string[] { "build", "msi", "--project", "x", "--version" } })
            {
                StringWriter output = new StringWriter(), error = new StringWriter();
                int code = Cli.Run(args, output, error, CancellationToken.None);
                T.Check(code == CliExit.Usage && error.ToString().Contains("--version"), "review: " + args[0] + " needs a version: " + error);
            }
        }

        static void Command(string work)
        {
            LibraryStore lib = new LibraryStore(Path.Combine(work, "cli-library"));
            lib.Save(lib.FromPackage(Package(work, "cli")));
            LibraryHooks.StoreFactory = delegate { return lib; };
            CliContext c = Cli.Parse(new string[] { "test", "--app", "example cli" });
            AppPackage p;
            string problem;
            T.Check(CliTest.TryPackage(c, out p, out problem) && p.Name == "Example cli" && p.Version == "1.0", "cli test: by name: " + problem);
            c = Cli.Parse(new string[] { "test", "--app", "nothing" });
            T.Check(!CliTest.TryPackage(c, out p, out problem) && problem == "No app in the library is called nothing.", "cli test: unknown app");
            c = Cli.Parse(new string[] { "test" });
            T.Check(!CliTest.TryPackage(c, out p, out problem), "cli test: needs --app or --source");
            AppPackage src = Package(work, "cli-src");
            c = Cli.Parse(new string[] { "test", "--source", src.SourceFolder, "--setup", "setup.msi", "--install", "msiexec /i setup.msi /qn" });
            T.Check(CliTest.TryPackage(c, out p, out problem) && p.InstallCommand == "msiexec /i setup.msi /qn" && p.SetupFile == "setup.msi", "cli test: from a folder: " + problem);
        }
    }
}
