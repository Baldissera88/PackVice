using System;
using System.IO;
using System.Windows.Forms;

namespace PackVice
{
    public class ScriptPage : Page
    {
        readonly TextBox script = Ui.Text("");
        readonly CheckBox folder = Ui.Check("Also bundle the other files in the script's folder", false);
        readonly ComboBox window = Ui.Combo("Console window (shows output)", "No window (silent)");
        readonly CheckBox admin = Ui.Check("Require administrator (UAC prompt)", false);
        readonly CheckBox pwsh = Ui.Check("Run .ps1 with PowerShell 7 (pwsh.exe) when installed", false);
        readonly TextBox product = Ui.Text("");
        readonly TextBox company = Ui.Text(Settings.Get("Manufacturer", ""));
        readonly TextBox description = Ui.Text("");
        readonly TextBox version = Ui.Text("1.0.0.0");
        readonly TextBox copyright = Ui.Text("");
        readonly TextBox icon = Ui.Text("");
        readonly TextBox output = Ui.Text("");

        public override string Title { get { return "Script to EXE / MSI"; } }
        public override string Hint { get { return "Turn a .ps1, .cmd, .bat, .vbs, .js, .wsf or .py script into an EXE, or into an MSI that runs it."; } }

        public ScriptPage()
        {
            FieldGrid g = new FieldGrid();
            g.Heading("Script");
            g.Add("Script", script, Ui.BrowseFile(script, "Scripts|*.ps1;*.cmd;*.bat;*.vbs;*.js;*.wsf;*.py|All files|*.*", false));
            g.Add(null, folder);
            script.TextChanged += delegate { Defaults(); };

            g.Heading("EXE");
            g.Add("Window", window);
            g.Add(null, admin);
            g.Add(null, pwsh);
            g.Add("Product name", product);
            g.Add("Company", company);
            g.Add("Description", description);
            g.Add("Version", version);
            g.Add("Copyright", copyright);
            g.Add("Icon", icon, Ui.BrowseFile(icon, "Icons (*.ico)|*.ico", false));
            g.Add("EXE file", output, Ui.BrowseFile(output, "Programs (*.exe)|*.exe", true));
            g.Full(Ui.Row(Ui.Primary("Build EXE", delegate { BuildExe(); })));
            g.Note("The EXE carries the script, extracts it to a temporary folder at start, runs it with the arguments it was given, " +
                   "returns the script's exit code and deletes the folder. The script is stored as is, not hidden or protected. " +
                   "The variables PACKVICE_EXE and PACKVICE_DIR tell the script where the EXE and the extracted files are.");

            g.Heading("MSI");
            g.Note("An MSI that copies the script into ProgramData and runs it as SYSTEM during install. Opens in Build MSI, " +
                   "where you can add an uninstall command, files and an icon.");
            g.Full(Ui.Row(Ui.Primary("Continue to Build MSI", delegate { ToMsi(); })));
            Controls.Add(g);
        }

        void Defaults()
        {
            string s = script.Text.Trim().Trim('"');
            if (!File.Exists(s)) return;
            product.Text = Path.GetFileNameWithoutExtension(s);
            output.Text = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(s)), Path.GetFileNameWithoutExtension(s) + ".exe");
        }

        public override bool CanOpen(string p) { return ScriptCompiler.IsScript(p); }

        public override void Open(string p) { script.Text = p; }

        void BuildExe()
        {
            ScriptExeOptions o = new ScriptExeOptions();
            o.ScriptPath = script.Text.Trim().Trim('"');
            o.IncludeFolder = folder.Checked;
            o.OutputPath = output.Text.Trim().Trim('"');
            o.ConsoleApp = window.SelectedIndex == 0;
            o.RequireAdmin = admin.Checked;
            o.UsePwsh = pwsh.Checked;
            o.IconFile = icon.Text.Trim().Length == 0 ? null : icon.Text.Trim().Trim('"');
            o.Product = product.Text.Trim();
            o.Company = company.Text.Trim();
            o.Description = description.Text.Trim();
            o.Version = version.Text.Trim();
            o.Copyright = copyright.Text.Trim();
            if (o.OutputPath.Length == 0) { Error(new ArgumentException("Choose where to save the EXE.")); return; }
            if (string.Equals(Path.GetFullPath(o.OutputPath), Path.GetFullPath(o.ScriptPath), StringComparison.OrdinalIgnoreCase))
            {
                Error(new ArgumentException("The EXE cannot replace the script."));
                return;
            }
            Run("Compiling " + Path.GetFileName(o.OutputPath), delegate { ScriptCompiler.Compile(o, SafeLog); }, delegate
            {
                Log("Built " + o.OutputPath + ". Sign it on the Sign page if AppLocker or WDAC is in use.");
            });
        }

        void ToMsi()
        {
            string s = script.Text.Trim().Trim('"');
            if (!File.Exists(s)) { Error(new FileNotFoundException("Choose a script first.")); return; }
            if (s.EndsWith(".py", StringComparison.OrdinalIgnoreCase))
                Log("Note: a .py script needs Python with the py.exe launcher (installed for all users) on the target device.");
            Host.Show(Host.Builder);
            Host.Builder.PrefillScript(s, folder.Checked, product.Text.Trim());
        }
    }
}
