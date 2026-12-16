using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace PackVice
{
    // Compare two MSI files (each with an optional MST), or run the deployment checks on one.
    public class MsiComparePage : ToolPage
    {
        // How an MSI is opened. Tests and screenshots replace it.
        public static Func<string, string, IMsiSource> OpenSource = delegate (string msi, string mst)
        {
            return MsiDbSource.Open(msi, string.IsNullOrEmpty(mst) ? null : mst);
        };

        const int MaxGridRows = 3000;

        readonly TextBox msiA = Ui.Text(""), mstA = Ui.Text(""), msiB = Ui.Text(""), mstB = Ui.Text("");
        readonly CheckBox hideSystem = Ui.Check("Hide system tables", true);
        readonly CheckBox ignorePackage = Ui.Check("Ignore the package code", true);
        readonly CheckBox changedOnly = Ui.Check("Changed tables only", true);
        readonly Label status = new Label();
        readonly TabStrip tabs = new TabStrip();
        readonly Panel diffPanel = new Panel(), summaryPanel = new Panel(), checksPanel = new Panel();
        readonly ListView tableList = new ListView();
        readonly DataGridView rowGrid = new DataGridView();
        readonly DataGridView summaryGrid = new DataGridView();
        readonly ListView findingList = new ListView();
        readonly CodePanel detail = new CodePanel();
        readonly ComboBox checkTarget = new ComboBox();
        readonly Label checkCounts = new Label();
        FlatButton compareButton, exportHtml, exportCsv, showInEditor, swapButton;

        MsiDiff diff;
        List<MsiFinding> foundA, foundB;
        string titleA, titleB, pathA, pathB;
        TableDiff shown;

        public override string Id { get { return PageIds.MsiCompare; } }
        public override string Title { get { return "Compare and check"; } }
        public override string Hint { get { return "Compare two MSI files table by table, or check one for things that go wrong in a deployment."; } }

        public MsiComparePage()
        {
            compareButton = Parts.Head("Compare", Glyph.Merge, delegate { Start(); });
            exportCsv = Parts.Side("Export CSV", Glyph.Save, delegate { Export(false); });
            exportHtml = Parts.Side("Export HTML", Glyph.Save, delegate { Export(true); });
            AddHeadButton(compareButton);
            AddHeadButton(exportHtml);
            AddHeadButton(exportCsv);
            exportHtml.Enabled = false;
            exportCsv.Enabled = false;

            // The files: A and B in two rows, each with its optional transform.
            TableLayoutPanel g = new TableLayoutPanel();
            g.ColumnCount = 6;
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
            g.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            g.AutoSize = true;
            g.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            g.Margin = new Padding(0);
            AddFileRow(g, 0, "MSI A", msiA, "Windows Installer (*.msi)|*.msi", "MST", mstA);
            AddFileRow(g, 1, "MSI B", msiB, "Windows Installer (*.msi)|*.msi", "MST", mstB);
            swapButton = Parts.Side("Swap A and B", Glyph.Merge, delegate { Swap(); });
            Control options = Parts.Wrap(swapButton, hideSystem, ignorePackage);
            g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            options.Margin = new Padding(0, Dpi.S(4), 0, 0);
            g.Controls.Add(options, 0, 2);
            g.SetColumnSpan(options, 6);
            Card files = new Card(null, g);
            files.Dock = DockStyle.Top;

            status.AutoSize = false;
            status.Dock = DockStyle.Top;
            status.Height = Dpi.S(30);
            status.TextAlign = ContentAlignment.MiddleLeft;
            status.Padding = new Padding(Dpi.S(4), 0, 0, 0);
            status.Tag = "muted";
            status.Text = "Choose one MSI to check it, or two to compare them.";

            tabs.SetTabs("Differences", "Summary information", "Checks");
            tabs.Dock = DockStyle.Top;
            tabs.SelectedChanged += delegate { ShowTab(); };

            BuildDifferences();
            BuildSummary();
            BuildChecks();

            Body.AutoScroll = false;
            Body.Controls.Add(diffPanel);
            Body.Controls.Add(summaryPanel);
            Body.Controls.Add(checksPanel);
            Body.Controls.Add(tabs);
            Body.Controls.Add(status);
            Panel gap = new Panel();
            gap.Dock = DockStyle.Top;
            gap.Height = Dpi.S(10);
            Body.Controls.Add(gap);
            Body.Controls.Add(files);
            ShowTab();
        }

        // ---------- building ----------

        static void AddFileRow(TableLayoutPanel g, int row, string label, TextBox msi, string filter, string mstLabel, TextBox mst)
        {
            g.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Label l = new Label();
            l.Text = label;
            l.AutoSize = true;
            l.Anchor = AnchorStyles.Left;
            l.Margin = new Padding(0, Dpi.S(6), Dpi.S(10), Dpi.S(4));
            g.Controls.Add(l, 0, row);
            msi.Dock = DockStyle.Fill;
            msi.Margin = new Padding(0, Dpi.S(3), Dpi.S(4), Dpi.S(3));
            g.Controls.Add(msi, 1, row);
            Button b1 = Ui.BrowseFile(msi, filter, false);
            b1.Margin = new Padding(0, Dpi.S(2), Dpi.S(14), Dpi.S(2));
            g.Controls.Add(b1, 2, row);
            Label l2 = new Label();
            l2.Text = mstLabel;
            l2.AutoSize = true;
            l2.Anchor = AnchorStyles.Left;
            l2.Margin = new Padding(0, Dpi.S(6), Dpi.S(8), Dpi.S(4));
            g.Controls.Add(l2, 3, row);
            mst.Dock = DockStyle.Fill;
            mst.Margin = new Padding(0, Dpi.S(3), Dpi.S(4), Dpi.S(3));
            g.Controls.Add(mst, 4, row);
            Button b2 = Ui.BrowseFile(mst, "Transforms (*.mst)|*.mst", false);
            b2.Margin = new Padding(0, Dpi.S(2), 0, Dpi.S(2));
            g.Controls.Add(b2, 5, row);
        }

        void BuildDifferences()
        {
            diffPanel.Dock = DockStyle.Fill;
            changedOnly.CheckedChanged += delegate { FillTables(); };

            tableList.View = System.Windows.Forms.View.Details;
            tableList.FullRowSelect = true;
            tableList.HideSelection = false;
            tableList.MultiSelect = false;
            tableList.Columns.Add("Table", Dpi.S(150));
            tableList.Columns.Add("Change", Dpi.S(70));
            tableList.Columns.Add("Rows", Dpi.S(110));
            Parts.ThemedList(tableList, delegate { return Theme; });
            tableList.Dock = DockStyle.Fill;
            tableList.SelectedIndexChanged += delegate
            {
                if (tableList.SelectedItems.Count > 0) ShowTable((TableDiff)tableList.SelectedItems[0].Tag);
            };
            Panel left = new Panel();
            left.Dock = DockStyle.Fill;
            changedOnly.Dock = DockStyle.Top;
            left.Controls.Add(tableList);
            left.Controls.Add(changedOnly);

            rowGrid.Dock = DockStyle.Fill;
            rowGrid.ReadOnly = true;
            rowGrid.AllowUserToAddRows = false;
            rowGrid.AllowUserToDeleteRows = false;
            rowGrid.RowHeadersVisible = false;
            rowGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells;
            rowGrid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            rowGrid.BorderStyle = BorderStyle.None;
            rowGrid.AllowUserToResizeRows = false;

            SplitContainer split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.FixedPanel = FixedPanel.Panel1;
            split.Panel1.Controls.Add(left);
            split.Panel2.Controls.Add(rowGrid);
            bool placed = false;
            split.SizeChanged += delegate
            {
                if (placed || split.Width < Dpi.S(500)) return;
                placed = true;
                try { split.SplitterDistance = Dpi.S(340); } catch (Exception) { }
            };
            diffPanel.Controls.Add(split);
        }

        void BuildSummary()
        {
            summaryPanel.Dock = DockStyle.Fill;
            summaryGrid.Dock = DockStyle.Fill;
            summaryGrid.ReadOnly = true;
            summaryGrid.AllowUserToAddRows = false;
            summaryGrid.RowHeadersVisible = false;
            summaryGrid.BorderStyle = BorderStyle.None;
            summaryGrid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            summaryGrid.Columns.Add("Field", "Field");
            summaryGrid.Columns.Add("Old", "MSI A");
            summaryGrid.Columns.Add("New", "MSI B");
            summaryGrid.Columns[0].FillWeight = 30;
            summaryPanel.Controls.Add(summaryGrid);
        }

        void BuildChecks()
        {
            checksPanel.Dock = DockStyle.Fill;

            checkTarget.DropDownStyle = ComboBoxStyle.DropDownList;
            checkTarget.Items.Add("MSI A");
            checkTarget.Items.Add("MSI B");
            checkTarget.SelectedIndex = 0;
            checkTarget.Width = Dpi.S(110);
            checkTarget.SelectedIndexChanged += delegate { ShowFindings(); };
            Label lead = new Label();
            lead.Text = "Checks on";
            lead.AutoSize = true;
            lead.Margin = new Padding(0, Dpi.S(6), Dpi.S(8), 0);
            checkCounts.AutoSize = true;
            checkCounts.Tag = "muted";
            checkCounts.Margin = new Padding(Dpi.S(12), Dpi.S(6), 0, 0);
            FlowLayoutPanel bar = Ui.Row(lead, checkTarget, checkCounts);
            bar.Dock = DockStyle.Top;
            bar.AutoSize = false;
            bar.Height = Dpi.S(34);

            findingList.View = System.Windows.Forms.View.Details;
            findingList.FullRowSelect = true;
            findingList.HideSelection = false;
            findingList.MultiSelect = false;
            findingList.Columns.Add("Severity", Dpi.S(80));
            findingList.Columns.Add("Id", Dpi.S(60));
            findingList.Columns.Add("Finding", Dpi.S(430));
            findingList.Columns.Add("Where", Dpi.S(250));
            Parts.ThemedList(findingList, delegate { return Theme; });
            findingList.Dock = DockStyle.Fill;
            findingList.SelectedIndexChanged += delegate { ShowFinding(); };

            showInEditor = Parts.Side("Show in MSI editor", Glyph.Rows, delegate { ShowInEditor(); });
            showInEditor.Enabled = false;
            Panel buttonRow = new Panel();
            buttonRow.Dock = DockStyle.Top;
            buttonRow.Height = Dpi.S(38);
            buttonRow.Padding = new Padding(0, Dpi.S(6), 0, 0);
            showInEditor.Location = new Point(0, Dpi.S(6));
            buttonRow.Controls.Add(showInEditor);
            detail.Dock = DockStyle.Fill;
            detail.Box.WordWrap = true;
            detail.Box.ScrollBars = ScrollBars.Vertical;
            detail.Box.Font = Fonts.Ui;
            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = Dpi.S(130);
            bottom.Controls.Add(detail);
            bottom.Controls.Add(buttonRow);

            checksPanel.Controls.Add(findingList);
            checksPanel.Controls.Add(bottom);
            checksPanel.Controls.Add(bar);
        }

        void ShowTab()
        {
            diffPanel.Visible = tabs.Selected == 0;
            summaryPanel.Visible = tabs.Selected == 1;
            checksPanel.Visible = tabs.Selected == 2;
        }

        // ---------- opening and handoffs ----------

        public override bool CanOpen(string p)
        {
            return p.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".mst", StringComparison.OrdinalIgnoreCase);
        }

        // A file dropped or opened here: the first MSI is A, the next is B. A transform goes with the last MSI.
        public override void Open(string p)
        {
            if (p.EndsWith(".mst", StringComparison.OrdinalIgnoreCase))
            {
                if (msiB.Text.Length > 0) mstB.Text = p; else mstA.Text = p;
                return;
            }
            if (msiA.Text.Length == 0) msiA.Text = p;
            else msiB.Text = p;
            if (msiA.Text.Length > 0 && msiB.Text.Length > 0) Start();
        }

        public override void Receive(Handoff h)
        {
            if (h == null) return;
            if (h.Action == HandoffActions.Compare && h.Paths != null && h.Paths.Length >= 2)
            {
                msiA.Text = h.Paths[0];
                msiB.Text = h.Paths[1];
                mstA.Text = mstB.Text = "";
                Start();
                return;
            }
            if (h.Action == HandoffActions.Check && !string.IsNullOrEmpty(h.Path))
            {
                msiA.Text = h.Path;
                msiB.Text = mstA.Text = mstB.Text = "";
                tabs.Selected = 2;
                Start();
                return;
            }
            base.Receive(h);
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Compare or check", "Run with the files in the boxes", delegate { Start(); }));
            l.Add(new PageCommand("Swap A and B", "Exchange the two MSI files", delegate { Swap(); }));
            PageCommand c = new PageCommand("Export report as HTML", "Save the result as one HTML file", delegate { Export(true); });
            c.Enabled = diff != null || foundA != null;
            l.Add(c);
            c = new PageCommand("Export report as CSV", "Save the result as a CSV file", delegate { Export(false); });
            c.Enabled = diff != null || foundA != null;
            l.Add(c);
            return l;
        }

        void Swap()
        {
            string t = msiA.Text; msiA.Text = msiB.Text; msiB.Text = t;
            t = mstA.Text; mstA.Text = mstB.Text; mstB.Text = t;
        }

        // ---------- running ----------

        void Start()
        {
            string a = Parts.Clean(msiA.Text), b = Parts.Clean(msiB.Text);
            string ta = Parts.Clean(mstA.Text), tb = Parts.Clean(mstB.Text);
            if (a.Length == 0 && b.Length > 0) { a = b; ta = tb; b = ""; tb = ""; }
            if (a.Length == 0) { Error(new ArgumentException("Choose an MSI.")); return; }
            MsiCompareOptions o = new MsiCompareOptions();
            o.HideSystemTables = hideSystem.Checked;
            o.IgnorePackageCode = ignorePackage.Checked;
            MsiDiff d = null;
            List<MsiFinding> fa = null, fb = null;
            bool both = b.Length > 0;
            Run(both ? "Comparing " + Path.GetFileName(a) + " with " + Path.GetFileName(b) : "Checking " + Path.GetFileName(a), delegate ()
            {
                // The files can be on a share: they are looked for here, off the window thread.
                if (!File.Exists(a)) throw new FileNotFoundException("MSI A was not found: " + a + ". Check the path and that the drive or share is connected.");
                if (b.Length > 0 && !File.Exists(b)) throw new FileNotFoundException("MSI B was not found: " + b + ". Check the path and that the drive or share is connected.");
                if (ta.Length > 0 && !File.Exists(ta)) throw new FileNotFoundException("The transform for A was not found: " + ta + ".");
                if (tb.Length > 0 && !File.Exists(tb)) throw new FileNotFoundException("The transform for B was not found: " + tb + ".");
                using (IMsiSource sa = OpenSource(a, ta))
                {
                    fa = MsiChecks.Run(sa);
                    if (!both) return;
                    using (IMsiSource sb = OpenSource(b, tb))
                    {
                        d = MsiCompare.Compare(sa, sb, o);
                        fb = MsiChecks.Run(sb);
                    }
                }
            }, delegate ()
            {
                pathA = a;
                pathB = both ? b : null;
                titleA = Describe(a, ta);
                titleB = both ? Describe(b, tb) : null;
                Show(d, fa, fb);
                tabs.Selected = both ? (tabs.Selected == 2 ? 2 : 0) : 2;
                Usage.Count(both ? UsageCounters.MsiCompare : UsageCounters.MsiCheck);
                Log(both ? "Compared " + Path.GetFileName(a) + " with " + Path.GetFileName(b) + ". " + d.SummaryLine() : "Checked " + Path.GetFileName(a) + ": " + CountText(fa));
                int errors = MsiChecks.Count(fa, FindingSeverity.Error) + (fb != null ? MsiChecks.Count(fb, FindingSeverity.Error) : 0);
                string line = both ? "Compared " + Path.GetFileName(a) + " with " + Path.GetFileName(b) + ". " + d.SummaryLine() : "Checked " + Path.GetFileName(a) + ". " + CountText(fa);
                ResultAction exp = new ResultAction("Export HTML", Glyph.Save, delegate { Export(true); });
                if (errors > 0) ShowResult(ResultKind.Failed, line, "The checks found errors. Open the Checks tab for what to fix.", exp);
                else ShowDone(line, "", exp);
            });
        }

        static string Describe(string msi, string mst)
        {
            return Path.GetFileName(msi) + (string.IsNullOrEmpty(mst) ? "" : " + " + Path.GetFileName(mst));
        }

        static string CountText(List<MsiFinding> f)
        {
            if (f == null) return "";
            return MsiChecks.Count(f, FindingSeverity.Error) + " errors, " + MsiChecks.Count(f, FindingSeverity.Warning) + " warnings, " + MsiChecks.Count(f, FindingSeverity.Info) + " notes.";
        }

        // Puts a result on the three tabs.
        void Show(MsiDiff d, List<MsiFinding> fa, List<MsiFinding> fb)
        {
            diff = d;
            foundA = fa;
            foundB = fb;
            checkTarget.Enabled = fb != null;
            if (fb == null) checkTarget.SelectedIndex = 0;
            bool any = d != null || fa != null;
            exportHtml.Enabled = any;
            exportCsv.Enabled = any;
            exportHtml.Invalidate();
            exportCsv.Invalidate();
            status.Text = d != null ? d.SummaryLine() : "Checks on " + titleA + ": " + CountText(fa);
            FillTables();
            FillSummary();
            ShowFindings();
        }

        // ---------- differences ----------

        void FillTables()
        {
            tableList.BeginUpdate();
            tableList.Items.Clear();
            if (diff != null)
            {
                foreach (TableDiff t in diff.Tables)
                {
                    if (changedOnly.Checked && t.Status == DiffKind.Same) continue;
                    ListViewItem li = new ListViewItem(new string[] { t.Name, t.Status.ToString(), t.Status == DiffKind.Same ? "" : RowsText(t) });
                    li.Tag = t;
                    li.ForeColor = Tone(t.Status);
                    tableList.Items.Add(li);
                }
            }
            tableList.EndUpdate();
            rowGrid.Columns.Clear();
            shown = null;
            if (tableList.Items.Count > 0) tableList.Items[0].Selected = true;
        }

        static string RowsText(TableDiff t)
        {
            StringBuilder sb = new StringBuilder();
            if (t.Added > 0) sb.Append("+" + t.Added + " ");
            if (t.Removed > 0) sb.Append("-" + t.Removed + " ");
            if (t.Changed > 0) sb.Append("~" + t.Changed);
            if (sb.Length == 0 && t.ColumnChanges.Count > 0) sb.Append("columns");
            return sb.ToString().Trim();
        }

        Color Tone(DiffKind k)
        {
            if (k == DiffKind.Added) return Theme.OkFg;
            if (k == DiffKind.Removed) return Theme.ErrFg;
            if (k == DiffKind.Changed) return Theme.WarnFg;
            return Theme.Text2;
        }

        static int IndexOf(List<MsiColumn> cols, string name)
        {
            if (cols == null) return -1;
            for (int i = 0; i < cols.Count; i++) if (cols[i].Name == name) return i;
            return -1;
        }

        static string Cell(List<MsiColumn> cols, object[] row, string name)
        {
            int i = IndexOf(cols, name);
            return i < 0 || row == null || i >= row.Length ? "" : MsiCompare.CellText(row[i]);
        }

        void ShowTable(TableDiff t)
        {
            shown = t;
            rowGrid.SuspendLayout();
            rowGrid.Columns.Clear();
            rowGrid.Rows.Clear();
            List<string> names = new List<string>();
            if (t.ColumnsOld != null) foreach (MsiColumn c in t.ColumnsOld) names.Add(c.Name);
            if (t.ColumnsNew != null) foreach (MsiColumn c in t.ColumnsNew) if (!names.Contains(c.Name)) names.Add(c.Name);
            rowGrid.Columns.Add("Change", "");
            foreach (string n in names) rowGrid.Columns.Add(n, n);
            rowGrid.Columns[0].Width = Dpi.S(70);
            Color okBack = Theme.Mix(Theme.Card, Theme.OkFg, 0.16f), errBack = Theme.Mix(Theme.Card, Theme.ErrFg, 0.16f);
            int count = 0;
            foreach (RowDiff r in t.Rows)
            {
                if (count >= MaxGridRows) break;
                if (r.Kind == DiffKind.Added) { AddRow("Added", names, t.ColumnsNew, r.New, null, true, okBack, Theme.OkFg); count++; }
                else if (r.Kind == DiffKind.Removed) { AddRow("Removed", names, t.ColumnsOld, r.Old, null, true, errBack, Theme.ErrFg); count++; }
                else
                {
                    List<string> changed = new List<string>();
                    foreach (CellDiff c in r.Cells) changed.Add(c.Column);
                    AddRow("Old", names, t.ColumnsOld, r.Old, r, false, errBack, Theme.ErrFg);
                    AddRow("New", names, t.ColumnsNew, r.New, r, false, okBack, Theme.OkFg);
                    count += 2;
                }
            }
            if (t.Rows.Count == 0 && t.ColumnChanges.Count > 0)
                foreach (string cc in t.ColumnChanges) { int n = rowGrid.Rows.Add(); rowGrid.Rows[n].Cells[0].Value = "Column"; rowGrid.Rows[n].Cells[Math.Min(1, rowGrid.Columns.Count - 1)].Value = cc; }
            rowGrid.ResumeLayout();
            string note = t.ColumnChanges.Count > 0 && t.Rows.Count > 0 ? " Column changes: " + string.Join("; ", t.ColumnChanges.ToArray()) : "";
            status.Text = (diff != null ? diff.SummaryLine() : "") + (t.Rows.Count > MaxGridRows ? " Showing the first " + MaxGridRows + " rows of " + t.Name + ". Export the report for all rows." : "") + note;
        }

        // A whole row for an added or removed row; for a changed row only the cells that differ are marked.
        void AddRow(string label, List<string> names, List<MsiColumn> cols, object[] row, RowDiff changedRow, bool markAll, Color back, Color fore)
        {
            int n = rowGrid.Rows.Add();
            DataGridViewRow gr = rowGrid.Rows[n];
            gr.Cells[0].Value = label;
            gr.Cells[0].Style.ForeColor = fore;
            gr.Cells[0].Style.Font = Fonts.UiSemibold;
            for (int i = 0; i < names.Count; i++)
            {
                string text = Cell(cols, row, names[i]);
                bool mark = markAll;
                if (changedRow != null)
                    foreach (CellDiff c in changedRow.Cells)
                        if (c.Column == names[i])
                        {
                            mark = true;
                            text = label == "Old" ? c.Old : c.New;
                        }
                DataGridViewCell cell = gr.Cells[i + 1];
                cell.Value = text;
                if (mark && changedRow != null)
                {
                    cell.Style.BackColor = Theme.WarnBg;
                    cell.Style.ForeColor = Theme.WarnFg;
                }
                else if (markAll)
                {
                    cell.Style.BackColor = back;
                }
            }
        }

        // ---------- summary ----------

        void FillSummary()
        {
            summaryGrid.Rows.Clear();
            if (diff == null)
            {
                summaryGrid.Rows.Add("Choose two MSI files to compare their summary information.", "", "");
                return;
            }
            if (diff.Summary.Count == 0) { summaryGrid.Rows.Add("No differences in the summary information.", "", ""); return; }
            foreach (SummaryDiff s in diff.Summary)
            {
                int n = summaryGrid.Rows.Add(s.Field, s.Old, s.New);
                summaryGrid.Rows[n].Cells[1].Style.BackColor = Theme.Mix(Theme.Card, Theme.ErrFg, 0.16f);
                summaryGrid.Rows[n].Cells[2].Style.BackColor = Theme.Mix(Theme.Card, Theme.OkFg, 0.16f);
            }
        }

        // ---------- checks ----------

        List<MsiFinding> Current()
        {
            return checkTarget.SelectedIndex == 1 && foundB != null ? foundB : foundA;
        }

        string CurrentPath()
        {
            return checkTarget.SelectedIndex == 1 && foundB != null ? pathB : pathA;
        }

        static int Rank(FindingSeverity s) { return s == FindingSeverity.Error ? 0 : s == FindingSeverity.Warning ? 1 : 2; }

        void ShowFindings()
        {
            List<MsiFinding> f = Current();
            findingList.BeginUpdate();
            findingList.Items.Clear();
            if (f != null)
            {
                List<MsiFinding> sorted = new List<MsiFinding>(f);
                sorted.Sort(delegate (MsiFinding x, MsiFinding y)
                {
                    int c = Rank(x.Severity).CompareTo(Rank(y.Severity));
                    return c != 0 ? c : string.CompareOrdinal(x.Id, y.Id);
                });
                foreach (MsiFinding m in sorted)
                {
                    string where = m.Table.Length == 0 ? "" : m.Key.Length == 0 ? m.Table : m.Table + " / " + m.Key;
                    ListViewItem li = new ListViewItem(new string[] { m.Severity.ToString(), m.Id, m.Title, where });
                    li.Tag = m;
                    li.ForeColor = m.Severity == FindingSeverity.Error ? Theme.ErrFg : m.Severity == FindingSeverity.Warning ? Theme.WarnFg : Theme.Text;
                    findingList.Items.Add(li);
                }
            }
            findingList.EndUpdate();
            checkCounts.Text = f == null ? "Nothing checked yet." : f.Count == 0 ? "No findings." : CountText(f);
            if (findingList.Items.Count > 0) findingList.Items[0].Selected = true;
            else ShowFinding();
        }

        void ShowFinding()
        {
            MsiFinding m = findingList.SelectedItems.Count > 0 ? findingList.SelectedItems[0].Tag as MsiFinding : null;
            detail.Text = m == null ? "" : m.Id + "  " + m.Title + "\r\n\r\n" + m.Explanation;
            showInEditor.Enabled = m != null && m.Table.Length > 0 && !m.Table.StartsWith("_");
            showInEditor.Invalidate();
        }

        void ShowInEditor()
        {
            MsiFinding m = findingList.SelectedItems.Count > 0 ? findingList.SelectedItems[0].Tag as MsiFinding : null;
            string path = CurrentPath();
            if (m == null || path == null) return;
            Handoff h = new Handoff();
            h.Action = HandoffActions.Open;
            h.Path = path;
            // The second path names the table to show.
            h.Paths = new string[] { path, m.Table };
            if (!Go(PageIds.MsiEditor, h)) Log("The MSI editor is not available in this build.");
        }

        // ---------- export ----------

        void Export(bool html)
        {
            if (diff == null && foundA == null) return;
            string target;
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = html ? "HTML report (*.html)|*.html" : "CSV file (*.csv)|*.csv";
                string baseName = Path.GetFileNameWithoutExtension(pathA ?? "msi");
                d.FileName = baseName + (diff != null ? "-compare" : "-checks") + (html ? ".html" : ".csv");
                if (pathA != null) { try { d.InitialDirectory = Path.GetDirectoryName(pathA); } catch (Exception) { } }
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                target = d.FileName;
            }
            List<MsiFinding> f = Current();
            MsiDiff dd = diff;
            string ta = titleA, tb = titleB;
            Run("Saving the report", delegate ()
            {
                string text = html ? MsiReport.Html(dd, f, ta, dd != null ? tb : null) : MsiReport.Csv(dd, f);
                SafeIo.WriteAtomic(target, text, new UTF8Encoding(html ? false : true));
            }, delegate
            {
                Usage.Count(UsageCounters.MsiReportExport);
                Log("Saved " + target);
                ShowDone("Saved " + Path.GetFileName(target) + ".", "", html ? new ResultAction("Open", Glyph.Open, delegate { ResultActions.Launch(target); }) : null, OpenFolderAction(target, "Show the file"));
            });
        }

        protected override void OnThemeChanged(Theme t)
        {
            Parts.FixGrid(rowGrid);
            Parts.FixGrid(summaryGrid);
            if (diff != null)
            {
                FillSummary();
                TableDiff keep = shown;
                if (keep != null) ShowTable(keep);
                foreach (ListViewItem li in tableList.Items) li.ForeColor = Tone(((TableDiff)li.Tag).Status);
            }
            foreach (ListViewItem li in findingList.Items)
            {
                MsiFinding m = (MsiFinding)li.Tag;
                li.ForeColor = m.Severity == FindingSeverity.Error ? t.ErrFg : m.Severity == FindingSeverity.Warning ? t.WarnFg : t.Text;
            }
        }

        // ---------- screenshots ----------

        // A made-up pair of MSI files and the result for them.
        public override void Shot(ShotRequest r)
        {
            if (r != null && r.Select == "summary") tabs.Selected = 1;
            if (r != null && r.Select == "checks") tabs.Selected = 2;
            msiA.Text = @"C:\Packages\Example Notes 4.2.0.msi";
            msiB.Text = @"C:\Packages\Example Notes 4.2.1.msi";
            mstB.Text = @"C:\Packages\notes-company.mst";
            pathA = msiA.Text;
            pathB = msiB.Text;
            titleA = "Example Notes 4.2.0.msi";
            titleB = "Example Notes 4.2.1.msi + notes-company.mst";
            using (SampleSource a = new SampleSource(false))
            using (SampleSource b = new SampleSource(true))
            {
                MsiCompareOptions o = new MsiCompareOptions();
                Show(MsiCompare.Compare(a, b, o), MsiChecks.Run(a), MsiChecks.Run(b));
                if (r != null && r.Select == "file")
                    foreach (ListViewItem li in tableList.Items) if (((TableDiff)li.Tag).Name == "Property") li.Selected = true;
            }
            if (r != null && r.Select == "busy") ShotBusy(HeadButton("Compare"), "Comparing Example Notes 4.2.0.msi with Example Notes 4.2.1.msi", -1);
        }

        sealed class SampleSource : IMsiSource
        {
            readonly Dictionary<string, MsiTable> data = new Dictionary<string, MsiTable>();
            readonly bool second;

            public SampleSource(bool second)
            {
                this.second = second;
                MsiTable p = Table("Property", "*Property:s72", "Value:l0");
                p.Rows.Add(new object[] { "ProductName", "Example Notes" });
                p.Rows.Add(new object[] { "Manufacturer", "Example Software" });
                p.Rows.Add(new object[] { "ProductVersion", second ? "4.2.1" : "4.2.0" });
                p.Rows.Add(new object[] { "ProductCode", second ? "{4D6B2A21-5C8F-4E3B-A072-1B2C3D4E5F60}" : "{3C5A1F10-4B7E-4D2A-9E61-0A1B2C3D4E5F}" });
                p.Rows.Add(new object[] { "UpgradeCode", "{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}" });
                if (second) p.Rows.Add(new object[] { "ALLUSERS", "1" });
                MsiTable f = Table("File", "*File:s72", "Component_:s72", "FileName:l255", "FileSize:i4", "Sequence:i2");
                f.Rows.Add(new object[] { "notes.exe", "C_Main", "notes.exe", second ? 1318400 : 1290240, 1 });
                f.Rows.Add(new object[] { "notes.chm", "C_Main", "notes.chm", 88064, 2 });
                if (!second) f.Rows.Add(new object[] { "legacy.dll", "C_Main", "legacy.dll", 40960, 3 });
                if (second) f.Rows.Add(new object[] { "sync.dll", "C_Sync", "sync.dll", 212992, 3 });
                MsiTable c = Table("Component", "*Component:s72", "ComponentId:S38", "Directory_:s72", "Attributes:i2", "KeyPath:S72");
                c.Rows.Add(new object[] { "C_Main", "{5B1D0E22-6C3F-4A8B-8E7D-1F2A3B4C5D6E}", "INSTALLDIR", 256, "notes.exe" });
                if (second) c.Rows.Add(new object[] { "C_Sync", "{5B1D0E22-6C3F-4A8B-8E7D-1F2A3B4C5D6E}", "INSTALLDIR", 256, null });
                if (second)
                {
                    MsiTable g = Table("Registry", "*Registry:s72", "Root:i2", "Key:s255", "Name:L255", "Value:L0");
                    g.Rows.Add(new object[] { "reg1", 2, "SOFTWARE\\Example Software\\Notes", "Version", "4.2.1" });
                }
                else
                {
                    MsiTable g = Table("Shortcut", "*Shortcut:s72", "Name:l128", "Target:s72");
                    g.Rows.Add(new object[] { "sc1", "Example Notes", "notes.exe" });
                }
                MsiTable m = Table("Media", "*DiskId:i2", "LastSequence:i2", "Cabinet:S255");
                m.Rows.Add(new object[] { 1, 3, "#cab1.cab" });
                MsiTable s = Table("_Streams", "*Name:s62", "Data:V0");
                s.Rows.Add(new object[] { "cab1.cab", BinaryMarker.Instance });
            }

            MsiTable Table(string name, params string[] cols)
            {
                MsiTable t = new MsiTable();
                t.Name = name;
                foreach (string c in cols)
                {
                    MsiColumn col = new MsiColumn();
                    string n = c;
                    if (n.StartsWith("*")) { col.IsKey = true; n = n.Substring(1); }
                    int i = n.IndexOf(':');
                    col.Name = n.Substring(0, i);
                    col.Type = n.Substring(i + 1);
                    t.Columns.Add(col);
                }
                data[name] = t;
                return t;
            }

            public string Path { get { return second ? "Example Notes 4.2.1.msi" : "Example Notes 4.2.0.msi"; } }
            public List<string> Tables() { return new List<string>(data.Keys); }
            public MsiTable Load(string table) { return data[table]; }

            public SummaryInfo Summary()
            {
                SummaryInfo s = new SummaryInfo();
                s.Template = "x64;1033";
                s.RevisionNumber = second ? "{AAAA0000-0000-0000-0000-000000000002}" : "{AAAA0000-0000-0000-0000-000000000001}";
                s.Comments = second ? "Build 4.2.1" : "Build 4.2.0";
                s.Author = "Example Software";
                return s;
            }

            public string StreamHash(string table, object[] row, int column) { return null; }
            public void Dispose() { }
        }
    }
}
