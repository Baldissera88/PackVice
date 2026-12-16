namespace PackVice
{
    using System;
    using System.IO;
    using System.Windows.Forms;

    // Settings > Winget: how old the index may be and where installers go.
    public sealed class WingetSettings : ISettingsSection
    {
        public string Id { get { return "winget"; } }
        public string Title { get { return "Winget"; } }
        public string Summary { get { return "How old the winget index may get and where downloaded installers are kept."; } }
        public string Keywords { get { return "winget index catalog download folder refresh cache age"; } }

        public Control Create(IAppHost host)
        {
            FieldGrid g = new FieldGrid();
            if (Policy.IsOn(PolicyNames.DisableWinget))
                g.Note("The Winget page is turned off by your organization.");

            NumericUpDown age = new NumericUpDown();
            age.Minimum = 1;
            age.Maximum = 720;
            age.Width = Dpi.S(80);
            age.Value = Settings.GetInt(PrefKeys.WingetIndexMaxAgeHours, 24, 1, 720);
            age.ValueChanged += delegate { Settings.Set(PrefKeys.WingetIndexMaxAgeHours, ((int)age.Value).ToString()); };
            g.Add("Refresh the index after (hours)", age);
            g.Note("The winget index is one download of about 10 to 20 MB, made when you first use the Winget page and the saved copy is older than this.");

            TextBox folder = Ui.Text(Settings.Get(PrefKeys.DownloadFolder, ""));
            folder.Leave += delegate { Settings.Set(PrefKeys.DownloadFolder, folder.Text.Trim().Length == 0 ? null : folder.Text.Trim()); };
            g.Add("Download folder", folder, Ui.BrowseFolder(folder));
            g.Note("Empty means Downloads\\PackVice in your profile. Each app gets its own folder: id, version, architecture and scope.");

            if (Policy.IsOn(PolicyNames.BlockHashMismatch))
                g.Note("A download that differs from the winget manifest is always deleted. This is set by your organization.");
            else
                g.Note("When a download does not match the SHA256 in the manifest, PackVice checks its signature and lets you keep it only when it is validly signed. Your organization can forbid this.");

            string cache = IndexCatalog.DefaultFolder();
            TextBox where = new TextBox();
            where.ReadOnly = true;
            where.Text = cache;
            g.Add("Index copy", where, Ui.Button("Clear", delegate
            {
                try
                {
                    string f = Path.Combine(cache, "index.db");
                    if (File.Exists(f)) File.Delete(f);
                    if (host != null) host.Note("The saved winget index is removed.");
                }
                catch (Exception ex) { if (host != null) host.Log("Could not remove the index: " + ex.Message); }
            }));
            return g;
        }
    }

    // Settings > Library: where the library is kept.
    public sealed class LibrarySettings : ISettingsSection
    {
        // The setting "Keep builds in the library". Not in PrefKeys: it belongs to this page only.
        public const string KeepBuildsKey = "LibraryKeepBuilds";

        public string Id { get { return "library"; } }
        public string Title { get { return "Library"; } }
        public string Summary { get { return "The folder of the app library, shared or on this PC, and whether builds are kept."; } }
        public string Keywords { get { return "library folder shared network share unc builds intunewin pvapp"; } }

        public Control Create(IAppHost host)
        {
            FieldGrid g = new FieldGrid();
            bool fixedByPolicy = LibraryStore.IsFixedByPolicy;
            TextBox folder = new TextBox();
            folder.ReadOnly = true;
            folder.Text = LibraryStore.ResolveRoot();
            Button change = Ui.Button("Change...", delegate
            {
                using (FolderBrowserDialog d = new FolderBrowserDialog())
                {
                    d.Description = "Choose the library folder. A folder on a network share lets a team use one library.";
                    if (Directory.Exists(folder.Text)) d.SelectedPath = folder.Text;
                    if (d.ShowDialog(folder.FindForm()) != DialogResult.OK) return;
                    Settings.Set(PrefKeys.LibraryFolder, d.SelectedPath);
                    folder.Text = d.SelectedPath;
                    if (host != null) host.Note("The library folder is changed. Open the Library page to see it.");
                }
            });
            Button reset = Ui.Button("Use the default", delegate
            {
                Settings.Remove(PrefKeys.LibraryFolder);
                folder.Text = LibraryStore.ResolveRoot();
            });
            change.Enabled = reset.Enabled = !fixedByPolicy;
            g.Add("Library folder", folder, Ui.Row(change, reset));
            if (fixedByPolicy) g.Note("The library folder is set by your organization.");
            else g.Note(LibraryStore.IsShared(folder.Text)
                ? "This folder is shared. Everyone who uses it sees the same apps. Each app has its own folder, so two people can work on different apps at once."
                : "This folder is on this PC only. Choose a folder on a network share to use the library with a team.");

            CheckBox keep = Ui.Check("Keep builds in the library (a .intunewin for each version)", Settings.GetBool(KeepBuildsKey, true));
            keep.CheckedChanged += delegate { Settings.SetBool(KeepBuildsKey, keep.Checked); };
            g.Add(null, keep);
            g.Note("The app.json of an app also records the Windows user name that saved it last.");
            return g;
        }
    }
}
