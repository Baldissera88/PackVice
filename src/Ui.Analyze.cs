using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace PackVice
{
    public class AnalyzePage : ToolPage
    {
        readonly TextBox path = Ui.Text("");
        readonly CodePanel report = new CodePanel();
        FlatButton toEditor, toWrap, toIntune, toResources, compare, check, sandbox, psadt, library, copy, toSign;
        FlatButton analyzeButton;
        InstallerGuess lastGuess;
        string analyzed;

        public override string Id { get { return PageIds.Analyze; } }
        public override string Title { get { return "Analyze"; } }
        public override string Hint { get { return "Find the installer type, silent switches, MSI codes and detection details, or what is in an MSIX package."; } }

        public AnalyzePage()
        {
            analyzeButton = Parts.Head("Analyze", Glyph.Search, delegate { Analyze(); });
            AddHeadButton(analyzeButton);

            FieldGrid g = Parts.Grid();
            g.Add("File", path, Ui.BrowseFile(path, "Installers and programs|*.exe;*.msi;*.dll;*.msix;*.appx|All files|*.*", false));

            toEditor = Parts.Side("Open in MSI editor", Glyph.Rows, delegate { Go(PageIds.MsiEditor, Handoff.ForPath(path.Text)); });
            compare = Parts.Side("Compare with...", Glyph.Merge, delegate { CompareWith(); });
            check = Parts.Side("Check this MSI", Glyph.Check, delegate { Go(PageIds.MsiCompare, Handoff.ForPaths(HandoffActions.Check, new string[] { Full() })); });
            toWrap = Parts.Side("Wrap EXE in MSI", Glyph.Build, delegate { WrapInMsi(); });
            toIntune = Parts.Side("Package for Intune", Glyph.Package, delegate { PackageForIntune(); });
            toResources = Parts.Side("Edit version and icon", Glyph.Image, delegate { Go(PageIds.Resources, Handoff.ForPath(path.Text)); });
            sandbox = Parts.Side("Test in Sandbox", Glyph.Sandbox, delegate { Hand(PageIds.Sandbox, HandoffActions.Test); });
            psadt = Parts.Side("PSADT package", Glyph.Toolkit, delegate { Hand(PageIds.Psadt, HandoffActions.Prefill); });
            library = Parts.Side("Save to library", Glyph.Library, delegate { Hand(PageIds.Library, HandoffActions.SaveToLibrary); });
            toSign = Parts.Side("Sign this package", Glyph.Shield, delegate { Go(PageIds.Sign, Handoff.ForPath(Full())); });
            copy = Parts.Side("Copy report", Glyph.Copy, delegate { CopyReport(); });
            Control buttons = Parts.Wrap(toEditor, compare, check, toWrap, toIntune, toResources, sandbox, psadt, library, toSign, copy);
            SetActions(null);

            Card top = Parts.CardOf(null, g, buttons);
            top.Dock = DockStyle.Top;
            report.Dock = DockStyle.Fill;
            Panel reportHost = new Panel();
            reportHost.Dock = DockStyle.Fill;
            reportHost.Padding = new Padding(0, Dpi.S(12), 0, 0);
            reportHost.Controls.Add(report);
            Body.AutoScroll = false;
            Body.Controls.Add(reportHost);
            Body.Controls.Add(top);
            path.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Analyze(); } };
        }

        string Full()
        {
            string p = Parts.Clean(path.Text);
            try { return Path.GetFullPath(p); }
            catch (Exception) { return p; }
        }

        void SetActions(string ext)
        {
            bool package = ext == ".msix" || ext == ".appx";
            bool any = ext != null && !package;
            toSign.Enabled = package;
            toSign.Visible = package;
            toEditor.Enabled = ext == ".msi";
            compare.Enabled = ext == ".msi";
            check.Enabled = ext == ".msi";
            toWrap.Enabled = ext == ".exe";
            toIntune.Enabled = ext == ".exe" || ext == ".msi";
            toResources.Enabled = ext == ".exe" || ext == ".dll";
            sandbox.Enabled = any && ext != ".dll";
            psadt.Enabled = any && ext != ".dll";
            library.Enabled = any && ext != ".dll";
            copy.Enabled = report.Text.Length > 0;
            foreach (FlatButton b in new FlatButton[] { toEditor, compare, check, toWrap, toIntune, toResources, sandbox, psadt, library, toSign, copy }) b.Invalidate();
        }

        public override bool CanOpen(string p) { return File.Exists(p); }

        public override void Open(string p)
        {
            path.Text = p;
            Analyze();
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Analyze the file", "Read the file in the box", delegate { Analyze(); }));
            bool ready = analyzed != null;
            string ext = ready ? Path.GetExtension(analyzed).ToLowerInvariant() : null;
            PageCommand c;
            c = new PageCommand("Compare with another MSI", "Compare this MSI with a second one", delegate { CompareWith(); });
            c.Enabled = ext == ".msi";
            l.Add(c);
            c = new PageCommand("Check this MSI", "Run the deployment checks on this MSI", delegate { Go(PageIds.MsiCompare, Handoff.ForPaths(HandoffActions.Check, new string[] { analyzed })); });
            c.Enabled = ext == ".msi";
            l.Add(c);
            c = new PageCommand("Test in Sandbox", "Install the analyzed file in Windows Sandbox", delegate { Hand(PageIds.Sandbox, HandoffActions.Test); });
            c.Enabled = ready && !MsixReader.IsPackage(analyzed);
            l.Add(c);
            c = new PageCommand("PSADT package", "Make a PSADT package from the analyzed file", delegate { Hand(PageIds.Psadt, HandoffActions.Prefill); });
            c.Enabled = ready && !MsixReader.IsPackage(analyzed);
            l.Add(c);
            c = new PageCommand("Save to library", "Keep the analyzed file as an app in the library", delegate { Hand(PageIds.Library, HandoffActions.SaveToLibrary); });
            c.Enabled = ready && !MsixReader.IsPackage(analyzed);
            l.Add(c);
            c = new PageCommand("Package for Intune", "Open the Intune package page with this file", delegate { PackageForIntune(); });
            c.Enabled = ext == ".exe" || ext == ".msi";
            l.Add(c);
            c = new PageCommand("Copy report", "Copy the report text", delegate { CopyReport(); });
            c.Enabled = report.Text.Length > 0;
            l.Add(c);
            return l;
        }

        void CopyReport()
        {
            if (report.Text.Length > 0) Menus.Copy(report.Text);
        }

        void Analyze()
        {
            string p = Parts.Clean(path.Text);
            if (!File.Exists(p)) { Error(new FileNotFoundException("Choose a file to analyze.")); return; }
            string text = null;
            InstallerGuess guess = null;
            Run("Analyzing " + Path.GetFileName(p), delegate ()
            {
                text = Analyzer.Describe(p);
                if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    PeInfo pe = Analyzer.ReadPe(p);
                    if (pe.IsPe) guess = Analyzer.GuessInstaller(p, pe);
                }
            }, delegate
            {
                report.Text = text;
                lastGuess = guess;
                analyzed = Path.GetFullPath(p);
                SetActions(Path.GetExtension(p).ToLowerInvariant());
                Usage.Count(UsageCounters.AnalyzeFile);
                Log("Analyzed " + Path.GetFileName(p));
                ShowDone("Analyzed " + Path.GetFileName(p) + ".", "The report is below. Use the buttons at the top to carry on with this file.");
            });
        }

        // Made-up result for screenshots.
        public override void Shot(ShotRequest r)
        {
            if (r != null && r.Select == "msix")
            {
                ShotMsix();
                return;
            }
            path.Text = @"C:\Packages\Example Notes\ExampleNotes-Setup.exe";
            report.Text = "ExampleNotes-Setup.exe\r\n----------------------\r\nSize:            48.2 MB\r\nSHA256:          9F2C41A0E3B7D5C8A1F60B2D4E7C93A5B8D1F0E2C4A6B8D0F1E3C5A7B9D2F4E6\r\n\r\n" +
                "Product name:    Example Notes\r\nCompany:         Example Software\r\nProduct version: 4.2.1\r\n\r\nArchitecture:    x64\r\nSigned:          Yes\r\n\r\n" +
                "Installer type:  Inno Setup  (high confidence)\r\n\r\nSilent install:\r\n  ExampleNotes-Setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-\r\n\r\n" +
                "Silent uninstall:\r\n  \"C:\\Program Files\\<App>\\unins000.exe\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART\r\n";
            analyzed = path.Text;
            SetActions(".exe");
            if (r != null && r.Select == "busy") ShotBusy(analyzeButton, "Analyzing ExampleNotes-Setup.exe", -1);
            else if (r != null && r.Select == "done") ShowDone("Analyzed ExampleNotes-Setup.exe.", "The report is below. Use the buttons at the top to carry on with this file.");
        }

        void ShotMsix()
        {
            path.Text = @"C:\Packages\Example Notes 4.2.1.0.msix";
            report.Text = "Example Notes 4.2.1.0.msix\r\n--------------------------\r\nSize:            21.7 MB\r\nSHA256:          3B7A10C4E9D2F5A8C1B6E0D7F4A2C9E5B8D1F6A3C0E7B4D9F2A5C8E1B6D3F0A7\r\n\r\n" +
                "Display name:    Example Notes\r\nPublisher name:  Example Software\r\nPackage name:    ExampleNotes\r\nVersion:         4.2.1.0\r\nPublisher:       CN=Example Software, C=DK\r\n" +
                "Architecture:    x64\r\nMinimum Windows: 10.0.17763.0\r\nContent:         12 files, 54.0 MB\r\n\r\nCapabilities:    runFullTrust\r\n\r\nApps:\r\n  ExampleNotes: VFS\\ProgramFilesX64\\Example Notes\\notes.exe\r\n\r\n" +
                "Signature:       Not signed. Windows installs only signed packages. Sign it on the Sign page.\r\n";
            analyzed = path.Text;
            report.Box.Select(0, 0);
            SetActions(".msix");
        }

        // The package for the next page: what the guess gives, or the bare file.
        AppPackage MakePackage()
        {
            string p = analyzed ?? Full();
            AppPackage pkg = null;
            Func<string, AppPackage> guess = Services.GuessPackage;
            if (guess != null)
            {
                try { pkg = guess(p); }
                catch (Exception ex) { Log("Could not read " + Path.GetFileName(p) + " for the package: " + ex.Message); }
            }
            if (pkg == null)
            {
                pkg = new AppPackage();
                pkg.SourceFolder = Path.GetDirectoryName(p);
                pkg.SetupFile = Path.GetFileName(p);
            }
            return pkg;
        }

        void Hand(string pageId, string action)
        {
            if (analyzed == null) return;
            if (!Go(pageId, Handoff.ForPackage(action, MakePackage()))) Log("That page is not available in this build.");
        }

        void CompareWith()
        {
            if (analyzed == null) return;
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "Choose the MSI to compare " + Path.GetFileName(analyzed) + " with";
                d.Filter = "Windows Installer (*.msi)|*.msi";
                d.InitialDirectory = Path.GetDirectoryName(analyzed);
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                Go(PageIds.MsiCompare, Handoff.ForPaths(HandoffActions.Compare, new string[] { analyzed, d.FileName }));
            }
        }

        void WrapInMsi()
        {
            string p = Full();
            if (!File.Exists(p)) return;
            string install = null;
            if (lastGuess != null && lastGuess.SilentInstall != null && !lastGuess.SilentInstall.StartsWith("Try"))
            {
                string first = lastGuess.SilentInstall.Split(new string[] { "\r\n" }, StringSplitOptions.None)[0];
                int cut = first.IndexOf("   (");
                if (cut > 0) first = first.Substring(0, cut);
                string exe = Path.GetFileName(p);
                if (first.StartsWith(exe)) install = first.Substring(exe.Length).Trim();
            }
            AppPackage pkg = new AppPackage();
            pkg.SourceFolder = Path.GetDirectoryName(p);
            pkg.SetupFile = Path.GetFileName(p);
            pkg.InstallCommand = install;
            Go(PageIds.BuildMsi, Handoff.ForPackage(HandoffActions.Prefill, pkg));
        }

        void PackageForIntune()
        {
            string p = Full();
            if (!File.Exists(p)) return;
            Go(PageIds.IntunePackage, Handoff.ForPackage(HandoffActions.Prefill, MakePackage()));
        }
    }
}
