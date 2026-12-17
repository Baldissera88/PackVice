namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.IO;
    using System.Windows.Forms;

    // One task on the start page: the glyph, the title and what it does. Greyed when the page is not available.
    public sealed class TaskCard : FlatControl
    {
        readonly PageInfo info;
        readonly string problem;
        public event Action<PageInfo> Chosen;

        public TaskCard(PageInfo info)
        {
            this.info = info;
            problem = PageRegistry.Problem(info);
            Cursor = problem == null ? Cursors.Hand : Cursors.Default;
            TabStop = true;
            Size = new Size(Dpi.S(272), Dpi.S(84));
            Margin = new Padding(0, 0, Dpi.S(12), Dpi.S(12));
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = info.Title + (problem != null ? ", not available" : "");
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (Chosen != null) Chosen(info);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            RectangleF r = new RectangleF(0, 0, Width, Height);
            bool off = problem != null;
            Draw.Fill(g, r, Dpi.F(7), hover && !off ? Theme.Over(T.Card, T.Hover) : T.Card);
            Draw.Stroke(g, r, Dpi.F(7), Focused && ShowFocusCues ? T.Accent : hover && !off ? T.Text3 : T.Divider, Focused && ShowFocusCues ? 1.5f : 1f);
            int gs = Dpi.S(22);
            Draw.Icon(g, info.Glyph, new RectangleF(Dpi.S(16), Dpi.S(16), gs, gs), off ? T.Text3 : T.Accent);
            int tx = Dpi.S(52), tw = Width - tx - Dpi.S(14);
            Draw.Text(g, info.Title, Fonts.UiSemibold, new Rectangle(tx, Dpi.S(12), tw, Fonts.UiSemibold.Height + 2), off ? T.Text3 : T.Text, Draw.Line);
            string sub = off ? "Not available in this build" : info.Hint;
            Draw.Text(g, sub, Fonts.Small, new Rectangle(tx, Dpi.S(12) + Fonts.UiSemibold.Height + Dpi.S(2), tw, Fonts.Small.Height * 2 + 4), T.Text2, Draw.Wrap);
        }
    }

    // What the Home page asks of the window that hosts it. MainForm implements it.
    public interface IHomeHost
    {
        // A line about an update that is out or an upgrade that just happened, or null.
        string NoticeText { get; }
        // The button of the notice: "Install", "Release page" or "What's new".
        string NoticeAction { get; }
        void NoticeClicked();
        // Opens a recent entry on its page.
        void OpenRecent(RecentItem item);
        // True when the window shows made-up data for a screenshot.
        bool ShotData { get; }
        // What the version card says now.
        VersionStatus Version { get; }
        // A button of the version card: Update, Release page, Check again, Check now or What's new.
        void VersionClicked(string action);
    }

    // The version card at the top of the Start page: the installed version and the answer of the update check, with its buttons.
    // The same card, place and words in every Vice tool.
    public sealed class VersionCard : FluentControl
    {
        readonly FlatButton main = new FlatButton("", Glyph.None);
        readonly FlatButton whatsNew = new FlatButton(VersionStatus.ActionWhatsNew, Glyph.None);
        readonly FlatButton checkNow = new FlatButton(VersionStatus.ActionCheckNow, Glyph.None);
        VersionStatus status;
        public event Action<string> Clicked;

        public VersionCard()
        {
            main.Primary = true;
            whatsNew.Outline = checkNow.Outline = true;
            main.Click += Safe.Wrap(delegate { Fire(main.Text); });
            whatsNew.Click += Safe.Wrap(delegate { Fire(VersionStatus.ActionWhatsNew); });
            checkNow.Click += Safe.Wrap(delegate { Fire(VersionStatus.ActionCheckNow); });
            Controls.Add(main);
            Controls.Add(whatsNew);
            Controls.Add(checkNow);
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
            AccessibleRole = AccessibleRole.StaticText;
            Height = Dpi.S(64) + Gap;
            Show(null);
        }

        // The space under the card, before the next one.
        static int Gap
        {
            get { return Dpi.S(8); }
        }

        int Inner
        {
            get { return Height - Gap; }
        }

        public VersionStatus Status
        {
            get { return status; }
        }

        void Fire(string action)
        {
            Action<string> h = Clicked;
            if (h != null) h(action);
        }

        public void Show(VersionStatus s)
        {
            status = s;
            main.Visible = s != null && s.Action != null;
            if (main.Visible) { main.Text = s.Action; main.AccessibleName = s.Action; main.AutoWidth(); main.Width += Dpi.S(8); }
            whatsNew.Visible = s != null && s.WhatsNew;
            checkNow.Visible = s != null && s.CheckNow;
            whatsNew.AutoWidth();
            whatsNew.Width += Dpi.S(8);
            checkNow.AutoWidth();
            checkNow.Width += Dpi.S(8);
            AccessibleName = s == null ? "" : s.Installed + ". " + s.Line;
            PerformLayout();
            Invalidate();
        }

        public override void ApplyTheme(Theme t)
        {
            base.ApplyTheme(t);
            main.ApplyTheme(t);
            whatsNew.ApplyTheme(t);
            checkNow.ApplyTheme(t);
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            if (main == null) return;
            int x = Width - Dpi.S(16);
            foreach (FlatButton b in new FlatButton[] { checkNow, whatsNew, main })
            {
                if (!b.Visible) continue;
                x -= b.Width;
                b.Location = new Point(x, (Inner - b.Height) / 2);
                x -= Dpi.S(8);
            }
        }

        static Glyph GlyphFor(VersionState st)
        {
            switch (st)
            {
                case VersionState.UpToDate: return Glyph.Check;
                case VersionState.Newer: return Glyph.Download;
                case VersionState.Checking: return Glyph.Reload;
                case VersionState.Failed: return Glyph.Warning;
                case VersionState.Managed: return Glyph.Shield;
                default: return Glyph.Info;
            }
        }

        int TextRight
        {
            get
            {
                int r = Width - Dpi.S(16);
                foreach (FlatButton b in new FlatButton[] { main, whatsNew, checkNow }) if (b.Visible) r = Math.Min(r, b.Left);
                return r - Dpi.S(12);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            RectangleF r = new RectangleF(0, 0, Width - 1, Inner - 1);
            bool newer = status != null && status.State == VersionState.Newer;
            Draw.Fill(g, r, Dpi.F(8), newer ? theme.AccentSoft : theme.Card);
            Draw.Stroke(g, r, Dpi.F(8), newer ? theme.Accent : theme.Divider, 1f);
            if (status == null) return;
            int s = Dpi.S(20);
            Draw.Icon(g, GlyphFor(status.State), new RectangleF(Dpi.S(16), (Inner - s) / 2f, s, s), status.State == VersionState.Failed ? theme.Text2 : theme.Accent);
            int x = Dpi.S(48), w = Math.Max(0, TextRight - x);
            int lh = Fonts.UiSemibold.Height + 2, y = (Inner - lh - Fonts.Ui.Height - Dpi.S(4)) / 2;
            Draw.Text(g, status.Installed, Fonts.UiSemibold, new Rectangle(x, y, w, lh), theme.Text, Draw.Line);
            Draw.Text(g, status.Line, Fonts.Ui, new Rectangle(x, y + lh + Dpi.S(2), w, Fonts.Ui.Height + 2), theme.Text2, Draw.Line);
        }
    }

    // The heading of a start page: the PackVice mark, a title and a line under it.
    public sealed class WelcomeHead : FlatControl
    {
        public string Title, Desc;

        public WelcomeHead(string title, string desc)
        {
            Title = title;
            Desc = desc;
            TabStop = false;
            SetStyle(ControlStyles.Selectable, false);
        }

        int TextX
        {
            get { return Dpi.S(76); }
        }

        public int Measure(int width)
        {
            return Math.Max(Dpi.S(64), Fonts.Title.Height + Dpi.S(6) + Draw.WrapHeight(Desc, Fonts.Ui, Math.Max(Dpi.S(80), width - TextX)) + Dpi.S(4));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            Draw.AppMark(g, new RectangleF(0, 0, Dpi.S(60), Dpi.S(60)), T);
            int x = TextX, tw = Math.Max(0, Width - x);
            Draw.Text(g, Title, Fonts.Title, new Rectangle(x, 0, tw, Fonts.Title.Height + 2), T.Text, Draw.Line);
            int y = Fonts.Title.Height + Dpi.S(6);
            Draw.Text(g, Desc, Fonts.Ui, new Rectangle(x, y, tw, Math.Max(0, Height - y)), T.Text2, Draw.Wrap);
        }
    }

    // A large choice: a glyph, a title and one or two plain sentences. Used for "Open a file".
    public sealed class WelcomeCard : FlatControl
    {
        public Glyph Glyph;
        public string Title, Desc;

        public WelcomeCard(Glyph glyph, string title, string desc)
        {
            Glyph = glyph;
            Title = title;
            Desc = desc;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = title;
        }

        int TextX
        {
            get { return Dpi.S(64); }
        }

        public int Measure(int width)
        {
            int tw = Math.Max(Dpi.S(80), width - TextX - Dpi.S(20));
            return Math.Max(Dpi.S(88), Dpi.S(20) + Fonts.UiSemibold.Height + Dpi.S(6) + Draw.WrapHeight(Desc, Fonts.Ui, tw) + Dpi.S(20));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Surface);
            RectangleF r = new RectangleF(0, 0, Width, Height);
            Draw.Fill(g, r, Dpi.F(8), down ? Theme.Over(T.Card, T.Pressed) : hover ? Theme.Mix(T.Card, T.Accent, T.IsDark ? 0.08f : 0.05f) : T.Card);
            Draw.Stroke(g, r, Dpi.F(8), hover || (Focused && ShowFocusCues) ? T.Accent : T.Divider, 1f);
            int s = Dpi.S(26);
            Draw.Icon(g, Glyph, new RectangleF(Dpi.S(20), Dpi.S(20), s, s), T.Accent);
            int x = TextX, tw = Math.Max(0, Width - x - Dpi.S(20));
            int y = Dpi.S(20);
            Draw.Text(g, Title, Fonts.UiSemibold, new Rectangle(x, y, tw, Fonts.UiSemibold.Height + 2), T.Text, Draw.Line);
            y += Fonts.UiSemibold.Height + Dpi.S(6);
            Draw.Text(g, Desc, Fonts.Ui, new Rectangle(x, y, tw, Math.Max(0, Height - y)), T.Text2, Draw.Wrap);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; }
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    }

    // One recent entry: click to open, the pin at the right, a menu on right click.
    public sealed class RecentRow : FluentControl
    {
        public readonly RecentItem Item;
        readonly string name, detail;
        readonly Glyph glyph;
        bool exists;
        bool pinHot;
        public event EventHandler PinClicked, MenuRequested;

        public RecentRow(RecentItem item)
        {
            Item = item;
            name = item.Label;
            detail = item.Detail;
            PageInfo page = PageRegistry.Find(item.PageId);
            glyph = page != null ? page.Glyph : Glyph.File;
            exists = !RecentCheck.Missing(item.Path);
            Height = Dpi.S(38);
            TabStop = true;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = name;
        }

        // Shows the entry as not found once the background check says so.
        public void UpdateFound()
        {
            bool f = !RecentCheck.Missing(Item.Path);
            if (f != exists) { exists = f; Invalidate(); }
        }

        Rectangle PinRect()
        {
            int s = Dpi.S(28);
            return new Rectangle(Width - Dpi.S(8) - s, (Height - s) / 2, s, s);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { e.Handled = true; OnClick(EventArgs.Empty); }
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool h = PinRect().Contains(e.Location);
            if (h != pinHot) { pinHot = h; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            pinHot = false;
            base.OnMouseLeave(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right && MenuRequested != null) MenuRequested(this, EventArgs.Empty);
        }

        protected override void OnClick(EventArgs e)
        {
            Point p = PointToClient(MousePosition);
            if (MouseButtons == MouseButtons.None && PinRect().Contains(p) && hot)
            {
                if (PinClicked != null) PinClicked(this, EventArgs.Empty);
                return;
            }
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color surface = Surface;
            g.Clear(surface);
            RectangleF r = new RectangleF(0, 0, Width, Height);
            if (hot || pressed) Draw.Fill(g, r, Dpi.F(5), Theme.Over(surface, pressed ? theme.Pressed : theme.Hover));
            int s = Dpi.S(16);
            Draw.Icon(g, glyph, new RectangleF(Dpi.S(12), (Height - s) / 2f, s, s), theme.Text3);
            int x = Dpi.S(12) + s + Dpi.S(12);
            int right = Width - Dpi.S(44);
            int nw = Math.Min(Draw.Measure(name, Fonts.Ui).Width + 2, Math.Max(0, (right - x) * 2 / 3));
            Draw.Text(g, name, Fonts.Ui, new Rectangle(x, 0, nw, Height), exists ? theme.Text : theme.Text3, Draw.Line);
            x += nw + Dpi.S(12);
            Draw.Text(g, exists ? detail : "Not found \u00b7 " + detail, Fonts.Small, new Rectangle(x, 0, Math.Max(0, right - x), Height), theme.Text3, Draw.Line | TextFormatFlags.PathEllipsis);
            if (Item.Pinned || hot)
            {
                Rectangle pr = PinRect();
                if (pinHot) Draw.Fill(g, pr, Dpi.F(5), Theme.Over(surface, theme.Hover));
                int ps = Dpi.S(14);
                Draw.Icon(g, Glyph.Pin, new RectangleF(pr.X + (pr.Width - ps) / 2f, pr.Y + (pr.Height - ps) / 2f, ps, ps), Item.Pinned ? theme.Accent : theme.Text3);
            }
            if (Focused && ShowFocusCues) Draw.Stroke(g, r, Dpi.F(5), theme.Accent, Dpi.F(1.5f));
        }
    }

    // The rows of the recent list, one under the other. Its height follows the number of rows.
    public sealed class RecentPanel : Panel, IThemed
    {
        readonly List<RecentRow> rows = new List<RecentRow>();
        Theme theme = Theme.Light();
        public event Action<RecentItem> Chosen;
        public event Action<RecentItem, bool> PinToggled;
        public event Action<RecentItem, string> MenuChoice;

        public RecentPanel()
        {
            Dock = DockStyle.Top;
            Height = 0;
            AccessibleName = "Recent files";
        }

        public int Count { get { return rows.Count; } }

        public void SetItems(List<RecentItem> items)
        {
            SuspendLayout();
            foreach (RecentRow r in rows) { Controls.Remove(r); r.Dispose(); }
            rows.Clear();
            foreach (RecentItem it in items)
            {
                RecentItem item = it;
                RecentRow row = new RecentRow(item);
                row.ApplyTheme(theme);
                row.Click += delegate { if (Chosen != null) Chosen(item); };
                row.PinClicked += delegate { if (PinToggled != null) PinToggled(item, !item.Pinned); };
                row.MenuRequested += delegate { ShowMenu(row, item); };
                rows.Add(row);
                Controls.Add(row);
            }
            ResumeLayout(false);
            DoLayout();
        }

        void ShowMenu(RecentRow row, RecentItem item)
        {
            ContextMenuStrip m = Menus.New(theme);
            Menus.Add(m, "Open", delegate { if (Chosen != null) Chosen(item); });
            Menus.Add(m, item.Pinned ? "Unpin" : "Pin", delegate { if (PinToggled != null) PinToggled(item, !item.Pinned); });
            Menus.Add(m, "Copy path", delegate { Menus.Copy(item.Path); });
            Menus.Add(m, "Remove from the list", delegate { if (MenuChoice != null) MenuChoice(item, "remove"); });
            m.Show(Cursor.Position);
        }

        public void UpdateFound()
        {
            foreach (RecentRow r in rows) r.UpdateFound();
        }

        public void ApplyTheme(Theme t)
        {
            theme = t;
            BackColor = t.Bg;
            foreach (RecentRow r in rows) r.ApplyTheme(t);
        }

        void DoLayout()
        {
            int y = 0;
            foreach (RecentRow r in rows)
            {
                r.SetBounds(0, y, Width, r.Height);
                y += r.Height;
            }
            if (Height != y) Height = y;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            DoLayout();
        }
    }

    // The start page: open a file, recent files and the tasks.
    public sealed class HomePage : ToolPage
    {
        readonly WelcomeHead hero;
        readonly VersionCard version = new VersionCard();
        readonly InfoBar notice = new InfoBar();
        readonly WelcomeCard openCard;
        readonly SectionTitle recentTitle = new SectionTitle("Recent files");
        readonly RecentPanel recent = new RecentPanel();
        readonly Label recentNone = new Label();
        readonly FlowLayoutPanel recentActions;
        readonly List<Control> tasks = new List<Control>();
        List<RecentItem> shotItems;
        bool built;

        public override string Id { get { return PageIds.Home; } }
        public override string Title { get { return "Home"; } }
        public override string Hint { get { return "Open a file, or pick what you want to do."; } }

        public HomePage()
        {
            hero = new WelcomeHead(AppInfo.Name + " " + AppInfo.Version, "Analyze, build, test and publish Windows apps. Drop a file anywhere in the window to start.");
            openCard = new WelcomeCard(Glyph.Open, "Open a file or folder", "An MSI, MST, EXE, script, .intunewin file or folder. PackVice picks the page from the file type, or you can drop it here.");
            openCard.Click += delegate { OpenFile(); };
            notice.Visible = false;
            notice.Action.Click += Safe.Wrap(delegate
            {
                IHomeHost h = Host as IHomeHost;
                if (h != null) h.NoticeClicked();
                RefreshPage();
            });
            recentNone.Text = "Files you open show up here. Pin the ones you use often.";
            recentNone.AutoSize = false;
            recentNone.Height = Dpi.S(34);
            recentNone.Tag = "muted";
            recentNone.Dock = DockStyle.Top;
            recentNone.TextAlign = ContentAlignment.MiddleLeft;
            recentNone.Padding = new Padding(Dpi.S(12), 0, 0, 0);
            Button clear = Ui.Button("Clear the list (not the pinned ones)", delegate { RecentFiles.Clear(); RecentCheck.Reset(); RefreshPage(); });
            recentActions = Ui.Row(clear);
            recentActions.Dock = DockStyle.Top;
            recent.Chosen += delegate (RecentItem item)
            {
                IHomeHost h = Host as IHomeHost;
                if (h != null) h.OpenRecent(item);
            };
            recent.PinToggled += delegate (RecentItem item, bool pin) { RecentFiles.Pin(item.Path, pin); RefreshPage(); };
            recent.MenuChoice += delegate (RecentItem item, string what) { if (what == "remove") { RecentFiles.Remove(item.Path); RefreshPage(); } };
            RecentCheck.Changed += OnChecked;
            version.Clicked += delegate (string action)
            {
                IHomeHost h = Host as IHomeHost;
                if (h != null) h.VersionClicked(action);
            };

            hero.Dock = version.Dock = notice.Dock = openCard.Dock = recentTitle.Dock = DockStyle.Top;
            List<Control> built2 = new List<Control>();
            string group = null;
            FlowLayoutPanel flow = null;
            foreach (PageInfo p in PageRegistry.All)
            {
                if (p.Id == PageIds.Home || p.Group == PageGroups.Bottom || PageRegistry.HiddenByPolicy(p)) continue;
                if (p.Group != group)
                {
                    group = p.Group;
                    SectionTitle st = new SectionTitle(group);
                    st.Dock = DockStyle.Top;
                    flow = new FlowLayoutPanel();
                    flow.Dock = DockStyle.Top;
                    flow.AutoSize = true;
                    flow.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                    flow.WrapContents = true;
                    flow.Margin = new Padding(0);
                    built2.Add(st);
                    built2.Add(flow);
                }
                TaskCard c = new TaskCard(p);
                c.Chosen += delegate (PageInfo target) { Go(target.Id, null); };
                flow.Controls.Add(c);
            }
            tasks.AddRange(built2);
            // Docked from the bottom of the page up, so the first control ends up at the top.
            for (int i = built2.Count - 1; i >= 0; i--) Body.Controls.Add(built2[i]);
            Body.Controls.Add(recentActions);
            Body.Controls.Add(recentNone);
            Body.Controls.Add(recent);
            Body.Controls.Add(recentTitle);
            Body.Controls.Add(openCard);
            Body.Controls.Add(notice);
            Body.Controls.Add(version);
            Body.Controls.Add(hero);
            Body.Resize += delegate { Place(); };
        }

        void OnChecked()
        {
            try { BeginInvoke((MethodInvoker)delegate { recent.UpdateFound(); }); }
            catch (Exception) { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) RecentCheck.Changed -= OnChecked;
            base.Dispose(disposing);
        }

        // The heights of the cards that measure themselves.
        void Place()
        {
            int w = Math.Max(Dpi.S(300), Body.ClientSize.Width - Body.Padding.Horizontal);
            hero.Height = hero.Measure(w) + Dpi.S(10);
            openCard.Height = openCard.Measure(w) + Dpi.S(8);
            notice.Height = Dpi.S(52);
            version.Height = Dpi.S(72);
        }

        // Shows what the version card says now. Called by the window when a check starts or ends.
        public void RefreshVersion()
        {
            IHomeHost h = Host as IHomeHost;
            if (h == null) return;
            version.Show(h.Version);
            // The notice under it is about an upgrade that just happened; an update that is out is on the card.
            RefreshNotice(h);
        }

        void RefreshNotice(IHomeHost h)
        {
            string text = h != null ? h.NoticeText : null;
            notice.Visible = text != null;
            if (text != null)
            {
                notice.Message = text;
                notice.Action.Text = h.NoticeAction ?? "OK";
                notice.Action.AutoWidth();
                notice.Action.Width += Dpi.S(8);
                notice.PerformLayout();
            }
        }

        public override void Activate(ShellContext ctx, string state)
        {
            base.Activate(ctx, state);
            built = true;
            RefreshPage();
        }

        public override void RefreshPage()
        {
            if (!built) return;
            IHomeHost h = Host as IHomeHost;
            if (h != null) version.Show(h.Version);
            RefreshNotice(h);
            List<RecentItem> items = shotItems ?? RecentFiles.List();
            recent.SetItems(items);
            recentNone.Visible = items.Count == 0;
            recentActions.Visible = items.Count > 0;
            recentTitle.Visible = true;
            if (shotItems == null)
            {
                List<string> paths = new List<string>();
                foreach (RecentItem it in items) paths.Add(it.Path);
                RecentCheck.Check(paths);
            }
            Place();
            Body.PerformLayout();
        }

        // A screenshot shows made-up recent files.
        public override void Shot(ShotRequest r)
        {
            DateTime now = DateTime.UtcNow;
            shotItems = new List<RecentItem>();
            shotItems.Add(Made(@"C:\Packages\Example Notes\Example Notes Setup.exe", PageIds.Analyze, now.AddMinutes(-4), true));
            shotItems.Add(Made(@"C:\Packages\Example Notes\Example Notes 2.1.msi", PageIds.MsiEditor, now.AddHours(-1), true));
            shotItems.Add(Made(@"C:\Packages\Sample Sync\Sample Sync.intunewin", PageIds.IntunePackage, now.AddHours(-5), false));
            shotItems.Add(Made(@"C:\Packages\Demo Viewer\Demo Viewer.pvproj", PageIds.BuildMsi, now.AddDays(-1), false));
            shotItems.Add(Made(@"C:\Packages\Scripts\Set-ExamplePolicy.ps1", PageIds.Script, now.AddDays(-2), false));
            RefreshPage();
        }

        static RecentItem Made(string path, string page, DateTime utc, bool pinned)
        {
            RecentItem i = new RecentItem();
            i.Path = path;
            i.PageId = page;
            i.Utc = utc;
            i.Pinned = pinned;
            return i;
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Clear the recent files", "Remove every entry that is not pinned", delegate { RecentFiles.Clear(); RecentCheck.Reset(); RefreshPage(); }));
            return l;
        }

        void OpenFile()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "Open";
                d.Filter = "All files|*.*";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                string route = FileRoutes.PageFor(d.FileName);
                if (Go(route, Handoff.ForPath(d.FileName))) Host.AddRecent(d.FileName, route);
            }
        }
    }
}
