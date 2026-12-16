namespace PackVice
{
    using System;
    using System.Drawing;
    using System.IO;
    using System.Windows.Forms;

    // Small pieces the three WP4 pages and settings share.
    internal static class LocalUi
    {
        public static TextBox ReadOnlyBox()
        {
            TextBox t = new TextBox();
            t.ReadOnly = true;
            return t;
        }

        public static Button CopyButton(TextBox source)
        {
            return Ui.Button("Copy", delegate { if (source.Text.Length > 0) Menus.Copy(source.Text); });
        }

        public static Label Muted(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.Tag = "muted";
            l.AutoSize = true;
            l.MaximumSize = new Size(Dpi.S(900), 0);
            l.Margin = new Padding(0, 2, 0, 6);
            return l;
        }

        public static FlatButton Head(string text, Glyph glyph, bool primary, EventHandler click)
        {
            FlatButton b = new FlatButton(text, glyph);
            b.Primary = primary;
            b.Outline = !primary;
            b.Click += click;
            return b;
        }

        public static NumericUpDown Number(int min, int max, int value, int width)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min;
            n.Maximum = max;
            n.Value = Math.Max(min, Math.Min(max, value));
            n.Width = Dpi.S(width);
            return n;
        }

        public static string OpenFolder(string path)
        {
            try
            {
                if (!string.IsNullOrEmpty(path) && (Directory.Exists(path) || File.Exists(path)))
                {
                    System.Diagnostics.Process.Start(path);
                    return null;
                }
                return "The folder was not found.";
            }
            catch (Exception ex) { return ex.Message; }
        }
    }

    // Settings > Test in Sandbox: the defaults of the Sandbox page.
    public sealed class SandboxSettings : ISettingsSection
    {
        public string Id { get { return "sandbox"; } }
        public string Title { get { return "Test in Sandbox"; } }
        public string Summary { get { return "Memory, network, account and time limit for Windows Sandbox tests."; } }
        public string Keywords { get { return "sandbox wsb memory network timeout system 32-bit logvice"; } }

        public Control Create(IAppHost host)
        {
            FieldGrid g = new FieldGrid();
            NumericUpDown memory = LocalUi.Number(2048, 65536, Settings.GetInt(PrefKeys.SandboxMemoryMB, 4096, 2048, 65536), 90);
            memory.Increment = 512;
            memory.ValueChanged += delegate { Settings.Set(PrefKeys.SandboxMemoryMB, ((int)memory.Value).ToString()); };
            g.Add("Memory (MB)", memory);

            bool blocked = Policy.IsOn(PolicyNames.DisableSandboxNetworking);
            CheckBox net = Ui.Check("Turn on networking in the sandbox", Settings.GetBool(PrefKeys.SandboxNetworking, true) && !blocked);
            net.Enabled = !blocked;
            net.CheckedChanged += delegate { Settings.SetBool(PrefKeys.SandboxNetworking, net.Checked); };
            g.Add(null, net);
            if (blocked) g.Note("Networking in the sandbox is turned off by your organization.");

            CheckBox sys = Ui.Check("Run the install as SYSTEM, like Intune", Settings.GetBool(PrefKeys.SandboxAsSystem, true));
            sys.CheckedChanged += delegate { Settings.SetBool(PrefKeys.SandboxAsSystem, sys.Checked); };
            g.Add(null, sys);
            CheckBox bit = Ui.Check("Run the commands as 32-bit, like the Intune Management Extension", Settings.GetBool(PrefKeys.Sandbox32Bit, true));
            bit.CheckedChanged += delegate { Settings.SetBool(PrefKeys.Sandbox32Bit, bit.Checked); };
            g.Add(null, bit);
            NumericUpDown timeout = LocalUi.Number(1, 240, Settings.GetInt(PrefKeys.SandboxTimeoutMinutes, 30, 1, 240), 70);
            timeout.ValueChanged += delegate { Settings.Set(PrefKeys.SandboxTimeoutMinutes, ((int)timeout.Value).ToString()); };
            g.Add("Time limit per step (minutes)", timeout);
            ComboBox mode = Ui.Combo(UninstallModes.Label(UninstallMode.Right), UninstallModes.Label(UninstallMode.Wait), UninstallModes.Label(UninstallMode.None));
            mode.SelectedIndex = (int)UninstallModes.Parse(Settings.Get(PrefKeys.SandboxUninstallMode, "right"));
            mode.Width = Dpi.S(300);
            mode.SelectedIndexChanged += delegate { Settings.Set(PrefKeys.SandboxUninstallMode, UninstallModes.Key((UninstallMode)Math.Max(0, mode.SelectedIndex))); };
            g.Add("Uninstall", Ui.Row(mode));
            g.Note("Wait: the sandbox stays open after the install, and you uninstall with a button on the page when you are ready.");
            CheckBox close = Ui.Check("Close the sandbox when the test is done", Settings.GetBool(PrefKeys.SandboxCloseWhenDone, false));
            close.CheckedChanged += delegate { Settings.SetBool(PrefKeys.SandboxCloseWhenDone, close.Checked); };
            g.Add(null, close);

            TextBox logvice = Ui.Text(Settings.Get(PrefKeys.LogVicePath, ""));
            logvice.Leave += delegate { Settings.Set(PrefKeys.LogVicePath, logvice.Text.Trim().Length == 0 ? null : logvice.Text.Trim()); };
            g.Add("LogVice program", logvice, Ui.BrowseFile(logvice, "LogVice.exe|LogVice.exe|Programs (*.exe)|*.exe", false));
            g.Note("Used by Open in LogVice on the Test in Sandbox page. Leave it empty to look for LogVice automatically.");
            return g;
        }
    }

    // Settings > PSADT package.
    public sealed class PsadtSettings : ISettingsSection
    {
        public string Id { get { return "psadt"; } }
        public string Title { get { return "PSADT package"; } }
        public string Summary { get { return "The author name for new packages and the downloaded toolkit."; } }
        public string Keywords { get { return "psadt psappdeploytoolkit author toolkit download cache"; } }

        public Control Create(IAppHost host)
        {
            FieldGrid g = new FieldGrid();
            TextBox author = Ui.Text(Settings.Get(PrefKeys.PsadtAuthor, ""));
            author.Leave += delegate { Settings.Set(PrefKeys.PsadtAuthor, author.Text.Trim().Length == 0 ? null : author.Text.Trim()); };
            g.Add("Script author", author);
            g.Note("Written to AppScriptAuthor in new PSADT packages.");

            string cache = PsadtToolkit.DefaultCacheRoot();
            TextBox where = LocalUi.ReadOnlyBox();
            where.Text = cache;
            g.Add("Toolkit cache", where, Ui.Button("Open", delegate { LocalUi.OpenFolder(cache); }));
            if (Policy.IsOn(PolicyNames.DisablePsadtDownload))
                g.Note("Downloading the toolkit is turned off by your organization. PackVice writes the script only.");
            else
                g.Note("PackVice downloads the PSADT v4 template from its GitHub releases when you ask, checks its SHA256 hash and keeps it here.");
            g.Full(Ui.Row(Ui.Button("Clear the cache", delegate
            {
                try
                {
                    if (Directory.Exists(cache)) Directory.Delete(cache, true);
                    if (host != null) host.Note("The toolkit cache is empty.");
                }
                catch (Exception ex) { if (host != null) host.Log("Could not clear the cache: " + ex.Message); }
            })));
            g.Note(PsadtToolkit.LicenseNote);
            return g;
        }
    }
}
