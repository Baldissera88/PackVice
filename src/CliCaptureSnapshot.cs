namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // capture-snapshot: used inside the test machine of a capture. It reads the files and registry of this PC, or compares
    // two such snapshots. It changes nothing on the PC.
    public sealed class CliCaptureSnapshot : ICliCommand
    {
        // Reads this PC. Tests replace it.
        internal static Func<CliContext, CaptureSnapshot> Take = delegate (CliContext c)
        {
            using (CaptureRegReader reg = new CaptureRegReader())
                return CaptureSnapshot.Take(new LocalFileScan(), reg, CaptureTokens.ThisPc(), Environment.Is64BitOperatingSystem, c.Cancel);
        };

        public string Name { get { return "capture-snapshot"; } }
        public string Usage { get { return "capture-snapshot --out <file.pvsnap> | --diff <before> <after> --out <folder>"; } }

        public int Run(CliContext c)
        {
            string output, before;
            c.Options.TryGetValue("out", out output);
            bool diff = c.Options.TryGetValue("diff", out before);
            if (string.IsNullOrEmpty(output) || output == "true" || (diff && (c.Positional.Count != 1 || before == "true")))
            {
                c.Err.WriteLine("Use: " + Usage);
                return CliExit.Usage;
            }
            if (!diff)
            {
                CaptureSnapshot s = Take(c);
                string dir = Path.GetDirectoryName(Path.GetFullPath(output));
                Directory.CreateDirectory(dir);
                s.Save(output);
                c.Data["files"] = s.Files.Count;
                c.Data["registryKeys"] = s.Keys.Count;
                c.Out.WriteLine("Snapshot: " + s.Files.Count.ToString(CultureInfo.InvariantCulture) + " files, " + s.Keys.Count.ToString(CultureInfo.InvariantCulture) + " registry keys.");
                return CliExit.Ok;
            }
            CaptureData d = CaptureDiff.Compare(CaptureSnapshot.Load(before), CaptureSnapshot.Load(c.Positional[0]));
            Directory.CreateDirectory(output);
            CaptureDiff.CopyFiles(d, output, c.Log);
            CaptureFile.SaveFolder(d, output);
            List<string> links = new List<string>();
            foreach (CapturedShortcut s in d.Shortcuts) links.Add(s.Path);
            File.WriteAllLines(Path.Combine(output, "shortcut-paths.txt"), links.ToArray(), new UTF8Encoding(false));
            c.Data["files"] = d.Files.Count;
            c.Data["registry"] = d.Registry.Count;
            c.Data["shortcuts"] = d.Shortcuts.Count;
            c.Data["services"] = d.Services.Count;
            c.Out.WriteLine("Capture: " + d.Files.Count.ToString(CultureInfo.InvariantCulture) + " files, " + d.Registry.Count.ToString(CultureInfo.InvariantCulture)
                + " registry values, " + d.Shortcuts.Count.ToString(CultureInfo.InvariantCulture) + " shortcuts, " + d.Services.Count.ToString(CultureInfo.InvariantCulture) + " services.");
            return CliExit.Ok;
        }
    }
}
