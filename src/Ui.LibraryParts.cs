namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.IO;
    using System.Text;
    using System.Windows.Forms;

    // The window around a dialog of the library: themed, fixed size, grows with its content.
    public abstract class LibraryDialog : Form
    {
        protected LibraryDialog(string title)
        {
            Text = title;
            Font = Fonts.Ui;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            Padding = new Padding(Dpi.S(14));
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
        }

        protected void Finish(Control content)
        {
            Controls.Add(content);
            Theme t = UiStyle.Current ?? Theme.Chosen();
            BackColor = t.Bg;
            ForeColor = t.Text;
            UiStyle.Apply(this, t);
            HandleCreated += delegate { NativeMethods.StyleWindow(Handle, t); };
        }

        protected static TextBox Box(bool readOnly, int lines)
        {
            TextBox t = new TextBox();
            t.ReadOnly = readOnly;
            if (lines > 1)
            {
                t.Multiline = true;
                t.ScrollBars = ScrollBars.Vertical;
                t.Height = Dpi.S(8 + 17 * lines);
            }
            return t;
        }
    }

    // New version of a library app: pick the new installer, see what PackVice changed in the commands and rules, correct it.
    public sealed class NewVersionForm : LibraryDialog
    {
        public AppPackage Result;
        public bool Build;
        // null (save only), or HandoffActions.PublishUpdate, PublishSupersede or PublishNew
        public string PublishAction;

        readonly LibraryApp app;
        readonly string presetFile;
        readonly AppPackage presetGuess;
        readonly TextBox file = Ui.Text("");
        readonly TextBox version = Ui.Text("");
        readonly TextBox install = Ui.Text("");
        readonly TextBox uninstall = Ui.Text("");
        readonly TextBox changes = Box(true, 4);
        readonly TextBox warnings = Box(true, 3);
        readonly ComboBox mode;
        readonly CheckBox keep;
        readonly Button save, build, publish;
        NewVersionPlan plan;

        public NewVersionForm(LibraryApp app, string presetFile, AppPackage presetGuess)
            : base("New version of " + app.Name)
        {
            this.app = app;
            this.presetFile = presetFile;
            this.presetGuess = presetGuess;
            LibraryVersion latest = app.Latest;

            FieldGrid g = new FieldGrid();
            g.MinimumSize = new Size(Dpi.S(680), 0);
            Label head = new Label();
            head.Text = latest == null ? "This app has no version yet." : "The newest version in the library is " + latest.Version + ". Choose the new installer and check what PackVice carried over.";
            head.AutoSize = true;
            head.Tag = "muted";
            head.MaximumSize = new Size(Dpi.S(660), 0);
            g.Full(head);
            Button browse = Ui.Button("Browse...", delegate { Browse(); });
            g.Add("New installer", file, browse);
            g.Add("Changes", changes);
            g.Add("Check these", warnings);
            g.Add("Version", version);
            g.Add("Install command", install);
            g.Add("Uninstall command", uninstall);

            List<string> modes = new List<string>();
            if (!string.IsNullOrEmpty(app.IntuneAppId)) { modes.Add("Update the Intune app"); modes.Add("Supersede the Intune app"); }
            modes.Add("Publish as a new Intune app");
            mode = Ui.Combo(modes.ToArray());
            g.Add("When publishing", mode);
            keep = Ui.Check("Keep the .intunewin in the library", Settings.GetBool(LibrarySettings.KeepBuildsKey, true));
            g.Add(null, keep);

            save = Ui.Button("Save", delegate { Accept(false, null); });
            build = Ui.Primary("Save and build", delegate { Accept(true, null); });
            publish = Ui.Button("Save, build and publish", delegate { Accept(true, ModeAction()); });
            Button cancel = Ui.Button("Cancel", null);
            cancel.DialogResult = DialogResult.Cancel;
            g.Full(Ui.Row(build, publish, save, cancel));
            CancelButton = cancel;
            Finish(g);
            SetEnabled();
            file.Leave += delegate { if (File.Exists(file.Text.Trim().Trim('"')) && (plan == null || plan.Package.SetupPath != file.Text.Trim().Trim('"'))) Plan(file.Text.Trim().Trim('"')); };
            if (!string.IsNullOrEmpty(presetFile) && File.Exists(presetFile)) { file.Text = presetFile; Plan(presetFile); }
        }

        string ModeAction()
        {
            string s = (string)mode.SelectedItem;
            if (s != null && s.StartsWith("Update", StringComparison.Ordinal)) return HandoffActions.PublishUpdate;
            if (s != null && s.StartsWith("Supersede", StringComparison.Ordinal)) return HandoffActions.PublishSupersede;
            return HandoffActions.PublishNew;
        }

        void SetEnabled()
        {
            bool ok = plan != null;
            save.Enabled = build.Enabled = ok;
            publish.Enabled = ok && !Policy.IsOn(PolicyNames.DisableGraphSignIn);
        }

        void Browse()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Setup files|*.exe;*.msi;*.ps1;*.cmd;*.bat|All files|*.*";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                file.Text = d.FileName;
                Plan(d.FileName);
            }
        }

        void Plan(string path)
        {
            AppPackage guessed = null;
            if (presetGuess != null && string.Equals(path, presetFile, StringComparison.OrdinalIgnoreCase)) guessed = presetGuess;
            else
            {
                Func<string, AppPackage> guess = Services.GuessPackage;
                if (guess != null)
                {
                    try { guessed = guess(path); }
                    catch (Exception) { guessed = null; }
                }
            }
            plan = NewVersionPlanner.Plan(app, path, guessed);
            changes.Text = string.Join(Environment.NewLine, plan.Changes.ToArray());
            warnings.Text = plan.Warnings.Count == 0 ? "Nothing to check." : string.Join(Environment.NewLine, plan.Warnings.ToArray());
            version.Text = plan.Package.Version ?? "";
            install.Text = plan.Package.InstallCommand ?? "";
            uninstall.Text = plan.Package.UninstallCommand ?? "";
            SetEnabled();
        }

        void Accept(bool build, string publishAction)
        {
            if (plan == null) return;
            if (version.Text.Trim().Length == 0) { Ui.Notify(this, "Type the version of the new installer.", AppInfo.Name); return; }
            if (install.Text.Trim().Length == 0) { Ui.Notify(this, "Type the install command.", AppInfo.Name); return; }
            AppPackage p = plan.Package.Clone();
            p.Version = version.Text.Trim();
            p.InstallCommand = install.Text.Trim();
            p.UninstallCommand = uninstall.Text.Trim().Length == 0 ? null : uninstall.Text.Trim();
            Settings.SetBool(LibrarySettings.KeepBuildsKey, keep.Checked);
            Result = p;
            Build = build;
            PublishAction = publishAction;
            DialogResult = DialogResult.OK;
            Close();
        }
    }

    // "Save to library": a new app, or a new version of one that is there.
    public sealed class SaveToLibraryForm : LibraryDialog
    {
        // null for a new app, else the chosen app
        public LibraryApp Target;

        readonly RadioButton newApp = new RadioButton();
        readonly RadioButton newVersion = new RadioButton();
        readonly ComboBox apps = new ComboBox();
        readonly List<LibraryApp> list;

        public SaveToLibraryForm(AppPackage p, List<LibraryApp> existing, LibraryApp preset)
            : base("Save to library")
        {
            list = existing;
            FieldGrid g = new FieldGrid();
            g.MinimumSize = new Size(Dpi.S(440), 0);
            Label l = new Label();
            l.Text = (p.Name ?? "This app") + (string.IsNullOrEmpty(p.Version) ? "" : " " + p.Version);
            l.Font = Fonts.UiSemibold;
            l.AutoSize = true;
            g.Full(l);
            newApp.Text = "Save as a new app";
            newApp.AutoSize = true;
            newVersion.Text = "Add as a new version of";
            newVersion.AutoSize = true;
            apps.DropDownStyle = ComboBoxStyle.DropDownList;
            apps.Width = Dpi.S(300);
            foreach (LibraryApp a in existing) apps.Items.Add(a.Name + (a.Latest == null ? "" : "  (" + a.Latest.Version + ")"));
            if (existing.Count == 0) newVersion.Enabled = false;
            g.Full(newApp);
            g.Full(newVersion);
            g.Add(null, apps);
            if (preset != null)
            {
                newVersion.Checked = true;
                apps.SelectedIndex = existing.IndexOf(preset);
            }
            else
            {
                newApp.Checked = true;
                if (apps.Items.Count > 0) apps.SelectedIndex = 0;
            }
            apps.Enabled = newVersion.Checked;
            newVersion.CheckedChanged += delegate { apps.Enabled = newVersion.Checked; };
            Button ok = Ui.Primary("Continue", delegate { Accept(); });
            Button cancel = Ui.Button("Cancel", null);
            cancel.DialogResult = DialogResult.Cancel;
            g.Full(Ui.Row(ok, cancel));
            AcceptButton = ok;
            CancelButton = cancel;
            Finish(g);
        }

        void Accept()
        {
            Target = null;
            if (newVersion.Checked)
            {
                if (apps.SelectedIndex < 0) return;
                Target = list[apps.SelectedIndex];
            }
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
