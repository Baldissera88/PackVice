// Placeholder: package P4 replaces this file.
namespace PackVice
{
    public sealed class CliPackage : ICliCommand
    {
        public string Name { get { return "package"; } }
        public string Usage { get { return "package --source <folder> --setup <file> --out <folder>"; } }

        public int Run(CliContext c)
        {
            c.Err.WriteLine("\"package\" is not available in this build.");
            return CliExit.Usage;
        }
    }
}
