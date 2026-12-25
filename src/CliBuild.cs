// Placeholder: package P2 replaces this file.
namespace PackVice
{
    public sealed class CliBuild : ICliCommand
    {
        public string Name { get { return "build"; } }
        public string Usage { get { return "build msi --project <x.pvproj> | build msi --capture <x.pvcap> | build msix --capture <x.pvcap> --publisher <CN=...>"; } }

        public int Run(CliContext c)
        {
            c.Err.WriteLine("\"build\" is not available in this build.");
            return CliExit.Usage;
        }
    }
}
