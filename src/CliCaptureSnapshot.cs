// Placeholder: package P2 replaces this file.
namespace PackVice
{
    public sealed class CliCaptureSnapshot : ICliCommand
    {
        public string Name { get { return "capture-snapshot"; } }
        public string Usage { get { return "capture-snapshot --out <file.pvsnap> | --diff <before> <after> --out <folder>"; } }

        public int Run(CliContext c)
        {
            c.Err.WriteLine("\"capture-snapshot\" is not available in this build.");
            return CliExit.Usage;
        }
    }
}
