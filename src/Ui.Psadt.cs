namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.IO;
    using System.Text;
    using System.Windows.Forms;

    // Makes a PSAppDeployToolkit 4 package from an installer: with the downloaded toolkit, or as the script only.
    public class PsadtPage : ToolPage
    {
        readonly TextBox installer = Ui.Text("");
        readonly TextBox vendor = Ui.Text("");
        readonly TextBox appName = Ui.Text("");
        readonly TextBox version = Ui.Text("");
        readonly ComboBox arch = Ui.Combo("Any", "x64", "x86");
        readonly TextBox lang = Ui.Text("EN");
        readonly TextBox revision = Ui.Text("01");
        readonly TextBox author = Ui.Text("");
        readonly TextBox closeApps = new TextBox();
        readonly CheckBox showWelcome = Ui.Check("Show the welcome dialog (users can defer)", true);
        readonly NumericUpDown deferTimes = LocalUi.Number(0, 99, 3, 60);
        readonly CheckBox showProgress = Ui.Check("Show the progress message", true);
        readonly TextBox transform = Ui.Text("");
        readonly TextBox installArgs = Ui.Text("");
        readonly TextBox uninstallCode = Ui.Text("");
        readonly TextBox uninstallCommand = Ui.Text("");
        readonly CheckBox wholeFolder = Ui.Check("Copy the whole source folder to Files", true);
        readonly TextBox output = Ui.Text("");
        readonly Segmented mode = new Segmented("Download the toolkit", "Script only");
        readonly Label toolkitStatus = new Label();
        readonly Label kindLabel = new Label();
        readonly CodePanel preview = new CodePanel();
        readonly FlatButton create;
        readonly Label doneText = new Label();
        readonly FlowLayoutPanel doneRow;

        AppPackage pkg;
        AppPackage built;
        string builtFolder;
        bool toolkitChecked;
        bool downloadAllowed;

        public override string Id { get { return PageIds.Psadt; } }
        public override string Title { get { return "PSADT package"; } }
        public override string Hint { get { return "Wrap an installer in a PSAppDeployToolkit 4 package, ready for Intune."; } }

        public PsadtPage()
        {
            downloadAllowed = !Policy.IsOn(PolicyNames.DisablePsadtDownload);
            author.Text = Settings.Get(PrefKeys.PsadtAuthor, "");
            create = LocalUi.Head("Create package", Glyph.Toolkit, true, delegate { Create(false); });
            AddHeadButton(create);

            FieldGrid g = new FieldGrid();
            g.Add("Blueprint", new BlueprintBar(ApplyBlueprint));
            g.Heading("Installer");
            g.Add("Installer", installer, Ui.Button("Browse...", delegate { BrowseInstaller(); }));
            kindLabel.AutoSize = true;
            kindLabel.Tag = "muted";
            g.Full(kindLabel);

            g.Heading("App details");
            g.Add("Vendor", vendor);
            g.Add("App name", appName);
            g.Add("Version", version);
            g.Add("Architecture", arch);
            g.Add("Language", lang);
            g.Add("Revision", revision);
            g.Add("Script author", author);

            g.Heading("Users");
            closeApps.Multiline = true;
            closeApps.Height = Dpi.S(54);
            closeApps.ScrollBars = ScrollBars.Vertical;
            g.Add("Close these apps", closeApps);
            g.Note("Process names, one per line or separated by commas, for example notes. The welcome dialog asks users to close them.");
            g.Add(null, showWelcome);
            g.Add("Defer up to", deferTimes);
            g.Add(null, showProgress);

            g.Heading("Install and uninstall");
            g.Add("Transform (MST)", transform, Ui.Button("Browse...", delegate { BrowseTransform(); }));
            g.Add("Install arguments", installArgs);
            g.Note("For an MSI these are extra properties such as ALLUSERS=1. For an EXE they are the silent switches.");
            g.Add("Uninstall product code", uninstallCode);
            g.Add("Uninstall command", uninstallCommand);
            g.Note("Used when there is no product code. For example: \"C:\\Program Files\\Example Notes\\uninst.exe\" /S");
            g.Add(null, wholeFolder);

            g.Heading("Toolkit");
            mode.Selected = downloadAllowed ? 0 : 1;
            mode.Enabled = downloadAllowed;
            g.Full(Ui.Row(mode));
            toolkitStatus.AutoSize = true;
            toolkitStatus.MaximumSize = new Size(Dpi.S(900), 0);
            toolkitStatus.Margin = new Padding(0, 2, 0, 4);
            g.Full(toolkitStatus);
            g.Full(Ui.Row(Ui.Button("Check for the newest version", delegate { CheckNewest(); }), Ui.Button("Download now", delegate { DownloadNow(false); })));
            g.Full(LocalUi.Muted(downloadAllowed
                ? "Download: PackVice gets the PSADT 4 template from its GitHub releases, checks its SHA256 hash and edits the script of that version. Script only: PackVice writes the script and the Files folder, and a README that says what to copy in."
                : "Downloading the toolkit is turned off by your organization. PackVice writes the script only."));
            g.Full(LocalUi.Muted(PsadtToolkit.LicenseNote));

            g.Heading("Output");
            g.Add("Output folder", output, Ui.BrowseFolder(output));
            g.Note("The folder must not exist yet, or be empty.");

            g.Heading("Script preview");
            preview.Height = Dpi.S(260);
            preview.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            g.Full(preview);
            doneText.AutoSize = true;
            doneText.Visible = false;
            g.Full(doneText);
            doneRow = Ui.Row(
                Ui.Button("Open folder", delegate { OpenOutput(); }),
                Ui.Button("Intune package", delegate { HandOver(PageIds.IntunePackage, HandoffActions.Prefill); }),
                Ui.Button("Test in Sandbox", delegate { HandOver(PageIds.Sandbox, HandoffActions.Test); }),
                Ui.Button("Publish to Intune", delegate { HandOver(PageIds.Publish, HandoffActions.PublishNew); }));
            doneRow.Visible = false;
            g.Full(doneRow);
            Body.Controls.Add(g);

            foreach (TextBox t in new TextBox[] { vendor, appName, version, lang, revision, author, closeApps, transform, installArgs, uninstallCode, uninstallCommand, installer })
                t.TextChanged += delegate { UpdatePreview(); };
            arch.SelectedIndexChanged += delegate { UpdatePreview(); };
            showWelcome.CheckedChanged += delegate { UpdatePreview(); };
            showProgress.CheckedChanged += delegate { UpdatePreview(); };
            deferTimes.ValueChanged += delegate { UpdatePreview(); };
            mode.Changed += delegate { ShowToolkitStatus(); };
            UpdatePreview();
        }

        // --- input ---

        public override bool CanOpen(string path)
        {
            return File.Exists(path) && (path.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
        }

        public override void Open(string path)
        {
            SetInstaller(path);
        }

        public override void Receive(Handoff h)
        {
            if (h == null) return;
            if (h.Package != null)
            {
                FillFrom(h.Package.Clone());
                Log("PSADT package: " + (h.Package.Name ?? "installer") + ".");
            }
            else if (h.Path != null) SetInstaller(h.Path);
        }

        void BrowseInstaller()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Installers (*.msi;*.exe)|*.msi;*.exe|All files|*.*";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                SetInstaller(d.FileName);
            }
        }

        void SetInstaller(string path)
        {
            AppPackage p = null;
            // The installer can be big and on a share: it is read off the window thread.
            Run("Reading " + Path.GetFileName(path), delegate ()
            {
                try { if (Services.GuessPackage != null) p = Services.GuessPackage(path); }
                catch (Exception ex) { SafeLog("Could not read the installer: " + ex.Message); }
            }, delegate
            {
                if (p == null)
                {
                    p = new AppPackage();
                    p.Name = Path.GetFileNameWithoutExtension(path);
                    p.IsMsi = path.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
                }
                p.SourceFolder = Path.GetDirectoryName(path);
                p.SetupFile = Path.GetFileName(path);
                FillFrom(p);
            });
        }

        void BrowseTransform()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Transforms (*.mst)|*.mst";
                if (pkg != null && Directory.Exists(pkg.SourceFolder)) d.InitialDirectory = pkg.SourceFolder;
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                string f = d.FileName;
                if (pkg != null && !string.IsNullOrEmpty(pkg.SourceFolder))
                {
                    string root = pkg.SourceFolder.TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                    if (f.StartsWith(root, StringComparison.OrdinalIgnoreCase)) f = f.Substring(root.Length);
                }
                transform.Text = f;
            }
        }

        void FillFrom(AppPackage p)
        {
            if (string.IsNullOrEmpty(p.SourceFolder) && !string.IsNullOrEmpty(p.SetupFile) && Path.IsPathRooted(p.SetupFile))
            {
                p.SourceFolder = Path.GetDirectoryName(p.SetupFile);
                p.SetupFile = Path.GetFileName(p.SetupFile);
            }
            pkg = p;
            PsadtProject j = PsadtProject.FromPackage(p);
            installer.Text = p.SetupPath ?? p.SetupFile ?? "";
            vendor.Text = j.Vendor ?? "";
            appName.Text = j.AppName ?? "";
            version.Text = j.AppVersion ?? "";
            arch.SelectedItem = string.IsNullOrEmpty(j.Arch) ? "Any" : j.Arch;
            transform.Text = j.Transform ?? "";
            installArgs.Text = j.InstallArgs ?? "";
            uninstallCode.Text = j.UninstallProductCode ?? "";
            uninstallCommand.Text = j.IsMsi ? "" : (j.UninstallCommand ?? "");
            kindLabel.Text = j.IsMsi ? "Windows Installer package: PSADT installs it with Start-ADTMsiProcess." : "Setup program: PSADT runs it with Start-ADTProcess.";
            if (string.IsNullOrEmpty(output.Text)) output.Text = DefaultOutput();
            UpdatePreview();
        }

        void ApplyBlueprint(Blueprint b, bool overwrite)
        {
            List<string> changed = new List<string>();
            BlueprintBar.Set(vendor, b.PsadtVendor, overwrite, "vendor", changed);
            BlueprintBar.Set(author, b.PsadtAuthor, overwrite, "script author", changed);
            if (pkg != null && !string.IsNullOrEmpty(b.PsadtLogo) && (overwrite || string.IsNullOrEmpty(pkg.IconPath)) && pkg.IconPath != b.PsadtLogo)
            {
                pkg.IconPath = b.PsadtLogo;
                changed.Add("logo");
            }
            // The output box was filled with the default folder, so the blueprint's folder also replaces that.
            string folder = b.OutputFor(vendor.Text.Trim(), appName.Text.Trim(), version.Text.Trim());
            if (folder != null && appName.Text.Trim().Length > 0)
                BlueprintBar.Set(output, Path.Combine(folder, "PSADT"), overwrite || output.Text == DefaultOutput(), "output folder", changed);
            BlueprintBar.Remember(pkg == null ? null : pkg.LibraryAppId, b);
            ShowDone(BlueprintBar.Summary(b, changed), "");
        }

        string DefaultOutput()
        {
            string root = Settings.Get(PrefKeys.OutputFolder, "");
            if (string.IsNullOrEmpty(root)) root = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string name = ((vendor.Text + " " + appName.Text + " " + version.Text).Trim());
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            if (name.Length == 0) name = "package";
            return Path.Combine(Path.Combine(root, "PSADT"), name);
        }

        PsadtProject ReadProject()
        {
            AppPackage p = pkg != null ? pkg.Clone() : new AppPackage();
            string path = installer.Text.Trim().Trim('"');
            if (path.Length > 0 && Path.IsPathRooted(path))
            {
                p.SourceFolder = Path.GetDirectoryName(path);
                p.SetupFile = Path.GetFileName(path);
            }
            PsadtProject j = new PsadtProject();
            j.Package = p;
            j.OutputFolder = output.Text.Trim().Trim('"');
            j.Vendor = vendor.Text.Trim();
            j.AppName = appName.Text.Trim();
            j.AppVersion = version.Text.Trim();
            j.Arch = arch.SelectedItem == null || (string)arch.SelectedItem == "Any" ? "" : (string)arch.SelectedItem;
            j.Lang = lang.Text.Trim();
            j.Revision = revision.Text.Trim();
            j.Author = author.Text.Trim();
            foreach (string part in closeApps.Text.Split(new char[] { '\r', '\n', ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
                if (part.Trim().Length > 0) j.CloseProcesses.Add(part.Trim());
            j.ShowWelcome = showWelcome.Checked;
            j.DeferTimes = (int)deferTimes.Value;
            j.ShowProgress = showProgress.Checked;
            j.InstallerFile = p.SetupFile;
            j.IsMsi = p.SetupFile != null && p.SetupFile.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
            j.InstallArgs = installArgs.Text.Trim().Length == 0 ? null : installArgs.Text.Trim();
            j.Transform = transform.Text.Trim().Length == 0 ? null : transform.Text.Trim();
            j.UninstallProductCode = uninstallCode.Text.Trim().Length == 0 ? null : uninstallCode.Text.Trim();
            j.UninstallCommand = uninstallCommand.Text.Trim().Length == 0 ? null : uninstallCommand.Text.Trim();
            j.WholeSourceFolder = wholeFolder.Checked;
            return j;
        }

        void UpdatePreview()
        {
            try { preview.Text = PsadtScript.Generate(ReadProject()).Replace("\r\n", "\n").Replace("\n", "\r\n"); }
            catch (Exception ex) { preview.Text = "The preview is not available: " + ex.Message; }
        }

        // --- toolkit ---

        bool DownloadMode { get { return downloadAllowed && mode.Selected == 0; } }

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            if (!toolkitChecked)
            {
                toolkitChecked = true;
                ShowToolkitStatus();
            }
        }

        void ShowToolkitStatus()
        {
            if (!DownloadMode)
            {
                toolkitStatus.Text = "Script only: PackVice writes Invoke-AppDeployToolkit.ps1 and the Files folder, and a README.";
                return;
            }
            string v = null;
            string folder = null;
            try { folder = PsadtToolkit.NewestCached(PsadtToolkit.DefaultCacheRoot(), out v); }
            catch (Exception) { }
            toolkitStatus.Text = folder != null
                ? "Toolkit: PSADT " + v + " is downloaded."
                : "Toolkit: not downloaded yet. It is downloaded when you create the package.";
        }

        // Looks up the newest release, then downloads and checks it. Worker thread.
        static PsadtToolkitResult GetToolkit(bool accept, IJob job, out PsadtRelease rel, out string offlineNote)
        {
            offlineNote = null;
            rel = null;
            try
            {
                rel = PsadtToolkit.Latest(Services.Http, job.Cancel);
            }
            catch (Exception ex)
            {
                string v;
                string cached = PsadtToolkit.NewestCached(PsadtToolkit.DefaultCacheRoot(), out v);
                if (cached == null) throw;
                offlineNote = ex.Message + " PackVice uses the downloaded toolkit " + v + ".";
                PsadtToolkitResult r = new PsadtToolkitResult();
                r.Folder = cached;
                r.Version = v;
                r.Verified = true;
                r.Message = "PSADT " + v + " is already downloaded.";
                return r;
            }
            if (!rel.Usable) throw new InvalidOperationException(rel.Problem);
            return PsadtToolkit.Prepare(Services.Http, rel, null, accept, job);
        }

        bool Confirm(PsadtToolkitResult r)
        {
            return MessageBox.Show(FindForm(), r.Message + "\r\n\r\nUse this download?", AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
        }

        void CheckNewest()
        {
            if (!downloadAllowed) { Log("Downloading the toolkit is turned off by your organization."); return; }
            PsadtRelease rel = null;
            Run("Looking up the newest PSADT release", delegate (IJob j) { rel = PsadtToolkit.Latest(Services.Http, j.Cancel); }, delegate ()
            {
                if (!rel.Usable) { toolkitStatus.Text = rel.Problem; Log(rel.Problem); ShowResult(ResultKind.Failed, "No usable PSADT release was found.", rel.Problem); return; }
                toolkitStatus.Text = "Newest release: PSADT " + rel.Version + ", " + rel.AssetName + (rel.Sha256 != null ? ", with a published SHA256 hash." : ", without a published hash.");
                ShowDone("The newest PSADT release is " + rel.Version + ".", toolkitStatus.Text, new ResultAction("Download it", Glyph.Download, delegate { DownloadNow(false); }));
            });
        }

        void DownloadNow(bool accept)
        {
            if (!downloadAllowed) { Log("Downloading the toolkit is turned off by your organization."); return; }
            PsadtToolkitResult tr = null;
            Run("Downloading PSADT", delegate (IJob j)
            {
                PsadtRelease rel;
                string note;
                tr = GetToolkit(accept, j, out rel, out note);
                if (note != null) j.Log(note);
            }, delegate ()
            {
                if (tr.NeedsConfirm)
                {
                    if (Confirm(tr)) BeginInvoke(new MethodInvoker(delegate { DownloadNow(true); }));
                    return;
                }
                Log(tr.Message);
                if (tr.Message == null || tr.Message.IndexOf("already", StringComparison.Ordinal) < 0) Usage.Count(UsageCounters.PsadtDownload);
                ShowToolkitStatus();
                ShowDone(tr.Message ?? "The PSADT toolkit is downloaded.", toolkitStatus.Text);
            });
        }

        // --- create ---

        void Create(bool accept)
        {
            PsadtProject j = ReadProject();
            if (string.IsNullOrEmpty(j.InstallerFile)) { Error(new InvalidOperationException("Choose the installer first.")); return; }
            if (string.IsNullOrEmpty(j.AppName)) { Error(new InvalidOperationException("Enter the app name.")); return; }
            if (string.IsNullOrEmpty(j.OutputFolder)) { j.OutputFolder = DefaultOutput(); output.Text = j.OutputFolder; }
            bool download = DownloadMode;
            if (download && Services.Http == null) { Error(new InvalidOperationException("Downloads are not available in this build. Use script only.")); return; }
            PsadtToolkitResult tr = null;
            AppPackage result = null;
            Run("Creating the PSADT package", delegate (IJob job)
            {
                string template = null;
                if (download)
                {
                    PsadtRelease rel;
                    string note;
                    tr = GetToolkit(accept, job, out rel, out note);
                    if (note != null) job.Log(note);
                    if (tr.NeedsConfirm) return;
                    template = tr.Folder;
                }
                result = PsadtBuilder.Build(j, template, job);
            }, delegate ()
            {
                if (tr != null && tr.NeedsConfirm)
                {
                    if (Confirm(tr)) BeginInvoke(new MethodInvoker(delegate { Create(true); }));
                    return;
                }
                built = result;
                builtFolder = j.OutputFolder;
                Usage.Count(UsageCounters.PsadtCreate);
                if (tr != null && tr.Message != null && tr.Message.IndexOf("already", StringComparison.Ordinal) < 0) Usage.Count(UsageCounters.PsadtDownload);
                Log("PSADT package created: " + builtFolder);
                doneText.Text = download
                    ? "The package is ready in " + builtFolder + "."
                    : "The script and the Files folder are ready in " + builtFolder + ". Copy the PSADT v4 template into it before you use it, as the README says.";
                doneRow.Visible = true;
                ShowToolkitStatus();
                ShowDone(download ? "The PSADT package is ready." : "The PSADT script and the Files folder are ready.", doneText.Text, OpenFolderAction(builtFolder, "Open folder"), new ResultAction("Test in Sandbox", Glyph.Sandbox, delegate { HandOver(PageIds.Sandbox, HandoffActions.Test); }));
            });
        }

        void OpenOutput()
        {
            string err = LocalUi.OpenFolder(builtFolder ?? output.Text.Trim());
            if (err != null) Log("Could not open the folder: " + err);
        }

        void HandOver(string page, string action)
        {
            if (built == null) return;
            if (!Go(page, Handoff.ForPackage(action, built.Clone()))) Log("That page is not available in this build.");
        }

        // --- commands and screenshots ---

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Create the PSADT package", "Write the folder", delegate { Create(false); }));
            PageCommand dl = new PageCommand("Download the PSADT toolkit", "Get the newest v4 template and check its hash", delegate { DownloadNow(false); });
            dl.Enabled = downloadAllowed;
            l.Add(dl);
            l.Add(new PageCommand("Copy the PSADT script", "The preview", delegate { Menus.Copy(preview.Text); }));
            PageCommand open = new PageCommand("Open the PSADT package folder", "The one that was made last", delegate { OpenOutput(); });
            open.Enabled = builtFolder != null;
            l.Add(open);
            return l;
        }

        public override void Shot(ShotRequest r)
        {
            AppPackage p = new AppPackage();
            p.Name = "Example Notes";
            p.Publisher = "Example Software";
            p.Version = "4.2.0";
            p.SourceFolder = @"C:\Packages\Example Notes";
            p.SetupFile = "ExampleNotes.msi";
            p.IsMsi = true;
            p.ProductCode = "{6F1C2A40-5B7D-4E19-9A3C-0D8E1F2B3C4D}";
            p.InstallCommand = "msiexec /i \"ExampleNotes.msi\" /qn /norestart";
            p.UninstallCommand = "msiexec /x {6F1C2A40-5B7D-4E19-9A3C-0D8E1F2B3C4D} /qn /norestart";
            p.Architectures = "x64";
            FillFrom(p);
            author.Text = "Alex";
            closeApps.Text = "notes";
            output.Text = @"C:\Packages\PSADT\Example Software Example Notes 4.2.0";
            toolkitStatus.Text = "Toolkit: PSADT 4.1.8 is downloaded.";
            if (r != null && r.Select == "busy") ShotBusy(create, "Creating the PSADT package", -1);
            else if (r != null && r.Select == "done")
                ShowDone("The PSADT package is ready.", "The package is ready in C:\\Packages\\PSADT\\Example Software Example Notes 4.2.0.", new ResultAction("Open folder", Glyph.Folder, null), new ResultAction("Test in Sandbox", Glyph.Sandbox, null));
        }
    }
}
