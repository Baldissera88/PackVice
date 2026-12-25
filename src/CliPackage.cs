namespace PackVice
{
    using System;
    using System.IO;

    public sealed class CliPackage : ICliCommand
    {
        public string Name { get { return "package"; } }
        public string Usage { get { return "package --source <folder> --setup <file> --out <folder>"; } }

        public int Run(CliContext c)
        {
            string source, setup, output;
            c.Options.TryGetValue("source", out source);
            c.Options.TryGetValue("setup", out setup);
            c.Options.TryGetValue("out", out output);
            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(setup) || string.IsNullOrEmpty(output))
            {
                c.Err.WriteLine("Usage: PackVice " + Usage);
                return CliExit.Usage;
            }
            if (!Directory.Exists(source))
            {
                c.Err.WriteLine("The source folder was not found: " + source);
                return CliExit.Usage;
            }
            // --setup is a name in the source folder, or a path to a file in it.
            string root = Path.GetFullPath(source).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(Path.Combine(root, setup));
            if (!File.Exists(full) && File.Exists(setup)) full = Path.GetFullPath(setup);
            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(full))
            {
                c.Err.WriteLine("The setup file must be inside the source folder: " + setup);
                return CliExit.Usage;
            }
            string file = IntuneWin.Create(source, full.Substring(root.Length), Path.GetFullPath(output), c.Job.Log);
            c.Data["file"] = file;
            c.Data["bytes"] = new FileInfo(file).Length;
            c.Out.WriteLine("Created " + file);
            return CliExit.Ok;
        }
    }
}
