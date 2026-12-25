namespace PackVice
{
    using System;

    // The test gate as the command line and the update watch use it: the same gate and test records as the Publish page.
    public static class PublishGate
    {
        // Tests replace both.
        public static Func<ITestRecordStore> Store = delegate { return TestRecordStore.Default; };
        public static Func<string, ITestRecordStore, InstallContext, GateResult> Check = TestGate.Check;
    }
}
