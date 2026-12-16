namespace PackVice
{
    using System;
    using System.Collections;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.Text;
    using System.Windows.Forms;

    // Lists the programs of the Uninstall key, on this PC or another one, and turns one into a detection rule and a silent
    // uninstall command.
    public class InstalledAppsPage : ToolPage
    {
        const string ThisPc = "This PC";

        CardStack cards;
        readonly ComboBox computer = new ComboBox();
        readonly Button refresh;
        readonly Button connectAs;
        readonly TextBox search = Ui.Text("");
        readonly CheckBox showSystem = Ui.Check("Show system components", false);
        readonly CheckBox showUpdates = Ui.Check("Show updates", false);
        readonly CheckBox allUsers = Ui.Check("Include the profiles of other users", false);
        readonly ListView list = new ListView();
        readonly Label status = new Label();
        readonly Label problemsLabel = new Label();

        readonly TextBox dName = LocalUi.ReadOnlyBox();
        readonly TextBox dVersion = LocalUi.ReadOnlyBox();
        readonly TextBox dPublisher = LocalUi.ReadOnlyBox();
        readonly TextBox dScope = LocalUi.ReadOnlyBox();
        readonly TextBox dCode = LocalUi.ReadOnlyBox();
        readonly TextBox dLocation = LocalUi.ReadOnlyBox();
        readonly TextBox dKey = LocalUi.ReadOnlyBox();
        readonly TextBox dUninstall = LocalUi.ReadOnlyBox();
        readonly TextBox dRule = LocalUi.ReadOnlyBox();
        readonly TextBox dSilent = LocalUi.ReadOnlyBox();
        readonly Label dRuleNote = LocalUi.Muted("");
        readonly Label dSilentNote = LocalUi.Muted("");
        readonly List<Button> handoffs = new List<Button>();

        List<InstalledApp> all = new List<InstalledApp>();
        List<string> problems = new List<string>();
        string readFrom = ThisPc;
        string credComputer, credUser, credPassword;
        int sortColumn;
        bool sortDescending;
        bool firstShown;
        InstalledApp current;

        public override string Id { get { return PageIds.InstalledApps; } }
        public override string Title { get { return "Installed apps"; } }
        public override string Hint { get { return "List the programs installed on this PC or another PC, and make a detection rule and a silent uninstall command from one."; } }

        protected override void OnThemeChanged(Theme t)
        {
            if (cards != null) cards.Recolor(t.Card);
        }

        public InstalledAppsPage()
        {
            refresh = Ui.Primary("Refresh", delegate { Reload(); });
            connectAs = Ui.Button("Connect as...", delegate { ConnectAs(); });

            CardStack stack = new CardStack();
            FieldGrid g = stack.Section("Computer");
            computer.DropDownStyle = ComboBoxStyle.DropDown;
            computer.Items.Add(ThisPc);
            foreach (string c in Settings.GetList(PrefKeys.RemoteComputers)) if (c.Length > 0 && !computer.Items.Contains(c)) computer.Items.Add(c);
            computer.Text = ThisPc;
            g.Add("Read", computer, Ui.Row(connectAs, refresh));
            g.Note("Type a computer name to read another PC. PackVice uses WMI first and Remote Registry when WMI is refused. You need to be an administrator on that PC.");
            g.Add(null, Ui.Row(showSystem, showUpdates, allUsers));

            g = stack.Section("Programs");
            search.Width = Dpi.S(260);
            Label find = new Label();
            find.Text = "Search";
            find.AutoSize = true;
            find.Margin = new Padding(0, 6, 4, 0);
            Button export = Ui.Button("Export CSV...", delegate { ExportCsv(); });
            status.AutoSize = true;
            status.Tag = "muted";
            status.Margin = new Padding(8, 6, 0, 0);
            g.Full(Ui.Row(find, search, export, status));

            list.View = System.Windows.Forms.View.Details;
            list.FullRowSelect = true;
            list.HideSelection = false;
            list.MultiSelect = false;
            list.GridLines = false;
            list.Height = Dpi.S(300);
            list.Dock = DockStyle.Fill;
            AddColumn("Name", 230);
            AddColumn("Version", 90);
            AddColumn("Publisher", 150);
            AddColumn("Scope", 62);
            AddColumn("32-bit", 52);
            AddColumn("Product code", 240);
            AddColumn("Install date", 84);
            AddColumn("Size", 70);
            list.ColumnClick += delegate (object s, ColumnClickEventArgs e)
            {
                if (sortColumn == e.Column) sortDescending = !sortDescending; else { sortColumn = e.Column; sortDescending = false; }
                Fill();
            };
            list.SelectedIndexChanged += delegate { ShowDetails(list.SelectedItems.Count > 0 ? list.SelectedItems[0].Tag as InstalledApp : null); };
            g.Full(list);
            problemsLabel.Tag = "warn";
            problemsLabel.AutoSize = true;
            problemsLabel.MaximumSize = new Size(Dpi.S(900), 0);
            problemsLabel.Visible = false;
            g.Full(problemsLabel);

            g = stack.Section("Selected program");
            g.Add("Name", dName, LocalUi.CopyButton(dName));
            g.Add("Version", dVersion);
            g.Add("Publisher", dPublisher);
            g.Add("Where", dScope);
            g.Add("Product code", dCode, LocalUi.CopyButton(dCode));
            g.Add("Install location", dLocation, LocalUi.CopyButton(dLocation));
            g.Add("Registry key", dKey, LocalUi.CopyButton(dKey));
            g.Add("Uninstall string", dUninstall, LocalUi.CopyButton(dUninstall));

            g = stack.Section("Detection rule");
            g.Add("Rule", dRule, Ui.Row(LocalUi.CopyButton(dRule), Ui.Button("Copy script", delegate { CopyScript(); })));
            g.Full(dRuleNote);
            g = stack.Section("Silent uninstall command");
            g.Add("Command", dSilent, LocalUi.CopyButton(dSilent));
            g.Full(dSilentNote);

            g = stack.Section("Next step");
            g.Full(Ui.Row(
                Handoff("Use in Publish to Intune", true, PageIds.Publish, HandoffActions.Prefill),
                Handoff("Save to library", false, PageIds.Library, HandoffActions.SaveToLibrary),
                Handoff("Test in Sandbox", false, PageIds.Sandbox, HandoffActions.Test),
                Handoff("PSADT package", false, PageIds.Psadt, HandoffActions.Prefill)));
            Body.Controls.Add(stack);
            cards = stack;
            ShowDetails(null);
            computer.TextChanged += delegate { ForgetCredentials(); };
            search.TextChanged += delegate { Fill(); };
            showSystem.CheckedChanged += delegate { Fill(); };
            showUpdates.CheckedChanged += delegate { Fill(); };
        }

        void AddColumn(string name, int width)
        {
            list.Columns.Add(name, Dpi.S(width));
        }

        Button Handoff(string text, bool primary, string page, string action)
        {
            Button b = primary ? Ui.Primary(text, null) : Ui.Button(text, null);
            b.Click += delegate
            {
                if (current == null) return;
                AppPackage p = InstalledAppRules.ToPackage(current);
                if (!Go(page, PackvicePack(action, p))) Log("That page is not available in this build.");
            };
            handoffs.Add(b);
            return b;
        }

        static PackVice.Handoff PackvicePack(string action, AppPackage p)
        {
            return PackVice.Handoff.ForPackage(action, p);
        }

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            if (!firstShown)
            {
                firstShown = true;
                if (Host == null || !Host.IsShot) Reload();
            }
        }

        // --- reading ---

        bool IsLocal
        {
            get
            {
                string t = computer.Text.Trim();
                return t.Length == 0 || t.Equals(ThisPc, StringComparison.OrdinalIgnoreCase);
            }
        }

        void ForgetCredentials()
        {
            if (credComputer != null && !string.Equals(credComputer, computer.Text.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                credComputer = credUser = credPassword = null;
            }
        }

        void ConnectAs()
        {
            if (IsLocal) { Log("Choose another computer first."); return; }
            string pc = computer.Text.Trim();
            string u = RemoteLogin.RememberedUser(pc);
            string p;
            bool save;
            try
            {
                if (!RemoteLogin.Prompt(FindForm(), pc, 0, ref u, out p, out save)) return;
            }
            catch (Exception ex) { Error(ex); return; }
            credComputer = pc;
            credUser = u;
            credPassword = p;
            Log("Reading " + pc + " as " + u + ".");
            Reload();
        }

        public void Reload()
        {
            string pc = IsLocal ? null : RemoteLogin.Host(computer.Text);
            bool users = allUsers.Checked;
            string user = pc != null && string.Equals(credComputer, pc, StringComparison.OrdinalIgnoreCase) ? credUser : null;
            string password = user != null ? credPassword : null;
            List<InstalledApp> result = null;
            List<string> found = new List<string>();
            NextBusyLabel = pc == null ? "Reading\u2026" : "Reading " + pc + "\u2026";
            Run(pc == null ? "Reading the installed apps" : "Reading the installed apps of " + pc, delegate ()
            {
                IRegReader reg = null;
                try
                {
                    if (pc == null) reg = new LocalRegReader();
                    else
                    {
                        string wmiProblem = null;
                        try { reg = new WmiRegReader(pc, user, password); }
                        catch (Exception ex) { wmiProblem = RegReadErrors.Explain(ex, pc, true); }
                        if (reg == null)
                        {
                            SafeLog(wmiProblem + " Trying Remote Registry.");
                            try { reg = new RemoteRegistryReader(pc, user, password); }
                            catch (Exception ex2) { throw new InvalidOperationException(wmiProblem + " Remote Registry did not work either: " + RegReadErrors.Explain(ex2, pc, false)); }
                        }
                    }
                    result = InstalledAppsReader.Read(reg, users, found);
                }
                finally { if (reg != null) reg.Dispose(); }
            }, delegate ()
            {
                all = result ?? new List<InstalledApp>();
                problems = found;
                readFrom = pc ?? ThisPc;
                Usage.Count(pc == null ? UsageCounters.InstalledLocal : UsageCounters.InstalledRemote);
                if (pc != null) Remember(pc);
                Log("Read " + all.Count + " programs from " + readFrom + ".");
                Fill();
                if (found.Count > 0) ShowResult(ResultKind.Info, "Read " + all.Count + " programs from " + readFrom + ", with a note.", found[0]);
                else ShowDone("Read " + all.Count + " programs from " + readFrom + ".", "Select a program in the list to see its detection rule and its silent uninstall command.");
            });
        }

        void Remember(string pc)
        {
            List<string> l = new List<string>();
            l.Add(pc);
            foreach (string c in Settings.GetList(PrefKeys.RemoteComputers))
                if (!string.Equals(c, pc, StringComparison.OrdinalIgnoreCase) && l.Count < 20) l.Add(c);
            Settings.SetList(PrefKeys.RemoteComputers, l);
            if (!computer.Items.Contains(pc)) computer.Items.Add(pc);
        }

        // --- list ---

        List<InstalledApp> VisibleApps()
        {
            string q = search.Text.Trim();
            List<InstalledApp> v = new List<InstalledApp>();
            foreach (InstalledApp a in all)
            {
                if (a.SystemComponent && !showSystem.Checked) continue;
                if (a.IsUpdate && !showUpdates.Checked) continue;
                if (q.Length > 0 && !Matches(a, q)) continue;
                v.Add(a);
            }
            return v;
        }

        public static bool Matches(InstalledApp a, string q)
        {
            foreach (string part in q.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!Has(a.Name, part) && !Has(a.Publisher, part) && !Has(a.Version, part) && !Has(a.ProductCode, part) && !Has(a.KeyName, part)) return false;
            }
            return true;
        }

        static bool Has(string text, string part)
        {
            return text != null && text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static string SizeText(long kb)
        {
            if (kb <= 0) return "";
            if (kb < 1024) return kb.ToString(CultureInfo.InvariantCulture) + " KB";
            return (kb / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
        }

        sealed class Order : IComparer
        {
            readonly int col;
            readonly bool desc;
            public Order(int col, bool desc) { this.col = col; this.desc = desc; }

            public int Compare(object x, object y)
            {
                ListViewItem a = (ListViewItem)x, b = (ListViewItem)y;
                int c;
                if (col == 7)
                {
                    c = ((InstalledApp)a.Tag).EstimatedSizeKB.CompareTo(((InstalledApp)b.Tag).EstimatedSizeKB);
                }
                else
                {
                    string sa = col < a.SubItems.Count ? a.SubItems[col].Text : "";
                    string sb = col < b.SubItems.Count ? b.SubItems[col].Text : "";
                    c = string.Compare(sa, sb, StringComparison.OrdinalIgnoreCase);
                }
                return desc ? -c : c;
            }
        }

        void Fill()
        {
            List<InstalledApp> v = VisibleApps();
            InstalledApp keep = current;
            list.BeginUpdate();
            list.Items.Clear();
            ListViewItem select = null;
            foreach (InstalledApp a in v)
            {
                ListViewItem it = new ListViewItem(a.Name);
                it.SubItems.Add(a.Version ?? "");
                it.SubItems.Add(a.Publisher ?? "");
                it.SubItems.Add(a.ScopeText);
                it.SubItems.Add(a.View32 ? "yes" : "");
                it.SubItems.Add(a.ProductCode ?? "");
                it.SubItems.Add(a.InstallDate ?? "");
                it.SubItems.Add(SizeText(a.EstimatedSizeKB));
                it.Tag = a;
                list.Items.Add(it);
                if (keep != null && a.KeyPath == keep.KeyPath && a.View32 == keep.View32) select = it;
            }
            list.ListViewItemSorter = new Order(sortColumn, sortDescending);
            list.Sort();
            list.EndUpdate();
            if (select != null) select.Selected = true; else ShowDetails(null);
            status.Text = v.Count + " of " + all.Count + " from " + readFrom;
            problemsLabel.Visible = problems.Count > 0;
            problemsLabel.Text = string.Join("\r\n", problems.ToArray());
        }

        // --- details ---

        void ShowDetails(InstalledApp a)
        {
            current = a;
            foreach (Button b in handoffs) b.Enabled = a != null;
            if (a == null)
            {
                foreach (TextBox t in new TextBox[] { dName, dVersion, dPublisher, dScope, dCode, dLocation, dKey, dUninstall, dRule, dSilent }) t.Text = "";
                dRuleNote.Text = "Select a program to see its rule and uninstall command.";
                dSilentNote.Text = "";
                return;
            }
            dName.Text = a.Name;
            dVersion.Text = a.Version ?? "";
            dPublisher.Text = a.Publisher ?? "";
            string where = a.ScopeText + (a.View32 ? ", 32-bit view" : "") + (a.UserSid != null ? ", " + a.UserSid : "");
            if (a.IsUpdate) where += ", update";
            if (a.SystemComponent) where += ", system component";
            dScope.Text = where;
            dCode.Text = a.ProductCode ?? "";
            dLocation.Text = a.InstallLocation ?? "";
            dKey.Text = a.KeyPath ?? "";
            dUninstall.Text = a.UninstallString ?? "";
            string rnote;
            AppRule rule = InstalledAppRules.Detection(a, out rnote);
            dRule.Text = RuleText(rule);
            dRuleNote.Text = rnote ?? "";
            string unote;
            string cmd = UninstallGuess.For(a, out unote);
            dSilent.Text = cmd ?? "";
            dSilentNote.Text = unote ?? "";
        }

        public static string RuleText(AppRule r)
        {
            if (r == null) return "";
            if (r.Kind == RuleKind.MsiProductCode) return "MSI product code " + r.ProductCode + " is installed";
            if (r.Kind == RuleKind.Registry)
            {
                StringBuilder sb = new StringBuilder("Registry: ");
                sb.Append(r.KeyPath);
                if (r.RegistryCheck == RegistryCheck.Exists) sb.Append(" exists");
                else sb.Append(", value ").Append(r.ValueName).Append(' ').Append(OpText(r.Op)).Append(' ').Append(r.Value);
                if (r.Check32On64) sb.Append(" (32-bit view)");
                return sb.ToString();
            }
            return r.Kind.ToString();
        }

        static string OpText(CompareOp op)
        {
            switch (op)
            {
                case CompareOp.Equal: return "=";
                case CompareOp.NotEqual: return "<>";
                case CompareOp.GreaterThan: return ">";
                case CompareOp.GreaterThanOrEqual: return ">=";
                case CompareOp.LessThan: return "<";
                case CompareOp.LessThanOrEqual: return "<=";
            }
            return "=";
        }

        void CopyScript()
        {
            if (current == null) return;
            string note;
            AppRule rule = InstalledAppRules.Detection(current, out note);
            if (Services.DetectionScript == null) { Log("The detection script is not available in this build."); return; }
            Menus.Copy(Services.DetectionScript(new AppRule[] { rule }));
            if (Host != null) Host.Note("The detection script is copied.");
        }

        // --- export ---

        void ExportCsv()
        {
            List<InstalledApp> v = VisibleApps();
            if (v.Count == 0) { Log("There is nothing to export."); return; }
            string path;
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "CSV files (*.csv)|*.csv";
                d.FileName = "installed-apps-" + (readFrom == ThisPc ? Environment.MachineName : readFrom) + ".csv";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                path = d.FileName;
            }
            string sep = CultureInfo.CurrentCulture.TextInfo.ListSeparator;
            Run("Exporting " + v.Count + " programs", delegate () { InstalledAppsReader.ExportCsv(path, v, sep); }, delegate
            {
                Usage.Count(UsageCounters.InstalledExport);
                Log("Exported " + v.Count + " programs to " + path);
                if (Host != null) Host.AddRecent(path, Id);
                ShowDone("Exported " + v.Count + " programs to " + System.IO.Path.GetFileName(path) + ".", "", new ResultAction("Open", Glyph.Open, delegate { ResultActions.Launch(path); }), OpenFolderAction(path, "Show the file"));
            });
        }

        // --- commands and screenshots ---

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Refresh the installed apps", "Read the list again", delegate { Reload(); }));
            l.Add(new PageCommand("Export installed apps to CSV", "Save the list that is shown", delegate { ExportCsv(); }));
            l.Add(new PageCommand("Connect as another account", "Read another PC with an administrator account", delegate { ConnectAs(); }));
            PageCommand copyRule = new PageCommand("Copy the detection rule", "Of the selected program", delegate { if (dRule.Text.Length > 0) Menus.Copy(dRule.Text); });
            copyRule.Enabled = current != null;
            l.Add(copyRule);
            PageCommand copyCmd = new PageCommand("Copy the silent uninstall command", "Of the selected program", delegate { if (dSilent.Text.Length > 0) Menus.Copy(dSilent.Text); });
            copyCmd.Enabled = current != null;
            l.Add(copyCmd);
            PageCommand pub = new PageCommand("Use in Publish to Intune", "Hand the selected program over", delegate { if (current != null) Go(PageIds.Publish, PackvicePack(HandoffActions.Prefill, InstalledAppRules.ToPackage(current))); });
            pub.Enabled = current != null;
            l.Add(pub);
            return l;
        }

        public override void Shot(ShotRequest r)
        {
            all = DemoApps();
            problems = new List<string>();
            readFrom = "PC-DEMO-01";
            computer.Text = readFrom;
            Fill();
            foreach (ListViewItem it in list.Items) if (((InstalledApp)it.Tag).Name == "Example Notes") it.Selected = true;
            if (r != null && r.Select == "busy") ShotBusy(refresh, "Reading the installed apps of PC-DEMO-01", -1);
            else if (r != null && r.Select == "done") ShowDone("Read " + all.Count + " programs from PC-DEMO-01.", "Select a program in the list to see its detection rule and its silent uninstall command.");
        }

        static List<InstalledApp> DemoApps()
        {
            List<InstalledApp> l = new List<InstalledApp>();
            string u = RegPaths.Uninstall;
            l.Add(Demo("Example Notes", "4.2.0", "Example Software", "{6F1C2A40-5B7D-4E19-9A3C-0D8E1F2B3C4D}", true, false, 48213, "2026-12-01", "MsiExec.exe /X{6F1C2A40-5B7D-4E19-9A3C-0D8E1F2B3C4D}", u));
            l.Add(Demo("Sample Sync", "1.0.3", "Example Software", null, false, true, 20480, "2026-11-20", "\"C:\\Program Files (x86)\\Sample Sync\\unins000.exe\"", u));
            l.Add(Demo("Demo Viewer", "2.0.1", "Demo Works", null, false, false, 90112, "2026-10-02", "\"C:\\Program Files\\Demo Viewer\\uninst.exe\"", u));
            l.Add(Demo("Example Runtime", "9.1", "Example Software", "{0A1B2C3D-4E5F-4061-8A7B-9C0D1E2F3A4B}", true, false, 3100, "2026-09-14", "MsiExec.exe /X{0A1B2C3D-4E5F-4061-8A7B-9C0D1E2F3A4B}", u));
            return l;
        }

        static InstalledApp Demo(string name, string ver, string pub, string code, bool msi, bool v32, long kb, string date, string uninstall, string root)
        {
            InstalledApp a = new InstalledApp();
            a.Name = name;
            a.Version = ver;
            a.Publisher = pub;
            a.IsMsi = msi;
            a.ProductCode = code;
            a.View32 = v32;
            a.EstimatedSizeKB = kb;
            a.InstallDate = date;
            a.UninstallString = uninstall;
            a.KeyName = code ?? name.Replace(" ", "");
            a.KeyPath = "HKEY_LOCAL_MACHINE\\" + root + "\\" + a.KeyName;
            a.InstallLocation = "C:\\Program Files\\" + name;
            a.Computer = "PC-DEMO-01";
            return a;
        }
    }
}
