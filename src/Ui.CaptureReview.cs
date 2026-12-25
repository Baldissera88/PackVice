namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Drawing;
    using System.Globalization;
    using System.Windows.Forms;

    // What a capture found, with a tick for what goes into the package, and the facts of the package.
    public sealed class CaptureReview : TableLayoutPanel
    {
        sealed class Line
        {
            public CaptureItem Item;
            public string Name, Where, Detail;
        }

        public readonly TextBox PackageName = Ui.Text("");
        public readonly TextBox Manufacturer = Ui.Text("");
        public readonly TextBox Version = Ui.Text("1.0.0");
        public readonly TextBox Publisher = Ui.Text("");

        readonly TabStrip tabs = new TabStrip();
        readonly TextBox search = Ui.Text("");
        readonly CheckBox showLeft = Ui.Check("Show what is left out", true);
        readonly DataGridView grid = new DataGridView();
        readonly Label summary = new Label();
        readonly List<Line> lines = new List<Line>();
        readonly Card output;
        CaptureData data;

        public event EventHandler ExclusionsClicked;

        public CaptureData Data { get { return data; } }

        public CaptureReview()
        {
            ColumnCount = 1;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Dock = DockStyle.Fill;
            Margin = new Padding(0);

            tabs.SetTabs("Files", "Registry", "Shortcuts and services");
            tabs.Dock = DockStyle.Fill;
            tabs.Margin = new Padding(0);
            RowStyles.Add(new RowStyle(SizeType.Absolute, Dpi.S(38)));
            Controls.Add(tabs, 0, 0);

            TableLayoutPanel bar = new TableLayoutPanel();
            bar.ColumnCount = 4;
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Dpi.S(280)));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.Dock = DockStyle.Fill;
            bar.Margin = new Padding(0, Dpi.S(6), 0, Dpi.S(4));
            search.Dock = DockStyle.Fill;
            search.Margin = new Padding(0, Dpi.S(3), Dpi.S(12), 0);
            search.AccessibleName = "Search";
            bar.Controls.Add(search, 0, 0);
            showLeft.Margin = new Padding(0, Dpi.S(4), 0, 0);
            bar.Controls.Add(showLeft, 1, 0);
            summary.AutoSize = true;
            summary.Tag = "muted";
            summary.Margin = new Padding(Dpi.S(16), Dpi.S(6), 0, 0);
            bar.Controls.Add(summary, 2, 0);
            Button exclusions = Ui.Button("Exclusions...", delegate { if (ExclusionsClicked != null) ExclusionsClicked(this, EventArgs.Empty); });
            exclusions.Margin = new Padding(0);
            bar.Controls.Add(exclusions, 3, 0);
            RowStyles.Add(new RowStyle(SizeType.Absolute, Dpi.S(42)));
            Controls.Add(bar, 0, 1);

            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.RowHeadersVisible = false;
            grid.VirtualMode = true;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            grid.Dock = DockStyle.Fill;
            grid.Margin = new Padding(0, 0, 0, Dpi.S(8));
            DataGridViewCheckBoxColumn use = new DataGridViewCheckBoxColumn();
            use.HeaderText = "Use";
            use.FillWeight = 22;
            use.MinimumWidth = Dpi.S(46);
            grid.Columns.Add(use);
            Column("Name", 100);
            Column("Folder", 165);
            Column("Size", 85);
            Column("Why left out", 110);
            grid.CellValueNeeded += ValueNeeded;
            grid.CellValuePushed += ValuePushed;
            grid.CurrentCellDirtyStateChanged += delegate { if (grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewCheckBoxCell) grid.CommitEdit(DataGridViewDataErrorContexts.Commit); };
            RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Controls.Add(grid, 0, 2);

            FieldGrid g = new FieldGrid();
            g.ColumnCount = 4;
            g.ColumnStyles.Clear();
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            Field(g, 0, 0, "Product name", PackageName);
            Field(g, 2, 0, "Version", Version);
            Field(g, 0, 1, "Manufacturer", Manufacturer);
            Field(g, 2, 1, "MSIX publisher", Publisher);
            Label note = new Label();
            note.Text = "The MSIX publisher is the subject of your code signing certificate, such as CN=Example Software, O=Example, C=DK.";
            note.Tag = "muted";
            note.AutoSize = true;
            note.Margin = new Padding(0, 2, 0, 0);
            g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            g.Controls.Add(note, 0, 2);
            g.SetColumnSpan(note, 4);
            output = new Card("Package", g);
            output.Dock = DockStyle.Fill;
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(output, 0, 3);

            tabs.SelectedChanged += delegate { Fill(); };
            search.TextChanged += delegate { Fill(); };
            showLeft.CheckedChanged += delegate { Fill(); };
        }

        static void Field(FieldGrid g, int column, int row, string label, TextBox box)
        {
            while (g.RowStyles.Count <= row) g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Label l = new Label();
            l.Text = label;
            l.AutoSize = true;
            l.Anchor = AnchorStyles.Left;
            l.Margin = new Padding(column == 0 ? 0 : Dpi.S(20), 6, 10, 4);
            g.Controls.Add(l, column, row);
            box.Dock = DockStyle.Fill;
            box.Margin = new Padding(0, 3, 4, 3);
            box.AccessibleName = label;
            g.Controls.Add(box, column + 1, row);
        }

        void Column(string title, int weight)
        {
            DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn();
            c.HeaderText = title;
            c.FillWeight = weight;
            c.ReadOnly = true;
            c.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.Columns.Add(c);
        }

        public void ThemeChanged()
        {
            Parts.FixGrid(grid);
            grid.Invalidate();
        }

        public void Show(CaptureData d)
        {
            data = d;
            Fill();
        }

        public int Tab
        {
            get { return tabs.Selected; }
            set { tabs.Selected = value; }
        }

        static string SizeText(long n) { return Analyzer.FormatSize(n); }

        void Fill()
        {
            lines.Clear();
            if (data != null)
            {
                string[] headers = tabs.Selected == 1 ? new string[] { "Value", "Key", "Data" }
                    : tabs.Selected == 2 ? new string[] { "Name", "Program", "Kind" } : new string[] { "Name", "Folder", "Size" };
                for (int i = 0; i < 3; i++) grid.Columns[i + 1].HeaderText = headers[i];
                if (tabs.Selected == 0)
                    foreach (CapturedFile f in data.Files)
                    {
                        int slash = f.Relative.LastIndexOf('\\');
                        Add(f, f.Relative.Substring(slash + 1) + (f.Change == "changed" ? "  (changed)" : ""), "[" + f.Token + "]" + (slash > 0 ? "\\" + f.Relative.Substring(0, slash) : ""), SizeText(f.Size));
                    }
                else if (tabs.Selected == 1)
                    foreach (CapturedRegistry r in data.Registry)
                        Add(r, r.Name == null ? "(the key)" : r.Name.Length == 0 ? "(default)" : r.Name, r.Root + "\\" + r.Key + (r.View32 ? "  (32-bit)" : ""), Value(r));
                else
                {
                    foreach (CapturedShortcut s in data.Shortcuts) Add(s, s.Name, s.Target ?? "", s.Token == "Desktop" || s.Token == "UserDesktop" ? "Desktop shortcut" : "Start menu shortcut");
                    foreach (CapturedService s in data.Services) Add(s, s.DisplayName ?? s.Name, s.ImagePath, s.Start == 2 ? "Service, automatic" : s.Start == 4 ? "Service, disabled" : "Service, manual");
                }
                lines.Sort(delegate (Line a, Line b)
                {
                    int c = (a.Item.Reason == null ? 0 : 1).CompareTo(b.Item.Reason == null ? 0 : 1);
                    if (c != 0) return c;
                    c = string.Compare(a.Where, b.Where, StringComparison.OrdinalIgnoreCase);
                    return c != 0 ? c : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                });
            }
            grid.RowCount = 0;
            grid.RowCount = lines.Count;
            grid.Invalidate();
            Count();
        }

        static string Value(CapturedRegistry r)
        {
            if (r.Value == null) return "";
            string[] multi = r.Value as string[];
            byte[] bytes = r.Value as byte[];
            if (multi != null) return string.Join("; ", multi);
            if (bytes != null) return bytes.Length.ToString(CultureInfo.InvariantCulture) + " bytes";
            string s = Convert.ToString(r.Value, CultureInfo.InvariantCulture);
            return s.Length > 200 ? s.Substring(0, 200) + "..." : s;
        }

        void Add(CaptureItem item, string name, string where, string detail)
        {
            if (!showLeft.Checked && item.Reason != null && !item.Selected) return;
            string find = search.Text.Trim();
            if (find.Length > 0 && (name + "\n" + where + "\n" + detail + "\n" + item.Reason).IndexOf(find, StringComparison.OrdinalIgnoreCase) < 0) return;
            Line l = new Line();
            l.Item = item;
            l.Name = name;
            l.Where = where;
            l.Detail = detail;
            lines.Add(l);
        }

        void Count()
        {
            if (data == null) { summary.Text = ""; return; }
            summary.Text = data.SelectedCount.ToString(CultureInfo.InvariantCulture) + " ticked"
                + (data.Problems.Count > 0 ? ". " + data.Problems.Count.ToString(CultureInfo.InvariantCulture) + " could not be read (see Activity)." : "");
        }

        void ValueNeeded(object sender, DataGridViewCellValueEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= lines.Count) return;
            Line l = lines[e.RowIndex];
            switch (e.ColumnIndex)
            {
                case 0: e.Value = l.Item.Selected; break;
                case 1: e.Value = l.Name; break;
                case 2: e.Value = l.Where; break;
                case 3: e.Value = l.Detail; break;
                default: e.Value = l.Item.Reason ?? ""; break;
            }
        }

        void ValuePushed(object sender, DataGridViewCellValueEventArgs e)
        {
            if (e.ColumnIndex != 0 || e.RowIndex < 0 || e.RowIndex >= lines.Count) return;
            CaptureItem item = lines[e.RowIndex].Item;
            // Per-user items and files without a copy cannot go into a package.
            item.Selected = !item.Fixed && e.Value is bool && (bool)e.Value;
            grid.InvalidateRow(e.RowIndex);
            Count();
        }
    }
}
