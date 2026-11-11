using System;
using System.IO;
using System.Windows.Forms;

namespace PackVice
{
    public class AnalyzePage : Page
    {
        readonly TextBox path = Ui.Text("");
        readonly TextBox report = Ui.Report();
        Button toEditor, toWrap, toIntune, toResources;
        InstallerGuess lastGuess;

        public override string Title { get { return "Analyze"; } }
        public override string Hint { get { return "Find the installer type, silent switches, MSI codes and detection details for an EXE or MSI."; } }

        public AnalyzePage()
        {
            FieldGrid g = new FieldGrid();
            g.Add("File", path, Ui.Row(Ui.BrowseFile(path, "Installers and programs|*.exe;*.msi;*.dll|All files|*.*", false), Ui.Primary("Analyze", delegate { Analyze(); })));
            toEditor = Ui.Button("Open in MSI editor", delegate { Host.Show(Host.Editor); Host.Editor.Open(path.Text); });
            toWrap = Ui.Button("Wrap EXE in MSI", delegate { WrapInMsi(); });
            toIntune = Ui.Button("Package for Intune", delegate { Host.Show(Host.Intune); Host.Intune.PrefillSetup(path.Text); });
            toResources = Ui.Button("Edit version and icon", delegate { Host.Show(Host.Resources); Host.Resources.Open(path.Text); });
            Button copy = Ui.Button("Copy report", delegate { if (report.TextLength > 0) Clipboard.SetText(report.Text); });
            g.Full(Ui.Row(toEditor, toWrap, toIntune, toResources, copy));
            SetActions(null);

            Panel reportHost = new Panel();
            reportHost.Dock = DockStyle.Fill;
            reportHost.Padding = new Padding(0, 6, 0, 0);
            reportHost.Controls.Add(report);
            Controls.Add(reportHost);
            Controls.Add(g);
            AutoScroll = false;
            path.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Analyze(); } };
        }

        void SetActions(string ext)
        {
            toEditor.Enabled = ext == ".msi";
            toWrap.Enabled = ext == ".exe";
            toIntune.Enabled = ext == ".exe" || ext == ".msi";
            toResources.Enabled = ext == ".exe" || ext == ".dll";
        }

        public override bool CanOpen(string p) { return File.Exists(p); }

        public override void Open(string p)
        {
            path.Text = p;
            Analyze();
        }

        void Analyze()
        {
            string p = path.Text.Trim().Trim('"');
            if (!File.Exists(p)) { Error(new FileNotFoundException("Choose a file to analyze.")); return; }
            string text = null;
            InstallerGuess guess = null;
            Run("Analyzing " + Path.GetFileName(p), delegate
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
                SetActions(Path.GetExtension(p).ToLowerInvariant());
                Log("Analyzed " + Path.GetFileName(p));
            });
        }

        void WrapInMsi()
        {
            string p = path.Text.Trim();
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
            Host.Show(Host.Builder);
            Host.Builder.PrefillWrap(p, install);
        }
    }
}
