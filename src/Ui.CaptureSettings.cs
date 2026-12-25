namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Windows.Forms;

    // Settings > Capture an install.
    public sealed class CaptureSettings : ISettingsSection
    {
        public string Id { get { return "capture"; } }
        public string Title { get { return "Capture an install"; } }
        public string Summary { get { return "What a capture leaves out, and how the setup runs."; } }
        public string Keywords { get { return "capture repackage exclusions snapshot msix makeappx"; } }

        // Compress an MSIX with makeappx.exe when the Windows SDK is there.
        public const string CompressKey = "MsixCompress";

        public Control Create(IAppHost host)
        {
            FieldGrid g = new FieldGrid();
            CheckBox hand = Ui.Check("Install by hand unless I choose to run the setup silently", Settings.GetBool(PrefKeys.CaptureInteractive, true));
            hand.CheckedChanged += delegate { Settings.SetBool(PrefKeys.CaptureInteractive, hand.Checked); };
            g.Full(hand);
            CheckBox compress = Ui.Check("Compress MSIX with makeappx.exe when the Windows SDK is on this PC", Settings.GetBool(CompressKey, true));
            compress.CheckedChanged += delegate { Settings.SetBool(CompressKey, compress.Checked); };
            g.Full(compress);
            g.Full(Ui.Row(Ui.Button("Exclusions...", delegate { EditExclusions(g.FindForm()); })));
            g.Note("Files and registry values that a capture always leaves out, in addition to the usual Windows noise.");
            return g;
        }

        // One line for each. Returns false when cancelled.
        public static bool EditExclusions(IWin32Window owner)
        {
            using (Form f = new Form())
            {
                Theme t = UiStyle.Current ?? Theme.Chosen();
                f.Text = "Exclusions";
                f.Font = Fonts.Ui;
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.MinimizeBox = false;
                f.MaximizeBox = false;
                f.ShowInTaskbar = false;
                f.StartPosition = FormStartPosition.CenterParent;
                f.BackColor = t.Bg;
                f.ForeColor = t.Text;
                f.ClientSize = new Size(Dpi.S(560), Dpi.S(380));
                f.Padding = new Padding(Dpi.S(14));

                Label help = new Label();
                help.Text = "One per line. A part of a path, such as \\Vendor\\Updater\\, or a pattern with *, such as *.pdb.";
                help.Dock = DockStyle.Top;
                help.Height = Dpi.S(40);
                TextBox box = new TextBox();
                box.Multiline = true;
                box.AcceptsReturn = true;
                box.ScrollBars = ScrollBars.Both;
                box.WordWrap = false;
                box.Font = Fonts.Mono;
                box.Dock = DockStyle.Fill;
                box.Text = string.Join("\r\n", Settings.GetList(PrefKeys.CaptureExclusions).ToArray());
                Button ok = Ui.Primary("Save", null);
                ok.DialogResult = DialogResult.OK;
                Button cancel = Ui.Button("Cancel", null);
                cancel.DialogResult = DialogResult.Cancel;
                FlowLayoutPanel buttons = Ui.Row(ok, cancel);
                buttons.Dock = DockStyle.Bottom;
                buttons.Padding = new Padding(0, Dpi.S(8), 0, 0);
                f.Controls.Add(box);
                f.Controls.Add(help);
                f.Controls.Add(buttons);
                f.CancelButton = cancel;
                UiStyle.Apply(f, t);
                f.HandleCreated += delegate { NativeMethods.StyleWindow(f.Handle, t); };
                if (f.ShowDialog(owner) != DialogResult.OK) return false;
                List<string> lines = new List<string>();
                foreach (string line in box.Lines) if (line.Trim().Length > 0) lines.Add(line.Trim());
                Settings.SetList(PrefKeys.CaptureExclusions, lines);
                return true;
            }
        }
    }
}
