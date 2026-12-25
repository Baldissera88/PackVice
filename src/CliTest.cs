// Placeholder: package P1 replaces this file.
namespace PackVice
{
    public sealed class CliTest : ICliCommand
    {
        public string Name { get { return "test"; } }
        public string Usage { get { return "test --app <id|name> [--version <v>] [--env sandbox|hyperv]"; } }

        public int Run(CliContext c)
        {
            c.Err.WriteLine("\"test\" is not available in this build.");
            return CliExit.Usage;
        }
    }
}
