using System;
using System.Collections.Generic;
using System.Data;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace PackVice
{
    public class MsiEditorPage : Page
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
        readonly ToolStrip tools = new ToolStrip();
        readonly List<ToolStripItem> needsDb = new List<ToolStripItem>();

        public override string Title { get { return "MSI editor"; } }
        public override string Hint { get { return "Edit MSI tables like Orca. Save to the MSI, or save your changes as an MST transform and leave the MSI untouched."; } }

        public MsiEditorPage()
        {
            AutoScroll = false;
            tools.GripStyle = ToolStripGripStyle.Hidden;
            tools.BackColor = SystemColors.Control;
            tools.Dock = DockStyle.Top;
            Tool("Open MSI...", delegate { OpenDialog(); }, false);
            Tool("Save", delegate { Save(originalPath); }, true);
            Tool("Save as...", delegate { SaveAs(); }, true);
            tools.Items.Add(new ToolStripSeparator());
            Tool("Apply MST...", delegate { ApplyMst(); }, true);
            Tool("Save as MST...", delegate { SaveMst(); }, true);
            tools.Items.Add(new ToolStripSeparator());
            Tool("Add row", delegate { AddRow(); }, true);
            Tool("Delete rows", delegate { DeleteRows(); }, true);
            tools.Items.Add(new ToolStripSeparator());
            Tool("Summary info", delegate { EditSummary(); }, true);
            Tool("Export table...", delegate { ExportTable(); }, true);
            Tool("Import tables...", delegate { ImportTables(); }, true);
            Tool("Drop table", delegate { DropTable(); }, true);

            info.Dock = DockStyle.Top;
            info.Height = 24;
            info.TextAlign = ContentAlignment.MiddleLeft;
            info.ForeColor = SystemColors.GrayText;
            info.Text = "Open an MSI, or drop one on the window. Changes go to a working copy until you save.";

            tables.Dock = DockStyle.Fill;
            tables.IntegralHeight = false;
            tables.SelectedIndexChanged += delegate { if (tables.SelectedItem != null) LoadTable((string)tables.SelectedItem); };

            grid.Dock = DockStyle.Fill;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.RowHeadersWidth = 24;
            grid.SelectionMode = DataGridViewSelectionMode.RowHeaderSelect;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells;
            grid.BackgroundColor = SystemColors.Window;
            grid.BorderStyle = BorderStyle.None;
            grid.DataError += delegate (object s, DataGridViewDataErrorEventArgs e) { e.ThrowException = false; };
            grid.KeyDown += delegate (object s, KeyEventArgs e) { if (e.KeyCode == Keys.Delete && grid.SelectedRows.Count > 0 && !grid.IsCurrentCellInEditMode) { DeleteRows(); e.Handled = true; } };

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Export binary data...", null, delegate { ExportBinary(); });
            menu.Items.Add("Import binary data...", null, delegate { ImportBinary(); });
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
            fl.Width = 44;
            fl.TextAlign = ContentAlignment.MiddleLeft;
            Panel fp = new Panel();
            fp.Dock = DockStyle.Top;
            fp.Height = 28;
            fp.Padding = new Padding(4, 3, 0, 3);
            fp.Controls.Add(filter);
            fp.Controls.Add(fl);

            Panel right = new Panel();
            right.Dock = DockStyle.Fill;
            right.Controls.Add(grid);
            right.Controls.Add(fp);

            SplitContainer split = new SplitContainer();
            split.Dock = DockStyle.Fill;
            split.FixedPanel = FixedPanel.Panel1;
            split.Panel1.Controls.Add(tables);
            split.Panel2.Controls.Add(right);
            split.SplitterDistance = 210;

            Controls.Add(split);
            Controls.Add(info);
            Controls.Add(tools);
            UpdateUi();
        }

        void Tool(string text, EventHandler click, bool requiresDb)
        {
            ToolStripButton b = new ToolStripButton(text);
            b.Click += click;
            tools.Items.Add(b);
            if (requiresDb) needsDb.Add(b);
        }

        void UpdateUi()
        {
            foreach (ToolStripItem i in needsDb) i.Enabled = db != null;
            if (db == null) return;
            StringBuilder sb = new StringBuilder(Path.GetFileName(originalPath));
            if (applied.Count > 0) sb.Append("  +  " + string.Join(", ", applied.ConvertAll(Path.GetFileName)));
            if (dirty) sb.Append("  (changed, not saved)");
            info.Text = sb.ToString();
        }

        public override bool CanOpen(string p) { return p.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".mst", StringComparison.OrdinalIgnoreCase); }

        public override void Open(string p)
        {
            try
            {
                if (p.EndsWith(".mst", StringComparison.OrdinalIgnoreCase))
                {
                    string mst = p;
                    using (OpenFileDialog d = new OpenFileDialog())
                    {
                        d.Title = "Choose the MSI that " + Path.GetFileName(mst) + " is for";
                        d.Filter = "Windows Installer (*.msi)|*.msi";
                        d.InitialDirectory = Path.GetDirectoryName(mst);
                        if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                        if (!OpenMsi(d.FileName)) return;
                    }
                    Apply(mst);
                    return;
                }
                OpenMsi(p);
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

        bool OpenMsi(string p)
        {
            if (!ConfirmClose()) return false;
            CloseDb();
            string work = Path.Combine(Path.GetTempPath(), "PackVice", "edit-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            workPath = Path.Combine(work, Path.GetFileName(p));
            File.Copy(p, workPath, true);
            File.SetAttributes(workPath, FileAttributes.Normal);
            db = MsiDatabase.Open(workPath, MsiNative.MSIDBOPEN_TRANSACT);
            originalPath = Path.GetFullPath(p);
            applied.Clear();
            dirty = false;
            ReloadTables("Property");
            Log("Opened " + p);
            UpdateUi();
            return true;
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

        public bool ConfirmClose()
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
                if (c.IsBinary) { gc.ReadOnly = true; gc.DefaultCellStyle.ForeColor = SystemColors.GrayText; }
            }
            loading = false;
            ApplyFilter();
            Host.SetBusy(null);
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
            string[] values = Ui.Prompt(FindForm(), "Add row to " + table.Name, labels, null, hints);
            if (values == null) return;
            try
            {
                object[] row = new object[values.Length];
                for (int i = 0; i < values.Length; i++)
                {
                    if (table.Columns[i].IsBinary) row[i] = values[i].Trim().Length == 0 ? null : (object)new StreamFile(values[i].Trim().Trim('"'));
                    else row[i] = values[i].Length == 0 ? null : values[i];
                }
                db.InsertRow(table, row);
                dirty = true;
                LoadTable(table.Name);
                UpdateUi();
            }
            catch (Exception ex) { Error(ex); }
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
            try
            {
                foreach (DataRow r in rows) db.DeleteRow(table, originals[r]);
                dirty = true;
                LoadTable(table.Name);
                UpdateUi();
            }
            catch (Exception ex) { Error(ex); }
        }

        void ExportBinary()
        {
            object[] row = CurrentRow();
            if (row == null || grid.CurrentCell == null) return;
            int col = grid.CurrentCell.ColumnIndex;
            if (!table.Columns[col].IsBinary || row[col] == null) { Error(new Exception("Choose a cell with binary data.")); return; }
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.FileName = Convert.ToString(row[0]);
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                try { db.ExportBinary(table, row, col, d.FileName); Log("Saved " + d.FileName); }
                catch (Exception ex) { Error(ex); }
            }
        }

        void ImportBinary()
        {
            object[] row = CurrentRow();
            if (row == null || grid.CurrentCell == null) return;
            int col = grid.CurrentCell.ColumnIndex;
            if (!table.Columns[col].IsBinary) { Error(new Exception("Choose a cell in a binary column.")); return; }
            using (OpenFileDialog d = new OpenFileDialog())
            {
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                try
                {
                    db.ImportBinary(table, row, col, d.FileName);
                    dirty = true;
                    LoadTable(table.Name);
                    UpdateUi();
                }
                catch (Exception ex) { Error(ex); }
            }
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
                if (d.ShowDialog(FindForm()) == DialogResult.OK && Save(d.FileName)) { }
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
            try
            {
                db.ApplyTransform(mst);
                applied.Add(mst);
                dirty = true;
                ReloadTables(table == null ? null : table.Name);
                Log("Applied " + mst + ". Save as MST to write a transform that includes it and your edits.");
                UpdateUi();
            }
            catch (Exception ex) { Error(ex); }
        }

        void SaveMst()
        {
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "Transforms (*.mst)|*.mst";
                d.InitialDirectory = Path.GetDirectoryName(originalPath);
                d.FileName = applied.Count > 0 ? Path.GetFileName(applied[applied.Count - 1]) : Path.GetFileNameWithoutExtension(originalPath) + ".mst";
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                try
                {
                    db.Commit();
                    using (MsiDatabase reference = MsiDatabase.Open(originalPath, MsiNative.MSIDBOPEN_READONLY))
                        db.GenerateTransform(reference, d.FileName);
                    Log("Saved transform " + d.FileName + ". It holds every difference from " + Path.GetFileName(originalPath) + ".");
                    Log("Install with: msiexec /i \"" + Path.GetFileName(originalPath) + "\" TRANSFORMS=\"" + Path.GetFileName(d.FileName) + "\" /qn");
                }
                catch (Exception ex) { Error(ex); }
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
                db.SetSummary(s);
                dirty = true;
                UpdateUi();
                Log("Summary information changed. Note: an MST does not carry summary changes, only table changes.");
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
                try { db.ExportIdt(table.Name, d.SelectedPath, table.Name + ".idt"); Log("Exported " + Path.Combine(d.SelectedPath, table.Name + ".idt")); }
                catch (Exception ex) { Error(ex); }
            }
        }

        void ImportTables()
        {
            using (OpenFileDialog d = new OpenFileDialog())
            {
                d.Filter = "Table files (*.idt)|*.idt";
                d.Multiselect = true;
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                try
                {
                    foreach (string f in d.FileNames) db.ImportIdt(Path.GetDirectoryName(f), Path.GetFileName(f));
                    dirty = true;
                    ReloadTables(Path.GetFileNameWithoutExtension(d.FileNames[0]));
                    Log("Imported " + d.FileNames.Length + " table file(s)");
                    UpdateUi();
                }
                catch (Exception ex) { Error(ex); }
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
