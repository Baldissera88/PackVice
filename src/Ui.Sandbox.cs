namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Windows.Forms;

    // Installs and uninstalls a package in Windows Sandbox and shows what happened.
    public class SandboxPage : ToolPage
    {
        static readonly string[] StepNames = { "Install", "Detection after the install", "Uninstall", "Detection after the uninstall" };

        readonly ComboBox testIn = Ui.Combo("Windows Sandbox");
        readonly Label banner = new Label();
        readonly Button copyCommand;
        readonly Button recheck;
        readonly TextBox source = Ui.Text("");
        readonly TextBox intunewin = Ui.Text("");
        readonly TextBox setup = Ui.Text("");
        readonly TextBox install = Ui.Text("");
        readonly TextBox uninstall = Ui.Text("");
        readonly TextBox rules = new TextBox();
        readonly Label rulesNote = LocalUi.Muted("");
        readonly NumericUpDown memory;
        readonly CheckBox networking = Ui.Check("Turn on networking", true);
        readonly CheckBox asSystem = Ui.Check("Run as SYSTEM, like Intune", true);
        readonly CheckBox bit32 = Ui.Check("Run the commands as 32-bit, like the Intune Management Extension", true);
        readonly NumericUpDown timeout;
        readonly ComboBox uninstallMode = Ui.Combo(UninstallModes.Label(UninstallMode.Right), UninstallModes.Label(UninstallMode.Wait), UninstallModes.Label(UninstallMode.None));
        readonly CheckBox closeWhenDone = Ui.Check("Close the sandbox when the test is done", false);
        readonly FlatButton start;
        readonly ListView steps = new ListView();
        readonly Label live = new Label();
        CardStack cards;

        readonly Label verdict = new Label();
        readonly Label problemsText = new Label();
        readonly Label entryHint = LocalUi.Muted("Select an entry to use it as the detection rule or uninstall command.");
        readonly Button testAgain;
        Button saveDoc;
        SandboxReport docReport;
        SandboxVerdict docVerdict;
        readonly TableLayoutPanel fixPanel = new TableLayoutPanel();
        readonly Label fixText = new Label();
        readonly ComboBox fixPick = new ComboBox();
        readonly TextBox fixCommand = Ui.Text("");
        readonly Label fixNote = LocalUi.Muted("");
        Button fixTest;
        Button fixUse;
        // Wait mode: the panel that shows after the install, with the uninstall command and the two buttons.
        readonly TableLayoutPanel waitPanel = new TableLayoutPanel();
        readonly Label waitTitle = new Label();
        readonly Label waitText = new Label();
        readonly ComboBox waitPick = new ComboBox();
        readonly TextBox waitCommand = Ui.Text("");
        readonly Label waitNote = LocalUi.Muted("");
        readonly Label waitResult = new Label();
        Button waitUninstall;
        Button waitFinish;
        List<UninstallChoice> waitChoices = new List<UninstallChoice>();
        UninstallMode runMode = UninstallMode.Right;
        long requestId;
        bool waitingForUser, requestSent, waitCommandSet, pickQuiet;
        int waitAttempt;
        List<UninstallChoice> fixChoices = new List<UninstallChoice>();
        readonly ListView arp = new ListView();
        readonly ListView logs = new ListView();
        readonly Button useRule;
        readonly Button useUninstall;
        readonly Button handBack;
        readonly Button openLog;
        readonly Button openInLogVice;
        readonly Button openFolder;

        AppPackage pkg;
        string from;
        bool ready = true;
        string statusCopy;
        bool statusKnown;
        bool loadingChoice;
        // The last test that was started: its environment, folders, options and the fingerprint of what it tests.
        ITestEnvironment runEnv;
        TestEnvRun run;
        SandboxOptions runOptions;
        string runFingerprint;
        bool otherUninstall;
        EnvironmentWatch watch;
        SandboxReport report;
        Button showVm;
        readonly TableLayoutPanel keepPanel = new TableLayoutPanel();

        // The kind of the running test, or else the one that is chosen.
        TestEnvKind Kind
        {
            get
            {
                if (SandboxOpen) return runEnv.Kind;
                return testIn.SelectedIndex == 1 ? TestEnvKind.HyperV : TestEnvKind.WindowsSandbox;
            }
        }

        bool Vm { get { return Kind == TestEnvKind.HyperV; } }
        string EnvName { get { return Vm ? "Hyper-V" : "Windows Sandbox"; } }
        string Machine { get { return Vm ? "virtual machine" : "sandbox"; } }
        string Window { get { return Vm ? "virtual machine window" : "Windows Sandbox window"; } }

        public override string Id { get { return PageIds.Sandbox; } }
        public override string Title { get { return "Test in Sandbox"; } }
        public override string Hint { get { return "Install and uninstall an app in a clean Windows Sandbox or Hyper-V machine, check its detection rule and read the logs."; } }

        public SandboxPage()
        {
            stepClock.Tick += delegate { TickStep(); };
            SandboxOptions d = SandboxOptions.FromSettings();
            memory = LocalUi.Number(2048, 65536, d.MemoryMB, 120);
            memory.Increment = 512;
            timeout = LocalUi.Number(1, 240, d.TimeoutMinutes, 120);
            networking.Checked = d.Networking;
            asSystem.Checked = d.AsSystem;
            bit32.Checked = d.Run32Bit;
            closeWhenDone.Checked = d.CloseWhenDone;
            uninstallMode.SelectedIndex = (int)d.Uninstall;
            if (Policy.IsOn(PolicyNames.DisableSandboxNetworking))
            {
                networking.Checked = false;
                networking.Enabled = false;
            }

            start = LocalUi.Head("Start test", Glyph.Sandbox, true, delegate { Start(); });
            AddHeadButton(start);

            CardStack stack = new CardStack();
            FieldGrid g = stack.Section("Where to test");
            testIn.Width = Dpi.S(360);
            g.Add("Test in", Ui.Row(testIn));
            banner.AutoSize = true;
            banner.MaximumSize = new Size(Dpi.S(900), 0);
            banner.Margin = new Padding(0, 2, 0, 6);
            g.Full(banner);
            copyCommand = Ui.Button("Copy the command", delegate { if (statusCopy != null) Menus.Copy(statusCopy); });
            recheck = Ui.Button("Check again", delegate { CheckEnvironment(); });
            g.Full(Ui.Row(copyCommand, recheck));

            g = stack.Section("What to test");
            g.Add("Source folder", source, Ui.BrowseFolder(source));
            g.Add("Or an .intunewin file", intunewin, Ui.BrowseFile(intunewin, "Intune packages (*.intunewin)|*.intunewin", false));
            g.Add("Setup file", setup);
            g.Add("Install command", install);
            g.Add("Uninstall command", uninstall);
            rules.Multiline = true;
            rules.ReadOnly = true;
            rules.Height = Dpi.S(64);
            rules.ScrollBars = ScrollBars.Vertical;
            g.Add("Detection rules", rules);
            g.Full(rulesNote);

            g = stack.Section("Options");
            Narrow(memory);
            Narrow(timeout);
            g.Add("Limits", Ui.Row(LocalUi.Muted("Memory (MB)"), memory, LocalUi.Muted("Time limit per step (minutes)"), timeout));
            TableLayoutPanel checks = new TableLayoutPanel();
            checks.ColumnCount = 2;
            checks.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            checks.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            checks.AutoSize = true;
            checks.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            checks.Margin = new Padding(0);
            CheckBox[] boxes = { networking, asSystem, bit32, closeWhenDone };
            for (int i = 0; i < boxes.Length; i++)
            {
                boxes[i].AutoSize = true;
                boxes[i].Margin = new Padding(0, 2, 12, 2);
                checks.Controls.Add(boxes[i], i % 2, i / 2);
            }
            g.Add("Run", checks);
            uninstallMode.Width = Dpi.S(300);
            g.Add("Uninstall", Ui.Row(uninstallMode));
            g.Note("The package folder is shared with the sandbox read-only. PackVice never changes it. The defaults are in Settings.");

            g = stack.Section("Test");
            live.AutoSize = true;
            live.Tag = "muted";
            live.Text = "No test is running.";
            g.Full(live);
            verdict.AutoSize = true;
            verdict.Font = Fonts.UiSemibold;
            verdict.Visible = false;
            g.Full(verdict);
            problemsText.AutoSize = true;
            problemsText.MaximumSize = new Size(Dpi.S(1100), 0);
            problemsText.Visible = false;
            g.Full(problemsText);
            Setup(steps, 5, 4);
            steps.Columns.Add("Step", Dpi.S(270));
            steps.Columns.Add("State", Dpi.S(100));
            steps.Columns.Add("Exit code", Dpi.S(80));
            steps.Columns.Add("Meaning", Dpi.S(340));
            steps.Columns.Add("Seconds", Dpi.S(70));
            foreach (string n in StepNames) steps.Items.Add(new ListViewItem(new string[] { n, "Waiting", "", "", "" }));
            g.Full(steps);
            testAgain = Ui.Button("Test again", delegate { Start(); });
            saveDoc = Ui.Button("Save documentation", delegate { SaveDocumentation(); });
            saveDoc.Visible = false;
            g.Full(Ui.Row(testAgain, saveDoc));

            BuildWaitPanel();
            // The part of the page that stays usable while a test runs.
            keepPanel.ColumnCount = 1;
            keepPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            keepPanel.AutoSize = true;
            keepPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            keepPanel.Dock = DockStyle.Top;
            keepPanel.Margin = new Padding(0);
            showVm = Ui.Button("Show the VM", delegate { ShowVm(); });
            showVm.Visible = false;
            keepPanel.Controls.Add(Ui.Row(showVm));
            keepPanel.Controls.Add(waitPanel);
            g.Full(keepPanel);
            BuildFixPanel();
            g.Full(fixPanel);

            g = stack.Section("New uninstall entries");
            Setup(arp, 4, 2);
            arp.Columns.Add("Name", Dpi.S(220));
            arp.Columns.Add("Version", Dpi.S(90));
            arp.Columns.Add("After the uninstall", Dpi.S(150));
            arp.Columns.Add("Key", Dpi.S(420));
            g.Full(arp);
            entryHint.Margin = new Padding(0, 0, 0, 2);
            g.Full(entryHint);
            useRule = Ui.Button("Use as detection rule", delegate { UseAsRule(); });
            useUninstall = Ui.Button("Use uninstall command", delegate { UseAsUninstall(); });
            handBack = Ui.Button("Hand the package back", delegate { HandBack(); });
            g.Full(Ui.Row(useRule, useUninstall, handBack));

            g = stack.Section("Logs");
            Setup(logs, 1, 1);
            logs.Columns.Add("File", Dpi.S(640));
            logs.DoubleClick += delegate { OpenSelectedLog(); };
            g.Full(logs);
            openLog = Ui.Button("Open", delegate { OpenSelectedLog(); });
            openInLogVice = Ui.Button("Open in LogVice", delegate { OpenInLogVice(); });
            openFolder = Ui.Button("Open the results folder", delegate { OpenResults(); });
            g.Full(Ui.Row(openLog, openInLogVice, openFolder));
            Body.Controls.Add(stack);
            cards = stack;

            arp.SelectedIndexChanged += delegate { UpdateButtons(); };
            logs.SelectedIndexChanged += delegate { UpdateButtons(); };
            fixPanel.Visible = false;
            waitPanel.Visible = false;
            testAgain.Visible = false;
            UpdateButtons();
            ShowRules();
            ShowChoices(Settings.Get(PrefKeys.TestEnvironment, TestEnvironments.Sandbox) == TestEnvironments.HyperV);
            testIn.SelectedIndexChanged += delegate
            {
                if (loadingChoice) return;
                Settings.Set(PrefKeys.TestEnvironment, testIn.SelectedIndex == 1 ? TestEnvironments.HyperV : TestEnvironments.Sandbox);
                ShowKind();
                CheckEnvironment();
            };
        }

        // The choices of "Test in". The Hyper-V one names the VM and checkpoint from Settings.
        void ShowChoices(bool hyperV)
        {
            loadingChoice = true;
            testIn.Items.Clear();
            testIn.Items.Add("Windows Sandbox");
            if (!Policy.IsOn(PolicyNames.DisableHyperV))
            {
                HyperVConfig c = HyperVConfig.FromSettings();
                testIn.Items.Add(c.Vm.Length == 0 ? "Hyper-V (set it up in Settings)" : c.Title);
            }
            testIn.SelectedIndex = hyperV && testIn.Items.Count > 1 ? 1 : 0;
            loadingChoice = false;
            ShowKind();
        }

        // The words and options that differ between the sandbox and a virtual machine.
        void ShowKind()
        {
            waitTitle.Text = "The app is installed in the " + Machine + ". Look around, then uninstall.";
            memory.Enabled = !Vm;
            closeWhenDone.Enabled = !Vm;
        }

        void ShowVm()
        {
            if (runEnv == null || run == null) return;
            try { runEnv.ShowWindow(run); }
            catch (Exception ex) { Error(ex); }
        }

        // A number box keeps its own width and does not stretch over the row.
        static void Narrow(NumericUpDown n)
        {
            n.Dock = DockStyle.None;
            n.Anchor = AnchorStyles.Left;
            n.Width = Dpi.S(120);
        }

        // A details list that fits its rows. Height is the number of rows it shows at least.
        static void Setup(ListView l, int columns, int rows)
        {
            l.View = System.Windows.Forms.View.Details;
            l.FullRowSelect = true;
            l.HideSelection = false;
            l.MultiSelect = false;
            l.Dock = DockStyle.Fill;
            FitRows(l, rows);
        }

        // The list is as high as its rows, between the least and eight rows.
        static void FitRows(ListView l, int least)
        {
            int n = Math.Max(least, Math.Min(8, l.Items.Count));
            l.Height = ListKit.HeaderHeight + n * ListKit.RowHeight + Dpi.S(4);
        }

        // The panel of Wait mode. It stays usable while the sandbox is open (it is the part of the page that BeginWork keeps).
        void BuildWaitPanel()
        {
            waitPanel.ColumnCount = 1;
            waitPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            waitPanel.AutoSize = true;
            waitPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            waitPanel.Dock = DockStyle.Top;
            waitPanel.Margin = new Padding(0, Dpi.S(10), 0, 0);
            // A frame and a bar in the accent colour, so that the panel is not mistaken for the rest of the card.
            waitPanel.Padding = new Padding(Dpi.S(16), Dpi.S(10), Dpi.S(12), Dpi.S(10));
            waitPanel.Paint += delegate (object o, PaintEventArgs e)
            {
                Theme t = Theme;
                if (t == null) return;
                using (SolidBrush b = new SolidBrush(t.Accent)) e.Graphics.FillRectangle(b, 0, 0, Dpi.S(5), waitPanel.Height);
                using (Pen pen = new Pen(t.Accent)) e.Graphics.DrawRectangle(pen, 0, 0, waitPanel.Width - 1, waitPanel.Height - 1);
            };
            waitPanel.Resize += delegate { waitPanel.Invalidate(); };
            waitTitle.Text = "The app is installed in the sandbox. Look around, then uninstall.";
            waitTitle.Font = Fonts.UiSemibold;
            waitTitle.AutoSize = true;
            waitTitle.Margin = new Padding(0, 0, 0, 2);
            waitTitle.Tag = "accent";
            waitPanel.Controls.Add(waitTitle);
            waitText.AutoSize = true;
            waitText.MaximumSize = new Size(Dpi.S(1100), 0);
            waitText.Margin = new Padding(0, 0, 0, 4);
            waitPanel.Controls.Add(waitText);
            Label cmdLabel = LocalUi.Muted("Uninstall command");
            cmdLabel.Margin = new Padding(0, 2, 0, 0);
            waitPanel.Controls.Add(cmdLabel);
            waitPick.DropDownStyle = ComboBoxStyle.DropDownList;
            waitPick.Dock = DockStyle.Fill;
            waitPick.Margin = new Padding(0, 2, 0, 2);
            waitPick.SelectedIndexChanged += delegate { PickWaitChoice(); };
            waitPanel.Controls.Add(waitPick);
            waitCommand.Dock = DockStyle.Fill;
            waitCommand.Margin = new Padding(0, 2, 0, 2);
            waitCommand.TextChanged += delegate { if (!pickQuiet) waitCommandSet = true; UpdateButtons(); };
            waitPanel.Controls.Add(waitCommand);
            waitNote.AutoSize = true;
            waitNote.MaximumSize = new Size(Dpi.S(1100), 0);
            waitPanel.Controls.Add(waitNote);
            waitResult.AutoSize = true;
            waitResult.MaximumSize = new Size(Dpi.S(1100), 0);
            waitResult.Font = Fonts.UiSemibold;
            waitResult.Margin = new Padding(0, 4, 0, 4);
            waitResult.Visible = false;
            waitPanel.Controls.Add(waitResult);
            waitUninstall = Ui.Primary("Uninstall now", delegate { SendUninstall(); });
            waitFinish = Ui.Button("Finish without uninstall", delegate { SendFinish(); });
            waitPanel.Controls.Add(Ui.Row(waitUninstall, waitFinish));
        }

        void BuildFixPanel()
        {
            fixPanel.ColumnCount = 1;
            fixPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            fixPanel.AutoSize = true;
            fixPanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            fixPanel.Dock = DockStyle.Top;
            fixPanel.Margin = new Padding(0, Dpi.S(8), 0, 0);
            Label head = new Label();
            head.Text = "Fix the uninstall";
            head.Font = Fonts.UiSemibold;
            head.AutoSize = true;
            head.Margin = new Padding(0, 0, 0, 2);
            fixPanel.Controls.Add(head);
            fixText.AutoSize = true;
            fixText.MaximumSize = new Size(Dpi.S(1100), 0);
            fixText.Margin = new Padding(0, 0, 0, 4);
            fixPanel.Controls.Add(fixText);
            fixPick.DropDownStyle = ComboBoxStyle.DropDownList;
            fixPick.Dock = DockStyle.Fill;
            fixPick.Margin = new Padding(0, 2, 0, 2);
            fixPick.SelectedIndexChanged += delegate { ShowChoice(); };
            fixPanel.Controls.Add(fixPick);
            fixCommand.Dock = DockStyle.Fill;
            fixCommand.Margin = new Padding(0, 2, 0, 2);
            fixCommand.TextChanged += delegate { UpdateButtons(); };
            fixPanel.Controls.Add(fixCommand);
            fixNote.AutoSize = true;
            fixNote.MaximumSize = new Size(Dpi.S(1100), 0);
            fixPanel.Controls.Add(fixNote);
            fixTest = Ui.Button("Test again with this uninstall command", delegate { TestWithFix(); });
            fixUse = Ui.Button("Use it in the package", delegate { UseFix(); });
            fixPanel.Controls.Add(Ui.Row(fixTest, fixUse));
        }

        // --- the package ---

        public override bool CanOpen(string path)
        {
            return Directory.Exists(path) || (File.Exists(path) && path.EndsWith(".intunewin", StringComparison.OrdinalIgnoreCase));
        }

        public override void Open(string path)
        {
            if (Directory.Exists(path)) source.Text = path;
            else if (path != null && path.EndsWith(".intunewin", StringComparison.OrdinalIgnoreCase)) intunewin.Text = path;
            else if (path != null && File.Exists(path) && ShellMenu.CanTake(Id, path, false)) OpenSetup(path);
        }

        // A setup file from File Explorer: its folder, name and commands fill the form. Read off the window thread.
        void OpenSetup(string path)
        {
            Func<string, AppPackage> guess = Services.GuessPackage;
            AppPackage found = null;
            Run("Reading " + Path.GetFileName(path), delegate ()
            {
                try { if (guess != null) found = guess(path); }
                catch (Exception ex) { SafeLog("Could not read " + Path.GetFileName(path) + ": " + ex.Message); }
            }, delegate
            {
                if (found == null)
                {
                    found = new AppPackage();
                    found.SourceFolder = Path.GetDirectoryName(Path.GetFullPath(path));
                    found.SetupFile = Path.GetFileName(path);
                }
                Receive(Handoff.ForPackage(HandoffActions.Test, found));
            });
        }

        public override void Receive(Handoff h)
        {
            if (h == null) return;
            if (h.Package != null)
            {
                pkg = h.Package.Clone();
                from = h.From;
                source.Text = pkg.SourceFolder ?? "";
                intunewin.Text = pkg.IntuneWinPath ?? "";
                setup.Text = pkg.SetupFile ?? "";
                install.Text = pkg.InstallCommand ?? "";
                uninstall.Text = pkg.UninstallCommand ?? "";
                // Only a test that runs the way Intune runs the package counts for Publish.
                asSystem.Checked = pkg.Context == InstallContext.System;
                ShowRules();
                UpdateButtons();
                Log("Ready to test " + (pkg.Name ?? "the package") + ".");
            }
            else if (h.Path != null) Open(h.Path);
        }

        AppPackage BuildPackage()
        {
            AppPackage p = pkg != null ? pkg.Clone() : new AppPackage();
            p.SourceFolder = source.Text.Trim().Trim('"');
            p.IntuneWinPath = intunewin.Text.Trim().Trim('"');
            p.SetupFile = setup.Text.Trim();
            p.InstallCommand = install.Text.Trim();
            p.UninstallCommand = uninstall.Text.Trim();
            if (p.SourceFolder.Length == 0) p.SourceFolder = null;
            if (p.IntuneWinPath.Length == 0) p.IntuneWinPath = null;
            pkg = p;
            return p;
        }

        void ShowRules()
        {
            StringBuilder sb = new StringBuilder();
            if (pkg != null) foreach (AppRule r in pkg.Detection) sb.Append(RuleSummary(r)).Append("\r\n");
            rules.Text = sb.ToString();
            rulesNote.Text = pkg == null || pkg.Detection.Count == 0
                ? "There is no detection rule yet. The test still runs. Afterwards, use one of the new uninstall entries as the rule. Rules are edited on Intune package and Publish to Intune."
                : "All rules must match, like in Intune. Rules are edited on Intune package and Publish to Intune.";
        }

        public static string RuleSummary(AppRule r)
        {
            switch (r.Kind)
            {
                case RuleKind.MsiProductCode: return "MSI product code " + r.ProductCode;
                case RuleKind.File: return "File: " + (r.Path ?? "") + "\\" + (r.FileOrFolder ?? "") + " " + r.FileCheck;
                case RuleKind.Registry: return InstalledAppsPage.RuleText(r);
                default: return "Script: " + (r.DisplayName ?? "detection script");
            }
        }

        SandboxOptions BuildOptions(AppPackage p)
        {
            SandboxOptions o = new SandboxOptions();
            o.Package = p;
            o.MemoryMB = (int)memory.Value;
            o.Networking = networking.Checked;
            o.AsSystem = asSystem.Checked;
            o.Run32Bit = bit32.Checked;
            o.TimeoutMinutes = (int)timeout.Value;
            o.Uninstall = (UninstallMode)Math.Max(0, uninstallMode.SelectedIndex);
            o.CloseWhenDone = closeWhenDone.Checked;
            return o;
        }

        // --- availability ---

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            bool shot = Host != null && Host.IsShot;
            if (!SandboxOpen && !shot) ShowChoices(testIn.SelectedIndex == 1);
            if (!statusKnown)
            {
                statusKnown = true;
                if (shot) ShowStatus(true, "Windows Sandbox is ready.", null);
                else CheckEnvironment();
            }
            // The Hyper-V settings may have changed since the last look.
            else if (!shot && Vm && !SandboxOpen) CheckEnvironment();
        }

        void CheckEnvironment()
        {
            ITestEnvironment env = TestEnvironments.Create(Vm ? TestEnvironments.HyperV : TestEnvironments.Sandbox);
            if (env == null) return;
            TestEnvStatus s = null;
            Run("Checking " + EnvName, delegate () { s = env.Check(); }, delegate () { ShowStatus(env, s); });
        }

        void ShowStatus(ITestEnvironment env, TestEnvStatus s)
        {
            ShowStatus(s.Ready, s.Ready ? env.Title + " is ready." : s.Problem, s.CopyText);
        }

        void ShowStatus(bool ok, string text, string copy)
        {
            ready = ok;
            statusCopy = copy;
            banner.Text = text;
            banner.Tag = ok ? null : "warn";
            if (Theme != null) banner.ForeColor = ok ? Theme.Text : Theme.WarnFg;
            copyCommand.Visible = statusCopy != null;
        }

        protected override void OnThemeChanged(Theme t)
        {
            banner.ForeColor = ready ? t.Text : t.WarnFg;
            if (cards != null) cards.Recolor(t.Card);
        }

        // --- the run ---

        void Start()
        {
            if (SandboxOpen)
            {
                Log("A test is already running. Close the " + Machine + " or wait for it to finish.");
                return;
            }
            AppPackage p = BuildPackage();
            if (string.IsNullOrEmpty(p.InstallCommand)) { Error(new InvalidOperationException("Enter the install command first.")); return; }
            // A copy: the form may change while the test runs, and the record is of what was tested.
            SandboxOptions o = BuildOptions(p.Clone());
            o.Target = Kind;
            ITestEnvironment env = TestEnvironments.Create(TestEnvironments.Key(Kind));
            if (env == null) { Log("That test environment is not available."); return; }
            TestEnvStatus check = null;
            TestEnvRun started = null;
            string fingerprint = null;
            Run("Preparing the " + Machine, delegate (IJob j)
            {
                check = env.Check();
                if (!check.Ready) return;
                SandboxRun prepared = SandboxRunner.Prepare(o, null, j.Log);
                if (!o.Discover) fingerprint = TestRecorder.TryFingerprint(prepared, j.Log);
                TestEnvRun r = TestRunner.NewRun(env, prepared);
                j.Cancel.ThrowIfCancellationRequested();
                env.Start(r, j);
                if (j.Cancel.IsCancellationRequested) { env.Stop(r); return; }
                started = r;
            }, delegate ()
            {
                if (check == null) return;
                ShowStatus(env, check);
                if (started == null)
                {
                    if (!check.Ready) ShowResult(ResultKind.Info, check.Problem, "");
                    return;
                }
                Launch(env, started, o, fingerprint);
            });
        }

        void Launch(ITestEnvironment env, TestEnvRun r, SandboxOptions o, string fingerprint)
        {
            if (watch != null) watch.Dispose();
            runEnv = env;
            run = r;
            runOptions = o;
            runFingerprint = fingerprint;
            otherUninstall = false;
            report = null;
            runMode = o.EffectiveUninstall;
            watch = new EnvironmentWatch(env, r, o.TimeoutMinutes, runMode == UninstallMode.Wait);
            Usage.Count(env.Kind == TestEnvKind.HyperV ? UsageCounters.HyperVRun : UsageCounters.SandboxRun);
            ClearReport();
            ShowKind();
            requestId = 0;
            waitAttempt = 0;
            waitingForUser = requestSent = waitCommandSet = false;
            waitPanel.Visible = false;
            waitResult.Visible = false;
            ResetSteps(runMode == UninstallMode.Wait || (runMode == UninstallMode.Right && !string.IsNullOrEmpty(o.Package.UninstallCommand)));
            live.Text = EnvName + " is starting. This can take a minute.";
            liveText = EnvName + " is starting";
            runSince = stepSince = DateTime.Now;
            stepCur = -1;
            stepClock.Interval = 1000;
            stepClock.Start();
            showVm.Visible = env.Kind == TestEnvKind.HyperV;
            EnvironmentWatch mine = watch;
            sandboxWork = BeginWork("Testing in " + EnvName + ": starting", delegate
            {
                // Stops waiting. A virtual machine is turned off; the Windows Sandbox window stays and is closed by hand.
                mine.Dispose();
                OnUi(delegate { Stopped(); });
            }, start, keepPanel);
            watch.Watch.Progress += delegate (SandboxLive l) { OnUi(delegate { ShowLive(l); }); };
            watch.Finished += delegate (SandboxReport rep) { OnUi(delegate { Finish(rep); }); };
            watch.Start();
            UpdateButtons();
            Log(env.Title + " started. Results: " + r.ResultsFolder);
        }

        void OnUi(MethodInvoker m)
        {
            try
            {
                if (IsDisposed) return;
                if (IsHandleCreated) BeginInvoke(m);
            }
            catch (Exception) { }
        }

        bool uninstallRows = true;
        // Live time of the running step, and of the whole wait, so that a long step is seen to be alive.
        readonly System.Windows.Forms.Timer stepClock = new System.Windows.Forms.Timer();
        DateTime stepSince, runSince;
        int stepCur = -2;
        string liveText = "";

        void TickStep()
        {
            if (waitingForUser)
            {
                // The sandbox is open and waits for the person: no clock and no hints, it has not stopped.
                live.Text = liveText;
                if (sandboxWork != null) SetWork(sandboxWork, EnvName + " is open: " + (requestSent ? "waiting for the " + Machine : "waiting for you"), -1);
                return;
            }
            int total = (int)(DateTime.Now - runSince).TotalSeconds;
            int secs = (int)(DateTime.Now - stepSince).TotalSeconds;
            if (stepCur >= 0 && stepCur < steps.Items.Count && steps.Items[stepCur].SubItems[1].Text.StartsWith("Running", StringComparison.Ordinal))
                steps.Items[stepCur].SubItems[1].Text = "Running " + BusyHints.Elapsed(secs);
            string hint = Vm ? null : BusyHints.For("sandbox " + liveText, total);
            live.Text = liveText + " (" + BusyHints.Elapsed(total) + ")" + (hint != null ? "  " + hint : "");
            if (sandboxWork != null) SetWork(sandboxWork, "Testing in " + EnvName + ": " + liveText, -1);
        }

        Work sandboxWork;

        void StopClock()
        {
            stepClock.Stop();
            stepCur = -2;
            Work w = sandboxWork;
            sandboxWork = null;
            if (w != null) EndWork(w);
        }

        // The person cancelled the wait.
        void Stopped()
        {
            if (sandboxWork == null) return;
            StopClock();
            // In Wait mode, tell the sandbox to finish too, so it does not sit open until its own time limit.
            if (waitingForUser && !requestSent && run != null)
            {
                try { SandboxRequests.WriteFinish(run.ResultsFolder, requestId + 1); requestId++; requestSent = true; }
                catch (Exception) { }
            }
            waitingForUser = false;
            waitPanel.Visible = false;
            showVm.Visible = false;
            bool vm = runEnv != null && runEnv.Kind == TestEnvKind.HyperV;
            live.Text = vm ? "Stopped the test. The virtual machine is being turned off."
                : "Stopped waiting for the test. Close the Windows Sandbox window if it is still open.";
            UpdateButtons();
            if (vm)
            {
                StopEnvironment(null);
                ShowResult(ResultKind.Info, "Cancelled: the Hyper-V test.", "The virtual machine is turned off and reverted as set in Settings > Hyper-V.");
            }
            else ShowResult(ResultKind.Info, "Cancelled: the Windows Sandbox test.", "PackVice stopped waiting. Close the Windows Sandbox window yourself if it is still open.");
        }

        // Off the window thread: record first, then stop, because stopping a virtual machine takes a while.
        void StopEnvironment(SandboxReport rep)
        {
            ITestEnvironment env = runEnv;
            TestEnvRun r = run;
            SandboxOptions o = runOptions;
            string fingerprint = runFingerprint;
            bool other = otherUninstall;
            if (env == null || r == null) return;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                if (rep != null && o != null && !o.Discover && fingerprint != null)
                    TestRecorder.TrySave(rep, o, fingerprint, env.Kind, other, SafeLog);
                try { env.Stop(r); }
                catch (Exception ex) { SafeLog("Could not stop " + env.Title + ": " + ex.Message); }
            });
        }

        void ResetSteps(bool withUninstall)
        {
            uninstallRows = withUninstall;
            for (int i = 0; i < steps.Items.Count; i++)
            {
                steps.Items[i].SubItems[1].Text = i >= 2 && !withUninstall ? "Skipped" : "Waiting";
                for (int c = 2; c < steps.Columns.Count; c++) steps.Items[i].SubItems[c].Text = "";
            }
        }

        static int StepIndex(string step)
        {
            switch (step)
            {
                case "install": return 0;
                case "detect-install": return 1;
                case "arp-after": return 2;
                case "uninstall": return 2;
                case "detect-uninstall": return 3;
                case "arp-after-uninstall": return 4;
                case "logs":
                case "done": return 4;
            }
            return -1;
        }

        void ShowLive(SandboxLive l)
        {
            if (runMode == UninstallMode.Wait && l.IsWaiting) { EnterWaiting(l); return; }
            if (waitingForUser)
            {
                // The sandbox left the waiting state: an attempt runs, or the test is ending.
                waitingForUser = false;
                requestSent = false;
                waitUninstall.Enabled = waitFinish.Enabled = false;
                if (l.Attempt > 0 && l.Step == "uninstall")
                {
                    waitResult.Text = "Uninstalling in the " + Machine + (l.Attempt > 1 ? " (attempt " + l.Attempt.ToString(CultureInfo.InvariantCulture) + ")" : "") + "...";
                    waitResult.Visible = true;
                    ClearAttemptRows(l.Attempt);
                }
                else if (l.Step == "logs" || l.Step == "done")
                {
                    waitResult.Text = "Finishing. Collecting the logs...";
                    waitResult.Visible = true;
                }
                stepSince = DateTime.Now;
            }
            liveText = l.Text + (l.Step == "done" ? "." : "...");
            live.Text = liveText;
            int cur = StepIndex(l.Step);
            if (cur != stepCur) { stepCur = cur; stepSince = DateTime.Now; }
            if (!stepClock.Enabled && l.Step != "done") { stepClock.Interval = 1000; stepClock.Start(); }
            for (int i = 0; i < steps.Items.Count; i++)
            {
                if (i >= 2 && !uninstallRows) continue;
                if (i >= 2 && runMode == UninstallMode.Wait && (l.Step == "logs" || l.Step == "done")) continue;
                string state = i < cur ? "Done" : (i == cur && l.Step != "arp-after" ? "Running" : "Waiting");
                steps.Items[i].SubItems[1].Text = state == "Running" ? "Running " + BusyHints.Elapsed((int)(DateTime.Now - stepSince).TotalSeconds) : state;
            }
            TickStep();
        }

        void Finish(SandboxReport rep)
        {
            if (sandboxWork == null && report == rep) return;
            report = rep;
            StopClock();
            showVm.Visible = false;
            StopEnvironment(rep);
            SandboxVerdict v = rep.Verdict(pkg != null ? pkg.ReturnCodes : null);
            ShowReport(rep, v);
            Usage.Count(v.IsPass ? UsageCounters.SandboxPassed : UsageCounters.SandboxFailed);
            bool vm = runEnv != null && runEnv.Kind == TestEnvKind.HyperV;
            string text = (vm ? "Hyper-V" : "Sandbox") + " test: " + v.Headline.ToLowerInvariant() + ".";
            Log(text);
            if (Host != null) Host.Note(text);
            string first = v.Problems.Count > 0 ? v.Problems[0] : v.Warnings.Count > 0 ? v.Warnings[0] : rep.Closed ? "The Windows Sandbox window was closed before you finished." : "";
            ShowResult(v.Outcome == SandboxOutcome.Passed ? ResultKind.Done : v.Outcome == SandboxOutcome.PassedWithWarnings ? ResultKind.Info : ResultKind.Failed, text, first);
        }

        void ClearReport()
        {
            verdict.Visible = false;
            problemsText.Visible = false;
            fixPanel.Visible = false;
            testAgain.Visible = false;
            saveDoc.Visible = false;
            arp.Items.Clear();
            logs.Items.Clear();
            FitRows(arp, 2);
            FitRows(logs, 1);
            UpdateButtons();
        }

        void ShowReport(SandboxReport rep, SandboxVerdict v)
        {
            verdict.Text = v.Headline;
            verdict.Visible = true;
            Theme t = Theme;
            if (t != null) verdict.ForeColor = v.Outcome == SandboxOutcome.Passed ? t.OkFg : v.Outcome == SandboxOutcome.PassedWithWarnings ? t.WarnFg : t.ErrFg;
            StringBuilder sb = new StringBuilder();
            foreach (string p in v.Problems) sb.Append(p).Append("\r\n");
            foreach (string w in v.Warnings) sb.Append(w).Append("\r\n");
            foreach (string n in v.Notes) sb.Append(n).Append("\r\n");
            problemsText.Text = sb.ToString().TrimEnd();
            problemsText.Visible = sb.Length > 0;
            // One list: while the test runs it shows the progress, and when it ends the same rows hold the result.
            bool uninstallRan = rep.Step("uninstall") != null;
            FillSteps(rep, false);
            FillArp(rep, uninstallRan);
            logs.Items.Clear();
            foreach (string l in rep.Logs)
            {
                ListViewItem it = new ListViewItem(l);
                it.Tag = l;
                logs.Items.Add(it);
            }
            FitRows(arp, 2);
            FitRows(logs, 1);
            live.Text = rep.Done ? "The test is done." : rep.Closed ? "The Windows Sandbox window was closed before the test was finished." : "The test did not finish.";
            testAgain.Visible = true;
            docReport = rep;
            docVerdict = v;
            saveDoc.Visible = true;
            waitPanel.Visible = false;
            waitingForUser = false;
            ShowFix(rep, uninstallRan || (pkg != null && !string.IsNullOrEmpty(pkg.UninstallCommand)));
            UpdateButtons();
        }

        void SaveDocumentation()
        {
            DocumentationUi.Save(this, pkg, docReport, docVerdict, delegate (List<string> files)
            {
                ShowDone("Saved the documentation.", files[0], OpenFolderAction(files[0], "Show the file"));
            }, Error);
        }

        // The four rows of the step list from a report. waiting: the sandbox waits for the person, so the uninstall rows say so.
        void FillSteps(SandboxReport rep, bool waiting)
        {
            List<ReturnCode> codes = pkg != null ? pkg.ReturnCodes : null;
            string[] names = { "install", "detect-install", "uninstall", "detect-uninstall" };
            bool uninstallRan = rep.Step("uninstall") != null;
            for (int i = 0; i < names.Length && i < steps.Items.Count; i++)
            {
                SandboxStep s = rep.Step(names[i]);
                ListViewItem row = steps.Items[i];
                row.SubItems[0].Text = StepNames[i];
                if (s == null)
                {
                    row.SubItems[1].Text = i >= 2 && !uninstallRan ? (waiting ? (i == 2 ? "Your turn" : "Waiting") : "Skipped") : "Not run";
                    for (int c = 2; c < steps.Columns.Count; c++) row.SubItems[c].Text = "";
                    continue;
                }
                string code = "", meaning;
                if (s.IsDetect) meaning = s.Detected == true ? "Detected" : "Not detected";
                else if (s.TimedOut) meaning = "Stopped after the time limit";
                else if (s.ExitCode.HasValue)
                {
                    code = s.ExitCode.Value.ToString(CultureInfo.InvariantCulture);
                    meaning = SandboxReport.Meaning(s.ExitCode.Value, codes);
                }
                else meaning = "No exit code";
                if (s.IsDetect && s.ExitCode.HasValue) code = s.ExitCode.Value.ToString(CultureInfo.InvariantCulture);
                if (s.Attempt > 1) row.SubItems[0].Text = StepNames[i] + " (attempt " + s.Attempt.ToString(CultureInfo.InvariantCulture) + ")";
                row.SubItems[1].Text = "Done";
                row.SubItems[2].Text = code;
                row.SubItems[3].Text = meaning;
                row.SubItems[4].Text = s.Seconds > 0 ? s.Seconds.ToString("0", CultureInfo.InvariantCulture) : "";
            }
        }

        void FillArp(SandboxReport rep, bool uninstallRan)
        {
            Theme t = Theme;
            arp.Items.Clear();
            foreach (SandboxArpEntry e in rep.ArpNew)
            {
                bool left = rep.ArpLeft.Exists(delegate (SandboxArpEntry x) { return x.KeyPath == e.KeyPath && x.View32 == e.View32; });
                string after = !uninstallRan ? "" : left ? "Left behind" : "Removed";
                ListViewItem it = new ListViewItem(new string[] { e.DisplayName ?? "", e.DisplayVersion ?? "", after, e.KeyPath });
                if (left && t != null) it.ForeColor = t.WarnFg;
                it.Tag = e;
                arp.Items.Add(it);
            }
            FitRows(arp, 2);
        }

        // --- Wait mode: the app is installed and the sandbox waits ---

        void ClearAttemptRows(int attempt)
        {
            for (int i = 2; i < steps.Items.Count && i < 4; i++)
            {
                steps.Items[i].SubItems[0].Text = attempt > 1 ? StepNames[i] + " (attempt " + attempt.ToString(CultureInfo.InvariantCulture) + ")" : StepNames[i];
                for (int c = 2; c < steps.Columns.Count; c++) steps.Items[i].SubItems[c].Text = "";
            }
        }

        // The status says "waiting-uninstall": the install and the detection are done, or an attempt has ended.
        void EnterWaiting(SandboxLive l)
        {
            SandboxReport rep = run != null ? SandboxResults.Read(run.ResultsFolder) : new SandboxReport();
            waitAttempt = l.Attempt;
            waitingForUser = true;
            requestSent = false;
            stepCur = -2;
            liveText = l.Attempt > 0 ? "Attempt " + l.Attempt.ToString(CultureInfo.InvariantCulture) + " is done. The sandbox waits for you" : "The app is installed. The sandbox waits for you";
            live.Text = liveText;
            bool ran = rep.Step("uninstall") != null;
            FillSteps(rep, true);
            FillArp(rep, ran);
            UpdateButtons();
            ShowWaitPanel(rep, ran);
            TickStep();
        }

        void ShowWaitPanel(SandboxReport rep, bool ran)
        {
            List<ReturnCode> codes = pkg != null ? pkg.ReturnCodes : null;
            string packageCommand = pkg != null ? (pkg.UninstallCommand ?? "") : "";
            waitChoices = new List<UninstallChoice>();
            if (packageCommand.Trim().Length > 0)
            {
                UninstallChoice own = new UninstallChoice();
                own.Entry = new SandboxArpEntry();
                own.Entry.DisplayName = "The uninstall command of the package";
                own.Command = packageCommand.Trim();
                own.Note = "";
                waitChoices.Add(own);
            }
            foreach (UninstallChoice c in SandboxFix.Choices(rep, false)) waitChoices.Add(c);
            pickQuiet = true;
            waitPick.Items.Clear();
            foreach (UninstallChoice c in waitChoices) waitPick.Items.Add(c.Label);
            waitPick.Visible = waitChoices.Count > 1;
            if (!waitCommandSet)
            {
                // After an attempt that left an entry behind, the command for that entry is the one to try next.
                int first = ran && rep.ArpLeft.Count > 0 && waitChoices.Count > 1 && packageCommand.Trim().Length > 0 ? 1 : 0;
                if (waitChoices.Count > 0) waitPick.SelectedIndex = first;
                waitCommand.Text = waitChoices.Count > 0 ? waitChoices[first].Command : "";
                waitCommandSet = false;
            }
            pickQuiet = false;
            SandboxStep install = rep.Step("install");
            bool installOk = install != null && !install.TimedOut && install.ExitCode.HasValue
                && SandboxReport.KindOf(install.ExitCode.Value, codes) != ReturnCodeKind.Failed && SandboxReport.KindOf(install.ExitCode.Value, codes) != ReturnCodeKind.Retry;
            waitText.Text = installOk
                ? "Open the Apps list, the Start menu and the files in the " + Window + ". When you are ready, uninstall from here. You can change the command and try again."
                : "The install did not end well (see the list above). You can still look around in the " + Window + ", then finish, or try an uninstall command.";
            waitNote.Text = waitChoices.Count > 1 ? "Pick a command from the new uninstall entries, or write your own." : "";
            waitNote.Visible = waitNote.Text.Length > 0;
            if (ran)
            {
                SandboxStep u = rep.Step("uninstall");
                SandboxStep after = rep.StepFor("detect-uninstall", u.Attempt);
                StringBuilder sb = new StringBuilder();
                sb.Append("Attempt ").Append(waitAttempt > 0 ? waitAttempt : 1).Append(": ");
                bool bad = false;
                if (u.TimedOut) { sb.Append("stopped after the time limit."); bad = true; }
                else if (u.ExitCode.HasValue)
                {
                    sb.Append("exit code ").Append(u.ExitCode.Value.ToString(CultureInfo.InvariantCulture)).Append(" (").Append(SandboxReport.Meaning(u.ExitCode.Value, codes)).Append(").");
                    ReturnCodeKind k = SandboxReport.KindOf(u.ExitCode.Value, codes);
                    if (k == ReturnCodeKind.Failed || k == ReturnCodeKind.Retry) bad = true;
                }
                else { sb.Append("no exit code."); bad = true; }
                if (after != null) sb.Append(after.Detected == true ? " The detection rule still finds the app." : " The detection rule no longer finds the app.");
                if (after != null && after.Detected == true) bad = true;
                if (rep.ArpLeft.Count > 0)
                {
                    List<string> names = new List<string>();
                    foreach (SandboxArpEntry e in rep.ArpLeft) names.Add(string.IsNullOrEmpty(e.DisplayName) ? e.KeyPath : e.DisplayName);
                    sb.Append(" Left behind: ").Append(string.Join(", ", names.ToArray())).Append(".");
                    bad = true;
                }
                else if (rep.ArpNew.Count > 0) sb.Append(" Nothing is left behind.");
                waitResult.Text = sb.ToString();
                Theme t = Theme;
                if (t != null) waitResult.ForeColor = bad ? t.WarnFg : t.OkFg;
                waitResult.Visible = true;
            }
            else waitResult.Visible = false;
            waitUninstall.Text = ran ? "Uninstall again" : "Uninstall now";
            waitFinish.Text = ran ? "Finish" : "Finish without uninstall";
            waitPanel.Visible = true;
            UpdateButtons();
        }

        void PickWaitChoice()
        {
            if (pickQuiet) return;
            int i = waitPick.SelectedIndex;
            if (i < 0 || i >= waitChoices.Count) return;
            waitCommand.Text = waitChoices[i].Command;
            waitCommandSet = true;
            waitNote.Text = string.IsNullOrEmpty(waitChoices[i].Note) ? "" : waitChoices[i].Note + " Guessed from the uninstall entry. Test it.";
            waitNote.Visible = waitNote.Text.Length > 0;
        }

        bool SandboxOpen { get { return run != null && runEnv != null && watch != null && !watch.IsFinished; } }

        void SendUninstall()
        {
            if (!SandboxOpen || !waitingForUser || requestSent) return;
            string command = waitCommand.Text.Trim();
            long id = requestId + 1;
            string prepared = SandboxScripts.PrepareCommand(command, "uninstall-msi-" + id.ToString(CultureInfo.InvariantCulture) + ".log");
            string why = SandboxRequests.CheckCommand(prepared);
            if (why != null)
            {
                waitResult.Text = why;
                waitResult.Visible = true;
                return;
            }
            try { SandboxRequests.WriteUninstall(run.ResultsFolder, id, prepared); }
            catch (Exception ex) { Error(ex); return; }
            requestId = id;
            requestSent = true;
            if (runOptions != null && command != (runOptions.Package.UninstallCommand ?? "").Trim()) otherUninstall = true;
            waitResult.Text = "Sent to the " + Machine + ". The uninstall starts in a moment.";
            waitResult.Visible = true;
            Log("Uninstall in the " + Machine + ": " + command);
            UpdateButtons();
        }

        void SendFinish()
        {
            if (!SandboxOpen || !waitingForUser || requestSent) return;
            long id = requestId + 1;
            try { SandboxRequests.WriteFinish(run.ResultsFolder, id); }
            catch (Exception ex) { Error(ex); return; }
            requestId = id;
            requestSent = true;
            waitResult.Text = "Finishing. The " + Machine + " collects the logs...";
            waitResult.Visible = true;
            Log("Finish requested in the " + Machine + ".");
            UpdateButtons();
        }

        // --- the fix for the uninstall ---

        void ShowFix(SandboxReport rep, bool uninstallRan)
        {
            if (!SandboxFix.Needed(rep, uninstallRan)) { fixPanel.Visible = false; return; }
            fixChoices = SandboxFix.Choices(rep, uninstallRan);
            fixPick.Items.Clear();
            foreach (UninstallChoice c in fixChoices) fixPick.Items.Add(c.Label);
            fixPick.Visible = fixChoices.Count > 1;
            if (rep.ArpLeft.Count > 0)
            {
                List<string> names = new List<string>();
                foreach (SandboxArpEntry e in rep.ArpLeft) names.Add(string.IsNullOrEmpty(e.DisplayName) ? e.KeyPath : e.DisplayName);
                fixText.Text = "The uninstall left " + string.Join(", ", names.ToArray()) + " behind. This is a silent uninstall command for it. Change it if you need to, then test again.";
            }
            else fixText.Text = "The package has no uninstall command. This is a silent uninstall command from the new uninstall entries. Change it if you need to, then test again.";
            if (fixChoices.Count > 0) fixPick.SelectedIndex = 0;
            else
            {
                fixCommand.Text = "";
                fixNote.Text = "PackVice could not make a silent uninstall command from these entries. Write one, or use a script.";
            }
            fixPanel.Visible = true;
        }

        void ShowChoice()
        {
            int i = fixPick.SelectedIndex;
            if (i < 0 || i >= fixChoices.Count) return;
            fixCommand.Text = fixChoices[i].Command;
            fixNote.Text = (fixChoices[i].Note ?? "") + " Guessed from the uninstall entry. Test it.";
            UpdateButtons();
        }

        // The uninstall command for the test: the command of the package first, then the one for what it leaves behind.
        string FixedCommand(bool forPackage)
        {
            string fixIt = fixCommand.Text.Trim();
            string current = uninstall.Text.Trim();
            if (report != null && report.ArpLeft.Count == 0) return fixIt;
            // A wrapped MSI runs this command itself when it is removed, so it stands alone there.
            if (forPackage && from == PageIds.BuildMsi) return fixIt;
            return SandboxFix.Chain(current, fixIt);
        }

        void TestWithFix()
        {
            string cmd = FixedCommand(false);
            if (cmd.Length == 0) return;
            uninstall.Text = cmd;
            if (uninstallMode.SelectedIndex == (int)UninstallMode.None) uninstallMode.SelectedIndex = (int)UninstallMode.Right;
            Log("Testing again with the uninstall command: " + cmd);
            Start();
        }

        void UseFix()
        {
            if (pkg == null) return;
            string cmd = FixedCommand(true);
            if (cmd.Length == 0) return;
            uninstall.Text = cmd;
            pkg.UninstallCommand = cmd;
            Log("The uninstall command of the package is now: " + cmd);
            if (from == null)
            {
                if (Host != null) Host.Note("The uninstall command is updated.");
                return;
            }
            AppPackage p = BuildPackage().Clone();
            p.UninstallCommand = cmd;
            string action = from == PageIds.BuildMsi ? HandoffActions.UninstallUpdate : HandoffActions.Prefill;
            if (!Go(from, Handoff.ForPackage(action, p))) Log("That page is not available in this build.");
        }

        // --- report actions ---

        void UpdateButtons()
        {
            bool entry = arp.SelectedItems.Count > 0;
            useRule.Enabled = entry && pkg != null;
            useUninstall.Enabled = entry && pkg != null;
            entryHint.Visible = !entry;
            waitUninstall.Enabled = waitingForUser && !requestSent && waitCommand.Text.Trim().Length > 0;
            waitFinish.Enabled = waitingForUser && !requestSent;
            bool cmd = fixCommand.Text.Trim().Length > 0;
            fixTest.Enabled = cmd && (watch == null || watch.IsFinished);
            fixUse.Enabled = cmd && pkg != null;
            testAgain.Enabled = watch == null || watch.IsFinished;
            handBack.Visible = from != null;
            handBack.Enabled = pkg != null;
            if (from != null)
            {
                PageInfo pi = PageRegistry.Find(from);
                handBack.Text = "Hand the package back to " + (pi != null ? pi.Title : "the page");
            }
            openLog.Enabled = logs.SelectedItems.Count > 0;
            openInLogVice.Enabled = logs.SelectedItems.Count > 0 && LogViceLink.Find() != null;
            openFolder.Enabled = run != null;
        }

        SandboxArpEntry SelectedEntry()
        {
            return arp.SelectedItems.Count > 0 ? arp.SelectedItems[0].Tag as SandboxArpEntry : null;
        }

        void UseAsRule()
        {
            SandboxArpEntry e = SelectedEntry();
            if (e == null || pkg == null) return;
            string note;
            AppRule r = InstalledAppRules.Detection(e.ToInstalledApp(), out note);
            if (r == null) return;
            pkg.Detection.Clear();
            pkg.Detection.Add(r);
            ShowRules();
            Log("The detection rule is now: " + RuleSummary(r));
            if (Host != null) Host.Note("The detection rule is replaced.");
        }

        void UseAsUninstall()
        {
            SandboxArpEntry e = SelectedEntry();
            if (e == null || pkg == null) return;
            string note;
            string cmd = UninstallGuess.For(e.ToInstalledApp(), out note);
            if (cmd == null) { Log(note); return; }
            uninstall.Text = cmd;
            pkg.UninstallCommand = cmd;
            Log("The uninstall command is now: " + cmd + (note != null ? " (" + note + ")" : ""));
        }

        void HandBack()
        {
            if (from == null || pkg == null) return;
            AppPackage p = BuildPackage().Clone();
            if (!Go(from, Handoff.ForPackage(HandoffActions.Prefill, p))) Log("That page is not available in this build.");
        }

        void OpenSelectedLog()
        {
            if (logs.SelectedItems.Count == 0 || report == null) return;
            string path = report.LogPath((string)logs.SelectedItems[0].Tag);
            string err = LocalUi.OpenFolder(path);
            if (err != null) Log("Could not open the log: " + err);
        }

        void OpenInLogVice()
        {
            if (logs.SelectedItems.Count == 0 || report == null) return;
            string exe = LogViceLink.Find();
            if (exe == null) { Log("LogVice was not found."); return; }
            try { LogViceLink.Open(exe, report.LogPath((string)logs.SelectedItems[0].Tag)); }
            catch (Exception ex) { Error(ex); }
        }

        void OpenResults()
        {
            if (run == null) return;
            string err = LocalUi.OpenFolder(run.ResultsFolder);
            if (err != null) Log("Could not open the folder: " + err);
        }

        // --- commands and screenshots ---

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Start the sandbox test", "Install and uninstall in the chosen test environment", delegate { Start(); }));
            l.Add(new PageCommand("Check Windows Sandbox again", "Or Hyper-V, when it is chosen: is it ready?", delegate { CheckEnvironment(); }));
            PageCommand copy = new PageCommand("Copy the command that turns on Windows Sandbox", SandboxCheck.EnableCommand, delegate { Menus.Copy(SandboxCheck.EnableCommand); });
            l.Add(copy);
            PageCommand folder = new PageCommand("Open the results folder", "Of the last test", delegate { OpenResults(); });
            folder.Enabled = run != null;
            l.Add(folder);
            return l;
        }

        // --select report (the default): the wrapper that left an entry behind, with the fix. clean: a test that passed.
        // entry: the same report with an entry selected. running: a test in progress. waiting: Wait mode, installed, the
        // panel shown. attempt: Wait mode after one uninstall that left an entry behind. noun: Do not uninstall, the report.
        // hyperv: the form with a Hyper-V machine chosen.
        public override void Shot(ShotRequest r)
        {
            string sel = r == null ? null : r.Select;
            AppPackage p = new AppPackage();
            p.Name = "Example Notes";
            p.SourceFolder = @"C:\Packages\Example Notes";
            p.SetupFile = "ExampleNotes.msi";
            p.InstallCommand = "msiexec /i \"ExampleNotes.msi\" /qn /norestart";
            p.UninstallCommand = "msiexec /x {6F1C2A40-5B7D-4E19-9A3C-0D8E1F2B3C4D} /qn /norestart";
            p.Detection.Add(AppRule.MsiCode("{6F1C2A40-5B7D-4E19-9A3C-0D8E1F2B3C4D}"));
            Handoff h = Handoff.ForPackage(HandoffActions.Test, p);
            h.From = PageIds.IntunePackage;
            Receive(h);
            ShowStatus(true, "Windows Sandbox is ready.", null);
            loadingChoice = true;
            if (testIn.Items.Count < 2) testIn.Items.Add("Hyper-V: Win11-Test (Clean)");
            else testIn.Items[1] = "Hyper-V: Win11-Test (Clean)";
            testIn.SelectedIndex = sel == "hyperv" ? 1 : 0;
            loadingChoice = false;
            ShowKind();
            if (sel == "hyperv")
            {
                ShowStatus(true, "Hyper-V: Win11-Test (Clean) is ready.", null);
                return;
            }
            if (sel == "running")
            {
                ResetSteps(true);
                steps.Items[0].SubItems[1].Text = "Done";
                steps.Items[0].SubItems[2].Text = "0";
                steps.Items[0].SubItems[3].Text = "success";
                steps.Items[0].SubItems[4].Text = "38";
                steps.Items[1].SubItems[1].Text = "Running";
                steps.Items[1].SubItems[1].Text = "Running 7 s";
                live.Text = "Checking the detection rule... (1 min 12 s)";
                ShotBusy(start, "Testing in Windows Sandbox: checking the detection rule...", -1);
                return;
            }
            SandboxReport rep = new SandboxReport();
            rep.Valid = true;
            rep.Done = sel != "waiting" && sel != "attempt";
            rep.Steps.Add(DemoStep("install", 0, 38));
            rep.Steps.Add(DemoDetect("detect-install", true));
            if (sel != "waiting" && sel != "noun")
            {
                SandboxStep un = DemoStep("uninstall", 0, 21);
                SandboxStep after = DemoDetect("detect-uninstall", false);
                if (sel == "attempt") un.Attempt = after.Attempt = 1;
                rep.Steps.Add(un);
                rep.Steps.Add(after);
            }
            SandboxArpEntry wrapper = DemoEntry("Example Notes", "4.2.0", "{0B5E6C02-1D4A-4F6B-8C7E-3A9D2F1E5B70}", "{0B5E6C02-1D4A-4F6B-8C7E-3A9D2F1E5B70}", "MsiExec.exe /X{0B5E6C02-1D4A-4F6B-8C7E-3A9D2F1E5B70}");
            SandboxArpEntry inner = DemoEntry("Example Notes 4.2", "4.2", "Example Notes", null, "\"C:\\Program Files\\Example Notes\\Uninstall.exe\"");
            rep.ArpNew.Add(wrapper);
            rep.ArpNew.Add(inner);
            if (sel != "clean" && sel != "waiting" && sel != "noun") rep.ArpLeft.Add(inner);
            else if (sel == "clean") rep.ArpNew.Remove(inner);
            rep.Logs.Add(@"logs\install-msi.log");
            if (sel != "waiting" && sel != "noun") rep.Logs.Add(@"logs\uninstall-msi.log");
            if (sel == "waiting" || sel == "attempt")
            {
                rep.Mode = "wait";
                runMode = UninstallMode.Wait;
                uninstallRows = true;
                uninstallMode.SelectedIndex = (int)UninstallMode.Wait;
                waitingForUser = true;
                waitAttempt = sel == "attempt" ? 1 : 0;
                report = null;
                liveText = sel == "attempt" ? "Attempt 1 is done. The sandbox waits for you" : "The app is installed. The sandbox waits for you";
                live.Text = liveText;
                ShotBusy(start, "Windows Sandbox is open: waiting for you", -1, waitPanel);
                FillSteps(rep, true);
                FillArp(rep, sel == "attempt");
                ShowWaitPanel(rep, sel == "attempt");
                ScrollToReport();
                return;
            }
            if (sel == "noun")
            {
                rep.Mode = "none";
                runMode = UninstallMode.None;
                uninstallMode.SelectedIndex = (int)UninstallMode.None;
                ResetSteps(false);
            }
            report = rep;
            ShowReport(rep, rep.Verdict(p.ReturnCodes));
            if (sel == "entry" && arp.Items.Count > 0) arp.Items[arp.Items.Count - 1].Selected = true;
            // The picture shows the report, not the form above it. --select top keeps the form.
            if (sel != "top") ScrollToReport();
        }

        void ScrollToReport()
        {
            try
            {
                cards.PerformLayout();
                Body.PerformLayout();
                Body.ScrollControlIntoView(arp);
                Body.AutoScrollPosition = new Point(0, Math.Max(0, live.Parent.Parent.Top - Dpi.S(30)));
            }
            catch (Exception) { }
        }

        static SandboxArpEntry DemoEntry(string name, string version, string key, string code, string uninstallString)
        {
            SandboxArpEntry e = new SandboxArpEntry();
            e.DisplayName = name;
            e.DisplayVersion = version;
            e.Publisher = "Example Software";
            e.KeyPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\" + key;
            e.ProductCode = code;
            e.UninstallString = uninstallString;
            return e;
        }

        static SandboxStep DemoDetect(string name, bool found)
        {
            SandboxStep s = new SandboxStep();
            s.Name = name;
            s.Detected = found;
            s.ExitCode = found ? 0 : 1;
            return s;
        }

        static SandboxStep DemoStep(string name, int code, int seconds)
        {
            SandboxStep s = new SandboxStep();
            s.Name = name;
            s.ExitCode = code;
            s.StartedUtc = new DateTime(2026, 12, 15, 10, 0, 0, DateTimeKind.Utc);
            s.EndedUtc = s.StartedUtc.Value.AddSeconds(seconds);
            return s;
        }
    }
}

