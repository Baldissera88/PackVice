namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;

    // Test in Sandbox: the uninstall that waits for a button, and the one that is not made.
    public static class SandboxWaitTests
    {
        const string Code = "{6F1C2A40-5B7D-4E19-9A3C-0D8E1F2B3C4D}";

        public static void Run()
        {
            Modes();
            ConfigAndScripts();
            RequestRules();
            RequestFiles();
            WaitResults();
            NoUninstallResults();
            Closing();
            LiveText();
        }

        static string Fx(string name)
        {
            return Wp4Fixtures.Dir("sandbox", name);
        }

        static SandboxOptions Options(UninstallMode mode)
        {
            AppPackage p = new AppPackage();
            p.Name = "Example Notes";
            p.SourceFolder = @"C:\Packages\Example Notes";
            p.InstallCommand = "msiexec /i \"ExampleNotes.msi\" /qn /norestart";
            p.UninstallCommand = "msiexec /x " + Code + " /qn /norestart";
            p.Detection.Add(AppRule.MsiCode(Code));
            SandboxOptions o = new SandboxOptions();
            o.Package = p;
            o.Uninstall = mode;
            return o;
        }

        static Dictionary<string, object> Config(SandboxOptions o)
        {
            return Json.Parse(SandboxScripts.Config(o)) as Dictionary<string, object>;
        }

        static void Modes()
        {
            T.Equal(UninstallMode.Right, new SandboxOptions().Uninstall, "mode: the default is to uninstall right after the install");
            T.Equal("wait", UninstallModes.Key(UninstallMode.Wait), "mode: key wait");
            T.Equal(UninstallMode.None, UninstallModes.Parse("none"), "mode: parse none");
            T.Equal(UninstallMode.Wait, UninstallModes.Parse("WAIT"), "mode: parse is not case sensitive");
            T.Equal(UninstallMode.Right, UninstallModes.Parse("nonsense"), "mode: an unknown word is the default");
            T.Equal(UninstallMode.Right, UninstallModes.Parse(null), "mode: no word is the default");
            T.Check(UninstallModes.Label(UninstallMode.Wait).Contains("button") && UninstallModes.Label(UninstallMode.None) == "Do not uninstall", "mode: labels");
            SandboxOptions o = new SandboxOptions();
            o.TestUninstall = false;
            T.Equal(UninstallMode.None, o.Uninstall, "mode: TestUninstall false is none");
            o.TestUninstall = true;
            T.Equal(UninstallMode.Right, o.Uninstall, "mode: TestUninstall true is right");
            o.Uninstall = UninstallMode.Wait;
            o.TestUninstall = true;
            T.Equal(UninstallMode.Wait, o.Uninstall, "mode: TestUninstall true keeps wait");
            o.Discover = true;
            T.Equal(UninstallMode.None, o.EffectiveUninstall, "mode: a discover run never uninstalls");
            bool old = Settings.ReadOnly;
            Settings.ReadOnly = false;
            string before = Settings.Get(PrefKeys.SandboxUninstallMode);
            try
            {
                Settings.Set(PrefKeys.SandboxUninstallMode, "wait");
                T.Equal(UninstallMode.Wait, SandboxOptions.FromSettings().Uninstall, "mode: the default comes from Settings");
            }
            finally
            {
                Settings.Set(PrefKeys.SandboxUninstallMode, before);
                Settings.ReadOnly = old;
            }
        }

        static void ConfigAndScripts()
        {
            Dictionary<string, object> d = Config(Options(UninstallMode.Wait));
            T.Equal("wait", Json.Text(d["uninstallMode"]), "config: mode wait");
            T.Equal(120L, Json.Long(d["waitMinutes"]), "config: wait limit");
            T.Equal("true", Json.Text(d["testUninstall"]), "config: wait tests the uninstall");
            d = Config(Options(UninstallMode.None));
            T.Equal("none", Json.Text(d["uninstallMode"]), "config: mode none");
            T.Equal("false", Json.Text(d["testUninstall"]), "config: none does not test the uninstall");
            d = Config(Options(UninstallMode.Right));
            T.Equal("right", Json.Text(d["uninstallMode"]), "config: mode right");
            SandboxOptions disc = Options(UninstallMode.Wait);
            disc.Discover = true;
            T.Equal("none", Json.Text(Config(disc)["uninstallMode"]), "config: discover is none");
            SandboxOptions noCommand = Options(UninstallMode.Wait);
            noCommand.Package.UninstallCommand = null;
            T.Equal("true", Json.Text(Config(noCommand)["testUninstall"]), "config: wait does not need a command in the package");

            string run = SandboxScripts.Run(Options(UninstallMode.Wait));
            T.Check(run.Contains("'install'") && run.Contains("'detect-install'") && run.Contains("arp-after.json"), "wait script: install, detection and the apps after it");
            int arpAfter = run.IndexOf("arp-after.json", StringComparison.Ordinal);
            int waiting = run.IndexOf("Write-Status 'waiting-uninstall' 'waiting'", StringComparison.Ordinal);
            int tail = run.IndexOf("Write-Status 'logs'", StringComparison.Ordinal);
            T.Check(arpAfter > 0 && waiting > arpAfter && tail > waiting, "wait script: waits after the apps are read and before the logs");
            T.Check(run.Contains("Start-Sleep -Seconds 2") && run.Contains("uninstall-request.json") && run.Contains("finish-request.json"), "wait script: polls for the two request files every 2 s");
            T.Check(run.Contains("Invoke-Step 'uninstall' $attempt") && run.Contains("Invoke-Step 'detect-uninstall' $attempt"), "wait script: runs the uninstall step and the detection for an attempt");
            T.Check(run.Contains("'arp-after-uninstall-' + $attempt + '.json'"), "wait script: arp-after-uninstall-n.json");
            T.Check(run.Contains("Save-Json (Join-Path $localTools ('request-' + $attempt + '.json'))"), "wait script: the command goes to a local file for the step");
            T.Check(run.Contains("Remove-Item -LiteralPath $requestFile"), "wait script: a request is taken away when it is read");
            T.Check(run.Contains("$request.id") && run.Contains("$lastId = $request.id"), "wait script: the id is remembered");
            T.Check(run.Contains("function Read-Request") && run.Contains("-gt 8192") && run.Contains("-le $LastId") && run.Contains("-gt 4000") && run.Contains("-isnot [int]"), "wait script: requests are checked for size, id and command");
            T.Check(run.Contains("[\\x00-\\x08\\x0A-\\x1F]"), "wait script: control characters are refused");
            T.Check(run.Contains("AddMinutes($waitLimit)") && run.Contains("$config.waitMinutes"), "wait script: the wait has a limit");
            T.Check(run.Contains("function Save-Steps") && Regex.Matches(run, @"\bSave-Steps\b").Count >= 4, "wait script: steps.json is saved after the install and after every attempt");
            T.Check(run.Contains("mode = [string]$config.uninstallMode"), "wait script: steps.json says the mode");
            T.Check(run.Contains("-Attempt ' + $Attempt") && run.Contains("PackVice-' + $Name + $suffix"), "wait script: every attempt has its own task");
            T.Check(run.Contains("shutdown.exe /s") && run.Contains("$config.closeWhenDone"), "wait script: the sandbox is closed at the end only when asked");
            T.Check(run.Contains("logs\\requests.log"), "wait script: refused requests are logged");
            T.Check(!run.Contains("Invoke-Step 'uninstall'" + Environment.NewLine + "    $null") , "wait script: no uninstall straight after the install");

            string right = SandboxScripts.Run(Options(UninstallMode.Right));
            T.Check(!right.Contains("uninstall-request.json") && !right.Contains("waiting-uninstall"), "right script: no waiting");
            string none = SandboxScripts.Run(Options(UninstallMode.None));
            T.Check(!none.Contains("uninstall-request.json") && !none.Contains("waiting-uninstall") && !none.Contains("Invoke-Step 'uninstall'"), "none script: no waiting and no uninstall");
            T.Check(none.Contains("Invoke-Step 'install'") && none.Contains("Invoke-Step 'detect-install'") && none.Contains("arp-after.json"), "none script: install, detection and the apps after it");
            T.Check(none.Contains("done.flag") && none.Contains("shutdown.exe /s"), "none script: ends, closing only when asked");

            string step = SandboxScripts.Step(Options(UninstallMode.Wait));
            T.Check(step.Contains("[int]$Attempt = 0") && step.Contains("request-' + $Attempt + '.json'"), "step script: an attempt reads its command from the request");
            T.Check(step.Contains("($Step + $suffix + '.json')") && step.Contains("logs\\step-' + $Step + $suffix + '.log'"), "step script: result and log files carry the attempt");
            T.Check(step.Contains("SysWOW64\\cmd.exe"), "step script: an attempt runs the command like the first one");
            foreach (string s in new string[] { run, right, none, step })
            {
                bool ascii = true;
                foreach (char c in s) if (c > 127) ascii = false;
                T.Check(ascii, "wait script: ASCII only");
                T.Check(s.Contains("\r\n") && !Regex.IsMatch(s, "[^\r]\n"), "wait script: Windows line endings");
                T.Check(!Regex.IsMatch(s, "[=\\-#*~_]{4,}") && !s.Contains("Write-Host"), "wait script: plain");
            }
        }

        static void RequestRules()
        {
            SandboxRequest r;
            string err;
            string ok = "{\"id\": 3, \"command\": \"msiexec /x " + Code + " /qn\"}";
            T.Check(SandboxRequests.Parse(ok, SandboxRequestKind.Uninstall, 2, out r, out err) && r.Id == 3 && r.Command.StartsWith("msiexec /x"), "request: a good uninstall request");
            T.Check(!SandboxRequests.Parse(ok, SandboxRequestKind.Uninstall, 3, out r, out err) && r == null && err.Contains("higher"), "request: the same id again is refused");
            T.Check(!SandboxRequests.Parse(ok, SandboxRequestKind.Uninstall, 9, out r, out err), "request: a lower id is refused");
            T.Check(!SandboxRequests.Parse("not json", SandboxRequestKind.Uninstall, 0, out r, out err) && err.Contains("JSON"), "request: text that is not JSON");
            T.Check(!SandboxRequests.Parse("[1,2]", SandboxRequestKind.Uninstall, 0, out r, out err), "request: an array is not a request");
            T.Check(!SandboxRequests.Parse("{\"id\": \"7\", \"command\": \"x\"}", SandboxRequestKind.Uninstall, 0, out r, out err), "request: the id is a number, not text");
            T.Check(!SandboxRequests.Parse("{\"command\": \"x\"}", SandboxRequestKind.Uninstall, 0, out r, out err), "request: no id");
            T.Check(!SandboxRequests.Parse("{\"id\": 1}", SandboxRequestKind.Uninstall, 0, out r, out err) && err.Contains("command"), "request: no command");
            T.Check(!SandboxRequests.Parse("{\"id\": 1, \"command\": \"   \"}", SandboxRequestKind.Uninstall, 0, out r, out err), "request: an empty command");
            T.Check(!SandboxRequests.Parse("{\"id\": 1, \"command\": \"a\\nb\"}", SandboxRequestKind.Uninstall, 0, out r, out err) && err.Contains("one line"), "request: a command of two lines");
            T.Check(SandboxRequests.Parse("{\"id\": 1, \"command\": \"a\\tb\"}", SandboxRequestKind.Uninstall, 0, out r, out err), "request: a tab is allowed");
            T.Check(!SandboxRequests.Parse("{\"id\": 1, \"command\": \"" + new string('a', SandboxRequests.MaxCommand + 1) + "\"}", SandboxRequestKind.Uninstall, 0, out r, out err) && err.Contains("long"), "request: a command that is too long");
            T.Check(SandboxRequests.Parse("{\"id\": 1, \"command\": \"" + new string('a', SandboxRequests.MaxCommand) + "\"}", SandboxRequestKind.Uninstall, 0, out r, out err), "request: a command of the largest size");
            string big = "{\"id\": 1, \"command\": \"x\", \"pad\": \"" + new string('p', SandboxRequests.MaxBytes) + "\"}";
            T.Check(!SandboxRequests.Parse(big, SandboxRequestKind.Uninstall, 0, out r, out err) && err.Contains("large"), "request: a file over the size limit");
            T.Check(!SandboxRequests.Parse(null, SandboxRequestKind.Uninstall, 0, out r, out err), "request: no text");
            T.Check(SandboxRequests.Parse("{\"id\": 4}", SandboxRequestKind.Finish, 0, out r, out err) && r.Kind == SandboxRequestKind.Finish, "request: a finish request");
            T.Check(SandboxRequests.Parse("{}", SandboxRequestKind.Finish, 100, out r, out err), "request: a finish request needs no id");
            T.Check(!SandboxRequests.Parse("garbage", SandboxRequestKind.Finish, 0, out r, out err), "request: a finish request must be JSON");
            T.Check(SandboxRequests.CheckCommand("x") == null && SandboxRequests.CheckCommand(null) != null && SandboxRequests.CheckCommand("") != null, "request: CheckCommand");
        }

        static void RequestFiles()
        {
            string dir = Wp4Fixtures.Temp();
            try
            {
                string command = "\"C:\\Program Files\\Example Notes\\Uninstall.exe\" /S & echo \"ü\"";
                SandboxRequests.WriteUninstall(dir, 5, command);
                string path = Path.Combine(dir, SandboxRequests.UninstallFile);
                T.Check(File.Exists(path), "write: the request file is there");
                T.Equal(1, Directory.GetFiles(dir).Length, "write: no temporary file is left");
                byte[] bytes = File.ReadAllBytes(path);
                T.Check(bytes.Length > 3 && !(bytes[0] == 0xEF && bytes[1] == 0xBB), "write: no byte order mark");
                SandboxRequest r;
                string err;
                T.Check(SandboxRequests.Parse(File.ReadAllText(path, Encoding.UTF8), SandboxRequestKind.Uninstall, 4, out r, out err) && r.Id == 5 && r.Command == command, "write: the file reads back with the same command");
                SandboxRequests.WriteUninstall(dir, 6, "second");
                T.Equal(1, Directory.GetFiles(dir).Length, "write: a new request replaces the old file");
                bool threw = false;
                try { SandboxRequests.WriteUninstall(dir, 7, "a\r\nb"); } catch (InvalidOperationException) { threw = true; }
                T.Check(threw, "write: a command of two lines is not written");
                threw = false;
                try { SandboxRequests.WriteUninstall(dir, 0, "a"); } catch (ArgumentOutOfRangeException) { threw = true; }
                T.Check(threw, "write: the id starts at 1");
                SandboxRequests.WriteFinish(dir, 8);
                T.Check(File.Exists(Path.Combine(dir, SandboxRequests.FinishFile)), "write: the finish file is there");
                T.Check(SandboxRequests.Parse(File.ReadAllText(Path.Combine(dir, SandboxRequests.FinishFile)), SandboxRequestKind.Finish, 0, out r, out err), "write: the finish file reads back");
                foreach (string f in Directory.GetFiles(dir)) T.Check(!f.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase), "write: no .tmp file stays");
            }
            finally { Wp4Fixtures.Delete(dir); }
        }

        static void WaitResults()
        {
            SandboxReport r = SandboxResults.Read(Fx("wait"));
            T.Check(r.Valid && r.Done && r.WaitMode && r.Mode == "wait", "wait fixture: valid, done, mode wait");
            T.Equal(6, r.Steps.Count, "wait fixture: install, detection and two attempts");
            List<SandboxStep> un = r.Uninstalls();
            T.Equal(2, un.Count, "wait fixture: two uninstall attempts");
            T.Check(un[0].Attempt == 1 && un[1].Attempt == 2, "wait fixture: attempt numbers");
            T.Equal(2, r.Step("uninstall").Attempt, "wait fixture: Step gives the last attempt");
            T.Equal(2, r.Step("detect-uninstall").Attempt, "wait fixture: the detection of the last attempt");
            T.Check(r.StepFor("detect-uninstall", 1).Detected == true && r.StepFor("detect-uninstall", 2).Detected == false, "wait fixture: detection of each attempt");
            T.Equal(0, r.Step("install").Attempt, "wait fixture: the install is no attempt");
            SandboxVerdict v = r.Verdict(null);
            T.Equal(SandboxOutcome.Passed, v.Outcome, "wait verdict: the last attempt counts, so it passed");
            T.Equal(0, v.Problems.Count, "wait verdict: no problem from the earlier attempt");
            bool earlier = false;
            foreach (string n in v.Notes) if (n.StartsWith("Earlier attempt 1: exit code 1603") && n.Contains("still detected")) earlier = true;
            T.Check(earlier, "wait verdict: the earlier attempt is listed");
            T.Equal(1, v.Notes.Count, "wait verdict: one note");

            SandboxReport a = SandboxResults.Read(Fx("wait-attempt"));
            T.Check(a.Valid && !a.Done && a.WaitMode, "attempt fixture: valid, not done");
            T.Equal(1, a.ArpLeft.Count, "attempt fixture: one entry left behind");
            SandboxVerdict av = a.Verdict(null);
            T.Equal(SandboxOutcome.PassedWithWarnings, av.Outcome, "attempt verdict: left behind is a warning");
            SandboxLive live = SandboxResults.ReadStatus(Fx("wait-attempt"));
            T.Check(live != null && live.IsWaiting && live.Attempt == 1 && live.State == "waiting", "attempt status: waiting after attempt 1");
            T.Check(live.Text.Contains("waits for you"), "attempt status: text");

            SandboxReport none = SandboxResults.Read(Fx("wait-no-attempt"));
            SandboxVerdict nv = none.Verdict(null);
            T.Equal(SandboxOutcome.Passed, nv.Outcome, "wait without an attempt: passed");
            T.Equal(0, nv.Warnings.Count, "wait without an attempt: no warning");
            T.Check(nv.Notes.Count == 1 && nv.Notes[0].Contains("finished without uninstalling"), "wait without an attempt: the note says the uninstall was not tested");

            // an old result has no mode and no attempts
            SandboxReport old = SandboxResults.Read(Fx("pass"));
            T.Check(old.Mode == "right" && !old.WaitMode && old.Uninstalls().Count == 1 && old.Step("uninstall").Attempt == 0, "old result: mode right, one uninstall without an attempt");
            T.Equal(SandboxOutcome.Passed, old.Verdict(null).Outcome, "old result: still passes");
            SandboxReport u = SandboxResults.Read(Fx("no-uninstall"));
            T.Check(u.Verdict(null).Notes.Count == 1 && u.Verdict(null).Notes[0] == "The uninstall was not tested.", "old result: right mode without an uninstall says so as before");

            // a failed last attempt fails the report even when the first one was fine
            SandboxReport f = SandboxResults.Read(Fx("wait"));
            f.Steps[4].ExitCode = 1;
            T.Equal(SandboxOutcome.Failed, f.Verdict(null).Outcome, "wait verdict: a failed last attempt fails the test");
        }

        static void NoUninstallResults()
        {
            SandboxReport r = SandboxResults.Read(Fx("mode-none"));
            T.Check(r.Valid && r.Done && r.Mode == "none" && !r.WaitMode, "none fixture: mode none");
            T.Equal(0, r.Uninstalls().Count, "none fixture: no uninstall");
            SandboxVerdict v = r.Verdict(null);
            T.Equal(SandboxOutcome.Passed, v.Outcome, "none verdict: passed");
            T.Equal(0, v.Warnings.Count, "none verdict: not a warning");
            T.Equal(0, v.Problems.Count, "none verdict: not a problem");
            T.Check(v.Notes.Count == 1 && v.Notes[0].Contains("chose not to uninstall"), "none verdict: a neutral note");
            T.Equal("Passed", v.Headline, "none verdict: headline");

            // the install failed: a mode never hides it
            r.Steps[0].ExitCode = 1603;
            T.Equal(SandboxOutcome.Failed, r.Verdict(null).Outcome, "none verdict: a failed install still fails");
        }

        static void Closing()
        {
            string dir = Wp4Fixtures.Temp();
            try
            {
                string results = Path.Combine(dir, "Results");
                Wp4Fixtures.CopyTree(Fx("running"), results);
                SandboxWatch w = new SandboxWatch(results, 30);
                w.WaitMode = true;
                DateTime now = DateTime.UtcNow;
                w.Clock = delegate { return now; };
                bool alive = true;
                w.Alive = delegate { return alive; };
                List<string> steps = new List<string>();
                SandboxReport final = null;
                w.Progress += delegate (SandboxLive l) { steps.Add(l.Step + (l.Attempt > 0 ? "#" + l.Attempt : "")); };
                w.Finished += delegate (SandboxReport r) { final = r; };
                w.Poll();
                // the install has run and the sandbox waits
                Wp4Fixtures.CopyTree(Fx("wait-waiting"), results);
                now = now.AddSeconds(2);
                w.Poll();
                T.Equal("waiting-uninstall", steps[steps.Count - 1], "watch wait: the waiting state is reported");
                // an hour passes: no time limit while the sandbox waits, and it is alive
                for (int i = 0; i < 40; i++) { now = now.AddSeconds(2); w.Poll(); }
                T.Check(final == null, "watch wait: the sandbox is alive, so nothing ends the wait");
                // an attempt starts
                File.WriteAllText(Path.Combine(results, "status.json"), "{ \"step\": \"uninstall\", \"state\": \"running\", \"utc\": \"2026-12-15T10:03:00Z\", \"attempt\": 1 }");
                now = now.AddSeconds(2);
                w.Poll();
                T.Equal("uninstall#1", steps[steps.Count - 1], "watch wait: an attempt is reported with its number");
                // the window is closed
                alive = false;
                for (int i = 0; i < SandboxWatch.ClosedPolls - 1; i++) { now = now.AddSeconds(2); w.Poll(); }
                T.Check(final == null, "watch wait: a few polls without the sandbox are not enough");
                now = now.AddSeconds(2);
                w.Poll();
                T.Check(final != null && final.Closed && !final.Done, "watch wait: the closed window ends the wait");
                T.Check(w.IsFinished, "watch wait: finished");
                SandboxVerdict v = final.Verdict(null);
                T.Equal(SandboxOutcome.Passed, v.Outcome, "watch wait: what ran before is judged");
                bool note = false;
                foreach (string n in v.Notes) if (n.Contains("closed before you tried")) note = true;
                T.Check(note, "watch wait: the report ends with a note about the closed window");
                w.Dispose();

                // a stale sign of life ends the wait although the program check cannot tell
                string two = Path.Combine(dir, "Two");
                Wp4Fixtures.CopyTree(Fx("wait-waiting"), two);
                SandboxWatch w2 = new SandboxWatch(two, 30);
                w2.WaitMode = true;
                DateTime t2 = DateTime.UtcNow;
                w2.Clock = delegate { return t2; };
                w2.Alive = delegate { return true; };
                SandboxReport closed2 = null;
                w2.Finished += delegate (SandboxReport r) { closed2 = r; };
                w2.Poll();
                for (int i = 0; i < 50; i++) { t2 = t2.AddSeconds(2); w2.Poll(); }
                T.Check(closed2 != null && closed2.Closed, "watch wait: no sign of life for 90 s ends the wait");
                w2.Dispose();

                // a sign of life keeps it going
                string three = Path.Combine(dir, "Three");
                Wp4Fixtures.CopyTree(Fx("wait-waiting"), three);
                SandboxWatch w3 = new SandboxWatch(three, 30);
                w3.WaitMode = true;
                DateTime t3 = DateTime.UtcNow;
                w3.Clock = delegate { return t3; };
                w3.Alive = delegate { return true; };
                SandboxReport r3 = null;
                w3.Finished += delegate (SandboxReport r) { r3 = r; };
                for (int i = 0; i < 100; i++)
                {
                    t3 = t3.AddSeconds(2);
                    if (i % 4 == 0) File.WriteAllText(Path.Combine(three, "status.json"), "{ \"step\": \"waiting-uninstall\", \"state\": \"waiting\", \"utc\": \"2026-12-15T10:" + (10 + i / 4).ToString("00") + ":00Z\" }");
                    w3.Poll();
                }
                T.Check(r3 == null, "watch wait: heartbeats keep the wait going");
                // Finish: done.flag ends it as always
                File.WriteAllText(Path.Combine(three, "done.flag"), "done");
                w3.Poll();
                T.Check(r3 != null && !r3.Closed && r3.Done, "watch wait: done.flag ends it, not as closed");
                w3.Dispose();

                // the PC sleeps: a gap in the polls is not a closed window
                string four = Path.Combine(dir, "Four");
                Wp4Fixtures.CopyTree(Fx("wait-waiting"), four);
                SandboxWatch w4 = new SandboxWatch(four, 30);
                w4.WaitMode = true;
                DateTime t4 = DateTime.UtcNow;
                w4.Clock = delegate { return t4; };
                w4.Alive = delegate { return true; };
                SandboxReport r4 = null;
                w4.Finished += delegate (SandboxReport r) { r4 = r; };
                w4.Poll();
                t4 = t4.AddHours(3);
                w4.Poll();
                T.Check(r4 == null, "watch wait: a sleep of the PC does not end the wait");
                w4.Dispose();

                // without the wait mode a closed window is not looked for
                string five = Path.Combine(dir, "Five");
                Wp4Fixtures.CopyTree(Fx("running"), five);
                SandboxWatch w5 = new SandboxWatch(five, 30);
                DateTime t5 = DateTime.UtcNow;
                w5.Clock = delegate { return t5; };
                w5.Alive = delegate { return false; };
                SandboxReport r5 = null;
                w5.Finished += delegate (SandboxReport r) { r5 = r; };
                for (int i = 0; i < 20; i++) { t5 = t5.AddSeconds(2); w5.Poll(); }
                T.Check(r5 == null, "watch: without the wait mode nothing looks for a closed window");
                w5.Dispose();
            }
            finally { Wp4Fixtures.Delete(dir); }
        }

        static void LiveText()
        {
            SandboxLive l = new SandboxLive();
            l.Step = "waiting-uninstall";
            T.Check(l.IsWaiting && l.Text.Contains("waits for you"), "live: waiting text");
            l.Step = "uninstall";
            l.Attempt = 2;
            T.Equal("Uninstalling (attempt 2)", l.Text, "live: the second attempt is named");
            l.Attempt = 1;
            T.Equal("Uninstalling", l.Text, "live: the first attempt is not");
            SandboxLive after = new SandboxLive();
            after.Step = "arp-after-uninstall";
            after.Attempt = 3;
            T.Check(after.Text.EndsWith("(attempt 3)"), "live: apps after the uninstall, attempt 3");
        }
    }
}
