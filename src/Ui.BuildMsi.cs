using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using System.Xml.Serialization;

namespace PackVice
{
    public class BuildMsiPage : Page
    {
        readonly TextBox name = Ui.Text("");
        readonly TextBox manufacturer = Ui.Text(Settings.Get("Manufacturer", ""));
        readonly TextBox version = Ui.Text("1.0.0");
        readonly TextBox upgrade = Ui.Text(Ui.NewGuid());
        readonly TextBox description = Ui.Text("");
        readonly ComboBox arch = Ui.Combo("64-bit (x64)", "32-bit (x86)");
        readonly ComboBox location = Ui.Combo("Program Files\\Manufacturer\\Product", "ProgramData\\Manufacturer\\Product");
        readonly TextBox icon = Ui.Text("");
        readonly CheckBox hide = Ui.Check("Hide from Apps and Features (installed apps list)", false);
        readonly ListView files = new ListView();
        readonly DataGridView shortcuts = new DataGridView();
        readonly TextBox install = Ui.Text("");
        readonly TextBox uninstall = Ui.Text("");
        readonly CheckBox ignoreExit = Ui.Check("Ignore exit codes of the commands (otherwise anything but 0 fails and rolls back)", false);
        readonly CheckBox uninstallOnUpgrade = Ui.Check("Also run the uninstall command when a newer version of this MSI replaces it", false);
        readonly TextBox output = Ui.Text("");
        readonly List<PackageFile> items = new List<PackageFile>();

        public override string Title { get { return "Build MSI"; } }
        public override string Hint { get { return "Package files, an installer EXE or a script as a clean per-machine MSI with upgrade handling."; } }

        public BuildMsiPage()
        {
            FieldGrid g = new FieldGrid();
            g.Heading("Product");
            g.Add("Product name", name);
            g.Add("Manufacturer", manufacturer);
            g.Add("Version", version, Label("major.minor.build"));
            g.Add("Upgrade code", upgrade, Ui.Button("New", delegate { upgrade.Text = Ui.NewGuid(); }));
            g.Note("Keep the same upgrade code for every version of this product, so a new MSI replaces the old one. Save the project to keep it.");
            g.Add("Description", description);
            g.Add("Architecture", arch);
            g.Add("Install to", location);
            g.Add("Product icon", icon, Ui.BrowseFile(icon, "Icons (*.ico)|*.ico", false));
            g.Add(null, hide);

            g.Heading("Files");
            files.View = View.Details;
            files.FullRowSelect = true;
            files.HideSelection = false;
            files.Height = 170;
            files.Columns.Add("Installed as (inside the install folder)", 460);
            files.Columns.Add("Size", 90, HorizontalAlignment.Right);
            files.Columns.Add("Source", 400);
            g.Full(files);
            files.Dock = DockStyle.Fill;
            g.Full(Ui.Row(
                Ui.Button("Add folder contents...", delegate { AddFolder(); }),
                Ui.Button("Add files...", delegate { AddFiles(); }),
                Ui.Button("Remove", delegate { RemoveSelected(); }),
                Ui.Button("Shortcut to selected", delegate { AddShortcut(); }),
                Ui.Button("Run selected on install", delegate { if (Selected() != null) install.Text = MsiProject.CommandFor(Selected().RelativePath, ""); })));

            g.Heading("Shortcuts");
            shortcuts.AllowUserToAddRows = false;
            shortcuts.RowHeadersVisible = false;
            shortcuts.Height = 90;
            shortcuts.BackgroundColor = SystemColors.Window;
            shortcuts.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            shortcuts.Columns.Add("File", "Target file");
            shortcuts.Columns[0].ReadOnly = true;
            shortcuts.Columns.Add("Name", "Shortcut name");
            shortcuts.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Start", HeaderText = "Start menu", FillWeight = 40 });
            shortcuts.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Desktop", HeaderText = "Desktop", FillWeight = 40 });
            shortcuts.Columns.Add("Args", "Arguments");
            g.Full(shortcuts);
            shortcuts.Dock = DockStyle.Fill;
            g.Full(Ui.Row(Ui.Button("Remove shortcut", delegate { foreach (DataGridViewRow r in shortcuts.SelectedRows) shortcuts.Rows.Remove(r); })));

            g.Heading("Commands");
            g.Note("Runs as SYSTEM, after the files are copied, with the install folder as working folder. [INSTALLDIR] is the install folder. " +
                   "Use these to wrap a setup EXE or run a script. Leave both empty for a plain file copy.");
            g.Add("Install command", install);
            g.Add("Uninstall command", uninstall);
            g.Add(null, ignoreExit);
            g.Add(null, uninstallOnUpgrade);

            g.Heading("Output");
            g.Add("MSI file", output, Ui.BrowseFile(output, "Windows Installer (*.msi)|*.msi", true));
            g.Full(Ui.Row(Ui.Primary("Build MSI", delegate { Build(); }),
                Ui.Button("Save project...", delegate { SaveProject(); }),
                Ui.Button("Load project...", delegate { LoadProject(); }),
                Ui.Button("Clear", delegate { Clear(); })));
            Controls.Add(g);
        }

