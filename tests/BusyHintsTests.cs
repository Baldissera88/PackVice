namespace PackVice.Tests
{
    public static class BusyHintsTests
    {
        public static void Run()
        {
            T.Equal("5 s", BusyHints.Elapsed(5), "elapsed: seconds");
            T.Equal("1 min 12 s", BusyHints.Elapsed(72), "elapsed: minute and seconds");
            T.Equal("2 min", BusyHints.Elapsed(120), "elapsed: whole minutes");
            T.Equal("1 h 3 min", BusyHints.Elapsed(3780), "elapsed: hours");
            T.Equal("0 s", BusyHints.Elapsed(-4), "elapsed: never negative");
            T.Check(BusyHints.For("Testing in Windows Sandbox: starting", 10).Contains("a minute to start"), "hint: sandbox start");
            T.Check(BusyHints.For("Installing in Windows Sandbox", 130).StartsWith("Still installing - 2 min 10 s", System.StringComparison.Ordinal), "hint: long install");
            T.Check(BusyHints.For("Downloading Example Notes", 5) == null, "hint: none at first");
            T.Check(BusyHints.For("Downloading Example Notes", 40).Contains("downloading"), "hint: long download");
            T.Check(BusyHints.For("Building x.msi", 31).Contains("Still working"), "hint: generic");
            T.Equal("Done: downloading Example Notes.", BusyHints.Done("Downloading Example Notes..."), "done text");
            T.Equal("Done.", BusyHints.Done(null), "done text: empty");
        }
    }
}
