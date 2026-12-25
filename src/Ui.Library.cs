namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Windows.Forms;

    // The library: apps with their versions, kept in one folder per app, on this PC or on a share.
    public class LibraryPage : ToolPage
    {
        readonly TextBox folder = new TextBox();
        readonly Label shared = new Label();
        readonly TextBox search = Ui.Text("");
        readonly ListView appList = MakeList();
        readonly ListView versionList = MakeList();
        readonly Label appTitle = new Label();
        readonly Label appMeta = new Label();
        readonly TextBox details = new TextBox();
        readonly Label empty = new Label();
        readonly ImageList icons = new ImageList();
        Button change, useDefault, edit, setIcon, checkWinget, export, delete, buildWin, sandbox, publish, openSource, newVersionButton, documentation, watch;
        FlatButton headNew;

        LibraryStore store;
        List<LibraryApp> apps = new List<LibraryApp>();
        List<string> problems = new List<string>();
        bool loaded, loading, shot;
        // The list icons, read in the background with the library (the folder can be a slow share).
        Dictionary<string, Bitmap> iconCache = new Dictionary<string, Bitmap>();
        readonly List<Action> pending = new List<Action>();

        public override string Id { get { return PageIds.Library; } }
        public override string Title { get { return "Library"; } }
        public override string Hint { get { return "Apps you saved, with their versions, ready to build, test and publish again."; } }

        static ListView MakeList()
        {
            ListView lv = new ListView();
            lv.View = System.Windows.Forms.View.Details;
            lv.FullRowSelect = true;
            lv.HideSelection = false;
            lv.MultiSelect = false;
            lv.Dock = DockStyle.Fill;
            lv.Margin = new Padding(0, 4, 8, 4);
            return lv;
        }

        static ColumnHeader Col(string text, int width)
        {
            ColumnHeader c = new ColumnHeader();
            c.Text = text;
            c.Width = Dpi.S(width);
            return c;
        }

        public LibraryPage()
        {
            icons.ImageSize = new Size(Dpi.S(28), Dpi.S(28));
            icons.ColorDepth = ColorDepth.Depth32Bit;
            appList.SmallImageList = icons;
            appList.Columns.AddRange(new ColumnHeader[] { Col("App", 130), Col("Newest", 60), Col("Publisher", 100), Col("Published", 78) });
            versionList.Columns.AddRange(new ColumnHeader[] { Col("Version", 70), Col("Added", 120), Col("Published", 120), Col("Test", 70), Col("Intune app id", 270) });

            folder.ReadOnly = true;
            folder.Dock = DockStyle.Fill;
            shared.AutoSize = true;
            shared.Tag = "muted";
            shared.Anchor = AnchorStyles.Left;
            shared.Margin = new Padding(8, 6, 8, 0);
            change = Ui.Button("Change...", delegate { ChangeFolder(); });
            useDefault = Ui.Button("Use the default", delegate { UseDefaultFolder(); });

            appTitle.AutoSize = true;
            appTitle.Font = Fonts.UiSemibold;
            appTitle.Margin = new Padding(0, 4, 0, 0);
            appMeta.AutoSize = true;
            appMeta.Tag = "muted";
            appMeta.MaximumSize = new Size(Dpi.S(760), 0);
            appMeta.Margin = new Padding(0, 0, 0, 4);
            details.Multiline = true;
            details.ReadOnly = true;
            details.ScrollBars = ScrollBars.Vertical;
            details.Font = Fonts.Mono;
            details.Dock = DockStyle.Fill;
            details.Margin = new Padding(0, 4, 0, 4);
            empty.Tag = "muted";
            empty.AutoSize = true;
            empty.MaximumSize = new Size(Dpi.S(700), 0);
            empty.Margin = new Padding(0, 6, 0, 0);
            empty.Dock = DockStyle.Top;

            edit = Ui.Button("Edit...", delegate { EditApp(); });
            setIcon = Ui.Button("Icon...", delegate { PickIcon(); });
            checkWinget = Ui.Button("Check winget", delegate { CheckWinget(); });
            export = Ui.Button("Export...", delegate { ExportApp(); });
            delete = Ui.Button("Delete", delegate { DeleteApp(); });
            newVersionButton = Ui.Primary("New version...", delegate { NewVersionOfSelected(); });
            buildWin = Ui.Button("Build .intunewin", delegate { BuildSelected(); });
            sandbox = Ui.Button("Test in Sandbox", delegate { HandOffSelected(PageIds.Sandbox, HandoffActions.Test); });
            documentation = Ui.Button("Documentation", delegate { SaveDocumentation(); });
            publish = Ui.Button("Publish", delegate { ShowPublishMenu(); });
            openSource = Ui.Button("Open source folder", delegate { OpenSource(); });
            watch = Ui.Button("Watch for updates...", delegate { HandOffSelected(PageIds.Watch, HandoffActions.Open); });
            watch.Visible = !Policy.IsOn(PolicyNames.DisableUpdateWatch);

            TableLayoutPanel top = new TableLayoutPanel();
            top.AutoSize = true;
            top.Dock = DockStyle.Fill;
            top.ColumnCount = 5;
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            top.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            top.Controls.Add(Muted("Library folder"), 0, 0);
            folder.Margin = new Padding(8, 3, 4, 3);
            top.Controls.Add(folder, 1, 0);
            top.Controls.Add(change, 2, 0);
            top.Controls.Add(useDefault, 3, 0);
            top.Controls.Add(shared, 4, 0);

            search.Dock = DockStyle.Fill;
            search.Margin = new Padding(0, 0, 8, 2);
            TableLayoutPanel left = new TableLayoutPanel();
            left.Dock = DockStyle.Fill;
            left.ColumnCount = 1;
            left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            left.Controls.Add(search, 0, 0);
            left.Controls.Add(appList, 0, 1);

            TableLayoutPanel right = new TableLayoutPanel();
            right.Dock = DockStyle.Fill;
            right.ColumnCount = 1;
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 32));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 68));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            right.Controls.Add(appTitle, 0, 0);
            right.Controls.Add(appMeta, 0, 1);
            versionList.Margin = new Padding(0, 4, 0, 4);
            right.Controls.Add(versionList, 0, 2);
            right.Controls.Add(details, 0, 3);
            right.Controls.Add(Ui.Row(newVersionButton, edit, setIcon, checkWinget, export, delete), 0, 4);
            right.Controls.Add(Ui.Row(buildWin, sandbox, publish, openSource), 0, 5);
            // A third row, so the buttons fit at 1280 pixels.
            right.Controls.Add(Ui.Row(documentation, watch), 0, 6);

            TableLayoutPanel split = new TableLayoutPanel();
            split.Dock = DockStyle.Fill;
            split.ColumnCount = 2;
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 36));
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 64));
            split.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            split.Controls.Add(left, 0, 0);
            split.Controls.Add(right, 1, 0);

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            root.Controls.Add(top, 0, 0);
            root.Controls.Add(empty, 0, 1);
            root.Controls.Add(split, 0, 2);
            Body.AutoScroll = false;
            Body.Controls.Add(root);

            headNew = new FlatButton("New version", Glyph.Plus);
            headNew.Primary = true;
            headNew.Click += delegate { NewVersionOfSelected(); };
            FlatButton import = new FlatButton("Import", Glyph.Upload);
            import.Outline = true;
            import.Click += delegate { ImportApp(); };
            AddHeadButton(headNew);
            AddHeadButton(import);

            search.TextChanged += delegate { FillList(SelectedId()); };
            appList.SelectedIndexChanged += delegate { ShowApp(); };
            versionList.SelectedIndexChanged += delegate { ShowVersion(); };
            versionList.DoubleClick += delegate { HandOffSelected(PageIds.IntunePackage, HandoffActions.Prefill); };
            SetActions();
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

        bool IsShot { get { return shot || (Host != null && Host.IsShot); } }

        // ---------- the folder ----------

        void SetStore()
        {
            string root = LibraryStore.ResolveRoot();
            if (store == null || !string.Equals(store.Root, root, StringComparison.OrdinalIgnoreCase)) store = new LibraryStore(root);
            folder.Text = root;
            bool fixedByPolicy = LibraryStore.IsFixedByPolicy;
            change.Enabled = useDefault.Enabled = !fixedByPolicy;
            shared.Text = fixedByPolicy ? "Set by your organization" : (LibraryStore.IsShared(root) ? "Shared folder" : "On this PC only");
        }

        void ChangeFolder()
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Choose the library folder. A folder on a network share lets a team use one library.";
                if (Directory.Exists(folder.Text)) d.SelectedPath = folder.Text;
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                Settings.Set(PrefKeys.LibraryFolder, d.SelectedPath);
            }
            loaded = false;
            SetStore();
            LoadApps(null, null);
        }

        void UseDefaultFolder()
        {
            Settings.Remove(PrefKeys.LibraryFolder);
            loaded = false;
            SetStore();
            LoadApps(null, null);
        }

        // ---------- load and show ----------

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            if (IsShot) return;
            SetStore();
            LoadApps(SelectedId(), null);
        }

        // Reads the library folder (it can be a slow share), then shows it. after runs when the list is there.
        void LoadApps(string selectId, Action after)
        {
            if (after != null) pending.Add(after);
            if (loading) return;
            loading = true;
            List<LibraryApp> list = null;
            List<string> found = new List<string>();
            LibraryStore s = store;
            Size iconSize = icons.ImageSize;
            Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>();
            Run("Reading the library", delegate ()
            {
                list = s.List(found);
                foreach (LibraryApp a in list)
                {
                    Bitmap b = LoadIcon(s, a, iconSize);
                    if (b != null) cache[a.Id] = b;
                }
            }, delegate
            {
                loading = false;
                loaded = true;
                foreach (Bitmap old in iconCache.Values) old.Dispose();
                iconCache = cache;
                apps = list ?? new List<LibraryApp>();
                problems = found;
                foreach (string p in found) Log("Library: " + p);
                FillList(selectId);
                Action[] todo = pending.ToArray();
                pending.Clear();
                foreach (Action a in todo) a();
            });
            // A failed read ends the busy state in Run; make sure a queued action is not stuck.
        }

        string SelectedId()
        {
            LibraryApp a = SelectedApp;
            return a == null ? null : a.Id;
        }

        LibraryApp SelectedApp
        {
            get { return appList.SelectedItems.Count == 0 ? null : appList.SelectedItems[0].Tag as LibraryApp; }
        }

        LibraryVersion SelectedVersion
        {
            get { return versionList.SelectedItems.Count == 0 ? null : versionList.SelectedItems[0].Tag as LibraryVersion; }
        }

        void FillList(string selectId)
        {
            string term = search.Text.Trim().ToLowerInvariant();
            appList.BeginUpdate();
            appList.Items.Clear();
            icons.Images.Clear();
            icons.Images.Add("none", new Bitmap(icons.ImageSize.Width, icons.ImageSize.Height));
            ListViewItem pick = null;
            foreach (LibraryApp a in apps)
            {
                if (term.Length > 0)
                {
                    string hay = ((a.Name ?? "") + " " + (a.Publisher ?? "") + " " + (a.WingetId ?? "")).ToLowerInvariant();
                    if (hay.IndexOf(term, StringComparison.Ordinal) < 0) continue;
                }
                LibraryVersion latest = a.Latest;
                ListViewItem it = new ListViewItem(a.Name ?? "");
                it.SubItems.Add(latest == null ? "" : latest.Version);
                it.SubItems.Add(a.Publisher ?? "");
                it.SubItems.Add(LastPublished(a));
                it.Tag = a;
                it.ImageKey = IconFor(a);
                appList.Items.Add(it);
                if (a.Id == selectId) pick = it;
            }
            appList.EndUpdate();
            if (pick == null && appList.Items.Count > 0) pick = appList.Items[0];
            if (pick != null) pick.Selected = true;
            else ShowApp();
            UpdateEmpty();
        }

        // Adds the icon of an app from the background read, or the empty one.
        string IconFor(LibraryApp a)
        {
            Bitmap b;
            if (IsShot || a == null || !iconCache.TryGetValue(a.Id, out b)) return "none";
            icons.Images.Add(a.Id, b);
            return a.Id;
        }

        // Reads and scales one icon file. Runs on the worker thread. Null when there is none or it is not an image.
        static Bitmap LoadIcon(LibraryStore store, LibraryApp a, Size size)
        {
            try
            {
                string f = store.IconPath(a);
                if (f == null) return null;
                using (Image img = Image.FromFile(f))
                {
                    Bitmap b = new Bitmap(size.Width, size.Height);
                    using (Graphics g = Graphics.FromImage(b))
                    {
                        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                        g.DrawImage(img, 0, 0, b.Width, b.Height);
                    }
                    return b;
                }
            }
            catch (Exception) { return null; }
        }

        static string LastPublished(LibraryApp a)
        {
            DateTime last = DateTime.MinValue;
            foreach (LibraryVersion v in a.Versions) if (v.PublishedUtc > last) last = v.PublishedUtc;
            return last == DateTime.MinValue ? "" : Local(last, false);
        }

        static string Local(DateTime utc, bool time)
        {
            if (utc == DateTime.MinValue) return "";
            return utc.ToLocalTime().ToString(time ? "yyyy-MM-dd HH:mm" : "yyyy-MM-dd", CultureInfo.CurrentCulture);
        }

        void UpdateEmpty()
        {
            string text = "";
            if (apps.Count == 0 && loaded)
                text = "The library is empty. Save an app here from Analyze, Winget, Intune package or Publish, or choose Import to add a .pvapp file.";
            if (problems.Count > 0)
                text = (text.Length > 0 ? text + " " : "") + problems.Count + " app file(s) could not be read and are skipped. See the Activity panel.";
            empty.Text = text;
            empty.Visible = text.Length > 0;
        }

        void ShowApp()
        {
            LibraryApp a = SelectedApp;
            versionList.BeginUpdate();
            versionList.Items.Clear();
            if (a == null)
            {
                appTitle.Text = "";
                appMeta.Text = "";
                details.Text = "";
                versionList.EndUpdate();
                SetActions();
                return;
            }
            appTitle.Text = a.Name;
            StringBuilder meta = new StringBuilder();
            meta.Append(a.Publisher ?? "No publisher");
            if (!string.IsNullOrEmpty(a.WingetId)) meta.Append("   |   winget ").Append(a.WingetId);
            meta.Append("   |   ").Append(a.Versions.Count).Append(a.Versions.Count == 1 ? " version" : " versions");
            if (a.UpdatedUtc != DateTime.MinValue) meta.Append("   |   saved ").Append(Local(a.UpdatedUtc, true)).Append(string.IsNullOrEmpty(a.UpdatedBy) ? "" : " by " + a.UpdatedBy);
            appMeta.Text = meta.ToString();
            List<LibraryVersion> sorted = new List<LibraryVersion>(a.Versions);
            sorted.Sort(delegate (LibraryVersion x, LibraryVersion y) { return WingetVersion.Compare(y.Version, x.Version); });
            foreach (LibraryVersion v in sorted)
            {
                ListViewItem it = new ListViewItem(v.Version);
                it.SubItems.Add(Local(v.AddedUtc, true));
                it.SubItems.Add(Local(v.PublishedUtc, true));
                it.SubItems.Add(store == null || IsShot ? v.Sandbox ?? "" : TestRecordStore.LibraryText(store.FolderOf(a), v.Version, v.Sandbox));
                it.SubItems.Add(v.IntuneAppId ?? "");
                it.Tag = v;
                versionList.Items.Add(it);
            }
            versionList.EndUpdate();
            if (versionList.Items.Count > 0) versionList.Items[0].Selected = true;
            else ShowVersion();
            SetActions();
        }

        void ShowVersion()
        {
            LibraryApp a = SelectedApp;
            LibraryVersion v = SelectedVersion;
            if (a == null) { details.Text = ""; SetActions(); return; }
            string nl = Environment.NewLine;
            StringBuilder b = new StringBuilder();
            if (v == null) b.Append("This app has no version yet. Choose New version.").Append(nl);
            else
            {
                b.Append("Version:     ").Append(v.Version).Append(nl);
                b.Append("Source:      ").Append(v.SourceFolder).Append(nl);
                b.Append("Setup file:  ").Append(v.SetupFile).Append(nl);
                if (!string.IsNullOrEmpty(v.Sha256)) b.Append("SHA256:      ").Append(v.Sha256).Append(nl);
                b.Append("Install:     ").Append(v.InstallCommand).Append(nl);
                b.Append("Uninstall:   ").Append(v.UninstallCommand).Append(nl);
                if (v.Detection.Count == 0) b.Append("Detection:   none").Append(nl);
                foreach (AppRule r in v.Detection) b.Append("Detection:   ").Append(RuleText(r)).Append(nl);
                if (!string.IsNullOrEmpty(v.IntuneWin)) b.Append("Build:       ").Append(v.IntuneWin).Append(nl);
                if (!string.IsNullOrEmpty(v.Notes)) b.Append("Version notes: ").Append(v.Notes).Append(nl);
            }
            AppPackage t = a.Template;
            if (t != null)
            {
                b.Append(nl);
                b.Append("For every version: ").Append(t.Context == InstallContext.User ? "user" : "system").Append(" context, ")
                    .Append(t.Architectures).Append(", ").Append(t.Requirements.Count).Append(" requirement(s), ")
                    .Append(t.Assignments.Count).Append(" assignment(s), ").Append(t.ReturnCodes.Count).Append(" return code(s)").Append(nl);
            }
            if (!string.IsNullOrEmpty(a.Notes)) b.Append(nl).Append("Notes: ").Append(a.Notes).Append(nl);
            details.Text = b.ToString();
            SetActions();
        }

        static string RuleText(AppRule r)
        {
            string op = r.Op == CompareOp.NotConfigured ? "" : " " + r.Op + " " + r.Value;
            switch (r.Kind)
            {
                case RuleKind.MsiProductCode: return "MSI product code " + r.ProductCode;
                case RuleKind.File: return "File " + r.Path + "\\" + r.FileOrFolder + "  " + r.FileCheck + op;
                case RuleKind.Registry: return "Registry " + r.KeyPath + (string.IsNullOrEmpty(r.ValueName) ? "" : "  " + r.ValueName) + "  " + r.RegistryCheck + op;
                default: return "Script rule" + (string.IsNullOrEmpty(r.DisplayName) ? "" : " " + r.DisplayName);
            }
        }

        void SetActions()
        {
            bool app = SelectedApp != null;
            bool ver = app && SelectedVersion != null;
            newVersionButton.Enabled = headNew.Enabled = app;
            edit.Enabled = setIcon.Enabled = export.Enabled = delete.Enabled = app;
            checkWinget.Enabled = app && !string.IsNullOrEmpty(SelectedApp.WingetId) && Services.Http != null && !Policy.IsOn(PolicyNames.DisableWinget);
            buildWin.Enabled = sandbox.Enabled = documentation.Enabled = watch.Enabled = ver;
            publish.Enabled = ver && !Policy.IsOn(PolicyNames.DisableGraphSignIn);
            openSource.Enabled = ver && !string.IsNullOrEmpty(SelectedVersion.SourceFolder);
        }

        // ---------- save ----------

        // Runs an action on the UI thread after the current job has ended, so a new job can start from it.
        void Later(Action a)
        {
            if (IsDisposed || !IsHandleCreated) return;
            BeginInvoke((MethodInvoker)delegate { a(); });
        }

        // Does the extra work and saves the app, off the UI thread (the library can be on a slow share).
        // A changed revision asks what to do, on the UI thread, after the worker is done. after gets true when it was saved.
        void SaveApp(string busyText, LibraryApp app, Action<IJob> extra, Action<bool> after)
        {
            Exception failed = null;
            bool conflict = false;
            LibraryStore s = store;
            Run(busyText, delegate (IJob job)
            {
                try
                {
                    if (extra != null) extra(job);
                    s.Save(app);
                }
                catch (LibraryConflictException) { conflict = true; }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { failed = ex; }
            }, delegate
            {
                if (failed != null) { Error(failed); Later(delegate { after(false); }); return; }
                if (!conflict) { Later(delegate { after(true); }); return; }
                Later(delegate { AskConflict(app, after); });
            });
        }

        void AskConflict(LibraryApp app, Action<bool> after)
        {
            DialogResult r = MessageBox.Show(FindForm(),
                "Someone else changed this app. Reload, or keep your changes and overwrite.\r\n\r\nYes keeps your changes and overwrites. No reloads the app and drops your changes.",
                AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
            if (r != DialogResult.Yes) { after(false); return; }
            Exception failed = null;
            LibraryStore s = store;
            Run("Saving " + app.Name, delegate () { try { s.Save(app, true); } catch (Exception ex) { failed = ex; } }, delegate
            {
                if (failed != null) Error(failed);
                Later(delegate { after(failed == null); });
            });
        }

        // ---------- actions on an app ----------

        void EditApp()
        {
            LibraryApp a = SelectedApp;
            if (a == null) return;
            string[] r = Ui.Prompt(FindForm(), "Edit " + a.Name,
                new string[] { "Name", "Publisher", "Description", "Information URL", "Winget id", "Notes" },
                new string[] { a.Name, a.Publisher, a.Description, a.InformationUrl, a.WingetId, a.Notes }, null);
            if (r == null) return;
            if (r[0].Trim().Length == 0) { ShowResult(ResultKind.Info, "The app needs a name.", ""); return; }
            a.Name = r[0].Trim();
            a.Publisher = Empty(r[1]);
            a.Description = Empty(r[2]);
            a.InformationUrl = Empty(r[3]);
            a.WingetId = Empty(r[4]);
            a.Notes = Empty(r[5]);
            string id = a.Id;
            SaveApp("Saving " + a.Name, a, null, delegate (bool ok) { LoadApps(id, null); });
        }

        static string Empty(string s)
        {
            s = (s ?? "").Trim();
            return s.Length == 0 ? null : s;
        }

        void PickIcon()
        {
            LibraryApp a = SelectedApp;
            if (a == null) return;
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.ico|All files|*.*";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                string file = d.FileName;
                LibraryStore s = store;
                string id = a.Id;
                SaveApp("Saving the icon of " + a.Name, a, delegate (IJob job) { s.SetIcon(a, file); }, delegate (bool ok) { LoadApps(id, null); });
            }
        }

        void ExportApp()
        {
            LibraryApp a = SelectedApp;
            if (a == null) return;
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "PackVice app|*.pvapp";
                d.FileName = LibraryStore.Slug(a.Name) + ".pvapp";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                string target = d.FileName;
                string id = a.Id;
                Run("Exporting " + a.Name, delegate () { store.Export(id, target); }, delegate
                {
                    Log("Exported " + target);
                    ShowDone("Exported " + a.Name + ".", "The file is " + target + ".", OpenFolderAction(target, "Show the file"));
                });
            }
        }

        void ImportApp()
        {
            if (store == null) return;
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "PackVice app|*.pvapp|All files|*.*";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                ImportFile(d.FileName);
            }
        }

        void ImportFile(string file)
        {
            if (store == null) SetStore();
            LibraryApp imported = null;
            Run("Importing " + Path.GetFileName(file), delegate () { imported = store.Import(file); }, delegate
            {
                Log("Imported " + imported.Name + " from " + file);
                ShowDone("Imported " + imported.Name + ".", "It is in the library now.");
                LoadApps(imported.Id, null);
            });
        }

        void DeleteApp()
        {
            LibraryApp a = SelectedApp;
            if (a == null) return;
            if (MessageBox.Show(FindForm(), "Delete " + a.Name + " from the library?\r\n\r\nThe folder is moved to .deleted inside the library folder, so you can get it back.",
                AppInfo.Name, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            string id = a.Id;
            Run("Deleting " + a.Name, delegate () { store.Delete(id); }, delegate
            {
                Log("Deleted " + a.Name);
                ShowDone("Deleted " + a.Name + " from the library.", "The folder is moved to .deleted inside the library folder, so you can get it back.");
                LoadApps(null, null);
            });
        }

        void CheckWinget()
        {
            LibraryApp a = SelectedApp;
            if (a == null || string.IsNullOrEmpty(a.WingetId) || Services.Http == null) return;
            string id = a.WingetId;
            WingetPackage found = null;
            Run("Checking winget for " + a.Name, delegate (IJob job) { found = new GitHubCatalog(Services.Http).Find(id, job.Cancel); }, delegate
            {
                LibraryVersion latest = a.Latest;
                if (found == null || found.Versions.Count == 0)
                {
                    ShowResult(ResultKind.Info, "There is no package with the id " + id + " in the winget catalog.", "");
                    return;
                }
                string newest = found.Versions[0];
                if (latest != null && WingetVersion.Compare(newest, latest.Version) <= 0)
                {
                    ShowResult(ResultKind.Info, a.Name + " " + latest.Version + " is the newest version in winget.", "");
                    return;
                }
                string have = latest == null ? "no version" : latest.Version;
                if (MessageBox.Show(FindForm(), "Winget has " + a.Name + " " + newest + ". The library has " + have + ".\r\n\r\nOpen the Winget page to download it?",
                    AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                AppPackage hand = new AppPackage();
                hand.WingetId = id;
                hand.WingetVersion = newest;
                hand.LibraryAppId = a.Id;
                Go(PageIds.Winget, Handoff.ForPackage(HandoffActions.Open, hand));
            });
        }

        // ---------- new version ----------

        void NewVersionOfSelected()
        {
            LibraryApp a = SelectedApp;
            if (a != null) OpenNewVersion(a, null, null);
        }

        void OpenNewVersion(LibraryApp app, string setupPath, AppPackage guessed)
        {
            using (NewVersionForm f = new NewVersionForm(app, setupPath, guessed))
            {
                if (f.ShowDialog(FindForm()) != DialogResult.OK || f.Result == null) return;
                ApplyNewVersion(app, f.Result, f.Build, f.PublishAction);
            }
        }

        void ApplyNewVersion(LibraryApp app, AppPackage pkg, bool build, string publishAction)
        {
            LibraryVersion v = null;
            bool keep = Settings.GetBool(LibrarySettings.KeepBuildsKey, true);
            LibraryStore s = store;
            SaveApp("Saving " + app.Name + " " + pkg.Version, app, delegate (IJob job)
            {
                v = s.AddVersion(app, pkg);
                if (build) v.IntuneWin = MakeBuild(app, v, pkg, keep, job);
            }, delegate (bool ok)
            {
                if (!ok || v == null) { LoadApps(app.Id, null); return; }
                Usage.Count(UsageCounters.LibraryNewVersion);
                Log("Saved " + app.Name + " " + v.Version + " in the library.");
                ShowDone("Saved " + app.Name + " " + v.Version + " in the library.", build ? "The .intunewin of this version is built and kept with it." : "");
                LoadApps(app.Id, null);
                if (publishAction != null) Publish(app, v, publishAction);
            });
        }

        // Builds the .intunewin and returns what to store in the version (relative to the app folder when kept in the library).
        string MakeBuild(LibraryApp app, LibraryVersion v, AppPackage pkg, bool keep, IJob job)
        {
            string outFolder;
            if (keep) outFolder = store.BuildsFolder(app, v.Version);
            else
            {
                string saved = Settings.Get(PrefKeys.OutputFolder);
                string src = Path.GetFullPath(pkg.SourceFolder).TrimEnd('\\', '/');
                outFolder = !string.IsNullOrEmpty(saved) ? saved : Path.Combine(Path.GetDirectoryName(src) ?? src, "Intune");
            }
            string file = IntuneWin.Create(pkg.SourceFolder, pkg.SetupFile, outFolder, delegate (string s) { job.Log(s); });
            if (!keep) return file;
            return "builds\\" + Path.GetFileName(outFolder) + "\\" + Path.GetFileName(file);
        }

        void BuildSelected()
        {
            LibraryApp a = SelectedApp;
            LibraryVersion v = SelectedVersion;
            if (a == null || v == null) return;
            AppPackage pkg = store.ToPackage(a, v);
            if (string.IsNullOrEmpty(pkg.SourceFolder))
            {
                ShowResult(ResultKind.Info, "This version has no source folder.", "");
                return;
            }
            bool keep = Settings.GetBool(LibrarySettings.KeepBuildsKey, true);
            SaveApp("Building " + a.Name + " " + v.Version, a, delegate (IJob job)
            {
                // The folder can be on a share: it is checked here, off the window thread.
                if (!Directory.Exists(pkg.SourceFolder)) throw new DirectoryNotFoundException("The source folder of this version is not there: " + pkg.SourceFolder + ". Connect the share or change the folder, then try again.");
                v.IntuneWin = MakeBuild(a, v, pkg, keep, job);
            }, delegate (bool ok)
            {
                if (ok)
                {
                    Log("Built " + v.IntuneWin);
                    ShowDone("Built the .intunewin of " + a.Name + " " + v.Version + ".", "It is kept with this version in the library.", new ResultAction("Publish to Intune", Glyph.Cloud, delegate { Publish(a, v, HandoffActions.PublishNew); }));
                }
                LoadApps(a.Id, null);
            });
        }

        // ---------- documentation ----------

        void SaveDocumentation()
        {
            LibraryApp a = SelectedApp;
            LibraryVersion v = SelectedVersion;
            if (a == null || v == null || store == null) return;
            LibraryStore s = store;
            List<string> files = null;
            Run("Writing the documentation of " + a.Name + " " + v.Version, delegate ()
            {
                DocModel m = PackageDoc.Build(PackageDoc.ForLibrary(s, a, v, BlueprintStore.Default().List(null)));
                files = PackageDoc.Write(m, PackageDoc.FolderFor(s, a), PackageDoc.SafeName(v.Version), true, true);
            }, delegate
            {
                Usage.Count(UsageCounters.DocSave);
                ShowDone("Saved the documentation of " + a.Name + " " + v.Version + ".", files[0], OpenFolderAction(files[0], "Show the file"));
                DocumentationUi.Open(files[0]);
            });
        }

        // ---------- hand over ----------

        void HandOffSelected(string pageId, string action)
        {
            LibraryApp a = SelectedApp;
            LibraryVersion v = SelectedVersion;
            if (a == null || v == null || store == null) return;
            AppPackage p = store.ToPackage(a, v);
            if (action == HandoffActions.Test) TestRecorder.PreferBuild(p);
            if (!Go(pageId, Handoff.ForPackage(action, p)))
                ShowResult(ResultKind.Info, "That page is not available.", "");
        }

        void Publish(LibraryApp a, LibraryVersion v, string action)
        {
            AppPackage p = store.ToPackage(a, v);
            if (action == HandoffActions.PublishNew) p.IntuneAppId = null;
            if (!Go(PageIds.Publish, Handoff.ForPackage(action, p)))
                ShowResult(ResultKind.Info, "Publish to Intune is not available.", "");
        }

        void ShowPublishMenu()
        {
            LibraryApp a = SelectedApp;
            LibraryVersion v = SelectedVersion;
            if (a == null || v == null) return;
            ContextMenuStrip m = Menus.New(Theme);
            bool linked = !string.IsNullOrEmpty(v.IntuneAppId) || !string.IsNullOrEmpty(a.IntuneAppId);
            ToolStripMenuItem u = Menus.Add(m, "Update the app in Intune", delegate { Publish(a, v, HandoffActions.PublishUpdate); });
            ToolStripMenuItem s = Menus.Add(m, "Supersede the app in Intune", delegate { Publish(a, v, HandoffActions.PublishSupersede); });
            u.Enabled = s.Enabled = linked;
            Menus.Add(m, "Publish as a new app", delegate { Publish(a, v, HandoffActions.PublishNew); });
            m.Show(publish, new Point(0, publish.Height));
        }

        void OpenSource()
        {
            LibraryVersion v = SelectedVersion;
            if (v == null || string.IsNullOrEmpty(v.SourceFolder)) return;
            string folderPath = v.SourceFolder;
            WhenFound(folderPath, true, delegate
            {
                string err = ResultActions.Reveal(folderPath);
                if (err != null) ShowResult(ResultKind.Failed, "The folder could not be opened.", err);
            });
        }

        // ---------- from other pages ----------

        public override bool CanOpen(string path)
        {
            return path != null && path.EndsWith(".pvapp", StringComparison.OrdinalIgnoreCase) && File.Exists(path);
        }

        public override void Open(string path)
        {
            if (!CanOpen(path)) return;
            if (store == null) SetStore();
            ImportFile(path);
        }

        public override void Receive(Handoff h)
        {
            if (h == null) return;
            if (store == null) SetStore();
            if (h.Action == HandoffActions.SaveToLibrary && h.Package != null)
            {
                AppPackage p = h.Package;
                WhenLoaded(delegate { SaveFromPackage(p); });
                return;
            }
            if (h.Action == HandoffActions.NewVersion && h.Package != null)
            {
                AppPackage p = h.Package;
                WhenLoaded(delegate
                {
                    LibraryApp a = FindApp(p);
                    if (a == null) { ShowResult(ResultKind.Info, "That app is not in the library.", ""); return; }
                    SelectApp(a);
                    OpenNewVersion(a, p.SetupPath, p);
                });
                return;
            }
            base.Receive(h);
        }

        void WhenLoaded(Action a)
        {
            LoadApps(SelectedId(), a);
        }

        LibraryApp FindApp(AppPackage p)
        {
            if (!string.IsNullOrEmpty(p.LibraryAppId))
                foreach (LibraryApp a in apps) if (a.Id == p.LibraryAppId) return a;
            if (!string.IsNullOrEmpty(p.WingetId))
                foreach (LibraryApp a in apps) if (string.Equals(a.WingetId, p.WingetId, StringComparison.OrdinalIgnoreCase)) return a;
            if (!string.IsNullOrEmpty(p.Name))
                foreach (LibraryApp a in apps)
                    if (string.Equals(a.Name, p.Name, StringComparison.OrdinalIgnoreCase) && string.Equals(a.Publisher ?? "", p.Publisher ?? "", StringComparison.OrdinalIgnoreCase)) return a;
            return null;
        }

        void SelectApp(LibraryApp a)
        {
            search.Text = "";
            FillList(a.Id);
        }

        void SaveFromPackage(AppPackage p)
        {
            LibraryApp preset = FindApp(p);
            LibraryApp target;
            using (SaveToLibraryForm f = new SaveToLibraryForm(p, apps, preset))
            {
                if (f.ShowDialog(FindForm()) != DialogResult.OK) return;
                target = f.Target;
            }
            Usage.Count(UsageCounters.LibrarySave);
            if (target == null)
            {
                LibraryApp app = store.FromPackage(p, false);
                SaveApp("Saving " + app.Name, app, delegate (IJob job) { app.Versions[0] = LibraryStore.VersionFromPackage(p); }, delegate (bool ok)
                {
                    if (!ok) return;
                    Log("Saved " + app.Name + " in the library.");
                    LoadApps(app.Id, null);
                });
                return;
            }
            string setup = p.SetupPath;
            if (setup != null && File.Exists(setup)) OpenNewVersion(target, setup, p);
            else
            {
                LibraryVersion v = null;
                LibraryStore s = store;
                SaveApp("Saving " + target.Name, target, delegate (IJob job) { v = s.AddVersion(target, p); }, delegate (bool ok)
                {
                    if (ok && v != null) Log("Saved " + target.Name + " " + v.Version + " in the library.");
                    LoadApps(target.Id, null);
                });
            }
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            LibraryApp a = SelectedApp;
            PageCommand nv = new PageCommand("New version of the selected app", "Pick the new installer and plan the changes", delegate { NewVersionOfSelected(); });
            nv.Enabled = a != null;
            l.Add(nv);
            l.Add(new PageCommand("Import a .pvapp file", "Add an exported app to the library", delegate { ImportApp(); }));
            PageCommand ex = new PageCommand("Export the selected app", "Save it as a .pvapp file", delegate { ExportApp(); });
            ex.Enabled = a != null;
            l.Add(ex);
            PageCommand cw = new PageCommand("Check winget for a newer version", "Compare the selected app with the winget catalog", delegate { CheckWinget(); });
            cw.Enabled = checkWinget.Enabled;
            l.Add(cw);
            l.Add(new PageCommand("Change the library folder", "Use another folder, such as a network share", delegate { ChangeFolder(); }));
            l.Add(new PageCommand("Reload the library", "Read the library folder again", delegate { LoadApps(SelectedId(), null); }));
            return l;
        }

        public override void RefreshPage()
        {
            if (!IsShot && store != null) LoadApps(SelectedId(), null);
        }

        public override void FocusFirst()
        {
            search.Focus();
        }

        // ---------- screenshot ----------

        public override void Shot(ShotRequest r)
        {
            shot = true;
            folder.Text = "\\\\files\\packages\\PackVice Library";
            shared.Text = "Shared folder";
            LibraryApp notes = Made("Example Notes", "Example Software", "ExampleSoftware.ExampleNotes", new string[] { "4.2.0", "4.1.0", "4.0.2" });
            notes.Versions[0].PublishedUtc = new DateTime(2026, 12, 15, 10, 20, 0, DateTimeKind.Utc);
            notes.Versions[0].IntuneAppId = "7d3e2f10-5a9c-4b61-8c0d-1e2f3a4b5c6d";
            notes.Versions[0].Sandbox = "passed";
            notes.Versions[1].PublishedUtc = new DateTime(2026, 11, 20, 8, 5, 0, DateTimeKind.Utc);
            notes.Versions[1].IntuneAppId = "2b9a4c8e-0f13-47d5-a6b7-9c8d7e6f5a4b";
            notes.Versions[1].Sandbox = "passed";
            notes.UpdatedUtc = new DateTime(2026, 12, 15, 10, 20, 0, DateTimeKind.Utc);
            notes.UpdatedBy = "alex";
            notes.Notes = "Needs the licence file in the source folder.";
            LibraryApp sync = Made("Sample Sync", "Example Software", "ExampleSoftware.SampleSync", new string[] { "2.2.0", "2.1.0" });
            LibraryApp viewer = Made("Demo Viewer", "Examples Ltd", null, new string[] { "1.0.3" });
            apps = new List<LibraryApp>(new LibraryApp[] { viewer, notes, sync });
            loaded = true;
            FillList(notes.Id);
        }

        static LibraryApp Made(string name, string publisher, string wingetId, string[] versions)
        {
            LibraryApp a = new LibraryApp();
            a.Id = LibraryStore.NewId();
            a.Name = name;
            a.Publisher = publisher;
            a.WingetId = wingetId;
            foreach (string ver in versions)
            {
                LibraryVersion v = new LibraryVersion();
                v.Version = ver;
                v.AddedUtc = new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc);
                v.SourceFolder = "\\\\files\\packages\\" + name + "\\" + ver;
                v.SetupFile = name.Replace(" ", "") + ".msi";
                v.Sha256 = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";
                v.InstallCommand = "msiexec /i \"" + v.SetupFile + "\" /qn /norestart";
                v.UninstallCommand = "msiexec /x {6F1C2B3A-1111-4222-8333-444455556666} /qn /norestart";
                v.Detection.Add(AppRule.MsiCode("{6F1C2B3A-1111-4222-8333-444455556666}"));
                a.Versions.Add(v);
            }
            return a;
        }
    }
}
