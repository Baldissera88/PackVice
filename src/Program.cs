using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PackVice
{
    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        public static StartOptions Options = new StartOptions();

        static Icon icon;
        static bool iconLoaded;

        // The icon of the program, from the resource, or null.
        public static Icon AppIcon()
        {
            if (iconLoaded) return icon;
            iconLoaded = true;
            try
            {
                using (System.IO.Stream s = typeof(Program).Assembly.GetManifestResourceStream("PackVice.ico"))
                {
                    if (s != null) icon = new Icon(s);
                }
            }
            catch (Exception) { }
            return icon;
        }

        [STAThread]
        static void Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += delegate (object sender, UnhandledExceptionEventArgs e)
            {
                Exception ex = e.ExceptionObject as Exception;
                // A command line run shows no window.
                if (Cli.Running)
                {
                    Console.Error.WriteLine(ex != null ? ex.Message : "Unknown error");
                    Environment.Exit(CliExit.Failed);
                }
                Telemetry.Crash(ex);
                MessageBox.Show(ex != null ? ex.ToString() : "Unknown error", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            // The helper of an update: a copy of this program that closes PackVice, installs the new one and starts it again.
            if (args != null && args.Length > 0 && args[0] == "--apply-update")
            {
                try { Application.EnableVisualStyles(); } catch (InvalidOperationException) { }
                Environment.ExitCode = UpdateHelper.Apply(args);
                return;
            }
            // The command line. PackVice.com, the console build, never opens a window.
            if (Cli.ConsoleBuild || Cli.IsCommand(args))
            {
                Environment.ExitCode = Cli.Main(args);
                return;
            }
            Options = StartOptions.Parse(args);
            // A screenshot run changes nothing: no setting is written.
            Settings.ReadOnly = Options.Shot != null;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate { Updates.CleanUp(); });
            if (Environment.OSVersion.Platform == PlatformID.Win32NT && Environment.OSVersion.Version.Major >= 6)
                try { SetProcessDPIAware(); } catch (Exception) { }
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
            }
            catch (InvalidOperationException) { }
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) Dpi.Scale = Math.Max(1f, g.DpiX / 96f);
            }
            catch (Exception) { }
            Fonts.Init();
            if (Options.Scale != null) ShotScale.Apply(Options.Scale);
            // A screenshot run does not read the saved theme: the default one, unless --theme is given.
            Theme.Override = Options.Theme ?? (Options.Shot != null ? Palettes.Default : null);
            Services.Http = new WebHttp();
            Application.ThreadException += delegate (object sender, System.Threading.ThreadExceptionEventArgs e)
            {
                Telemetry.Crash(e.Exception);
                MessageBox.Show(e.Exception.Message, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Error);
            };
            // Usage data: off until the user turns it on. The shell and the pages count through Usage.Count.
            Telemetry.ShotMode = Options.Shot != null;
            Telemetry.ShotDemo = Options.Shot != null;
            Telemetry.Gate = delegate { return UpdateGate.ForThisDevice(Options.Shot != null, true); };
            Usage.Counter = Telemetry.Count;
            Telemetry.Start();
            using (MainForm f = new MainForm(Options)) Application.Run(f);
            Telemetry.Exit();
        }
    }
}
