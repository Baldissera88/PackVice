// Placeholder: package P4 replaces this file.
namespace PackVice
{
    public sealed class CliWatch : ICliCommand
    {
        public string Name { get { return "watch"; } }
        public string Usage { get { return "watch run [--app <id>] [--dry-run] | watch install-task [--at 03:00] | watch remove-task"; } }

        public int Run(CliContext c)
        {
            c.Err.WriteLine("\"watch\" is not available in this build.");
            return CliExit.Usage;
        }
    }
}
