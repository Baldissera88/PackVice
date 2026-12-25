namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Text;
    using System.Threading;

    // An environment that can say why it gave up.
    internal interface IEnvironmentFailure
    {
        string Failure(TestEnvRun run);
    }

    // A Hyper-V virtual machine on this PC: restored to a checkpoint, driven by host.ps1 over PowerShell Direct.
    public sealed class HyperVEnvironment : ITestEnvironment, IEnvironmentFailure
    {
        public readonly HyperVConfig Config;

        // Replaced in tests.
        public Func<HyperVConfig, HyperVFacts> ReadFacts = delegate (HyperVConfig c) { return HyperVReader.Read(c).Facts; };
        // Starts the program and gives a function that says whether it still runs.
        public Func<ProcessStartInfo, Func<bool>> Launch = StartProcess;
        public Action<int> Sleep = delegate (int ms) { Thread.Sleep(ms); };

        // Nobody is there to answer the question of Windows for administrator rights (command line, scheduled run).
        public bool Unattended;
        const string NeedsRights = "Hyper-V needs administrator rights, and an unattended run cannot ask for them. Join the Hyper-V Administrators group, or run PackVice as administrator.";

        HyperVFacts facts;

        public HyperVEnvironment(HyperVConfig config)
        {
            Config = config ?? new HyperVConfig();
        }

        public TestEnvKind Kind { get { return TestEnvKind.HyperV; } }
        public string Title { get { return Config.Title; } }

        public TestEnvStatus Check()
        {
            facts = ReadFacts(Config);
            HyperVStatus s = HyperVCheck.Evaluate(facts, Config);
            TestEnvStatus t = new TestEnvStatus();
            t.Ready = s == HyperVStatus.Ready;
            if (!t.Ready) t.Problem = HyperVCheck.Explain(s, HyperVReader.CurrentAccount(), out t.CopyText);
            else if (Unattended && !facts.Allowed)
            {
                t.Ready = false;
                HyperVCheck.Explain(HyperVStatus.NoAccess, HyperVReader.CurrentAccount(), out t.CopyText);
                t.Problem = NeedsRights;
            }
            return t;
        }

        public void Start(TestEnvRun run, IJob job)
        {
            if (Policy.IsOn(PolicyNames.DisableHyperV)) throw new InvalidOperationException("Hyper-V is turned off by your organization.");
            if (facts == null) facts = ReadFacts(Config);
            if (Unattended && !facts.Allowed) throw new InvalidOperationException(NeedsRights);
            HyperVScriptOptions o = new HyperVScriptOptions();
            o.Vm = Config.Vm;
            o.Checkpoint = Config.Checkpoint;
            o.User = Config.User;
            o.RunFolder = run.RunFolder;
            o.PackageFolder = run.PackageFolder;
            o.PasswordFile = HyperVPassword.FilePath;
            SandboxOptions so = run.State as SandboxOptions;
            if (so != null)
            {
                o.Networking = so.EffectiveNetworking;
                // Four steps with their time limit, the wait for the buttons and the start of the machine.
                o.MaxMinutes = so.TimeoutMinutes * 4 + 30 + (so.Uninstall == UninstallMode.Wait ? SandboxOptions.WaitMinutes * 4 : 0);
            }
            o.Revert = Config.RevertAfter;
            string script = Path.Combine(run.RunFolder, HyperVScripts.HostFile);
            // A byte order mark, so Windows PowerShell reads names that are not ASCII.
            SafeIo.WriteAtomic(script, HyperVScripts.Host(o), new UTF8Encoding(true));

            ProcessStartInfo psi = new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\"");
            psi.WindowStyle = ProcessWindowStyle.Hidden;
            if (facts.Allowed)
            {
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
            }
            else
            {
                psi.UseShellExecute = true;
                psi.Verb = "runas";
            }
            if (job != null) job.Log("Starting the test in " + Title + ".");
            run.State = Launch(psi);
        }

        static Func<bool> StartProcess(ProcessStartInfo psi)
        {
            Process p = Process.Start(psi);
            return delegate
            {
                try { return !p.HasExited; }
                // An elevated program may not be asked: the watch then ends on its time limit.
                catch (Exception) { return true; }
            };
        }

        public bool IsAlive(TestEnvRun run)
        {
            Func<bool> running = run == null ? null : run.State as Func<bool>;
            return running != null && running();
        }

        // An elevated script cannot be ended from here, so it is asked to stop with a file. It then turns the machine off
        // and reverts it. A script that is finishing by itself is only waited for.
        public void Stop(TestEnvRun run)
        {
            if (!IsAlive(run)) return;
            if (!SandboxResults.IsDone(run.ResultsFolder))
            {
                try { File.WriteAllText(Path.Combine(run.RunFolder, HyperVScripts.StopFile), "stop"); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            for (int i = 0; i < 90 && IsAlive(run); i++) Sleep(2000);
        }

        public void ShowWindow(TestEnvRun run)
        {
            ProcessStartInfo psi = new ProcessStartInfo("vmconnect.exe", "localhost \"" + (Config.Vm ?? "").Replace("\"", "") + "\"");
            psi.UseShellExecute = true;
            Process.Start(psi);
        }

        // The error that host.ps1 wrote, or null.
        public string Failure(TestEnvRun run)
        {
            try
            {
                string f = Path.Combine(Path.Combine(run.ResultsFolder, "_host"), "status.json");
                if (!File.Exists(f)) return null;
                Dictionary<string, object> d = Json.Parse(File.ReadAllText(f, Encoding.UTF8)) as Dictionary<string, object>;
                string error = Json.Text(Json.Get(d, "error"));
                return string.IsNullOrEmpty(error) ? null : error;
            }
            catch (Exception) { return null; }
        }
    }
}
