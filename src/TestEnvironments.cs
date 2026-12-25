namespace PackVice
{
    using System;

    public static class TestEnvironments
    {
        public const string Sandbox = "sandbox", HyperV = "hyperv";

        // "sandbox" or "hyperv", else null. Tests replace it.
        public static Func<string, ITestEnvironment> Create = CreateDefault;

        public static ITestEnvironment CreateDefault(string key)
        {
            if (string.Equals(key, Sandbox, StringComparison.OrdinalIgnoreCase)) return new SandboxEnvironment();
            if (string.Equals(key, HyperV, StringComparison.OrdinalIgnoreCase)) return new HyperVEnvironment(HyperVConfig.FromSettings());
            return null;
        }

        public static string Key(TestEnvKind kind)
        {
            return kind == TestEnvKind.HyperV ? HyperV : Sandbox;
        }

        // The words for the key that a test record holds.
        public static string Name(string key)
        {
            return string.Equals(key, HyperV, StringComparison.OrdinalIgnoreCase) ? "Hyper-V" : "Windows Sandbox";
        }
    }
}
