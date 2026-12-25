// Placeholder: package P1 replaces this file.
namespace PackVice
{
    using System;

    public static class TestEnvironments
    {
        // "sandbox" or "hyperv". Tests replace it. null until the environments are there.
        public static Func<string, ITestEnvironment> Create = delegate (string key) { return null; };
    }
}
