using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace PackVice
{
    public class ScriptPage : ToolPage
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

        public override string Id { get { return PageIds.Script; } }
        public override string Title { get { return "Script to EXE / MSI"; } }
        public override string Hint { get { return "Turn a .ps1, .cmd, .bat, .vbs, .js, .wsf or .py script into an EXE, or into an MSI that runs it."; } }

        public ScriptPage()
        {
            AddHeadButton(Parts.Head("Build EXE", Glyph.Build, delegate { BuildExe(); }));
            AddHeadButton(Parts.Side("Continue to Build MSI", Glyph.Forward, delegate { ToMsi(); }));

            PageStack stack = new PageStack();
            FieldGrid g = Parts.Grid();
            g.Add("Script", script, Ui.BrowseFile(script, "Scripts|*.ps1;*.cmd;*.bat;*.vbs;*.js;*.wsf;*.py|All files|*.*", false));
            g.Add(null, folder);
            script.TextChanged += delegate { Defaults(); };
            stack.Add(new Card("Script", g));

            FieldGrid e = Parts.Grid();
            e.Add("Window", window);
            e.Add(null, admin);
            e.Add(null, pwsh);
            e.Add("Product name", product);
            e.Add("Company", company);
            e.Add("Description", description);
            e.Add("Version", version);
            e.Add("Copyright", copyright);
            e.Add("Icon", icon, Ui.BrowseFile(icon, "Icons (*.ico)|*.ico", false));
            e.Add("EXE file", output, Ui.BrowseFile(output, "Programs (*.exe)|*.exe", true));
            e.Note("The EXE carries the script, extracts it to a temporary folder at start, runs it with the arguments it was given, " +
                   "returns the script's exit code and deletes the folder. The script is stored as is, not hidden or protected. " +
                   "The variables PACKVICE_EXE and PACKVICE_DIR tell the script where the EXE and the extracted files are.");
            stack.Add(new Card("EXE", e));

            FieldGrid m = Parts.Grid();
            m.Note("An MSI that copies the script into ProgramData and runs it as SYSTEM during install. Opens in Build MSI, " +
                   "where you can add an uninstall command, files and an icon.");
            stack.Add(new Card("MSI", m));
            Body.Controls.Add(stack);
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Build EXE", "Compile the script into an EXE", delegate { BuildExe(); }));
            l.Add(new PageCommand("Continue to Build MSI", "Package the script as an MSI", delegate { ToMsi(); }));
            return l;
        }

        public override void Shot(ShotRequest r)
        {
            script.Text = @"C:\Packages\Scripts\Set-Example.ps1";
            product.Text = "Set Example";
            company.Text = "Example Software";
            description.Text = "Sets the example options";
            output.Text = @"C:\Packages\Scripts\Set-Example.exe";
            if (r != null && r.Select == "busy") ShotBusy(HeadButton("Build EXE"), "Compiling Set-Example.exe", -1);
            else if (r != null && r.Select == "done") ShowDone("Built Set-Example.exe.", "Sign it on the Sign page if AppLocker or WDAC is in use.", new ResultAction("Open folder", Glyph.Folder, null), new ResultAction("Sign it", Glyph.Shield, null));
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
            Run("Compiling " + Path.GetFileName(o.OutputPath), delegate () { ScriptCompiler.Compile(o, SafeLog); }, delegate ()
            {
                Log("Built " + o.OutputPath + ". Sign it on the Sign page if AppLocker or WDAC is in use.");
                ShowDone("Built " + Path.GetFileName(o.OutputPath) + ".", "Sign it on the Sign page if AppLocker or WDAC is in use.", OpenFolderAction(o.OutputPath, "Open folder"), new ResultAction("Sign it", Glyph.Shield, delegate { Go(PageIds.Sign, Handoff.ForPath(o.OutputPath)); }));
            });
        }

        void ToMsi()
        {
            string s = script.Text.Trim().Trim('"');
            if (!File.Exists(s)) { Error(new FileNotFoundException("Choose a script first.")); return; }
            if (s.EndsWith(".py", StringComparison.OrdinalIgnoreCase))
                Log("Note: a .py script needs Python with the py.exe launcher (installed for all users) on the target device.");
            AppPackage pkg = new AppPackage();
            pkg.SourceFolder = Path.GetDirectoryName(Path.GetFullPath(s));
            pkg.SetupFile = Path.GetFileName(s);
            pkg.Name = product.Text.Trim();
            if (folder.Checked) pkg.Notes = "include-folder";
            Go(PageIds.BuildMsi, Handoff.ForPackage(HandoffActions.Prefill, pkg));
        }
    }
}
