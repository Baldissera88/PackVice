using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;

namespace PackVice
{
    public class MainForm : Form
    {
        readonly List<Page> pages = new List<Page>();
        readonly Panel content = new Panel();
        readonly TextBox output = new TextBox();
        readonly Label status = new Label();
        readonly Label pageTitle = new Label();
        readonly Label pageHint = new Label();
        Panel nav;
        Page current;
        readonly List<Label> navItems = new List<Label>();

        public AnalyzePage Analyze;
        public MsiEditorPage Editor;
        public BuildMsiPage Builder;
        public ScriptPage Scripts;
        public ResourcesPage Resources;
        public IntunePage Intune;
        public SignPage Sign;

        public MainForm(string[] args)
        {
            Text = AppInfo.Name;
            Font = Theme.UiFont;
            AutoScaleMode = AutoScaleMode.Dpi;
            Size = new Size(1180, 780);
            MinimumSize = new Size(900, 600);
            StartPosition = FormStartPosition.CenterScreen;
            AllowDrop = true;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            Analyze = new AnalyzePage();
            Editor = new MsiEditorPage();
            Builder = new BuildMsiPage();
            Scripts = new ScriptPage();
            Resources = new ResourcesPage();
            Intune = new IntunePage();
            Sign = new SignPage();
            pages.AddRange(new Page[] { Analyze, Editor, Builder, Scripts, Resources, Intune, Sign });
            foreach (Page p in pages) p.Host = this;

            BuildLayout();
            Show(Analyze);
            Log(AppInfo.Name + " " + AppInfo.Version + ". Drop an MSI, EXE, script, .intunewin or folder anywhere in the window.");

            DragEnter += delegate (object s, DragEventArgs e) { if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy; };
            DragDrop += delegate (object s, DragEventArgs e)
            {
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0) OpenPath(files[0]);
            };
            FormClosing += delegate (object s, FormClosingEventArgs e) { if (!Editor.ConfirmClose()) e.Cancel = true; };
            if (args.Length > 0) Shown += delegate { OpenPath(args[0]); };
        }

        void BuildLayout()
        {
            nav = new Panel();
            nav.Dock = DockStyle.Left;
            nav.Width = 200;
            nav.BackColor = Theme.Navy;
            nav.Padding = new Padding(0, 0, 0, 10);

            Label brand = new Label();
            brand.Text = "PackVice";
            brand.Font = new Font("Segoe UI Semibold", 17f);
            brand.ForeColor = Theme.Cyan;
            brand.Dock = DockStyle.Top;
            brand.Height = 64;
            brand.TextAlign = ContentAlignment.MiddleLeft;
            brand.Padding = new Padding(18, 6, 0, 0);
            brand.Paint += delegate (object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(Theme.Pink, 2)) e.Graphics.DrawLine(p, 20, brand.Height - 8, 80, brand.Height - 8);
            };

            FlowLayoutPanel items = new FlowLayoutPanel();
            items.Dock = DockStyle.Fill;
            items.FlowDirection = FlowDirection.TopDown;
            items.WrapContents = false;
            items.Padding = new Padding(0, 8, 0, 0);
            foreach (Page p in pages)
            {
                Page page = p;
                Label l = new Label();
                l.Text = p.Title;
                l.Tag = p;
                l.ForeColor = Theme.NavText;
                l.Font = new Font("Segoe UI", 10f);
                l.Size = new Size(200, 36);
                l.Margin = new Padding(0);
                l.Padding = new Padding(20, 0, 0, 0);
                l.TextAlign = ContentAlignment.MiddleLeft;
                l.Cursor = Cursors.Hand;
                l.Click += delegate { Show(page); };
                l.MouseEnter += delegate { if (current != page) l.BackColor = Theme.NavyLight; };
                l.MouseLeave += delegate { if (current != page) l.BackColor = Theme.Navy; };
                l.Paint += delegate (object s, PaintEventArgs e)
                {
                    if (current == page)
                        using (SolidBrush b = new SolidBrush(Theme.Pink)) e.Graphics.FillRectangle(b, 0, 6, 4, l.Height - 12);
                };
                navItems.Add(l);
                items.Controls.Add(l);
            }

