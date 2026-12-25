// Placeholder: package P4 replaces this file.
namespace PackVice
{
    public sealed class CliPublish : ICliCommand
    {
        public string Name { get { return "publish"; } }
        public string Usage { get { return "publish --app <id> --version <v> --mode new|update|supersede [--target <appId>] [--assign]"; } }

        public int Run(CliContext c)
        {
            c.Err.WriteLine("\"publish\" is not available in this build.");
            return CliExit.Usage;
        }
    }
}