        static Label Label(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.ForeColor = SystemColors.GrayText;
            l.Anchor = AnchorStyles.Left;
            return l;
        }

        void RefreshFiles()
        {
            files.BeginUpdate();
            files.Items.Clear();
            foreach (PackageFile f in items)
            {
                long size = 0;
                try { size = new FileInfo(f.Source).Length; } catch { }
                ListViewItem li = new ListViewItem(new string[] { f.RelativePath, Analyzer.FormatSize(size), f.Source });
                li.Tag = f;
                files.Items.Add(li);
            }
            files.EndUpdate();
        }

        PackageFile Selected()
        {
            return files.SelectedItems.Count > 0 ? (PackageFile)files.SelectedItems[0].Tag : (items.Count == 1 ? items[0] : null);
        }

        void AddPackageFiles(IEnumerable<PackageFile> list)
        {
            foreach (PackageFile f in list)
            {
                items.RemoveAll(x => string.Equals(x.RelativePath, f.RelativePath, StringComparison.OrdinalIgnoreCase));
                items.Add(f);
            }
            RefreshFiles();
        }

        void AddFolder()
        {
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "The folder's contents go into the install folder";
                if (d.ShowDialog(FindForm()) == DialogResult.OK) AddFolder(d.SelectedPath);
            }
        }

        void AddFolder(string folder)
        {
            AddPackageFiles(MsiProject.FilesFromFolder(folder));
            if (name.Text.Length == 0) name.Text = Path.GetFileName(folder.TrimEnd('\\'));
            SuggestOutput(folder);
        }

