namespace PackVice
{
    using System;
    using System.Collections.Generic;

    // What a capture found. Reason says why something is left out, or is null. Fixed: it cannot be ticked.
    public abstract class CaptureItem
    {
        // "added" or "changed"
        public string Change = "added";
        public string Reason;
        public bool Fixed;
        public bool Selected = true;
    }

    public sealed class CapturedFile : CaptureItem
    {
        // The full path in the test machine, and the same as a standard folder and the rest.
        public string Path, Token, Relative;
        public long Size;
        // The name of the kept copy in the files folder, or null when no copy was kept.
        public string Stored;
    }

    public sealed class CapturedRegistry : CaptureItem
    {
        // "HKLM" or "HKCU"
        public string Root = "HKLM";
        public bool View32;
        public string Key;
        // null: only the key. "" : the default value.
        public string Name;
        // "key", "sz", "expand", "dword", "qword", "multi" or "binary"
        public string Type = "key";
        // string, int, long, string[] or byte[]
        public object Value;
    }

    public sealed class CapturedShortcut : CaptureItem
    {
        // The .lnk file
        public string Path, Token, Relative;
        public string Name, Target, Arguments, WorkingDirectory, Description, IconLocation;
    }

    public sealed class CapturedService : CaptureItem
    {
        public string Name, DisplayName, Description, ImagePath, Account;
        // 2 automatic, 3 manual, 4 disabled
        public int Start = 3;
        // 16 own process, 32 shared process
        public int Type = 16;
        public int ErrorControl = 1;
        public string[] Dependencies = new string[0];
    }

    public sealed class CaptureData
    {
        public string SetupFile, Arguments;
        public bool Silent;
        public DateTime CreatedUtc;
        public bool Is64Bit = true;
        public Dictionary<string, string> Roots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public List<CapturedFile> Files = new List<CapturedFile>();
        public List<CapturedRegistry> Registry = new List<CapturedRegistry>();
        public List<CapturedShortcut> Shortcuts = new List<CapturedShortcut>();
        public List<CapturedService> Services = new List<CapturedService>();
        public List<string> Problems = new List<string>();
        // Where the kept copies are (not saved).
        public string FilesFolder;

        public int SelectedCount
        {
            get
            {
                int n = 0;
                foreach (CapturedFile f in Files) if (f.Selected) n++;
                foreach (CapturedRegistry r in Registry) if (r.Selected) n++;
                foreach (CapturedShortcut s in Shortcuts) if (s.Selected) n++;
                foreach (CapturedService s in Services) if (s.Selected) n++;
                return n;
            }
        }
    }
}

namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    public sealed class CaptureOptions
    {
        public string SetupPath, Arguments;
        // The setup runs by itself and the capture goes on when it ends; otherwise the person clicks Done installing.
        public bool Silent;
        // The files next to the setup file are needed too.
        public bool CopyFolder;
        // "sandbox" or "hyperv"
        public string Environment = "sandbox";
    }

    // Starts a capture in a test machine and reads what came back.
    public static class CaptureRunner
    {
        // Starts Windows Sandbox when no test environment is there for it. Tests replace it.
        public static Action<TestEnvRun> StartWindowsSandbox = delegate (TestEnvRun run)
        {
            SandboxStatus status = SandboxCheck.Evaluate(SandboxCheck.ReadFacts());
            if (status != SandboxStatus.Ready)
            {
                string copy;
                throw new InvalidOperationException(SandboxCheck.Explain(status, out copy));
            }
            SandboxRun sandbox = new SandboxRun();
            sandbox.WsbPath = Path.Combine(run.RunFolder, "PackVice.wsb");
            SandboxRunner.Start(sandbox);
        };

        public static string DefaultRoot()
        {
            return Path.Combine(Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "PackVice"), "Capture");
        }

        // Writes the run folder: the setup file, PackVice itself, run.ps1 and, for Windows Sandbox, the .wsb file.
        public static TestEnvRun Prepare(CaptureOptions o, string root, string packViceExe, Action<string> log)
        {
            if (o == null || string.IsNullOrEmpty(o.SetupPath) || !File.Exists(o.SetupPath)) throw new FileNotFoundException("Choose the setup file.");
            string setup = Path.GetFullPath(o.SetupPath);
            if (string.IsNullOrEmpty(root)) root = DefaultRoot();

            TestEnvRun run = new TestEnvRun();
            run.Kind = o.Environment == "hyperv" ? TestEnvKind.HyperV : TestEnvKind.WindowsSandbox;
            run.Title = run.Kind == TestEnvKind.HyperV ? "Hyper-V" : "Windows Sandbox";
            run.StartedUtc = DateTime.UtcNow;
            run.RunFolder = Path.Combine(root, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 6));
            run.ToolsFolder = Path.Combine(run.RunFolder, "Tools");
            run.ResultsFolder = Path.Combine(run.RunFolder, "Results");
            run.PackageFolder = Path.Combine(run.RunFolder, "Package");
            Directory.CreateDirectory(run.ToolsFolder);
            Directory.CreateDirectory(run.ResultsFolder);
            Directory.CreateDirectory(run.PackageFolder);
            SandboxRunner.Prune(root, run.RunFolder);
            if (o.CopyFolder)
            {
                if (log != null) log("Copying the folder of the setup file.");
                string from = Path.GetDirectoryName(setup).TrimEnd('\\', '/');
                foreach (string f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
                {
                    string to = Path.Combine(run.PackageFolder, f.Substring(from.Length + 1));
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    File.Copy(f, to, true);
                }
            }
            else File.Copy(setup, Path.Combine(run.PackageFolder, Path.GetFileName(setup)), true);

            File.Copy(packViceExe, Path.Combine(run.ToolsFolder, "PackVice.exe"), true);
            // A byte order mark, so Windows PowerShell 5.1 reads the file as UTF-8.
            SafeIo.WriteAtomic(Path.Combine(run.ToolsFolder, "run.ps1"), "\uFEFF" + CaptureScripts.Run(), new UTF8Encoding(false));
            SafeIo.WriteAtomic(Path.Combine(run.ToolsFolder, "config.json"), CaptureScripts.Config(Path.GetFileName(setup), o.Arguments, o.Silent), new UTF8Encoding(false));
            // The machine gets the networking from Settings and the policy. Nothing is uninstalled, and the time limit of a
            // Hyper-V machine (four steps and 30 minutes) is at least three hours, longer than the wait for Done installing.
            SandboxOptions so = SandboxOptions.FromSettings();
            so.Target = run.Kind;
            so.Uninstall = UninstallMode.None;
            so.TimeoutMinutes = Math.Max(so.TimeoutMinutes, 40);
            run.State = so;
            if (run.Kind == TestEnvKind.WindowsSandbox)
            {
                SafeIo.WriteAtomic(Path.Combine(run.RunFolder, "PackVice.wsb"), WsbFile.Build(so, run.RunFolder, run.PackageFolder), new UTF8Encoding(false));
            }
            return run;
        }

        // Starts the machine. Returns the environment that runs it, or null for the plain Windows Sandbox start.
        public static ITestEnvironment Start(TestEnvRun run, IJob job)
        {
            string key = run.Kind == TestEnvKind.HyperV ? "hyperv" : "sandbox";
            ITestEnvironment env = TestEnvironments.Create(key);
            if (env != null)
            {
                TestEnvStatus status = env.Check();
                if (status != null && !status.Ready) throw new InvalidOperationException(status.Problem);
                run.Title = env.Title;
                env.Start(run, job);
                return env;
            }
            if (run.Kind == TestEnvKind.HyperV) throw new InvalidOperationException("Hyper-V is not available in this build. Choose Windows Sandbox.");
            StartWindowsSandbox(run);
            return null;
        }

        // Why the test machine gave up before the capture was done, or null when it did not say.
        public static string Failure(ITestEnvironment env, TestEnvRun run, SandboxReport report)
        {
            IEnvironmentFailure f = env as IEnvironmentFailure;
            return f == null || run == null || report.Done ? null : f.Failure(run);
        }

        // The capture of a finished run. Throws with what the test machine said when there is none.
        public static CaptureData Read(TestEnvRun run, CaptureOptions o, IEnumerable<string> exclusions)
        {
            string error = Path.Combine(run.ResultsFolder, CaptureScripts.ErrorFile);
            string folder = Path.Combine(run.ResultsFolder, "capture");
            if (File.Exists(error)) throw new InvalidOperationException("The capture stopped: " + Encoding.UTF8.GetString(SafeIo.ReadLimited(error, SafeIo.MaxSmallFile)).Trim().TrimStart('\uFEFF'));
            if (!File.Exists(Path.Combine(folder, CaptureFile.DataFile)))
                throw new InvalidOperationException("The test machine ended without a capture. Run the capture again and click Done installing before you close the window.");
            CaptureData d = CaptureFile.LoadFolder(folder);
            if (o != null)
            {
                d.SetupFile = Path.GetFileName(o.SetupPath);
                d.Arguments = o.Arguments;
                d.Silent = o.Silent;
            }
            CaptureFilters.Apply(d, exclusions);
            return d;
        }
    }
}
