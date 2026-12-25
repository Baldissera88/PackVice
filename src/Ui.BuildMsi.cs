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
    public class BuildMsiPage : ToolPage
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
        readonly Label uninstallHint = new Label();
        Button findUninstall;
        FlatButton buildButton;
        Card msiNote;
        string msiNotePath;
        SandboxWatch discoverWatch;
        readonly CheckBox ignoreExit = Ui.Check("Ignore exit codes of the commands (otherwise anything but 0 fails and rolls back)", false);
        readonly CheckBox uninstallOnUpgrade = Ui.Check("Also run the uninstall command when a newer version of this MSI replaces it", false);
        readonly TextBox output = Ui.Text("");
        readonly List<PackageFile> items = new List<PackageFile>();

        public override string Id { get { return PageIds.BuildMsi; } }
        public override string Title { get { return "Build MSI"; } }
        public override string Hint { get { return "Package files, an installer EXE or a script as a clean per-machine MSI with upgrade handling."; } }

        public BuildMsiPage()
        {
            buildButton = Parts.Head("Build MSI", Glyph.Build, delegate { Build(); });
            AddHeadButton(buildButton);
            AddHeadButton(Parts.Side("Test in Sandbox", Glyph.Sandbox, delegate { TestBuilt(); }));
            AddHeadButton(Parts.Side("Load project...", Glyph.Open, delegate { LoadProject(); }));
            AddHeadButton(Parts.Side("Save project...", Glyph.Save, delegate { SaveProject(); }));

            PageStack stack = new PageStack();

            Label noteText = new Label();
            noteText.Text = "Windows Installer cannot run an MSI from inside another MSI. Use the MSI as it is, or change it with an MST transform.";
            noteText.AutoSize = true;
            noteText.Tag = "muted";
            noteText.MaximumSize = new Size(Dpi.S(900), 0);
            noteText.Margin = new Padding(0, 0, 0, Dpi.S(6));
            msiNote = Parts.CardOf("This is already an MSI. You do not need to wrap it.", noteText, Parts.Wrap(
                Parts.Head("Test in Sandbox", Glyph.Sandbox, delegate { TestMsiFile(msiNotePath); }),
                Parts.Side("Intune package", Glyph.Package, delegate { MsiToIntune(msiNotePath); }),
                Parts.Side("Make an MST", Glyph.Rows, delegate { Go(PageIds.MsiEditor, Handoff.ForPath(msiNotePath)); })));
            msiNote.Visible = false;
            stack.Add(msiNote);

            FieldGrid g = Parts.Grid();
            g.Add("Blueprint", new BlueprintBar(ApplyBlueprint));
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
            stack.Add(new Card("Product", g));

            files.View = System.Windows.Forms.View.Details;
            files.FullRowSelect = true;
            files.HideSelection = false;
            files.Height = Dpi.S(170);
            Parts.ThemedList(files, delegate { return Theme; });
            files.Columns.Add("Installed as (inside the install folder)", Dpi.S(420));
            files.Columns.Add("Size", Dpi.S(90), HorizontalAlignment.Right);
            files.Columns.Add("Source", Dpi.S(380));
            Control fileButtons = Parts.Wrap(
                Parts.Side("Add folder contents...", Glyph.Folder, delegate { AddFolder(); }),
                Parts.Side("Add files...", Glyph.Plus, delegate { AddFiles(); }),
                Parts.Side("Remove", Glyph.Trash, delegate { RemoveSelected(); }),
                Parts.Side("Shortcut to selected", Glyph.Pin, delegate { AddShortcut(); }),
                Parts.Side("Run selected on install", Glyph.Code, delegate { RunSelected(); }));
            stack.Add(Parts.CardOf("Files", files, fileButtons));

            shortcuts.AllowUserToAddRows = false;
            shortcuts.RowHeadersVisible = false;
            shortcuts.Height = Dpi.S(130);
            shortcuts.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            shortcuts.Columns.Add("File", "Target file");
            shortcuts.Columns[0].ReadOnly = true;
            shortcuts.Columns.Add("Name", "Shortcut name");
            shortcuts.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Start", HeaderText = "Start menu", FillWeight = 40 });
            shortcuts.Columns.Add(new DataGridViewCheckBoxColumn { Name = "Desktop", HeaderText = "Desktop", FillWeight = 40 });
            shortcuts.Columns.Add("Args", "Arguments");
            Control scButtons = Parts.Wrap(Parts.Side("Remove shortcut", Glyph.Trash, delegate { foreach (DataGridViewRow r in shortcuts.SelectedRows) shortcuts.Rows.Remove(r); }));
            stack.Add(Parts.CardOf("Shortcuts", shortcuts, scButtons));

            FieldGrid c = Parts.Grid();
            c.Note("Runs as SYSTEM, after the files are copied, with the install folder as working folder. [INSTALLDIR] is the install folder. " +
                   "Use these to wrap a setup EXE or run a script. Leave both empty for a plain file copy.");
            c.Add("Install command", install);
            findUninstall = Ui.Button("Find the uninstall command", delegate { FindUninstall(); });
            c.Add("Uninstall command", uninstall, findUninstall);
            uninstallHint.AutoSize = true;
            uninstallHint.Tag = "muted";
            uninstallHint.MaximumSize = new Size(Dpi.S(900), 0);
            uninstallHint.Visible = false;
            c.Full(uninstallHint);
            uninstall.TextChanged += delegate { if (!settingUninstall) uninstallHint.Visible = false; };
            c.Add(null, ignoreExit);
            c.Add(null, uninstallOnUpgrade);
            stack.Add(new Card("Commands", c));

            FieldGrid o = Parts.Grid();
            o.Add("MSI file", output, Ui.BrowseFile(output, "Windows Installer (*.msi)|*.msi", true));
            o.Full(Ui.Row(Parts.Side("Clear the form", Glyph.Close, delegate { Clear(); })));
            stack.Add(new Card("Output", o));

            Body.Controls.Add(stack);
        }

        protected override void OnThemeChanged(Theme t)
        {
            Parts.FixGrid(shortcuts);
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Build MSI", "Build the MSI from the form", delegate { Build(); }));
            l.Add(new PageCommand("Test in Sandbox", "Install and uninstall the MSI you built in Windows Sandbox", delegate { TestBuilt(); }));
            l.Add(new PageCommand("Add folder contents", "Add a folder to the package", delegate { AddFolder(); }));
            l.Add(new PageCommand("Add files", "Add single files to the package", delegate { AddFiles(); }));
            l.Add(new PageCommand("Save project", "Save the form as a .pvproj file", delegate { SaveProject(); }));
            l.Add(new PageCommand("Load project", "Open a .pvproj file", delegate { LoadProject(); }));
            l.Add(new PageCommand("New upgrade code", "Make a new upgrade code", delegate { upgrade.Text = Ui.NewGuid(); }));
            return l;
        }

        public override void Shot(ShotRequest r)
        {
            name.Text = "Example Notes";
            manufacturer.Text = "Example Software";
            version.Text = "4.2.1";
            description.Text = "Notes for the team";
            install.Text = "";
            output.Text = @"C:\Packages\Example Notes 4.2.1.msi";
            items.Clear();
            items.Add(new PackageFile(@"C:\Packages\Example Notes\notes.exe", "notes.exe"));
            items.Add(new PackageFile(@"C:\Packages\Example Notes\help\notes.chm", @"help\notes.chm"));
            items.Add(new PackageFile(@"C:\Packages\Example Notes\license.txt", "license.txt"));
            RefreshFiles();
            shortcuts.Rows.Clear();
            shortcuts.Rows.Add("notes.exe", "Example Notes", true, false, "");
            // --select wrap: a setup EXE wrapped, with the guess for its uninstall command.
            if (r != null && r.Select == "building") ShotBusy(buildButton, "Building Example Notes 4.2.1.msi", -1);
            if (r != null && r.Select == "built")
                ShowDone("Built Example Notes 4.2.1.msi.", "Test in Sandbox installs and uninstalls it in a clean Windows Sandbox and shows what the uninstall leaves behind.", new ResultAction("Test in Sandbox", Glyph.Sandbox, null), new ResultAction("Analyze", Glyph.Search, null), new ResultAction("Open folder", Glyph.Folder, null));
            if (r != null && r.Select == "failed")
                ShowFailed("Building Example Notes 4.2.1.msi", new FileNotFoundException("Missing file: C:\\Packages\\Example Notes\\notes.exe. Add it again, or remove it from the list."));
            if (r != null && r.Select == "msi") ShowMsiNote(@"C:\Packages\Example Notes\ExampleNotes-4.2.1.msi");
            if (r != null && r.Select == "wrap")
            {
                items.Clear();
                items.Add(new PackageFile(@"C:\Packages\Example Notes\notes-setup.exe", "notes-setup.exe"));
                RefreshFiles();
                shortcuts.Rows.Clear();
                install.Text = "\"[INSTALLDIR]notes-setup.exe\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-";
                SetUninstall("\"C:\\Program Files\\Example Notes\\unins000.exe\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART", "Guessed from the installer type (Inno Setup) \u2014 test it. Use Find the uninstall command to read the real one in Windows Sandbox.");
            }
        }

        static Label Label(string text)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.Tag = "muted";
            l.Anchor = AnchorStyles.Left;
            return l;
        }

        void RefreshFiles()
        {
            files.BeginUpdate();
            files.Items.Clear();
            List<string> unknown = new List<string>();
            foreach (PackageFile f in items)
            {
                long size;
                string shown = "";
                if (Host != null && Host.IsShot) shown = Analyzer.FormatSize(4096L * (f.RelativePath.Length * 37 % 900 + 12));
                else if (sizes.TryGetValue(f.Source, out size)) shown = Analyzer.FormatSize(size);
                else unknown.Add(f.Source);
                ListViewItem li = new ListViewItem(new string[] { f.RelativePath, shown, f.Source });
                li.Tag = f;
                files.Items.Add(li);
            }
            files.EndUpdate();
            if (unknown.Count > 0) ReadSizes(unknown);
        }

        // File sizes come from disk, and a share can be slow: they are read in the background and the list fills in.
        readonly Dictionary<string, long> sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        void ReadSizes(List<string> paths)
        {
            System.Threading.Tasks.Task.Run(delegate
            {
                Dictionary<string, long> got = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
                foreach (string s in paths)
                {
                    long len = 0;
                    try { len = new FileInfo(s).Length; } catch (Exception) { }
                    got[s] = len;
                }
                OnUi(delegate
                {
                    foreach (KeyValuePair<string, long> kv in got) sizes[kv.Key] = kv.Value;
                    foreach (ListViewItem li in files.Items)
                    {
                        long v;
                        if (li.SubItems.Count > 2 && li.SubItems[1].Text.Length == 0 && sizes.TryGetValue(li.SubItems[2].Text, out v)) li.SubItems[1].Text = Analyzer.FormatSize(v);
                    }
                });
            });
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
            List<PackageFile> found = null;
            Run("Reading " + Path.GetFileName(folder.TrimEnd('\\')), delegate () { found = MsiProject.FilesFromFolder(folder); }, delegate
            {
                AddPackageFiles(found);
                if (name.Text.Length == 0) name.Text = Path.GetFileName(folder.TrimEnd('\\'));
                SuggestOutput(folder);
            });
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

        bool settingUninstall;

        void SetUninstall(string command, string hint)
        {
            settingUninstall = true;
            uninstall.Text = command ?? "";
            settingUninstall = false;
            uninstallHint.Text = hint ?? "";
            uninstallHint.Visible = !string.IsNullOrEmpty(hint);
        }

        void Clear()
        {
            msiNote.Visible = false;
            uninstallHint.Visible = false;
            items.Clear();
            RefreshFiles();
            shortcuts.Rows.Clear();
            name.Text = description.Text = icon.Text = install.Text = uninstall.Text = output.Text = "";
            version.Text = "1.0.0";
            upgrade.Text = Ui.NewGuid();
            hide.Checked = ignoreExit.Checked = uninstallOnUpgrade.Checked = false;
        }

        public override bool CanOpen(string p) { return Directory.Exists(p) || p.EndsWith(".pvproj", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase); }

        public override void Open(string p)
        {
            if (Directory.Exists(p)) { AddFolder(p); return; }
            if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                // The same setup again (from Recent, or a second right-click) keeps what was typed in the form.
                if (items.Count == 1 && string.Equals(items[0].Source, p, StringComparison.OrdinalIgnoreCase)) { Log("The form already holds " + Path.GetFileName(p) + "."); return; }
                WrapSetup(p);
                return;
            }
            LoadProject(p);
        }

        // A setup EXE from File Explorer: its silent switches are guessed first, like a hand-over from Analyze.
        void WrapSetup(string exe)
        {
            string file = Path.GetFileName(exe);
            Func<string, AppPackage> guess = Services.GuessPackage;
            AppPackage found = null;
            Run("Analyzing " + file, delegate ()
            {
                try { if (guess != null) found = guess(exe); }
                catch (Exception ex) { SafeLog("Could not read " + file + ": " + ex.Message); }
            }, delegate
            {
                string command = found == null ? null : found.InstallCommand;
                // A command without arguments is no guess: the form then starts with /S.
                PrefillWrap(exe, string.IsNullOrEmpty(MsiProject.ArgumentsAfter(command, file)) ? null : command, null);
            });
        }

        void ApplyBlueprint(Blueprint b, bool overwrite)
        {
            List<string> changed = new List<string>();
            BlueprintBar.Set(manufacturer, b.MsiManufacturer, overwrite, "manufacturer", changed);
            string folder = b.OutputFor(manufacturer.Text.Trim(), name.Text.Trim(), version.Text.Trim());
            if (folder != null && name.Text.Trim().Length > 0)
                BlueprintBar.Set(output, Path.Combine(folder, PackageDoc.SafeName((name.Text.Trim() + " " + version.Text.Trim()).Trim()) + ".msi"), overwrite, "MSI file", changed);
            ShowDone(BlueprintBar.Summary(b, changed), "");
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

        // Another page hands over a setup file (an EXE to wrap, or a script) with its commands.
        public override void Receive(Handoff h)
        {
            if (h == null) return;
            AppPackage pkg = h.Package;
            if (h.Action == HandoffActions.UninstallUpdate && pkg != null)
            {
                // The Sandbox found a better uninstall command. The form stays as it is, and the MSI must be built again.
                SetUninstall(pkg.UninstallCommand, "Uninstall command updated \u2014 build the MSI again.");
                Log("The uninstall command was updated from the Sandbox test. Build the MSI again so it carries the new command.");
                buildButton.Focus();
                return;
            }
            if (h.Action != HandoffActions.Prefill || pkg == null || pkg.SetupPath == null)
            {
                base.Receive(h);
                return;
            }
            string setup = pkg.SetupPath;
            if (MsiWrapRules.IsMsiFile(setup))
            {
                Clear();
                ShowMsiNote(setup);
                Log(Path.GetFileName(setup) + " is already an MSI, so it is not wrapped. Test it, package it for Intune or make an MST.");
                return;
            }
            Action finish = delegate
            {
                if (!string.IsNullOrEmpty(pkg.Name)) name.Text = pkg.Name;
                if (!string.IsNullOrEmpty(pkg.Publisher)) manufacturer.Text = pkg.Publisher;
                if (!string.IsNullOrEmpty(pkg.Version)) version.Text = MsiVersion(pkg.Version);
                if (!string.IsNullOrEmpty(pkg.IconPath)) icon.Text = pkg.IconPath;
                if (!string.IsNullOrEmpty(pkg.UninstallCommand)) uninstall.Text = pkg.UninstallCommand;
            };
            if (ScriptCompiler.IsScript(setup)) { PrefillScript(setup, pkg.Notes == "include-folder", pkg.Name); finish(); }
            else PrefillWrap(setup, pkg.InstallCommand, finish);
        }

        // From the analyzer: wrap a setup EXE in an MSI. The setup file is read off the window thread (it can be on a share),
        // then the form is filled in and after runs.
        void PrefillWrap(string exe, string silentArgs, Action after)
        {
            Clear();
            items.Add(new PackageFile(exe, Path.GetFileName(exe)));
            RefreshFiles();
            FileVersionInfo v = null;
            PeInfo wrapPe = null;
            string guessType = null;
            string file = Path.GetFileName(exe);
            Run("Reading " + file, delegate ()
            {
                try { v = FileVersionInfo.GetVersionInfo(exe); } catch (Exception) { }
                try { wrapPe = Analyzer.ReadPe(exe); } catch (Exception) { }
                try
                {
                    if (wrapPe != null && wrapPe.IsPe)
                    {
                        InstallerGuess g = Analyzer.GuessInstaller(exe, wrapPe);
                        guessType = g.Type;
                    }
                }
                catch (Exception) { }
            }, delegate
            {
                if (v != null)
                {
                    name.Text = string.IsNullOrEmpty(v.ProductName) ? Path.GetFileNameWithoutExtension(exe) : v.ProductName.Trim();
                    if (!string.IsNullOrEmpty(v.CompanyName)) manufacturer.Text = v.CompanyName.Trim();
                    version.Text = MsiVersion(v.ProductVersion ?? v.FileVersion);
                }
                else name.Text = Path.GetFileNameWithoutExtension(exe);
                // The handed-over command may hold the setup file itself ("setup.exe /S"); only its arguments go after [INSTALLDIR]setup.exe.
                string args = silentArgs == null ? "/S" : MsiProject.ArgumentsAfter(silentArgs, file);
                install.Text = args != null ? MsiProject.CommandFor(file, args) : silentArgs;
                location.SelectedIndex = 1;
                // The wrapper follows the installer: a 32-bit setup gives a 32-bit MSI.
                arch.SelectedIndex = MsiWrapRules.Is64Bit(wrapPe) ? 0 : 1;
                SuggestOutput(Path.GetDirectoryName(exe));
                Log("Wrapping " + file + ". Check the install command, and add the vendor's silent uninstall command so removing the MSI removes the app.");
                // A first guess from the installer type, shown at once and marked as a guess. "Find the uninstall command" proves it.
                string guessed = guessType == null ? null : SandboxFix.GuessForInstaller(guessType, file, name.Text);
                if (uninstall.Text.Trim().Length == 0 && guessed != null)
                    SetUninstall(guessed, "Guessed from the installer type (" + guessType + ") \u2014 test it. Use Find the uninstall command to read the real one in Windows Sandbox.");
                if (after != null) after();
            });
        }

        // --- find the uninstall command in Windows Sandbox ---

        // The setup EXE of the form: the one the install command starts, or the first EXE.
        PackageFile SetupExe()
        {
            foreach (PackageFile f in items)
                if (f.RelativePath != null && MsiProject.ArgumentsAfter(install.Text, f.RelativePath) != null && f.RelativePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return f;
            foreach (PackageFile f in items) if (f.RelativePath != null && f.RelativePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return f;
            return null;
        }

        void FindUninstall()
        {
            if (discoverWatch != null && !discoverWatch.IsFinished) { Log("The search is already running."); return; }
            PackageFile setup = SetupExe();
            if (setup == null || !File.Exists(setup.Source)) { Error(new InvalidOperationException("Add the setup EXE first. The uninstall command is read from what it installs.")); return; }
            string file = Path.GetFileName(setup.Source);
            string args = MsiProject.ArgumentsAfter(install.Text, setup.RelativePath);
            if (args == null) args = install.Text.Replace("[INSTALLDIR]", "").Trim();
            AppPackage p = new AppPackage();
            p.Name = name.Text;
            p.SourceFolder = Path.GetDirectoryName(setup.Source);
            p.SetupFile = file;
            p.InstallCommand = "\"" + file + "\"" + (args.Length > 0 && !args.StartsWith(file, StringComparison.OrdinalIgnoreCase) ? " " + args : "");
            if (install.Text.Trim().Length == 0) p.InstallCommand = "\"" + file + "\"";
            SandboxOptions o = SandboxOptions.FromSettings();
            o.Package = p;
            o.Discover = true;
            o.Uninstall = UninstallMode.None;
            SandboxFacts facts = null;
            SandboxRun prepared = null;
            SandboxStatus now = SandboxStatus.Ready;
            Run("Preparing the sandbox", delegate (IJob j)
            {
                facts = SandboxCheck.ReadFacts();
                now = SandboxCheck.Evaluate(facts);
                if (now != SandboxStatus.Ready) return;
                prepared = SandboxRunner.Prepare(o, null, j.Log);
            }, delegate ()
            {
                if (now != SandboxStatus.Ready || prepared == null)
                {
                    string copy;
                    ShowResult(ResultKind.Failed, "Windows Sandbox is not ready.", SandboxCheck.Explain(now, out copy));
                    return;
                }
                try { SandboxRunner.Start(prepared); }
                catch (Exception ex) { ShowFailed("Starting Windows Sandbox", ex); return; }
                if (discoverWatch != null) discoverWatch.Dispose();
                Log("Windows Sandbox is starting. It installs " + file + " once and reads what it adds. This can take a minute.");
                SandboxWatch watch = new SandboxWatch(prepared.ResultsFolder, o.TimeoutMinutes);
                discoverWatch = watch;
                discoverWork = BeginWork("Finding the uninstall command in Windows Sandbox: starting", delegate
                {
                    watch.Dispose();
                    OnUi(delegate { EndDiscover(); ShowResult(ResultKind.Info, "Cancelled: finding the uninstall command.", "PackVice stopped waiting. Close the Windows Sandbox window yourself if it is still open."); });
                });
                watch.Progress += delegate (SandboxLive l) { OnUi(delegate { Log("Find the uninstall command: " + l.Text + "..."); if (discoverWork != null) SetWork(discoverWork, "Finding the uninstall command in Windows Sandbox: " + l.Text.TrimEnd('.') + "...", -1); }); };
                watch.Finished += delegate (SandboxReport rep) { OnUi(delegate { if (discoverWork == null) return; EndDiscover(); Discovered(rep); }); };
                watch.Start();
            });
        }

        void OnUi(MethodInvoker m)
        {
            try
            {
                if (IsDisposed) return;
                if (IsHandleCreated) BeginInvoke(m);
            }
            catch (Exception) { }
        }

        Work discoverWork;

        void EndDiscover()
        {
            Work w = discoverWork;
            discoverWork = null;
            if (w != null) EndWork(w);
        }

        void Discovered(SandboxReport rep)
        {
            List<UninstallChoice> choices = SandboxFix.Choices(rep, false);
            if (choices.Count == 0)
            {
                string why = rep.ArpNew.Count == 0 ? "The setup added no uninstall entry." : "The new uninstall entries have no uninstall string PackVice can make silent.";
                Log("No uninstall command found. " + why + " Check the install command, or write the uninstall command yourself.");
                ShowResult(ResultKind.Failed, "No uninstall command found. " + why, "Check the install command, or write the uninstall command yourself.");
                return;
            }
            if (choices.Count == 1) { UseChoice(choices[0]); return; }
            ContextMenuStrip m = new ContextMenuStrip();
            if (Theme != null)
            {
                MenuRenderer mr = new MenuRenderer();
                mr.Theme = Theme;
                m.Renderer = mr;
                m.BackColor = Theme.Bg;
                m.ForeColor = Theme.Text;
            }
            foreach (UninstallChoice c in choices)
            {
                UninstallChoice pick = c;
                m.Items.Add(c.Label, null, delegate { UseChoice(pick); });
            }
            Log("The setup added " + choices.Count + " uninstall entries. Choose the one for the app.");
            ShowResult(ResultKind.Info, "The setup added " + choices.Count + " uninstall entries.", "Choose the one for the app from the list that opened under the button.");
            m.Show(findUninstall, new Point(0, findUninstall.Height));
        }

        void UseChoice(UninstallChoice c)
        {
            SetUninstall(c.Command, "From " + c.Label + " in Windows Sandbox. " + (c.Note ?? "") + " Test the MSI before you publish it.");
            ShowDone("The uninstall command is filled in.", "It comes from " + c.Label + " in Windows Sandbox. Build the MSI, then test it before you publish it.");
            Log("The uninstall command is now: " + c.Command);
        }

        // From the script page: install a script and run it.
        void PrefillScript(string script, bool includeFolder, string productName)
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
            PackageFile runsMsi = MsiWrapRules.MsiRunBy(p.Files, p.InstallCommand, p.UninstallCommand);
            if (runsMsi != null) { ShowMsiNote(runsMsi.Source); return; }
            try
            {
                MsiBuilder.Validate(p);
                if (outFile.Length == 0) throw new ArgumentException("Choose where to save the MSI.");
            }
            catch (Exception ex) { Error(ex); return; }
            Settings.Set("Manufacturer", p.Manufacturer);
            Run("Building " + Path.GetFileName(outFile), delegate ()
            {
                // The files can be on a share: they are checked here, off the window thread.
                foreach (PackageFile f in p.Files) if (!File.Exists(f.Source)) throw new FileNotFoundException("Missing file: " + f.Source + ". Add it again, or remove it from the list.");
                MsiBuilder.BuildFile(p, outFile, SafeLog);
            }, delegate ()
            {
                lastBuilt = outFile;
                Log("Built " + outFile);
                Log("Install: msiexec /i \"" + Path.GetFileName(outFile) + "\" /qn   Uninstall: msiexec /x \"" + Path.GetFileName(outFile) + "\" /qn");
                ShowDone("Built " + Path.GetFileName(outFile) + ".", "Test in Sandbox installs and uninstalls it in a clean Windows Sandbox and shows what the uninstall leaves behind.",
                    new ResultAction("Test in Sandbox", Glyph.Sandbox, delegate { TestBuilt(); }),
                    new ResultAction("Analyze", Glyph.Search, delegate { Go(PageIds.Analyze, Handoff.ForPath(outFile)); }),
                    OpenFolderAction(outFile, "Open folder"));
            });
        }

        string lastBuilt;

        // Hands the MSI built last (or the MSI in Output) to Test in Sandbox. A fix for the uninstall comes back here.
        void TestBuilt()
        {
            string msi = lastBuilt;
            if (string.IsNullOrEmpty(msi) || !File.Exists(msi)) msi = output.Text.Trim().Trim('"');
            if (string.IsNullOrEmpty(msi) || !File.Exists(msi))
            {
                PackageFile setup = MsiWrapRules.SoleSetup(items);
                if (setup != null && File.Exists(setup.Source))
                {
                    int pick = Dlg.Choose(FindForm(), AppInfo.Name, "The MSI is not built yet.\r\n\r\nTest " + setup.RelativePath + " as it is in Windows Sandbox, or build the MSI first?", "Test " + setup.RelativePath, "Build the MSI first");
                    if (pick == 0) TestSetup(setup);
                    return;
                }
                ShowResult(ResultKind.Info, "Build the MSI first. Test in Sandbox then installs and uninstalls it in a clean Windows Sandbox.", "");
                return;
            }
            AppPackage pkg = null;
            Run("Reading " + Path.GetFileName(msi), delegate ()
            {
                pkg = Services.GuessPackage != null ? Services.GuessPackage(msi) : null;
            }, delegate
            {
                if (pkg == null)
                {
                    pkg = new AppPackage();
                    pkg.SourceFolder = Path.GetDirectoryName(Path.GetFullPath(msi));
                    pkg.SetupFile = Path.GetFileName(msi);
                    pkg.InstallCommand = "msiexec /i \"" + pkg.SetupFile + "\" /qn /norestart";
                }
                if (!Go(PageIds.Sandbox, Handoff.ForPackage(HandoffActions.Test, pkg))) Log("Test in Sandbox is not available in this build.");
            });
        }

        void TestSetup(PackageFile setup)
        {
            string cmd = install.Text;
            AppPackage pkg = null;
            Run("Reading " + setup.RelativePath, delegate () { pkg = MsiWrapRules.PackageForSetup(setup, cmd, Services.GuessPackage); }, delegate
            {
                if (!Go(PageIds.Sandbox, Handoff.ForPackage(HandoffActions.Test, pkg))) Log("Test in Sandbox is not available in this build.");
            });
        }

        void TestMsiFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            TestSetup(new PackageFile(path, Path.GetFileName(path)));
        }

        void MsiToIntune(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            AppPackage pkg = null;
            Run("Reading " + Path.GetFileName(path), delegate () { pkg = MsiWrapRules.PackageForSetup(new PackageFile(path, Path.GetFileName(path)), null, Services.GuessPackage); }, delegate
            {
                Go(PageIds.IntunePackage, Handoff.ForPackage(HandoffActions.Prefill, pkg));
            });
        }

        void ShowMsiNote(string path)
        {
            msiNotePath = path;
            msiNote.Visible = true;
        }

        // Run selected on install: not for an MSI, which cannot be started from inside an MSI.
        void RunSelected()
        {
            PackageFile f = Selected();
            if (f == null) return;
            if (MsiWrapRules.IsMsiFile(f.RelativePath)) { ShowMsiNote(f.Source); return; }
            install.Text = MsiProject.CommandFor(f.RelativePath, "");
        }

        void SaveProject()
        {
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "PackVice project (*.pvproj)|*.pvproj";
                d.FileName = (name.Text.Length > 0 ? Regex.Replace(name.Text, @"[\\/:*?""<>|]", "") : "project") + ".pvproj";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                MsiProject project = Gather();
                string target = d.FileName;
                Run("Saving " + Path.GetFileName(target), delegate ()
                {
                    using (FileStream fs = File.Create(target)) new XmlSerializer(typeof(MsiProject)).Serialize(fs, project);
                }, delegate
                {
                    Log("Saved project " + target);
                    ShowDone("Saved the project " + Path.GetFileName(target) + ".", target, OpenFolderAction(target, "Show the file"));
                });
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
            MsiProject loaded = null;
            Run("Reading " + Path.GetFileName(path), delegate ()
            {
                using (FileStream fs = File.OpenRead(path)) loaded = (MsiProject)new XmlSerializer(typeof(MsiProject)).Deserialize(fs);
            }, delegate
            {
                ShowProject(loaded);
                Log("Loaded project " + path + ". Raise the version before you build an update.");
            });
        }
    }
}
