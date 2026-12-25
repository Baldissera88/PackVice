namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Windows.Forms;

    // Runs a setup in a test machine and makes a package of what it changed.
    public sealed class CapturePage : ToolPage
    {
        enum State { Start, Waiting, Review }

        readonly TextBox setup = Ui.Text("");
        readonly TextBox arguments = Ui.Text("");
        readonly ComboBox machine = Ui.Combo("Windows Sandbox");
        readonly ComboBox how = Ui.Combo("Install by hand", "Run silently");
        readonly CheckBox folder = Ui.Check("Copy the other files in the folder of the setup file too", false);
        readonly PageStack startStack = new PageStack();
        readonly PageStack waitStack = new PageStack();
        readonly CaptureReview review = new CaptureReview();
        readonly Label waitText = new Label();
        readonly Label waitStatus = new Label();
        Button done, cancel, showWindow;
        readonly FlatButton startButton, buildMsi, buildMsix, save, again;

        State state = State.Start;
        TestEnvRun run;
        ITestEnvironment environment;
        CaptureOptions options;
        SandboxWatch watch;
        Work work;
        string extracted;

        public override string Id { get { return PageIds.Capture; } }
        public override string Title { get { return "Capture an install"; } }
        public override string Hint { get { return PageRegistry.Find(PageIds.Capture).Hint; } }

        public CapturePage()
        {
            startButton = Parts.Head("Start capture", Glyph.Follow, delegate { Start(); });
            buildMsi = Parts.Head("Build MSI", Glyph.Build, delegate { BuildMsi(); });
            buildMsix = Parts.Side("Build MSIX", Glyph.Package, delegate { BuildMsix(); });
            save = Parts.Side("Save capture...", Glyph.Save, delegate { SaveCapture(); });
            again = Parts.Side("New capture", Glyph.Plus, delegate { ShowState(State.Start); ClearResult(); });
            foreach (FlatButton b in new FlatButton[] { startButton, buildMsi, buildMsix, save, again }) AddHeadButton(b);

            FieldGrid g = Parts.Grid();
            g.Add("Setup file", setup, Ui.BrowseFile(setup, "Setup files|*.msi;*.exe;*.bat;*.cmd;*.ps1;*.vbs|All files|*.*", false));
            g.Add("Arguments", arguments);
            g.Note("Optional. To run silently, give the silent switches, such as /S. An MSI gets /qn by itself.");
            if (!Policy.IsOn(PolicyNames.DisableHyperV)) machine.Items.Add("Hyper-V");
            machine.SelectedIndex = machine.Items.Count > 1 && Settings.Get(PrefKeys.TestEnvironment, "sandbox") == "hyperv" ? 1 : 0;
            machine.Width = Dpi.S(260);
            how.Width = Dpi.S(260);
            how.SelectedIndex = Settings.GetBool(PrefKeys.CaptureInteractive, true) ? 0 : 1;
            g.Add("Test machine", Ui.Row(machine));
            g.Add("Setup", Ui.Row(how));
            g.Add(null, folder);
            g.Note("The setup runs in the test machine, not on this PC.");
            setup.Leave += delegate { SuggestArguments(); };
            startStack.Add(new Card("Setup", g));

            FieldGrid o = Parts.Grid();
            o.Note("A capture that was saved before (.pvcap) opens in the same review.");
            o.Full(Ui.Row(Parts.Side("Open a saved capture...", Glyph.Open, delegate { ChooseCapture(); })));
            startStack.Add(new Card("Saved capture", o));

            FieldGrid w = new FieldGrid();
            waitText.AutoSize = true;
            waitText.Font = Fonts.UiSemibold;
            waitText.MaximumSize = new Size(Dpi.S(900), 0);
            w.Full(waitText);
            waitStatus.AutoSize = true;
            waitStatus.Tag = "muted";
            w.Full(waitStatus);
            done = Ui.Primary("Done installing", delegate { Done(); });
            cancel = Ui.Button("Cancel", delegate { Cancel(); });
            showWindow = Ui.Button("Show the window", delegate
            {
                if (environment != null && run != null) Safe.Run(delegate { environment.ShowWindow(run); });
            });
            w.Full(Ui.Row(done, cancel, showWindow));
            waitStack.Add(new Card("Capture", w));

            review.ExclusionsClicked += delegate
            {
                if (!CaptureSettings.EditExclusions(FindForm()) || review.Data == null) return;
                CaptureFilters.Apply(review.Data, Settings.GetList(PrefKeys.CaptureExclusions));
                review.Show(review.Data);
            };
            Body.Controls.Add(review);
            Body.Controls.Add(waitStack);
            Body.Controls.Add(startStack);
            ShowState(State.Start);
        }

        protected override void OnThemeChanged(Theme t)
        {
            review.ThemeChanged();
        }

        void ShowState(State s)
        {
            state = s;
            startStack.Visible = s == State.Start;
            waitStack.Visible = s == State.Waiting;
            review.Visible = s == State.Review;
            Body.AutoScroll = s != State.Review;
            startButton.Visible = s == State.Start;
            buildMsi.Visible = buildMsix.Visible = save.Visible = again.Visible = s == State.Review;
        }

        public override bool CanOpen(string path)
        {
            if (!File.Exists(path)) return false;
            string e = Path.GetExtension(path).ToLowerInvariant();
            return e == ".pvcap" || e == ".msi" || e == ".exe";
        }

        public override void Open(string path)
        {
            if (path == null) return;
            if (path.EndsWith(".pvcap", StringComparison.OrdinalIgnoreCase)) { OpenCapture(path); return; }
            if (state == State.Waiting) return;
            ShowState(State.Start);
            setup.Text = path;
            SuggestArguments();
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            if (state == State.Start) l.Add(new PageCommand("Start capture", "Run the setup in the test machine", delegate { Start(); }));
            l.Add(new PageCommand("Open a saved capture", "Open a .pvcap file", delegate { ChooseCapture(); }));
            if (state == State.Review)
            {
                l.Add(new PageCommand("Build MSI", "Build an MSI of the ticked parts", delegate { BuildMsi(); }));
                l.Add(new PageCommand("Build MSIX", "Build an MSIX of the ticked parts", delegate { BuildMsix(); }));
                l.Add(new PageCommand("Save capture", "Save the capture as a .pvcap file", delegate { SaveCapture(); }));
            }
            return l;
        }

        // The silent switches that PackVice knows for this setup file, when the arguments are empty.
        void SuggestArguments()
        {
            string p = Parts.Clean(setup.Text);
            Func<string, AppPackage> guess = Services.GuessPackage;
            if (guess == null || how.SelectedIndex != 1 || arguments.Text.Trim().Length > 0 || !File.Exists(p)) return;
            try
            {
                AppPackage pkg = guess(p);
                string a = pkg == null ? null : MsiProject.ArgumentsAfter(pkg.InstallCommand, Path.GetFileName(p));
                if (!string.IsNullOrEmpty(a)) arguments.Text = a;
            }
            catch (Exception ex) { Log("Could not read " + Path.GetFileName(p) + ": " + ex.Message); }
        }

        // ---------- the run ----------

        void Start()
        {
            if (state == State.Waiting) return;
            CaptureOptions o = new CaptureOptions();
            o.SetupPath = Parts.Clean(setup.Text);
            o.Arguments = arguments.Text.Trim();
            o.Silent = how.SelectedIndex == 1;
            o.CopyFolder = folder.Checked;
            o.Environment = machine.SelectedIndex == 1 ? "hyperv" : "sandbox";
            if (!File.Exists(o.SetupPath)) { Error(new FileNotFoundException("Choose the setup file.")); return; }
            if (o.Silent && o.Arguments.Length == 0 && !o.SetupPath.EndsWith(".msi", StringComparison.OrdinalIgnoreCase))
            {
                Error(new ArgumentException("Give the silent switches in Arguments, or choose Install by hand."));
                return;
            }
            Settings.Set(PrefKeys.TestEnvironment, o.Environment);
            Settings.SetBool(PrefKeys.CaptureInteractive, !o.Silent);
            string self = typeof(CapturePage).Assembly.Location;
            TestEnvRun prepared = null;
            ITestEnvironment env = null;
            Run("Starting the test machine", delegate (IJob job)
            {
                prepared = CaptureRunner.Prepare(o, null, self, job.Log);
                env = CaptureRunner.Start(prepared, job);
            }, delegate
            {
                Watch(o, prepared, env);
            });
        }

        void Watch(CaptureOptions o, TestEnvRun started, ITestEnvironment env)
        {
            options = o;
            run = started;
            environment = env;
            Usage.Count(UsageCounters.CaptureRun);
            Log("Capture started. Results: " + run.ResultsFolder);
            ShowState(State.Waiting);
            Waiting(null);
            if (watch != null) watch.Dispose();
            watch = new SandboxWatch(run.ResultsFolder, CaptureScripts.WaitMinutes + 5);
            watch.WaitMode = true;
            if (env != null) watch.Alive = delegate { return env.IsAlive(started); };
            SandboxWatch mine = watch;
            watch.Progress += delegate (SandboxLive l) { OnUi(delegate { if (watch == mine) Waiting(l.Step); }); };
            watch.Finished += delegate (SandboxReport r) { OnUi(delegate { if (watch == mine) Finished(r); }); };
            work = BeginWork("Capturing " + Path.GetFileName(o.SetupPath), delegate { OnUi(delegate { Cancel(); }); }, startButton, waitStack);
            watch.Start();
        }

        void Waiting(string step)
        {
            bool waiting = step == CaptureScripts.StepWaiting;
            waitText.Text = options != null && options.Silent ? "The setup runs by itself. Wait until the capture is done."
                : "Install the app in the window. Click Done installing when setup has finished.";
            waitStatus.Text = step == null ? run.Title + " is starting. This can take a minute." : CaptureScripts.StepText(step) + "...";
            done.Enabled = waiting || (step == CaptureScripts.StepSetup && options != null && !options.Silent);
            done.Visible = options == null || !options.Silent;
            showWindow.Visible = run != null && run.Kind == TestEnvKind.HyperV;
        }

        void Done()
        {
            if (run == null) return;
            try
            {
                SandboxRequests.WriteFinish(run.ResultsFolder, 1);
                done.Enabled = false;
                waitStatus.Text = "Reading what the setup changed...";
            }
            catch (Exception ex) { Error(ex); }
        }

        void Stop()
        {
            if (watch != null) { watch.Dispose(); watch = null; }
            Work w = work;
            work = null;
            if (w != null) EndWork(w);
            ITestEnvironment env = environment;
            TestEnvRun r = run;
            environment = null;
            if (env != null && r != null)
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    try { env.Stop(r); }
                    catch (Exception ex) { SafeLog("The test machine could not be stopped: " + ex.Message); }
                });
        }

        void Cancel()
        {
            if (state != State.Waiting) return;
            bool sandbox = run != null && run.Kind == TestEnvKind.WindowsSandbox;
            Stop();
            ShowState(State.Start);
            ShowResult(ResultKind.Info, "The capture was cancelled.", sandbox ? "Close the Windows Sandbox window yourself if it is still open." : "");
        }

        void Finished(SandboxReport report)
        {
            TestEnvRun r = run;
            CaptureOptions o = options;
            // Asked before Stop, which forgets the environment.
            string why = CaptureRunner.Failure(environment, r, report);
            Stop();
            if (why != null)
            {
                ShowState(State.Start);
                ShowResult(ResultKind.Failed, "The capture stopped in the virtual machine.", why);
                return;
            }
            if (report.Closed && !report.Done)
            {
                ShowState(State.Start);
                ShowResult(ResultKind.Failed, "The test machine was closed before the capture was done.", "Start the capture again and click Done installing before you close the window.");
                return;
            }
            CaptureData data = null;
            List<string> exclusions = Settings.GetList(PrefKeys.CaptureExclusions);
            ShowState(State.Start);
            Run("Reading the capture", delegate () { data = CaptureRunner.Read(r, o, exclusions); }, delegate
            {
                Review(data, o.SetupPath);
                ShowDone("Captured " + data.Files.Count.ToString(CultureInfo.InvariantCulture) + " files and " + data.Registry.Count.ToString(CultureInfo.InvariantCulture) + " registry values.",
                    "Check the ticks, fill in the package facts and build the package.");
            });
        }

        void OnUi(MethodInvoker m)
        {
            try
            {
                if (!IsDisposed && IsHandleCreated) BeginInvoke(m);
            }
            catch (Exception) { }
        }

        // ---------- the review ----------

        // The facts of the package from the program that was installed, else from the setup file.
        void Review(CaptureData data, string setupPath)
        {
            string name = null, company = null, version = null;
            string source = null;
            long size = 0;
            foreach (CapturedShortcut s in data.Shortcuts)
                if (s.Selected && s.Target != null)
                    foreach (CapturedFile f in data.Files)
                        if (source == null && f.Stored != null && string.Equals(f.Path, s.Target, StringComparison.OrdinalIgnoreCase)) source = Path.Combine(data.FilesFolder, f.Stored);
            if (source == null)
                foreach (CapturedFile f in data.Files)
                    if (f.Selected && f.Stored != null && f.Size > size && f.Relative.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) { size = f.Size; source = Path.Combine(data.FilesFolder, f.Stored); }
            foreach (string file in new string[] { source, setupPath })
            {
                if (file == null || !File.Exists(file)) continue;
                try
                {
                    FileVersionInfo v = FileVersionInfo.GetVersionInfo(file);
                    if (name == null && !string.IsNullOrWhiteSpace(v.ProductName)) name = v.ProductName.Trim();
                    if (company == null && !string.IsNullOrWhiteSpace(v.CompanyName)) company = v.CompanyName.Trim();
                    if (version == null && (v.FileMajorPart > 0 || v.FileMinorPart > 0) && v.FileMajorPart < 256 && v.FileMinorPart < 256)
                        version = v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart;
                }
                catch (Exception) { }
            }
            review.PackageName.Text = name ?? Path.GetFileNameWithoutExtension(data.SetupFile ?? setupPath ?? "");
            review.Manufacturer.Text = company ?? Settings.Get(PrefKeys.Manufacturer, "");
            review.Version.Text = version ?? "1.0.0";
            foreach (string p in data.Problems) Log(p);
            review.Show(data);
            ShowState(State.Review);
        }

        static string TempFolder()
        {
            return Path.Combine(Path.Combine(Path.GetTempPath(), "PackVice"), "cap-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        }

        void ChooseCapture()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "PackVice captures (*.pvcap)|*.pvcap";
                if (d.ShowDialog(FindForm()) == DialogResult.OK) OpenCapture(d.FileName);
            }
        }

        void OpenCapture(string path)
        {
            if (state == State.Waiting) return;
            string to = TempFolder();
            CaptureData data = null;
            Run("Opening " + Path.GetFileName(path), delegate () { data = CaptureFile.Load(path, to); }, delegate
            {
                Forget();
                extracted = to;
                Review(data, null);
                if (Host != null) Host.AddRecent(path, Id);
            });
        }

        // The copies of the capture that was open before.
        void Forget()
        {
            string old = extracted;
            extracted = null;
            if (old == null) return;
            try { Directory.Delete(old, true); }
            catch (Exception) { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (watch != null) watch.Dispose();
                Forget();
            }
            base.Dispose(disposing);
        }

        void SaveCapture()
        {
            CaptureData data = review.Data;
            if (state != State.Review || data == null) return;
            string path = AskTarget("PackVice captures (*.pvcap)|*.pvcap", SafeName(review.PackageName.Text) + ".pvcap");
            if (path == null) return;
            Run("Saving " + Path.GetFileName(path), delegate () { CaptureFile.Save(data, path); }, delegate
            {
                ShowDone("Saved the capture " + Path.GetFileName(path) + ".", path, OpenFolderAction(path, "Show the file"));
            });
        }

        static string SafeName(string name)
        {
            string s = (name ?? "").Trim();
            foreach (char bad in Path.GetInvalidFileNameChars()) s = s.Replace(bad, '-');
            return s.Length == 0 ? "capture" : s;
        }

        string AskTarget(string filter, string name)
        {
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = filter;
                d.FileName = name;
                string dir = Settings.Get(PrefKeys.OutputFolder, "");
                if (Directory.Exists(dir)) d.InitialDirectory = dir;
                return d.ShowDialog(FindForm()) == DialogResult.OK ? d.FileName : null;
            }
        }

        void BuildMsi()
        {
            CaptureData data = review.Data;
            if (state != State.Review || data == null) return;
            string name = review.PackageName.Text.Trim(), manufacturer = review.Manufacturer.Text.Trim(), version = review.Version.Text.Trim();
            // The same product keeps its upgrade code, so a newer build replaces the older one.
            string upgrade = "{" + MsiBuilder.StableGuid(new Guid("6b1f8b0e-6d2a-4c55-9b8a-2f0c7a1e9d34"), (manufacturer + "|" + name).ToLowerInvariant()).ToString().ToUpperInvariant() + "}";
            CaptureMsiResult made;
            try
            {
                made = CaptureToMsi.Make(data, name, manufacturer, version, upgrade);
                MsiBuilder.Validate(made.Project);
            }
            catch (ArgumentException ex) { Error(ex); return; }
            string path = AskTarget("Windows Installer (*.msi)|*.msi", SafeName(name) + " " + SafeName(version) + ".msi");
            if (path == null) return;
            Run("Building " + Path.GetFileName(path), delegate (IJob job) { MsiBuilder.BuildFile(made.Project, path, job.Log); }, delegate
            {
                Usage.Count(UsageCounters.CaptureMsi);
                Built(path, made.Warnings, "Built " + Path.GetFileName(path) + ".", new ResultAction("Test in Sandbox", Glyph.Sandbox, delegate { TestMsi(path); }));
            });
        }

        void BuildMsix()
        {
            CaptureData data = review.Data;
            if (state != State.Review || data == null) return;
            MsixOptions o = new MsixOptions();
            o.DisplayName = review.PackageName.Text.Trim();
            o.Name = MsixManifest.CleanName(o.DisplayName);
            o.PublisherDisplayName = review.Manufacturer.Text.Trim();
            o.Publisher = review.Publisher.Text.Trim();
            o.Version = MsixManifest.CleanVersion(review.Version.Text);
            o.Compress = Settings.GetBool(CaptureSettings.CompressKey, true);
            string problem = MsixManifest.PublisherProblem(o.Publisher);
            if (problem == null && o.Version == null) problem = "The version must look like 1.2.3, each part 65535 or less.";
            if (problem == null && (o.DisplayName.Length == 0 || o.PublisherDisplayName.Length == 0)) problem = "Enter the product name and the manufacturer.";
            if (problem != null) { Error(new ArgumentException(problem)); return; }
            string path = AskTarget("MSIX package (*.msix)|*.msix", SafeName(o.DisplayName) + " " + o.Version + ".msix");
            if (path == null) return;
            MsixResult made = null;
            Run("Building " + Path.GetFileName(path), delegate (IJob job) { made = MsixBuilder.Build(data, o, path, job.Log); }, delegate
            {
                Usage.Count(UsageCounters.MsixBuild);
                Built(path, made.Warnings, "Built " + Path.GetFileName(path) + ". Sign it before it can be installed.",
                    new ResultAction("Sign it", Glyph.Shield, delegate { Go(PageIds.Sign, Handoff.ForPath(path)); }));
            });
        }

        void Built(string path, List<string> warnings, string headline, ResultAction next)
        {
            foreach (string w in warnings) Log(w);
            string detail = warnings.Count == 0 ? path : warnings[0] + (warnings.Count > 1 ? " (" + (warnings.Count - 1).ToString(CultureInfo.InvariantCulture) + " more in Activity)" : "");
            ShowDone(headline, detail, next, OpenFolderAction(path, "Open folder"));
        }

        void TestMsi(string path)
        {
            AppPackage pkg = null;
            Func<string, AppPackage> guess = Services.GuessPackage;
            try { if (guess != null) pkg = guess(path); }
            catch (Exception ex) { Log("Could not read " + Path.GetFileName(path) + ": " + ex.Message); }
            if (pkg == null)
            {
                pkg = new AppPackage();
                pkg.SourceFolder = Path.GetDirectoryName(path);
                pkg.SetupFile = Path.GetFileName(path);
            }
            Go(PageIds.Sandbox, Handoff.ForPackage(HandoffActions.Test, pkg));
        }

        // ---------- screenshots ----------

        static CaptureData Example()
        {
            CaptureData d = new CaptureData();
            d.SetupFile = "ExampleNotes-Setup.exe";
            d.Roots["ProgramFiles64"] = @"C:\Program Files";
            Action<string, string, long, string> file = delegate (string token, string rel, long size, string change)
            {
                CapturedFile f = new CapturedFile();
                f.Token = token;
                f.Relative = rel;
                f.Size = size;
                f.Change = change;
                f.Path = rel;
                f.Stored = "x";
                d.Files.Add(f);
            };
            file("ProgramFiles64", @"Example Notes\notes.exe", 4200000, "added");
            file("ProgramFiles64", @"Example Notes\notes.dll", 830000, "added");
            file("ProgramFiles64", @"Example Notes\help\notes.chm", 64000, "added");
            file("ProgramFiles64", @"Example Notes\sync\notes-sync.exe", 310000, "added");
            file("CommonAppData", @"Example Notes\settings.ini", 2000, "added");
            file("LocalAppData", @"Temp\is-4FK2.tmp\setup.tmp", 1200000, "added");
            file("System64", "licensing.dat", 9000, "changed");
            file("AppData", @"Example Notes\user.json", 300, "added");
            Action<string, string, string, object> value = delegate (string key, string name, string type, object v)
            {
                CapturedRegistry r = new CapturedRegistry();
                r.Key = key;
                r.Name = name;
                r.Type = type;
                r.Value = v;
                d.Registry.Add(r);
            };
            value(@"SOFTWARE\Example Software\Notes", "InstallDir", "sz", @"C:\Program Files\Example Notes\");
            value(@"SOFTWARE\Example Software\Notes", "Version", "sz", "4.2.1");
            value(@"SOFTWARE\Example Software\Notes", "AutoUpdate", "dword", 0);
            value(@"SOFTWARE\Classes\.exnote", "", "sz", "Example.Note");
            value(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\ExampleNotes", "DisplayName", "sz", "Example Notes");
            CapturedShortcut link = new CapturedShortcut();
            link.Name = "Example Notes";
            link.Token = "ProgramMenu";
            link.Relative = @"Example Notes.lnk";
            link.Target = @"C:\Program Files\Example Notes\notes.exe";
            d.Shortcuts.Add(link);
            CapturedService service = new CapturedService();
            service.Name = "ExampleSync";
            service.DisplayName = "Example Notes Sync";
            service.ImagePath = "\"C:\\Program Files\\Example Notes\\sync\\notes-sync.exe\"";
            service.Start = 2;
            d.Services.Add(service);
            CaptureFilters.Apply(d, null);
            return d;
        }

        public override void Shot(ShotRequest r)
        {
            string s = r == null ? null : r.Select;
            setup.Text = @"C:\Packages\Example Notes\ExampleNotes-Setup.exe";
            if (s == "waiting")
            {
                options = new CaptureOptions();
                run = new TestEnvRun();
                run.Title = "Windows Sandbox";
                ShowState(State.Waiting);
                Waiting(CaptureScripts.StepWaiting);
            }
            else if (s == "review" || s == "registry" || s == "shortcuts" || s == "built")
            {
                review.PackageName.Text = "Example Notes";
                review.Manufacturer.Text = "Example Software";
                review.Version.Text = "4.2.1";
                review.Publisher.Text = "CN=Example Software, C=DK";
                review.Show(Example());
                ShowState(State.Review);
                review.Tab = s == "registry" ? 1 : s == "shortcuts" ? 2 : 0;
                if (s == "built")
                    ShowDone("Built Example Notes 4.2.1.0.msix. Sign it before it can be installed.", "The service ExampleSync is left out: services are not converted to MSIX.",
                        new ResultAction("Sign it", Glyph.Shield, null), new ResultAction("Open folder", Glyph.Folder, null));
            }
            setup.Select(0, 0);
        }
    }
}
