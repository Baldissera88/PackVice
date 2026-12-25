namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Threading;
    using System.Windows.Forms;

    // Made-up blueprints for screenshots, and what the bar and the settings share.
    static class BlueprintUi
    {
        public static List<Blueprint> Demo()
        {
            Blueprint a = new Blueprint();
            a.Id = "example-corp";
            a.Name = "Example Corp";
            a.NamePattern = "{Publisher} {Name} {Version}";
            a.Owner = "Example Corp IT";
            a.Developer = "Endpoint team";
            a.InformationUrl = "https://intranet.example.com/apps";
            a.PrivacyUrl = "https://intranet.example.com/privacy";
            a.Notes = "Packaged by the endpoint team.";
            a.MsiManufacturer = "Example Corp";
            a.PsadtVendor = "Example Corp";
            a.PsadtAuthor = "Endpoint team";
            a.Context = InstallContext.System;
            a.Restart = RestartBehavior.Suppress;
            a.MaxRunMinutes = 90;
            a.ReturnCodes = AppPackage.StandardReturnCodes();
            a.Architectures = "x64";
            a.MinimumWindows = "v10_21H2";
            a.Notifications = "showReboot";
            a.Detection = Blueprint.DetectionMsi;
            a.OutputFolder = @"C:\Packages\{Publisher}\{Name}\{Version}";
            AppAssignment pilot = new AppAssignment();
            pilot.Intent = AssignmentIntent.Available;
            pilot.GroupName = "PV Pilot Devices";
            pilot.GroupId = "1b2c3d4e-0000-4000-8000-0123456789ab";
            a.Assignments.Add(pilot);
            a.PilotGroupName = pilot.GroupName;
            a.PilotGroupId = pilot.GroupId;
            a.PilotDays = 3;
            Blueprint b = new Blueprint();
            b.Id = "northwind";
            b.Name = "Northwind";
            b.Owner = "Northwind Operations";
            return new List<Blueprint>(new Blueprint[] { a, b });
        }

        // True when the control is on a page of a screenshot run.
        public static bool IsShot(Control c)
        {
            for (; c != null; c = c.Parent)
            {
                ToolPage p = c as ToolPage;
                if (p != null) return p.Host != null && p.Host.IsShot;
            }
            return false;
        }
    }

    // "Blueprint: [name] Apply" on the pages that fill in a package. The page gets the chosen blueprint and whether
    // its values replace what is there.
    public sealed class BlueprintBar : FlowLayoutPanel
    {
        readonly ComboBox pick = Ui.Combo();
        readonly Button apply;
        readonly CheckBox onlyEmpty = Ui.Check("Only empty fields", false);
        readonly Label note = new Label();
        List<Blueprint> list = new List<Blueprint>();
        int reading;

        public BlueprintBar(Action<Blueprint, bool> handler)
        {
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            WrapContents = false;
            Margin = new Padding(0);
            pick.Width = Dpi.S(220);
            pick.AccessibleName = "Blueprint";
            apply = Ui.Button("Apply", delegate
            {
                Blueprint b = Selected;
                if (b == null) return;
                Usage.Count(UsageCounters.BlueprintApply);
                // The Sign page starts with this certificate.
                if (!string.IsNullOrEmpty(b.CertThumbprint)) Settings.Set(PrefKeys.CertThumbprint, b.CertThumbprint);
                handler(b, !onlyEmpty.Checked);
            });
            note.AutoSize = true;
            note.Tag = "muted";
            note.Anchor = AnchorStyles.Left;
            foreach (Control c in new Control[] { pick, apply, onlyEmpty, note })
            {
                c.Margin = new Padding(0, c == note || c == onlyEmpty ? Dpi.S(6) : Dpi.S(2), Dpi.S(8), Dpi.S(2));
                Controls.Add(c);
            }
            Fill(new List<Blueprint>(), true);
        }

        Blueprint Selected
        {
            get { return pick.SelectedIndex >= 0 && pick.SelectedIndex < list.Count ? list[pick.SelectedIndex] : null; }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            BeginInvoke((MethodInvoker)Reload);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible && IsHandleCreated) Reload();
        }

        // The folder can be on a share: it is read in the background.
        public void Reload()
        {
            if (BlueprintUi.IsShot(this)) { Fill(BlueprintUi.Demo(), false); return; }
            int mine = ++reading;
            Dlg.Work<List<Blueprint>>(this, delegate { return BlueprintStore.Default().List(null); },
                delegate (List<Blueprint> found) { if (mine == reading) Fill(found, false); }, delegate { });
        }

        void Fill(List<Blueprint> found, bool first)
        {
            Blueprint before = Selected;
            list = found;
            pick.Items.Clear();
            foreach (Blueprint b in list) pick.Items.Add(b.Name);
            string forced = BlueprintStore.ForcedName;
            Blueprint choose = BlueprintStore.Active(list);
            if (forced == null)
            {
                Blueprint kept = before == null ? null : BlueprintStore.Find(list, before.Id);
                if (kept != null) choose = kept;
                if (choose == null && list.Count > 0) choose = list[0];
            }
            pick.SelectedIndex = choose == null ? -1 : list.IndexOf(choose);
            pick.Enabled = forced == null && list.Count > 0;
            apply.Enabled = choose != null;
            onlyEmpty.Enabled = choose != null;
            note.Text = first ? "" : forced != null
                ? (choose != null ? "Set by your organization." : "Your organization set the blueprint " + forced + ", but it was not found.")
                : list.Count == 0 ? "Make one in Settings, under Blueprints." : "";
        }

        // One sentence about what Apply did.
        public static string Summary(Blueprint b, ICollection<string> changed)
        {
            return changed.Count == 0 ? "The blueprint " + b.Name + " changed nothing here."
                : "Applied the blueprint " + b.Name + ": " + string.Join(", ", new List<string>(changed).ToArray()) + ".";
        }

        // Sets a box from the blueprint, like Blueprint.Apply does, and says what changed.
        public static void Set(TextBox box, string value, bool overwrite, string what, IList<string> changed)
        {
            if (string.IsNullOrEmpty(value) || box.Text == value || (!overwrite && box.Text.Trim().Length > 0)) return;
            box.Text = value;
            changed.Add(what);
        }

        // Keeps with the library app which blueprint it uses, off the window thread.
        public static void Remember(string libraryAppId, Blueprint b)
        {
            if (string.IsNullOrEmpty(libraryAppId) || b == null) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { BlueprintStore.Remember(new LibraryStore(LibraryStore.ResolveRoot()), libraryAppId, b.Id); }
                catch (Exception) { }
            });
        }
    }

    // Settings > Blueprints: the company templates.
    public sealed class BlueprintSettings : ISettingsSection
    {
        public string Id { get { return "blueprints"; } }
        public string Title { get { return "Blueprints"; } }
        public string Summary { get { return "A blueprint is a company template: the publisher, owner, Intune settings and folders that every new package should have."; } }
        public string Keywords { get { return "blueprint company template defaults publisher owner naming pattern assignments"; } }

        public Control Create(IAppHost host)
        {
            bool shot = host != null && host.IsShot;
            FieldGrid g = new FieldGrid();
            ListView view = new ListView();
            view.View = System.Windows.Forms.View.Details;
            view.FullRowSelect = true;
            view.HideSelection = false;
            view.MultiSelect = false;
            view.Height = Dpi.S(132);
            view.Columns.Add("Name", Dpi.S(230));
            view.Columns.Add("Name pattern", Dpi.S(240));
            view.Columns.Add("Owner", Dpi.S(180));
            view.Columns.Add("Default", Dpi.S(80));
            ListKit.Attach(view);
            view.Tag = "themed";
            view.Dock = DockStyle.Fill;
            g.Full(view);

            List<Blueprint> list = new List<Blueprint>();
            BlueprintStore store = BlueprintStore.Default();
            ComboBox standard = Ui.Combo();
            bool filling = false;
            Button add = null, edit = null, duplicate = null, delete = null, import = null, export = null;

            Func<Blueprint> selected = delegate
            {
                return view.SelectedItems.Count == 0 ? null : view.SelectedItems[0].Tag as Blueprint;
            };
            Action buttons = delegate
            {
                bool one = selected() != null;
                edit.Enabled = duplicate.Enabled = delete.Enabled = export.Enabled = one;
            };
            Action<string> show = delegate (string select)
            {
                filling = true;
                List<string> problems = new List<string>();
                list = shot ? BlueprintUi.Demo() : store.List(problems);
                foreach (string p in problems) if (host != null) host.Log("Blueprints: " + p);
                Blueprint active = shot ? list[0] : BlueprintStore.Active(list);
                view.Items.Clear();
                standard.Items.Clear();
                standard.Items.Add("None");
                foreach (Blueprint b in list)
                {
                    ListViewItem it = new ListViewItem(new string[] { b.Name, b.NamePattern ?? "", b.Owner ?? "", b == active ? "Yes" : "" });
                    it.Tag = b;
                    view.Items.Add(it);
                    standard.Items.Add(b.Name);
                    if (string.Equals(b.Id, select, StringComparison.OrdinalIgnoreCase)) it.Selected = true;
                }
                standard.SelectedIndex = active == null ? 0 : list.IndexOf(active) + 1;
                standard.Enabled = BlueprintStore.ForcedName == null;
                filling = false;
                buttons();
            };
            Action<Action> attempt = delegate (Action work)
            {
                try { work(); }
                catch (Exception ex)
                {
                    if (host != null) host.Log("Blueprints: " + ex.Message);
                    Ui.Notify(view.FindForm(), ex.Message, "Blueprints");
                }
            };
            Action<Blueprint> editor = delegate (Blueprint b)
            {
                using (BlueprintEditForm f = new BlueprintEditForm(b, delegate (Blueprint made) { store.Save(made); }))
                {
                    if (f.ShowDialog(view.FindForm()) == DialogResult.OK) show(b.Id);
                }
            };

            add = Ui.Primary("New...", delegate { Blueprint b = new Blueprint(); b.NamePattern = "{Name}"; editor(b); });
            edit = Ui.Button("Edit...", delegate { if (selected() != null) editor(selected()); });
            duplicate = Ui.Button("Duplicate", delegate
            {
                Blueprint b = selected();
                if (b == null) return;
                attempt(delegate { Blueprint copy = store.Duplicate(b); store.Save(copy); show(copy.Id); });
            });
            delete = Ui.Button("Delete", delegate
            {
                Blueprint b = selected();
                if (b == null) return;
                if (MessageBox.Show(view.FindForm(), "Delete the blueprint " + b.Name + "?", "Blueprints", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
                attempt(delegate { store.Delete(b.Id); show(null); });
            });
            import = Ui.Button("Import...", delegate
            {
                using (OpenFileDialog d = new OpenFileDialog())
                {
                    d.Filter = "PackVice blueprint|*.pvblueprint|All files|*.*";
                    if (d.ShowDialog(view.FindForm()) != DialogResult.OK) return;
                    attempt(delegate { Blueprint b = store.Import(d.FileName); show(b.Id); });
                }
            });
            export = Ui.Button("Export...", delegate
            {
                Blueprint b = selected();
                if (b == null) return;
                using (SaveFileDialog d = new SaveFileDialog())
                {
                    d.Filter = "PackVice blueprint|*.pvblueprint";
                    d.FileName = LibraryStore.Slug(b.Name) + BlueprintStore.Extension;
                    if (d.ShowDialog(view.FindForm()) != DialogResult.OK) return;
                    attempt(delegate { BlueprintStore.Export(b, d.FileName); if (host != null) host.Note("Exported " + b.Name + "."); });
                }
            });
            g.Full(Ui.Row(add, edit, duplicate, delete, import, export));

            standard.Width = Dpi.S(260);
            g.Add("Default blueprint", Ui.Row(standard));
            if (BlueprintStore.ForcedName != null) g.Note("The blueprint " + BlueprintStore.ForcedName + " is set by your organization.");
            TextBox folder = new TextBox();
            folder.ReadOnly = true;
            folder.Text = shot ? @"\\files\packages\PackVice Library\Blueprints" : store.Folder;
            g.Add("Kept in", folder);
            g.Note(Policy.Text(PolicyNames.BlueprintFolder) != null ? "This folder is set by your organization."
                : "Move the library to a shared folder, and your team shares the blueprints too.");

            view.SelectedIndexChanged += delegate { buttons(); };
            view.DoubleClick += delegate { if (selected() != null) editor(selected()); };
            standard.SelectedIndexChanged += delegate
            {
                if (filling) return;
                int i = standard.SelectedIndex - 1;
                Settings.Set(PrefKeys.ActiveBlueprint, i >= 0 && i < list.Count ? list[i].Id : null);
                show(selected() == null ? null : selected().Id);
            };
            show(null);
            return g;
        }
    }

    // New or edit: every field of one blueprint.
    public sealed class BlueprintEditForm : Form
    {
        const string Keep = "Leave as it is";
        static readonly string[] Architectures = { "x64", "x86", "x64,x86", "arm64", "x64,arm64" };

        readonly Blueprint blueprint;
        readonly Action<Blueprint> save;
        readonly FieldGrid g = new FieldGrid();
        TextBox name, pattern, publisher, owner, developer, infoUrl, privacyUrl, notes, output, thumbprint;
        TextBox manufacturer, vendor, author, logo, minutes, codes, pilotName, pilotId, pilotDays;
        ComboBox context, restart, arch, windows, detection, notifications;
        ListBox requirements, assignments;
        readonly List<AppRule> rules = new List<AppRule>();
        readonly List<AppAssignment> assigned = new List<AppAssignment>();
        readonly List<string> releases = new List<string>();

        public BlueprintEditForm(Blueprint b, Action<Blueprint> save)
        {
            blueprint = b;
            this.save = save;
            Theme t = Dlg.Cur;
            Text = string.IsNullOrEmpty(b.Name) ? "New blueprint" : "Edit " + b.Name;
            Font = Fonts.Ui;
            Icon appIcon = Program.AppIcon();
            if (appIcon != null) Icon = appIcon;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            MinimizeBox = false;
            MaximizeBox = false;
            Size = new Size(Dpi.S(760), Dpi.S(720));
            MinimumSize = new Size(Dpi.S(620), Dpi.S(440));
            DialogFit.Keep(this);
            BackColor = t.Bg;
            ForeColor = t.Text;
            Build();

            Panel scroll = new Panel();
            scroll.Dock = DockStyle.Fill;
            scroll.AutoScroll = true;
            scroll.Padding = new Padding(Dpi.S(16), Dpi.S(12), Dpi.S(16), Dpi.S(12));
            scroll.Controls.Add(g);
            Button ok = Ui.Primary("Save", delegate { TrySave(); });
            Button cancel = Ui.Button("Cancel", null);
            cancel.DialogResult = DialogResult.Cancel;
            FlowLayoutPanel footer = Ui.Row(ok, cancel);
            footer.Dock = DockStyle.Bottom;
            footer.Padding = new Padding(Dpi.S(16), Dpi.S(8), Dpi.S(16), Dpi.S(8));
            Controls.Add(scroll);
            Controls.Add(footer);
            CancelButton = cancel;
            UiStyle.Apply(this, t);
            HandleCreated += delegate { NativeMethods.StyleWindow(Handle, t); NativeMethods.ScrollTheme(scroll, t.IsDark); };
        }

        static ComboBox Choice(string value, string[] values, string[] labels)
        {
            List<string> items = new List<string>();
            items.Add(Keep);
            items.AddRange(labels);
            ComboBox c = Ui.Combo(items.ToArray());
            c.SelectedIndex = Array.IndexOf(values, value) + 1;
            return c;
        }

        static TextBox Lines(string value, int height)
        {
            TextBox t = Ui.Text((value ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n"));
            t.Multiline = true;
            t.AcceptsReturn = true;
            t.ScrollBars = ScrollBars.Vertical;
            t.Height = Dpi.S(height);
            return t;
        }

        void Build()
        {
            Blueprint b = blueprint;
            g.Note("Leave a field empty, or at \"" + Keep + "\", and the blueprint does not touch it.");
            name = g.Add("Blueprint name", Ui.Text(b.Name));
            pattern = g.Add("App name pattern", Ui.Text(b.NamePattern));
            g.Note("{Publisher}, {Name} and {Version} are replaced with the values of the app.");
            publisher = g.Add("Publisher", Ui.Text(b.Publisher));
            g.Note("Fill this only if your company should replace the maker of the app as publisher.");
            owner = g.Add("Owner", Ui.Text(b.Owner));
            developer = g.Add("Developer", Ui.Text(b.Developer));
            infoUrl = g.Add("Information URL", Ui.Text(b.InformationUrl));
            privacyUrl = g.Add("Privacy URL", Ui.Text(b.PrivacyUrl));
            notes = g.Add("Notes", Lines(b.Notes, 54));
            output = g.Add("Output folder", Ui.Text(b.OutputFolder));
            g.Note("Like C:\\Packages\\{Publisher}\\{Name}\\{Version}.");
            thumbprint = g.Add("Certificate thumbprint", Ui.Text(b.CertThumbprint));
            g.Note("The Sign page starts with this certificate. Only the thumbprint is saved, never a key or a password.");

            g.Heading("MSI and PSADT");
            manufacturer = g.Add("MSI manufacturer", Ui.Text(b.MsiManufacturer));
            vendor = g.Add("PSADT app vendor", Ui.Text(b.PsadtVendor));
            author = g.Add("PSADT script author", Ui.Text(b.PsadtAuthor));
            logo = Ui.Text(b.PsadtLogo);
            g.Add("PSADT logo", logo, Ui.BrowseFile(logo, "Pictures (*.png)|*.png|All files|*.*", false));

            g.Heading("Intune");
            context = g.Add("Install behavior", Choice(b.Context.HasValue ? b.Context.Value.ToString() : null, new string[] { "System", "User" }, new string[] { "System", "User" }));
            restart = g.Add("Restart behavior", Choice(b.Restart.HasValue ? b.Restart.Value.ToString() : null,
                new string[] { "BasedOnReturnCode", "Allow", "Suppress", "Force" },
                new string[] { "Based on the return codes", "The app may restart the PC", "Do nothing", "Intune restarts the PC" }));
            minutes = g.Add("Maximum run minutes", Ui.Text(b.MaxRunMinutes > 0 ? b.MaxRunMinutes.ToString(CultureInfo.InvariantCulture) : ""));
            arch = g.Add("Architectures", Choice(b.Architectures, Architectures, Architectures));
            releases.AddRange(IntuneAppJson.WindowsReleases);
            string release = string.IsNullOrEmpty(b.MinimumWindows) ? null : IntuneAppJson.WindowsRelease(b.MinimumWindows);
            if (release != null && !releases.Contains(release)) releases.Add(release);
            List<string> labels = new List<string>();
            foreach (string r in releases) labels.Add(IntuneAppJson.ReleaseLabel(r));
            windows = g.Add("Minimum Windows", Choice(release, releases.ToArray(), labels.ToArray()));
            detection = g.Add("Detection", Ui.Combo("Keep what PackVice suggests", "MSI product code, for MSI packages"));
            detection.SelectedIndex = b.Detection == Blueprint.DetectionMsi ? 1 : 0;
            StringBuilder sb = new StringBuilder();
            foreach (ReturnCode c in b.ReturnCodes) sb.Append(c.Code.ToString(CultureInfo.InvariantCulture)).Append(" = ").Append(c.Kind).Append("\r\n");
            codes = g.Add("Return codes", Lines(sb.ToString(), 90));
            g.Note("One per line, like 3010 = SoftReboot. The kinds are Success, SoftReboot, HardReboot, Retry and Failed. Empty keeps the codes of the package.");

            foreach (AppRule r in b.Requirements) rules.Add(r.Clone());
            requirements = g.Add("Requirement rules", List(), Ui.Row(Ui.Button("Add...", delegate { AddRule(); }),
                Ui.Button("Edit...", delegate { EditRule(); }), Ui.Button("Remove", delegate { Remove(rules, requirements); })));
            foreach (AppAssignment a in b.Assignments) assigned.Add(a.Clone());
            assignments = g.Add("Assignments", List(), Ui.Row(Ui.Button("Add...", delegate { AddAssignment(); }),
                Ui.Button("Edit...", delegate { EditAssignment(); }), Ui.Button("Remove", delegate { Remove(assigned, assignments); })));
            notifications = g.Add("Notifications", Choice(b.Notifications, Labels.NotificationValues, Labels.Notifications));

            g.Heading("Update watch");
            pilotName = g.Add("Pilot group name", Ui.Text(b.PilotGroupName));
            pilotId = g.Add("Pilot group ID", Ui.Text(b.PilotGroupId));
            pilotDays = g.Add("Pilot days", Ui.Text(b.PilotDays > 0 ? b.PilotDays.ToString(CultureInfo.InvariantCulture) : ""));
            ShowLists();
        }

        static ListBox List()
        {
            ListBox l = new ListBox();
            l.Height = Dpi.S(78);
            l.IntegralHeight = false;
            l.HorizontalScrollbar = true;
            return l;
        }

        void ShowLists()
        {
            requirements.Items.Clear();
            foreach (AppRule r in rules) requirements.Items.Add(Labels.Rule(r));
            assignments.Items.Clear();
            foreach (AppAssignment a in assigned) assignments.Items.Add(Labels.Assignment(a) + ", " + Labels.Intents[(int)a.Intent]);
        }

        void Remove<T>(List<T> items, ListBox box)
        {
            if (box.SelectedIndex < 0) return;
            items.RemoveAt(box.SelectedIndex);
            ShowLists();
        }

        void AddRule()
        {
            int kind = Dlg.Choose(this, "Requirement rule", "What does the rule look at?", "A file or folder", "The registry", "A script", "Cancel");
            if (kind < 0 || kind > 2) return;
            AppRule r = new AppRule();
            r.Kind = kind == 0 ? RuleKind.File : kind == 1 ? RuleKind.Registry : RuleKind.Script;
            if (r.Kind == RuleKind.File) r.Path = "C:\\Program Files\\";
            if (r.Kind == RuleKind.Registry) r.KeyPath = "HKEY_LOCAL_MACHINE\\SOFTWARE\\";
            AppRule n = RuleEditorForm.Edit(this, r, true);
            if (n == null) return;
            rules.Add(n);
            ShowLists();
        }

        void EditRule()
        {
            int i = requirements.SelectedIndex;
            if (i < 0) return;
            AppRule n = RuleEditorForm.Edit(this, rules[i], true);
            if (n == null) return;
            rules[i] = n;
            ShowLists();
        }

        Func<string, List<GroupInfo>> Finder()
        {
            if (!Settings.GetBool(PrefKeys.LookUpGroups, false) || !SignInState.SignedIn) return null;
            Account acc = Account.Current;
            return delegate (string text) { return new IntuneApps(new GraphClient(acc)).FindGroups(text, CancellationToken.None); };
        }

        void AddAssignment()
        {
            AppAssignment a = AssignmentForm.Edit(this, null, Finder());
            if (a == null) return;
            assigned.Add(a);
            ShowLists();
        }

        void EditAssignment()
        {
            int i = assignments.SelectedIndex;
            if (i < 0) return;
            AppAssignment a = AssignmentForm.Edit(this, assigned[i], Finder());
            if (a == null) return;
            assigned[i] = a;
            ShowLists();
        }

        static string Value(TextBox t)
        {
            string s = t.Text.Trim();
            return s.Length == 0 ? null : s;
        }

        static int Number(TextBox t, int max, string what)
        {
            string s = t.Text.Trim();
            if (s.Length == 0) return 0;
            int n;
            if (!int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n < 1 || n > max)
                throw new FormatException(what + " is a number from 1 to " + max.ToString(CultureInfo.InvariantCulture) + ".");
            return n;
        }

        static List<ReturnCode> Codes(string text)
        {
            List<ReturnCode> list = new List<ReturnCode>();
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                string[] parts = line.Split('=');
                int code;
                ReturnCodeKind kind;
                if (parts.Length != 2 || !int.TryParse(parts[0].Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out code)
                    || !Enum.TryParse<ReturnCodeKind>(parts[1].Trim().Replace(" ", ""), true, out kind) || !Enum.IsDefined(typeof(ReturnCodeKind), kind))
                    throw new FormatException("This return code line is not understood: " + line);
                list.Add(new ReturnCode(code, kind));
            }
            return list;
        }

        void TrySave()
        {
            Blueprint b = blueprint;
            try
            {
                int run = Number(minutes, 1440, "Maximum run minutes"), days = Number(pilotDays, 90, "Pilot days");
                List<ReturnCode> returns = Codes(codes.Text);
                // Saved in a copy first, so that a refused name leaves the blueprint as it was.
                Blueprint n = BlueprintJson.Read(BlueprintJson.Write(Named(b)));
                n.Name = name.Text.Trim();
                n.NamePattern = Value(pattern);
                n.Publisher = Value(publisher);
                n.Owner = Value(owner);
                n.Developer = Value(developer);
                n.InformationUrl = Value(infoUrl);
                n.PrivacyUrl = Value(privacyUrl);
                n.Notes = Value(notes);
                n.OutputFolder = Value(output);
                n.CertThumbprint = Value(thumbprint);
                if (n.CertThumbprint != null) n.CertThumbprint = n.CertThumbprint.Replace(" ", "").ToUpperInvariant();
                n.MsiManufacturer = Value(manufacturer);
                n.PsadtVendor = Value(vendor);
                n.PsadtAuthor = Value(author);
                n.PsadtLogo = Value(logo);
                n.Context = context.SelectedIndex <= 0 ? (InstallContext?)null : (InstallContext)(context.SelectedIndex - 1);
                n.Restart = restart.SelectedIndex <= 0 ? (RestartBehavior?)null : (RestartBehavior)(restart.SelectedIndex - 1);
                n.MaxRunMinutes = run;
                n.Architectures = arch.SelectedIndex <= 0 ? null : Architectures[arch.SelectedIndex - 1];
                n.MinimumWindows = windows.SelectedIndex <= 0 ? null : IntuneAppJson.MinimumFromRelease(releases[windows.SelectedIndex - 1]);
                n.Detection = detection.SelectedIndex == 1 ? Blueprint.DetectionMsi : null;
                n.ReturnCodes = returns;
                n.Requirements = new List<AppRule>(rules);
                n.Assignments = new List<AppAssignment>(assigned);
                n.Notifications = notifications.SelectedIndex <= 0 ? null : Labels.NotificationValues[notifications.SelectedIndex - 1];
                n.PilotGroupName = Value(pilotName);
                n.PilotGroupId = Value(pilotId);
                n.PilotDays = days;
                if (n.Name.Length == 0) throw new FormatException("The blueprint needs a name.");
                save(n);
                b.Id = n.Id;
                DialogResult = DialogResult.OK;
            }
            catch (Exception ex) { Ui.Notify(this, ex.Message, "Blueprint"); }
        }

        // A new blueprint has no name yet, and the copy needs one.
        static Blueprint Named(Blueprint b)
        {
            if (!string.IsNullOrWhiteSpace(b.Name)) return b;
            b.Name = "New";
            return b;
        }
    }

    // "Save documentation" on a Sandbox report and after a publish.
    static class DocumentationUi
    {
        // An app of the library gets the files in its docs folder; else the person chooses where. done gets the files.
        public static void Save(Control ui, AppPackage package, SandboxReport report, SandboxVerdict verdict, Action<List<string>> done, Action<Exception> fail)
        {
            if (package == null) return;
            AppPackage p = package.Clone();
            Dlg.Work<DocInput>(ui, delegate
            {
                LibraryStore store = new LibraryStore(LibraryStore.ResolveRoot());
                LibraryApp app = null;
                try { if (!string.IsNullOrEmpty(p.LibraryAppId)) app = store.Load(p.LibraryAppId); }
                catch (LibraryException) { }
                DocInput i = new DocInput();
                i.Package = p;
                i.App = app;
                i.Version = app == null ? null : app.Find(p.Version ?? "");
                i.Blueprint = PackageDoc.BlueprintOf(p, app, BlueprintStore.Default().List(null));
                i.Tests = PackageDoc.DefaultStore();
                i.Verify = PackageDoc.DefaultVerify();
                i.Report = report;
                i.Verdict = verdict;
                return i;
            }, delegate (DocInput i)
            {
                string folder, name;
                if (i.App != null)
                {
                    folder = PackageDoc.FolderFor(new LibraryStore(LibraryStore.ResolveRoot()), i.App);
                    name = PackageDoc.SafeName(p.Version);
                }
                else
                {
                    using (SaveFileDialog d = new SaveFileDialog())
                    {
                        d.Filter = "Web page (*.html)|*.html";
                        d.FileName = PackageDoc.SafeName(((p.Name ?? "package") + " " + p.Version).Trim()) + ".html";
                        if (d.ShowDialog(ui.FindForm()) != DialogResult.OK) return;
                        folder = Path.GetDirectoryName(d.FileName);
                        name = Path.GetFileNameWithoutExtension(d.FileName);
                    }
                }
                Dlg.Work<List<string>>(ui, delegate { return PackageDoc.Write(PackageDoc.Build(i), folder, name, true, true); },
                    delegate (List<string> files)
                    {
                        Usage.Count(UsageCounters.DocSave);
                        done(files);
                        Open(files[0]);
                    }, fail);
            }, fail);
        }

        public static void Open(string file)
        {
            try { Process.Start(file); }
            catch (Exception) { }
        }
    }
}
