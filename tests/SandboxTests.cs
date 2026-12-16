namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Xml;

    public static class SandboxTests
    {
        const string Code = "{6F1C2A40-5B7D-4E19-9A3C-0D8E1F2B3C4D}";

        public static void Run()
        {
            Availability();
            Explanations();
            WsbStructure();
            WsbEscapingAndLimits();
            WsbNetworkingPolicy();
            CommandPreparation();
            ConfigFile();
            ScriptTexts();
            PrepareWritesRun();
            PrepareChecks();
            ReadPass();
            ReadFailures();
            DiscoverAndFix();
            ReadEdges();
            VerdictWithCodes();
            Meanings();
            Watching();
            Defaults();
        }

        static SandboxFacts Good()
        {
            SandboxFacts f = new SandboxFacts();
            f.ExePresent = true;
            f.FeatureState = 1;
            f.EditionId = "Professional";
            f.HypervisorPresent = true;
            f.VirtualizationFirmwareEnabled = false;
            return f;
        }

        static void Availability()
        {
            T.Equal(SandboxStatus.Ready, SandboxCheck.Evaluate(Good()), "check: ready");
            SandboxFacts f = Good();
            f.FeatureState = 2;
            T.Equal(SandboxStatus.NotEnabled, SandboxCheck.Evaluate(f), "check: feature disabled");
            f = Good();
            f.FeatureState = 3;
            f.ExePresent = false;
            T.Equal(SandboxStatus.NotEnabled, SandboxCheck.Evaluate(f), "check: feature absent");
            f = Good();
            f.FeatureState = null;
            f.ExePresent = false;
            T.Equal(SandboxStatus.NotEnabled, SandboxCheck.Evaluate(f), "check: no exe and no WMI answer");
            f = Good();
            f.FeatureState = null;
            T.Equal(SandboxStatus.Ready, SandboxCheck.Evaluate(f), "check: exe there and no WMI answer is ready");
            f = Good();
            f.ExePresent = false;
            T.Equal(SandboxStatus.Ready, SandboxCheck.Evaluate(f), "check: feature on counts even when the exe is not found");
            f = Good();
            f.EditionId = "CoreSingleLanguage";
            f.FeatureState = 3;
            T.Equal(SandboxStatus.NotSupportedEdition, SandboxCheck.Evaluate(f), "check: Home edition");
            f.EditionId = "Core";
            T.Equal(SandboxStatus.NotSupportedEdition, SandboxCheck.Evaluate(f), "check: Core edition");
            f = Good();
            f.EditionId = "Enterprise";
            T.Equal(SandboxStatus.Ready, SandboxCheck.Evaluate(f), "check: Enterprise");
            f.EditionId = "Education";
            T.Equal(SandboxStatus.Ready, SandboxCheck.Evaluate(f), "check: Education");
            f = Good();
            f.HypervisorPresent = false;
            f.VirtualizationFirmwareEnabled = false;
            T.Equal(SandboxStatus.NoVirtualization, SandboxCheck.Evaluate(f), "check: virtualization off");
            f.HypervisorPresent = null;
            T.Equal(SandboxStatus.NoVirtualization, SandboxCheck.Evaluate(f), "check: virtualization off, hypervisor unknown");
            f.VirtualizationFirmwareEnabled = true;
            T.Equal(SandboxStatus.Ready, SandboxCheck.Evaluate(f), "check: virtualization on");
            f.VirtualizationFirmwareEnabled = null;
            T.Equal(SandboxStatus.Ready, SandboxCheck.Evaluate(f), "check: virtualization unknown is not blocked");
            f = Good();
            f.Running = true;
            T.Equal(SandboxStatus.AlreadyRunning, SandboxCheck.Evaluate(f), "check: already running");
            T.Equal(SandboxStatus.NotEnabled, SandboxCheck.Evaluate(null), "check: no facts");
            f = Good();
            f.EditionId = "Core";
            f.Running = true;
            T.Equal(SandboxStatus.NotSupportedEdition, SandboxCheck.Evaluate(f), "check: edition comes before the other problems");
        }

        static void Explanations()
        {
            string copy;
            string text = SandboxCheck.Explain(SandboxStatus.NotEnabled, out copy);
            T.Check(text.Contains("Turn Windows features on or off") && text.Contains("Windows Sandbox") && text.Contains("restart"), "explain: not enabled gives the steps");
            T.Equal("Enable-WindowsOptionalFeature -Online -FeatureName Containers-DisposableClientVM -All", copy, "explain: not enabled has a command to copy");
            text = SandboxCheck.Explain(SandboxStatus.NoVirtualization, out copy);
            T.Check(text.Contains("firmware") && text.Contains("nested virtualization") && copy == null, "explain: no virtualization");
            text = SandboxCheck.Explain(SandboxStatus.NotSupportedEdition, out copy);
            T.Equal("Windows Sandbox needs Windows Pro, Enterprise or Education.", text, "explain: Home");
            text = SandboxCheck.Explain(SandboxStatus.AlreadyRunning, out copy);
            T.Equal("Windows Sandbox runs only once at a time. Close the open sandbox first.", text, "explain: already running");
            T.Check(SandboxCheck.Explain(SandboxStatus.Ready, out copy).Contains("ready"), "explain: ready");
        }

        static AppPackage Package()
        {
            AppPackage p = new AppPackage();
            p.Name = "Example Notes";
            p.SourceFolder = @"C:\Packages\Example Notes";
            p.SetupFile = "ExampleNotes.msi";
            p.InstallCommand = "msiexec /i \"ExampleNotes.msi\" /qn /norestart";
            p.UninstallCommand = "msiexec /x " + Code + " /qn /norestart";
            p.Detection.Add(AppRule.MsiCode(Code));
            return p;
        }

        static SandboxOptions Options()
        {
            SandboxOptions o = new SandboxOptions();
            o.Package = Package();
            return o;
        }

        static XmlDocument Xml(string text)
        {
            XmlDocument d = new XmlDocument();
            d.LoadXml(text);
            return d;
        }

        static void WsbStructure()
        {
            Func<string, object> old = Policy.Source;
            Policy.Source = delegate (string n) { return null; };
            try
            {
                XmlDocument d = Xml(WsbFile.Build(Options(), @"C:\Runs\20261215-100000-ab12cd", null));
                T.Equal("Configuration", d.DocumentElement.Name, "wsb: root element");
                T.Equal("Disable", d.SelectSingleNode("/Configuration/vGPU").InnerText, "wsb: vGPU is off");
                T.Equal("Enable", d.SelectSingleNode("/Configuration/Networking").InnerText, "wsb: networking is on by default");
                T.Equal("4096", d.SelectSingleNode("/Configuration/MemoryInMB").InnerText, "wsb: memory");
                XmlNodeList folders = d.SelectNodes("/Configuration/MappedFolders/MappedFolder");
                T.Equal(3, folders.Count, "wsb: three mapped folders");
                T.Equal(@"C:\Packages\Example Notes", folders[0].SelectSingleNode("HostFolder").InnerText, "wsb: the package folder is mapped");
                T.Equal(@"C:\PackVice\Package", folders[0].SelectSingleNode("SandboxFolder").InnerText, "wsb: to C:\\PackVice\\Package");
                T.Equal("true", folders[0].SelectSingleNode("ReadOnly").InnerText, "wsb: the package folder is read-only");
                T.Equal(@"C:\Runs\20261215-100000-ab12cd\Tools", folders[1].SelectSingleNode("HostFolder").InnerText, "wsb: tools folder");
                T.Equal(@"C:\PackVice\Tools", folders[1].SelectSingleNode("SandboxFolder").InnerText, "wsb: tools inside");
                T.Equal("true", folders[1].SelectSingleNode("ReadOnly").InnerText, "wsb: tools are read-only");
                T.Equal(@"C:\Runs\20261215-100000-ab12cd\Results", folders[2].SelectSingleNode("HostFolder").InnerText, "wsb: results folder");
                T.Equal(@"C:\PackVice\Results", folders[2].SelectSingleNode("SandboxFolder").InnerText, "wsb: results inside");
                T.Equal("false", folders[2].SelectSingleNode("ReadOnly").InnerText, "wsb: only the results folder is writable");
                T.Equal("powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\\PackVice\\Tools\\run.ps1", d.SelectSingleNode("/Configuration/LogonCommand/Command").InnerText, "wsb: logon command");
                int writable = 0;
                foreach (XmlNode n in d.SelectNodes("//ReadOnly")) if (n.InnerText == "false") writable++;
                T.Equal(1, writable, "wsb: exactly one writable folder");
            }
            finally { Policy.Source = old; }
        }

        static void WsbEscapingAndLimits()
        {
            SandboxOptions o = Options();
            o.Package.SourceFolder = @"C:\Packages\Notes & Sync <beta>";
            o.MemoryMB = 512;
            string text = WsbFile.Build(o, @"C:\Runs\a&b", null);
            T.Check(text.Contains("Notes &amp; Sync &lt;beta&gt;") && text.Contains(@"C:\Runs\a&amp;b\Tools"), "wsb: host paths are XML-escaped");
            XmlDocument d = Xml(text);
            T.Equal(@"C:\Packages\Notes & Sync <beta>", d.SelectNodes("//HostFolder")[0].InnerText, "wsb: the escaped path reads back");
            T.Equal("2048", d.SelectSingleNode("/Configuration/MemoryInMB").InnerText, "wsb: memory is raised to 2048");
            o.MemoryMB = 8192;
            T.Equal("8192", Xml(WsbFile.Build(o, @"C:\Runs\x", null)).SelectSingleNode("/Configuration/MemoryInMB").InnerText, "wsb: memory setting");
            XmlDocument content = Xml(WsbFile.Build(o, @"C:\Runs\x", @"C:\Runs\x\Content"));
            T.Equal(@"C:\Runs\x\Content", content.SelectNodes("//HostFolder")[0].InnerText, "wsb: an extracted .intunewin is mapped instead of the source folder");
            bool threw = false;
            SandboxOptions empty = new SandboxOptions();
            empty.Package = new AppPackage();
            try { WsbFile.Build(empty, @"C:\Runs\x", null); } catch (InvalidOperationException) { threw = true; }
            T.Check(threw, "wsb: no package folder is refused");
        }

        static void WsbNetworkingPolicy()
        {
            Func<string, object> old = Policy.Source;
            try
            {
                Policy.Source = delegate (string n) { return n == PolicyNames.DisableSandboxNetworking ? (object)1 : null; };
                SandboxOptions o = Options();
                o.Networking = true;
                T.Equal("Disable", Xml(WsbFile.Build(o, @"C:\Runs\x", null)).SelectSingleNode("/Configuration/Networking").InnerText, "wsb: policy turns networking off");
                T.Check(!o.EffectiveNetworking, "wsb: EffectiveNetworking follows the policy");
                Policy.Source = delegate (string n) { return null; };
                T.Equal("Enable", Xml(WsbFile.Build(o, @"C:\Runs\x", null)).SelectSingleNode("/Configuration/Networking").InnerText, "wsb: networking on without the policy");
                o.Networking = false;
                T.Equal("Disable", Xml(WsbFile.Build(o, @"C:\Runs\x", null)).SelectSingleNode("/Configuration/Networking").InnerText, "wsb: the user can turn networking off");
            }
            finally { Policy.Source = old; }
        }

        static void CommandPreparation()
        {
            T.Equal("msiexec /i \"a.msi\" /qn /l*v C:\\PackVice\\Local\\Results\\logs\\install-msi.log", SandboxScripts.PrepareCommand("msiexec /i \"a.msi\" /qn", "install-msi.log"), "command: an msiexec command gets a log");
            T.Equal("msiexec /i a.msi /qn /L*v C:\\x.log", SandboxScripts.PrepareCommand("msiexec /i a.msi /qn /L*v C:\\x.log", "install-msi.log"), "command: an existing /L*v is kept");
            T.Equal("msiexec /i a.msi /lv x.log /qn", SandboxScripts.PrepareCommand("msiexec /i a.msi /lv x.log /qn", "install-msi.log"), "command: an existing /lv is kept");
            T.Equal("setup.exe /S", SandboxScripts.PrepareCommand("setup.exe /S", "install-msi.log"), "command: other commands stay");
            T.Check(SandboxScripts.PrepareCommand("C:\\Windows\\System32\\MsiExec.exe /X" + Code + " /qn", "uninstall-msi.log").EndsWith("uninstall-msi.log"), "command: MsiExec.exe with a path");
            T.Check(SandboxScripts.PrepareCommand("cmd /c msiexec /x " + Code + " /qn", "uninstall-msi.log").EndsWith("uninstall-msi.log"), "command: msiexec inside cmd");
            T.Equal("setup.exe /silent /language", SandboxScripts.PrepareCommand("setup.exe /silent /language", "x.log"), "command: a word that starts with l is not a log switch");
            T.Equal(null, SandboxScripts.PrepareCommand(null, "x.log"), "command: null stays null");
            T.Equal("my-msiexec-tool.exe /S", SandboxScripts.PrepareCommand("my-msiexec-tool.exe /S", "x.log"), "command: a name that only contains msiexec is not msiexec");
        }

        static void ConfigFile()
        {
            SandboxOptions o = Options();
            o.TimeoutMinutes = 12;
            o.AsSystem = false;
            o.CloseWhenDone = true;
            Dictionary<string, object> d = Json.Parse(SandboxScripts.Config(o)) as Dictionary<string, object>;
            T.Check(d != null, "config: parses");
            T.Check(Json.Text(d["install"]).EndsWith(@"C:\PackVice\Local\Results\logs\install-msi.log"), "config: install command with its log");
            T.Check(Json.Text(d["uninstall"]).EndsWith(@"C:\PackVice\Local\Results\logs\uninstall-msi.log"), "config: uninstall command with its log");
            T.Equal("false", Json.Text(d["asSystem"]), "config: as system");
            T.Equal("true", Json.Text(d["bit32"]), "config: 32-bit");
            T.Equal(12L, Json.Long(d["timeoutMinutes"]), "config: timeout");
            T.Equal("true", Json.Text(d["testUninstall"]), "config: test uninstall");
            T.Equal("true", Json.Text(d["closeWhenDone"]), "config: close when done");
            o.Package.UninstallCommand = null;
            d = Json.Parse(SandboxScripts.Config(o)) as Dictionary<string, object>;
            T.Equal("false", Json.Text(d["testUninstall"]), "config: no uninstall command, no uninstall test");
            o.TimeoutMinutes = 0;
            d = Json.Parse(SandboxScripts.Config(o)) as Dictionary<string, object>;
            T.Equal(1L, Json.Long(d["timeoutMinutes"]), "config: timeout is at least one minute");
        }

        static void ScriptTexts()
        {
            SandboxOptions o = Options();
            string run = SandboxScripts.Run(o);
            T.Check(run.Contains("'install'") && run.Contains("'detect-install'") && run.Contains("'uninstall'") && run.Contains("'detect-uninstall'"), "script: run has all four steps");
            T.Check(run.Contains("arp-before.json") && run.Contains("arp-after.json") && run.Contains("arp-after-uninstall.json") && run.Contains("arpLeft") && run.Contains("steps.json") && run.Contains("done.flag") && run.Contains("status.json"), "script: run writes the result files");
            T.Check(run.Contains("Register-ScheduledTask") && run.Contains("New-ScheduledTaskPrincipal -UserId 'SYSTEM'"), "script: run uses a SYSTEM scheduled task");
            T.Check(run.Contains("Copy-Item -Path (Join-Path $root 'Package\\*') -Destination $work"), "script: run works on a copy of the package");
            T.Check(run.Contains("ConvertTo-Json -InputObject $Value -Depth 5"), "script: JSON is written with -Depth 5");
            T.Check(run.Contains("shutdown.exe /s"), "script: run can close the sandbox");
            T.Check(run.Contains("\r\n") && !Regex.IsMatch(run, "[^\r]\n"), "script: Windows line endings");
            o.TestUninstall = false;
            string noUn = SandboxScripts.Run(o);
            T.Check(!noUn.Contains("Invoke-Step 'uninstall'") && !noUn.Contains("Invoke-Step 'detect-uninstall'"), "script: no uninstall steps when the test is off");
            T.Check(noUn.Contains("Invoke-Step 'install'"), "script: install stays");
            o = Options();
            o.Package.UninstallCommand = null;
            T.Check(!SandboxScripts.Run(o).Contains("Invoke-Step 'uninstall'"), "script: no uninstall command, no uninstall step");

            string step = SandboxScripts.Step(Options());
            T.Check(step.Contains("SysWOW64\\cmd.exe") && step.Contains("$config.bit32"), "script: step runs 32-bit cmd like the Intune extension");
            T.Check(step.Contains("'/S /C \"' + $command + '\"'"), "script: step quotes the command for cmd");
            T.Check(step.Contains("WaitForExit([int]$config.timeoutMinutes * 60000)") && step.Contains("taskkill.exe"), "script: step stops after the timeout");
            T.Check(step.Contains("System.Diagnostics.ProcessStartInfo") && step.Contains("[System.Diagnostics.Process]::Start($psi)") && !step.Contains("Start-Process"), "script: step starts the installer with System.Diagnostics.Process");
            T.Check(step.Contains("$null = $p.Handle") && step.IndexOf("$null = $p.Handle", StringComparison.Ordinal) < step.IndexOf("WaitForExit(", StringComparison.Ordinal), "script: step reads the process handle before it waits, so the exit code is kept");
            T.Check(step.Contains("$exitCode = $p.ExitCode") && step.Contains("$psi.UseShellExecute = $false") && step.Contains("$psi.CreateNoWindow = $true"), "script: step reads the exit code of a hidden process");
            T.Check(run.Contains("-AllowStartIfOnBatteries") && run.Contains("-DontStopIfGoingOnBatteries") && run.Contains("-ExecutionTimeLimit") && run.Contains("-Settings $settings"), "script: the SYSTEM task starts on battery and has no time limit");
            T.Check(run.Contains("Get-ScheduledTaskInfo") && run.Contains("267011") && run.Contains("did not start"), "script: a SYSTEM task that did not start gives a clear error");
            T.Check(run.Contains("if ($config.asSystem) {") && run.Contains("HKEY_USERS\\S-1-5-18") && run.Contains("Root = 'S-1-5-18\\'"), "script: the SYSTEM profile is read for new uninstall entries when the step runs as SYSTEM");
            T.Check(run.IndexOf("'Users'", StringComparison.Ordinal) > run.IndexOf("if ($config.asSystem)", StringComparison.Ordinal), "script: the SYSTEM profile is added only for asSystem");
            T.Check(step.Contains("detect.ps1") && step.Contains("detected = "), "script: step runs the detection script");
            T.Check(step.Contains("exitCode") && step.Contains("startedUtc") && step.Contains("endedUtc") && step.Contains("timedOut"), "script: step writes the fields of the contract");

            string detect = SandboxScripts.Detect(Options());
            T.Check(detect.Contains("Test-PvMsi -ProductCode '" + Code + "'"), "script: detect.ps1 holds the rules");

            foreach (string s in new string[] { run, noUn, step, detect })
            {
                T.Check(!Regex.IsMatch(s, "[=\\-#*~_]{4,}"), "script: no banner lines");
                T.Check(!s.Contains("Write-Host"), "script: no Write-Host");
                bool ascii = true;
                foreach (char c in s) if (c > 127) ascii = false;
                T.Check(ascii, "script: ASCII only");
            }
        }

        static void PrepareWritesRun()
        {
            string dir = Wp4Fixtures.Temp();
            try
            {
                string source = Path.Combine(dir, "pkg");
                Directory.CreateDirectory(source);
                File.WriteAllText(Path.Combine(source, "ExampleNotes.msi"), "x");
                SandboxOptions o = Options();
                o.Package.SourceFolder = source;
                string root = Path.Combine(dir, "runs");
                SandboxRun run = SandboxRunner.Prepare(o, root, null);
                T.Check(Directory.Exists(run.ResultsFolder) && Directory.Exists(run.ToolsFolder), "prepare: folders");
                T.Check(File.Exists(Path.Combine(run.ToolsFolder, "run.ps1")) && File.Exists(Path.Combine(run.ToolsFolder, "step.ps1")) && File.Exists(Path.Combine(run.ToolsFolder, "detect.ps1")) && File.Exists(Path.Combine(run.ToolsFolder, "config.json")), "prepare: scripts and config");
                byte[] b = File.ReadAllBytes(Path.Combine(run.ToolsFolder, "run.ps1"));
                T.Check(b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF, "prepare: scripts have a byte order mark");
                T.Check(File.Exists(run.WsbPath) && run.WsbPath.EndsWith("PackVice.wsb"), "prepare: .wsb file");
                XmlDocument d = new XmlDocument();
                d.Load(run.WsbPath);
                T.Equal(source, d.SelectNodes("//HostFolder")[0].InnerText, "prepare: the .wsb maps the source folder");
                T.Equal(run.ResultsFolder, d.SelectNodes("//HostFolder")[2].InnerText, "prepare: the .wsb maps this run's results");
                T.Check(run.ContentFolder == null, "prepare: no content folder for a source folder");
                T.Check(Path.GetFileName(run.RunFolder).Length > 16, "prepare: the run folder has a date and an id");
                // the package folder is never changed
                T.Equal(1, Directory.GetFileSystemEntries(source).Length, "prepare: the package folder is untouched");
            }
            finally { Wp4Fixtures.Delete(dir); }
        }

        static void PrepareChecks()
        {
            string dir = Wp4Fixtures.Temp();
            try
            {
                SandboxOptions o = Options();
                o.Package.SourceFolder = Path.Combine(dir, "missing");
                bool threw = false;
                try { SandboxRunner.Prepare(o, dir, null); } catch (InvalidOperationException ex) { threw = ex.Message.Contains("source folder"); }
                T.Check(threw, "prepare: a missing source folder is refused");
                o = Options();
                o.Package.SourceFolder = dir;
                o.Package.InstallCommand = "";
                threw = false;
                try { SandboxRunner.Prepare(o, dir, null); } catch (InvalidOperationException ex) { threw = ex.Message.Contains("install command"); }
                T.Check(threw, "prepare: no install command is refused");
                threw = false;
                try { SandboxRunner.Prepare(new SandboxOptions(), dir, null); } catch (InvalidOperationException) { threw = true; }
                T.Check(threw, "prepare: no package is refused");
            }
            finally { Wp4Fixtures.Delete(dir); }
        }

        static string Fx(string name)
        {
            return Wp4Fixtures.Dir("sandbox", name);
        }

        static void ReadPass()
        {
            SandboxReport r = SandboxResults.Read(Fx("pass"));
            T.Check(r.Valid && r.Done, "read: valid and done");
            T.Equal(2, r.Version, "read: version");
            T.Equal(0, r.ArpLeft.Count, "read: nothing left behind");
            T.Equal(4, r.Steps.Count, "read: four steps");
            SandboxStep install = r.Step("install");
            T.Equal(0, install.ExitCode, "read: install exit code");
            T.Check(install.AsSystem && install.Bit32 && !install.TimedOut, "read: install flags");
            T.Check(install.Command.Contains("ExampleNotes.msi"), "read: install command");
            T.Equal(38.0, install.Seconds, "read: install took 38 seconds");
            T.Equal(DateTimeKind.Utc, install.StartedUtc.Value.Kind, "read: times are UTC");
            T.Check(r.Step("detect-install").Detected == true && r.Step("detect-install").IsDetect, "read: detect after install");
            T.Check(r.Step("detect-uninstall").Detected == false, "read: not detected after uninstall");
            T.Equal(1, r.ArpNew.Count, "read: one new uninstall entry");
            T.Equal("Example Notes", r.ArpNew[0].DisplayName, "read: entry name");
            T.Equal(Code, r.ArpNew[0].ProductCode, "read: entry product code");
            T.Check(r.ArpNew[0].QuietUninstallString == null && r.ArpNew[0].UninstallString.StartsWith("MsiExec.exe"), "read: entry uninstall strings");
            T.Equal(1, r.Logs.Count, "read: one log");
            T.Equal(null, r.Error, "read: no error");
            SandboxVerdict v = r.Verdict(null);
            T.Equal(SandboxOutcome.Passed, v.Outcome, "verdict: passed");
            T.Equal(0, v.Problems.Count, "verdict: no problems");
            T.Equal("Passed", v.Headline, "verdict: headline");
            T.Equal(SandboxOutcome.Passed, SandboxResults.Read(Fx("pass-reboot")).Verdict(null).Outcome, "verdict: 3010 is a success with a restart");
            SandboxLive live = SandboxResults.ReadStatus(Fx("pass"));
            T.Check(live != null && live.Step == "done" && live.State == "done" && live.Utc.HasValue, "status: read from a file with a byte order mark");
            T.Equal("Done", live.Text, "status: text");
            T.Check(SandboxResults.IsDone(Fx("pass")), "done: flag found");
        }

        static void DiscoverAndFix()
        {
            SandboxOptions o = Options();
            o.Discover = true;
            o.Package.Detection.Clear();
            T.Check(SandboxScripts.Detect(o) != null, "discover: a package without rules still gets a detect script");
            string run = SandboxScripts.Run(o);
            T.Check(run.Contains("Invoke-Step 'install'") && run.Contains("arp-after.json"), "discover: installs and reads the entries");
            T.Check(!run.Contains("Invoke-Step 'detect-install'") && !run.Contains("Invoke-Step 'uninstall'") && !run.Contains("Invoke-Step 'detect-uninstall'") && !run.Contains("arp-after-uninstall"), "discover: no detection and no uninstall");
            Dictionary<string, object> d = Json.Parse(SandboxScripts.Config(o)) as Dictionary<string, object>;
            T.Equal("true", Json.Text(d["discover"]), "discover: config says so");
            T.Equal("false", Json.Text(d["testUninstall"]), "discover: no uninstall in the config");
            d = Json.Parse(SandboxScripts.Config(Options())) as Dictionary<string, object>;
            T.Equal("false", Json.Text(d["discover"]), "config: discover is off by default");
            string normal = SandboxScripts.Run(Options());
            T.Check(normal.Contains("Invoke-Step 'detect-install'") && normal.Contains("arp-after-uninstall.json") && normal.Contains("$arpLeft"), "script: the normal run keeps all steps and finds what is left behind");
            T.Check(normal.IndexOf("Invoke-Step 'install'", StringComparison.Ordinal) < normal.IndexOf("Invoke-Step 'detect-install'", StringComparison.Ordinal)
                && normal.IndexOf("'arp-after.json'", StringComparison.Ordinal) > normal.IndexOf("Invoke-Step 'detect-install'", StringComparison.Ordinal), "script: steps keep their order");

            SandboxReport left = SandboxResults.Read(Fx("left-behind"));
            List<UninstallChoice> c = SandboxFix.Choices(left, true);
            T.Equal(1, c.Count, "fix: one choice for the entry that stays");
            T.Equal("Example Archiver 26.06", c[0].Entry.DisplayName, "fix: the entry that stays");
            T.Equal("\"C:\\Program Files\\Example Archiver\\Uninstall.exe\" /S", c[0].Command, "fix: NSIS uninstall made silent");
            T.Check(c[0].Note != null && c[0].Note.Contains("NSIS"), "fix: says how");
            T.Check(SandboxFix.Needed(left, true), "fix: needed when an entry stays");
            T.Check(!SandboxFix.Needed(SandboxResults.Read(Fx("pass")), true), "fix: not needed after a clean pass");
            SandboxReport pass = SandboxResults.Read(Fx("pass"));
            T.Check(SandboxFix.Needed(pass, false), "fix: needed when the package has no uninstall command");
            c = SandboxFix.Choices(pass, false);
            T.Equal(1, c.Count, "fix: no uninstall command offers the new entries");
            T.Equal("msiexec /x {6F1C2A40-5B7D-4E19-9A3C-0D8E1F2B3C4D} /qn /norestart", c[0].Command, "fix: an MSI entry is removed by its product code");
            T.Equal(0, SandboxFix.Choices(pass, true).Count, "fix: nothing to offer when the uninstall is clean");
            T.Check(!SandboxFix.Needed(SandboxResults.Read(Fx("fail-install")), false), "fix: no fix when the install did not run");
            T.Check(!SandboxFix.Needed(null, false), "fix: no report, no fix");

            T.Equal("\"C:\\Program Files\\Example Notes\\unins000.exe\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART", SandboxFix.GuessForInstaller("Inno Setup", "setup.exe", "Example Notes"), "guess: Inno Setup");
            T.Equal("\"C:\\Program Files\\Example Notes\\Uninstall.exe\" /S", SandboxFix.GuessForInstaller("NSIS (Nullsoft)", "setup.exe", " Example Notes "), "guess: NSIS");
            T.Equal(null, SandboxFix.GuessForInstaller("Inno Setup", "setup.exe", ""), "guess: no product name, no guess");
            T.Equal("\"[INSTALLDIR]setup.exe\" /uninstall /quiet /norestart", SandboxFix.GuessForInstaller("WiX Burn bundle", "setup.exe", null), "guess: WiX Burn");
            T.Equal("\"[INSTALLDIR]setup.exe\" /x /exenoui /qn", SandboxFix.GuessForInstaller("Advanced Installer", "setup.exe", null), "guess: Advanced Installer");
            T.Equal(null, SandboxFix.GuessForInstaller("Unknown", "setup.exe", "Example Notes"), "guess: unknown type");
            T.Equal("a /S", SandboxFix.Chain(null, "a /S"), "chain: no current command");
            T.Equal("msiexec /x {1} /qn & b /S", SandboxFix.Chain("msiexec /x {1} /qn", "b /S"), "chain: current command first");
            T.Equal("msiexec /x {1} /qn & b /S", SandboxFix.Chain("msiexec /x {1} /qn & b /S", "b /S"), "chain: not added twice");
            T.Equal("msiexec /x {1} /qn", SandboxFix.Chain("msiexec /x {1} /qn", ""), "chain: nothing to add");
            string chained = SandboxScripts.PrepareCommand("msiexec /x {1} /qn & \"C:\\App\\Uninstall.exe\" /S", "uninstall-msi.log");
            T.Check(chained.StartsWith("msiexec /x {1} /qn /l*v ") && chained.EndsWith(" & \"C:\\App\\Uninstall.exe\" /S"), "chain: the msiexec log switch stays on the msiexec command");

            SandboxReport two = new SandboxReport();
            two.Valid = true;
            SandboxArpEntry rt = new SandboxArpEntry();
            rt.KeyPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Example Runtime";
            rt.DisplayName = "Example Runtime";
            rt.UninstallString = "\"C:\\Program Files\\Example Runtime\\unins000.exe\"";
            SandboxArpEntry app = new SandboxArpEntry();
            app.KeyPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Example App_is1";
            app.DisplayName = "Example App";
            app.DisplayVersion = "2.1";
            app.Publisher = "Example Software";
            app.UninstallString = "\"C:\\Program Files\\Example App\\unins000.exe\"";
            two.ArpNew.Add(rt);
            two.ArpNew.Add(app);
            c = SandboxFix.Choices(two, false);
            T.Equal(2, c.Count, "fix: both entries are offered");
            T.Equal("Example App 2.1", c[0].Label, "fix: the app comes before its runtime");
            T.Equal("\"C:\\Program Files\\Example App\\unins000.exe\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART", c[0].Command, "fix: Inno uninstall made silent");
            app.UninstallString = null;
            T.Equal(1, SandboxFix.Choices(two, false).Count, "fix: an entry without an uninstall string is left out");
        }

        static void ReadFailures()
        {
            SandboxVerdict v = SandboxResults.Read(Fx("fail-detect")).Verdict(null);
            T.Equal(SandboxOutcome.Failed, v.Outcome, "fail-detect: failed");
            T.Equal(1, v.Problems.Count, "fail-detect: one problem");
            T.Equal("Installed, but the detection rule did not find the app. Check the rule, or use one of the new uninstall entries below.", v.Problems[0], "fail-detect: the sentence");

            v = SandboxResults.Read(Fx("fail-install")).Verdict(null);
            T.Equal(SandboxOutcome.Failed, v.Outcome, "fail-install: failed");
            T.Check(v.Problems[0].Contains("exit code 1603") && v.Problems[0].Contains("Fatal error"), "fail-install: names the code and what it means");
            T.Equal(1, v.Problems.Count, "fail-install: no detection problem after a failed install");

            v = SandboxResults.Read(Fx("fail-uninstall")).Verdict(null);
            T.Equal(SandboxOutcome.Failed, v.Outcome, "fail-uninstall: failed");
            T.Equal(2, v.Problems.Count, "fail-uninstall: exit code and detection");
            T.Check(v.Problems[0].Contains("exit code 1605"), "fail-uninstall: the uninstall code");
            T.Check(v.Problems[1].Contains("still finds the app"), "fail-uninstall: the app is still detected");

            v = SandboxResults.Read(Fx("timeout")).Verdict(null);
            T.Equal(SandboxOutcome.Failed, v.Outcome, "timeout: failed");
            T.Check(v.Problems[0].Contains("did not finish in time"), "timeout: says so");

            v = SandboxResults.Read(Fx("no-uninstall")).Verdict(null);
            T.Equal(SandboxOutcome.Passed, v.Outcome, "no-uninstall: passes");
            T.Check(v.Notes.Count == 1 && v.Notes[0].Contains("uninstall was not tested"), "no-uninstall: notes it");

            SandboxReport left = SandboxResults.Read(Fx("left-behind"));
            T.Equal(2, left.ArpNew.Count, "left-behind: two new entries");
            T.Equal(1, left.ArpLeft.Count, "left-behind: one stays");
            T.Equal("Example Archiver 26.06", left.ArpLeft[0].DisplayName, "left-behind: the entry of the inner setup stays");
            v = left.Verdict(null);
            T.Equal(SandboxOutcome.PassedWithWarnings, v.Outcome, "left-behind: passed with warnings");
            T.Equal("Passed with warnings", v.Headline, "left-behind: headline");
            T.Equal(0, v.Problems.Count, "left-behind: no problem");
            T.Equal(1, v.Warnings.Count, "left-behind: one warning");
            T.Check(v.Warnings[0].Contains("Left behind after the uninstall") && v.Warnings[0].Contains("Example Archiver 26.06"), "left-behind: the warning names the entry");
            T.Check(v.IsPass, "left-behind: counts as a pass");
            T.Equal(0, SandboxResults.Read(Fx("pass")).Verdict(null).Warnings.Count, "pass: no warnings");
            left.Steps.Find(delegate (SandboxStep st) { return st.Name == "uninstall"; }).ExitCode = 1605;
            T.Equal(SandboxOutcome.Failed, left.Verdict(null).Outcome, "left-behind: a failed uninstall still fails");
            T.Equal("Looking for what the uninstall left behind", new SandboxLive { Step = "arp-after-uninstall" }.Text, "status: text for the third snapshot");

            v = SandboxResults.Read(Fx("script-error")).Verdict(null);
            T.Equal(SandboxOutcome.Failed, v.Outcome, "script-error: failed");
            T.Check(v.Problems[0].Contains("Copy failed"), "script-error: the error text is shown");
        }

        static void ReadEdges()
        {
            SandboxReport r = SandboxResults.Read(Fx("running"));
            T.Check(!r.Valid && !r.Done && r.Steps.Count == 0, "running: nothing yet");
            SandboxVerdict v = r.Verdict(null);
            T.Equal(SandboxOutcome.Incomplete, v.Outcome, "running: incomplete");
            SandboxLive live = SandboxResults.ReadStatus(Fx("running"));
            T.Equal("install", live.Step, "running: live step");
            T.Equal("Installing", live.Text, "running: live text");
            T.Check(!SandboxResults.IsDone(Fx("running")), "running: not done");

            r = SandboxResults.Read(Fx("broken"));
            T.Check(!r.Valid && r.Done && r.Error != null && r.Error.Contains("could not be read"), "broken: a damaged file is reported, not thrown");
            T.Equal(SandboxOutcome.Failed, r.Verdict(null).Outcome, "broken: failed");

            r = SandboxResults.Read(Fx("no-result"));
            T.Check(r.Done && !r.Valid && r.Error != null, "no-result: done without a result");
            T.Equal(SandboxOutcome.Failed, r.Verdict(null).Outcome, "no-result: failed");

            r = SandboxResults.Read(Wp4Fixtures.Dir("sandbox", "does-not-exist"));
            T.Check(!r.Valid && !r.Done, "missing folder: empty report");
            r = SandboxResults.Read(null);
            T.Check(!r.Valid, "null folder: empty report");
            T.Equal(null, SandboxResults.ReadStatus(Fx("broken")), "status: missing file gives null");

            r = SandboxResults.Read(Fx("unsafe-log"));
            T.Equal(2, r.Logs.Count, "logs: unsafe names are dropped");
            T.Equal("logs\\ok.log", r.Logs[0], "logs: normal log kept");
            T.Equal("logs\\sub\\a.log", r.Logs[1], "logs: sub folder kept");
        }

        static void VerdictWithCodes()
        {
            SandboxReport r = SandboxResults.Read(Fx("fail-install"));
            List<ReturnCode> codes = AppPackage.StandardReturnCodes();
            codes.Add(new ReturnCode(1603, ReturnCodeKind.Success));
            T.Check(!r.Verdict(codes).Problems.Exists(delegate (string s) { return s.Contains("exit code 1603"); }), "codes: a code the package treats as success is not a failure");
            codes = AppPackage.StandardReturnCodes();
            T.Equal(ReturnCodeKind.Failed, SandboxReport.KindOf(77, codes), "codes: unknown code fails");
            T.Equal(ReturnCodeKind.Retry, SandboxReport.KindOf(1618, codes), "codes: 1618 retries");
            T.Equal(ReturnCodeKind.SoftReboot, SandboxReport.KindOf(3010, null), "codes: null list uses the standard codes");
            r = SandboxResults.Read(Fx("pass"));
            List<ReturnCode> none = new List<ReturnCode>();
            T.Equal(SandboxOutcome.Failed, r.Verdict(none).Outcome, "codes: an empty list makes every code a failure");
            List<ReturnCode> retry = AppPackage.StandardReturnCodes();
            retry.Find(delegate (ReturnCode c) { return c.Code == 0; }).Kind = ReturnCodeKind.Retry;
            T.Equal(SandboxOutcome.Failed, r.Verdict(retry).Outcome, "codes: retry is not a pass");
        }

        static void Meanings()
        {
            List<ReturnCode> codes = AppPackage.StandardReturnCodes();
            T.Check(SandboxReport.Meaning(0, codes).StartsWith("success"), "meaning: 0");
            T.Check(SandboxReport.Meaning(3010, codes).Contains("restart"), "meaning: 3010");
            T.Check(SandboxReport.Meaning(1641, codes).Contains("restart"), "meaning: 1641");
            T.Check(SandboxReport.Meaning(1618, codes).Contains("retry") && SandboxReport.Meaning(1618, codes).Contains("Another installation"), "meaning: 1618");
            T.Check(SandboxReport.Meaning(1603, codes).Contains("Fatal error"), "meaning: 1603");
            T.Check(SandboxReport.Meaning(1619, codes).Contains("could not be opened"), "meaning: 1619");
            T.Check(SandboxReport.Meaning(1638, codes).Contains("Another version"), "meaning: 1638");
            T.Equal("failed", SandboxReport.Meaning(5, codes), "meaning: unknown code");
        }

        static void Watching()
        {
            string dir = Wp4Fixtures.Temp();
            try
            {
                string results = Path.Combine(dir, "Results");
                Wp4Fixtures.CopyTree(Fx("running"), results);
                SandboxWatch w = new SandboxWatch(results, 30);
                List<string> steps = new List<string>();
                SandboxReport final = null;
                w.Progress += delegate (SandboxLive l) { steps.Add(l.Step); };
                w.Finished += delegate (SandboxReport r) { final = r; };
                w.Poll();
                w.Poll();
                T.Equal(1, steps.Count, "watch: the same step is reported once");
                T.Equal("install", steps[0], "watch: first step");
                File.WriteAllText(Path.Combine(results, "status.json"), "{ \"step\": \"detect-install\", \"state\": \"running\" }");
                w.Poll();
                T.Equal(2, steps.Count, "watch: a new step is reported");
                T.Check(final == null && !w.IsFinished, "watch: not finished yet");
                Wp4Fixtures.CopyTree(Fx("pass"), results);
                w.Poll();
                T.Check(final != null && final.Valid && final.Done, "watch: finished when done.flag appears");
                T.Check(w.IsFinished, "watch: IsFinished");
                int before = steps.Count;
                w.Poll();
                T.Equal(before, steps.Count, "watch: nothing after the end");
                w.Dispose();

                string slow = Path.Combine(dir, "Slow");
                Wp4Fixtures.CopyTree(Fx("running"), slow);
                SandboxWatch w2 = new SandboxWatch(slow, 5);
                DateTime now = DateTime.UtcNow;
                w2.Clock = delegate { return now; };
                SandboxReport timedOut = null;
                w2.Finished += delegate (SandboxReport r) { timedOut = r; };
                w2.Poll();
                T.Check(timedOut == null, "watch: still waiting inside the limit");
                now = now.AddMinutes(14);
                w2.Poll();
                T.Check(timedOut == null, "watch: 14 minutes of 5 + 10 is still inside");
                now = now.AddMinutes(2);
                w2.Poll();
                T.Check(timedOut != null && !timedOut.Done && timedOut.Error != null && timedOut.Error.Contains("did not finish"), "watch: gives up after the timeout plus ten minutes");
                T.Equal(SandboxOutcome.Failed, timedOut.Verdict(null).Outcome, "watch: a run that timed out has failed");
                w2.Dispose();
            }
            finally { Wp4Fixtures.Delete(dir); }
            T.Equal(TimeSpan.FromMinutes(40), SandboxWatch.MaxWait(30), "watch: MaxWait");
            T.Equal(TimeSpan.FromMinutes(11), SandboxWatch.MaxWait(0), "watch: MaxWait has a minimum");
        }

        static void Defaults()
        {
            SandboxOptions o = new SandboxOptions();
            T.Check(o.MemoryMB == 4096 && o.Networking && o.AsSystem && o.Run32Bit && o.TimeoutMinutes == 30 && !o.CloseWhenDone && o.TestUninstall, "options: defaults");
            bool old = Settings.ReadOnly;
            Settings.ReadOnly = true;
            try
            {
                SandboxOptions s = SandboxOptions.FromSettings();
                T.Check(s.MemoryMB >= 2048 && s.TimeoutMinutes >= 1, "options: FromSettings gives valid values");
            }
            finally { Settings.ReadOnly = old; }
            T.Check(SandboxRunner.DefaultRoot().EndsWith(Path.Combine("PackVice", "Sandbox")), "options: the default run folder");
        }
    }
}
