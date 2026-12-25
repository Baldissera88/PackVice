namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Xml.Serialization;

    // build msi from a .pvproj project or a .pvcap capture, and build msix from a capture.
    public sealed class CliBuild : ICliCommand
    {
        // Builds the MSI file. Tests replace it: the real one needs Windows Installer.
        internal static Action<MsiProject, string, Action<string>> BuildMsiFile = MsiBuilder.BuildFile;

        public string Name { get { return "build"; } }
        public string Usage { get { return "build msi --project <x.pvproj> | build msi --capture <x.pvcap> | build msix --capture <x.pvcap> --publisher <CN=...>   [--out <file>] [--name] [--manufacturer] [--version] [--upgrade-code]"; } }

        static string Option(CliContext c, string name)
        {
            string v;
            return c.Options.TryGetValue(name, out v) && v != "true" && v.Length > 0 ? v : null;
        }

        // "--version 1.2.3": the command line reads --version as a flag without a value, so the value is taken from the
        // arguments here, and it is not a second word of the command.
        static List<string> Words(CliContext c)
        {
            List<string> words = new List<string>(c.Positional);
            for (int i = 0; i + 1 < c.Args.Length; i++)
            {
                if (!string.Equals(c.Args[i], "--version", StringComparison.OrdinalIgnoreCase) || c.Args[i + 1].StartsWith("--", StringComparison.Ordinal)) continue;
                if (words.Remove(c.Args[i + 1])) c.Options["version"] = c.Args[i + 1];
            }
            return words;
        }

        public int Run(CliContext c)
        {
            List<string> words = Words(c);
            string kind = words.Count == 1 ? words[0].ToLowerInvariant() : "";
            string project = Option(c, "project"), capture = Option(c, "capture");
            if ((kind != "msi" && kind != "msix") || (project == null) == (capture == null) || (kind == "msix" && capture == null))
            {
                c.Err.WriteLine("Use: " + Usage);
                return CliExit.Usage;
            }
            string input = Path.GetFullPath(project ?? capture);
            if (!File.Exists(input))
            {
                c.Err.WriteLine("The file was not found: " + input);
                return CliExit.Usage;
            }
            if (project != null) return FromProject(c, input);
            string work = Path.Combine(Path.GetTempPath(), "PackVice", Guid.NewGuid().ToString("N"));
            try
            {
                CaptureData d = CaptureFile.Load(input, work);
                return kind == "msi" ? Msi(c, d, input) : Msix(c, d, input);
            }
            finally
            {
                try { if (Directory.Exists(work)) Directory.Delete(work, true); }
                catch (Exception) { }
            }
        }

        static string Output(CliContext c, string input, string name, string extension)
        {
            string o = Option(c, "out");
            if (o != null) return Path.GetFullPath(o);
            foreach (char bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, '-');
            return Path.Combine(Path.GetDirectoryName(input), name + extension);
        }

        int FromProject(CliContext c, string input)
        {
            MsiProject p;
            using (FileStream fs = File.OpenRead(input)) p = (MsiProject)new XmlSerializer(typeof(MsiProject)).Deserialize(fs);
            if (Option(c, "version") != null) p.Version = Option(c, "version");
            string output = Output(c, input, p.ProductName + " " + p.Version, ".msi");
            return Build(c, p, output);
        }

        static int Build(CliContext c, MsiProject p, string output)
        {
            try { MsiBuilder.Validate(p); }
            catch (ArgumentException ex)
            {
                c.Err.WriteLine(ex.Message);
                return CliExit.Failed;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            BuildMsiFile(p, output, c.Job.Log);
            c.Data["file"] = output;
            c.Out.WriteLine("Built " + output);
            return CliExit.Ok;
        }

        static string Stem(CaptureData d, string input)
        {
            return Path.GetFileNameWithoutExtension(string.IsNullOrEmpty(d.SetupFile) ? input : d.SetupFile);
        }

        static int Msi(CliContext c, CaptureData d, string input)
        {
            string name = Option(c, "name") ?? Stem(d, input);
            string manufacturer = Option(c, "manufacturer") ?? Settings.Get(PrefKeys.Manufacturer, "");
            if (manufacturer.Length == 0)
            {
                c.Err.WriteLine("Give the manufacturer with --manufacturer.");
                return CliExit.Usage;
            }
            string version = Option(c, "version") ?? "1.0.0";
            // The same product keeps its upgrade code, so a newer build replaces the older one.
            string upgrade = Option(c, "upgrade-code") ?? "{" + MsiBuilder.StableGuid(new Guid("6b1f8b0e-6d2a-4c55-9b8a-2f0c7a1e9d34"), (manufacturer + "|" + name).ToLowerInvariant()).ToString().ToUpperInvariant() + "}";
            CaptureMsiResult made = CaptureToMsi.Make(d, name, manufacturer, version, upgrade);
            int code = Build(c, made.Project, Output(c, input, name + " " + version, ".msi"));
            if (code == CliExit.Ok)
            {
                c.Data["upgradeCode"] = upgrade;
                Warnings(c, made.Warnings);
            }
            return code;
        }

        static int Msix(CliContext c, CaptureData d, string input)
        {
            MsixOptions o = new MsixOptions();
            o.Publisher = Option(c, "publisher");
            string name = Option(c, "name") ?? Stem(d, input);
            o.DisplayName = name;
            o.Name = MsixManifest.CleanName(name);
            o.PublisherDisplayName = Option(c, "manufacturer") ?? CommonName(o.Publisher);
            o.Version = MsixManifest.CleanVersion(Option(c, "version") ?? "1.0.0");
            string problem = MsixManifest.PublisherProblem(o.Publisher);
            if (problem == null && o.Version == null) problem = "The version must look like 1.2.3.0, each part 65535 or less.";
            if (problem != null)
            {
                c.Err.WriteLine(problem);
                return CliExit.Usage;
            }
            string output = Output(c, input, name + " " + o.Version, ".msix");
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            MsixResult made = MsixBuilder.Build(d, o, output, c.Job.Log);
            c.Data["file"] = output;
            c.Out.WriteLine("Built " + output + ". Sign it before it can be installed.");
            Warnings(c, made.Warnings);
            return CliExit.Ok;
        }

        // The CN of a certificate subject.
        internal static string CommonName(string subject)
        {
            string s = subject ?? "";
            if (!s.StartsWith("CN=", StringComparison.OrdinalIgnoreCase)) return s;
            s = s.Substring(3);
            if (s.StartsWith("\"", StringComparison.Ordinal))
            {
                int end = s.IndexOf('"', 1);
                return end > 0 ? s.Substring(1, end - 1) : s.Trim('"');
            }
            int comma = s.IndexOf(',');
            return comma < 0 ? s : s.Substring(0, comma);
        }

        static void Warnings(CliContext c, List<string> warnings)
        {
            c.Data["warnings"] = warnings;
            foreach (string w in warnings) c.Out.WriteLine("Note: " + w);
        }
    }
}
