namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Text;
    using System.Windows.Forms;

    // The strip at the bottom of the window: the last log line and a chevron. Open (Ctrl+J), it shows the whole log with
    // Copy and Clear.
    public sealed class ActivityPanel : Panel, IThemed
    {
        public const int MaxLines = 1000;

        sealed class Strip : FlatControl
        {
            public string Last = "";
            public bool Open;
            public Strip()
            {
                Cursor = Cursors.Hand;
                TabStop = true;
                Height = Dpi.S(30);
                AccessibleRole = AccessibleRole.PushButton;
                AccessibleName = "Activity";
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                g.Clear(hover ? Theme.Over(T.Bg, T.Hover) : T.Bg);
                using (Pen p = new Pen(T.Divider)) g.DrawLine(p, 0, 0, Width, 0);
                int gs = Dpi.S(14);
                Draw.Text(g, "Activity", Fonts.SmallSemibold, new Rectangle(Dpi.S(26), 0, Dpi.S(60), Height), T.Text3, Draw.Line);
                int tx = Dpi.S(92);
                string text = Open ? "" : Last;
                Draw.Text(g, text, Fonts.Small, new Rectangle(tx, 0, Math.Max(0, Width - tx - Dpi.S(130)), Height), T.Text2, Draw.Line);
                Draw.Icon(g, Open ? Glyph.Down : Glyph.Up, new RectangleF(Width - Dpi.S(20) - gs, (Height - gs) / 2f, gs, gs), T.Text3);
                if (Focused && ShowFocusCues) Draw.Stroke(g, new RectangleF(1, 1, Width - 2, Height - 2), Dpi.F(4), T.Accent, 1.5f);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
                base.OnKeyDown(e);
            }

            protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
            protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        }

        readonly Strip strip = new Strip();
        readonly TextBox box = new TextBox();
        readonly FlatButton copy = new FlatButton("Copy", Glyph.Copy);
        readonly FlatButton clear = new FlatButton("Clear", Glyph.Trash);
        readonly List<string> lines = new List<string>();
        bool open;
        public event EventHandler OpenChanged;

        public ActivityPanel()
        {
            Dock = DockStyle.Bottom;
            AccessibleName = "Activity panel";
            box.Multiline = true;
            box.ReadOnly = true;
            box.ScrollBars = ScrollBars.Vertical;
            box.WordWrap = true;
            box.BorderStyle = BorderStyle.None;
            box.Font = Fonts.Mono;
            box.Dock = DockStyle.Fill;
            box.Visible = false;
            box.AccessibleName = "Activity log";
            strip.Dock = DockStyle.Top;
            strip.Click += delegate { Toggle(); };
            copy.Compact = clear.Compact = true;
            copy.AutoWidth();
            clear.AutoWidth();
            copy.Visible = clear.Visible = false;
            copy.Click += delegate { CopyAll(); };
            clear.Click += delegate { Clear(); };
            strip.Controls.Add(copy);
            strip.Controls.Add(clear);
            strip.Resize += delegate { PlaceButtons(); PlaceNotice(); };
            Controls.Add(box);
            Controls.Add(strip);
            Height = strip.Height;
            open = false;
        }

        void PlaceButtons()
        {
            int x = strip.Width - Dpi.S(48);
            clear.Location = new Point(x - clear.Width, (strip.Height - clear.Height) / 2);
            copy.Location = new Point(clear.Left - Dpi.S(4) - copy.Width, (strip.Height - copy.Height) / 2);
        }

        public bool IsOpen { get { return open; } }

        Control notice;

        // A small control at the right of the strip, such as the note that an update is out. Hidden while the panel is open.
        public void SetNotice(Control c)
        {
            notice = c;
            strip.Controls.Add(c);
            PlaceNotice();
        }

        public void PlaceNotice()
        {
            if (notice == null) return;
            notice.Visible = !open;
            notice.Location = new Point(Math.Max(0, strip.Width - Dpi.S(46) - notice.Width), (strip.Height - notice.Height) / 2);
            notice.Height = strip.Height - Dpi.S(6);
            notice.Top = Dpi.S(3);
        }

        public int OpenHeight { get { return Dpi.S(30) + Dpi.S(170); } }

        public void SetOpen(bool on)
        {
            if (open == on) return;
            open = on;
            strip.Open = on;
            box.Visible = on;
            copy.Visible = clear.Visible = on;
            Height = on ? OpenHeight : strip.Height;
            if (on) { Refill(); PlaceButtons(); }
            PlaceNotice();
            strip.Invalidate();
            if (OpenChanged != null) OpenChanged(this, EventArgs.Empty);
        }

        public void Toggle()
        {
            SetOpen(!open);
        }

        public void FocusStrip()
        {
            strip.Focus();
        }

        // The last lines, oldest first, for a problem report.
        public List<string> Last(int count)
        {
            int n = Math.Min(count, lines.Count);
            return lines.GetRange(lines.Count - n, n);
        }

        public void Add(string text)
        {
            if (text == null) return;
            foreach (string part in text.Replace("\r\n", "\n").Split('\n'))
            {
                if (part.Length == 0) continue;
                string line = DateTime.Now.ToString("HH:mm:ss") + "  " + part;
                lines.Add(line);
                if (lines.Count > MaxLines) lines.RemoveAt(0);
                strip.Last = line;
                if (open) box.AppendText((box.TextLength > 0 ? Environment.NewLine : "") + line);
            }
            strip.Invalidate();
        }

        void Refill()
        {
            box.Text = string.Join(Environment.NewLine, lines.ToArray());
            box.SelectionStart = box.TextLength;
            box.ScrollToCaret();
        }

        public void Clear()
        {
            lines.Clear();
            strip.Last = "";
            box.Clear();
            strip.Invalidate();
        }

        void CopyAll()
        {
            if (lines.Count == 0) return;
            StringBuilder sb = new StringBuilder();
            foreach (string l in lines) sb.AppendLine(l);
            Menus.Copy(sb.ToString());
        }

        public void ApplyTheme(Theme t)
        {
            BackColor = t.Bg;
            box.BackColor = t.Card;
            box.ForeColor = t.Text;
            strip.ApplyTheme(t);
            copy.ApplyTheme(t);
            clear.ApplyTheme(t);
            NativeMethods.ScrollTheme(box, t.IsDark);
            Invalidate(true);
        }
    }

    // Under the top bar while something runs: the sliding bar, the busy text, the percentage and Cancel.
    public sealed class BusyStrip : Panel, IThemed
    {
        readonly BusyBar bar = new BusyBar();
        readonly Label text = new Label();
        readonly FlatButton cancel = new FlatButton("Cancel", Glyph.Close);
        Action onCancel;

        public BusyStrip()
        {
            Dock = DockStyle.Top;
            Height = Dpi.S(3) + Dpi.S(28);
            Visible = false;
            AccessibleName = "Busy";
            bar.Dock = DockStyle.Top;
            text.AutoSize = false;
            text.Font = Fonts.Small;
            text.TextAlign = ContentAlignment.MiddleLeft;
            text.AutoEllipsis = true;
            cancel.Compact = true;
            cancel.AutoWidth();
            cancel.Height = Dpi.S(24);
            cancel.Visible = false;
            cancel.Click += delegate { Action a = onCancel; if (a != null) { cancel.Enabled = false; a(); } };
            Controls.Add(text);
            Controls.Add(cancel);
            Controls.Add(bar);
            Resize += delegate { PlaceItems(); };
        }

        void PlaceItems()
        {
            cancel.Location = new Point(Width - cancel.Width - Dpi.S(16), bar.Height + (Height - bar.Height - cancel.Height) / 2);
            int right = (cancel.Visible ? cancel.Left : Width) - Dpi.S(8);
            text.SetBounds(Dpi.S(26), bar.Height, Math.Max(0, right - Dpi.S(26)), Height - bar.Height);
        }

        // text null: hide. percent -1: the length is not known. cancel null: no Cancel button.
        public void Set(string message, int pct, Action onCancelClick)
        {
            if (message == null)
            {
                bar.Running = false;
                Visible = false;
                onCancel = null;
                return;
            }
            onCancel = onCancelClick;
            string shown = pct >= 0 ? message + "  " + pct.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%" : message;
            if (text.Text != shown) text.Text = shown;
            bool wasHidden = !Visible;
            if (cancel.Visible != (onCancelClick != null)) cancel.Visible = onCancelClick != null;
            if (wasHidden) cancel.Enabled = true;
            bar.Running = true;
            Visible = true;
            PlaceItems();
        }

        public void ApplyTheme(Theme t)
        {
            BackColor = t.Bg;
            text.BackColor = t.Bg;
            text.ForeColor = t.Text2;
            bar.ApplyTheme(t);
            cancel.ApplyTheme(t);
            Invalidate(true);
        }
    }
}
