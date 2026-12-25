namespace PackVice
{
    using System;

    // Where a package is tested. Every environment runs Tools\run.ps1 against C:\PackVice\{Package,Tools,Results}.
    public enum TestEnvKind { WindowsSandbox, HyperV }

    public sealed class TestEnvStatus
    {
        public bool Ready;
        // What is wrong, in plain words, and a command to copy that fixes it, or null.
        public string Problem;
        public string CopyText;
    }

    public sealed class TestEnvRun
    {
        public TestEnvKind Kind;
        // For example "Hyper-V: Win11-Test (Clean)"
        public string Title;
        public string RunFolder, ToolsFolder, ResultsFolder, PackageFolder;
        public DateTime StartedUtc;
        // Private to the environment (a Process, a VM name)
        public object State;
    }

    public interface ITestEnvironment
    {
        TestEnvKind Kind { get; }
        string Title { get; }
        // Facts only, no side effects.
        TestEnvStatus Check();
        // Returns once started; Results fills over time.
        void Start(TestEnvRun run, IJob job);
        // Plugged into SandboxWatch.Alive.
        bool IsAlive(TestEnvRun run);
        // Hyper-V: turn off and revert. Safe to call twice.
        void Stop(TestEnvRun run);
        // Hyper-V: vmconnect.exe. Sandbox: nothing to do.
        void ShowWindow(TestEnvRun run);
    }
}