            Label about = new Label();
            about.Text = "About";
            about.ForeColor = Theme.NavText;
            about.Dock = DockStyle.Bottom;
            about.Height = 30;
            about.Padding = new Padding(20, 0, 0, 0);
            about.TextAlign = ContentAlignment.MiddleLeft;
            about.Cursor = Cursors.Hand;
            about.Click += delegate { ShowAbout(); };

            nav.Controls.Add(items);
            nav.Controls.Add(about);
            nav.Controls.Add(brand);

            Panel header = new Panel();
            header.Dock = DockStyle.Top;
            header.Height = 62;
            header.Padding = new Padding(16, 10, 16, 0);
            pageTitle.Font = new Font("Segoe UI Semibold", 14f);
            pageTitle.Dock = DockStyle.Top;
            pageTitle.Height = 28;
            pageHint.Dock = DockStyle.Top;
            pageHint.ForeColor = SystemColors.GrayText;
            pageHint.Height = 22;
            header.Controls.Add(pageHint);
            header.Controls.Add(pageTitle);

            content.Dock = DockStyle.Fill;

            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = 120;
            output.Multiline = true;
            output.ReadOnly = true;
            output.ScrollBars = ScrollBars.Vertical;
            output.Font = Theme.Mono;
            output.Dock = DockStyle.Fill;
            output.BackColor = Color.FromArgb(248, 249, 252);
            status.Dock = DockStyle.Bottom;
            status.Height = 22;
            status.Padding = new Padding(6, 3, 0, 0);
            status.BackColor = Theme.Navy;
            status.ForeColor = Theme.NavText;
            status.Text = "Ready";
            bottom.Controls.Add(output);
            bottom.Controls.Add(status);

            Splitter split = new Splitter();
            split.Dock = DockStyle.Bottom;
            split.Height = 4;

            Panel right = new Panel();
            right.Dock = DockStyle.Fill;
            right.Controls.Add(content);
            right.Controls.Add(header);
            right.Controls.Add(split);
            right.Controls.Add(bottom);

            Controls.Add(right);
            Controls.Add(nav);
        }

        public void Show(Page p)
        {
            if (current == p) return;
            content.SuspendLayout();
            content.Controls.Clear();
            content.Controls.Add(p);
            content.ResumeLayout();
            current = p;
            pageTitle.Text = p.Title;
            pageHint.Text = p.Hint;
            foreach (Label l in navItems)
            {
                bool on = l.Tag == p;
                l.BackColor = on ? Theme.NavyLight : Theme.Navy;
                l.ForeColor = on ? Color.White : Theme.NavText;
                l.Invalidate();
            }
        }

        public void OpenPath(string path)
        {
            try
            {
                if (Directory.Exists(path)) { Show(Builder); Builder.Open(path); return; }
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".msi" || ext == ".mst") { Show(Editor); Editor.Open(path); return; }
                if (ext == ".intunewin") { Show(Intune); Intune.Open(path); return; }
                if (ext == ".pvproj") { Show(Builder); Builder.Open(path); return; }
                if (ScriptCompiler.IsScript(path)) { Show(Scripts); Scripts.Open(path); return; }
                Show(Analyze);
                Analyze.Open(path);
            }
            catch (Exception ex)
            {
                Log("Error: " + ex.Message);
            }
        }

        public void Log(string text)
        {
            if (InvokeRequired) { BeginInvoke(new Action<string>(Log), text); return; }
            output.AppendText((output.TextLength > 0 ? Environment.NewLine : "") + DateTime.Now.ToString("HH:mm:ss") + "  " + text);
        }

        public void SetBusy(string text)
        {
            status.Text = text ?? "Ready";
            Cursor = text == null ? Cursors.Default : Cursors.WaitCursor;
        }

        void ShowAbout()
        {
            MessageBox.Show(this,
                AppInfo.Name + " " + AppInfo.Version + "\r\n\r\n" +
                "Analyze installers, edit MSI tables, create MST transforms, build MSI packages, turn scripts into EXE and MSI files, " +
                "edit EXE version info and icons, create .intunewin packages and sign files.\r\n\r\n" +
                "Developed by " + AppInfo.Author + "\r\n" + AppInfo.Repo + "\r\n\r\n" +
                "Released under the MIT license.",
                "About " + AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }
}
