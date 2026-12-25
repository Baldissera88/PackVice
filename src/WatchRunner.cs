namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Threading;

    public sealed class WatchRunOptions
    {
        // Only one app: its id or name.
        public string App;
        // Says what would happen; writes and downloads nothing.
        public bool DryRun;
        // Asks the sources and stops.
        public bool CheckOnly;
        public bool Manual;
        public int MaxSteps = 10;
    }

    public sealed class WatchAppResult
    {
        public string Id, Name, InLibrary, Newest, Source, Next, Error;
        public WatchStage Stage;
        public DateTime LastCheckUtc = DateTime.MinValue;
        public List<string> Done = new List<string>();
        // A CliExit code.
        public int Code;
    }

    // Takes every watched app of the library as far as the rules allow: download, build, test, publish to the pilot group,
    // widen. The state is written after every step, so a stopped run goes on where it was.
    public sealed class WatchRunner
    {
        public const long MaxDownload = 4L * 1024 * 1024 * 1024;
        public const string NoTesting = "Testing is not available in this build.";

        public LibraryStore Store;
        public IHttp Http = Services.Http;
        public Func<IWingetCatalog> Catalog;
        public string DownloadRoot;
        public Func<DateTime> Clock = Automation.Clock;
        public Func<string, ITestEnvironment> Environments = TestEnvironments.Create;
        public Func<ITestEnvironment, SandboxOptions, IJob, SandboxReport> RunTest = TestRunner.RunToEnd;
        public Func<ITokenSource> SignIn = Automation.SignIn;
        public Func<string, AppPackage> Guess = Services.GuessPackage;
        // Puts the defaults of a blueprint on a new version. null: none.
        public Action<LibraryApp, AppPackage> ApplyBlueprint;

        IJob job;
        bool unattended;
        IGraphClient graph;
        IWingetCatalog catalog;

        // A step that cannot work until something changes.
        sealed class BlockedException : Exception
        {
            public BlockedException(string message) : base(message) { }
        }

        // A step that can work at the next run.
        sealed class LaterException : Exception
        {
            public readonly int Code;
            public LaterException(string message, int code) : base(message) { Code = code; }
        }

        public WatchRunner(LibraryStore store)
        {
            Store = store;
            Catalog = DefaultCatalog;
            // The app's blueprint fills what the new version does not have yet; the app's own settings stay.
            ApplyBlueprint = delegate (LibraryApp app, AppPackage p)
            {
                Blueprint bp = BlueprintFor(app);
                if (bp != null) bp.Apply(p, false);
            };
        }

        // The blueprint chosen for the app (Library > app), or null.
        public static Func<LibraryApp, Blueprint> BlueprintFor = delegate (LibraryApp app)
        {
            object id;
            if (app == null || app.Extra == null || !app.Extra.TryGetValue(Blueprint.ExtraKey, out id) || !(id is string)) return null;
            try { return BlueprintStore.Find(BlueprintStore.Default().List(new System.Collections.Generic.List<string>()), (string)id); }
            catch (Exception) { return null; }
        };

        // The pilot group of Watch settings, else the one in the app's blueprint. A value that is no ID is returned as it is.
        public static string PilotGroupOf(LibraryApp app, WatchConfig c)
        {
            string id = Guids.Clean(c.PilotGroup);
            if (id != null) return id;
            Blueprint bp = BlueprintFor(app);
            if (bp != null) id = Guids.Clean(bp.PilotGroupId);
            return id ?? c.PilotGroup;
        }

        // Like the Winget page: the index names the newest version also when GitHub allows no more requests.
        IWingetCatalog DefaultCatalog()
        {
            if (Http == null) throw new WingetException("Downloads are not available in this build.");
            GitHubCatalog github = new GitHubCatalog(Http);
            IndexCatalog index = new IndexCatalog(Http, github, IndexCatalog.DefaultFolder(), Settings.GetInt(PrefKeys.WingetIndexMaxAgeHours, 24, 1, 720));
            return index.Load(false, null, job.Cancel) ? (IWingetCatalog)index : github;
        }

        public static bool AllowUnhashed
        {
            get { return Policy.IsOn(PolicyNames.AllowUnhashedDownloads) || Settings.GetBool(PrefKeys.WatchAllowUnhashed, false); }
        }

        public List<WatchAppResult> Run(WatchRunOptions o, IJob runJob)
        {
            job = runJob;
            // Run next step in the window is pressed by a person; the command line and the scheduled task are not.
            unattended = !o.Manual || Cli.Running;
            graph = null;
            catalog = null;
            List<WatchAppResult> results = new List<WatchAppResult>();
            if (Policy.IsOn(PolicyNames.DisableUpdateWatch)) throw new LibraryException("The update watch is turned off by your organization.");
            if (!Directory.Exists(Store.Root)) return results;

            List<LibraryApp> apps = new List<LibraryApp>();
            if (string.IsNullOrEmpty(o.App)) apps = Store.List(null);
            else
            {
                string problem;
                LibraryApp one = Automation.FindApp(Store, o.App, out problem);
                if (one == null) throw new LibraryException(problem);
                if (WatchConfig.Read(one) == null) throw new LibraryException(one.Name + " is not watched.");
                apps.Add(one);
            }

            // One run at a time on one library, also from another PC on a share.
            FileStream gate = null;
            try
            {
                if (!o.DryRun)
                {
                    try { gate = new FileStream(Path.Combine(Store.Root, ".watch.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                    catch (IOException) { throw new LibraryException("Another update watch is working on this library."); }
                }
                foreach (LibraryApp app in apps)
                {
                    WatchConfig c = WatchConfig.Read(app);
                    if (c == null) continue;
                    job.Cancel.ThrowIfCancellationRequested();
                    results.Add(RunApp(app, c, o));
                }
            }
            finally { if (gate != null) gate.Dispose(); }
            return results;
        }

        WatchAppResult RunApp(LibraryApp app, WatchConfig c, WatchRunOptions o)
        {
            WatchAppResult res = new WatchAppResult();
            res.Id = app.Id;
            res.Name = app.Name;
            res.Source = c.SourceText(app);
            res.InLibrary = app.Latest == null ? null : app.Latest.Version;
            string folder = Store.FolderOf(app);
            WatchState s;
            try { s = WatchState.Load(folder); }
            catch (Exception ex)
            {
                res.Stage = WatchStage.Blocked;
                res.Error = res.Next = ex.Message;
                res.Code = CliExit.Failed;
                return res;
            }

            s.LastError = null;
            string problem = c.Problem(app);
            try
            {
                if (problem != null) throw new WingetException(problem);
                Check(app, c, s);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                // A source that cannot be asked does not stop a pilot from being widened.
                s.LastError = res.Error = ex.Message;
                res.Code = CliExit.Failed;
                job.Log(app.Name + ": " + ex.Message);
            }
            if (!o.DryRun) s.Save(folder);

            bool manual = o.Manual;
            string pilotGroup = PilotGroupOf(app, c);
            for (int i = 0; i < o.MaxSteps && !o.DryRun && !o.CheckOnly; i++)
            {
                WatchDecision d = WatchPlanner.Next(c, s, Clock(), manual, pilotGroup);
                if (d.Step == WatchStep.None) break;
                if (s.Stage == WatchStage.Blocked)
                {
                    s.Stage = s.BlockedAt;
                    s.Reason = null;
                }
                try
                {
                    job.Cancel.ThrowIfCancellationRequested();
                    job.Log(app.Name + ": " + d.Text);
                    LibraryApp fresh = Store.Load(app.Id);
                    if (fresh == null) break;
                    Step(d.Step, fresh, c, s);
                    res.Done.Add(d.Text);
                    s.Save(folder);
                }
                catch (OperationCanceledException) { s.Save(folder); throw; }
                catch (BlockedException ex) { Stop(app, s, res, ex.Message); break; }
                catch (WingetException ex) { Later(app, s, res, ex.Message, CliExit.Failed); break; }
                catch (LaterException ex) { Later(app, s, res, ex.Message, ex.Code); break; }
                catch (SignInNeededException ex) { Later(app, s, res, ex.Message, CliExit.SignIn); break; }
                catch (GraphException ex) { Later(app, s, res, ex.Message, CliExit.Failed); break; }
                catch (Exception ex) { Later(app, s, res, ex.Message, CliExit.Failed); break; }
                finally { s.Save(folder); }
                // One press of Run next step goes past one wait, not past every one after it.
                if (manual && (d.Step == WatchStep.Publish || d.Step == WatchStep.Widen)) break;
            }

            LibraryApp after = Store.Load(app.Id);
            if (after != null && after.Latest != null) res.InLibrary = after.Latest.Version;
            res.Newest = s.SourceNewest;
            res.Stage = s.Stage;
            res.LastCheckUtc = s.LastCheckUtc;
            res.Next = WatchPlanner.Next(c, s, Clock(), false, pilotGroup).Text;
            if (res.Error == null) res.Error = s.LastError;
            return res;
        }

        void Stop(LibraryApp app, WatchState s, WatchAppResult res, string reason)
        {
            s.Block(reason);
            res.Error = reason;
            res.Code = CliExit.Failed;
            job.Log(app.Name + " is blocked: " + reason);
        }

        void Later(LibraryApp app, WatchState s, WatchAppResult res, string reason, int code)
        {
            s.LastError = res.Error = reason;
            res.Code = code;
            job.Log(app.Name + ": " + reason);
        }

        // ---------- check ----------

        IWingetCatalog Winget
        {
            get
            {
                if (Policy.IsOn(PolicyNames.DisableWinget)) throw new WingetException("Winget is turned off by your organization.");
                if (catalog == null) catalog = Catalog();
                return catalog;
            }
        }

        void Check(LibraryApp app, WatchConfig c, WatchState s)
        {
            string newest;
            GitHubRelease release = null;
            if (c.Source == WatchConfig.GitHub)
            {
                release = GitHubReleases.Latest(Http, c.GitHubRepo, c.AssetPattern, job.Cancel);
                newest = release.Version;
            }
            else
            {
                WingetPackage p = Winget.Find(app.WingetId, job.Cancel);
                if (p == null || p.Versions.Count == 0) throw new WingetException("Winget has no package " + app.WingetId + ".");
                newest = p.Versions[0];
            }
            WatchPlanner.Observe(s, newest, app.Latest == null ? null : app.Latest.Version, Clock());
            // A file that was replaced under the same version number gives a new address or digest.
            if (release != null && s.Version == release.Version
                && (s.Stage == WatchStage.Found || (s.Stage == WatchStage.Blocked && s.BlockedAt == WatchStage.Found)))
            {
                s.Url = release.Url;
                s.Sha256 = release.Sha256;
            }
        }

        // ---------- steps ----------

        void Step(WatchStep step, LibraryApp app, WatchConfig c, WatchState s)
        {
            switch (step)
            {
                case WatchStep.Download: Download(app, c, s); break;
                case WatchStep.Build: Build(app, c, s); break;
                case WatchStep.Test: Test(app, c, s); break;
                case WatchStep.Publish: Publish(app, c, s); break;
                case WatchStep.Widen: Widen(app, s); break;
            }
        }

        // The installer of a winget manifest that fits the app: the same kind (MSI or not) as the last version, x64 and
        // machine wide first. null when none is of that kind.
        public static WingetInstaller PickInstaller(WingetManifest m, LibraryApp app)
        {
            LibraryVersion last = app.Latest;
            bool? msi = last == null || string.IsNullOrEmpty(last.SetupFile) ? (bool?)null : last.SetupFile.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
            bool user = app.Template != null && app.Template.Context == InstallContext.User;
            WingetInstaller best = null;
            int bestScore = -1;
            foreach (WingetInstaller i in m.Installers)
            {
                string type = i.EffectiveType;
                if (type == "msix" || type == "appx" || type == "portable" || string.Equals(i.InstallerType, "zip", StringComparison.OrdinalIgnoreCase)) continue;
                if (msi.HasValue && WingetPackageBuilder.IsMsiType(type) != msi.Value) continue;
                string arch = (i.Architecture ?? "").ToLowerInvariant();
                int score = arch == "x64" ? 30 : arch == "neutral" ? 20 : arch == "x86" ? 10 : 0;
                string scope = (i.Scope ?? "").ToLowerInvariant();
                if (scope == (user ? "user" : "machine")) score += 2;
                else if (scope.Length == 0) score += 1;
                if (score > bestScore) { best = i; bestScore = score; }
            }
            return best;
        }

        WingetManifest Manifest(LibraryApp app, WatchState s, out WingetInstaller installer)
        {
            WingetManifest m = Winget.GetManifest(app.WingetId, s.Version, job.Cancel);
            if (m == null) throw new WingetException("Winget has no manifest of " + app.WingetId + " " + s.Version + ".");
            installer = PickInstaller(m, app);
            if (installer == null) throw new BlockedException("Winget has no installer of the same kind as the last version (MSI or EXE).");
            return m;
        }

        void Download(LibraryApp app, WatchConfig c, WatchState s)
        {
            string url = s.Url, sha = s.Sha256, name;
            if (c.Source == WatchConfig.Winget)
            {
                WingetInstaller i;
                WingetManifest m = Manifest(app, s, out i);
                url = i.Url;
                sha = i.Sha256;
                name = WingetDownload.FileName(m, i);
            }
            else
            {
                if (string.IsNullOrEmpty(url)) throw new LaterException("The download address is not known. Run the check again.", CliExit.Failed);
                name = url.Substring(url.LastIndexOf('/') + 1);
                name = Uri.UnescapeDataString(name);
                if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.IndexOfAny(new char[] { '/', '\\', ':' }) >= 0 || name.StartsWith(".", StringComparison.Ordinal))
                    throw new BlockedException("The file name of the download cannot be used.");
            }
            if (string.IsNullOrEmpty(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new BlockedException("The source gives no https address for the installer.");
            if (!WingetDownload.IsSha256(sha))
            {
                if (!AllowUnhashed) throw new BlockedException("The source gives no SHA256 for the download, so it cannot be checked. Turn on Allow downloads without a hash in Settings > Automation to use it anyway.");
                sha = null;
            }
            string ext = Path.GetExtension(name).ToLowerInvariant();
            if (ext != ".msi" && ext != ".exe") throw new BlockedException("The update watch builds packages from MSI and EXE files only, not " + name + ".");

            string root = string.IsNullOrEmpty(DownloadRoot) ? Path.Combine(WingetDownload.DefaultFolder(), "watch") : DownloadRoot;
            string dir = Path.Combine(Path.Combine(root, app.Id), LibraryStore.Slug(s.Version) + "-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture));
            string file = Path.Combine(dir, name);
            if (Http == null) throw new LaterException("Downloads are not available in this build.", CliExit.Failed);
            int last = -1;
            HttpResult r = Http.Download(url, file, sha, MaxDownload, delegate (long got, long all)
            {
                int pct = all > 0 ? (int)(got * 100 / all) : -1;
                if (pct != last) { last = pct; job.Progress(pct, "Downloading " + name); }
            }, job.Cancel);
            if (r.Status == -2) throw new BlockedException("The download did not match the SHA256 of the source. The file was deleted.");
            if (r.Status == -1) throw new BlockedException("The download was refused. " + r.Error);
            if (!r.Ok || !System.IO.File.Exists(file)) throw new LaterException("The download failed. " + r.Error, CliExit.Failed);
            s.File = file;
            s.Url = url;
            s.Sha256 = LibraryStore.HashFile(file);
            s.Stage = WatchStage.Downloaded;
        }

        // Files of the last version that the commands name (a transform, an answer file) go with the new installer.
        static void CopyCompanions(LibraryVersion last, string folder)
        {
            if (last == null || string.IsNullOrEmpty(last.SourceFolder) || !Directory.Exists(last.SourceFolder)) return;
            string commands = (last.InstallCommand ?? "") + "\n" + (last.UninstallCommand ?? "");
            foreach (string f in Directory.GetFiles(last.SourceFolder))
            {
                string n = Path.GetFileName(f);
                if (string.Equals(n, last.SetupFile, StringComparison.OrdinalIgnoreCase) || commands.IndexOf(n, StringComparison.OrdinalIgnoreCase) < 0) continue;
                string target = Path.Combine(folder, n);
                if (!System.IO.File.Exists(target)) System.IO.File.Copy(f, target);
            }
        }

        void Build(LibraryApp app, WatchConfig c, WatchState s)
        {
            LibraryVersion last = app.Latest;
            if (last == null) throw new BlockedException("The app has no version in the library. Add the first one yourself.");
            string ext = Path.GetExtension(last.SetupFile ?? "").ToLowerInvariant();
            if (ext != ".msi" && ext != ".exe") throw new BlockedException("The last version starts " + last.SetupFile + ". The update watch does not update wrapped apps.");
            if (string.IsNullOrEmpty(s.File) || !System.IO.File.Exists(s.File) || !string.Equals(LibraryStore.HashFile(s.File), s.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                s.Stage = WatchStage.Found;
                throw new LaterException("The downloaded file is gone or changed. It is downloaded again at the next run.", CliExit.Failed);
            }

            AppPackage guessed = null;
            if (c.Source == WatchConfig.Winget)
            {
                WingetInstaller i;
                WingetManifest m = Manifest(app, s, out i);
                guessed = WingetPackageBuilder.Build(m, i, s.File);
            }
            else
            {
                try { if (Guess != null) guessed = Guess(s.File); }
                catch (Exception ex) { job.Log("The setup file could not be read: " + ex.Message); }
                if (guessed == null) guessed = new AppPackage();
                // The release names the version; the file version of an EXE is often written another way.
                if (!guessed.IsMsi || string.IsNullOrEmpty(guessed.Version)) guessed.Version = s.Version;
                guessed.InstallerUrl = s.Url;
                guessed.InstallerSha256 = s.Sha256;
            }

            CopyCompanions(last, Path.GetDirectoryName(s.File));
            NewVersionPlan plan = NewVersionPlanner.Plan(app, s.File, guessed);
            AppPackage p = plan.Package;
            if (ApplyBlueprint != null) ApplyBlueprint(app, p);
            if (string.IsNullOrEmpty(p.Version)) p.Version = s.Version;
            // Not published yet.
            p.IntuneAppId = null;
            foreach (string w in plan.Warnings) job.Log(app.Name + ": " + w);
            if (string.IsNullOrEmpty(p.InstallCommand)) throw new BlockedException("There is no install command. Add the version yourself.");
            if (p.Detection.Count == 0) throw new BlockedException("There is no detection rule. Add the version yourself.");
            bool newMsi = p.SetupFile.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
            foreach (AppRule rule in p.Detection)
                if (rule.Kind == RuleKind.MsiProductCode && newMsi && (guessed == null || string.IsNullOrEmpty(guessed.ProductCode)))
                    throw new BlockedException("The product code of the new MSI could not be read. Add the version yourself.");
            LibraryVersion same = app.Find(p.Version);
            if (same != null && !string.IsNullOrEmpty(same.IntuneAppId))
                throw new BlockedException("The new file says version " + p.Version + ", which the library has already published.");

            string intunewin = IntuneWin.Create(p.SourceFolder, p.SetupFile, Store.BuildsFolder(app, p.Version), delegate (string t) { job.Log(t); });
            for (int attempt = 0; ; attempt++)
            {
                LibraryVersion v = Store.AddVersion(app, p);
                v.IntuneWin = "builds\\" + Path.GetFileName(Path.GetDirectoryName(intunewin)) + "\\" + Path.GetFileName(intunewin);
                v.IntuneAppId = null;
                try { Store.Save(app); break; }
                catch (LibraryConflictException)
                {
                    if (attempt >= 3) throw;
                    app = Store.Load(app.Id);
                }
            }
            s.LibraryVersion = p.Version;
            s.Stage = WatchStage.Built;
        }

        AppPackage Built(LibraryApp app, WatchState s, out LibraryVersion v)
        {
            v = app.Find(s.LibraryVersion);
            AppPackage p = v == null ? null : Store.ToPackage(app, v);
            if (p == null || string.IsNullOrEmpty(p.IntuneWinPath) || !System.IO.File.Exists(p.IntuneWinPath))
            {
                s.Stage = WatchStage.Downloaded;
                throw new LaterException("The package of " + s.Version + " is gone. It is built again at the next run.", CliExit.Failed);
            }
            return p;
        }

        void Test(LibraryApp app, WatchConfig c, WatchState s)
        {
            LibraryVersion v;
            AppPackage p = Built(app, s, out v);
            // The test unpacks the .intunewin, so it tests what is published.
            p.SourceFolder = null;

            ITestEnvironment env = Environments == null ? null : Environments(c.Environment);
            if (env == null) throw new BlockedException(NoTesting);
            ITestRecordStore records = PublishGate.Store();
            if (records == null) throw new BlockedException("Test records cannot be saved in this build.");
            HyperVEnvironment vm = env as HyperVEnvironment;
            if (vm != null) vm.Unattended = unattended;
            TestEnvStatus status = env.Check();
            if (status != null && !status.Ready) throw new LaterException("The test cannot run now. " + status.Problem, CliExit.NoEnvironment);

            SandboxOptions o = SandboxOptions.FromSettings();
            o.Package = p;
            o.Discover = false;
            o.Uninstall = UninstallMode.Right;
            o.CloseWhenDone = true;
            o.AsSystem = p.Context == InstallContext.System;
            string fingerprint = Automation.Fingerprint(p.IntuneWinPath, p, null);
            SandboxReport report;
            try { report = RunTest(env, o, job); }
            catch (NotSupportedException) { throw new BlockedException(NoTesting); }

            // TestRunner has saved the record of this run; it is only made here when it could not.
            TestRecord record = string.IsNullOrEmpty(report.Folder) ? null : records.All(fingerprint).Find(delegate (TestRecord x)
            {
                return string.Equals(x.ResultsFolder, report.Folder, StringComparison.OrdinalIgnoreCase);
            });
            if (record == null)
            {
                record = TestRecorder.From(report, o, fingerprint, env.Kind, false);
                record.IntuneWinSha256 = LibraryStore.HashFile(p.IntuneWinPath);
                record.LibraryAppId = app.Id;
                record.Version = v.Version;
                records.Save(record);
            }
            // Not finished is not failed: the version stays where it is and is tested again.
            if (record.Outcome == TestRecord.Incomplete)
                throw new LaterException("The test of " + v.Version + " did not finish and is tried again at the next run. "
                    + (record.Problems.Count > 0 ? record.Problems[0] : ""), CliExit.Failed);
            if (!record.PassesGate)
            {
                string why = record.Problems.Count > 0 ? record.Problems[0] : "The test did not finish.";
                throw new BlockedException("The test of " + v.Version + " did not pass. " + why);
            }
            s.Stage = WatchStage.Tested;
        }

        IGraphClient Graph(LibraryApp app)
        {
            if (graph == null) graph = Automation.Graph(SignIn(), delegate (string t) { job.Log(t); });
            if (!string.IsNullOrEmpty(app.TenantId) && !string.IsNullOrEmpty(graph.TenantId) && !string.Equals(app.TenantId, graph.TenantId, StringComparison.OrdinalIgnoreCase))
                throw new LaterException("The app was published to another tenant than the sign-in is for. Nothing is published.", CliExit.SignIn);
            return graph;
        }

        void Publish(LibraryApp app, WatchConfig c, WatchState s)
        {
            LibraryVersion v;
            AppPackage p = Built(app, s, out v);
            // Only the pilot group. The assignments of the app come with Widen.
            AppAssignment pilot = new AppAssignment();
            pilot.Intent = AssignmentIntent.Required;
            pilot.Target = AssignmentTarget.Group;
            pilot.GroupId = Guids.Clean(PilotGroupOf(app, c));
            if (pilot.GroupId == null) throw new LaterException("The pilot group is not a group object ID. Set it in Watch settings.", CliExit.Usage);
            p.Assignments = new List<AppAssignment>();
            p.Assignments.Add(pilot);

            if (s.AssignPending && s.NewAppId != null)
            {
                Automation.Publisher(Graph(app), job.Cancel).Assign(s.NewAppId, p.Assignments, job);
                Published(app, p, s, s.NewAppId, graph.TenantId);
                return;
            }

            ITestRecordStore records = PublishGate.Store();
            string gateFingerprint = Automation.Fingerprint(p.IntuneWinPath, p, null);
            GateResult gate = PublishGate.Check(gateFingerprint, records, p.Context);
            if (!gate.Allowed)
            {
                // No test of the package as it is now (commands or rules were edited): the next run tests it again.
                if (gate.Record == null) s.Stage = WatchStage.Built;
                throw new LaterException(gate.Reason, CliExit.GateBlocked);
            }
            if (gate.Overridden) TestGate.RecordOverride(gateFingerprint, app.Name);

            IGraphClient g = Graph(app);
            string previous = Guids.IsGuid(app.IntuneAppId) ? app.IntuneAppId : null;
            PublishRequest r = new PublishRequest();
            r.Package = p;
            r.Info = IntuneWinFile.Read(p.IntuneWinPath);
            r.Mode = previous != null && c.Mode == WatchConfig.Supersede ? HandoffActions.PublishSupersede : HandoffActions.PublishNew;
            r.TargetAppId = r.Mode == HandoffActions.PublishSupersede ? previous : null;
            r.SupersedenceType = c.SupersedenceType;
            r.Assign = true;
            p.IntuneAppId = null;
            s.PreviousAppId = previous;

            IntunePublisher publisher = Automation.Publisher(g, job.Cancel);
            PublishResult result;
            try { result = publisher.Publish(r, job); }
            catch (PublishException ex)
            {
                if (ex.Step == PublishStep.Assign && ex.AppId != null)
                {
                    s.NewAppId = ex.AppId;
                    s.AssignPending = true;
                }
                else if (ex.CanDelete && ex.AppId != null)
                {
                    // Nobody is there to press Delete, and the next run would make a second one.
                    try { publisher.DeleteApp(ex.AppId); job.Log("The half-made app was deleted."); }
                    catch (Exception del) { job.Log("The half-made app " + ex.AppId + " could not be deleted: " + del.Message); }
                }
                if (ex.Cancelled) throw new OperationCanceledException(job.Cancel);
                throw new LaterException(ex.Message, CliExit.Failed);
            }
            Published(app, p, s, result.AppId, result.TenantId);
        }

        void Published(LibraryApp app, AppPackage p, WatchState s, string appId, string tenantId)
        {
            s.NewAppId = appId;
            s.AssignPending = false;
            s.PublishedUtc = Clock();
            s.Stage = WatchStage.PilotPublished;
            PublishResult r = new PublishResult();
            r.Package = p;
            r.AppId = appId;
            r.TenantId = tenantId;
            r.Utc = s.PublishedUtc;
            LibraryHooks.Record(r);
            Usage.Count(UsageCounters.WatchPublish);
        }

        // Adds what the old app is assigned to, to the new one. The assignments go over as Intune gave them, so filters and
        // install settings stay.
        void Widen(LibraryApp app, WatchState s)
        {
            if (s.PreviousAppId == null)
            {
                job.Log(app.Name + ": there is no older app, so there is nothing to add to the pilot group.");
                s.Stage = WatchStage.Widened;
                return;
            }
            IGraphClient g = Graph(app);
            IntuneApps apps = new IntuneApps(g);
            List<Dictionary<string, object>> merged = apps.GetAssignments(s.NewAppId, job.Cancel);
            HashSet<string> have = new HashSet<string>();
            foreach (Dictionary<string, object> a in merged) have.Add(TargetKey(a));
            int added = 0;
            foreach (Dictionary<string, object> a in apps.GetAssignments(s.PreviousAppId, job.Cancel))
                if (have.Add(TargetKey(a))) { merged.Add(a); added++; }
            if (added > 0)
            {
                GraphResponse r = g.Send("POST", IntuneAppJson.AppUrl(s.NewAppId) + "/assign", IntuneAppJson.Assign(null, merged), null, job.Cancel);
                if (r.Status == 404) throw new BlockedException("The new app is no longer in Intune.");
                if (!r.Ok) throw new LaterException(GraphErrors.Explain(r.Status, GraphErrors.ServiceMessage(r), "assign the app", SignInConfig.AppsPermission), CliExit.Failed);
            }
            job.Log(app.Name + ": " + added.ToString(CultureInfo.InvariantCulture) + " assignments of the old app added.");
            s.Stage = WatchStage.Widened;
        }

        static string TargetKey(Dictionary<string, object> assignment)
        {
            Dictionary<string, object> t = Json.Get(assignment, "target") as Dictionary<string, object>;
            return (Json.Text(Json.Get(t, "@odata.type")) ?? "").Replace("#", "").ToLowerInvariant() + "|" + (Json.Text(Json.Get(t, "groupId")) ?? "").ToLowerInvariant();
        }
    }
}
