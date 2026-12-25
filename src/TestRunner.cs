namespace PackVice
{
    using System;
    using System.IO;
    using System.Threading;

    // The environment is not ready. The message is the plain problem of its Check.
    public sealed class TestEnvironmentException : InvalidOperationException
    {
        public TestEnvironmentException(string message) : base(message) { }
    }

    // SandboxWatch for any environment: it also notices an environment that ended without a result, and it puts the reason
    // of a failed environment into the report. The events come on a worker thread.
    public sealed class EnvironmentWatch : IDisposable
    {
        public readonly SandboxWatch Watch;
        readonly ITestEnvironment env;
        readonly TestEnvRun run;
        readonly object gate = new object();
        Timer timer;
        int gone;
        bool ended;

        public event Action<SandboxReport> Finished;

        // Extra minutes for a virtual machine that has to be restored, started and filled.
        public const int HyperVStartMinutes = 15;

        public EnvironmentWatch(ITestEnvironment env, TestEnvRun run, int timeoutMinutes, bool waitMode)
        {
            this.env = env;
            this.run = run;
            Watch = new SandboxWatch(run.ResultsFolder, timeoutMinutes + (env.Kind == TestEnvKind.HyperV ? HyperVStartMinutes : 0));
            Watch.WaitMode = waitMode;
            Watch.Alive = delegate { return env.IsAlive(run); };
            Watch.Finished += Complete;
        }

        public bool IsFinished { get { return ended || Watch.IsFinished; } }

        public void Start()
        {
            Watch.Start();
            timer = new Timer(delegate { CheckGone(); }, null, 2000, 2000);
        }

        public void Poll()
        {
            Watch.Poll();
            CheckGone();
        }

        // SandboxWatch only asks whether the environment is there while it waits for the person. A test that runs on its own
        // must end too when the environment is gone: the sandbox closed by hand, or the Hyper-V script stopped on an error.
        void CheckGone()
        {
            SandboxReport report = null;
            lock (gate)
            {
                if (IsFinished || Watch.WaitMode && env.Kind == TestEnvKind.WindowsSandbox) return;
                bool alive;
                try { alive = env.IsAlive(run); }
                catch (Exception) { alive = true; }
                gone = alive ? 0 : gone + 1;
                if (gone < SandboxWatch.ClosedPolls) return;
                // A sandbox that has written nothing may still be starting.
                if (env.Kind == TestEnvKind.WindowsSandbox && SandboxResults.ReadStatus(run.ResultsFolder) == null) return;
                if (SandboxResults.IsDone(run.ResultsFolder)) return;
                report = SandboxResults.Read(run.ResultsFolder);
                report.Closed = env.Kind == TestEnvKind.WindowsSandbox;
            }
            Watch.Dispose();
            Complete(report);
        }

        void Complete(SandboxReport report)
        {
            lock (gate)
            {
                if (ended) return;
                ended = true;
            }
            report.HostStartedUtc = run.StartedUtc;
            report.HostEndedUtc = DateTime.UtcNow;
            if (env.Kind == TestEnvKind.HyperV && !report.Done)
            {
                IEnvironmentFailure f = env as IEnvironmentFailure;
                string why = f == null ? null : f.Failure(run);
                if (why != null) report.Error = why;
                else if (!report.Closed && report.Error == "The sandbox did not finish in time.") report.Error = "The virtual machine did not finish in time.";
                else if (report.Closed || string.IsNullOrEmpty(report.Error) || report.Error.IndexOf("sandbox", StringComparison.OrdinalIgnoreCase) >= 0)
                    report.Error = "The test in the virtual machine ended without a result.";
                report.Closed = false;
            }
            StopTimer();
            Action<SandboxReport> h = Finished;
            if (h != null) h(report);
        }

        void StopTimer()
        {
            Timer t = timer;
            timer = null;
            if (t != null) t.Dispose();
        }

        public void Dispose()
        {
            lock (gate) ended = true;
            StopTimer();
            Watch.Dispose();
        }
    }

    public static class TestRunner
    {
        // Replaced in tests. Root null: the usual folder of runs.
        public static string Root;
        public static Func<DateTime> Clock = delegate { return DateTime.UtcNow; };
        public static Action<int, CancellationToken> Sleep = delegate (int ms, CancellationToken t) { t.WaitHandle.WaitOne(ms); };

        // The run of a prepared folder in an environment. options travels in State until the environment starts.
        public static TestEnvRun NewRun(ITestEnvironment env, SandboxRun prepared)
        {
            TestEnvRun run = new TestEnvRun();
            run.Kind = env.Kind;
            run.Title = env.Title;
            run.RunFolder = prepared.RunFolder;
            run.ToolsFolder = prepared.ToolsFolder;
            run.ResultsFolder = prepared.ResultsFolder;
            run.PackageFolder = prepared.ContentFolder ?? Path.GetFullPath(prepared.Options.Package.SourceFolder);
            run.StartedUtc = prepared.StartedUtc;
            run.State = prepared.Options;
            return run;
        }

        // Prepares (SandboxRunner.Prepare), starts, waits with SandboxWatch and stops, and saves a test record in
        // TestRecordStore.Default (not for a discover run). Wait mode is refused. Throws TestEnvironmentException when the
        // environment is not ready and OperationCanceledException when the job is cancelled.
        public static SandboxReport RunToEnd(ITestEnvironment env, SandboxOptions o, IJob job)
        {
            if (env == null) throw new ArgumentNullException("env");
            if (o == null || o.Package == null) throw new ArgumentNullException("o");
            if (o.EffectiveUninstall == UninstallMode.Wait) throw new InvalidOperationException("A test that waits for a person cannot run on its own.");
            CancellationToken cancel = job == null ? CancellationToken.None : job.Cancel;
            Action<string> log = delegate (string text) { if (job != null) job.Log(text); };

            TestEnvStatus status = env.Check();
            if (!status.Ready) throw new TestEnvironmentException(status.Problem);
            cancel.ThrowIfCancellationRequested();

            TestEnvKind oldTarget = o.Target;
            bool oldClose = o.CloseWhenDone;
            SandboxReport report = null;
            string fingerprint = null;
            try
            {
                o.Target = env.Kind;
                // A sandbox left open would block the next test.
                if (env.Kind == TestEnvKind.WindowsSandbox) o.CloseWhenDone = true;
                SandboxRun prepared = SandboxRunner.Prepare(o, Root, log);
                if (!o.Discover) fingerprint = TestRecorder.TryFingerprint(prepared, log);
                TestEnvRun run = NewRun(env, prepared);
                env.Start(run, job);
                if (env.Kind == TestEnvKind.WindowsSandbox) run.State = o.CloseWhenDone;
                try
                {
                    using (EnvironmentWatch watch = new EnvironmentWatch(env, run, o.TimeoutMinutes, false))
                    {
                        watch.Watch.Clock = Clock;
                        watch.Finished += delegate (SandboxReport r) { report = r; };
                        watch.Watch.Progress += delegate (SandboxLive l) { if (job != null) job.Progress(-1, l.Text); };
                        while (report == null)
                        {
                            cancel.ThrowIfCancellationRequested();
                            watch.Poll();
                            if (report == null) Sleep(2000, cancel);
                        }
                    }
                }
                finally { env.Stop(run); }
                if (!o.Discover && fingerprint != null) TestRecorder.TrySave(report, o, fingerprint, env.Kind, false, log);
            }
            finally
            {
                o.Target = oldTarget;
                o.CloseWhenDone = oldClose;
            }
            return report;
        }
    }
}
