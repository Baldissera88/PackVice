using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace PackVice
{
    public class IntunePage : ToolPage
    {
        readonly TextBox source = Ui.Text("");
        readonly TextBox setup = Ui.Text("");
        readonly TextBox outFolder = Ui.Text("");
        readonly TextBox package = Ui.Text("");
        readonly TextBox extractTo = Ui.Text("");
        readonly TextBox install = Ui.Text("");
        readonly TextBox uninstall = Ui.Text("");
        readonly TextBox productCode = Ui.Text("");
        readonly TextBox detectFile = Ui.Text("");
        // The package this page was prefilled with, so Test, Publish and Save to library hand over everything it knew.
        AppPackage package0;
        string madePackage;

        public override string Id { get { return PageIds.IntunePackage; } }
        public override string Title { get { return "Intune package"; } }
        public override string Hint { get { return "Create .intunewin files for Win32 apps, or open one to see what is inside."; } }

        public IntunePage()
        {
            AddHeadButton(Parts.Head("Create package", Glyph.Package, delegate { Create(); }));

            PageStack stack = new PageStack();
            FieldGrid g = Parts.Grid();
            g.Add("Source folder", source, Ui.BrowseFolder(source));
            g.Add("Setup file", setup, Ui.Button("Browse...", delegate { PickSetup(); }));
            g.Add("Output folder", outFolder, Ui.BrowseFolder(outFolder));
            g.Note("Same format as Microsoft's Win32 Content Prep Tool. Keep only what the setup needs in the source folder, since everything in it is packaged.");
            stack.Add(new Card("Create .intunewin", g));

            FieldGrid a = Parts.Grid();
            a.Add("Blueprint", new BlueprintBar(ApplyBlueprint));
            a.Add("Install command", install);
            a.Add("Uninstall command", uninstall);
            a.Add("MSI product code", productCode);
            a.Add("Detection file", detectFile, Ui.BrowseFile(detectFile, "All files|*.*", false));
            a.Note("PackVice fills these from the setup file. Check them before you publish or test. The detection rule is the product code, or a file that the install creates. Install behavior is System, restart behavior is based on return codes.");
            Control next = Parts.Wrap(
                Parts.Side("Test in Sandbox", Glyph.Sandbox, delegate { Hand(PageIds.Sandbox, HandoffActions.Test); }),
                Parts.Side("Publish to Intune", Glyph.Cloud, delegate { Hand(PageIds.Publish, HandoffActions.PublishNew); }),
                Parts.Side("Save to library", Glyph.Library, delegate { Hand(PageIds.Library, HandoffActions.SaveToLibrary); }));
            stack.Add(Parts.CardOf("App settings", a, next));

            FieldGrid o = Parts.Grid();
            o.Add(".intunewin file", package, Ui.BrowseFile(package, "Intune packages (*.intunewin)|*.intunewin", false));
            o.Add("Extract to", extractTo, Ui.BrowseFolder(extractTo));
            o.Full(Ui.Row(Ui.Button("Extract", delegate { Extract(); })));
            stack.Add(new Card("Open .intunewin", o));
            Body.Controls.Add(stack);
            source.TextChanged += delegate { if (outFolder.Text.Length == 0 && Directory.Exists(source.Text)) outFolder.Text = Path.GetDirectoryName(source.Text.TrimEnd('\\', '/')) ?? ""; };
            setup.Leave += delegate { if (install.Text.Length == 0) FillFromSetup(); };
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Create .intunewin", "Make the package from the source folder", delegate { Create(); }));
            l.Add(new PageCommand("Extract .intunewin", "Unpack the file in the box", delegate { Extract(); }));
            PageCommand c = new PageCommand("Test in Sandbox", "Test this package in Windows Sandbox", delegate { Hand(PageIds.Sandbox, HandoffActions.Test); });
            c.Enabled = SetupPath() != null || madePackage != null;
            l.Add(c);
            c = new PageCommand("Publish to Intune", "Publish this package as a new Win32 app", delegate { Hand(PageIds.Publish, HandoffActions.PublishNew); });
            c.Enabled = SetupPath() != null || madePackage != null;
            l.Add(c);
            c = new PageCommand("Save to library", "Keep this package in the library", delegate { Hand(PageIds.Library, HandoffActions.SaveToLibrary); });
            c.Enabled = SetupPath() != null || madePackage != null;
            l.Add(c);
            return l;
        }

        public override void Shot(ShotRequest r)
        {
            source.Text = @"C:\Packages\Example Notes";
            setup.Text = "ExampleNotes-Setup.exe";
            outFolder.Text = @"C:\Packages\Intune";
            install.Text = "ExampleNotes-Setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-";
            uninstall.Text = "\"C:\\Program Files\\Example Notes\\unins000.exe\" /VERYSILENT /NORESTART";
            detectFile.Text = @"C:\Program Files\Example Notes\notes.exe";
            if (r != null && r.Select == "busy") ShotBusy(HeadButton("Create package"), "Creating the Intune package", -1);
            else if (r != null && r.Select == "done")
                ShowDone("Made ExampleNotes-Setup.intunewin.", "Upload it as a Windows app (Win32) in Intune, or let PackVice publish it.", new ResultAction("Open folder", Glyph.Folder, null), new ResultAction("Publish to Intune", Glyph.Cloud, null));
        }

        public override bool CanOpen(string p) { return p.EndsWith(".intunewin", StringComparison.OrdinalIgnoreCase); }

        public override void Open(string p)
        {
            // A folder or a setup file is something to package; anything else is an .intunewin to look into.
            if (Directory.Exists(p)) { StartFrom(p, null); return; }
            if (!p.EndsWith(".intunewin", StringComparison.OrdinalIgnoreCase) && ShellMenu.CanTake(Id, p, false) && File.Exists(p))
            {
                StartFrom(Path.GetDirectoryName(Path.GetFullPath(p)), p);
                return;
            }
            package.Text = p;
            extractTo.Text = Path.Combine(Path.GetDirectoryName(p), Path.GetFileNameWithoutExtension(p) + "-extracted");
        }

        // The create card starts over with this source folder, and with the setup file when there is one.
        void StartFrom(string folder, string setupPath)
        {
            // The same setup or folder again (from Recent, or a second right-click) keeps what was typed in the form.
            string sameFolder = setupPath != null ? Path.GetDirectoryName(Path.GetFullPath(setupPath)) : Path.GetFullPath(folder);
            if (string.Equals(source.Text, sameFolder, StringComparison.OrdinalIgnoreCase)
                && (setupPath == null || string.Equals(setup.Text, Path.GetFileName(setupPath), StringComparison.OrdinalIgnoreCase)))
            {
                Log("The form already holds " + sameFolder + ".");
                return;
            }
            package0 = null;
            madePackage = null;
            install.Text = uninstall.Text = productCode.Text = detectFile.Text = setup.Text = "";
            if (setupPath != null)
            {
                PrefillSetup(setupPath);
                FillFromSetup();
                return;
            }
            string full = Path.GetFullPath(folder);
            source.Text = full;
            outFolder.Text = Path.Combine(Path.GetDirectoryName(full.TrimEnd('\\', '/')) ?? full, "Intune");
            Log("Choose the setup file in " + full + ".");
        }

        public override void Receive(Handoff h)
        {
            if (h == null) return;
            if (h.Action == HandoffActions.Prefill && h.Package != null)
            {
                package0 = h.Package.Clone();
                string setupPath = package0.SetupPath;
                if (setupPath != null) PrefillSetup(setupPath);
                ShowPackage(package0);
                return;
            }
            base.Receive(h);
        }

        void PrefillSetup(string setupPath)
        {
            source.Text = Path.GetDirectoryName(Path.GetFullPath(setupPath));
            setup.Text = Path.GetFileName(setupPath);
            outFolder.Text = Path.Combine(Path.GetDirectoryName(source.Text.TrimEnd('\\', '/')) ?? source.Text, "Intune");
            Log("Check that " + source.Text + " holds only the files the setup needs before you create the package.");
        }

        void ApplyBlueprint(Blueprint b, bool overwrite)
        {
            AppPackage p = Collect();
            List<string> changed = b.Apply(p, overwrite);
            package0 = p;
            if (changed.Contains("detection rule"))
            {
                // The rule is the product code now, so the file is not added to it again.
                productCode.Text = p.ProductCode;
                detectFile.Text = "";
            }
            BlueprintBar.Set(outFolder, b.OutputFor(p.Publisher, p.Name, p.Version), overwrite, "output folder", changed);
            BlueprintBar.Remember(p.LibraryAppId, b);
            ShowDone(BlueprintBar.Summary(b, changed), "");
        }

        // The commands and the detection of a package go into the fields.
        void ShowPackage(AppPackage p)
        {
            install.Text = p.InstallCommand ?? "";
            uninstall.Text = p.UninstallCommand ?? "";
            productCode.Text = "";
            detectFile.Text = "";
            foreach (AppRule r in p.Detection)
            {
                if (r.Kind == RuleKind.MsiProductCode && string.IsNullOrEmpty(productCode.Text)) productCode.Text = r.ProductCode ?? "";
                else if (r.Kind == RuleKind.File && string.IsNullOrEmpty(detectFile.Text) && r.FileCheck == FileCheck.Exists)
                    detectFile.Text = (r.Path ?? "").TrimEnd('\\') + "\\" + (r.FileOrFolder ?? "");
            }
            if (p.IsMsi && productCode.Text.Length == 0 && !string.IsNullOrEmpty(p.ProductCode)) productCode.Text = p.ProductCode;
        }

        string SetupPath()
        {
            string src = Parts.Clean(source.Text), su = Parts.Clean(setup.Text);
            if (src.Length == 0 || su.Length == 0) return null;
            return Path.Combine(src, su);
        }

        // Fills the commands from the guess for the setup file.
        void FillFromSetup()
        {
            string sp = SetupPath();
            Func<string, AppPackage> guess = Services.GuessPackage;
            if (sp == null || guess == null) return;
            AppPackage found = null;
            // The setup file can be big and on a share: it is read off the window thread.
            Run("Reading " + Path.GetFileName(sp), delegate ()
            {
                if (!File.Exists(sp)) return;
                try { found = guess(sp); }
                catch (Exception ex) { SafeLog("Could not read " + Path.GetFileName(sp) + ": " + ex.Message); }
            }, delegate
            {
                if (found == null) return;
                package0 = found;
                ShowPackage(package0);
            });
        }

        // The package of the page: what it was prefilled with, changed by what is in the fields now.
        AppPackage Collect()
        {
            string sp = SetupPath();
            AppPackage p = package0 != null ? package0.Clone() : new AppPackage();
            if (sp != null)
            {
                p.SourceFolder = Parts.Clean(source.Text);
                p.SetupFile = Parts.Clean(setup.Text);
            }
            p.InstallCommand = install.Text.Trim().Length == 0 ? null : install.Text.Trim();
            p.UninstallCommand = uninstall.Text.Trim().Length == 0 ? null : uninstall.Text.Trim();
            List<AppRule> rules = new List<AppRule>();
            string code = productCode.Text.Trim();
            if (code.Length > 0) { rules.Add(AppRule.MsiCode(code)); p.IsMsi = true; p.ProductCode = code; }
            string df = Parts.Clean(detectFile.Text);
            if (df.Length > 0)
            {
                AppRule f = new AppRule();
                f.Kind = RuleKind.File;
                f.FileCheck = FileCheck.Exists;
                int cut = df.LastIndexOfAny(new char[] { '\\', '/' });
                f.Path = cut > 0 ? df.Substring(0, cut) : "";
                f.FileOrFolder = cut >= 0 ? df.Substring(cut + 1) : df;
                rules.Add(f);
            }
            if (rules.Count > 0) p.Detection = rules;
            if (madePackage != null && File.Exists(madePackage)) p.IntuneWinPath = madePackage;
            return p;
        }

        void Hand(string pageId, string action)
        {
            AppPackage p = Collect();
            if (p.SetupPath == null && p.IntuneWinPath == null) { Error(new ArgumentException("Choose the source folder and the setup file first.")); return; }
            if (!Go(pageId, Handoff.ForPackage(action, p))) Log("That page is not available in this build.");
        }

        void PickSetup()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Setup files|*.exe;*.msi;*.ps1;*.cmd;*.bat|All files|*.*";
                if (Directory.Exists(source.Text)) d.InitialDirectory = source.Text;
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                string dir = Path.GetDirectoryName(d.FileName);
                if (source.Text.Length == 0 || !Directory.Exists(source.Text)) source.Text = dir;
                string root = Path.GetFullPath(source.Text).TrimEnd('\\', '/') + Path.DirectorySeparatorChar;
                if (!d.FileName.StartsWith(root, StringComparison.OrdinalIgnoreCase)) { Error(new ArgumentException("The setup file must be inside the source folder.")); return; }
                setup.Text = d.FileName.Substring(root.Length);
                FillFromSetup();
            }
        }

        void Create()
        {
            string src = source.Text.Trim().Trim('"');
            string su = setup.Text.Trim().Trim('"');
            string of = outFolder.Text.Trim().Trim('"');
            if (!Directory.Exists(src)) { Error(new DirectoryNotFoundException("Choose the source folder.")); return; }
            if (su.Length == 0) { Error(new ArgumentException("Choose the setup file.")); return; }
            if (of.Length == 0) { Error(new ArgumentException("Choose the output folder.")); return; }
            if (install.Text.Length == 0) FillFromSetup();
            string result = null;
            Run("Creating the Intune package", delegate () { result = IntuneWin.Create(src, su, of, SafeLog); }, delegate ()
            {
                madePackage = result;
                Usage.Count(UsageCounters.IntuneWinCreate);
                Log("Upload " + result + " as a Windows app (Win32) in Intune.");
                ShowDone("Made " + Path.GetFileName(result) + ".", "Upload it as a Windows app (Win32) in Intune, or let PackVice publish it.", OpenFolderAction(result, "Open folder"), new ResultAction("Publish to Intune", Glyph.Cloud, delegate { Hand(PageIds.Publish, HandoffActions.PublishNew); }));
            });
        }

        void Extract()
        {
            string p = package.Text.Trim().Trim('"');
            string o = extractTo.Text.Trim().Trim('"');
            if (!File.Exists(p)) { Error(new FileNotFoundException("Choose a .intunewin file.")); return; }
            if (o.Length == 0) o = extractTo.Text = Path.Combine(Path.GetDirectoryName(p), Path.GetFileNameWithoutExtension(p) + "-extracted");
            Run("Extracting " + Path.GetFileName(p), delegate () { IntuneWin.Extract(p, o, SafeLog); }, delegate
            {
                ShowDone("Extracted " + Path.GetFileName(p) + ".", "The files are in " + o + ".", OpenFolderAction(o, "Open folder"));
            });
        }
    }
}
