namespace PackVice
{
    using System;
    using System.Collections.Generic;

    public sealed class CliWatch : ICliCommand
    {
        public string Name { get { return "watch"; } }
        public string Usage { get { return "watch run [--app <id|name>] [--dry-run] | watch install-task [--at 03:00] | watch remove-task"; } }

        // Tests replace it.
        internal static Func<LibraryStore, WatchRunner> NewRunner = delegate (LibraryStore s) { return new WatchRunner(s); };

        public int Run(CliContext c)
        {
            string what = c.Positional.Count > 0 ? c.Positional[0].ToLowerInvariant() : "";
            if (what != "run" && what != "install-task" && what != "remove-task")
            {
                c.Err.WriteLine("Usage: PackVice " + Usage);
                return CliExit.Usage;
            }
            // Removing the task stays possible when the watch is turned off.
            if (what == "remove-task")
            {
                string removed = WatchTask.Remove();
                c.Out.WriteLine(removed ?? "The scheduled task is removed.");
                return removed == null ? CliExit.Ok : CliExit.Failed;
            }
            if (Policy.IsOn(PolicyNames.DisableUpdateWatch))
            {
                c.Err.WriteLine("The update watch is turned off by your organization.");
                return CliExit.Failed;
            }
            return what == "run" ? RunWatch(c) : InstallTask(c);
        }

        int InstallTask(CliContext c)
        {
            string text;
            if (!c.Options.TryGetValue("at", out text)) text = "03:00";
            TimeSpan at;
            if (!WatchTask.TryTime(text, out at))
            {
                c.Err.WriteLine("Give the time as --at HH:mm, such as --at 03:00.");
                return CliExit.Usage;
            }
            bool desktop = WatchTask.NeedsDesktop(LibraryHooks.StoreFactory().List(null));
            string problem = WatchTask.Install(WatchTask.ConsoleProgram(AppInfo.Location), at, desktop);
            if (problem != null)
            {
                c.Err.WriteLine(problem);
                return CliExit.Failed;
            }
            c.Data["at"] = at.ToString().Substring(0, 5);
            c.Data["onlyWhenSignedIn"] = desktop;
            c.Out.WriteLine("The task \"" + WatchTask.Name + "\" runs every day at " + at.ToString().Substring(0, 5) + (desktop
                ? ", only while you are signed in (Windows Sandbox needs your desktop)."
                : ", also when you are not signed in."));
            return CliExit.Ok;
        }

        int RunWatch(CliContext c)
        {
            WatchRunOptions o = new WatchRunOptions();
            string app;
            if (c.Options.TryGetValue("app", out app)) o.App = app;
            o.DryRun = c.Options.ContainsKey("dry-run");

            List<WatchAppResult> results;
            try { results = NewRunner(LibraryHooks.StoreFactory()).Run(o, c.Job); }
            catch (LibraryException ex)
            {
                c.Err.WriteLine(ex.Message);
                return CliExit.Failed;
            }

            List<object> list = new List<object>();
            int code = CliExit.Ok;
            foreach (WatchAppResult r in results)
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d["id"] = r.Id;
                d["app"] = r.Name;
                d["inLibrary"] = r.InLibrary;
                d["newest"] = r.Newest;
                d["source"] = r.Source;
                d["stage"] = r.Stage;
                d["next"] = r.Next;
                d["done"] = r.Done;
                d["error"] = r.Error;
                list.Add(d);
                if (code == CliExit.Ok) code = r.Code;
                c.Out.WriteLine(r.Name + ": " + (r.InLibrary ?? "no version") + " in the library, newest " + (r.Newest ?? "not known") + ". " + WatchPlanner.Label(r.Stage) + ". " + r.Next
                    + (r.Error != null && (r.Next ?? "").IndexOf(r.Error, StringComparison.Ordinal) < 0 ? " (" + r.Error + ")" : ""));
            }
            c.Data["dryRun"] = o.DryRun;
            c.Data["apps"] = list;
            string warning = WatchTask.DesktopWarning(LibraryHooks.StoreFactory().List(null));
            if (warning != null)
            {
                c.Data["warning"] = warning;
                c.Out.WriteLine(warning);
            }
            if (results.Count == 0) c.Out.WriteLine("No app in the library is watched.");
            return code;
        }
    }
}
