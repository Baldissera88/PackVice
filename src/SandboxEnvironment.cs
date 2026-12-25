namespace PackVice
{
    using System;
    using System.IO;
    using System.Threading;

    // Windows Sandbox as a place to test in: SandboxCheck, the .wsb file that SandboxRunner.Prepare wrote and SandboxRunner.Start.
    public sealed class SandboxEnvironment : ITestEnvironment
    {
        // Replaced in tests.
        public Func<SandboxFacts> ReadFacts = delegate { return SandboxCheck.ReadFacts(); };
        public Action<SandboxRun> Open = delegate (SandboxRun r) { SandboxRunner.Start(r); };
        public Func<bool> Running = delegate { return SandboxCheck.IsRunning(); };
        public Action<int> Sleep = delegate (int ms) { Thread.Sleep(ms); };

        public TestEnvKind Kind { get { return TestEnvKind.WindowsSandbox; } }
        public string Title { get { return "Windows Sandbox"; } }

        public TestEnvStatus Check()
        {
            SandboxStatus s = SandboxCheck.Evaluate(ReadFacts());
            TestEnvStatus t = new TestEnvStatus();
            t.Ready = s == SandboxStatus.Ready;
            if (!t.Ready) t.Problem = SandboxCheck.Explain(s, out t.CopyText);
            return t;
        }

        public void Start(TestEnvRun run, IJob job)
        {
            SandboxRun r = new SandboxRun();
            r.WsbPath = Path.Combine(run.RunFolder, "PackVice.wsb");
            r.RunFolder = run.RunFolder;
            r.ResultsFolder = run.ResultsFolder;
            Open(r);
        }

        public bool IsAlive(TestEnvRun run)
        {
            return SandboxCheck.IsAlive();
        }

        // The sandbox cannot be closed from outside. When it shuts itself down after the test, this waits for that,
        // so that the next test does not find it still open.
        public void Stop(TestEnvRun run)
        {
            if (run == null || !(run.State is bool) || !(bool)run.State) return;
            run.State = false;
            for (int i = 0; i < 30 && Running(); i++) Sleep(2000);
        }

        public void ShowWindow(TestEnvRun run) { }
    }
}
