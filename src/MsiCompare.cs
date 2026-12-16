using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace PackVice
{
    public enum DiffKind { Same, Added, Removed, Changed }

    public sealed class MsiCompareOptions
    {
        // Leave out _Validation, _Streams, _Storages and _SummaryInformation.
        public bool HideSystemTables = true;
        // Do not report the package code (the revision number of the summary) as a difference.
        public bool IgnorePackageCode = true;
    }

    public sealed class SummaryDiff
    {
        public string Field, Old, New;
        public SummaryDiff(string field, string o, string n) { Field = field; Old = o; New = n; }
    }

    public sealed class CellDiff
    {
        public string Column, Old, New;
        public CellDiff(string column, string o, string n) { Column = column; Old = o; New = n; }
    }

    public sealed class RowDiff
    {
        public DiffKind Kind;
        // The primary key cells joined with "/".
        public string Key = "";
        public object[] Old, New;
        public List<CellDiff> Cells = new List<CellDiff>();
    }

    public sealed class TableDiff
    {
        public string Name;
        public DiffKind Status = DiffKind.Same;
        public List<string> ColumnChanges = new List<string>();
        public List<RowDiff> Rows = new List<RowDiff>();
        // The columns of each side (null when the table is not there), so a page can show the rows.
        public List<MsiColumn> ColumnsOld, ColumnsNew;
        public int RowsOld, RowsNew;
        public int Added, Removed, Changed;

        public int Count { get { return Added + Removed + Changed; } }
    }

    public sealed class MsiDiff
    {
        public string PathA, PathB;
        public List<SummaryDiff> Summary = new List<SummaryDiff>();
        public List<TableDiff> Tables = new List<TableDiff>();

        public int TablesAdded, TablesRemoved, TablesChanged;
        public int RowsAdded, RowsRemoved, RowsChanged;

        public bool HasChanges
        {
            get { return Summary.Count > 0 || TablesAdded + TablesRemoved + TablesChanged > 0; }
        }

        public TableDiff Find(string table)
        {
            foreach (TableDiff t in Tables) if (t.Name == table) return t;
            return null;
        }

        // One line for the status bar and the report.
        public string SummaryLine()
        {
            if (!HasChanges) return "No differences.";
            return "Tables: " + TablesAdded + " added, " + TablesRemoved + " removed, " + TablesChanged + " changed" + ". Rows: "
                + RowsAdded + " added, " + RowsRemoved + " removed, " + RowsChanged + " changed. Summary information: "
                + Summary.Count + (Summary.Count == 1 ? " difference" : " differences") + ".";
        }
    }

    public static class MsiCompare
    {
        public static readonly string[] SystemTables = { "_Validation", "_Streams", "_Storages", "_SummaryInformation" };

        public static bool IsSystemTable(string name)
        {
            return Array.IndexOf(SystemTables, name) >= 0;
        }

        public static MsiDiff Compare(IMsiSource a, IMsiSource b, MsiCompareOptions o)
        {
            if (a == null) throw new ArgumentNullException("a");
            if (b == null) throw new ArgumentNullException("b");
            if (o == null) o = new MsiCompareOptions();
            MsiDiff d = new MsiDiff();
            d.PathA = a.Path;
            d.PathB = b.Path;
            CompareSummary(a, b, o, d);

            HashSet<string> namesA = new HashSet<string>(a.Tables(), StringComparer.Ordinal);
            HashSet<string> namesB = new HashSet<string>(b.Tables(), StringComparer.Ordinal);
            List<string> all = new List<string>(namesA);
            foreach (string n in namesB) if (!namesA.Contains(n)) all.Add(n);
            all.Sort(StringComparer.Ordinal);

            foreach (string name in all)
            {
                if (o.HideSystemTables && IsSystemTable(name)) continue;
                TableDiff t = CompareTable(a, b, name, namesA.Contains(name), namesB.Contains(name));
                d.Tables.Add(t);
                if (t.Status == DiffKind.Added) d.TablesAdded++;
                else if (t.Status == DiffKind.Removed) d.TablesRemoved++;
                else if (t.Status == DiffKind.Changed) d.TablesChanged++;
                d.RowsAdded += t.Added;
                d.RowsRemoved += t.Removed;
                d.RowsChanged += t.Changed;
            }
            return d;
        }

        static void CompareSummary(IMsiSource a, IMsiSource b, MsiCompareOptions o, MsiDiff d)
        {
            SummaryInfo sa = a.Summary() ?? new SummaryInfo();
            SummaryInfo sb = b.Summary() ?? new SummaryInfo();
            Add(d, "Title", sa.Title, sb.Title);
            Add(d, "Subject", sa.Subject, sb.Subject);
            Add(d, "Author", sa.Author, sb.Author);
            Add(d, "Keywords", sa.Keywords, sb.Keywords);
            Add(d, "Comments", sa.Comments, sb.Comments);
            Add(d, "Platform and languages", sa.Template, sb.Template);
            Add(d, "Last saved by", sa.LastSavedBy, sb.LastSavedBy);
            if (!o.IgnorePackageCode) Add(d, "Package code", sa.RevisionNumber, sb.RevisionNumber);
            Add(d, "Created by", sa.AppName, sb.AppName);
            Add(d, "Code page", sa.Codepage.ToString(CultureInfo.InvariantCulture), sb.Codepage.ToString(CultureInfo.InvariantCulture));
            Add(d, "Schema (page count)", sa.PageCount.ToString(CultureInfo.InvariantCulture), sb.PageCount.ToString(CultureInfo.InvariantCulture));
            Add(d, "Word count", sa.WordCount.ToString(CultureInfo.InvariantCulture), sb.WordCount.ToString(CultureInfo.InvariantCulture));
            Add(d, "Security", sa.Security.ToString(CultureInfo.InvariantCulture), sb.Security.ToString(CultureInfo.InvariantCulture));
            Add(d, "Created", Time(sa.Created), Time(sb.Created));
            Add(d, "Last saved", Time(sa.LastSaved), Time(sb.LastSaved));
        }

        static string Time(DateTime? t)
        {
            return t.HasValue ? t.Value.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) : null;
        }

        static void Add(MsiDiff d, string field, string o, string n)
        {
            if (string.Equals(o ?? "", n ?? "", StringComparison.Ordinal)) return;
            d.Summary.Add(new SummaryDiff(field, o ?? "", n ?? ""));
        }

        static TableDiff CompareTable(IMsiSource a, IMsiSource b, string name, bool inA, bool inB)
        {
            TableDiff t = new TableDiff();
            t.Name = name;
            MsiTable ta = inA ? a.Load(name) : null;
            MsiTable tb = inB ? b.Load(name) : null;
            if (ta != null) { t.ColumnsOld = ta.Columns; t.RowsOld = ta.Rows.Count; }
            if (tb != null) { t.ColumnsNew = tb.Columns; t.RowsNew = tb.Rows.Count; }

            if (ta == null)
            {
                t.Status = DiffKind.Added;
                foreach (object[] r in tb.Rows) t.Rows.Add(OneSided(DiffKind.Added, tb, r));
                t.Added = t.Rows.Count;
                return t;
            }
            if (tb == null)
            {
                t.Status = DiffKind.Removed;
                foreach (object[] r in ta.Rows) t.Rows.Add(OneSided(DiffKind.Removed, ta, r));
                t.Removed = t.Rows.Count;
                return t;
            }

            ColumnDiffs(ta, tb, t);

            // The columns both tables have, by name. The key is made from the key columns of A that B also has.
            List<int> keyA = new List<int>(), keyB = new List<int>(), comA = new List<int>(), comB = new List<int>();
            for (int i = 0; i < ta.Columns.Count; i++)
            {
                int j = IndexOf(tb, ta.Columns[i].Name);
                if (j < 0) continue;
                comA.Add(i);
                comB.Add(j);
                if (ta.Columns[i].IsKey || tb.Columns[j].IsKey) { keyA.Add(i); keyB.Add(j); }
            }
            if (keyA.Count == 0) { keyA = comA; keyB = comB; }

            Dictionary<string, object[]> rowsB = new Dictionary<string, object[]>(StringComparer.Ordinal);
            List<string> orderB = new List<string>();
            foreach (object[] r in tb.Rows)
            {
                string k = MakeKey(r, keyB, rowsB);
                rowsB[k] = r;
                orderB.Add(k);
            }
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            Dictionary<string, object[]> usedA = new Dictionary<string, object[]>(StringComparer.Ordinal);
            foreach (object[] r in ta.Rows)
            {
                string k = MakeKey(r, keyA, usedA);
                usedA[k] = r;
                object[] other;
                if (!rowsB.TryGetValue(k, out other))
                {
                    RowDiff rd = new RowDiff();
                    rd.Kind = DiffKind.Removed;
                    rd.Key = k;
                    rd.Old = r;
                    t.Rows.Add(rd);
                    t.Removed++;
                    continue;
                }
                seen.Add(k);
                List<CellDiff> cells = new List<CellDiff>();
                for (int c = 0; c < comA.Count; c++)
                {
                    if (CellsEqual(a, ta, r, comA[c], b, tb, other, comB[c], ta.Columns[comA[c]], tb.Columns[comB[c]])) continue;
                    cells.Add(new CellDiff(ta.Columns[comA[c]].Name, Show(a, ta, r, comA[c]), Show(b, tb, other, comB[c])));
                }
                if (cells.Count > 0)
                {
                    RowDiff rd = new RowDiff();
                    rd.Kind = DiffKind.Changed;
                    rd.Key = k;
                    rd.Old = r;
                    rd.New = other;
                    rd.Cells = cells;
                    t.Rows.Add(rd);
                    t.Changed++;
                }
            }
            foreach (string k in orderB)
            {
                if (seen.Contains(k) || usedA.ContainsKey(k)) continue;
                RowDiff rd = new RowDiff();
                rd.Kind = DiffKind.Added;
                rd.Key = k;
                rd.New = rowsB[k];
                t.Rows.Add(rd);
                t.Added++;
            }
            if (t.Count > 0 || t.ColumnChanges.Count > 0) t.Status = DiffKind.Changed;
            return t;
        }

        static RowDiff OneSided(DiffKind kind, MsiTable t, object[] row)
        {
            RowDiff rd = new RowDiff();
            rd.Kind = kind;
            List<int> keys = new List<int>();
            for (int i = 0; i < t.Columns.Count; i++) if (t.Columns[i].IsKey) keys.Add(i);
            if (keys.Count == 0) for (int i = 0; i < t.Columns.Count; i++) keys.Add(i);
            rd.Key = KeyText(row, keys);
            if (kind == DiffKind.Added) rd.New = row; else rd.Old = row;
            return rd;
        }

        static void ColumnDiffs(MsiTable ta, MsiTable tb, TableDiff t)
        {
            foreach (MsiColumn c in ta.Columns)
            {
                int j = IndexOf(tb, c.Name);
                if (j < 0) t.ColumnChanges.Add("Column " + c.Name + " removed (" + c.Type + ")");
                else if (!string.Equals(c.Type, tb.Columns[j].Type, StringComparison.Ordinal))
                    t.ColumnChanges.Add("Column " + c.Name + " type changed from " + c.Type + " to " + tb.Columns[j].Type);
                else if (c.IsKey != tb.Columns[j].IsKey)
                    t.ColumnChanges.Add("Column " + c.Name + (tb.Columns[j].IsKey ? " became" : " is no longer") + " part of the primary key");
            }
            foreach (MsiColumn c in tb.Columns)
                if (IndexOf(ta, c.Name) < 0) t.ColumnChanges.Add("Column " + c.Name + " added (" + c.Type + ")");
        }

        static int IndexOf(MsiTable t, string column)
        {
            for (int i = 0; i < t.Columns.Count; i++)
                if (string.Equals(t.Columns[i].Name, column, StringComparison.Ordinal)) return i;
            return -1;
        }

        static string MakeKey(object[] row, List<int> keys, Dictionary<string, object[]> used)
        {
            string k = KeyText(row, keys);
            if (!used.ContainsKey(k)) return k;
            int n = 2;
            while (used.ContainsKey(k + "#" + n)) n++;
            return k + "#" + n;
        }

        static string KeyText(object[] row, List<int> keys)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < keys.Count; i++)
            {
                if (i > 0) sb.Append('/');
                sb.Append(Text(row[keys[i]]));
            }
            return sb.ToString();
        }

        static string Text(object v)
        {
            if (v == null) return "";
            if (v is int) return ((int)v).ToString(CultureInfo.InvariantCulture);
            if (v is long) return ((long)v).ToString(CultureInfo.InvariantCulture);
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        static bool IsBinary(object v)
        {
            return v is BinaryMarker;
        }

        static bool CellsEqual(IMsiSource a, MsiTable ta, object[] ra, int ca, IMsiSource b, MsiTable tb, object[] rb, int cb, MsiColumn colA, MsiColumn colB)
        {
            object x = ra[ca], y = rb[cb];
            if (x == null && y == null) return true;
            if (x == null || y == null) return false;
            if (IsBinary(x) || IsBinary(y))
            {
                if (!(IsBinary(x) && IsBinary(y))) return false;
                string hx = a.StreamHash(ta.Name, ra, ca);
                string hy = b.StreamHash(tb.Name, rb, cb);
                if (hx == null && hy == null) return true;
                return string.Equals(hx, hy, StringComparison.OrdinalIgnoreCase);
            }
            if ((x is int || x is long) && (y is int || y is long)) return Convert.ToInt64(x) == Convert.ToInt64(y);
            return string.Equals(Text(x), Text(y), StringComparison.Ordinal);
        }

        // The text of a cell for the list of changes. A binary cell shows the start of its hash.
        static string Show(IMsiSource s, MsiTable t, object[] row, int col)
        {
            object v = row[col];
            if (v == null) return "";
            if (IsBinary(v))
            {
                string h = s.StreamHash(t.Name, row, col);
                return h == null ? "[Binary data]" : "[Binary data, SHA256 " + h.Substring(0, Math.Min(16, h.Length)).ToLowerInvariant() + "]";
            }
            return Text(v);
        }

        // The text of any cell, for pages and reports.
        public static string CellText(object v)
        {
            if (v == null) return "";
            if (IsBinary(v)) return "[Binary data]";
            return Text(v);
        }
    }
}
