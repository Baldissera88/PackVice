using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PackVice
{
    // Publish to Intune: one scrolling page of cards, and a progress view while the upload runs.
    public sealed class PublishPage : ToolPage
    {
        public override string Id { get { return PageIds.Publish; } }
        public override string Title { get { return "Publish to Intune"; } }
        public override string Hint { get { return "Upload a package to Intune as a new app, an update or a replacement."; } }

        static readonly string[] RestartLabels = { "Based on the return codes", "The app may restart the PC", "Do nothing", "Intune restarts the PC" };

        // The lists (return codes, rules, assignments) live here; the text boxes are read by Collect.
        AppPackage pkg = new AppPackage();
        IntuneWinInfo info;
        string mode = HandoffActions.PublishNew;
        string targetId, targetName;
        bool loading;

        readonly TableLayoutPanel formStack = new TableLayoutPanel();
        readonly TableLayoutPanel progressStack = new TableLayoutPanel();

        // Package
        TextBox txtWin, txtSrc, txtSetup;
        Label lblFacts;
        // App information
        TextBox txtName, txtPublisher, txtVersion, txtDesc, txtInfoUrl, txtPrivacyUrl, txtDeveloper, txtOwner, txtNotes, txtLogo;
        PictureBox picLogo;
        // Program
        TextBox txtInstall, txtUninstall, txtMinutes;
        ComboBox cmbContext, cmbRestart;
        CheckBox chkUninstall;
        ListView lstCodes;
        // Requirements and detection
        CheckBox chkX64, chkX86, chkArm64;
        ComboBox cmbWindows;
        List<string> windowsValues;
        ListView lstReq, lstDet;
        Button btnTest;
        // Assignments and mode
        ListView lstAssign;
        Segmented segMode;
        Label lblTarget, lblProblem;
        Button btnPick;
        ComboBox cmbSupersede;
        CheckBox chkAssign;
        FlatButton btnPublish;

        // Progress view
        Label lblRunTitle, lblRunStatus;
        StepList stepList;
        PercentBar bar;
        Button btnCancel, btnOpen, btnSave, btnAnother, btnDelete, btnRetry, btnBack, btnDoc;
        bool publishing;
        CancellationTokenSource cts;
        // The work that the busy strip shows, and what Intune is waited for: the words and the seconds are made once a second.
        Work pubWork;
        string pubWhat;
        PublishStep waitStep = PublishStep.Done;
        DateTime waitStarted;
        int pubPercent = -1;
        string pubProgress = "";
        string runIntro = "";
        bool cancelling;
        readonly System.Windows.Forms.Timer waitClock = new System.Windows.Forms.Timer();
        IntunePublisher publisher;
        PublishResult lastResult;
        string failedAppId;
        bool firstShow = true;

        public PublishPage()
        {
            Build();
            SignInState.Changed += OnSignInChanged;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) SignInState.Changed -= OnSignInChanged;
            base.Dispose(disposing);
        }

        void OnSignInChanged(object sender, EventArgs e)
        {
            try
            {
                if (IsDisposed) return;
                if (IsHandleCreated) BeginInvoke((MethodInvoker)Changed); else Changed();
            }
            catch (Exception) { }
        }

        // ---------- building ----------

        TextBox T(string value)
        {
            TextBox t = Ui.Text(value);
            t.TextChanged += delegate { if (!loading) Changed(); };
            return t;
        }

        static void InitStack(TableLayoutPanel s)
        {
            s.ColumnCount = 1;
            s.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            s.AutoSize = true;
            s.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            s.Dock = DockStyle.Top;
            s.Margin = new Padding(0);
        }

        static void AddCard(TableLayoutPanel stack, string title, FieldGrid g)
        {
            SectionTitle st = new SectionTitle(title);
            st.Dock = DockStyle.Fill;
            st.Margin = new Padding(0, Dpi.S(6), 0, 0);
            CardPanel card = new CardPanel();
            card.Padding = new Padding(Dpi.S(18), Dpi.S(12), Dpi.S(18), Dpi.S(12));
            card.Dock = DockStyle.Fill;
            card.Margin = new Padding(0, 0, 0, Dpi.S(8));
            g.Dock = DockStyle.Top;
            card.Controls.Add(g);
            Action fit = delegate { card.Height = g.Height + Dpi.S(24); };
            g.SizeChanged += delegate { fit(); };
            fit();
            stack.Controls.Add(st);
            stack.Controls.Add(card);
        }

        // Columns are "Title|width"; the column at fill takes what is left.
        static ListView MakeList(int height, int fill, params string[] columns)
        {
            ListView lv = new ListView();
            lv.View = System.Windows.Forms.View.Details;
            lv.FullRowSelect = true;
            lv.HideSelection = false;
            lv.MultiSelect = false;
            lv.Height = Dpi.S(height * 13 / 10);
            lv.Dock = DockStyle.Fill;
            foreach (string c in columns)
            {
                string[] parts = c.Split('|');
                lv.Columns.Add(parts[0], Dpi.S(parts.Length > 1 ? int.Parse(parts[1]) : 140));
            }
            ListKit.FillColumn(lv, fill);
            return lv;
        }

        FlowLayoutPanel Buttons(params Control[] c)
        {
            return Ui.Row(c);
        }

        void Build()
        {
            InitStack(formStack);
            InitStack(progressStack);
            progressStack.Visible = false;

            btnPublish = new FlatButton("Publish", Glyph.Upload);
            btnPublish.Primary = true;
            btnPublish.Click += delegate { StartPublish(); };
            AddHeadButton(btnPublish);

            BuildGate();

            // 1. Account
            FieldGrid g1 = new FieldGrid();
            g1.Full(new SignInStrip());
            AddCard(formStack, "Account", g1);

            // 2. Package
            FieldGrid g2 = new FieldGrid();
            txtWin = T("");
            txtWin.TextChanged += delegate { if (!loading) LoadWin(txtWin.Text.Trim()); };
            g2.Add(".intunewin file", txtWin, Ui.BrowseFile(txtWin, "Intune package (*.intunewin)|*.intunewin|All files (*.*)|*.*", false));
            lblFacts = new Label();
            lblFacts.AutoSize = true;
            lblFacts.Tag = "muted";
            lblFacts.MaximumSize = new Size(Dpi.S(900), 0);
            lblFacts.Text = "Choose a package, or make one below.";
            g2.Full(lblFacts);
            g2.Heading("Make the package from a folder");
            txtSrc = T("");
            g2.Add("Source folder", txtSrc, Ui.BrowseFolder(txtSrc));
            txtSetup = T("");
            Button browseSetup = Ui.Button("Browse...", delegate { BrowseSetup(); });
            g2.Add("Setup file", txtSetup, browseSetup);
            Button make = Ui.Button("Make .intunewin", delegate { MakePackage(); });
            g2.Add(null, Ui.Row(make));
            AddCard(formStack, "Package", g2);

            // 3. App information
            FieldGrid g3 = new FieldGrid();
            g3.Add("Blueprint", new BlueprintBar(ApplyBlueprint));
            txtName = g3.Add("Name", T(""));
            txtPublisher = g3.Add("Publisher", T(""));
            txtVersion = g3.Add("Version", T(""));
            txtDesc = g3.Add("Description", T(""));
            txtDesc.Multiline = true;
            txtDesc.AcceptsReturn = true;
            txtDesc.ScrollBars = ScrollBars.Vertical;
            txtDesc.Height = Dpi.S(78);
            txtInfoUrl = g3.Add("Information URL", T(""));
            txtPrivacyUrl = g3.Add("Privacy URL", T(""));
            txtDeveloper = g3.Add("Developer", T(""));
            txtOwner = g3.Add("Owner", T(""));
            txtNotes = g3.Add("Notes", T(""));
            txtLogo = T("");
            txtLogo.TextChanged += delegate { ShowLogo(); };
            Button chooseLogo = Ui.BrowseFile(txtLogo, "Pictures (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg", false);
            chooseLogo.Text = "Choose...";
            g3.Add("Logo", txtLogo, chooseLogo);
            picLogo = new PictureBox();
            picLogo.Size = new Size(Dpi.S(56), Dpi.S(56));
            picLogo.SizeMode = PictureBoxSizeMode.Zoom;
            g3.Add("Preview", Ui.Row(picLogo));
            AddCard(formStack, "App information", g3);

            // 4. Program
            FieldGrid g4 = new FieldGrid();
            txtInstall = g4.Add("Install command", T(""));
            txtUninstall = g4.Add("Uninstall command", T(""));
            cmbContext = g4.Add("Install for", Ui.Combo("The device (system)", "The user"));
            cmbRestart = g4.Add("Device restart", Ui.Combo(RestartLabels));
            txtMinutes = g4.Add("Maximum run time (minutes)", T("60"));
            txtMinutes.Width = Dpi.S(80);
            txtMinutes.Dock = DockStyle.Left;
            chkUninstall = g4.Add(null, Ui.Check("Allow uninstall from the Company Portal", true));
            g4.Heading("Return codes");
            lstCodes = MakeList(130, 1, "Code|120", "Meaning");
            lstCodes.DoubleClick += delegate { EditCode(); };
            g4.Full(lstCodes);
            g4.Full(Buttons(Ui.Button("Add...", delegate { AddCode(); }), Ui.Button("Edit...", delegate { EditCode(); }),
                Ui.Button("Remove", delegate { RemoveCode(); }), Ui.Button("Standard codes", delegate { pkg.ReturnCodes = AppPackage.StandardReturnCodes(); RefreshLists(); Changed(); })));
            AddCard(formStack, "Program", g4);

            // 5. Requirements
            FieldGrid g5 = new FieldGrid();
            chkX64 = Ui.Check("x64", true);
            chkX86 = Ui.Check("x86", true);
            chkArm64 = Ui.Check("Arm64", false);
            chkX64.CheckedChanged += delegate { if (!loading) Changed(); };
            chkX86.CheckedChanged += delegate { if (!loading) Changed(); };
            chkArm64.CheckedChanged += delegate { if (!loading) Changed(); };
            g5.Add("Architectures", Ui.Row(chkX64, chkX86, chkArm64));
            List<string> rel = new List<string>();
            windowsValues = new List<string>(IntuneAppJson.WindowsReleases);
            foreach (string r in windowsValues) rel.Add(IntuneAppJson.ReleaseLabel(r));
            cmbWindows = g5.Add("Minimum Windows", Ui.Combo(rel.ToArray()));
            g5.Heading("More requirements");
            g5.Note("Intune installs the app only on a PC where every rule is true.");
            lstReq = MakeList(90, 0, "Rule", "Type|90");
            lstReq.DoubleClick += delegate { EditRule(lstReq, pkg.Requirements, true); };
            g5.Full(lstReq);
            g5.Full(Buttons(Ui.Button("Add file", delegate { AddRule(pkg.Requirements, true, RuleKind.File); }),
                Ui.Button("Add registry", delegate { AddRule(pkg.Requirements, true, RuleKind.Registry); }),
                Ui.Button("Add script", delegate { AddRule(pkg.Requirements, true, RuleKind.Script); }),
                Ui.Button("Edit...", delegate { EditRule(lstReq, pkg.Requirements, true); }),
                Ui.Button("Remove", delegate { RemoveRule(lstReq, pkg.Requirements); })));
            AddCard(formStack, "Requirements", g5);

            // 6. Detection
            FieldGrid g6 = new FieldGrid();
            g6.Note("Intune uses these rules to know whether the app is installed. All of them must be true.");
            lstDet = MakeList(110, 0, "Rule", "Type|90");
            lstDet.DoubleClick += delegate { EditRule(lstDet, pkg.Detection, false); };
            g6.Full(lstDet);
            btnTest = Ui.Button("Test detection on this PC", delegate { TestDetection(); });
            btnTest.Visible = Services.DetectionScript != null;
            g6.Full(Buttons(Ui.Button("Add MSI product code", delegate { AddRule(pkg.Detection, false, RuleKind.MsiProductCode); }),
                Ui.Button("Add file", delegate { AddRule(pkg.Detection, false, RuleKind.File); }),
                Ui.Button("Add registry", delegate { AddRule(pkg.Detection, false, RuleKind.Registry); }),
                Ui.Button("Add script", delegate { AddRule(pkg.Detection, false, RuleKind.Script); }),
                Ui.Button("Edit...", delegate { EditRule(lstDet, pkg.Detection, false); }),
                Ui.Button("Remove", delegate { RemoveRule(lstDet, pkg.Detection); }),
                btnTest));
            AddCard(formStack, "Detection", g6);

            // 7. Assignments
            FieldGrid g7 = new FieldGrid();
            g7.Note("Optional. Who gets the app. Without an assignment the app is in Intune but nobody receives it.");
            lstAssign = MakeList(90, 2, "Assign to|300", "Intent|140", "Settings");
            lstAssign.DoubleClick += delegate { EditAssignment(); };
            g7.Full(lstAssign);
            g7.Full(Buttons(Ui.Button("Add...", delegate { AddAssignment(); }), Ui.Button("Edit...", delegate { EditAssignment(); }),
                Ui.Button("Remove", delegate { RemoveAssignment(); })));
            AddCard(formStack, "Assignments", g7);

            // 8. How to publish
            FieldGrid g8 = new FieldGrid();
            segMode = new Segmented("New app", "Update an app in Intune", "New app that supersedes an app");
            segMode.Changed += delegate { ModeChanged(); };
            g8.Add("Publish as", Ui.Row(segMode));
            lblTarget = new Label();
            lblTarget.AutoSize = true;
            lblTarget.Anchor = AnchorStyles.Left;
            btnPick = Ui.Button("Choose app...", delegate { PickTarget(); });
            g8.Add("App in Intune", Ui.Row(lblTarget, btnPick));
            cmbSupersede = g8.Add("Old app", Ui.Combo("Is updated by the new app", "Is replaced by the new app"));
            chkAssign = g8.Add(null, Ui.Check("Assign the app as listed above", Settings.GetBool(PrefKeys.PublishAssignByDefault, false)));
            lblProblem = new Label();
            lblProblem.AutoSize = true;
            lblProblem.MaximumSize = new Size(Dpi.S(900), 0);
            g8.Full(lblProblem);
            AddCard(formStack, "How to publish", g8);

            BuildProgress();
            Body.Controls.Add(progressStack);
            Body.Controls.Add(formStack);
            RefreshLists();
            ModeChanged();
            ShowLogo();
        }

        void BuildProgress()
        {
            FieldGrid g = new FieldGrid();
            lblRunTitle = new Label();
            lblRunTitle.Font = Fonts.UiSemibold;
            lblRunTitle.AutoSize = true;
            lblRunTitle.Margin = new Padding(0, 0, 0, 8);
            g.Full(lblRunTitle);
            stepList = new StepList();
            stepList.Dock = DockStyle.Fill;
            g.Full(stepList);
            bar = new PercentBar();
            bar.Dock = DockStyle.Fill;
            bar.Margin = new Padding(0, 8, 0, 8);
            g.Full(bar);
            lblRunStatus = new Label();
            lblRunStatus.AutoSize = true;
            lblRunStatus.MaximumSize = new Size(Dpi.S(860), 0);
            g.Full(lblRunStatus);
            btnCancel = Ui.Button("Cancel", delegate { CancelPublish(); });
            btnOpen = Ui.Primary("Open in Intune", delegate { if (lastResult != null) SignInState.OpenLink(IntuneApps.OpenInIntuneUrl(lastResult.AppId)); });
            btnSave = Ui.Button("Save to library", delegate { SaveToLibrary(); });
            btnAnother = Ui.Button("Publish another", delegate { PublishAnother(); });
            btnDelete = Ui.Button("Delete the app that was made", delegate { DeleteHalfMade(); });
            btnRetry = Ui.Primary("Try again", delegate { Retry(); });
            btnBack = Ui.Button("Back to the form", delegate { BackToForm(); });
            btnDoc = Ui.Button("Save documentation", delegate { SaveDocumentation(); });
            g.Full(Ui.Row(btnCancel, btnOpen, btnSave, btnDoc, btnAnother, btnRetry, btnDelete, btnBack));
            AddCard(progressStack, "Publishing", g);
        }

        // ---------- the test gate ----------

        readonly TableLayoutPanel gatePanel = new TableLayoutPanel();
        readonly Label gateText = new Label();
        Button btnGateTest, btnGateSkip;
        // The files inside the .intunewin, read in the background; null while reading or when it could not be read.
        List<KeyValuePair<string, string>> gateContent;
        string gateStamp, gateError;
        int gateRead;
        // The fingerprint that the person has already chosen to publish without a test.
        string gateSkipped;
        // The made-up answer of a screenshot run.
        GateResult gateShot;

        void BuildGate()
        {
            gatePanel.ColumnCount = 2;
            gatePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            gatePanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            gatePanel.AutoSize = true;
            gatePanel.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            gatePanel.Dock = DockStyle.Top;
            gatePanel.Margin = new Padding(0, 0, 0, Dpi.S(6));
            gateText.AutoSize = true;
            gateText.Font = Fonts.UiSemibold;
            gateText.Anchor = AnchorStyles.Left;
            gateText.MaximumSize = new Size(Dpi.S(620), 0);
            gatePanel.Controls.Add(gateText, 0, 0);
            btnGateTest = Ui.Button("Test now", delegate { TestNow(); });
            btnGateSkip = Ui.Button("Publish without a test", delegate { StartPublish(); });
            FlowLayoutPanel row = Ui.Row(btnGateTest, btnGateSkip);
            row.Anchor = AnchorStyles.Right;
            gatePanel.Controls.Add(row, 1, 0);
            gatePanel.Visible = false;
            formStack.Controls.Add(gatePanel);
        }

        // Path, size and time of a file, so that a package made again is read again.
        static string Stamp(string path)
        {
            try
            {
                FileInfo f = new FileInfo(path);
                return f.Exists ? path + "|" + f.Length.ToString(CultureInfo.InvariantCulture) + "|" + f.LastWriteTimeUtc.Ticks.ToString(CultureInfo.InvariantCulture) : null;
            }
            catch (Exception) { return null; }
        }

        void ReadForGate(string path)
        {
            int mine = ++gateRead;
            gateContent = null;
            gateError = null;
            gateStamp = Stamp(path);
            Dlg.Work<List<KeyValuePair<string, string>>>(this, delegate { return IntuneWinContent.Read(path, null); },
                delegate (List<KeyValuePair<string, string>> l) { if (mine == gateRead) { gateContent = l; Changed(); } },
                delegate (Exception ex) { if (mine == gateRead) { gateError = Dlg.Plain(ex); Changed(); } });
        }

        // null when there is no package yet, or while it is being read.
        GateResult CheckGate(out string fingerprint)
        {
            fingerprint = null;
            if (info == null || (gateContent == null && gateError == null)) return null;
            if (gateContent != null) fingerprint = PackageFingerprint.Compute(gateContent, Collect());
            return TestGate.Check(fingerprint, TestRecordStore.Default, Collect().Context);
        }

        // Draws the line and returns what it says, or null while there is nothing to say.
        GateResult ShowGate()
        {
            if (info == null) { gatePanel.Visible = false; return null; }
            string fingerprint;
            GateResult g = gateShot ?? CheckGate(out fingerprint);
            ShowGate(g);
            return g;
        }

        void ShowGate(GateResult g)
        {
            gatePanel.Visible = true;
            if (g == null)
            {
                gateText.Text = "Checking whether this package has been tested...";
                gateText.Tag = "muted";
            }
            else
            {
                bool passed = g.Allowed && !g.Overridden;
                gateText.Text = g.Reason;
                gateText.Tag = passed ? null : "warn";
            }
            btnGateTest.Visible = g != null && (!g.Allowed || g.Overridden);
            btnGateSkip.Visible = g != null && g.Overridden;
            btnGateSkip.Enabled = btnPublish.Enabled;
            if (Theme != null)
            {
                UiStyle.Apply(gateText, Theme);
                if (g != null && g.Allowed && !g.Overridden) gateText.ForeColor = Theme.OkFg;
            }
        }

        // False, with the reason on the page, when the package may not go to Intune.
        bool GatePasses()
        {
            string path = txtWin.Text.Trim();
            if (info != null && Stamp(path) != gateStamp)
            {
                // The file changed on disk since it was read.
                LoadWin(path);
                ShowResult(ResultKind.Info, "The .intunewin file has changed. It is read again; choose Publish when that is done.", "");
                return false;
            }
            string fingerprint;
            GateResult g = CheckGate(out fingerprint);
            if (g == null)
            {
                ShowResult(ResultKind.Info, "The package is still being checked. Try again in a moment.", "");
                return false;
            }
            if (!g.Allowed)
            {
                Usage.Count(UsageCounters.GateBlocked);
                ShowResult(ResultKind.Info, g.Reason, gateError ?? "", new ResultAction("Test now", Glyph.Sandbox, delegate { TestNow(); }));
                return false;
            }
            if (g.Overridden && (fingerprint == null || fingerprint != gateSkipped))
            {
                if (Dlg.Choose(FindForm(), AppInfo.Name, g.Reason.Replace(" You can publish without a passed test.", "") + " Publish it without a passed test?", "Publish without a test", "Cancel") != 0) return false;
                TestGate.RecordOverride(fingerprint, Collect().Name);
                gateSkipped = fingerprint;
                Log("Publishing without a passed test.");
            }
            return true;
        }

        // The test page gets this exact .intunewin, not the source folder, which may have changed since it was made.
        void TestNow()
        {
            if (publishing) return;
            AppPackage p = Collect().Clone();
            p.IntuneWinPath = txtWin.Text.Trim();
            p.SourceFolder = null;
            Handoff h = Handoff.ForPackage(HandoffActions.Test, p);
            h.From = PageIds.Publish;
            if (!Go(PageIds.Sandbox, h)) Log("That page is not available in this build.");
        }

        // ---------- shell ----------

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            if (firstShow)
            {
                firstShow = false;
                if (Host != null && Host.IsShot) Fill(Demo());
                SignInState.RestoreQuietly(this);
            }
            Changed();
        }

        // Screenshot mode: a made-up sign-in, package and progress, nothing is read from this PC or sent anywhere.
        // --select progress shows the upload at 64 percent, --select done shows the finished view. --select gate-blocked and
        // gate-override show the other two lines of the test check.
        public override void Shot(ShotRequest r)
        {
            SignInState.UseShotAccount();
            IntuneWinInfo i = new IntuneWinInfo();
            i.SetupFile = "ExampleNotes.msi";
            i.UnencryptedContentSize = 38L * 1024 * 1024;
            i.EncryptedSize = 38L * 1024 * 1024 + 4096;
            i.HasMsiInfo = true;
            i.MsiProductCode = "{6F1C0A52-3B17-4B52-9E0A-5C1B7B8D2A10}";
            i.MsiProductVersion = "4.2.0";
            info = i;
            loading = true;
            txtWin.Text = @"C:\Packages\Intune\ExampleNotes.intunewin";
            loading = false;
            lblFacts.Tag = "muted";
            lblFacts.Text = "Setup file: " + i.SetupFile + ". Content: " + MegaBytes(i.UnencryptedContentSize) + ", " + MegaBytes(i.EncryptedSize) + " encrypted. MSI product code " + i.MsiProductCode + ", version " + i.MsiProductVersion + ".";
            UiStyle.Apply(lblFacts, Theme);
            Changed();
            string sel = r == null ? null : r.Select;
            GateResult gate = new GateResult();
            gate.Allowed = sel != "gate-blocked";
            gate.Overridden = sel == "gate-override";
            gate.Reason = sel == "gate-blocked" ? "Not tested. Publish needs a passed test of this exact package."
                : sel == "gate-override" ? "Not tested. You can publish without a passed test."
                : "Tested: passed in Windows Sandbox on 24 Dec 2026 (this exact package).";
            gateShot = gate;
            Changed();
            if (sel != "progress" && sel != "done" && sel != "waiting" && sel != "failed") return;

            string what = "Example Notes 4.2.0";
            lblRunTitle.Text = "Publishing " + what;
            stepList.Setup(HandoffActions.PublishNew, true);
            List<PublishStep> steps = IntunePublisher.StepsFor(HandoffActions.PublishNew, true);
            if (sel == "done")
            {
                foreach (PublishStep s in steps) if (s != PublishStep.Done) stepList.Set(s, PublishStepState.Done);
                bar.Value = 100;
                lblRunTitle.Text = what + " is in Intune";
                lblRunStatus.Tag = null;
                lblRunStatus.Text = "The app id is 9a8b7c6d-5e4f-4a3b-8c2d-1e0f9a8b7c6d. Intune can take a few minutes to show the new content to devices.";
                lastResult = new PublishResult();
                lastResult.AppId = "9a8b7c6d-5e4f-4a3b-8c2d-1e0f9a8b7c6d";
                SetRunButtons(false, true, true, true, false, false, false);
                ShowDone(what + " is in Intune.", "The app id is " + lastResult.AppId + ". Intune can take a few minutes to show the new content to devices.", new ResultAction("Open in Intune", Glyph.Cloud, null), new ResultAction("Save to library", Glyph.Library, null));
            }
            else if (sel == "failed")
            {
                foreach (PublishStep s in steps)
                {
                    if (s == PublishStep.Done) continue;
                    if (s == PublishStep.WaitCommit) break;
                    stepList.Set(s, PublishStepState.Done);
                }
                stepList.Set(PublishStep.WaitCommit, PublishStepState.Failed);
                bar.Value = 93;
                lblRunTitle.Text = "Publishing stopped";
                lblRunStatus.Tag = "warn";
                lblRunStatus.Text = "Intune did not finish processing the uploaded file in time (commitFileTimedOut). Try again. A half-made app is in Intune. Delete it, or try again to delete it and start over.";
                SetRunButtons(false, false, false, false, true, true, true);
                ShowResult(ResultKind.Failed, "Publishing " + what + " did not finish.", "Intune did not finish processing the uploaded file in time (commitFileTimedOut). Try again. A half-made app is in Intune. Delete it, or try again to delete it and start over.");
            }
            else if (sel == "waiting")
            {
                foreach (PublishStep s in steps)
                {
                    if (s == PublishStep.Done) continue;
                    if (s == PublishStep.WaitCommit) break;
                    stepList.Set(s, PublishStepState.Done);
                }
                stepList.Set(PublishStep.WaitCommit, PublishStepState.Running);
                string wait = BusyHints.IntuneWait("commit", 65);
                stepList.Progress(93, "");
                bar.Value = 93;
                lblRunStatus.Tag = null;
                lblRunStatus.Text = wait;
                SetRunButtons(true, false, false, false, false, false, false);
                ShotBusy(btnPublish, "Publishing " + what + ": " + wait, 93, progressStack);
            }
            else
            {
                foreach (PublishStep s in steps)
                {
                    if (s == PublishStep.Done) continue;
                    if (s == PublishStep.Upload) break;
                    stepList.Set(s, PublishStepState.Done);
                }
                stepList.Set(PublishStep.Upload, PublishStepState.Running);
                stepList.Progress(64, "24 of 38 MB");
                bar.Value = 64;
                lblRunStatus.Tag = null;
                lblRunStatus.Text = "Keep PackVice open until this is done. You can cancel at any time.";
                SetRunButtons(true, false, false, false, false, false, false);
                ShotBusy(btnPublish, "Publishing " + what + ": uploading 24 of 38 MB", 64, progressStack);
            }
            UiStyle.Apply(lblRunStatus, Theme);
            ShowRun(true);
        }

        public override bool CanOpen(string path)
        {
            return path != null && path.EndsWith(".intunewin", StringComparison.OrdinalIgnoreCase);
        }

        public override void Open(string path)
        {
            if (publishing) return;
            BackToForm();
            loading = true;
            txtWin.Text = path;
            loading = false;
            LoadWin(path);
        }

        public override bool ConfirmLeave()
        {
            if (!publishing) return true;
            int c = Dlg.Choose(FindForm(), AppInfo.Name, "A publish is still running. Stay here to let it finish, or cancel it.", "Stay", "Cancel the publish");
            if (c == 1) CancelPublish();
            return false;
        }

        public override void Receive(Handoff h)
        {
            if (h == null || publishing) return;
            if (h.Package == null)
            {
                if (h.Path != null) Open(h.Path);
                return;
            }
            BackToForm();
            AppPackage p = h.Package.Clone();
            // Handed back from the test: the commands and rules that were tried there, into the form as it is.
            if (h.From == PageIds.Sandbox && h.Action == HandoffActions.Prefill && info != null)
            {
                loading = true;
                txtInstall.Text = p.InstallCommand ?? "";
                txtUninstall.Text = p.UninstallCommand ?? "";
                pkg.Detection = p.Detection;
                RefreshLists();
                loading = false;
                Changed();
                return;
            }
            string action = h.Action;
            string intuneId = p.IntuneAppId;
            Fill(p);
            if (action == HandoffActions.PublishUpdate || action == HandoffActions.PublishSupersede)
            {
                targetId = Guids.IsGuid(intuneId) ? intuneId : null;
                targetName = null;
                mode = action;
                segMode.Selected = action == HandoffActions.PublishUpdate ? 1 : 2;
                ModeChanged();
                if (targetId != null) LookUpTargetName();
            }
            else
            {
                targetId = null;
                targetName = null;
                mode = HandoffActions.PublishNew;
                segMode.Selected = 0;
                ModeChanged();
            }
            Changed();
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            PageCommand pub = new PageCommand("Publish to Intune", "Upload the package", delegate { StartPublish(); });
            pub.Keywords = "upload app intune";
            pub.Enabled = !publishing && Problem() == null;
            l.Add(pub);
            PageCommand si = new PageCommand("Sign in to Intune", "Microsoft Entra account", delegate { SignInDialog.Show(FindForm(), false); });
            si.Keywords = "login entra account";
            si.Enabled = !SignInState.SignedIn;
            l.Add(si);
            PageCommand so = new PageCommand("Sign out of Intune", "Forget the Entra sign-in", delegate { SignInState.SignOut(); });
            so.Keywords = "logout entra account";
            so.Enabled = SignInState.SignedIn;
            l.Add(so);
            PageCommand dr = new PageCommand("Add a detection rule", "File, registry, script or MSI product code", delegate { AddRule(pkg.Detection, false, RuleKind.File); });
            dr.Keywords = "detect rule";
            dr.Enabled = !publishing;
            l.Add(dr);
            PageCommand pk = new PageCommand("Pick the app to update", "Choose an app that is in Intune", delegate { segMode.Selected = 1; PickTarget(); });
            pk.Keywords = "update supersede replace";
            pk.Enabled = !publishing && SignInState.SignedIn;
            l.Add(pk);
            return l;
        }

        // ---------- package ----------

        static string MegaBytes(long bytes)
        {
            double mb = bytes / 1048576.0;
            return mb < 0.1 ? "under 0.1 MB" : mb.ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        }

        void LoadWin(string path)
        {
            info = null;
            gateRead++;
            gateContent = null;
            lblFacts.Tag = "muted";
            if (string.IsNullOrEmpty(path))
            {
                lblFacts.Text = "Choose a package, or make one below.";
                Changed();
                return;
            }
            // The file can be big and on a share: it is read in the background, and the line says so meanwhile.
            int mine = ++winRead;
            lblFacts.Text = "Reading the package...";
            UiStyle.Apply(lblFacts, Theme);
            Changed();
            Dlg.Work<IntuneWinInfo>(this, delegate
            {
                if (!File.Exists(path)) throw new FileNotFoundException("That file is not there.");
                return IntuneWinFile.Read(path);
            }, delegate (IntuneWinInfo i)
            {
                if (mine != winRead) return;
                info = i;
                ReadForGate(path);
                StringBuilder b = new StringBuilder();
                b.Append("Setup file: " + i.SetupFile + ". Content: " + MegaBytes(i.UnencryptedContentSize) + ", " + MegaBytes(i.EncryptedSize) + " encrypted.");
                if (i.HasMsiInfo) b.Append(" MSI product code " + i.MsiProductCode + ", version " + i.MsiProductVersion + ".");
                lblFacts.Text = b.ToString();
                FillFromInfo(i);
                UiStyle.Apply(lblFacts, Theme);
                Changed();
            }, delegate (Exception ex)
            {
                if (mine != winRead) return;
                lblFacts.Tag = "warn";
                lblFacts.Text = Dlg.Plain(ex);
                UiStyle.Apply(lblFacts, Theme);
                Changed();
            });
        }

        int winRead;
        int logoRead;

        // Fills what is still empty from what the package says about itself.
        void FillFromInfo(IntuneWinInfo i)
        {
            loading = true;
            try
            {
                string setup = i.SetupFile ?? "";
                if (txtName.Text.Trim().Length == 0 && setup.Length > 0) txtName.Text = Path.GetFileNameWithoutExtension(setup);
                if (i.HasMsiInfo)
                {
                    if (pkg.ProductCode != null && !string.Equals(pkg.ProductCode, IntuneAppJson.Braced(i.MsiProductCode), StringComparison.OrdinalIgnoreCase)) DropMsiFacts();
                    pkg.IsMsi = true;
                    pkg.ProductCode = IntuneAppJson.Braced(i.MsiProductCode);
                    pkg.UpgradeCode = IntuneAppJson.Braced(i.MsiUpgradeCode);
                    if (txtVersion.Text.Trim().Length == 0 && !string.IsNullOrEmpty(i.MsiProductVersion)) txtVersion.Text = i.MsiProductVersion;
                    if (txtPublisher.Text.Trim().Length == 0 && !string.IsNullOrEmpty(i.MsiPublisher)) txtPublisher.Text = i.MsiPublisher;
                    if (txtInstall.Text.Trim().Length == 0 && setup.Length > 0) txtInstall.Text = "msiexec /i \"" + setup + "\" /qn /norestart";
                    if (txtUninstall.Text.Trim().Length == 0 && pkg.ProductCode != null) txtUninstall.Text = "msiexec /x " + pkg.ProductCode + " /qn /norestart";
                    if (pkg.Detection.Count == 0 && pkg.ProductCode != null) pkg.Detection.Add(AppRule.MsiCode(pkg.ProductCode));
                }
                else DropMsiFacts();
                RefreshLists();
            }
            finally { loading = false; }
        }

        // A package that is not an MSI has no product code. What an MSI package that was loaded before left behind is removed,
        // with the detection rule that was made from that product code, so the app does not go to Intune with MSI facts.
        void DropMsiFacts()
        {
            string old = pkg.ProductCode;
            pkg.IsMsi = false;
            pkg.ProductCode = null;
            pkg.UpgradeCode = null;
            if (string.IsNullOrEmpty(old)) return;
            for (int n = pkg.Detection.Count - 1; n >= 0; n--)
            {
                AppRule r = pkg.Detection[n];
                if (r.Kind == RuleKind.MsiProductCode && string.Equals(IntuneAppJson.Braced(r.ProductCode), IntuneAppJson.Braced(old), StringComparison.OrdinalIgnoreCase)) pkg.Detection.RemoveAt(n);
            }
        }

        void BrowseSetup()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Installers (*.msi;*.exe;*.ps1;*.cmd;*.bat)|*.msi;*.exe;*.ps1;*.cmd;*.bat|All files (*.*)|*.*";
                if (Directory.Exists(txtSrc.Text.Trim())) d.InitialDirectory = txtSrc.Text.Trim();
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                string full = d.FileName;
                string src = txtSrc.Text.Trim();
                if (src.Length == 0) { txtSrc.Text = Path.GetDirectoryName(full); src = txtSrc.Text; }
                string prefix = src.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                if (full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) txtSetup.Text = full.Substring(prefix.Length);
                else
                {
                    ShowResult(ResultKind.Info, "The setup file has to be inside the source folder.", "");
                    return;
                }
                GuessFromSetup(full);
            }
        }

        // Name, version and commands from the setup file, where PackVice can read them, for what is still empty.
        void GuessFromSetup(string fullPath)
        {
            if (Services.GuessPackage == null) return;
            AppPackage g = null;
            Run("Reading " + Path.GetFileName(fullPath), delegate () { g = Services.GuessPackage(fullPath); }, delegate
            {
                if (g == null) return;
                try
                {
                    loading = true;
                    if (txtName.Text.Trim().Length == 0) txtName.Text = g.Name ?? "";
                    if (txtPublisher.Text.Trim().Length == 0) txtPublisher.Text = g.Publisher ?? "";
                    if (txtVersion.Text.Trim().Length == 0) txtVersion.Text = g.Version ?? "";
                    if (txtInstall.Text.Trim().Length == 0) txtInstall.Text = g.InstallCommand ?? "";
                    if (txtUninstall.Text.Trim().Length == 0) txtUninstall.Text = g.UninstallCommand ?? "";
                    if (g.IsMsi)
                    {
                        if (pkg.ProductCode != null && !string.Equals(IntuneAppJson.Braced(pkg.ProductCode), IntuneAppJson.Braced(g.ProductCode), StringComparison.OrdinalIgnoreCase)) DropMsiFacts();
                        pkg.IsMsi = true; pkg.ProductCode = g.ProductCode; pkg.UpgradeCode = g.UpgradeCode;
                    }
                    else DropMsiFacts();
                    if (pkg.Detection.Count == 0)
                        foreach (AppRule r in g.Detection) pkg.Detection.Add(r.Clone());
                    RefreshLists();
                }
                finally { loading = false; Changed(); }
            });
        }

        void MakePackage()
        {
            string src = txtSrc.Text.Trim();
            string setup = txtSetup.Text.Trim();
            if (src.Length == 0) { ShowResult(ResultKind.Info, "Choose the source folder first.", ""); return; }
            if (setup.Length == 0) { ShowResult(ResultKind.Info, "Choose the setup file inside the source folder.", ""); return; }
            string outFolder = Settings.Get(PrefKeys.OutputFolder);
            // Empty setting: next to the source folder, in an Intune folder, the same as the Library page does.
            if (string.IsNullOrWhiteSpace(outFolder))
            {
                string full = Path.GetFullPath(src).TrimEnd('\\', '/');
                outFolder = Path.Combine(Path.GetDirectoryName(full) ?? full, "Intune");
            }
            string made = null;
            Action<string> log = SafeLog;
            Run("Making the .intunewin", delegate ()
            {
                // The folder can be on a share: it is looked at here, off the window thread.
                if (!Directory.Exists(src)) throw new DirectoryNotFoundException("The source folder is not there: " + src + ". Choose the source folder first.");
                if (!File.Exists(Path.Combine(src, setup))) throw new FileNotFoundException("The setup file is not in the source folder: " + setup + ". Choose the setup file inside the source folder.");
                made = IntuneWin.Create(src, setup, outFolder, log);
            }, delegate
            {
                Log("Made " + made);
                txtWin.Text = made;
                ShowDone("Made " + Path.GetFileName(made) + ".", "It is set as the package of this app. Check the details, then publish.", OpenFolderAction(made, "Show the file"));
                GuessFromSetup(Path.Combine(src, setup));
            });
        }

        void ShowLogo()
        {
            Image old = picLogo.Image;
            picLogo.Image = null;
            if (old != null) old.Dispose();
            string p = txtLogo.Text.Trim();
            int mine = ++logoRead;
            if (p.Length == 0) return;
            // The picture can be on a share: it is read in the background.
            Dlg.Work<Bitmap>(this, delegate
            {
                if (!File.Exists(p)) return null;
                using (MemoryStream ms = new MemoryStream(File.ReadAllBytes(p)))
                using (Image im = Image.FromStream(ms))
                    return new Bitmap(im);
            }, delegate (Bitmap b)
            {
                if (b == null) return;
                if (mine != logoRead) { b.Dispose(); return; }
                Image old2 = picLogo.Image;
                picLogo.Image = b;
                if (old2 != null) old2.Dispose();
            }, delegate { });
        }

        // ---------- the model ----------

        static string N(string s)
        {
            string t = (s ?? "").Trim();
            return t.Length == 0 ? null : t;
        }

        AppPackage Collect()
        {
            AppPackage p = pkg.Clone();
            p.Name = N(txtName.Text);
            p.Publisher = N(txtPublisher.Text);
            p.Version = N(txtVersion.Text);
            p.Description = N(txtDesc.Text);
            p.InformationUrl = N(txtInfoUrl.Text);
            p.PrivacyUrl = N(txtPrivacyUrl.Text);
            p.Developer = N(txtDeveloper.Text);
            p.Owner = N(txtOwner.Text);
            p.Notes = N(txtNotes.Text);
            p.IconPath = N(txtLogo.Text);
            p.IntuneWinPath = N(txtWin.Text);
            p.SourceFolder = N(txtSrc.Text);
            p.SetupFile = N(txtSetup.Text);
            p.InstallCommand = N(txtInstall.Text);
            p.UninstallCommand = N(txtUninstall.Text);
            p.Context = cmbContext.SelectedIndex == 1 ? InstallContext.User : InstallContext.System;
            p.Restart = (RestartBehavior)Math.Max(0, cmbRestart.SelectedIndex);
            int minutes;
            if (!int.TryParse(txtMinutes.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out minutes) || minutes < 1) minutes = 60;
            p.MaxRunMinutes = Math.Min(minutes, 1440);
            p.AllowAvailableUninstall = chkUninstall.Checked;
            List<string> arch = new List<string>();
            if (chkX64.Checked) arch.Add("x64");
            if (chkX86.Checked) arch.Add("x86");
            if (chkArm64.Checked) arch.Add("arm64");
            p.Architectures = arch.Count == 0 ? "x64,x86" : string.Join(",", arch.ToArray());
            p.MinimumWindows = IntuneAppJson.MinimumFromRelease(windowsValues[Math.Max(0, Math.Min(cmbWindows.SelectedIndex, windowsValues.Count - 1))]);
            return p;
        }

        void ApplyBlueprint(Blueprint b, bool overwrite)
        {
            AppPackage p = Collect();
            List<string> changed = b.Apply(p, overwrite);
            Fill(p);
            BlueprintBar.Remember(p.LibraryAppId, b);
            ShowDone(BlueprintBar.Summary(b, changed), "");
        }

        // Writes a package into the form.
        void Fill(AppPackage p)
        {
            loading = true;
            try
            {
                pkg = p;
                txtName.Text = p.Name ?? "";
                txtPublisher.Text = p.Publisher ?? "";
                txtVersion.Text = p.Version ?? "";
                txtDesc.Text = (p.Description ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n");
                txtInfoUrl.Text = p.InformationUrl ?? "";
                txtPrivacyUrl.Text = p.PrivacyUrl ?? "";
                txtDeveloper.Text = p.Developer ?? "";
                txtOwner.Text = p.Owner ?? "";
                txtNotes.Text = p.Notes ?? "";
                txtLogo.Text = p.IconPath ?? "";
                txtSrc.Text = p.SourceFolder ?? "";
                txtSetup.Text = p.SetupFile ?? "";
                txtInstall.Text = p.InstallCommand ?? "";
                txtUninstall.Text = p.UninstallCommand ?? "";
                cmbContext.SelectedIndex = p.Context == InstallContext.User ? 1 : 0;
                cmbRestart.SelectedIndex = (int)p.Restart;
                txtMinutes.Text = p.MaxRunMinutes.ToString(CultureInfo.InvariantCulture);
                chkUninstall.Checked = p.AllowAvailableUninstall;
                List<string> arch = IntuneAppJson.ArchitectureList(p.Architectures);
                chkX64.Checked = arch.Contains("x64");
                chkX86.Checked = arch.Contains("x86");
                chkArm64.Checked = arch.Contains("arm64");
                string wr = IntuneAppJson.WindowsRelease(p.MinimumWindows);
                int wi = windowsValues.IndexOf(wr);
                if (wi < 0)
                {
                    // A release this list does not know stays as an extra choice, so a later update does not lower the requirement.
                    windowsValues.Add(wr);
                    cmbWindows.Items.Add(IntuneAppJson.ReleaseLabel(wr));
                    wi = windowsValues.Count - 1;
                }
                cmbWindows.SelectedIndex = wi;
                if (p.Assignments != null && p.Assignments.Count > 0) chkAssign.Checked = true;
                txtWin.Text = p.IntuneWinPath ?? "";
            }
            finally { loading = false; }
            RefreshLists();
            LoadWin(txtWin.Text.Trim());
            ShowLogo();
        }

        static AppPackage Demo()
        {
            AppPackage p = new AppPackage();
            p.Name = "Example Notes";
            p.Publisher = "Example Software";
            p.Version = "4.2.0";
            p.Description = "A small note taking app.";
            p.InstallCommand = "msiexec /i \"ExampleNotes.msi\" /qn /norestart";
            p.UninstallCommand = "msiexec /x {6F1C0A52-3B17-4B52-9E0A-5C1B7B8D2A10} /qn /norestart";
            p.IsMsi = true;
            p.ProductCode = "{6F1C0A52-3B17-4B52-9E0A-5C1B7B8D2A10}";
            p.Detection.Add(AppRule.MsiCode(p.ProductCode));
            AppRule req = new AppRule();
            req.Kind = RuleKind.File;
            req.Path = "C:\\Program Files\\Example Software";
            req.FileOrFolder = "notes.exe";
            req.FileCheck = FileCheck.Version;
            req.Op = CompareOp.GreaterThanOrEqual;
            req.Value = "4.0.0";
            p.Requirements.Add(req);
            AppAssignment a = new AppAssignment();
            a.GroupId = "1b2c3d4e-0000-4000-8000-0123456789ab";
            a.GroupName = "PV Pilot Devices";
            p.Assignments.Add(a);
            return p;
        }

        void RefreshLists()
        {
            lstCodes.Items.Clear();
            foreach (ReturnCode c in pkg.ReturnCodes)
                lstCodes.Items.Add(new ListViewItem(new string[] { c.Code.ToString(CultureInfo.InvariantCulture), Labels.ReturnKinds[(int)c.Kind] }));
            FillRules(lstDet, pkg.Detection);
            FillRules(lstReq, pkg.Requirements);
            lstAssign.Items.Clear();
            foreach (AppAssignment a in pkg.Assignments)
            {
                string settings = (a.Exclude ? "Excluded. " : "") + Labels.Notifications[Math.Max(0, Array.IndexOf(Labels.NotificationValues, a.Notifications))];
                lstAssign.Items.Add(new ListViewItem(new string[] { Labels.Assignment(a), Labels.Intents[(int)a.Intent], settings }));
            }
            if (chkAssign != null) chkAssign.Enabled = pkg.Assignments.Count > 0;
        }

        static void FillRules(ListView lv, List<AppRule> rules)
        {
            lv.Items.Clear();
            foreach (AppRule r in rules)
            {
                string type = r.Kind == RuleKind.MsiProductCode ? "MSI" : r.Kind == RuleKind.File ? "File" : r.Kind == RuleKind.Registry ? "Registry" : "Script";
                lv.Items.Add(new ListViewItem(new string[] { Labels.Rule(r), type }));
            }
        }

        // ---------- lists ----------

        void AddCode()
        {
            ReturnCode c = ReturnCodeForm.Edit(FindForm(), null);
            if (c == null) return;
            foreach (ReturnCode o in pkg.ReturnCodes)
                if (o.Code == c.Code) { ShowResult(ResultKind.Info, "The return code " + c.Code + " is in the list already. Edit it instead.", ""); return; }
            pkg.ReturnCodes.Add(c);
            RefreshLists();
            Changed();
        }

        void EditCode()
        {
            if (lstCodes.SelectedIndices.Count != 1) return;
            int i = lstCodes.SelectedIndices[0];
            ReturnCode c = ReturnCodeForm.Edit(FindForm(), pkg.ReturnCodes[i]);
            if (c == null) return;
            pkg.ReturnCodes[i] = c;
            RefreshLists();
            Changed();
        }

        void RemoveCode()
        {
            if (lstCodes.SelectedIndices.Count != 1) return;
            pkg.ReturnCodes.RemoveAt(lstCodes.SelectedIndices[0]);
            RefreshLists();
            Changed();
        }

        void AddRule(List<AppRule> rules, bool requirement, RuleKind kind)
        {
            AppRule r = new AppRule();
            r.Kind = kind;
            if (kind == RuleKind.MsiProductCode) r.ProductCode = pkg.ProductCode ?? (info != null ? IntuneAppJson.Braced(info.MsiProductCode) : null);
            if (kind == RuleKind.File) r.Path = "C:\\Program Files\\";
            if (kind == RuleKind.Registry) r.KeyPath = "HKEY_LOCAL_MACHINE\\SOFTWARE\\";
            AppRule n = RuleEditorForm.Edit(FindForm(), r, requirement);
            if (n == null) return;
            rules.Add(n);
            RefreshLists();
            Changed();
        }

        void EditRule(ListView lv, List<AppRule> rules, bool requirement)
        {
            if (lv.SelectedIndices.Count != 1) return;
            int i = lv.SelectedIndices[0];
            AppRule n = RuleEditorForm.Edit(FindForm(), rules[i], requirement);
            if (n == null) return;
            rules[i] = n;
            RefreshLists();
            Changed();
        }

        void RemoveRule(ListView lv, List<AppRule> rules)
        {
            if (lv.SelectedIndices.Count != 1) return;
            rules.RemoveAt(lv.SelectedIndices[0]);
            RefreshLists();
            Changed();
        }

        Func<string, List<GroupInfo>> GroupFinder()
        {
            if (!Settings.GetBool(PrefKeys.LookUpGroups, false) || !SignInState.SignedIn) return null;
            Account acc = Account.Current;
            return delegate (string text)
            {
                GraphClient gc = new GraphClient(acc);
                gc.Log = SafeLog;
                return new IntuneApps(gc).FindGroups(text, CancellationToken.None);
            };
        }

        void AddAssignment()
        {
            AppAssignment a = AssignmentForm.Edit(FindForm(), null, GroupFinder());
            if (a == null) return;
            pkg.Assignments.Add(a);
            chkAssign.Checked = true;
            RefreshLists();
            Changed();
        }

        void EditAssignment()
        {
            if (lstAssign.SelectedIndices.Count != 1) return;
            int i = lstAssign.SelectedIndices[0];
            AppAssignment a = AssignmentForm.Edit(FindForm(), pkg.Assignments[i], GroupFinder());
            if (a == null) return;
            pkg.Assignments[i] = a;
            RefreshLists();
            Changed();
        }

        void RemoveAssignment()
        {
            if (lstAssign.SelectedIndices.Count != 1) return;
            pkg.Assignments.RemoveAt(lstAssign.SelectedIndices[0]);
            RefreshLists();
            Changed();
        }

        // ---------- test detection ----------

        void TestDetection()
        {
            if (Services.DetectionScript == null) return;
            if (pkg.Detection.Count == 0) { ShowResult(ResultKind.Info, "Add a detection rule first.", ""); return; }
            string script;
            try { script = Services.DetectionScript(new List<AppRule>(pkg.Detection)); }
            catch (Exception ex) { Error(ex); return; }

            // The rules can come from a file or from an app in Intune, and a script rule is code. Nothing runs before the user has seen it.
            StringBuilder ask = new StringBuilder();
            ask.Append("PackVice runs these detection rules with PowerShell on this PC, as you. Run them only if you trust where they came from.");
            foreach (AppRule r in pkg.Detection)
            {
                ask.Append("\n\n").Append(Labels.Rule(r));
                if (r.Kind == RuleKind.Script && !string.IsNullOrEmpty(r.ScriptText))
                {
                    string t = r.ScriptText.Trim();
                    if (t.Length > 600) t = t.Substring(0, 600) + " ...";
                    ask.Append("\n").Append(t);
                }
            }
            if (Dlg.Choose(FindForm(), "Test detection", ask.ToString(), "Run the rules", "Cancel") != 0) return;

            string verdict = null;
            Run("Testing the detection rules...", delegate ()
            {
                string dir = Path.Combine(Path.GetTempPath(), "PackVice");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "detect-" + Guid.NewGuid().ToString("N") + ".ps1");
                File.WriteAllText(file, script, new UTF8Encoding(true));
                try
                {
                    RunResult rr = ProcessRunner.Run(ProcessRunner.WindowsPowerShell(), "-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + file + "\"", 60000);
                    if (!rr.Started) verdict = "PowerShell could not be started: " + rr.StartError;
                    else if (rr.TimedOut) verdict = "The test took longer than a minute and was stopped.";
                    else
                    {
                        bool detected = rr.ExitCode == 0 && rr.Output.Trim().Length > 0;
                        verdict = detected ? "Detected. All detection rules are true on this PC." : "Not detected. At least one detection rule is not true on this PC.";
                    }
                }
                finally { try { File.Delete(file); } catch (Exception) { } }
            }, delegate
            {
                Log(verdict);
                ShowResult(verdict.StartsWith("Detected", StringComparison.Ordinal) ? ResultKind.Done : ResultKind.Info, verdict, "");
            });
        }

        // ---------- mode and target ----------

        void ModeChanged()
        {
            mode = segMode.Selected == 1 ? HandoffActions.PublishUpdate : segMode.Selected == 2 ? HandoffActions.PublishSupersede : HandoffActions.PublishNew;
            bool existing = mode != HandoffActions.PublishNew;
            SetRowVisible(lblTarget, existing);
            SetRowVisible(cmbSupersede, mode == HandoffActions.PublishSupersede);
            lblTarget.Text = targetId == null ? "No app chosen" : (targetName ?? "App") + " (" + targetId + ")";
            Changed();
        }

        // Shows or hides a row of a FieldGrid, with its label.
        static void SetRowVisible(Control c, bool visible)
        {
            Control top = c;
            while (top.Parent != null && !(top.Parent is FieldGrid)) top = top.Parent;
            FieldGrid g = top.Parent as FieldGrid;
            if (g == null) { c.Visible = visible; return; }
            int row = g.GetRow(top);
            Control label = g.GetControlFromPosition(0, row);
            if (label != null) label.Visible = visible;
            top.Visible = visible;
        }

        void PickTarget()
        {
            if (!SignInState.SignedIn) { ShowResult(ResultKind.Info, "Sign in first.", ""); return; }
            Account acc = Account.Current;
            IntuneAppInfo a = AppPickerForm.Pick(FindForm(), mode == HandoffActions.PublishSupersede ? "The app the new one supersedes" : "The app to update", delegate
            {
                GraphClient gc = new GraphClient(acc);
                gc.Log = SafeLog;
                return new IntuneApps(gc).ListWin32(CancellationToken.None);
            });
            if (a == null) return;
            targetId = a.Id;
            targetName = (a.DisplayName ?? "App") + (string.IsNullOrEmpty(a.DisplayVersion) ? "" : " " + a.DisplayVersion);
            ModeChanged();
            // The name and publisher of the app that is replaced are a good start for a form that is still empty.
            if (mode == HandoffActions.PublishUpdate && txtName.Text.Trim().Length == 0) { loading = true; txtName.Text = a.DisplayName ?? ""; loading = false; }
            if (mode == HandoffActions.PublishUpdate && txtPublisher.Text.Trim().Length == 0) { loading = true; txtPublisher.Text = a.Publisher ?? ""; loading = false; }
            Changed();
        }

        void LookUpTargetName()
        {
            if (!SignInState.SignedIn || targetId == null) return;
            Account acc = Account.Current;
            string id = targetId;
            Dlg.Work<string>(this, delegate
            {
                GraphClient gc = new GraphClient(acc);
                gc.Log = SafeLog;
                Dictionary<string, object> app = new IntuneApps(gc).GetApp(id, CancellationToken.None);
                AppPackage p = IntuneAppJson.FromApp(app);
                return (p.Name ?? "App") + (string.IsNullOrEmpty(p.Version) ? "" : " " + p.Version);
            }, delegate (string name)
            {
                if (targetId == id) { targetName = name; ModeChanged(); }
            }, delegate { });
        }

        // ---------- readiness ----------

        string Problem()
        {
            if (SignInConfig.Disabled) return "Signing in is turned off by your administrator.";
            if (!SignInState.SignedIn) return "Sign in to Intune first.";
            List<string> pr = IntuneAppJson.Problems(Collect(), info);
            if (pr.Count > 0) return pr[0];
            if (mode != HandoffActions.PublishNew && !Guids.IsGuid(targetId)) return "Choose the app in Intune.";
            return null;
        }

        void Changed()
        {
            if (loading || btnPublish == null || lblProblem == null) return;
            string p = Problem();
            btnPublish.Enabled = p == null && !publishing;
            GateResult gate = ShowGate();
            if (p == null && gate != null && !gate.Allowed) p = gate.Reason;
            lblProblem.Tag = p == null ? null : "warn";
            lblProblem.Text = p ?? "Ready to publish.";
            if (Theme != null) UiStyle.Apply(lblProblem, Theme);
            chkAssign.Enabled = pkg.Assignments.Count > 0;
        }

        // ---------- publish ----------

        sealed class PublishJob : IJob
        {
            readonly CancellationToken token;
            readonly Action<string> log;
            readonly Action<int, string> progress;
            public PublishJob(CancellationToken t, Action<string> log, Action<int, string> progress) { token = t; this.log = log; this.progress = progress; }
            public CancellationToken Cancel { get { return token; } }
            public void Log(string text) { log(text); }
            public void Progress(int percent, string text) { progress(percent, text); }
        }

        void ShowRun(bool on)
        {
            formStack.Visible = !on;
            progressStack.Visible = on;
            Body.AutoScrollPosition = new Point(0, 0);
        }

        void SetRunButtons(bool cancel, bool open, bool save, bool another, bool retry, bool delete, bool back)
        {
            btnCancel.Visible = cancel;
            btnOpen.Visible = open;
            btnSave.Visible = save;
            btnDoc.Visible = save;
            btnAnother.Visible = another;
            btnRetry.Visible = retry;
            btnDelete.Visible = delete;
            btnBack.Visible = back;
        }

        void UiPost(Action a)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke((MethodInvoker)delegate { if (!IsDisposed) a(); });
            }
            catch (Exception) { }
        }

        void StartPublish()
        {
            if (publishing) return;
            string problem = Problem();
            if (problem != null) { ShowResult(ResultKind.Info, problem, ""); return; }
            if (!GatePasses()) return;
            AppPackage p = Collect();
            IntuneWinInfo winfo = info;
            PublishRequest req = new PublishRequest();
            req.Package = p;
            req.Info = winfo;
            req.Mode = mode;
            req.TargetAppId = mode == HandoffActions.PublishNew ? null : targetId;
            req.SupersedenceType = cmbSupersede.SelectedIndex == 1 ? "replace" : "update";
            req.Assign = chkAssign.Checked && p.Assignments.Count > 0;

            string what = (p.Name ?? "The app") + (p.Version != null ? " " + p.Version : "");
            lblRunTitle.Text = "Publishing " + what;
            lblRunStatus.Tag = null;
            runIntro = "Keep PackVice open until this is done. You can cancel at any time.";
            lblRunStatus.Text = runIntro;
            UiStyle.Apply(lblRunStatus, Theme);
            stepList.Setup(req.Mode, req.Assign);
            bar.Value = -1;
            SetRunButtons(true, false, false, false, false, false, false);
            ShowRun(true);
            publishing = true;
            lastResult = null;
            failedAppId = null;
            btnPublish.Enabled = false;

            CancellationTokenSource source = new CancellationTokenSource();
            cts = source;
            GraphClient graph = new GraphClient(Account.Current);
            graph.Log = SafeLog;
            IntunePublisher pub = new IntunePublisher(graph, new HttpBlobTransport(), delegate { return DateTime.UtcNow; },
                delegate (int ms) { source.Token.WaitHandle.WaitOne(ms); });
            pub.StepChanged = delegate (PublishStep s, PublishStepState st)
            {
                UiPost(delegate
                {
                    stepList.Set(s, st);
                    if (st == PublishStepState.Running)
                    {
                        waitStep = s;
                        waitStarted = DateTime.Now;
                        pubProgress = "";
                        ShowWait();
                    }
                });
            };
            publisher = pub;
            PublishJob job = new PublishJob(source.Token, SafeLog, delegate (int percent, string text)
            {
                UiPost(delegate
                {
                    if (!publishing) return;
                    bar.Value = percent;
                    pubPercent = percent;
                    pubProgress = text ?? "";
                    ShowWait();
                });
            });
            pubWhat = what;
            cancelling = false;
            pubPercent = -1;
            pubProgress = "";
            waitStep = PublishStep.Done;
            waitClock.Interval = 1000;
            waitClock.Tick -= WaitTick;
            waitClock.Tick += WaitTick;
            waitClock.Start();
            pubWork = BeginWork("Publishing " + what, delegate { CancelPublish(); }, btnPublish, progressStack);
            Dlg.Work<PublishResult>(this, delegate { return pub.Publish(req, job); },
                delegate (PublishResult r) { PublishDone(r, what); },
                delegate (Exception ex) { PublishFailed(ex, req, pub); });
        }

        void EndRun()
        {
            publishing = false;
            bar.Stop();
            waitClock.Stop();
            waitStep = PublishStep.Done;
            Work w = pubWork;
            pubWork = null;
            if (w != null) EndWork(w);
        }

        void WaitTick(object sender, EventArgs e)
        {
            if (publishing) ShowWait();
        }

        // What PublishWait says now: the words for a wait on Intune with the seconds, else what the step reports. It goes to
        // the step list, to the line under the title and to the busy strip.
        void ShowWait()
        {
            if (!publishing || pubWork == null || cancelling) return;
            int secs = (int)(DateTime.Now - waitStarted).TotalSeconds;
            string wait = waitStep == PublishStep.WaitUploadUri ? BusyHints.IntuneWait("upload", secs)
                : waitStep == PublishStep.WaitCommit ? BusyHints.IntuneWait("commit", secs) : null;
            string shown = wait ?? pubProgress;
            // The wait is said once, under the bar. The step row keeps only the progress of the step itself.
            stepList.Progress(pubPercent, wait != null ? "" : shown);
            if (wait != null)
            {
                lblRunStatus.Text = wait;
                lblRunStatus.Tag = null;
            }
            else if (lblRunStatus.Text != runIntro) lblRunStatus.Text = runIntro;
            SetWork(pubWork, "Publishing " + pubWhat + (shown.Length > 0 ? ": " + shown : ""), pubPercent);
        }

        void PublishDone(PublishResult r, string what)
        {
            EndRun();
            lastResult = r;
            bar.Value = 100;
            lblRunTitle.Text = what + " is in Intune";
            lblRunStatus.Tag = null;
            lblRunStatus.Text = "The app id is " + r.AppId + ". Intune can take a few minutes to show the new content to devices.";
            UiStyle.Apply(lblRunStatus, Theme);
            SetRunButtons(false, true, true, true, false, false, false);
            if (Host != null) Host.Note(what + " is in Intune.");
            ShowDone(what + " is in Intune.", "The app id is " + r.AppId + ". Intune can take a few minutes to show the new content to devices.",
                new ResultAction("Open in Intune", Glyph.Cloud, delegate { SignInState.OpenLink(IntuneApps.OpenInIntuneUrl(r.AppId)); }),
                new ResultAction("Save to library", Glyph.Library, delegate { SaveToLibrary(); }));
            Log("Published " + what + " (" + r.AppId + ").");
        }

        void PublishFailed(Exception ex, PublishRequest req, IntunePublisher pub)
        {
            EndRun();
            PublishException pe = ex as PublishException;
            string message = pe != null ? pe.Message : Dlg.Plain(ex);
            bool cancelled = pe != null && pe.Cancelled;
            string appId = null;
            if (req.Mode != HandoffActions.PublishUpdate)
            {
                appId = pub.CreatedAppId;
                if (appId == null && pe != null && pe.CanDelete) appId = pe.AppId;
            }
            failedAppId = appId;
            lblRunTitle.Text = cancelled ? "Publishing was cancelled" : "Publishing stopped";
            lblRunStatus.Tag = "warn";
            string extra = "";
            if (appId != null) extra = " A half-made app is in Intune. Delete it, or try again to delete it and start over.";
            else if (req.Mode == HandoffActions.PublishUpdate) extra = " The app in Intune was not changed unless the last steps ran.";
            lblRunStatus.Text = message + extra;
            UiStyle.Apply(lblRunStatus, Theme);
            btnRetry.Text = appId != null ? "Delete it and try again" : "Try again";
            SetRunButtons(false, false, false, false, true, appId != null, true);
            Log("Publish stopped: " + message);
            if (cancelled) ShowResult(ResultKind.Info, BusyHints.Cancelled("Publishing " + pubWhat), message + extra);
            else ShowResult(ResultKind.Failed, BusyHints.Failed("Publishing " + pubWhat), (message + extra).Trim());
        }

        void CancelPublish()
        {
            if (cts != null && publishing)
            {
                cts.Cancel();
                cancelling = true;
                lblRunStatus.Text = "Cancelling after the current step...";
                if (pubWork != null) SetWork(pubWork, "Cancelling the publish after the current step...", pubPercent);
                btnCancel.Enabled = false;
            }
        }

        void DeleteHalfMade()
        {
            string id = failedAppId;
            if (id == null || publisher == null) return;
            int c = Dlg.Choose(FindForm(), AppInfo.Name, "Delete the half-made app from Intune? This cannot be undone.", "Delete the app", "Keep it");
            if (c != 0) return;
            IntunePublisher pub = publisher;
            btnDelete.Enabled = false;
            btnRetry.Enabled = false;
            Dlg.Work<bool>(this, delegate { pub.DeleteApp(id); return true; }, delegate (bool ok)
            {
                failedAppId = null;
                btnDelete.Visible = false;
                btnDelete.Enabled = true;
                btnRetry.Enabled = true;
                btnRetry.Text = "Try again";
                lblRunStatus.Tag = null;
                lblRunStatus.Text = "The half-made app was deleted from Intune.";
                UiStyle.Apply(lblRunStatus, Theme);
                Log("Deleted the half-made app " + id + ".");
            }, delegate (Exception ex)
            {
                btnDelete.Enabled = true;
                btnRetry.Enabled = true;
                lblRunStatus.Tag = "warn";
                lblRunStatus.Text = "The app could not be deleted: " + Dlg.Plain(ex);
                UiStyle.Apply(lblRunStatus, Theme);
            });
        }

        void Retry()
        {
            string id = failedAppId;
            if (id == null || publisher == null) { StartPublishFromRun(); return; }
            IntunePublisher pub = publisher;
            btnRetry.Enabled = false;
            btnDelete.Enabled = false;
            lblRunStatus.Tag = null;
            lblRunStatus.Text = "Deleting the half-made app first...";
            UiStyle.Apply(lblRunStatus, Theme);
            Dlg.Work<bool>(this, delegate { pub.DeleteApp(id); return true; }, delegate (bool ok)
            {
                failedAppId = null;
                btnRetry.Enabled = true;
                btnDelete.Enabled = true;
                Log("Deleted the half-made app " + id + ".");
                StartPublishFromRun();
            }, delegate (Exception ex)
            {
                btnRetry.Enabled = true;
                btnDelete.Enabled = true;
                lblRunStatus.Tag = "warn";
                lblRunStatus.Text = "The app could not be deleted: " + Dlg.Plain(ex) + " Delete it in Intune, or choose Try again to leave it there.";
                UiStyle.Apply(lblRunStatus, Theme);
                failedAppId = null;
                btnRetry.Text = "Try again";
                btnDelete.Visible = false;
            });
        }

        void StartPublishFromRun()
        {
            btnCancel.Enabled = true;
            StartPublish();
        }

        void BackToForm()
        {
            if (publishing) return;
            ShowRun(false);
            btnCancel.Enabled = true;
            Changed();
        }

        void PublishAnother()
        {
            if (publishing) return;
            targetId = null;
            targetName = null;
            Fill(new AppPackage());
            segMode.Selected = 0;
            info = null;
            ModeChanged();
            ShowRun(false);
            btnCancel.Enabled = true;
            Changed();
        }

        void SaveToLibrary()
        {
            if (lastResult == null || lastResult.Package == null) return;
            Go(PageIds.Library, Handoff.ForPackage(HandoffActions.SaveToLibrary, lastResult.Package));
        }

        void SaveDocumentation()
        {
            if (lastResult == null || lastResult.Package == null) return;
            AppPackage p = lastResult.Package.Clone();
            p.IntuneAppId = lastResult.AppId;
            DocumentationUi.Save(this, p, null, null, delegate (List<string> files)
            {
                ShowDone("Saved the documentation.", files[0], OpenFolderAction(files[0], "Show the file"));
            }, Error);
        }

        protected override void OnThemeChanged(Theme t)
        {
            foreach (Control stack in new Control[] { formStack, progressStack })
                foreach (Control c in stack.Controls)
                    if (c is CardPanel) Recolor(c, t.Card);
        }

        // The grids in a card take the colour of the card, not the colour of the page.
        static void Recolor(Control parent, Color back)
        {
            foreach (Control c in parent.Controls)
            {
                if (c is TableLayoutPanel || c is FlowLayoutPanel || c is Label || c is CheckBox || c is Panel && !(c is FluentControl) && c.GetType() == typeof(Panel)) c.BackColor = back;
                if (c.Controls.Count > 0 && !(c is ListView) && !(c is ComboBox)) Recolor(c, back);
            }
        }

        public override void RefreshPage()
        {
            Changed();
        }
    }
}
