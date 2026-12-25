namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;

    // The update watch: the rules with a clock given in, and a whole way from a GitHub release to the widened pilot.
    public static class WatchTests
    {
        const string Pilot = "77777777-2222-3333-4444-555555555555";

        public static void Run()
        {
            Planner();
            Storage();
            Picking();
            WholeWay();
        }

        static void Planner()
        {
            DateTime now = new DateTime(2026, 12, 20, 3, 0, 0, DateTimeKind.Utc);
            WatchConfig c = new WatchConfig();
            c.PilotGroup = Pilot;
            WatchState s = new WatchState();
            WatchPlanner.Observe(s, "1.0.0", "1.0.0", now);
            T.Check(s.Stage == WatchStage.Idle && WatchPlanner.Next(c, s, now, false).Step == WatchStep.None, "planner: up to date");
            WatchPlanner.Observe(s, "0.9", "1.0.0", now);
            T.Equal(WatchStage.Idle, s.Stage, "planner: an older version is not news");
            WatchPlanner.Observe(s, "1.1.0", "1.0.0", now);
            T.Check(s.Stage == WatchStage.Found && s.Version == "1.1.0" && WatchPlanner.Next(c, s, now, false).Step == WatchStep.Download, "planner: found");
            s.Stage = WatchStage.Downloaded;
            T.Equal(WatchStep.Build, WatchPlanner.Next(c, s, now, false).Step, "planner: build");
            s.Stage = WatchStage.Built;
            s.LibraryVersion = "1.1.0";
            T.Equal(WatchStep.Test, WatchPlanner.Next(c, s, now, false).Step, "planner: test");
            WatchPlanner.Observe(s, "1.1.0", "1.1.0", now);
            T.Equal(WatchStage.Built, s.Stage, "planner: the version in hand stays");

            s.Block("The test did not pass.");
            T.Check(s.BlockedAt == WatchStage.Built && WatchPlanner.Next(c, s, now, false).Step == WatchStep.None, "planner: blocked stays blocked");
            T.Equal(WatchStep.Test, WatchPlanner.Next(c, s, now, true).Step, "planner: Run next step tries it again");
            WatchPlanner.Observe(s, "1.2.0", "1.1.0", now);
            T.Check(s.Stage == WatchStage.Found && s.Version == "1.2.0" && s.Reason == null, "planner: a newer version starts again");

            s.Stage = WatchStage.Tested;
            T.Equal(WatchStep.None, WatchPlanner.Next(c, s, now, false).Step, "planner: without auto publish it waits");
            T.Equal(WatchStep.Publish, WatchPlanner.Next(c, s, now, true).Step, "planner: the person publishes");
            c.AutoPublish = true;
            T.Equal(WatchStep.Publish, WatchPlanner.Next(c, s, now, false).Step, "planner: auto publish");
            c.PilotGroup = null;
            T.Equal(WatchStep.None, WatchPlanner.Next(c, s, now, true).Step, "planner: no pilot group, nothing is published");
            c.PilotGroup = Pilot;

            s.Stage = WatchStage.PilotPublished;
            s.PublishedUtc = now;
            WatchPlanner.Observe(s, "1.3.0", "1.2.0", now);
            T.Check(s.Stage == WatchStage.PilotPublished && s.Version == "1.2.0" && s.SourceNewest == "1.3.0", "planner: a pilot is finished first");
            T.Equal(WatchStep.None, WatchPlanner.Next(c, s, now.AddDays(3).AddSeconds(-1), false).Step, "planner: pilot runs");
            T.Equal(WatchStep.Widen, WatchPlanner.Next(c, s, now.AddDays(3), false).Step, "planner: widen after the pilot days");
            c.AutoPublish = false;
            T.Equal(WatchStep.None, WatchPlanner.Next(c, s, now.AddDays(9), false).Step, "planner: widening also waits without auto publish");
            T.Equal(WatchStep.Widen, WatchPlanner.Next(c, s, now, true).Step, "planner: the person ends the pilot");

            s.Stage = WatchStage.Widened;
            WatchPlanner.Observe(s, "1.2.0", "1.2.0", now);
            T.Equal(WatchStage.Widened, s.Stage, "planner: rolled out");
            WatchPlanner.Observe(s, "1.3.0", "1.2.0", now);
            T.Equal(WatchStage.Found, s.Stage, "planner: the next one");
            WatchPlanner.Observe(s, "1.3.0", "1.4.0", now);
            T.Equal(WatchStage.Idle, s.Stage, "planner: a newer version added by hand");
        }

        static void Storage()
        {
            LibraryApp a = new LibraryApp();
            a.Id = LibraryStore.NewId();
            a.Name = "Example";
            WatchConfig c = new WatchConfig();
            c.Source = WatchConfig.GitHub;
            c.GitHubRepo = "example/tool";
            c.AutoPublish = true;
            c.PilotDays = 7;
            c.PilotGroup = Pilot;
            c.Write(a);
            WatchConfig r = WatchConfig.Read(LibraryStore.ReadApp(LibraryStore.WriteApp(a)));
            T.Check(r.Source == "github" && r.GitHubRepo == "example/tool" && r.AutoPublish && r.PilotDays == 7 && r.PilotGroup == Pilot && r.Mode == "supersede", "watch config round trips in app.json");
            WatchConfig.Remove(a);
            T.Check(WatchConfig.Read(a) == null, "watch removed");

            WatchState s = new WatchState();
            s.Restart("2.0");
            s.Block("why");
            s.PublishedUtc = new DateTime(2026, 12, 1, 2, 3, 4, DateTimeKind.Utc);
            WatchState back = WatchState.Parse(s.ToJson());
            T.Check(back.Stage == WatchStage.Blocked && back.BlockedAt == WatchStage.Found && back.Version == "2.0" && back.Reason == "why" && back.PublishedUtc == s.PublishedUtc, "watch state round trips");
        }

        static void Picking()
        {
            WingetManifest m = new WingetManifest();
            foreach (string[] i in new string[][] { new string[] { "x86", "exe" }, new string[] { "x64", "exe" }, new string[] { "x86", "msi" }, new string[] { "arm64", "msi" } })
            {
                WingetInstaller w = new WingetInstaller();
                w.Architecture = i[0];
                w.InstallerType = i[1];
                m.Installers.Add(w);
            }
            LibraryApp app = new LibraryApp();
            LibraryVersion v = new LibraryVersion();
            v.SetupFile = "a.msi";
            app.Versions.Add(v);
            T.Equal("x86", WatchRunner.PickInstaller(m, app).Architecture, "winget: the MSI for an MSI app");
            v.SetupFile = "a.exe";
            T.Equal("x64", WatchRunner.PickInstaller(m, app).Architecture, "winget: x64 first");
        }

        sealed class Web : IHttp
        {
            public string Releases;
            public byte[] File;
            public int Downloads;

            public HttpResult GetText(string url, IDictionary<string, string> headers, long max, CancellationToken cancel)
            {
                HttpResult r = new HttpResult();
                r.Status = 200;
                r.Text = Releases;
                return r;
            }

            public HttpResult Download(string url, string target, string sha, long max, Action<long, long> progress, CancellationToken cancel)
            {
                Downloads++;
                HttpResult r = new HttpResult();
                r.Status = 200;
                using (SHA256 h = SHA256.Create()) r.Sha256 = BitConverter.ToString(h.ComputeHash(File)).Replace("-", "");
                if (sha != null && !string.Equals(sha, r.Sha256, StringComparison.OrdinalIgnoreCase)) { r.Status = -2; return r; }
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                System.IO.File.WriteAllBytes(target, File);
                return r;
            }
        }

        sealed class Env : ITestEnvironment
        {
            public TestEnvKind Kind { get { return TestEnvKind.WindowsSandbox; } }
            public string Title { get { return "Windows Sandbox"; } }
            public TestEnvStatus Check() { TestEnvStatus s = new TestEnvStatus(); s.Ready = true; return s; }
            public void Start(TestEnvRun run, IJob job) { }
            public bool IsAlive(TestEnvRun run) { return false; }
            public void Stop(TestEnvRun run) { }
            public void ShowWindow(TestEnvRun run) { }
        }

        sealed class Quiet : IJob
        {
            public CancellationToken Cancel { get { return CancellationToken.None; } }
            public void Log(string text) { }
            public void Progress(int percent, string text) { }
        }

        static SandboxStep Step(string name, int? exit, bool? detected)
        {
            SandboxStep s = new SandboxStep();
            s.Name = name;
            s.ExitCode = exit;
            s.Detected = detected;
            return s;
        }

        static string Release(string version, string sha)
        {
            return "[{\"tag_name\":\"v" + version + "\",\"assets\":[{\"name\":\"tool.exe\",\"browser_download_url\":\"https://github.com/example/tool/releases/download/v" + version + "/tool.exe\""
                + (sha == null ? "" : ",\"digest\":\"sha256:" + sha + "\"") + "}]}]";
        }

        static string Sha(byte[] b)
        {
            using (SHA256 h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLowerInvariant();
        }

        static void WholeWay()
        {
            string work = Path.Combine(Path.GetTempPath(), "pv-watch-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            bool readOnly = Settings.ReadOnly;
            Func<string, object> policy = Policy.Source;
            Func<LibraryStore> libraries = LibraryHooks.StoreFactory;
            Func<ITestRecordStore> records = PublishGate.Store;
            Func<string, ITestRecordStore, GateResult> check = PublishGate.Check;
            Func<ITokenSource, Action<string>, IGraphClient> graphs = Automation.Graph;
            Func<IBlobTransport> blobs = Automation.Blob;
            try
            {
                Settings.ReadOnly = true;
                Policy.Source = delegate (string n) { return null; };
                LibraryStore store;
                LibraryApp app = AutomationTests.Library(work, out store);
                WatchConfig c = new WatchConfig();
                c.Source = WatchConfig.GitHub;
                c.GitHubRepo = "example/tool";
                c.PilotGroup = Pilot;
                c.AutoPublish = true;
                c.Write(app);
                store.Save(app);

                AutomationTests.Graph graph = new AutomationTests.Graph();
                AutomationTests.Records saved = new AutomationTests.Records();
                LibraryHooks.StoreFactory = delegate () { return new LibraryStore(store.Root); };
                PublishGate.Store = delegate () { return saved; };
                PublishGate.Check = AutomationTests.Gate;
                Automation.Graph = delegate (ITokenSource t, Action<string> l) { return graph; };
                Automation.Blob = delegate () { return new AutomationTests.Blob(); };
                Automation.Sleep = delegate (int ms) { };

                Web web = new Web();
                web.File = Encoding.ASCII.GetBytes("version two");
                web.Releases = Release("2.0.0", Sha(web.File));
                DateTime now = new DateTime(2026, 12, 20, 3, 0, 0, DateTimeKind.Utc);
                bool installs = true;
                SandboxOptions used = null;
                WatchRunner runner = new WatchRunner(store);
                runner.Http = web;
                runner.DownloadRoot = Path.Combine(work, "downloads");
                runner.Clock = delegate () { return now; };
                runner.Environments = delegate (string key) { return new Env(); };
                runner.SignIn = delegate () { return new AutomationTests.Token(); };
                runner.Guess = null;
                runner.RunTest = delegate (ITestEnvironment env, SandboxOptions o, IJob job)
                {
                    used = o;
                    SandboxReport r = new SandboxReport();
                    r.Valid = r.Done = true;
                    r.Steps.Add(Step("install", installs ? 0 : 1603, null));
                    r.Steps.Add(Step("detect-install", null, installs));
                    r.Steps.Add(Step("uninstall", 0, null));
                    r.Steps.Add(Step("detect-uninstall", null, false));
                    return r;
                };

                // A dry run writes nothing.
                WatchRunOptions dry = new WatchRunOptions();
                dry.DryRun = true;
                WatchAppResult res = runner.Run(dry, new Quiet())[0];
                T.Check(res.Stage == WatchStage.Found && res.Newest == "2.0.0" && res.Next.StartsWith("Download") && web.Downloads == 0, "dry run says what comes next");
                T.Check(!File.Exists(Path.Combine(store.FolderOf(app), WatchState.FileName)) && !File.Exists(Path.Combine(store.Root, ".watch.lock")), "dry run writes nothing");

                // No test in this build: the way stops there, blocked.
                WatchRunner plain = new WatchRunner(store);
                plain.Http = web;
                plain.DownloadRoot = runner.DownloadRoot;
                plain.Environments = delegate (string key) { return new Env(); };
                plain.Guess = null;
                plain.RunTest = delegate (ITestEnvironment env, SandboxOptions o, IJob job) { throw new NotSupportedException(); };
                res = plain.Run(new WatchRunOptions(), new Quiet())[0];
                T.Check(res.Stage == WatchStage.Blocked && res.Error == WatchRunner.NoTesting && res.Code == CliExit.Failed, "no testing: blocked: " + res.Error);
                T.Equal(0, graph.Calls.Count, "and nothing published");
                File.Delete(Path.Combine(store.FolderOf(app), WatchState.FileName));
                LibraryApp again = store.Load(app.Id);
                again.Versions.RemoveAll(delegate (LibraryVersion v) { return v.Version == "2.0.0"; });
                store.Save(again);
                web.Downloads = 0;

                // All the way to the pilot.
                res = runner.Run(new WatchRunOptions(), new Quiet())[0];
                T.Equal(WatchStage.PilotPublished, res.Stage, "published to the pilot: " + res.Error);
                T.Equal("2.0.0", res.InLibrary, "the version is in the library");
                T.Check(used != null && used.Package.SourceFolder == null && used.Package.IntuneWinPath != null && used.Uninstall == UninstallMode.Right, "the test runs the .intunewin with an uninstall");
                T.Check(saved.Saved.Count == 1 && saved.Saved[0].PassesGate && saved.Saved[0].Version == "2.0.0" && saved.Saved[0].IntuneWinSha256 != null, "the test is recorded");
                string assign = graph.BodyOf("POST /beta/deviceAppManagement/mobileApps/9a8b7c6d-5e4f-4a3b-8c2d-1e0f9a8b7c6d/assign");
                T.Check(assign.Contains(Pilot) && assign.Contains("\"required\"") && !assign.Contains("allDevices"), "only the pilot group gets it: " + assign);
                T.Check(graph.BodyOf("POST /beta/deviceAppManagement/mobileApps/9a8b7c6d-5e4f-4a3b-8c2d-1e0f9a8b7c6d/updateRelationships").Contains(AutomationTests.OldApp), "it supersedes the old app");

                int calls = graph.Calls.Count;
                now = now.AddDays(1);
                res = runner.Run(new WatchRunOptions(), new Quiet())[0];
                T.Check(res.Stage == WatchStage.PilotPublished && graph.Calls.Count == calls && res.Next.StartsWith("Pilot until"), "the pilot runs");

                now = now.AddDays(3);
                graph.Assignments["9a8b7c6d-5e4f-4a3b-8c2d-1e0f9a8b7c6d"] = "{\"intent\":\"required\",\"target\":{\"@odata.type\":\"#microsoft.graph.groupAssignmentTarget\",\"groupId\":\"" + Pilot + "\"}}";
                graph.Assignments[AutomationTests.OldApp] = "{\"intent\":\"required\",\"target\":{\"@odata.type\":\"#microsoft.graph.allDevicesAssignmentTarget\",\"deviceAndAppManagementAssignmentFilterId\":\"filter-1\",\"deviceAndAppManagementAssignmentFilterType\":\"include\"}}";
                res = runner.Run(new WatchRunOptions(), new Quiet())[0];
                assign = graph.BodyOf("POST /beta/deviceAppManagement/mobileApps/9a8b7c6d-5e4f-4a3b-8c2d-1e0f9a8b7c6d/assign");
                T.Check(res.Stage == WatchStage.Widened && assign.Contains(Pilot) && assign.Contains("allDevicesAssignmentTarget") && assign.Contains("filter-1"), "widened with the old assignments and their filters: " + assign);

                // A download that does not match is blocked, and stays blocked.
                web.File = Encoding.ASCII.GetBytes("version three");
                web.Releases = Release("3.0.0", Sha(Encoding.ASCII.GetBytes("something else")));
                res = runner.Run(new WatchRunOptions(), new Quiet())[0];
                T.Check(res.Stage == WatchStage.Blocked && res.Error.Contains("did not match") && res.Code == CliExit.Failed, "hash mismatch: " + res.Error);
                int downloads = web.Downloads;
                res = runner.Run(new WatchRunOptions(), new Quiet())[0];
                T.Check(res.Stage == WatchStage.Blocked && web.Downloads == downloads && res.Code == CliExit.Ok, "blocked is not tried again");

                // No hash: blocked unless allowed. Then a failed test blocks.
                web.Releases = Release("4.0.0", null);
                res = runner.Run(new WatchRunOptions(), new Quiet())[0];
                T.Check(res.Stage == WatchStage.Blocked && res.Error.Contains("no SHA256") && web.Downloads == downloads, "no hash: blocked");
                Policy.Source = delegate (string n) { return n == PolicyNames.AllowUnhashedDownloads ? (object)1 : null; };
                installs = false;
                WatchRunOptions manual = new WatchRunOptions();
                manual.Manual = true;
                res = runner.Run(manual, new Quiet())[0];
                T.Check(res.Stage == WatchStage.Blocked && res.Error.Contains("did not pass") && web.Downloads == downloads + 1, "allowed by policy; a failed test blocks: " + res.Error);
                Policy.Source = delegate (string n) { return null; };

                // The assignment fails: the app is kept and only assigned again.
                installs = true;
                web.File = Encoding.ASCII.GetBytes("version five");
                web.Releases = Release("5.0.0", Sha(web.File));
                graph.FailAssign = true;
                res = runner.Run(new WatchRunOptions(), new Quiet())[0];
                T.Check(res.Stage == WatchStage.Tested && res.Code == CliExit.Failed, "assign failed: " + res.Stage + " " + res.Error);
                graph.FailAssign = false;
                int made = graph.Calls.FindAll(delegate (string x) { return x == "POST /beta/deviceAppManagement/mobileApps"; }).Count;
                res = runner.Run(new WatchRunOptions(), new Quiet())[0];
                T.Check(res.Stage == WatchStage.PilotPublished && graph.Calls.FindAll(delegate (string x) { return x == "POST /beta/deviceAppManagement/mobileApps"; }).Count == made, "no second app");

                Policy.Source = delegate (string n) { return n == PolicyNames.DisableUpdateWatch ? (object)1 : null; };
                try { runner.Run(new WatchRunOptions(), new Quiet()); T.Check(false, "policy"); }
                catch (LibraryException) { T.Check(true, "turned off by policy"); }
            }
            finally
            {
                Settings.ReadOnly = readOnly;
                Policy.Source = policy;
                LibraryHooks.StoreFactory = libraries;
                PublishGate.Store = records;
                PublishGate.Check = check;
                Automation.Graph = graphs;
                Automation.Blob = blobs;
                Automation.Sleep = null;
                try { Directory.Delete(work, true); } catch (Exception) { }
            }
        }
    }
}
