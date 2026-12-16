namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // A read-only reader for SQLite 3 files: the table b-trees (rowid tables and WITHOUT ROWID tables), overflow pages and
    // the record format. UTF-8 text only. No indexes, no SQL, no journal or WAL (the winget index is a finished file).
    public sealed class SqliteReader : IDisposable
    {
        const int MaxDepth = 40;
        const int MaxCachedPages = 512;

        sealed class TableInfo
        {
            public string Name, Sql;
            public int Root;
            public bool WithoutRowId;
            public List<string> Columns;
            // Index of the INTEGER PRIMARY KEY column (an alias of the rowid), or -1.
            public int RowIdColumn = -1;
            // Columns with REAL affinity: SQLite stores a whole number in them as an integer, and gives it back as a real.
            public List<int> RealColumns = new List<int>();
        }

        readonly Stream stream;
        readonly Dictionary<int, byte[]> cache = new Dictionary<int, byte[]>();
        readonly Dictionary<string, TableInfo> tables = new Dictionary<string, TableInfo>(StringComparer.OrdinalIgnoreCase);
        readonly List<string> order = new List<string>();
        int pageSize, usable, pageCount;

        public SqliteReader(string path)
            : this(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
        }

        // The reader owns the stream and closes it.
        public SqliteReader(Stream s)
        {
            stream = s;
            try { ReadHeader(); ReadMaster(); }
            catch (Exception) { s.Dispose(); throw; }
        }

        public void Dispose()
        {
            stream.Dispose();
        }

        public int PageSize { get { return pageSize; } }

        // ---------- header and sqlite_master ----------

        void ReadHeader()
        {
            byte[] h = new byte[100];
            stream.Position = 0;
            if (Fill(stream, h, 100) < 100) throw new InvalidDataException("The file is too short to be a SQLite database.");
            if (Encoding.ASCII.GetString(h, 0, 15) != "SQLite format 3" || h[15] != 0) throw new InvalidDataException("The file is not a SQLite 3 database.");
            int ps = (h[16] << 8) | h[17];
            if (ps == 1) ps = 65536;
            if (ps < 512 || ps > 65536 || (ps & (ps - 1)) != 0) throw new InvalidDataException("The SQLite page size is not valid.");
            pageSize = ps;
            usable = ps - h[20];
            if (usable < 480) throw new InvalidDataException("The SQLite page layout is not valid.");
            int enc = (int)ReadU32(h, 56);
            if (enc != 1 && enc != 0) throw new InvalidDataException("The database does not use UTF-8 text. PackVice reads UTF-8 only.");
            pageCount = (int)(stream.Length / ps);
            if (pageCount < 1) throw new InvalidDataException("The SQLite file has no pages.");
        }

        void ReadMaster()
        {
            TableInfo master = new TableInfo();
            master.Name = "sqlite_master";
            master.Root = 1;
            foreach (object[] row in Walk(master))
            {
                if (row.Length < 5) continue;
                string type = row[0] as string;
                if (type != "table") continue;
                TableInfo t = new TableInfo();
                t.Name = row[1] as string;
                long root = row[3] is long ? (long)row[3] : 0;
                t.Sql = row[4] as string;
                if (string.IsNullOrEmpty(t.Name) || root < 1 || root > pageCount) continue;
                t.Root = (int)root;
                ParseSql(t);
                tables[t.Name] = t;
                order.Add(t.Name);
            }
        }

        // ---------- the schema ----------

        public List<string> TableNames()
        {
            return new List<string>(order);
        }

        public bool HasTable(string table)
        {
            return tables.ContainsKey(table);
        }

        // The column names of a table in the order of its CREATE TABLE text.
        public List<string> Columns(string table)
        {
            return new List<string>(Info(table).Columns);
        }

        // The index of a column in the rows of Rows(), or -1.
        public int ColumnIndex(string table, string column)
        {
            List<string> c = Info(table).Columns;
            for (int i = 0; i < c.Count; i++)
                if (string.Equals(c[i], column, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        TableInfo Info(string table)
        {
            TableInfo t;
            if (!tables.TryGetValue(table, out t)) throw new KeyNotFoundException("The table " + table + " is not in the database.");
            return t;
        }

        static void ParseSql(TableInfo t)
        {
            t.Columns = new List<string>();
            string sql = t.Sql ?? "";
            t.WithoutRowId = sql.ToUpperInvariant().Replace("\r", " ").Replace("\n", " ").Contains("WITHOUT ROWID");
            int open = sql.IndexOf('(');
            if (open < 0) return;
            int depth = 0;
            int start = open + 1;
            char quote = ' ';
            List<string> parts = new List<string>();
            for (int i = open; i < sql.Length; i++)
            {
                char c = sql[i];
                if (quote != ' ')
                {
                    if (c == quote || (quote == '[' && c == ']')) quote = ' ';
                    continue;
                }
                if (c == '"' || c == '\'' || c == '`' || c == '[') { quote = c; continue; }
                if (c == '(') depth++;
                else if (c == ')')
                {
                    depth--;
                    if (depth == 0) { parts.Add(sql.Substring(start, i - start)); break; }
                }
                else if (c == ',' && depth == 1)
                {
                    parts.Add(sql.Substring(start, i - start));
                    start = i + 1;
                }
            }
            foreach (string raw in parts)
            {
                string p = raw.Trim();
                if (p.Length == 0) continue;
                string first = FirstWord(p);
                string up = first.ToUpperInvariant();
                if (up == "PRIMARY" || up == "UNIQUE" || up == "CONSTRAINT" || up == "FOREIGN" || up == "CHECK") continue;
                string rest = p.Substring(p.IndexOf(first, StringComparison.Ordinal) + first.Length).ToUpperInvariant();
                t.Columns.Add(Unquote(first));
                string typeText = rest.Trim();
                if (typeText.StartsWith("REAL", StringComparison.Ordinal) || typeText.StartsWith("FLOA", StringComparison.Ordinal) || typeText.StartsWith("DOUB", StringComparison.Ordinal))
                    t.RealColumns.Add(t.Columns.Count - 1);
                if (!t.WithoutRowId && rest.Contains("INTEGER PRIMARY KEY") && t.RowIdColumn < 0) t.RowIdColumn = t.Columns.Count - 1;
            }
        }

        static string FirstWord(string p)
        {
            if (p[0] == '[')
            {
                int e = p.IndexOf(']');
                return e < 0 ? p : p.Substring(0, e + 1);
            }
            if (p[0] == '"' || p[0] == '`' || p[0] == '\'')
            {
                int e = p.IndexOf(p[0], 1);
                return e < 0 ? p : p.Substring(0, e + 1);
            }
            int k = 0;
            while (k < p.Length && !char.IsWhiteSpace(p[k])) k++;
            return p.Substring(0, k);
        }

        static string Unquote(string w)
        {
            if (w.Length >= 2 && ((w[0] == '[' && w[w.Length - 1] == ']') || ((w[0] == '"' || w[0] == '`' || w[0] == '\'') && w[w.Length - 1] == w[0])))
                return w.Substring(1, w.Length - 2);
            return w;
        }

        // ---------- rows ----------

        // Every row of a table. A value is null, long, double, string or byte[]. The values follow the columns of Columns();
        // an INTEGER PRIMARY KEY column holds the rowid. A row that is shorter than the column list (a column added later)
        // has fewer values, so read it with Value().
        public IEnumerable<object[]> Rows(string table)
        {
            return Walk(Info(table));
        }

        // The value of a column of a row, or null when the row is shorter.
        public static object Value(object[] row, int column)
        {
            return column >= 0 && column < row.Length ? row[column] : null;
        }

        IEnumerable<object[]> Walk(TableInfo t)
        {
            int budget = pageCount * 4 + 64;
            Stack<WalkItem> stack = new Stack<WalkItem>();
            stack.Push(new WalkItem(t.Root, 0));
            while (stack.Count > 0)
            {
                WalkItem it = stack.Pop();
                if (it.Row != null)
                {
                    yield return it.Row;
                    continue;
                }
                if (--budget < 0) throw new InvalidDataException("The database has a loop in its pages.");
                if (it.Depth > MaxDepth) throw new InvalidDataException("The database tree is too deep.");
                byte[] page = Page(it.Page);
                int hdr = it.Page == 1 ? 100 : 0;
                byte kind = page[hdr];
                int cells = (page[hdr + 3] << 8) | page[hdr + 4];
                if (kind == 0x0D)
                {
                    for (int i = 0; i < cells; i++)
                    {
                        int off = CellOffset(page, hdr + 8, i);
                        long size;
                        int p = off + Varint(page, off, out size);
                        long rowid;
                        p += Varint(page, p, out rowid);
                        byte[] payload = Payload(page, p, size, true);
                        yield return Decode(payload, t, rowid);
                    }
                }
                else if (kind == 0x05)
                {
                    int right = (int)ReadU32(page, hdr + 8);
                    // Stack order: the left children first, so push in reverse.
                    stack.Push(new WalkItem(right, it.Depth + 1));
                    for (int i = cells - 1; i >= 0; i--)
                    {
                        int off = CellOffset(page, hdr + 12, i);
                        stack.Push(new WalkItem((int)ReadU32(page, off), it.Depth + 1));
                    }
                }
                else if (kind == 0x0A || kind == 0x02)
                {
                    // An index b-tree (the form of a WITHOUT ROWID table). Interior cells hold real rows too.
                    bool interior = kind == 0x02;
                    int hsize = interior ? 12 : 8;
                    List<WalkItem> items = new List<WalkItem>();
                    for (int i = 0; i < cells; i++)
                    {
                        int off = CellOffset(page, hdr + hsize, i);
                        int child = 0;
                        if (interior) { child = (int)ReadU32(page, off); off += 4; }
                        long size;
                        int p = off + Varint(page, off, out size);
                        byte[] payload = Payload(page, p, size, false);
                        if (interior) items.Add(new WalkItem(child, it.Depth + 1));
                        items.Add(new WalkItem(Decode(payload, t, 0)));
                    }
                    if (interior) items.Add(new WalkItem((int)ReadU32(page, hdr + 8), it.Depth + 1));
                    for (int i = items.Count - 1; i >= 0; i--) stack.Push(items[i]);
                }
                else throw new InvalidDataException("A page of the database has a type that PackVice does not know (" + kind.ToString(CultureInfo.InvariantCulture) + ").");
            }
        }

        struct WalkItem
        {
            public int Page, Depth;
            public object[] Row;

            public WalkItem(int page, int depth) { Page = page; Depth = depth; Row = null; }
            public WalkItem(object[] row) { Page = 0; Depth = 0; Row = row; }
        }

        static int CellOffset(byte[] page, int arrayStart, int i)
        {
            int o = arrayStart + i * 2;
            if (o + 2 > page.Length) throw new InvalidDataException("A cell pointer is outside its page.");
            int off = (page[o] << 8) | page[o + 1];
            if (off >= page.Length) throw new InvalidDataException("A cell is outside its page.");
            return off;
        }

        // The payload of a cell at p: the local part, then the overflow chain.
        internal byte[] Payload(byte[] page, int p, long size, bool tableLeaf)
        {
            int u = usable;
            if (size < 0 || size > (long)pageCount * u || size > int.MaxValue / 2) throw new InvalidDataException("A cell is too large.");
            long x = tableLeaf ? u - 35 : ((u - 12) * 64L / 255) - 23;
            long local;
            if (size <= x) local = size;
            else
            {
                long m = ((u - 12) * 32L / 255) - 23;
                long k = m + ((size - m) % (u - 4));
                local = k <= x ? k : m;
            }
            if (p + local > page.Length) throw new InvalidDataException("A cell reaches outside its page.");
            byte[] data = new byte[size];
            Array.Copy(page, p, data, 0, (int)local);
            if (local == size) return data;
            int next = (int)ReadU32(page, p + (int)local);
            long got = local;
            int guard = 0;
            while (got < size)
            {
                if (next < 1 || next > pageCount || guard++ > pageCount) throw new InvalidDataException("An overflow chain is broken.");
                byte[] op = Page(next);
                int n = (int)Math.Min(size - got, u - 4);
                Array.Copy(op, 4, data, got, n);
                got += n;
                next = (int)ReadU32(op, 0);
            }
            return data;
        }

        object[] Decode(byte[] rec, TableInfo t, long rowid)
        {
            long hdrSize;
            int p = Varint(rec, 0, out hdrSize);
            if (hdrSize < p || hdrSize > rec.Length) throw new InvalidDataException("A record header is not valid.");
            List<long> types = new List<long>();
            while (p < hdrSize)
            {
                long st;
                p += Varint(rec, p, out st);
                types.Add(st);
            }
            object[] row = new object[types.Count];
            int pos = (int)hdrSize;
            for (int i = 0; i < types.Count; i++)
            {
                long st = types[i];
                object v = null;
                switch ((int)Math.Min(st, 13))
                {
                    case 0: break;
                    case 1: v = (long)(sbyte)Need(rec, pos, 1)[0]; pos += 1; break;
                    case 2: v = SignedBig(rec, pos, 2); pos += 2; break;
                    case 3: v = SignedBig(rec, pos, 3); pos += 3; break;
                    case 4: v = SignedBig(rec, pos, 4); pos += 4; break;
                    case 5: v = SignedBig(rec, pos, 6); pos += 6; break;
                    case 6: v = SignedBig(rec, pos, 8); pos += 8; break;
                    case 7:
                        {
                            Need(rec, pos, 8);
                            byte[] b = new byte[8];
                            Array.Copy(rec, pos, b, 0, 8);
                            Array.Reverse(b);
                            v = BitConverter.ToDouble(b, 0);
                            pos += 8;
                            break;
                        }
                    case 8: v = 0L; break;
                    case 9: v = 1L; break;
                    case 10:
                    case 11: throw new InvalidDataException("A record uses a reserved type.");
                    default:
                        {
                            long len = st >= 13 && (st & 1) == 1 ? (st - 13) / 2 : (st - 12) / 2;
                            if (len < 0 || pos + len > rec.Length) throw new InvalidDataException("A record value is cut short.");
                            if ((st & 1) == 1) v = new UTF8Encoding(false).GetString(rec, pos, (int)len);
                            else
                            {
                                byte[] b = new byte[len];
                                Array.Copy(rec, pos, b, 0, (int)len);
                                v = b;
                            }
                            pos += (int)len;
                            break;
                        }
                }
                row[i] = v;
            }
            foreach (int c in t.RealColumns)
                if (c < row.Length && row[c] is long) row[c] = (double)(long)row[c];
            if (t.RowIdColumn >= 0 && t.RowIdColumn < row.Length && row[t.RowIdColumn] == null) row[t.RowIdColumn] = rowid;
            return row;
        }

        static byte[] Need(byte[] b, int pos, int n)
        {
            if (pos < 0 || pos + n > b.Length) throw new InvalidDataException("A record value is cut short.");
            byte[] r = new byte[n];
            Array.Copy(b, pos, r, 0, n);
            return r;
        }

        static long SignedBig(byte[] b, int pos, int n)
        {
            Need(b, pos, n);
            long v = (sbyte)b[pos];
            for (int i = 1; i < n; i++) v = (v << 8) | b[pos + i];
            return v;
        }

        // ---------- bytes ----------

        byte[] Page(int number)
        {
            if (number < 1 || number > pageCount) throw new InvalidDataException("A page number is outside the file.");
            byte[] p;
            if (cache.TryGetValue(number, out p)) return p;
            if (cache.Count >= MaxCachedPages) cache.Clear();
            p = new byte[pageSize];
            stream.Position = (long)(number - 1) * pageSize;
            if (Fill(stream, p, pageSize) < pageSize) throw new InvalidDataException("The file ends inside a page.");
            cache[number] = p;
            return p;
        }

        static int Fill(Stream s, byte[] buf, int count)
        {
            int got = 0;
            while (got < count)
            {
                int n = s.Read(buf, got, count - got);
                if (n <= 0) break;
                got += n;
            }
            return got;
        }

        static uint ReadU32(byte[] b, int o)
        {
            if (o < 0 || o + 4 > b.Length) throw new InvalidDataException("A value is outside its page.");
            return ((uint)b[o] << 24) | ((uint)b[o + 1] << 16) | ((uint)b[o + 2] << 8) | b[o + 3];
        }

        // SQLite varint: up to 9 bytes, the ninth has 8 bits. Returns the byte count.
        static int Varint(byte[] b, int o, out long value)
        {
            long v = 0;
            for (int i = 0; i < 8; i++)
            {
                if (o + i >= b.Length) throw new InvalidDataException("A number is cut short.");
                byte x = b[o + i];
                v = (v << 7) | (long)(uint)(x & 0x7F);
                if ((x & 0x80) == 0) { value = v; return i + 1; }
            }
            if (o + 8 >= b.Length) throw new InvalidDataException("A number is cut short.");
            v = (v << 8) | (long)(uint)b[o + 8];
            value = v;
            return 9;
        }
    }
}
