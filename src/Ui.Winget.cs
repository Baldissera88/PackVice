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

    // Looks up an app in the winget catalog, shows its versions and installers, downloads one with a hash check and hands
    // the result to the other pages.
    public class WingetPage : ToolPage
    {
        readonly TextBox query = Ui.Text("");
        readonly ListView results = MakeList();
        readonly ListView installers = MakeList();
        readonly ComboBox versions = new ComboBox();
        readonly Label hint = new Label();
        readonly Label title = new Label();
        readonly Label footer = new Label();
        readonly TextBox info = new TextBox();
        readonly ToolTip tip = new ToolTip();
        readonly System.Windows.Forms.Timer pick = new System.Windows.Forms.Timer();
        Button search, lookUp, download, openFolder, refresh;
        Button toBuild, toMst, toIntune, toPublish, toPsadt, toSandbox, toLibrary;

        GitHubCatalog github;
        IndexCatalog index;
        bool indexTried, suppress;
        WingetPackage current;
        WingetManifest manifest;
        AppPackage built;
        string builtFile;

        public override string Id { get { return PageIds.Winget; } }
        public override string Title { get { return "Winget"; } }
        public override string Hint { get { return "Look up an app in the winget catalog, download its installer and hand it to the other tools."; } }

        static ListView MakeList()
        {
            ListView lv = new ListView();
            lv.View = System.Windows.Forms.View.Details;
            lv.FullRowSelect = true;
            lv.HideSelection = false;
            lv.MultiSelect = false;
            lv.Dock = DockStyle.Fill;
            lv.Margin = new Padding(0, 4, 0, 4);
            return lv;
        }

        static ColumnHeader Col(string text, int width)
        {
            ColumnHeader c = new ColumnHeader();
            c.Text = text;
            c.Width = Dpi.S(width);
            return c;
        }

        bool IsShot { get { return Host != null && Host.IsShot; } }

        public WingetPage()
        {
            results.Columns.AddRange(new ColumnHeader[] { Col("Name", 220), Col("Id", 270), Col("Publisher", 150), Col("Latest version", 110) });
            installers.Columns.AddRange(new ColumnHeader[]
            {
                Col("Architecture", 90), Col("Scope", 80), Col("Type", 90), Col("Locale", 80), Col("Download host", 190), Col("SHA256", 110), Col("Product code", 260)
            });
            versions.DropDownStyle = ComboBoxStyle.DropDownList;
            versions.Width = Dpi.S(160);
            info.Multiline = true;
            info.ReadOnly = true;
            info.ScrollBars = ScrollBars.Vertical;
            info.Font = Fonts.Mono;
            info.Dock = DockStyle.Fill;
            info.Margin = new Padding(0, 4, 0, 4);
            hint.Tag = "muted";
            hint.AutoSize = true;
            hint.MaximumSize = new Size(Dpi.S(960), 0);
            hint.Margin = new Padding(0, 2, 0, 4);
            title.AutoSize = true;
            title.Font = Fonts.UiSemibold;
            title.Margin = new Padding(0, 8, 14, 4);
            title.Anchor = AnchorStyles.Left;
            footer.Tag = "muted";
            footer.AutoSize = true;
            footer.Anchor = AnchorStyles.Left;
            footer.Margin = new Padding(0, 6, 12, 0);
            query.Width = Dpi.S(380);
            pick.Interval = 350;
            pick.Tick += delegate { pick.Stop(); OpenSelected(); };

            search = Ui.Primary("Search", delegate { DoSearch(); });
            lookUp = Ui.Button("Look up by ID", delegate { DoLookUp(); });
            download = Ui.Primary("Download", delegate { DoDownload(); });
            openFolder = Ui.Button("Open download folder", delegate { OpenDownloads(); });
            refresh = Ui.Button("Refresh index", delegate { RefreshIndex(); });
            toBuild = Ui.Button("Build MSI", delegate { HandOff(PageIds.BuildMsi, HandoffActions.Prefill); });
            toMst = Ui.Button("Make an MST", delegate { if (builtFile != null) Go(PageIds.MsiEditor, Handoff.ForPath(builtFile)); });
            toIntune = Ui.Button("Intune package", delegate { HandOff(PageIds.IntunePackage, HandoffActions.Prefill); });
            toPublish = Ui.Button("Publish to Intune", delegate { HandOff(PageIds.Publish, HandoffActions.PublishNew); });
            toPsadt = Ui.Button("PSADT package", delegate { HandOff(PageIds.Psadt, HandoffActions.Prefill); });
            toSandbox = Ui.Button("Test in Sandbox", delegate { HandOff(PageIds.Sandbox, HandoffActions.Test); });
            toLibrary = Ui.Button("Save to library", delegate { HandOff(PageIds.Library, HandoffActions.SaveToLibrary); });

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowCount = 8;
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 26));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 44));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(Ui.Row(query, search, lookUp), 0, 0);
            root.Controls.Add(hint, 0, 1);
            root.Controls.Add(results, 0, 2);
            root.Controls.Add(Ui.Row(title, Muted("Version"), versions), 0, 3);
            root.Controls.Add(installers, 0, 4);
            root.Controls.Add(info, 0, 5);
            root.Controls.Add(Ui.Row(download, openFolder, Muted("Then"), toIntune, toSandbox, toPublish, toPsadt, toMst, toBuild, toLibrary), 0, 6);
            root.Controls.Add(Ui.Row(footer, refresh), 0, 7);
            Body.AutoScroll = false;
            Body.Controls.Add(root);

            query.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; DoSearch(); } };
            results.SelectedIndexChanged += delegate { pick.Stop(); pick.Start(); };
            versions.SelectedIndexChanged += delegate { if (!suppress) OpenVersion(); };
            installers.SelectedIndexChanged += delegate { ShowInstaller(); };
            SetActions();
            UpdateStatus();
        }

        static Label Muted(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Tag = "muted";
            l.Anchor = AnchorStyles.Left;
            return l;
        }

        // ---------- catalogs ----------

        bool EnsureCatalogs()
        {
            if (github != null) return true;
            IHttp http = Services.Http;
            if (http == null) return false;
            github = new GitHubCatalog(http);
            index = new IndexCatalog(http, github, IndexCatalog.DefaultFolder(), Settings.GetInt(PrefKeys.WingetIndexMaxAgeHours, 24, 1, 720));
            return true;
        }

        IWingetCatalog Active
        {
            get { return index != null && index.Loaded ? (IWingetCatalog)index : github; }
        }

        // On the worker thread: the index is loaded once, the first time it is needed.
        void LoadIndexOnce(IJob job)
        {
            if (indexTried || index == null) return;
            indexTried = true;
            index.Load(false, delegate (long done, long total)
            {
                if (total > 0) job.Progress((int)(done * 100 / total), "Downloading the winget index");
                else job.Progress(-1, "Downloading the winget index");
            }, job.Cancel);
        }

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            if (IsShot || indexTried || !EnsureCatalogs()) return;
            Run("Loading the winget index", delegate (IJob job) { LoadIndexOnce(job); }, delegate { UpdateStatus(); });
        }

        void UpdateStatus()
        {
            if (Services.Http == null && !IsShot)
            {
                hint.Text = "Not available in this build.";
                footer.Text = "";
                refresh.Enabled = false;
                return;
            }
            if (index != null && index.Loaded)
            {
                hint.Text = "Search finds ids, names, monikers and tags. Type the id (Publisher.Package) and choose Look up by ID for an exact match.";
                footer.Text = "Winget index: " + index.Source + ", " + Age(index.AgeHours) + ", " + index.Count.ToString("N0", CultureInfo.CurrentCulture) + " packages."
                    + (string.IsNullOrEmpty(index.Problem) ? "" : " " + index.Problem);
            }
            else if (IsShot)
            {
                hint.Text = "Search finds ids, names, monikers and tags. Type the id (Publisher.Package) and choose Look up by ID for an exact match.";
                footer.Text = "Winget index: downloaded, 3 hours ago, 11,482 packages.";
            }
            else
            {
                string why = index != null && !string.IsNullOrEmpty(index.Problem) ? " " + index.Problem : "";
                hint.Text = "The winget index is not available, so search only finds publisher and package names, through GitHub. "
                    + "Type the id (Publisher.Package) and use Look up by ID to find an app by its id." + why;
                footer.Text = indexTried ? "Winget index: not loaded." : "Winget index: loads when you first search.";
            }
            refresh.Enabled = Services.Http != null;
        }

        static string Age(double hours)
        {
            if (hours < 1) return "less than an hour old";
            if (hours < 48) return Math.Round(hours).ToString("0", CultureInfo.CurrentCulture) + " hours old";
            return Math.Round(hours / 24).ToString("0", CultureInfo.CurrentCulture) + " days old";
        }

        void RefreshIndex()
        {
            if (!EnsureCatalogs()) { ShowResult(ResultKind.Info, "Not available in this build.", ""); return; }
            indexTried = true;
            Run("Downloading the winget index", delegate (IJob job)
            {
                index.Load(true, delegate (long done, long total)
                {
                    if (total > 0) job.Progress((int)(done * 100 / total), "Downloading the winget index");
                }, job.Cancel);
            }, delegate
            {
                UpdateStatus();
                if (index.Loaded) Log("Winget index: " + index.Count + " packages (" + index.Source + ").");
                else Log("Winget index: " + index.Problem);
            });
        }

        // ---------- search and look up ----------

        void DoSearch()
        {
            string term = query.Text.Trim();
            if (term.Length == 0) return;
            if (!EnsureCatalogs()) { ShowResult(ResultKind.Info, "Not available in this build.", ""); return; }
            Usage.Count(UsageCounters.WingetSearch);
            List<WingetPackage> found = new List<WingetPackage>();
            Run("Searching winget", delegate (IJob job)
            {
                LoadIndexOnce(job);
                found = Active.Search(term, job.Cancel);
                if (found.Count == 0 && term.IndexOf('.') > 0 && GitHubCatalog.IsValidId(term))
                {
                    WingetPackage p = Active.Find(term, job.Cancel);
                    if (p != null) found.Add(p);
                }
            }, delegate
            {
                UpdateStatus();
                ShowResults(found);
                if (found.Count == 0) Log("Winget: nothing found for " + term + ".");
            });
        }

        void DoLookUp()
        {
            string id = query.Text.Trim();
            if (id.Length == 0) return;
            if (!EnsureCatalogs()) { ShowResult(ResultKind.Info, "Not available in this build.", ""); return; }
            if (!GitHubCatalog.IsValidId(id))
            {
                ShowResult(ResultKind.Info, "That is not a winget id. Use the form Publisher.Package, like ExampleSoftware.ExampleNotes.", "");
                return;
            }
            Usage.Count(UsageCounters.WingetSearch);
            LoadPackage(id);
        }

        void ShowResults(List<WingetPackage> found)
        {
            results.BeginUpdate();
            results.Items.Clear();
            foreach (WingetPackage p in found)
            {
                ListViewItem it = new ListViewItem(p.Name ?? p.Id);
                it.SubItems.Add(p.Id);
                it.SubItems.Add(p.Publisher ?? "");
                it.SubItems.Add(p.LatestVersion ?? "");
                it.Tag = p;
                results.Items.Add(it);
            }
            results.EndUpdate();
            if (found.Count == 1) results.Items[0].Selected = true;
        }

        void OpenSelected()
        {
            if (results.SelectedItems.Count == 0) return;
            WingetPackage p = results.SelectedItems[0].Tag as WingetPackage;
            if (p == null) return;
            if (current != null && string.Equals(current.Id, p.Id, StringComparison.OrdinalIgnoreCase) && manifest != null) return;
            LoadPackage(p.Id);
        }

        void LoadPackage(string id)
        {
            WingetPackage pkg = null;
            WingetManifest m = null;
            Run("Reading " + id, delegate (IJob job)
            {
                LoadIndexOnce(job);
                pkg = Active.Find(id, job.Cancel);
                if (pkg != null && pkg.Versions.Count > 0) m = Active.GetManifest(pkg.Id, pkg.Versions[0], job.Cancel);
            }, delegate
            {
                UpdateStatus();
                if (pkg == null)
                {
                    ShowResult(ResultKind.Info, "There is no package with the id " + id + " in the winget catalog.", "");
                    return;
                }
                ShowPackage(pkg, m);
            });
        }

        void ShowPackage(WingetPackage pkg, WingetManifest m)
        {
            current = pkg;
            suppress = true;
            versions.Items.Clear();
            foreach (string v in pkg.Versions) versions.Items.Add(v);
            if (versions.Items.Count > 0) versions.SelectedIndex = 0;
            suppress = false;
            title.Text = (m != null && !string.IsNullOrEmpty(m.Name) ? m.Name : pkg.Name) + "   " + pkg.Id;
            if (pkg.Versions.Count == 0) info.Text = "This id has no versions in the catalog. It may be a group of packages: try Publisher.Package.Name.";
            ShowManifest(m);
        }

        void OpenVersion()
        {
            if (current == null || versions.SelectedItem == null) return;
            string v = (string)versions.SelectedItem;
            WingetManifest m = null;
            string id = current.Id;
            Run("Reading " + id + " " + v, delegate (IJob job) { m = Active.GetManifest(id, v, job.Cancel); }, delegate
            {
                if (m == null) { ShowResult(ResultKind.Info, "That version has no manifest in the catalog.", ""); return; }
                ShowManifest(m);
            });
        }

        void ShowManifest(WingetManifest m)
        {
            manifest = m;
            built = null;
            builtFile = null;
            installers.BeginUpdate();
            installers.Items.Clear();
            if (m != null)
            {
                foreach (WingetInstaller i in m.Installers)
                {
                    ListViewItem it = new ListViewItem(i.Architecture ?? "");
                    it.SubItems.Add(i.Scope ?? "");
                    it.SubItems.Add(i.InstallerType ?? "");
                    it.SubItems.Add(i.Locale ?? "");
                    it.SubItems.Add(HostOf(i.Url));
                    it.SubItems.Add(string.IsNullOrEmpty(i.Sha256) ? "none" : i.Sha256.Substring(0, Math.Min(10, i.Sha256.Length)));
                    it.SubItems.Add(i.AnyProductCode ?? "");
                    it.Tag = i;
                    installers.Items.Add(it);
                }
            }
            installers.EndUpdate();
            if (installers.Items.Count > 0) installers.Items[0].Selected = true;
            else if (m != null) info.Text = "This version has no installers.";
            SetActions();
            ShowInstaller();
        }

        static string HostOf(string url)
        {
            try { return new Uri(url).Host; }
            catch (Exception) { return url ?? ""; }
        }

        WingetInstaller SelectedInstaller()
        {
            if (installers.SelectedItems.Count == 0) return null;
            return installers.SelectedItems[0].Tag as WingetInstaller;
        }

        void ShowInstaller()
        {
            built = null;
            builtFile = null;
            SetActions();
            WingetInstaller i = SelectedInstaller();
            if (manifest == null || i == null) return;
            info.Text = Describe(manifest, i);
        }

        static string Describe(WingetManifest m, WingetInstaller i)
        {
            string fileName = WingetDownload.FileName(m, i);
            List<string> warnings = new List<string>();
            AppPackage p = WingetPackageBuilder.Build(m, i, Path.Combine("download", fileName), warnings);
            string nl = Environment.NewLine;
            StringBuilder b = new StringBuilder();
            b.Append(m.Name ?? m.Id).Append(' ').Append(m.Version).Append("  by ").Append(m.Publisher).Append(nl);
            if (!string.IsNullOrEmpty(m.ShortDescription)) b.Append(m.ShortDescription).Append(nl);
            if (!string.IsNullOrEmpty(m.License)) b.Append("License:      ").Append(m.License).Append(nl);
            if (!string.IsNullOrEmpty(m.PackageUrl)) b.Append("Homepage:     ").Append(m.PackageUrl).Append(nl);
            b.Append(nl);
            b.Append("Installer:    ").Append(i.InstallerType ?? "unknown").Append(", ").Append(i.Architecture ?? "any").Append(", ").Append(string.IsNullOrEmpty(i.Scope) ? "any scope" : i.Scope + " scope").Append(nl);
            b.Append("Address:      ").Append(i.Url).Append(nl);
            b.Append("SHA256:       ").Append(string.IsNullOrEmpty(i.Sha256) ? "none in the manifest (PackVice will not download it)" : i.Sha256).Append(nl);
            if (!string.IsNullOrEmpty(i.AnyProductCode)) b.Append("Product code: ").Append(i.AnyProductCode).Append(nl);
            if (!string.IsNullOrEmpty(i.UpgradeCode)) b.Append("Upgrade code: ").Append(i.UpgradeCode).Append(nl);
            b.Append(nl);
            b.Append("Install:      ").Append(string.IsNullOrEmpty(p.InstallCommand) ? "(none)" : p.InstallCommand).Append(nl);
            b.Append("Uninstall:    ").Append(string.IsNullOrEmpty(p.UninstallCommand) ? "(none)" : p.UninstallCommand).Append(nl);
            if (!string.IsNullOrEmpty(i.Silent) || !string.IsNullOrEmpty(i.SilentWithProgress) || !string.IsNullOrEmpty(i.Custom))
                b.Append("From the manifest: silent ").Append(i.Silent ?? "-").Append(", with progress ").Append(i.SilentWithProgress ?? "-").Append(", custom ").Append(i.Custom ?? "-").Append(nl);
            else b.Append("The manifest has no switches. The default of its type is used.").Append(nl);
            foreach (string w in warnings) b.Append("Note:         ").Append(w).Append(nl);
            return b.ToString();
        }

        // ---------- download and hand over ----------

        void DoDownload()
        {
            WingetInstaller i = SelectedInstaller();
            WingetManifest m = manifest;
            if (m == null || i == null) return;
            if (Services.Http == null) { ShowResult(ResultKind.Info, "Not available in this build.", ""); return; }
            string file = null;
            AppPackage pkg = null;
            MismatchFacts changed = null;
            Run("Downloading " + m.Name, delegate (IJob job)
            {
                try
                {
                    file = WingetDownload.Download(Services.Http, m, i, null, delegate (long done, long total)
                    {
                        if (total > 0) job.Progress((int)(done * 100 / total), "Downloading " + m.Name + ": " + BusyHints.Size(done) + " of " + BusyHints.Size(total));
                        else job.Progress(-1, "Downloading " + m.Name + ": " + BusyHints.Size(done));
                    }, job.Cancel);
                    pkg = WingetPackageBuilder.Build(m, i, file);
                }
                catch (WingetMismatchException mx) { changed = mx.Facts; }
            }, delegate
            {
                if (changed != null) { AskAboutMismatch(m, i, changed); return; }
                built = pkg;
                builtFile = file;
                Usage.Count(UsageCounters.WingetDownload);
                Log("Downloaded " + file + " (SHA256 checked).");
                info.Text = Describe(m, i) + Environment.NewLine + "Downloaded and checked:" + Environment.NewLine + file;
                SetActions();
                bool isMsi = MsiWrapRules.IsMsiInstaller(i, file);
                ShowDone("Downloaded " + Path.GetFileName(file) + " and checked its SHA256.", "It is in " + Path.GetDirectoryName(file) + ". The buttons under the installer list carry on with it.",
                    OpenFolderAction(file, "Show the file"),
                    isMsi ? new ResultAction("Intune package", Glyph.Package, delegate { HandOff(PageIds.IntunePackage, HandoffActions.Prefill); })
                          : new ResultAction("Build MSI", Glyph.Build, delegate { HandOff(PageIds.BuildMsi, HandoffActions.Prefill); }));
            });
        }

        // The download is not what the manifest says. The file waits in quarantine until the user has decided.
        void AskAboutMismatch(WingetManifest m, WingetInstaller i, MismatchFacts f)
        {
            Log("The download of " + (m.Name ?? m.Id) + " does not match the SHA256 in the manifest. Signature: "
                + (f.Signature.Valid ? "valid, " + f.Signature.Signer : f.Signature.Status) + ". Version in the file: " + (f.ProductVersion ?? "unknown") + ".");
            MismatchDecision d = WingetMismatch.Decide(f, m, Policy.IsOn(PolicyNames.BlockHashMismatch));
            bool keep;
            using (MismatchDialog dlg = new MismatchDialog(Theme, f, m, d, m.PackageUrl))
            {
                keep = dlg.ShowDialog(FindForm()) == DialogResult.OK && d.CanKeep;
            }
            if (!keep)
            {
                WingetMismatch.Discard(f);
                Log("The file that did not match was deleted.");
                info.Text = Describe(m, i) + Environment.NewLine + "The download did not match the SHA256 in the manifest. The file was deleted.";
                ShowResult(ResultKind.Failed, "The download did not match the SHA256 in the manifest, so it was deleted.", "The vendor may have changed the file after the manifest was made. Try the other version, or open the release page of the app.");
                return;
            }
            try
            {
                string kept = WingetMismatch.MoveToDownloads(f, m, i, null);
                built = WingetMismatch.BuildPackage(f, m, i, kept);
                builtFile = kept;
                Usage.Count(UsageCounters.WingetDownload);
                Log("Kept " + kept + ": it differs from the manifest, signature valid (" + f.Signature.Signer + "), version " + (f.ProductVersion ?? "unknown") + ".");
                info.Text = Describe(m, i) + Environment.NewLine + "Kept, although it differs from the manifest. Signed by " + f.Signature.Signer
                    + (string.IsNullOrEmpty(f.ProductVersion) ? "" : ", version " + f.ProductVersion) + ":" + Environment.NewLine + kept;
                SetActions();
                ShowDone("Kept " + Path.GetFileName(kept) + ", although it differs from the manifest.", "It is signed by " + f.Signature.Signer + ". The package handed on carries the version and SHA256 of the file.", OpenFolderAction(kept, "Show the file"));
            }
            catch (Exception ex)
            {
                WingetMismatch.Discard(f);
                Error(ex);
            }
        }

        void OpenDownloads()
        {
            string dir = builtFile != null ? Path.GetDirectoryName(builtFile) : WingetDownload.DefaultFolder();
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start(dir);
            }
            catch (Exception ex) { Error(ex); }
        }

        void HandOff(string pageId, string action)
        {
            if (built == null) return;
            AppPackage p = built.Clone();
            if (!Go(pageId, Handoff.ForPackage(action, p)))
                ShowResult(ResultKind.Info, "That page is not available.", "");
        }

        void SetActions()
        {
            bool have = SelectedInstaller() != null && manifest != null;
            bool done = built != null;
            download.Enabled = have && Services.Http != null;
            openFolder.Enabled = true;
            // An MSI is not wrapped in another MSI: Build MSI is for a setup EXE. An MSI gets an MST instead.
            bool msi = done && MsiWrapRules.IsMsiInstaller(SelectedInstaller(), builtFile);
            toBuild.Enabled = done && !msi;
            toMst.Enabled = msi;
            tip.SetToolTip(toBuild, msi ? "Already an MSI \u2014 use it directly" : "");
            tip.SetToolTip(toMst, msi ? "Change the MSI with a transform in the MSI editor" : "Only for an MSI installer");
            toIntune.Enabled = toPsadt.Enabled = toSandbox.Enabled = toLibrary.Enabled = done;
            toPublish.Enabled = done && !Policy.IsOn(PolicyNames.DisableGraphSignIn);
        }

        // ---------- shell ----------

        public override void Receive(Handoff h)
        {
            if (h == null) return;
            string id = h.Package != null ? h.Package.WingetId : null;
            if (!string.IsNullOrEmpty(id))
            {
                query.Text = id;
                DoLookUp();
                return;
            }
            if (!string.IsNullOrEmpty(h.Path)) query.Text = h.Path;
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Search winget", "Search the catalog for the text in the box", delegate { DoSearch(); }));
            l.Add(new PageCommand("Look up a winget id", "Find a package by its id", delegate { DoLookUp(); }));
            l.Add(new PageCommand("Refresh the winget index", "Download the catalog index again", delegate { RefreshIndex(); }));
            PageCommand dl = new PageCommand("Download the selected installer", "Download and check the SHA256 hash", delegate { DoDownload(); });
            dl.Enabled = download.Enabled;
            l.Add(dl);
            PageCommand lib = new PageCommand("Save the download to the library", "Add the downloaded app to the library", delegate { HandOff(PageIds.Library, HandoffActions.SaveToLibrary); });
            lib.Enabled = built != null;
            l.Add(lib);
            return l;
        }

        public override void FocusFirst()
        {
            query.Focus();
        }

        public override void Shot(ShotRequest r)
        {
            WingetPackage p = new WingetPackage();
            p.Id = "ExampleSoftware.ExampleNotes";
            p.Name = "Example Notes";
            p.Publisher = "Example Software";
            p.LatestVersion = "4.2.0";
            p.Versions.AddRange(new string[] { "4.2.0", "4.1.0", "4.0.2" });
            WingetPackage q = new WingetPackage();
            q.Id = "ExampleSoftware.SampleSync";
            q.Name = "Sample Sync";
            q.Publisher = "Example Software";
            q.LatestVersion = "2.2.0";
            WingetPackage v = new WingetPackage();
            v.Id = "ExamplesLtd.DemoViewer";
            v.Name = "Demo Viewer";
            v.Publisher = "Examples Ltd";
            v.LatestVersion = "1.0.3";
            query.Text = "example";
            ShowResults(new List<WingetPackage>(new WingetPackage[] { p, q, v }));
            results.Items[0].Selected = true;
            pick.Stop();
            WingetManifest m = new WingetManifest();
            m.Id = p.Id;
            m.Version = "4.2.0";
            m.Name = "Example Notes";
            m.Publisher = "Example Software";
            m.PackageUrl = "https://example.com/notes";
            m.License = "Proprietary";
            m.ShortDescription = "Note taking app.";
            WingetInstaller a = new WingetInstaller();
            a.Architecture = "x64";
            a.Scope = "machine";
            a.InstallerType = "inno";
            a.Locale = "en-US";
            a.Url = "https://downloads.example.com/ExampleNotes-4.2.0-x64.exe";
            a.Sha256 = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";
            WingetInstaller b = new WingetInstaller();
            b.Architecture = "x86";
            b.Scope = "user";
            b.InstallerType = "msi";
            b.Locale = "en-US";
            b.Url = "https://downloads.example.com/ExampleNotes-4.2.0-x86.msi";
            b.Sha256 = "FEDCBA9876543210FEDCBA9876543210FEDCBA9876543210FEDCBA9876543210";
            b.ProductCode = "{6F1C2B3A-1111-4222-8333-444455556666}";
            m.Installers.Add(a);
            m.Installers.Add(b);
            ShowPackage(p, m);
            UpdateStatus();
            if (r != null && r.Select == "mismatch") ShotMismatch(m, b);
            if (r != null && r.Select == "downloading") ShotBusy(download, "Downloading Example Notes: 95 MB of 210 MB", 45);
            if (r != null && r.Select == "downloaded")
                ShowDone("Downloaded ExampleNotes-4.2.0-x64.exe and checked its SHA256.", "It is in C:\\Users\\Alex\\Downloads\\PackVice. The buttons under the installer list carry on with it.", new ResultAction("Show the file", Glyph.Folder, null), new ResultAction("Build MSI", Glyph.Build, null));
        }

        // Made-up data for a screenshot of the dialog.
        void ShotMismatch(WingetManifest m, WingetInstaller i)
        {
            MismatchFacts f = new MismatchFacts();
            f.FileName = "ExampleNotes-4.2.0-x86.msi";
            f.ExpectedSha256 = i.Sha256;
            f.ActualSha256 = "9A0B1C2D3E4F5A6B7C8D9E0F1A2B3C4D5E6F7A8B9C0D1E2F3A4B5C6D7E8F9A0B";
            f.IsMsi = true;
            f.ProductName = "Example Notes";
            f.ProductVersion = "4.2.1";
            f.Publisher = "Example Software";
            f.ProductCode = "{6F1C2B3A-1111-4222-8333-444455556666}";
            f.Signature = new SignatureInfo();
            f.Signature.Status = "Valid";
            f.Signature.Signer = "Example Software Ltd";
            f.Signature.Subject = "CN=Example Software Ltd, O=Example Software Ltd, L=Springfield, C=US";
            MismatchDecision d = WingetMismatch.Decide(f, m, false);
            MismatchDialog dlg = new MismatchDialog(Theme, f, m, d, m.PackageUrl);
            dlg.StartPosition = FormStartPosition.Manual;
            Form host = FindForm();
            if (host != null) dlg.Location = new Point(host.Left + Math.Max(0, (host.Width - dlg.Width) / 2), host.Top + Dpi.S(30));
            dlg.Show(host);
            Application.DoEvents();
        }
    }
}
