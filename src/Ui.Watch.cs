namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Windows.Forms;

    // The watched apps of the library, how far their newest version has come, and the buttons to take it further.
    public sealed class WatchPage : ToolPage
    {
        sealed class Row
        {
            public WatchAppResult Result;
            public WatchConfig Config;
            public WatchState State;
            public string PilotGroup;
        }

        readonly ListView list = new ListView();
        readonly Label empty = new Label();
        readonly Label detail = new Label();
        readonly Label taskWarning = new Label();
        readonly Button check, step, settings, schedule, openLog;
        List<Row> rows = new List<Row>();
        List<LibraryApp> apps = new List<LibraryApp>();
        string openFor;
        bool shot;

        public override string Id { get { return PageIds.Watch; } }
        public override string Title { get { return "Update watch"; } }
        public override string Hint { get { return PageRegistry.Find(PageIds.Watch).Hint; } }

        public WatchPage()
        {
            check = Ui.Primary("Check now", delegate { CheckNow(); });
            step = Ui.Button("Run next step", delegate { RunNext(); });
            settings = Ui.Button("Watch settings...", delegate { EditWatch(Selected == null ? null : Selected.Result.Id); });
            schedule = Ui.Button("Schedule...", delegate { EditSchedule(); });
            openLog = Ui.Button("Open log", delegate { OpenLog(); });

            list.View = System.Windows.Forms.View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.Dock = DockStyle.Fill;
            foreach (object[] col in new object[][] { new object[] { "App", 150 }, new object[] { "In library", 80 }, new object[] { "Newest", 80 },
                new object[] { "Source", 250 }, new object[] { "Stage", 90 }, new object[] { "Next step", 330 }, new object[] { "Last check", 130 } })
                list.Columns.Add((string)col[0], Dpi.S((int)col[1]));
            list.SelectedIndexChanged += delegate { ShowSelected(); };
            list.DoubleClick += delegate { if (Selected != null) EditWatch(Selected.Result.Id); };

            empty.Text = "No app is watched yet. In the Library, choose an app and press Watch for updates, or press Watch settings here.";
            empty.Tag = "muted";
            empty.AutoSize = true;
            empty.MaximumSize = new Size(Dpi.S(760), 0);
            empty.Margin = new Padding(0, 4, 0, 6);
            detail.Tag = "muted";
            detail.AutoSize = true;
            detail.MaximumSize = new Size(Dpi.S(1000), 0);
            detail.Margin = new Padding(0, 6, 0, 6);

            taskWarning.Tag = "warn";
            taskWarning.AutoSize = true;
            taskWarning.MaximumSize = new Size(Dpi.S(1000), 0);
            taskWarning.Margin = new Padding(0, 0, 0, 6);
            taskWarning.Visible = false;

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(empty, 0, 0);
            root.Controls.Add(list, 0, 1);
            root.Controls.Add(detail, 0, 2);
            root.Controls.Add(Ui.Row(check, step, settings, schedule, openLog), 0, 3);
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(taskWarning, 0, 4);
            Body.AutoScroll = false;
            Body.Controls.Add(root);
            SetActions();
        }

        bool IsShot { get { return shot || (Host != null && Host.IsShot); } }

        Row Selected { get { return list.SelectedItems.Count > 0 ? list.SelectedItems[0].Tag as Row : null; } }

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            if (!IsShot) Reload();
        }

        public override void RefreshPage()
        {
            if (!IsShot) Reload();
        }

        // Watch for updates in the library hands over the app.
        public override void Receive(Handoff h)
        {
            if (h == null || h.Package == null || string.IsNullOrEmpty(h.Package.LibraryAppId)) return;
            openFor = h.Package.LibraryAppId;
            Reload();
        }

        static LibraryStore Store()
        {
            return new LibraryStore(LibraryStore.ResolveRoot());
        }

        // Reads the library and the states; asks no source.
        void Reload()
        {
            List<LibraryApp> all = null;
            List<Row> found = new List<Row>();
            string warning = null;
            Run("Reading the library", delegate ()
            {
                LibraryStore store = Store();
                all = store.List(null);
                foreach (LibraryApp a in all)
                {
                    WatchConfig c = WatchConfig.Read(a);
                    if (c == null) continue;
                    Row row = new Row();
                    row.Config = c;
                    WatchAppResult res = new WatchAppResult();
                    res.Id = a.Id;
                    res.Name = a.Name;
                    res.InLibrary = a.Latest == null ? null : a.Latest.Version;
                    res.Source = c.SourceText(a);
                    try
                    {
                        row.State = WatchState.Load(store.FolderOf(a));
                        res.Stage = row.State.Stage;
                        res.Newest = row.State.SourceNewest;
                        res.LastCheckUtc = row.State.LastCheckUtc;
                        res.Error = row.State.LastError;
                        row.PilotGroup = WatchRunner.PilotGroupOf(a, c);
                        res.Next = WatchPlanner.Next(c, row.State, DateTime.UtcNow, false, row.PilotGroup).Text;
                    }
                    catch (Exception ex)
                    {
                        row.State = null;
                        res.Stage = WatchStage.Blocked;
                        res.Next = res.Error = ex.Message;
                    }
                    row.Result = res;
                    found.Add(row);
                }
                warning = WatchTask.DesktopWarning(all);
            }, delegate
            {
                apps = all;
                rows = found;
                taskWarning.Text = warning ?? "";
                taskWarning.Visible = warning != null;
                Fill();
                string edit = openFor;
                openFor = null;
                if (edit != null) BeginInvoke((MethodInvoker)delegate { EditWatch(edit); });
            });
        }

        void Fill()
        {
            string keep = Selected == null ? null : Selected.Result.Id;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (Row row in rows)
            {
                WatchAppResult r = row.Result;
                ListViewItem it = new ListViewItem(r.Name);
                it.SubItems.Add(r.InLibrary ?? "");
                it.SubItems.Add(r.Newest ?? "");
                it.SubItems.Add(r.Source);
                it.SubItems.Add(WatchPlanner.Label(r.Stage));
                it.SubItems.Add(r.Next ?? "");
                it.SubItems.Add(r.LastCheckUtc == DateTime.MinValue ? "Never" : r.LastCheckUtc.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture));
                it.Tag = row;
                list.Items.Add(it);
                if (r.Id == keep) it.Selected = true;
            }
            if (list.SelectedItems.Count == 0 && list.Items.Count > 0) list.Items[0].Selected = true;
            list.EndUpdate();
            empty.Visible = rows.Count == 0;
            ShowSelected();
        }

        void ShowSelected()
        {
            Row row = Selected;
            detail.Text = row == null ? "" : row.Result.Name + ": " + (row.Result.Error ?? row.Result.Next ?? "");
            SetActions();
        }

        void SetActions()
        {
            Row row = Selected;
            check.Enabled = rows.Count > 0;
            step.Enabled = row != null && row.State != null && WatchPlanner.Next(row.Config, row.State, DateTime.UtcNow, true, row.PilotGroup ?? row.Config.PilotGroup).Step != WatchStep.None;
        }

        // ---------- running ----------

        // What a run says goes to the Activity panel and to the log file of the command line.
        sealed class LogJob : IJob
        {
            readonly IJob inner;

            public LogJob(IJob job) { inner = job; }
            public CancellationToken Cancel { get { return inner.Cancel; } }
            public void Progress(int percent, string text) { inner.Progress(percent, text); }

            public void Log(string text)
            {
                inner.Log(text);
                try
                {
                    DateTime now = DateTime.Now;
                    Directory.CreateDirectory(Cli.LogFolder);
                    File.AppendAllText(Path.Combine(Cli.LogFolder, "cli-" + now.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + ".log"),
                        Cli.LogLine(text, 1, now, TimeZoneInfo.Local.GetUtcOffset(now), Thread.CurrentThread.ManagedThreadId) + "\r\n", new UTF8Encoding(false));
                }
                catch (Exception) { }
            }
        }

        void Start(string busyText, WatchRunOptions o)
        {
            ITokenSource signedIn = Account.Current != null && Account.Current.SignedIn ? Account.Current : null;
            List<WatchAppResult> results = null;
            Run(busyText, delegate (IJob job)
            {
                WatchRunner runner = new WatchRunner(Store());
                if (signedIn != null) runner.SignIn = delegate () { return signedIn; };
                results = runner.Run(o, new LogJob(job));
            }, delegate
            {
                string failed = null;
                foreach (WatchAppResult r in results)
                    if (r.Error != null && failed == null) failed = r.Name + ": " + r.Error;
                if (failed != null) ShowResult(ResultKind.Failed, "The update watch could not do everything.", failed);
                else ShowDone(o.CheckOnly ? "Checked " + results.Count + (results.Count == 1 ? " app." : " apps.") : "Done.");
                Reload();
            });
        }

        void CheckNow()
        {
            WatchRunOptions o = new WatchRunOptions();
            o.CheckOnly = true;
            Usage.Count(UsageCounters.WatchRun);
            Start("Checking for new versions", o);
        }

        void RunNext()
        {
            Row row = Selected;
            if (row == null || row.State == null) return;
            WatchDecision d = WatchPlanner.Next(row.Config, row.State, DateTime.UtcNow, true, row.PilotGroup ?? row.Config.PilotGroup);
            if (d.Step == WatchStep.None) return;
            if (d.Step == WatchStep.Publish || d.Step == WatchStep.Widen)
            {
                string ask = d.Step == WatchStep.Publish
                    ? "Publish " + row.Result.Name + " " + row.State.Version + " to Intune and assign it to the pilot group as Required?"
                    : "Give " + row.Result.Name + " " + row.State.Version + " to everyone the old app is assigned to?"
                        + (DateTime.UtcNow < row.State.PublishedUtc.AddDays(row.Config.PilotDays) ? "\r\n\r\nThe pilot is not over yet." : "");
                if (MessageBox.Show(FindForm(), ask, AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            }
            WatchRunOptions o = new WatchRunOptions();
            o.App = row.Result.Id;
            o.Manual = true;
            o.MaxSteps = 1;
            Usage.Count(UsageCounters.WatchRun);
            Start(d.Text, o);
        }

        void OpenLog()
        {
            try { Directory.CreateDirectory(Cli.LogFolder); }
            catch (Exception) { }
            string err = LocalUi.OpenFolder(Cli.LogFolder);
            if (err != null) ShowResult(ResultKind.Failed, "The log folder could not be opened.", err);
        }

        // ---------- dialogs ----------

        // A small window with the theme: the grid and a row of buttons.
        static DialogResult Ask(IWin32Window owner, string title, FieldGrid g, params Button[] buttons)
        {
            using (Form f = new Form())
            {
                Theme t = UiStyle.Current ?? Theme.Chosen();
                f.Text = title;
                f.Font = Fonts.Ui;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MinimizeBox = false;
                f.MaximizeBox = false;
                f.ShowInTaskbar = false;
                f.StartPosition = FormStartPosition.CenterParent;
                f.Padding = new Padding(Dpi.S(16));
                f.BackColor = t.Bg;
                f.ForeColor = t.Text;
                FlowLayoutPanel row = Ui.Row(buttons);
                g.Full(row);
                foreach (Button b in buttons)
                {
                    if (b.DialogResult == DialogResult.OK) f.AcceptButton = b;
                    if (b.DialogResult == DialogResult.Cancel) f.CancelButton = b;
                }
                f.Controls.Add(g);
                UiStyle.Apply(f, t);
                Size want = g.GetPreferredSize(new Size(Dpi.S(560), 0));
                g.Dock = DockStyle.Fill;
                f.ClientSize = new Size(Math.Max(Dpi.S(560), want.Width) + Dpi.S(32), want.Height + Dpi.S(32));
                f.HandleCreated += delegate { NativeMethods.StyleWindow(f.Handle, t); };
                DialogResult answer = f.ShowDialog(owner);
                // The fields are shown again after a wrong entry, so they are taken out before the window is disposed.
                row.Controls.Clear();
                g.Controls.Remove(row);
                row.Dispose();
                f.Controls.Remove(g);
                return answer;
            }
        }

        static Button Closing(Button b, DialogResult r)
        {
            b.DialogResult = r;
            return b;
        }

        void EditWatch(string appId)
        {
            if (apps.Count == 0)
            {
                ShowResult(ResultKind.Info, "The library has no app yet.", "Save an app to the library first.");
                return;
            }
            FieldGrid g = new FieldGrid();
            ComboBox app = Ui.Combo();
            foreach (LibraryApp a in apps) app.Items.Add(a.Name);
            g.Add("App", app);
            ComboBox source = Ui.Combo("Winget", "GitHub releases");
            g.Add("New versions from", source);
            TextBox repo = Ui.Text("");
            g.Add("GitHub repository", repo);
            TextBox pattern = Ui.Text("");
            g.Add("File name pattern", pattern);
            g.Note("Only for GitHub: the repository as owner/name, and a pattern such as *x64*.msi when a release has several files.");
            TextBox group = Ui.Text("");
            g.Add("Pilot group (object ID)", group);
            NumericUpDown days = LocalUi.Number(0, 90, 3, 70);
            g.Add("Pilot days", Ui.Row(days));
            g.Note("The pilot group gets the new version first, as Required. After the pilot days it goes to everyone the old app is assigned to.");
            CheckBox auto = Ui.Check("Publish and widen without asking", false);
            g.Add(null, auto);
            ComboBox mode = Ui.Combo("Supersede the old app", "Publish as a separate app");
            g.Add("In Intune", mode);
            ComboBox supersedence = Ui.Combo("Update the old version", "Uninstall the old version first");
            g.Add("Supersedence", supersedence);
            ComboBox test = Ui.Combo("Windows Sandbox", "Hyper-V");
            g.Add("Test in", test);
            foreach (ComboBox box in new ComboBox[] { app, source, mode, supersedence, test }) box.Width = Dpi.S(360);

            Button ok = Closing(Ui.Primary("Save", null), DialogResult.OK);
            Button cancel = Closing(Ui.Button("Cancel", null), DialogResult.Cancel);
            Button stop = Closing(Ui.Button("Stop watching", null), DialogResult.Abort);

            Action sourceChanged = delegate { repo.Enabled = pattern.Enabled = source.SelectedIndex == 1; };
            source.SelectedIndexChanged += delegate { sourceChanged(); };
            app.SelectedIndexChanged += delegate
            {
                LibraryApp a = apps[app.SelectedIndex];
                WatchConfig c = WatchConfig.Read(a);
                stop.Enabled = c != null;
                if (c == null)
                {
                    c = new WatchConfig();
                    if (string.IsNullOrEmpty(a.WingetId)) c.Source = WatchConfig.GitHub;
                }
                source.SelectedIndex = c.Source == WatchConfig.GitHub ? 1 : 0;
                repo.Text = c.GitHubRepo ?? "";
                pattern.Text = c.AssetPattern ?? "";
                group.Text = c.PilotGroup ?? "";
                days.Value = c.PilotDays;
                auto.Checked = c.AutoPublish;
                mode.SelectedIndex = c.Mode == WatchConfig.NewApp ? 1 : 0;
                supersedence.SelectedIndex = c.SupersedenceType == "replace" ? 1 : 0;
                test.SelectedIndex = c.Environment == "hyperv" ? 1 : 0;
                sourceChanged();
            };
            app.SelectedIndex = Math.Max(0, apps.FindIndex(delegate (LibraryApp a) { return a.Id == appId; }));

            while (true)
            {
                DialogResult answer = Ask(FindForm(), "Watch settings", g, ok, cancel, stop);
                LibraryApp picked = apps[app.SelectedIndex];
                if (answer == DialogResult.Abort) { SaveWatch(picked.Id, null); break; }
                if (answer != DialogResult.OK) break;
                WatchConfig c = new WatchConfig();
                c.Source = source.SelectedIndex == 1 ? WatchConfig.GitHub : WatchConfig.Winget;
                c.GitHubRepo = c.Source == WatchConfig.GitHub ? GitHubReleases.Repository(repo.Text) ?? repo.Text.Trim() : null;
                c.AssetPattern = pattern.Text.Trim().Length == 0 ? null : pattern.Text.Trim();
                c.PilotGroup = group.Text.Trim().Length == 0 ? null : group.Text.Trim();
                c.PilotDays = (int)days.Value;
                c.AutoPublish = auto.Checked;
                c.Mode = mode.SelectedIndex == 1 ? WatchConfig.NewApp : WatchConfig.Supersede;
                c.SupersedenceType = supersedence.SelectedIndex == 1 ? "replace" : "update";
                c.Environment = test.SelectedIndex == 1 ? "hyperv" : "sandbox";
                string problem = c.Problem(picked);
                if (problem == null && c.PilotGroup != null && !Guids.IsGuid(c.PilotGroup)) problem = "The pilot group is the object ID of a group, such as 00000000-0000-0000-0000-000000000000.";
                if (problem == null) { SaveWatch(picked.Id, c); break; }
                Ui.Notify(FindForm(), problem, "Watch settings");
            }
        }

        // c null: stop watching.
        void SaveWatch(string appId, WatchConfig c)
        {
            Run("Saving", delegate ()
            {
                LibraryStore store = Store();
                for (int attempt = 0; ; attempt++)
                {
                    LibraryApp a = store.Load(appId);
                    if (a == null) throw new LibraryException("The app is not in the library.");
                    if (c == null) WatchConfig.Remove(a);
                    else c.Write(a);
                    try { store.Save(a); return; }
                    catch (LibraryConflictException) { if (attempt >= 3) throw; }
                }
            }, delegate { Reload(); });
        }

        void EditSchedule()
        {
            FieldGrid g = new FieldGrid();
            bool desktop = WatchTask.NeedsDesktop(apps);
            TextBox at = Ui.Text("03:00");
            g.Add("Every day at", at);
            g.Note(desktop
                ? "A Windows task runs PackVice.com watch run. Windows Sandbox needs your desktop, so it runs only while you are signed in."
                : "A Windows task runs PackVice.com watch run, also when you are not signed in. Windows asks for your password in its own window; PackVice does not see it.");
            g.Note("To publish while you are away, set up an app sign-in in Settings > Automation.");
            DialogResult answer = Ask(FindForm(), "Schedule", g,
                Closing(Ui.Primary("Create or update the task", null), DialogResult.OK),
                Closing(Ui.Button("Remove the task", null), DialogResult.Abort),
                Closing(Ui.Button("Close", null), DialogResult.Cancel));
            if (answer != DialogResult.OK && answer != DialogResult.Abort) return;
            TimeSpan time;
            if (answer == DialogResult.OK && !WatchTask.TryTime(at.Text, out time))
            {
                ShowResult(ResultKind.Info, "Write the time as HH:mm, such as 03:00.", "");
                return;
            }
            WatchTask.TryTime(at.Text, out time);
            string problem = null;
            string location = AppInfo.Location;
            Run(answer == DialogResult.OK ? "Creating the task" : "Removing the task", delegate ()
            {
                problem = answer == DialogResult.OK ? WatchTask.Install(WatchTask.ConsoleProgram(location), time, desktop) : WatchTask.Remove();
            }, delegate
            {
                if (problem != null) ShowResult(ResultKind.Failed, problem, "");
                else ShowDone(answer == DialogResult.OK ? "The task runs every day at " + time.ToString().Substring(0, 5) + "." : "The task is removed.");
                Reload();
            });
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            PageCommand now = new PageCommand("Check the watched apps now", "Ask winget and GitHub for newer versions", delegate { CheckNow(); });
            now.Enabled = rows.Count > 0;
            l.Add(now);
            l.Add(new PageCommand("Watch settings", "Choose the app, the source and the pilot group", delegate { EditWatch(Selected == null ? null : Selected.Result.Id); }));
            l.Add(new PageCommand("Schedule the update watch", "Create or remove the daily Windows task", delegate { EditSchedule(); }));
            return l;
        }

        public override void FocusFirst()
        {
            list.Focus();
        }

        // ---------- screenshot ----------

        public override void Shot(ShotRequest r)
        {
            shot = true;
            rows = new List<Row>();
            Demo("Example Notes", "4.3.0", "4.3.0", "winget ExampleSoftware.ExampleNotes", WatchStage.PilotPublished, "Pilot until 27 Dec 2026");
            Demo("Sample Sync", "2.2.0", "2.3.1", "GitHub example/sample-sync", WatchStage.Tested, "Ready to publish to the pilot group. Use Run next step.");
            Demo("Demo Viewer", "1.0.3", "1.1.0", "winget ExampleSoftware.DemoViewer", WatchStage.Blocked, "Blocked: The test of 1.1.0 did not pass. The app was not detected.");
            Demo("Northwind Reader", "7.4.0", "7.4.0", "GitHub northwind/reader", WatchStage.Idle, "Up to date");
            Fill();
            list.Items[1].Selected = true;
        }

        void Demo(string name, string have, string newest, string source, WatchStage stage, string next)
        {
            Row row = new Row();
            row.Config = new WatchConfig();
            row.Config.PilotGroup = "00000000-0000-0000-0000-000000000000";
            row.State = new WatchState();
            row.State.Stage = stage;
            row.State.BlockedAt = WatchStage.Built;
            row.State.Version = newest;
            row.Result = new WatchAppResult();
            row.Result.Name = name;
            row.Result.Id = name;
            row.Result.InLibrary = have;
            row.Result.Newest = newest;
            row.Result.Source = source;
            row.Result.Stage = stage;
            row.Result.Next = next;
            row.Result.LastCheckUtc = new DateTime(2026, 12, 24, 3, 0, 0, DateTimeKind.Utc);
            rows.Add(row);
        }
    }
}
