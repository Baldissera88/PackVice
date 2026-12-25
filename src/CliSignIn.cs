// Placeholder: package P4 replaces this file.
namespace PackVice
{
    public sealed class CliSignIn : ICliCommand
    {
        public string Name { get { return "signin"; } }
        public string Usage { get { return "signin app --tenant <id> --client-id <id> (--cert <thumbprint> | --secret-stdin) | signin status | signin clear"; } }

        public int Run(CliContext c)
        {
            c.Err.WriteLine("\"signin\" is not available in this build.");
            return CliExit.Usage;
        }
    }
}
