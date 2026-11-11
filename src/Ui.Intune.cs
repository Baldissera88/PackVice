using System;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace PackVice
{
    public class IntunePage : Page
    {
        readonly TextBox source = Ui.Text("");
        readonly TextBox setup = Ui.Text("");
        readonly TextBox outFolder = Ui.Text("");
        readonly TextBox package = Ui.Text("");
        readonly TextBox extractTo = Ui.Text("");
        readonly TextBox commands = Ui.Report();

        public override string Title { get { return "Intune package"; } }
        public override string Hint { get { return "Create .intunewin files for Win32 apps, or open one to see what is inside."; } }

        public IntunePage()
        {
            FieldGrid g = new FieldGrid();
            g.Heading("Create .intunewin");
            g.Add("Source folder", source, Ui.BrowseFolder(source));
            g.Add("Setup file", setup, Ui.Button("Browse...", delegate { PickSetup(); }));
            g.Add("Output folder", outFolder, Ui.BrowseFolder(outFolder));
            g.Full(Ui.Row(Ui.Primary("Create package", delegate { Create(); })));
            g.Note("Same format as Microsoft's Win32 Content Prep Tool. Keep only what the setup needs in the source folder, since everything in it is packaged.");

            g.Heading("Open .intunewin");
            g.Add(".intunewin file", package, Ui.BrowseFile(package, "Intune packages (*.intunewin)|*.intunewin", false));
            g.Add("Extract to", extractTo, Ui.BrowseFolder(extractTo));
            g.Full(Ui.Row(Ui.Button("Extract", delegate { Extract(); })));

            g.Heading("Commands for the Intune app");
            commands.Height = 190;
            commands.Dock = DockStyle.None;
            g.Full(commands);
            commands.Dock = DockStyle.Fill;
            Controls.Add(g);
            source.TextChanged += delegate { if (outFolder.Text.Length == 0 && Directory.Exists(source.Text)) outFolder.Text = Path.GetDirectoryName(source.Text.TrimEnd('\\')) ?? ""; };
        }

        public override bool CanOpen(string p) { return p.EndsWith(".intunewin", StringComparison.OrdinalIgnoreCase); }

        public override void Open(string p)
        {
            package.Text = p;
            extractTo.Text = Path.Combine(Path.GetDirectoryName(p), Path.GetFileNameWithoutExtension(p) + "-extracted");
        }

        public void PrefillSetup(string setupPath)
        {
            source.Text = Path.GetDirectoryName(Path.GetFullPath(setupPath));
            setup.Text = Path.GetFileName(setupPath);
            outFolder.Text = Path.Combine(Path.GetDirectoryName(source.Text.TrimEnd('\\')) ?? source.Text, "Intune");
            ShowCommands(setupPath);
            Log("Check that " + source.Text + " holds only the files the setup needs before you create the package.");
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
                string root = Path.GetFullPath(source.Text).TrimEnd('\\') + "\\";
                if (!d.FileName.StartsWith(root, StringComparison.OrdinalIgnoreCase)) { Error(new ArgumentException("The setup file must be inside the source folder.")); return; }
                setup.Text = d.FileName.Substring(root.Length);
                ShowCommands(d.FileName);
            }
        }

        void ShowCommands(string setupPath)
        {
            StringBuilder sb = new StringBuilder();
            string name = Path.GetFileName(setupPath);
            string ext = Path.GetExtension(setupPath).ToLowerInvariant();
            try
            {
                if (ext == ".msi")
                {
                    using (MsiDatabase db = MsiDatabase.Open(setupPath, MsiNative.MSIDBOPEN_READONLY))
                    {
                        string code = db.GetProperty("ProductCode");
                        sb.AppendLine("Install:    msiexec /i \"" + name + "\" /qn /norestart");
                        sb.AppendLine("Uninstall:  msiexec /x " + code + " /qn /norestart");
                        sb.AppendLine("Detection:  MSI product code " + code + "  (version " + db.GetProperty("ProductVersion") + ")");
                        sb.AppendLine("Return codes: 0 success, 1707 success, 3010 soft reboot, 1641 hard reboot, 1618 retry");
                    }
                }
                else if (ext == ".ps1")
                {
                    sb.AppendLine("Install:    %SystemRoot%\\sysnative\\WindowsPowerShell\\v1.0\\powershell.exe -NoProfile -ExecutionPolicy Bypass -File \"" + name + "\"");
                    sb.AppendLine("            (sysnative makes the 32-bit Intune agent start 64-bit PowerShell)");
                    sb.AppendLine("Detection:  a file, registry value or script that the install creates");
                }
                else if (ext == ".cmd" || ext == ".bat")
                {
                    sb.AppendLine("Install:    \"" + name + "\"");
                    sb.AppendLine("Detection:  a file, registry value or script that the install creates");
                }
                else if (ext == ".exe")
                {
                    PeInfo pe = Analyzer.ReadPe(setupPath);
                    InstallerGuess guess = pe.IsPe ? Analyzer.GuessInstaller(setupPath, pe) : null;
                    if (guess != null)
                    {
                        sb.AppendLine("Installer:  " + guess.Type);
                        if (guess.SilentInstall != null) sb.AppendLine("Install:    " + guess.SilentInstall.Replace("\r\n", "\r\n            "));
                        if (guess.SilentUninstall != null) sb.AppendLine("Uninstall:  " + guess.SilentUninstall);
                    }
                    sb.AppendLine("Detection:  DisplayVersion under the app's uninstall key, or the main program file's version");
                }
                sb.AppendLine();
                sb.AppendLine("Install behavior: System. Device restart behavior: based on return codes.");
            }
            catch (Exception ex) { sb.AppendLine("Could not read " + name + ": " + ex.Message); }
            commands.Text = sb.ToString();
        }

        void Create()
        {
            string src = source.Text.Trim().Trim('"');
            string su = setup.Text.Trim().Trim('"');
            string of = outFolder.Text.Trim().Trim('"');
            if (!Directory.Exists(src)) { Error(new DirectoryNotFoundException("Choose the source folder.")); return; }
            if (su.Length == 0) { Error(new ArgumentException("Choose the setup file.")); return; }
            if (of.Length == 0) { Error(new ArgumentException("Choose the output folder.")); return; }
            if (commands.TextLength == 0) ShowCommands(Path.Combine(src, su));
            string result = null;
            Run("Creating the Intune package", delegate { result = IntuneWin.Create(src, su, of, SafeLog); }, delegate
            {
                Log("Upload " + result + " as a Windows app (Win32) in Intune.");
            });
        }

        void Extract()
        {
            string p = package.Text.Trim().Trim('"');
            string o = extractTo.Text.Trim().Trim('"');
            if (!File.Exists(p)) { Error(new FileNotFoundException("Choose a .intunewin file.")); return; }
            if (o.Length == 0) o = extractTo.Text = Path.Combine(Path.GetDirectoryName(p), Path.GetFileNameWithoutExtension(p) + "-extracted");
            Run("Extracting " + Path.GetFileName(p), delegate { IntuneWin.Extract(p, o, SafeLog); }, null);
        }
    }
}
