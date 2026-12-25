namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    // PackVice test: install, detect and uninstall a package in a test machine and say how it went.
    public sealed class CliTest : ICliCommand
    {
        public string Name { get { return "test"; } }

        public string Usage
        {
            get { return "test --app <id|name> [--version <v>] | --source <folder> --setup <file> [--install <cmd>] [--uninstall <cmd>]  [--env sandbox|hyperv]"; }
        }

        public int Run(CliContext c)
        {
            AppPackage p;
            string problem;
            if (!TryPackage(c, out p, out problem))
            {
                c.Err.WriteLine(problem);
                return CliExit.Usage;
            }

            string key;
            if (!c.Options.TryGetValue("env", out key)) key = Settings.Get(PrefKeys.TestEnvironment, TestEnvironments.Sandbox);
            key = (key ?? "").ToLowerInvariant();
            if (key != TestEnvironments.Sandbox && key != TestEnvironments.HyperV)
            {
                c.Err.WriteLine("--env is sandbox or hyperv.");
                return CliExit.Usage;
            }
            ITestEnvironment env = TestEnvironments.Create(key);
            if (env == null)
            {
                c.Err.WriteLine("That test environment is not available.");
                return CliExit.NoEnvironment;
            }

            SandboxOptions o = SandboxOptions.FromSettings();
            o.Package = p;
            o.Uninstall = UninstallMode.Right;
            o.AsSystem = p.Context == InstallContext.System;
            // Nobody may be there to answer a question of Windows.
            HyperVEnvironment vm = env as HyperVEnvironment;
            if (vm != null) vm.Unattended = true;
            SandboxReport report;
            try { report = TestRunner.RunToEnd(env, o, c.Job); }
            catch (TestEnvironmentException ex)
            {
                c.Err.WriteLine(ex.Message);
                return CliExit.NoEnvironment;
            }

            SandboxVerdict v = report.Verdict(p.ReturnCodes);
            c.Out.WriteLine("Test in " + env.Title + ": " + v.Headline.ToLowerInvariant() + ".");
            foreach (string line in v.Problems) c.Out.WriteLine(line);
            foreach (string line in v.Warnings) c.Out.WriteLine(line);
            c.Out.WriteLine("Results: " + report.Folder);
            c.Data["outcome"] = TestRecord.OutcomeText(v.Outcome);
            c.Data["environment"] = TestEnvironments.Key(env.Kind);
            c.Data["results"] = report.Folder;
            c.Data["problems"] = v.Problems;
            c.Data["warnings"] = v.Warnings;
            return v.IsPass ? CliExit.Ok : CliExit.Failed;
        }

        // The package from the library (--app) or from a folder (--source). internal for tests.
        internal static bool TryPackage(CliContext c, out AppPackage p, out string problem)
        {
            p = null;
            problem = null;
            if (Cli.MissingValue(c, "version"))
            {
                problem = "Give the version after --version.";
                return false;
            }
            string app = Option(c, "app"), source = Option(c, "source");
            if ((app == null) == (source == null))
            {
                problem = "Give --app <id|name>, or --source <folder> with --setup <file>.";
                return false;
            }
            if (app != null)
            {
                LibraryStore store = LibraryHooks.StoreFactory();
                LibraryApp found = null;
                List<LibraryApp> named = store.List(null).FindAll(delegate (LibraryApp a)
                {
                    return string.Equals(a.Id, app, StringComparison.OrdinalIgnoreCase) || string.Equals(a.Name, app, StringComparison.OrdinalIgnoreCase);
                });
                if (named.Count == 1) found = named[0];
                if (found == null)
                {
                    problem = named.Count == 0 ? "No app in the library is called " + app + "." : "More than one app is called " + app + ". Give its id.";
                    return false;
                }
                string version = Option(c, "version");
                LibraryVersion v = version == null ? found.Latest : found.Find(version);
                if (v == null)
                {
                    problem = version == null ? "The app has no version." : "The app has no version " + version + ".";
                    return false;
                }
                p = store.ToPackage(found, v);
                TestRecorder.PreferBuild(p);
            }
            else
            {
                string setup = Option(c, "setup");
                if (setup == null) { problem = "Give the setup file with --setup."; return false; }
                string full = Path.GetFullPath(source);
                string file = Path.Combine(full, setup);
                if (!File.Exists(file)) { problem = "The setup file was not found in the source folder."; return false; }
                // Commands and a detection rule from the setup file, where PackVice can read them.
                if (Services.GuessPackage != null)
                {
                    try { p = Services.GuessPackage(file); }
                    catch (Exception) { p = null; }
                }
                if (p == null) p = new AppPackage();
                p.SourceFolder = full;
                p.SetupFile = setup;
            }
            if (Option(c, "install") != null) p.InstallCommand = Option(c, "install");
            if (Option(c, "uninstall") != null) p.UninstallCommand = Option(c, "uninstall");
            if (string.IsNullOrEmpty(p.InstallCommand)) { problem = "Give the install command with --install."; return false; }
            return true;
        }

        static string Option(CliContext c, string key)
        {
            string v;
            return c.Options.TryGetValue(key, out v) && !string.IsNullOrEmpty(v) ? v : null;
        }
    }
}
