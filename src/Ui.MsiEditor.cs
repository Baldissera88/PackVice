using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace PackVice
{
    public class MsiEditorPage : ToolPage
    {
        string originalPath, workPath;
        MsiDatabase db;
        bool dirty, loading;
        readonly List<string> applied = new List<string>();
        MsiTable table;
        DataTable data;
        readonly Dictionary<DataRow, object[]> originals = new Dictionary<DataRow, object[]>();

        readonly ListBox tables = new ListBox();
        readonly DataGridView grid = new DataGridView();
        readonly TextBox filter = new TextBox();
        readonly Label info = new Label();
        readonly List<FlatButton> toolButtons = new List<FlatButton>();
        readonly List<FlatButton> needsDb = new List<FlatButton>();
        FlatButton saveButton, checksButton, compareButton;

        public override string Id { get { return PageIds.MsiEditor; } }
        public override string Title { get { return "MSI editor"; } }
        public override string Hint { get { return "Edit MSI tables like Orca. Save to the MSI, or save your changes as an MST transform and leave the MSI untouched."; } }

        public MsiEditorPage()
        {
            Body.AutoScroll = false;
            saveButton = Parts.Head("Save", Glyph.Save, delegate { if (db != null) SaveAsync(originalPath, null); });
            checksButton = Parts.Side("Run checks", Glyph.Check, delegate { RunChecks(); });
            compareButton = Parts.Side("Compare with...", Glyph.Merge, delegate { CompareWith(); });
            AddHeadButton(saveButton);
            AddHeadButton(checksButton);
            AddHeadButton(compareButton);
            Tool("Open MSI...", Glyph.Open, delegate { OpenDialog(); }, false);
            Tool("Save as...", Glyph.Save, delegate { SaveAs(); }, true);
            Tool("Apply MST...", Glyph.Merge, delegate { ApplyMst(); }, true);
            Tool("Save as MST...", Glyph.Save, delegate { SaveMst(); }, true);
            Tool("Add row", Glyph.Plus, delegate { AddRow(); }, true);
            Tool("Delete rows", Glyph.Trash, delegate { DeleteRows(); }, true);
            Tool("Summary info", Glyph.Info, delegate { EditSummary(); }, true);
            Tool("Export table...", Glyph.Upload, delegate { ExportTable(); }, true);
            Tool("Import tables...", Glyph.Download, delegate { ImportTables(); }, true);
            Tool("Drop table", Glyph.Close, delegate { DropTable(); }, true);
            Control toolRow = Parts.Wrap(toolButtons.ToArray());
            toolRow.Dock = DockStyle.Top;
            toolRow.Margin = new Padding(0);

            info.Dock = DockStyle.Top;
            info.Height = Dpi.S(30);
            info.Padding = new Padding(Dpi.S(2), 0, 0, 0);
            info.TextAlign = ContentAlignment.MiddleLeft;
            info.Tag = "muted";
            info.Text = "Open an MSI, or drop one on the window. Changes go to a working copy until you save.";

            tables.Dock = DockStyle.Fill;
            tables.IntegralHeight = false;
            tables.BorderStyle = BorderStyle.None;
            tables.SelectedIndexChanged += delegate { if (db != null && tables.SelectedItem != null) LoadTable((string)tables.SelectedItem); };

            grid.Dock = DockStyle.Fill;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.RowHeadersVisible = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.MultiSelect = true;
            grid.ReadOnly = false;
            grid.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
            // A double-click on a cell edits it, like in Orca.
            grid.CellDoubleClick += delegate (object s, DataGridViewCellEventArgs e)
            {
                if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
                DataGridViewCell c = grid[e.ColumnIndex, e.RowIndex];
                // Binary data cannot be typed: a double-click replaces it with a file.
                if (table != null && e.ColumnIndex < table.Columns.Count && table.Columns[e.ColumnIndex].IsBinary) { grid.CurrentCell = c; ImportBinary(); return; }
                if (c.ReadOnly) return;
                grid.CurrentCell = c;
                grid.BeginEdit(true);
            };
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells;
            grid.BorderStyle = BorderStyle.None;
            grid.DataError += delegate (object s, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };
            grid.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.Delete && grid.SelectedRows.Count > 0 && !grid.IsCurrentCellInEditMode) { DeleteRows(); e.Handled = true; } };

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Opening += delegate
            {
                if (Theme == null) return;
                MenuRenderer mr = new MenuRenderer();
                mr.Theme = Theme;
                menu.Renderer = mr;
                menu.BackColor = Theme.Bg;
                menu.ForeColor = Theme.Text;
            };
            menu.Items.Add("Replace the file (binary data)...", null, delegate { ImportBinary(); });
            menu.Items.Add("Save the file (binary data) as...", null, delegate { ExportBinary(); });
            menu.Items.Add("Copy value", null, delegate { if (grid.CurrentCell != null) Clipboard.SetText(Convert.ToString(grid.CurrentCell.Value) + " "); });
            grid.ContextMenuStrip = menu;
            grid.CellMouseDown += delegate (object s, DataGridViewCellMouseEventArgs e)
            {
                if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && e.ColumnIndex >= 0) grid.CurrentCell = grid[e.ColumnIndex, e.RowIndex];
            };

            filter.Dock = DockStyle.Top;
            filter.TextChanged += delegate { ApplyFilter(); };
            Label fl = new Label();
            fl.Text = "Filter";
            fl.Dock = DockStyle.Left;
            fl.Width = Dpi.S(48);
            fl.TextAlign = ContentAlignment.MiddleLeft;
            Panel fp = new Panel();
            fp.Dock = DockStyle.Top;
            fp.Height = Dpi.S(32);
            fp.Padding = new Padding(Dpi.S(4), Dpi.S(3), Dpi.S(4), Dpi.S(3));
            fp.Controls.Add(filter);
            fp.Controls.Add(fl);

            Panel right = new Panel();
            right.Dock = DockStyle.Fill;
            right.Controls.Add(grid);
            right.Controls.Add(fp);

            SplitContainer split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.FixedPanel = FixedPanel.Panel1;
            split.Panel1.Padding = new Padding(0, 0, Dpi.S(6), 0);
            split.Panel2.Padding = new Padding(Dpi.S(6), 0, 0, 0);
            split.Panel1.Controls.Add(new PanelCard(tables));
            split.Panel2.Controls.Add(new PanelCard(right));
            split.SplitterWidth = 1;
            bool placed = false;
            split.SizeChanged += delegate
            {
                if (placed || split.Width < Dpi.S(500)) return;
                placed = true;
                try { split.SplitterDistance = Dpi.S(220); } catch (Exception) { }
            };

            Body.Controls.Add(split);
            Body.Controls.Add(info);
            Body.Controls.Add(toolRow);
            UpdateUi();
        }

        void Tool(string text, Glyph glyph, EventHandler click, bool requiresDb)
        {
            FlatButton b = Parts.Side(text, glyph, null);
            b.Click += click;
            toolButtons.Add(b);
            if (requiresDb) needsDb.Add(b);
        }

        void UpdateUi()
        {
            foreach (FlatButton i in needsDb) { i.Enabled = db != null; i.Invalidate(); }
            if (saveButton != null)
            {
                saveButton.Enabled = db != null;
                checksButton.Enabled = db != null;
                compareButton.Enabled = db != null;
                saveButton.Invalidate();
                checksButton.Invalidate();
                compareButton.Invalidate();
            }
            if (db == null) return;
            StringBuilder sb = new StringBuilder(Path.GetFileName(originalPath));
            if (applied.Count > 0) sb.Append("  +  " + string.Join(", ", applied.ConvertAll(Path.GetFileName)));
            if (dirty) sb.Append("  (changed, not saved)");
            info.Text = sb.ToString();
        }

        protected override void OnThemeChanged(Theme t)
        {
            Parts.FixGrid(grid);
            tables.BorderStyle = BorderStyle.None;
        }

        // A handoff may name a table to show (the second path of an Open handoff).
        public override void Receive(Handoff h)
        {
            if (h != null && h.Action == HandoffActions.Open && h.Paths != null && h.Paths.Length > 1 && !string.IsNullOrEmpty(h.Paths[0]))
            {
                string table0 = h.Paths[1];
                Open(h.Paths[0]);
                if (db != null && tables.Items.IndexOf(table0) >= 0) tables.SelectedIndex = tables.Items.IndexOf(table0);
                return;
            }
            base.Receive(h);
        }

        public override List<PageCommand> Commands()
        {
            List<PageCommand> l = new List<PageCommand>();
            l.Add(new PageCommand("Open an MSI", "Choose an MSI or MST to edit", delegate { OpenDialog(); }));
            string[] names = { "Save", "Save as MSI", "Apply MST", "Save as MST", "Run checks", "Compare with another MSI", "Add row", "Delete rows", "Edit summary information" };
            Action[] runs = {
                delegate { SaveAsync(originalPath, null); }, delegate { SaveAs(); }, delegate { ApplyMst(); }, delegate { SaveMst(); },
                delegate { RunChecks(); }, delegate { CompareWith(); }, delegate { AddRow(); }, delegate { DeleteRows(); }, delegate { EditSummary(); } };
            for (int i = 0; i < names.Length; i++)
            {
                PageCommand c = new PageCommand(names[i], "MSI editor", runs[i]);
                c.Enabled = db != null;
                l.Add(c);
            }
            return l;
        }

        // The saved file is what the checks and the comparison read, so changes that are not saved are offered first.
        void SavedForRead(Action next)
        {
            if (db == null) return;
            if (!dirty) { next(); return; }
            DialogResult r = MessageBox.Show(FindForm(), "Save the changes to " + Path.GetFileName(originalPath) + " first, so the result includes them?\r\n\r\nChoose No to use the saved file as it is.",
                AppInfo.Name, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return;
            if (r == DialogResult.Yes) { SaveAsync(originalPath, delegate (bool ok) { if (ok) next(); }); return; }
            next();
        }

        void RunChecks()
        {
            SavedForRead(delegate { Go(PageIds.MsiCompare, Handoff.ForPaths(HandoffActions.Check, new string[] { originalPath })); });
        }

        void CompareWith()
        {
            SavedForRead(delegate
            {
                using (OpenFileDialog d = new OpenFileDialog())
                {
                    d.Title = "Choose the MSI to compare " + Path.GetFileName(originalPath) + " with";
                    d.Filter = "Windows Installer (*.msi)|*.msi";
                    d.InitialDirectory = Path.GetDirectoryName(originalPath);
                    if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                    Go(PageIds.MsiCompare, Handoff.ForPaths(HandoffActions.Compare, new string[] { originalPath, d.FileName }));
                }
            });
        }

        // Made-up table for screenshots. There is no database behind it.
        public override void Shot(ShotRequest r)
        {
            tables.Items.Clear();
            foreach (string t in new string[] { "Component", "Directory", "Feature", "File", "InstallExecuteSequence", "Media", "Property", "Upgrade" }) tables.Items.Add(t);
            DataTable dt = new DataTable("Property");
            dt.Columns.Add("Property");
            dt.Columns.Add("Value");
            string[][] rows = {
                new string[] { "ALLUSERS", "1" }, new string[] { "Manufacturer", "Example Software" }, new string[] { "ProductCode", "{3C5A1F10-4B7E-4D2A-9E61-0A1B2C3D4E5F}" },
                new string[] { "ProductName", "Example Notes" }, new string[] { "ProductVersion", "4.2.1" }, new string[] { "UpgradeCode", "{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}" } };
            foreach (string[] x in rows) dt.Rows.Add(x[0], x[1]);
            tables.SelectedIndex = 6;
            grid.DataBindingComplete += delegate
            {
                if (grid.Columns.Count < 2) return;
                grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
                grid.Columns[0].Width = Dpi.S(180);
                grid.Columns[1].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            };
            grid.DataSource = dt;
            info.Text = "ExampleNotes-4.2.1.msi";
        }

        public override bool CanOpen(string p) { return p.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".mst", StringComparison.OrdinalIgnoreCase); }

        public override void Open(string p)
        {
            try
            {
                if (p.EndsWith(".mst", StringComparison.OrdinalIgnoreCase))
                {
                    string mst = p;
                    string msi;
                    using (OpenFileDialog d = new OpenFileDialog())
                    {
                        d.Title = "Choose the MSI that " + Path.GetFileName(mst) + " is for";
                        d.Filter = "Windows Installer (*.msi)|*.msi";
                        d.InitialDirectory = Path.GetDirectoryName(mst);
                        if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                        msi = d.FileName;
                    }
                    OpenMsi(msi, delegate (bool ok) { if (ok) Apply(mst); });
                    return;
                }
                OpenMsi(p, null);
            }
            catch (Exception ex) { Error(ex); }
        }

        void OpenDialog()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Windows Installer (*.msi;*.mst)|*.msi;*.mst";
                if (d.ShowDialog(FindForm()) == DialogResult.OK) Open(d.FileName);
            }
        }

        // Copies the MSI to a work folder and opens it there. The copy can be large and on a share, so it runs off the window
        // thread. after gets true when the MSI is open.
        void OpenMsi(string p, Action<bool> after)
        {
            if (!ConfirmLeave()) { if (after != null) after(false); return; }
            CloseDb();
            string work = Path.Combine(Path.GetTempPath(), "PackVice", "edit-" + Guid.NewGuid().ToString("N"));
            string target = Path.Combine(work, Path.GetFileName(p));
            MsiDatabase opened = null;
            Run("Opening " + Path.GetFileName(p), delegate ()
            {
                Directory.CreateDirectory(work);
                File.Copy(p, target, true);
                File.SetAttributes(target, FileAttributes.Normal);
                opened = MsiDatabase.Open(target, MsiNative.MSIDBOPEN_TRANSACT);
            }, delegate
            {
                workPath = target;
                db = opened;
                originalPath = Path.GetFullPath(p);
                applied.Clear();
                dirty = false;
                ReloadTables("Property");
                Log("Opened " + p);
                UpdateUi();
                ShowDone("Opened " + Path.GetFileName(p) + ".", "Choose a table in the list to see and change its rows. Your changes go to a copy until you save.");
                if (after != null) after(true);
            });
        }

        void CloseDb()
        {
            if (db != null) db.Dispose();
            db = null;
            if (workPath != null)
            {
                try { Directory.Delete(Path.GetDirectoryName(workPath), true); } catch { }
                workPath = null;
            }
            tables.Items.Clear();
            grid.DataSource = null;
            table = null;
        }

        public override bool ConfirmLeave()
        {
            if (db == null || !dirty) return true;
            DialogResult r = MessageBox.Show(FindForm(), "Save the changes to " + Path.GetFileName(originalPath) + "?\r\n\r\nChoose No to discard them.",
                AppInfo.Name, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (r == DialogResult.Cancel) return false;
            if (r == DialogResult.Yes) return Save(originalPath);
            return true;
        }

        void ReloadTables(string select)
        {
            tables.BeginUpdate();
            tables.Items.Clear();
            foreach (string t in db.GetTables()) tables.Items.Add(t);
            tables.EndUpdate();
            int i = select == null ? -1 : tables.Items.IndexOf(select);
            if (i < 0 && tables.Items.Count > 0) i = 0;
            if (i >= 0) tables.SelectedIndex = i;
        }

        void LoadTable(string name)
        {
            // While a save has the database closed, the table list cannot be read.
            if (db == null) return;
            try
            {
                table = db.LoadTable(name);
            }
            catch (Exception ex) { Error(ex); return; }
            loading = true;
            originals.Clear();
            data = new DataTable(name);
            foreach (MsiColumn c in table.Columns) data.Columns.Add(c.Name, typeof(string));
            foreach (object[] row in table.Rows)
            {
                object[] cells = new object[row.Length];
                for (int i = 0; i < row.Length; i++) cells[i] = row[i] == null ? (object)DBNull.Value : Convert.ToString(row[i]);
                DataRow r = data.Rows.Add(cells);
                originals[r] = row;
            }
            data.AcceptChanges();
            data.ColumnChanged += OnCellChanged;
            grid.DataSource = data;
            for (int i = 0; i < table.Columns.Count; i++)
            {
                DataGridViewColumn gc = grid.Columns[i];
                MsiColumn c = table.Columns[i];
                gc.ToolTipText = c.Describe();
                gc.SortMode = DataGridViewColumnSortMode.Automatic;
                if (c.IsKey) gc.HeaderCell.Style.Font = new Font(grid.Font, FontStyle.Bold);
                // Every column can be edited except binary data, which has its own import and export.
                gc.ReadOnly = c.IsBinary;
                if (c.IsBinary) gc.DefaultCellStyle.ForeColor = SystemColors.GrayText;
            }
            loading = false;
            ApplyFilter();
        }

        void ApplyFilter()
        {
            if (data == null) return;
            string f = filter.Text.Replace("'", "''").Replace("[", "[[]").Replace("*", "[*]").Replace("%", "[%]");
            if (f.Length == 0) { data.DefaultView.RowFilter = ""; return; }
            List<string> parts = new List<string>();
            foreach (DataColumn c in data.Columns) parts.Add("[" + c.ColumnName.Replace("]", "\\]") + "] LIKE '%" + f + "%'");
            try { data.DefaultView.RowFilter = string.Join(" OR ", parts); } catch { }
        }

        object[] Values(DataRow r)
        {
            object[] v = new object[table.Columns.Count];
            object[] old = originals[r];
            for (int i = 0; i < v.Length; i++)
            {
                if (table.Columns[i].IsBinary) { v[i] = old[i]; continue; }
                object x = r[i];
                v[i] = x == DBNull.Value ? null : (string)x;
                int n;
                if (table.Columns[i].IsInteger && v[i] != null && int.TryParse(((string)v[i]).Trim(), out n)) v[i] = n;
            }
            return v;
        }

        void OnCellChanged(object sender, DataColumnChangeEventArgs e)
        {
            if (loading || table == null || !originals.ContainsKey(e.Row)) return;
            object[] old = originals[e.Row];
            object[] now = Values(e.Row);
            int col = e.Column.Ordinal;
            if (Convert.ToString(old[col]) == Convert.ToString(now[col])) return;
            try
            {
                db.UpdateRow(table, old, now);
                MsiColumn c = table.Columns[col];
                if (c.IsInteger && now[col] != null) now[col] = int.Parse(Convert.ToString(now[col]).Trim());
                originals[e.Row] = now;
                dirty = true;
                UpdateUi();
            }
            catch (Exception ex)
            {
                loading = true;
                e.Row[col] = old[col] == null ? (object)DBNull.Value : Convert.ToString(old[col]);
                loading = false;
                BeginInvoke(new Action(delegate { Error(ex); }));
            }
        }

        object[] CurrentRow()
        {
            if (grid.CurrentRow == null) return null;
            DataRowView v = grid.CurrentRow.DataBoundItem as DataRowView;
            if (v == null || !originals.ContainsKey(v.Row)) return null;
            return originals[v.Row];
        }

        void AddRow()
        {
            if (table == null) return;
            string[] labels = new string[table.Columns.Count];
            string[] hints = new string[table.Columns.Count];
            for (int i = 0; i < labels.Length; i++)
            {
                labels[i] = table.Columns[i].Name;
                hints[i] = table.Columns[i].IsBinary ? "Path of a file to load" : table.Columns[i].Describe();
            }
            // A table that holds files, such as Icon or Binary: choose the file first, and the row is filled in from it.
            string[] start = null;
            int bin = -1;
            for (int i = 0; i < table.Columns.Count; i++) if (table.Columns[i].IsBinary) { bin = i; break; }
            if (bin >= 0)
            {
                using (OpenFileDialog d = new OpenFileDialog())
                {
                    d.Title = "Choose the file for the new row of " + table.Name;
                    d.Filter = FileFilter();
                    if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                    start = new string[table.Columns.Count];
                    for (int i = 0; i < start.Length; i++) start[i] = "";
                    start[bin] = d.FileName;
                    if (bin != 0 && !table.Columns[0].IsBinary) start[0] = MsiNames.FromFile(d.FileName);
                }
            }
            string[] values = Ui.Prompt(FindForm(), "Add row to " + table.Name, labels, start, hints);
            if (values == null) return;
            object[] row = new object[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                if (table.Columns[i].IsBinary) row[i] = values[i].Trim().Length == 0 ? null : (object)new StreamFile(values[i].Trim().Trim('"'));
                else row[i] = values[i].Length == 0 ? null : values[i];
            }
            MsiDatabase target = db;
            MsiTable into = table;
            Run("Adding a row to " + into.Name, delegate () { target.InsertRow(into, row); }, delegate
            {
                dirty = true;
                LoadTable(into.Name);
                UpdateUi();
            });
        }

        void DeleteRows()
        {
            if (table == null) return;
            List<DataRow> rows = new List<DataRow>();
            foreach (DataGridViewRow gr in grid.SelectedRows)
            {
                DataRowView v = gr.DataBoundItem as DataRowView;
                if (v != null && originals.ContainsKey(v.Row)) rows.Add(v.Row);
            }
            if (rows.Count == 0 && grid.CurrentRow != null)
            {
                DataRowView v = grid.CurrentRow.DataBoundItem as DataRowView;
                if (v != null && originals.ContainsKey(v.Row)) rows.Add(v.Row);
            }
            if (rows.Count == 0) return;
            if (MessageBox.Show(FindForm(), "Delete " + rows.Count + " row(s) from " + table.Name + "?", AppInfo.Name, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            MsiDatabase target = db;
            MsiTable from = table;
            List<object[]> gone = new List<object[]>();
            foreach (DataRow r in rows) gone.Add(originals[r]);
            Run("Deleting " + gone.Count + (gone.Count == 1 ? " row" : " rows"), delegate ()
            {
                foreach (object[] r in gone) target.DeleteRow(from, r);
            }, delegate
            {
                dirty = true;
                LoadTable(from.Name);
                UpdateUi();
            });
        }

        // The binary column to use for the selected row: the column of the current cell when it is binary, otherwise the first
        // binary column of the table, so a click anywhere on the row of an icon is enough. -1 when the table has none.
        int BinaryColumn()
        {
            if (table == null) return -1;
            if (grid.CurrentCell != null && grid.CurrentCell.ColumnIndex < table.Columns.Count && table.Columns[grid.CurrentCell.ColumnIndex].IsBinary)
                return grid.CurrentCell.ColumnIndex;
            for (int i = 0; i < table.Columns.Count; i++) if (table.Columns[i].IsBinary) return i;
            return -1;
        }

        bool NoBinary(int col)
        {
            if (col >= 0) return false;
            ShowResult(ResultKind.Info, "The table " + table.Name + " has no files in it.", "Files (binary data) are in tables such as Icon and Binary.");
            return true;
        }

        string FileFilter()
        {
            if (table != null && table.Name == "Icon") return "Icons (*.ico;*.exe)|*.ico;*.exe|All files (*.*)|*.*";
            return "All files (*.*)|*.*";
        }

        void ExportBinary()
        {
            if (table == null) return;
            int col = BinaryColumn();
            if (NoBinary(col)) return;
            object[] row = CurrentRow();
            if (row == null) { ShowResult(ResultKind.Info, "Select a row first.", "Then save its file."); return; }
            if (row[col] == null) { ShowResult(ResultKind.Info, "This row has no file in " + table.Columns[col].Name + ".", "Use Replace the file to add one."); return; }
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.FileName = Convert.ToString(row[0]);
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                try { db.ExportBinary(table, row, col, d.FileName); Log("Saved " + d.FileName); ShowDone("Saved " + Path.GetFileName(d.FileName) + ".", ""); }
                catch (Exception ex) { Error(ex); }
            }
        }

        void ImportBinary()
        {
            if (table == null) return;
            int col = BinaryColumn();
            if (NoBinary(col)) return;
            object[] row = CurrentRow();
            if (row == null) { ShowResult(ResultKind.Info, "Select a row first.", "To add a new file, use Add row."); return; }
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Title = "Replace the file of " + Convert.ToString(row[0]);
                d.Filter = FileFilter();
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                MsiDatabase target = db;
                MsiTable tbl = table;
                string file = d.FileName;
                Run("Importing " + Path.GetFileName(file), delegate () { target.ImportBinary(tbl, row, col, file); }, delegate
                {
                    dirty = true;
                    LoadTable(tbl.Name);
                    UpdateUi();
                    ShowDone("Replaced the file of " + Convert.ToString(row[0]) + " with " + Path.GetFileName(file) + ".", "Save the MSI to keep it.");
                });
            }
        }

        // Saves off the window thread: the copy back can be large, and on a share. after gets true when it is saved.
        void SaveAsync(string target, Action<bool> after)
        {
            if (db == null) { if (after != null) after(false); return; }
            string work = workPath;
            MsiDatabase current = db;
            MsiDatabase reopened = null;
            Exception failure = null;
            // The database is closed while the file is copied, and opened again after.
            db = null;
            Run("Saving " + Path.GetFileName(target), delegate ()
            {
                try
                {
                    current.Commit();
                    current.Dispose();
                    File.Copy(work, target, true);
                }
                catch (Exception ex) { failure = ex; }
                try { reopened = MsiDatabase.Open(work, MsiNative.MSIDBOPEN_TRANSACT); }
                catch (Exception ex2) { if (failure == null) failure = ex2; }
            }, delegate
            {
                db = reopened;
                if (failure != null)
                {
                    Error(failure);
                    UpdateUi();
                    if (after != null) after(false);
                    return;
                }
                if (!string.Equals(Path.GetFullPath(target), originalPath, StringComparison.OrdinalIgnoreCase))
                {
                    originalPath = Path.GetFullPath(target);
                    applied.Clear();
                }
                dirty = false;
                Log("Saved " + target);
                UpdateUi();
                ShowDone("Saved " + Path.GetFileName(target) + ".", "", OpenFolderAction(target, "Show the file"), new ResultAction("Run checks", Glyph.Check, delegate { RunChecks(); }));
                if (after != null) after(true);
            });
        }

        bool Save(string target)
        {
            try
            {
                db.Commit();
                db.Dispose();
                db = null;
                File.Copy(workPath, target, true);
                db = MsiDatabase.Open(workPath, MsiNative.MSIDBOPEN_TRANSACT);
                if (!string.Equals(Path.GetFullPath(target), originalPath, StringComparison.OrdinalIgnoreCase))
                {
                    originalPath = Path.GetFullPath(target);
                    applied.Clear();
                }
                dirty = false;
                Log("Saved " + target);
                UpdateUi();
                return true;
            }
            catch (Exception ex)
            {
                if (db == null && workPath != null) try { db = MsiDatabase.Open(workPath, MsiNative.MSIDBOPEN_TRANSACT); } catch { }
                Error(ex);
                return false;
            }
        }

        void SaveAs()
        {
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "Windows Installer (*.msi)|*.msi";
                d.FileName = Path.GetFileNameWithoutExtension(originalPath) + "-custom.msi";
                d.InitialDirectory = Path.GetDirectoryName(originalPath);
                if (d.ShowDialog(FindForm()) == DialogResult.OK) SaveAsync(d.FileName, null);
            }
        }

        void ApplyMst()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Transforms (*.mst)|*.mst";
                d.InitialDirectory = Path.GetDirectoryName(originalPath);
                if (d.ShowDialog(FindForm()) == DialogResult.OK) Apply(d.FileName);
            }
        }

        void Apply(string mst)
        {
            MsiDatabase target = db;
            Run("Applying " + Path.GetFileName(mst), delegate () { target.ApplyTransform(mst); }, delegate
            {
                applied.Add(mst);
                dirty = true;
                ReloadTables(table == null ? null : table.Name);
                Log("Applied " + mst + ". Save as MST to write a transform that includes it and your edits.");
                UpdateUi();
                ShowDone("Applied " + Path.GetFileName(mst) + ".", "Save as MST to write a transform that includes it and your edits.");
            });
        }

        void SaveMst()
        {
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "Transforms (*.mst)|*.mst";
                d.InitialDirectory = Path.GetDirectoryName(originalPath);
                d.FileName = applied.Count > 0 ? Path.GetFileName(applied[applied.Count - 1]) : Path.GetFileNameWithoutExtension(originalPath) + ".mst";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                string mstFile = d.FileName;
                string msiFile = originalPath;
                MsiDatabase source = db;
                Run("Saving " + Path.GetFileName(mstFile), delegate ()
                {
                    source.Commit();
                    using (MsiDatabase reference = MsiDatabase.Open(msiFile, MsiNative.MSIDBOPEN_READONLY))
                        source.GenerateTransform(reference, mstFile);
                }, delegate
                {
                    Log("Saved transform " + mstFile + ". It holds every difference from " + Path.GetFileName(msiFile) + ".");
                    string line = "msiexec /i \"" + Path.GetFileName(msiFile) + "\" TRANSFORMS=\"" + Path.GetFileName(mstFile) + "\" /qn";
                    Log("Install with: " + line);
                    ShowDone("Saved the transform " + Path.GetFileName(mstFile) + ".", "It holds every difference from " + Path.GetFileName(msiFile) + ". Install with: " + line, OpenFolderAction(mstFile, "Show the file"), new ResultAction("Copy the command", Glyph.Copy, delegate { Menus.Copy(line); }));
                });
            }
        }

        void EditSummary()
        {
            try
            {
                SummaryInfo s = db.GetSummary();
                string[] labels = { "Title", "Subject", "Author", "Keywords", "Comments", "Template", "Package code", "Page count", "Word count", "Security" };
                string[] values = { s.Title, s.Subject, s.Author, s.Keywords, s.Comments, s.Template, s.RevisionNumber, s.PageCount.ToString(), s.WordCount.ToString(), s.Security.ToString() };
                string[] hints = { null, null, null, null, null, "x64;1033 or Intel;1033", "Change it whenever the package changes", "Minimum installer version, e.g. 500", "2 = compressed, long names", "2 = read-only recommended" };
                string[] r = Ui.Prompt(FindForm(), "Summary information", labels, values, hints);
                if (r == null) return;
                s.Title = r[0]; s.Subject = r[1]; s.Author = r[2]; s.Keywords = r[3]; s.Comments = r[4]; s.Template = r[5]; s.RevisionNumber = r[6];
                s.PageCount = int.Parse(r[7]); s.WordCount = int.Parse(r[8]); s.Security = int.Parse(r[9]);
                s.LastSaved = DateTime.Now;
                MsiDatabase target = db;
                Run("Saving the summary information", delegate () { target.SetSummary(s); }, delegate
                {
                    dirty = true;
                    UpdateUi();
                    Log("Summary information changed. Note: an MST does not carry summary changes, only table changes.");
                });
            }
            catch (Exception ex) { Error(ex); }
        }

        void ExportTable()
        {
            if (table == null) return;
            using (FolderBrowserDialog d = new FolderBrowserDialog())
            {
                d.Description = "Export " + table.Name + " as an .idt file";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                MsiDatabase source = db;
                string tn = table.Name, folderPath = d.SelectedPath;
                Run("Exporting " + tn, delegate () { source.ExportIdt(tn, folderPath, tn + ".idt"); }, delegate
                {
                    Log("Exported " + Path.Combine(folderPath, tn + ".idt"));
                    ShowDone("Exported the " + tn + " table.", Path.Combine(folderPath, tn + ".idt"), OpenFolderAction(Path.Combine(folderPath, tn + ".idt"), "Show the file"));
                });
            }
        }

        void ImportTables()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Table files (*.idt)|*.idt";
                d.Multiselect = true;
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                string[] files = d.FileNames;
                MsiDatabase target = db;
                Run("Importing " + files.Length + (files.Length == 1 ? " table file" : " table files"), delegate ()
                {
                    foreach (string f in files) target.ImportIdt(Path.GetDirectoryName(f), Path.GetFileName(f));
                }, delegate
                {
                    dirty = true;
                    ReloadTables(Path.GetFileNameWithoutExtension(files[0]));
                    Log("Imported " + files.Length + " table file(s)");
                    UpdateUi();
                    ShowDone("Imported " + files.Length + (files.Length == 1 ? " table file." : " table files."), "Save as MST or Save to keep the change.");
                });
            }
        }

        void DropTable()
        {
            if (table == null) return;
            if (MessageBox.Show(FindForm(), "Remove the whole " + table.Name + " table?", AppInfo.Name, MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) != DialogResult.OK) return;
            try
            {
                db.DropTable(table.Name);
                dirty = true;
                table = null;
                ReloadTables(null);
                UpdateUi();
            }
            catch (Exception ex) { Error(ex); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) CloseDb();
            base.Dispose(disposing);
        }
    }
}
