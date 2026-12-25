namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Security;
    using System.Text;
    using System.Text.RegularExpressions;

    // What PackVice knows about Windows Sandbox on this PC.
    public sealed class SandboxFacts
    {
        // %windir%\System32\WindowsSandbox.exe is there
        public bool ExePresent;
        // Win32_OptionalFeature Containers-DisposableClientVM: 1 enabled, 2 disabled, 3 absent. null when WMI failed.
        public int? FeatureState;
        // HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\EditionID
        public string EditionId;
        public bool? HypervisorPresent;
        public bool? VirtualizationFirmwareEnabled;
        public bool Running;
    }

    public enum SandboxStatus { Ready, NotEnabled, NotSupportedEdition, NoVirtualization, AlreadyRunning }

    public static class SandboxCheck
    {
        public const string EnableCommand = "Enable-WindowsOptionalFeature -Online -FeatureName Containers-DisposableClientVM -All";

        // Pure: the same facts always give the same answer.
        public static SandboxStatus Evaluate(SandboxFacts f)
        {
            if (f == null) return SandboxStatus.NotEnabled;
            if (f.EditionId != null && f.EditionId.StartsWith("Core", StringComparison.OrdinalIgnoreCase)) return SandboxStatus.NotSupportedEdition;
            bool featureOff = f.FeatureState.HasValue && f.FeatureState.Value != 1;
            if (featureOff || (!f.ExePresent && !(f.FeatureState.HasValue && f.FeatureState.Value == 1))) return SandboxStatus.NotEnabled;
            if (f.HypervisorPresent != true && f.VirtualizationFirmwareEnabled == false) return SandboxStatus.NoVirtualization;
            if (f.Running) return SandboxStatus.AlreadyRunning;
            return SandboxStatus.Ready;
        }

        // The plain explanation. copyText is a command for the Copy button, or null.
        public static string Explain(SandboxStatus s, out string copyText)
        {
            copyText = null;
            switch (s)
            {
                case SandboxStatus.NotEnabled:
                    copyText = EnableCommand;
                    return "Windows Sandbox is not turned on. Open Turn Windows features on or off, select Windows Sandbox and restart. Or run as administrator: " + EnableCommand;
                case SandboxStatus.NoVirtualization:
                    return "Turn on virtualization in the firmware (BIOS or UEFI). In a virtual machine, turn on nested virtualization.";
                case SandboxStatus.NotSupportedEdition:
                    return "Windows Sandbox needs Windows Pro, Enterprise or Education.";
                case SandboxStatus.AlreadyRunning:
                    return "Windows Sandbox runs only once at a time. Close the open sandbox first.";
                default:
                    return "Windows Sandbox is ready.";
            }
        }

        public static SandboxFacts ReadFacts()
        {
            SandboxFacts f = new SandboxFacts();
            try
            {
                string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                f.ExePresent = !string.IsNullOrEmpty(win) && File.Exists(Path.Combine(win, @"System32\WindowsSandbox.exe"));
            }
            catch (Exception) { }
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    object v = k == null ? null : k.GetValue("EditionID");
                    f.EditionId = v as string;
                }
            }
            catch (Exception) { }
            try
            {
                using (System.Management.ManagementObjectSearcher s = new System.Management.ManagementObjectSearcher("SELECT InstallState FROM Win32_OptionalFeature WHERE Name='Containers-DisposableClientVM'"))
                {
                    foreach (System.Management.ManagementBaseObject o in s.Get())
                    {
                        object st = o["InstallState"];
                        if (st != null) f.FeatureState = Convert.ToInt32(st, CultureInfo.InvariantCulture);
                    }
                    if (!f.FeatureState.HasValue) f.FeatureState = 3;
                }
            }
            catch (Exception) { }
            try
            {
                using (System.Management.ManagementObjectSearcher s = new System.Management.ManagementObjectSearcher("SELECT HypervisorPresent FROM Win32_ComputerSystem"))
                {
                    foreach (System.Management.ManagementBaseObject o in s.Get())
                    {
                        object v = o["HypervisorPresent"];
                        if (v != null) f.HypervisorPresent = Convert.ToBoolean(v, CultureInfo.InvariantCulture);
                    }
                }
            }
            catch (Exception) { }
            try
            {
                using (System.Management.ManagementObjectSearcher s = new System.Management.ManagementObjectSearcher("SELECT VirtualizationFirmwareEnabled FROM Win32_Processor"))
                {
                    foreach (System.Management.ManagementBaseObject o in s.Get())
                    {
                        object v = o["VirtualizationFirmwareEnabled"];
                        if (v != null) f.VirtualizationFirmwareEnabled = Convert.ToBoolean(v, CultureInfo.InvariantCulture);
                    }
                }
            }
            catch (Exception) { }
            f.Running = IsRunning();
            return f;
        }

        // Is the sandbox still there: its programs, or the memory of its virtual machine. Best effort. vmmem is also WSL,
        // so a PC with WSL running always says yes, which only means that a closed window is not noticed.
        public static bool IsAlive()
        {
            if (IsRunning()) return true;
            foreach (string n in new string[] { "vmmemWindowsSandbox", "vmmem" })
            {
                try
                {
                    Process[] p = Process.GetProcessesByName(n);
                    bool any = p.Length > 0;
                    foreach (Process x in p) x.Dispose();
                    if (any) return true;
                }
                catch (Exception) { }
            }
            return false;
        }

        public static bool IsRunning()
        {
            foreach (string n in new string[] { "WindowsSandbox", "WindowsSandboxClient", "WindowsSandboxRemoteSession" })
            {
                try
                {
                    Process[] p = Process.GetProcessesByName(n);
                    bool any = p.Length > 0;
                    foreach (Process x in p) x.Dispose();
                    if (any) return true;
                }
                catch (Exception) { }
            }
            return false;
        }
    }

    // What happens to the app after the install: it is removed right away, it waits for the button, or it stays.
    public enum UninstallMode { Right, Wait, None }

    public static class UninstallModes
    {
        public static string Key(UninstallMode m)
        {
            return m == UninstallMode.Wait ? "wait" : m == UninstallMode.None ? "none" : "right";
        }

        public static UninstallMode Parse(string key)
        {
            if (string.Equals(key, "wait", StringComparison.OrdinalIgnoreCase)) return UninstallMode.Wait;
            if (string.Equals(key, "none", StringComparison.OrdinalIgnoreCase)) return UninstallMode.None;
            return UninstallMode.Right;
        }

        public static string Label(UninstallMode m)
        {
            switch (m)
            {
                case UninstallMode.Wait: return "Wait, I uninstall with a button";
                case UninstallMode.None: return "Do not uninstall";
                default: return "Uninstall right after the install";
            }
        }
    }

    public sealed class SandboxOptions
    {
        public AppPackage Package;
        public int MemoryMB = 4096;
        public bool Networking = true;
        public bool AsSystem = true;
        public bool Run32Bit = true;
        public int TimeoutMinutes = 30;
        public bool CloseWhenDone;
        // Where the run goes. A Hyper-V run has no .wsb file and never shuts down by itself.
        public TestEnvKind Target;
        public UninstallMode Uninstall = UninstallMode.Right;
        // Minutes that the sandbox waits for a request in Wait mode, counted again after every attempt.
        public const int WaitMinutes = 120;

        // The old yes or no: any uninstall at all.
        public bool TestUninstall
        {
            get { return Uninstall != UninstallMode.None; }
            set
            {
                if (!value) Uninstall = UninstallMode.None;
                else if (Uninstall == UninstallMode.None) Uninstall = UninstallMode.Right;
            }
        }

        // The mode that really runs: a discover run never uninstalls.
        public UninstallMode EffectiveUninstall { get { return Discover ? UninstallMode.None : Uninstall; } }
        // Only installs and reads the new uninstall entries. No detection and no uninstall step.
        public bool Discover;

        // Networking after the policy: DisableSandboxNetworking turns it off whatever was chosen.
        public bool EffectiveNetworking
        {
            get { return Networking && !Policy.IsOn(PolicyNames.DisableSandboxNetworking); }
        }

        // The defaults from Settings (SandboxSettings writes them).
        public static SandboxOptions FromSettings()
        {
            SandboxOptions o = new SandboxOptions();
            o.MemoryMB = Settings.GetInt(PrefKeys.SandboxMemoryMB, 4096, 2048, 65536);
            o.Networking = Settings.GetBool(PrefKeys.SandboxNetworking, true);
            o.AsSystem = Settings.GetBool(PrefKeys.SandboxAsSystem, true);
            o.Run32Bit = Settings.GetBool(PrefKeys.Sandbox32Bit, true);
            o.TimeoutMinutes = Settings.GetInt(PrefKeys.SandboxTimeoutMinutes, 30, 1, 240);
            o.CloseWhenDone = Settings.GetBool(PrefKeys.SandboxCloseWhenDone, false);
            o.Uninstall = UninstallModes.Parse(Settings.Get(PrefKeys.SandboxUninstallMode, "right"));
            return o;
        }
    }

    // Paths inside the sandbox.
    public static class SandboxPaths
    {
        public const string Root = @"C:\PackVice";
        public const string Package = @"C:\PackVice\Package";
        public const string Tools = @"C:\PackVice\Tools";
        public const string Results = @"C:\PackVice\Results";
        public const string Work = @"C:\PackVice\Work";
        // A local copy of Tools and a local results folder. The steps run from here, so the SYSTEM account never needs the shared folders.
        public const string Local = @"C:\PackVice\Local";
        public const string LocalLogs = @"C:\PackVice\Local\Results\logs";
        public const string RunScript = @"C:\PackVice\Tools\run.ps1";
    }

    public static class WsbFile
    {
        // The Windows Sandbox configuration. contentFolder is the extracted .intunewin, or null to map the package source folder.
        public static string Build(SandboxOptions o, string runFolder, string contentFolder)
        {
            if (o == null) throw new ArgumentNullException("o");
            string package = contentFolder;
            if (string.IsNullOrEmpty(package) && o.Package != null) package = o.Package.SourceFolder;
            if (string.IsNullOrEmpty(package)) throw new InvalidOperationException("There is no package folder to test.");
            int memory = o.MemoryMB < 2048 ? 2048 : o.MemoryMB;
            StringBuilder sb = new StringBuilder();
            sb.Append("<Configuration>\r\n");
            sb.Append("  <vGPU>Disable</vGPU>\r\n");
            sb.Append("  <Networking>").Append(o.EffectiveNetworking ? "Enable" : "Disable").Append("</Networking>\r\n");
            sb.Append("  <MemoryInMB>").Append(memory.ToString(CultureInfo.InvariantCulture)).Append("</MemoryInMB>\r\n");
            sb.Append("  <ClipboardRedirection>Enable</ClipboardRedirection>\r\n");
            sb.Append("  <MappedFolders>\r\n");
            Folder(sb, package, SandboxPaths.Package, true);
            Folder(sb, Join(runFolder, "Tools"), SandboxPaths.Tools, true);
            Folder(sb, Join(runFolder, "Results"), SandboxPaths.Results, false);
            sb.Append("  </MappedFolders>\r\n");
            sb.Append("  <LogonCommand>\r\n");
            sb.Append("    <Command>").Append(Esc("powershell.exe -NoProfile -ExecutionPolicy Bypass -File " + SandboxPaths.RunScript)).Append("</Command>\r\n");
            sb.Append("  </LogonCommand>\r\n");
            sb.Append("</Configuration>\r\n");
            return sb.ToString();
        }

        // Host paths are Windows paths, so a folder name is added with a backslash unless the run folder uses another separator.
        static string Join(string folder, string name)
        {
            string sep = folder.IndexOf('\\') >= 0 ? "\\" : Path.DirectorySeparatorChar.ToString();
            return folder.TrimEnd('\\', '/') + sep + name;
        }

        static void Folder(StringBuilder sb, string host, string inside, bool readOnly)
        {
            sb.Append("    <MappedFolder><HostFolder>").Append(Esc(host)).Append("</HostFolder><SandboxFolder>").Append(Esc(inside))
              .Append("</SandboxFolder><ReadOnly>").Append(readOnly ? "true" : "false").Append("</ReadOnly></MappedFolder>\r\n");
        }

        static string Esc(string s)
        {
            return SecurityElement.Escape(s ?? "");
        }
    }

    // A prepared run: the folders and the .wsb file.
    public sealed class SandboxRun
    {
        public string RunFolder, ToolsFolder, ResultsFolder, ContentFolder, WsbPath;
        public SandboxOptions Options;
        public DateTime StartedUtc;
    }

    public static class SandboxRunner
    {
        public static string DefaultRoot()
        {
            return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PackVice"), "Sandbox");
        }

        // Writes the run folder with the scripts and, for Windows Sandbox, the .wsb file. Does not start anything.
        public static SandboxRun Prepare(SandboxOptions o, string root, Action<string> log)
        {
            if (o == null || o.Package == null) throw new InvalidOperationException("There is nothing to test.");
            AppPackage p = o.Package;
            if (string.IsNullOrEmpty(p.InstallCommand)) throw new InvalidOperationException("Enter the install command first.");
            bool hasFolder = !string.IsNullOrEmpty(p.SourceFolder) && Directory.Exists(p.SourceFolder);
            bool hasWin = !string.IsNullOrEmpty(p.IntuneWinPath) && File.Exists(p.IntuneWinPath);
            if (!hasFolder && !hasWin) throw new InvalidOperationException("Choose the source folder or an .intunewin file.");
            if (string.IsNullOrEmpty(root)) root = DefaultRoot();

            SandboxRun run = new SandboxRun();
            run.Options = o;
            run.StartedUtc = DateTime.UtcNow;
            string id = Guid.NewGuid().ToString("N").Substring(0, 6);
            run.RunFolder = Path.Combine(root, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + id);
            run.ToolsFolder = Path.Combine(run.RunFolder, "Tools");
            run.ResultsFolder = Path.Combine(run.RunFolder, "Results");
            Directory.CreateDirectory(run.ToolsFolder);
            Directory.CreateDirectory(run.ResultsFolder);
            if (!hasFolder)
            {
                run.ContentFolder = Path.Combine(run.RunFolder, "Content");
                Directory.CreateDirectory(run.ContentFolder);
                if (log != null) log("Extracting the .intunewin file.");
                IntuneWin.Extract(p.IntuneWinPath, run.ContentFolder, log);
            }
            WriteScript(Path.Combine(run.ToolsFolder, "run.ps1"), SandboxScripts.Run(o));
            WriteScript(Path.Combine(run.ToolsFolder, "step.ps1"), SandboxScripts.Step(o));
            WriteScript(Path.Combine(run.ToolsFolder, "detect.ps1"), SandboxScripts.Detect(o));
            SafeIo.WriteAtomic(Path.Combine(run.ToolsFolder, "config.json"), SandboxScripts.Config(o), new UTF8Encoding(false));
            if (o.Target == TestEnvKind.WindowsSandbox)
            {
                run.WsbPath = Path.Combine(run.RunFolder, "PackVice.wsb");
                SafeIo.WriteAtomic(run.WsbPath, WsbFile.Build(o, run.RunFolder, run.ContentFolder), new UTF8Encoding(false));
            }
            Prune(root, run.RunFolder);
            return run;
        }

        static void WriteScript(string path, string text)
        {
            // A byte order mark, so Windows PowerShell 5.1 reads the file as UTF-8.
            byte[] body = new UTF8Encoding(false).GetBytes(text);
            byte[] all = new byte[body.Length + 3];
            all[0] = 0xEF;
            all[1] = 0xBB;
            all[2] = 0xBF;
            Array.Copy(body, 0, all, 3, body.Length);
            SafeIo.WriteAtomic(path, all);
        }

        // Keeps the newest ten run folders.
        internal static void Prune(string root, string keep)
        {
            try
            {
                string[] dirs = Directory.GetDirectories(root);
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < dirs.Length - 10; i++)
                {
                    if (string.Equals(dirs[i], keep, StringComparison.OrdinalIgnoreCase)) continue;
                    try { Directory.Delete(dirs[i], true); } catch (Exception) { }
                }
            }
            catch (Exception) { }
        }

        public static void Start(SandboxRun run)
        {
            ProcessStartInfo psi = new ProcessStartInfo(run.WsbPath);
            psi.UseShellExecute = true;
            Process.Start(psi);
        }
    }
}