        void AddFiles()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Multiselect = true;
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                List<PackageFile> l = new List<PackageFile>();
                foreach (string f in d.FileNames) l.Add(new PackageFile(f, Path.GetFileName(f)));
                AddPackageFiles(l);
                SuggestOutput(Path.GetDirectoryName(d.FileNames[0]));
            }
        }

        void RemoveSelected()
        {
            foreach (ListViewItem li in files.SelectedItems) items.Remove((PackageFile)li.Tag);
            RefreshFiles();
        }

        void AddShortcut()
        {
            PackageFile f = Selected();
            if (f == null) { Error(new Exception("Select a file in the list first.")); return; }
            shortcuts.Rows.Add(f.RelativePath, name.Text.Length > 0 ? name.Text : Path.GetFileNameWithoutExtension(f.RelativePath), true, false, "");
        }

        void SuggestOutput(string folder)
        {
            if (output.Text.Length > 0 || name.Text.Length == 0) return;
            string parent = Path.GetDirectoryName(folder.TrimEnd('\\')) ?? folder;
            output.Text = Path.Combine(parent, Regex.Replace(name.Text, @"[\\/:*?""<>|]", "") + " " + version.Text + ".msi");
        }

        void Clear()
        {
            items.Clear();
            RefreshFiles();
            shortcuts.Rows.Clear();
            name.Text = description.Text = icon.Text = install.Text = uninstall.Text = output.Text = "";
            version.Text = "1.0.0";
            upgrade.Text = Ui.NewGuid();
            hide.Checked = ignoreExit.Checked = uninstallOnUpgrade.Checked = false;
        }

        public override bool CanOpen(string p) { return Directory.Exists(p) || p.EndsWith(".pvproj", StringComparison.OrdinalIgnoreCase); }

        public override void Open(string p)
        {
            if (Directory.Exists(p)) { AddFolder(p); return; }
            LoadProject(p);
        }

        static string MsiVersion(string v)
        {
            Match m = Regex.Match(v ?? "", @"(\d+)\.(\d+)(?:\.(\d+))?");
            if (!m.Success) return "1.0.0";
            int a = Math.Min(255, int.Parse(m.Groups[1].Value));
            int b = Math.Min(255, int.Parse(m.Groups[2].Value));
            int c = m.Groups[3].Success ? (int)Math.Min(65535L, long.Parse(m.Groups[3].Value)) : 0;
            return a + "." + b + "." + c;
        }

        // From the analyzer: wrap a setup EXE in an MSI.
        public void PrefillWrap(string exe, string silentArgs)
        {
            Clear();
            items.Add(new PackageFile(exe, Path.GetFileName(exe)));
            RefreshFiles();
            try
            {
                FileVersionInfo v = FileVersionInfo.GetVersionInfo(exe);
                name.Text = string.IsNullOrEmpty(v.ProductName) ? Path.GetFileNameWithoutExtension(exe) : v.ProductName.Trim();
                if (!string.IsNullOrEmpty(v.CompanyName)) manufacturer.Text = v.CompanyName.Trim();
                version.Text = MsiVersion(v.ProductVersion ?? v.FileVersion);
            }
            catch { name.Text = Path.GetFileNameWithoutExtension(exe); }
            install.Text = MsiProject.CommandFor(Path.GetFileName(exe), silentArgs ?? "/S");
            location.SelectedIndex = 1;
            SuggestOutput(Path.GetDirectoryName(exe));
            Log("Wrapping " + Path.GetFileName(exe) + ". Check the install command, and add the vendor's silent uninstall command so removing the MSI removes the app.");
        }

        // From the script page: install a script and run it.
        public void PrefillScript(string script, bool includeFolder, string productName)
        {
            Clear();
            if (includeFolder) AddPackageFiles(MsiProject.FilesFromFolder(Path.GetDirectoryName(Path.GetFullPath(script))));
            else AddPackageFiles(new PackageFile[] { new PackageFile(script, Path.GetFileName(script)) });
            name.Text = string.IsNullOrEmpty(productName) ? Path.GetFileNameWithoutExtension(script) : productName;
            install.Text = MsiProject.CommandFor(Path.GetFileName(script), "");
            location.SelectedIndex = 1;
            hide.Checked = false;
            SuggestOutput(Path.GetDirectoryName(Path.GetFullPath(script)));
            Log("Script added. It runs as SYSTEM after install. Add an uninstall script or command if the script changes the system.");
        }

        MsiProject Gather()
        {
            MsiProject p = new MsiProject();
            p.ProductName = name.Text.Trim();
            p.Manufacturer = manufacturer.Text.Trim();
            p.Version = version.Text.Trim();
            p.UpgradeCode = upgrade.Text.Trim();
            p.Description = description.Text.Trim();
            p.Is64Bit = arch.SelectedIndex == 0;
            p.Root = location.SelectedIndex == 1 ? InstallRoot.ProgramData : InstallRoot.ProgramFiles;
            p.IconFile = icon.Text.Trim().Length == 0 ? null : icon.Text.Trim().Trim('"');
            p.HideInPrograms = hide.Checked;
            p.Files.AddRange(items);
            foreach (DataGridViewRow r in shortcuts.Rows)
            {
                ShortcutSpec s = new ShortcutSpec();
                s.RelativePath = Convert.ToString(r.Cells[0].Value);
                s.Name = Convert.ToString(r.Cells[1].Value);
                s.StartMenu = Convert.ToBoolean(r.Cells[2].Value ?? false);
                s.Desktop = Convert.ToBoolean(r.Cells[3].Value ?? false);
                s.Arguments = Convert.ToString(r.Cells[4].Value);
                if (s.StartMenu || s.Desktop) p.Shortcuts.Add(s);
            }
            p.InstallCommand = install.Text.Trim();
            p.UninstallCommand = uninstall.Text.Trim();
            p.IgnoreExitCodes = ignoreExit.Checked;
            p.UninstallOnUpgrade = uninstallOnUpgrade.Checked;
            return p;
        }

        void ShowProject(MsiProject p)
        {
            Clear();
            name.Text = p.ProductName;
            manufacturer.Text = p.Manufacturer;
            version.Text = p.Version;
            upgrade.Text = p.UpgradeCode;
            description.Text = p.Description;
            arch.SelectedIndex = p.Is64Bit ? 0 : 1;
            location.SelectedIndex = p.Root == InstallRoot.ProgramData ? 1 : 0;
            icon.Text = p.IconFile ?? "";
            hide.Checked = p.HideInPrograms;
            items.AddRange(p.Files);
            RefreshFiles();
            foreach (ShortcutSpec s in p.Shortcuts) shortcuts.Rows.Add(s.RelativePath, s.Name, s.StartMenu, s.Desktop, s.Arguments);
            install.Text = p.InstallCommand ?? "";
            uninstall.Text = p.UninstallCommand ?? "";
            ignoreExit.Checked = p.IgnoreExitCodes;
            uninstallOnUpgrade.Checked = p.UninstallOnUpgrade;
        }

        void Build()
        {
            MsiProject p = Gather();
            string outFile = output.Text.Trim().Trim('"');
            try
            {
                MsiBuilder.Validate(p);
                if (outFile.Length == 0) throw new ArgumentException("Choose where to save the MSI.");
                foreach (PackageFile f in p.Files) if (!File.Exists(f.Source)) throw new FileNotFoundException("Missing file: " + f.Source);
            }
            catch (Exception ex) { Error(ex); return; }
            Settings.Set("Manufacturer", p.Manufacturer);
            Run("Building " + Path.GetFileName(outFile), delegate { MsiBuilder.BuildFile(p, outFile, SafeLog); }, delegate
            {
                Log("Built " + outFile);
                Log("Install: msiexec /i \"" + Path.GetFileName(outFile) + "\" /qn   Uninstall: msiexec /x \"" + Path.GetFileName(outFile) + "\" /qn");
                if (MessageBox.Show(FindForm(), "The MSI is ready.\r\n\r\n" + outFile + "\r\n\r\nOpen it in the analyzer?", AppInfo.Name, MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                {
                    Host.Show(Host.Analyze);
                    Host.Analyze.Open(outFile);
                }
            });
        }

        void SaveProject()
        {
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "PackVice project (*.pvproj)|*.pvproj";
                d.FileName = (name.Text.Length > 0 ? Regex.Replace(name.Text, @"[\\/:*?""<>|]", "") : "project") + ".pvproj";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                try
                {
                    using (FileStream fs = File.Create(d.FileName)) new XmlSerializer(typeof(MsiProject)).Serialize(fs, Gather());
                    Log("Saved project " + d.FileName);
                }
                catch (Exception ex) { Error(ex); }
            }
        }

        void LoadProject()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "PackVice project (*.pvproj)|*.pvproj";
                if (d.ShowDialog(FindForm()) == DialogResult.OK) LoadProject(d.FileName);
            }
        }

        void LoadProject(string path)
        {
            try
            {
                using (FileStream fs = File.OpenRead(path)) ShowProject((MsiProject)new XmlSerializer(typeof(MsiProject)).Deserialize(fs));
                Log("Loaded project " + path + ". Raise the version before you build an update.");
            }
            catch (Exception ex) { Error(ex); }
        }
    }
}