namespace PackVice
{
    using System;
    using System.Drawing;
    using System.Windows.Forms;

    // The sections of a page, each as a title above a card, like Publish to Intune.
    internal sealed class CardStack : TableLayoutPanel
    {
        public CardStack()
        {
            ColumnCount = 1;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Dock = DockStyle.Top;
            Margin = new Padding(0);
        }

        // Adds a title and a card, and returns the grid to fill. The card follows the height of the grid.
        public FieldGrid Section(string title)
        {
            FieldGrid g = new FieldGrid();
            SectionTitle st = new SectionTitle(title);
            st.Dock = DockStyle.Fill;
            st.Margin = new Padding(0, Dpi.S(6), 0, 0);
            CardPanel card = new CardPanel();
            card.Padding = new Padding(Dpi.S(18), Dpi.S(12), Dpi.S(18), Dpi.S(12));
            card.Dock = DockStyle.Fill;
            card.Margin = new Padding(0, 0, 0, Dpi.S(8));
            g.Dock = DockStyle.Top;
            card.Controls.Add(g);
            g.SizeChanged += delegate { card.Height = g.Height + Dpi.S(24); };
            card.Height = g.Height + Dpi.S(24);
            Controls.Add(st);
            Controls.Add(card);
            return g;
        }

        // The grids in a card take the colour of the card, not the colour of the page.
        public void Recolor(Color back)
        {
            foreach (Control c in Controls) if (c is CardPanel) PaintCard(c, back);
        }

        static void PaintCard(Control parent, Color back)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is TableLayoutPanel || c is FlowLayoutPanel || c is Label || c is CheckBox || c is Panel && !(c is FluentControl) && c.GetType() == typeof(Panel)) c.BackColor = back;
                if (c.Controls.Count > 0 && !(c is ListView) && !(c is ComboBox)) PaintCard(c, back);
            }
        }
    }
}
