namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Security;
    using System.Text;

    // The scheduled task that runs "PackVice.com watch run --json" every day.
    public static class WatchTask
    {
        public const string Name = "PackVice update watch";
        public const string Arguments = "watch run --json";

        // Runs schtasks. ownWindow: it asks for a password, so it needs a console of its own. Tests replace it.
        public static Func<string, bool, RunResult> Schtasks = RunSchtasks;

        // Windows Sandbox shows a window, so its tests only run while the user is signed in. Hyper-V tests can run without.
        public static bool NeedsDesktop(IEnumerable<LibraryApp> apps)
        {
            bool any = false;
            foreach (LibraryApp a in apps)
            {
                WatchConfig c = WatchConfig.Read(a);
                if (c == null) continue;
                any = true;
                if (c.Environment != "hyperv") return true;
            }
            return !any;
        }

        // A task that runs with a password has no desktop, so tests in Windows Sandbox cannot run in it. The logon type is
        // chosen when the task is installed; this says when an app has changed since. null: nothing to say.
        public static string DesktopWarning(IEnumerable<LibraryApp> apps)
        {
            List<string> names = new List<string>();
            foreach (LibraryApp a in apps)
            {
                WatchConfig c = WatchConfig.Read(a);
                if (c != null && c.Environment != "hyperv") names.Add(a.Name);
            }
            if (names.Count == 0) return null;
            RunResult r = Schtasks("/Query /TN \"" + Name + "\" /XML", false);
            if (!r.Started || r.ExitCode != 0 || (r.Output ?? "").IndexOf("<LogonType>Password</LogonType>", StringComparison.OrdinalIgnoreCase) < 0) return null;
            return "The scheduled task also runs when you are not signed in, but " + string.Join(", ", names.ToArray())
                + (names.Count == 1 ? " is" : " are") + " tested in Windows Sandbox, which needs your desktop. Install the task again (Schedule).";
        }

        public static bool TryTime(string text, out TimeSpan at)
        {
            DateTime t;
            bool ok = DateTime.TryParseExact((text ?? "").Trim(), new string[] { "H:mm", "HH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out t);
            at = ok ? t.TimeOfDay : TimeSpan.Zero;
            return ok;
        }

        public static string Xml(string program, string user, TimeSpan at, bool needsDesktop, DateTime today)
        {
            StringBuilder b = new StringBuilder();
            b.Append("<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n");
            b.Append("<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n");
            b.Append("  <RegistrationInfo>\r\n    <Description>Checks for new versions of the apps PackVice watches.</Description>\r\n  </RegistrationInfo>\r\n");
            b.Append("  <Triggers>\r\n    <CalendarTrigger>\r\n      <StartBoundary>")
                .Append(today.Date.Add(at).ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture))
                .Append("</StartBoundary>\r\n      <Enabled>true</Enabled>\r\n      <ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>\r\n    </CalendarTrigger>\r\n  </Triggers>\r\n");
            b.Append("  <Principals>\r\n    <Principal id=\"Author\">\r\n      <UserId>").Append(SecurityElement.Escape(user)).Append("</UserId>\r\n");
            b.Append("      <LogonType>").Append(needsDesktop ? "InteractiveToken" : "Password").Append("</LogonType>\r\n");
            b.Append("      <RunLevel>LeastPrivilege</RunLevel>\r\n    </Principal>\r\n  </Principals>\r\n");
            b.Append("  <Settings>\r\n    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n");
            b.Append("    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n");
            b.Append("    <StartWhenAvailable>true</StartWhenAvailable>\r\n    <RunOnlyIfNetworkAvailable>true</RunOnlyIfNetworkAvailable>\r\n");
            b.Append("    <Enabled>true</Enabled>\r\n    <ExecutionTimeLimit>PT8H</ExecutionTimeLimit>\r\n  </Settings>\r\n");
            b.Append("  <Actions Context=\"Author\">\r\n    <Exec>\r\n      <Command>").Append(SecurityElement.Escape(program)).Append("</Command>\r\n");
            b.Append("      <Arguments>").Append(Arguments).Append("</Arguments>\r\n    </Exec>\r\n  </Actions>\r\n</Task>\r\n");
            return b.ToString();
        }

        public static string CurrentUser
        {
            get { return Environment.UserDomainName + "\\" + Environment.UserName; }
        }

        // PackVice.com next to the running program, or null.
        public static string ConsoleProgram(string location)
        {
            if (string.IsNullOrEmpty(location)) return null;
            string com = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(location)), "PackVice.com");
            return File.Exists(com) ? com : null;
        }

        // Creates or replaces the task. Returns null, or what went wrong.
        public static string Install(string program, TimeSpan at, bool needsDesktop)
        {
            if (Policy.IsOn(PolicyNames.DisableUpdateWatch)) return "The update watch is turned off by your organization.";
            if (program == null) return "PackVice.com was not found next to PackVice.exe. It runs the watch.";
            string user = CurrentUser;
            string file = Path.Combine(Path.GetTempPath(), "PackVice-task-" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                File.WriteAllText(file, Xml(program, user, at, needsDesktop, DateTime.Today), Encoding.Unicode);
                string args = "/Create /TN \"" + Name + "\" /XML \"" + file + "\" /F";
                // The password goes straight to Windows; PackVice never sees it.
                if (!needsDesktop) args += " /RU \"" + user + "\" /RP *";
                RunResult r = Schtasks(args, !needsDesktop);
                return r.Started && !r.TimedOut && r.ExitCode == 0 ? null : "The task could not be created. " + Said(r);
            }
            finally
            {
                try { File.Delete(file); }
                catch (Exception) { }
            }
        }

        public static string Remove()
        {
            RunResult r = Schtasks("/Delete /TN \"" + Name + "\" /F", false);
            return r.Started && r.ExitCode == 0 ? null : "The task could not be removed. " + Said(r);
        }

        public static bool Exists()
        {
            RunResult r = Schtasks("/Query /TN \"" + Name + "\"", false);
            return r.Started && r.ExitCode == 0;
        }

        static string Said(RunResult r)
        {
            string t = ((r.Error ?? "") + " " + (r.Started ? "" : r.StartError)).Trim();
            return t.Length > 0 ? t : "schtasks ended with code " + r.ExitCode.ToString(CultureInfo.InvariantCulture) + ".";
        }

        static RunResult RunSchtasks(string arguments, bool ownWindow)
        {
            string exe = Path.Combine(Environment.SystemDirectory, "schtasks.exe");
            if (!ownWindow) return ProcessRunner.Run(exe, arguments, 60000);
            RunResult result = new RunResult();
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, arguments);
                // In a console run the question shows in that console; from the window schtasks gets one of its own.
                psi.UseShellExecute = !Cli.Running;
                using (Process p = Process.Start(psi))
                {
                    result.Started = true;
                    if (!p.WaitForExit(5 * 60000)) { result.TimedOut = true; ProcessRunner.KillTree(p); }
                    else result.ExitCode = p.ExitCode;
                }
            }
            catch (Exception ex) { result.StartError = ex.Message; }
            return result;
        }
    }
}
