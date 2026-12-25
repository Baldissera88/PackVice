// Placeholder: package P3 replaces this file.
namespace PackVice
{
    public sealed class CliDoc : ICliCommand
    {
        public string Name { get { return "doc"; } }
        public string Usage { get { return "doc --app <id|name> [--version <v>] --out <folder> [--format html,md]"; } }

        public int Run(CliContext c)
        {
            c.Err.WriteLine("\"doc\" is not available in this build.");
            return CliExit.Usage;
        }
    }
}
