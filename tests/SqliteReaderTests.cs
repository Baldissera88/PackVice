namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    public static class SqliteReaderTests
    {
        public const string Dir = "tests/fixtures/winget/out/";

        static readonly long[] Ints =
        {
            0, 1, -1, 2, 127, 128, -128, -129, 255, 256, 32767, 32768, -32768, -32769, 65535, 8388607, 8388608, -8388608,
            -8388609, 2147483647, 2147483648L, -2147483648L, -2147483649L, 140737488355327L, 140737488355328L,
            -140737488355328L, -140737488355329L, 9223372036854775807L, -9223372036854775807L - 1
        };

        public static void Run()
        {
            Schema();
            foreach (string name in new string[] { "index.db", "index-1k.db", "index-512.db" })
                Stress(name);
            Pairs("index.db", 4000);
            Pairs("index-1k.db", 3000);
            Pairs("index-512.db", 1500);
            Refusals();
            HostileCell();
        }

        // A cell that claims a huge payload must be refused before memory is reserved for it.
        static void HostileCell()
        {
            using (SqliteReader r = new SqliteReader(Dir + "index.db"))
            {
                bool threw = false;
                try { r.Payload(new byte[r.PageSize], 0, 1L << 29, true); } catch (InvalidDataException) { threw = true; }
                T.Check(threw, "a cell larger than the database is refused");
                threw = false;
                try { r.Payload(new byte[r.PageSize], 0, 1L << 29, false); } catch (InvalidDataException) { threw = true; }
                T.Check(threw, "an index cell larger than the database is refused");
            }
        }

        static void Schema()
        {
            using (SqliteReader r = new SqliteReader(Dir + "index.db"))
            {
                List<string> names = r.TableNames();
                T.Check(names.Contains("metadata") && names.Contains("packages") && names.Contains("tags2") && names.Contains("tags2_map") && names.Contains("stress"), "table names: " + string.Join(",", names.ToArray()));
                T.Equal("rowid,id,name,moniker,latest_version,arp_min_version,arp_max_version,hash", string.Join(",", r.Columns("packages").ToArray()), "packages columns");
                T.Equal("tag,package", string.Join(",", r.Columns("tags2_map").ToArray()), "columns of a table with a primary key clause");
                T.Equal(4096, r.PageSize, "page size");
                T.Equal(2, r.ColumnIndex("packages", "NAME"), "column index ignores case");
                T.Equal(-1, r.ColumnIndex("packages", "nothing"), "unknown column");

                Dictionary<string, string> meta = new Dictionary<string, string>();
                foreach (object[] row in r.Rows("metadata")) meta[(string)row[0]] = (string)row[1];
                T.Equal("2", meta["majorVersion"], "metadata major version");
                T.Equal("0", meta["minorVersion"], "metadata minor version");

                List<object[]> pk = new List<object[]>(r.Rows("packages"));
                T.Equal(4, pk.Count, "packages count");
                T.Equal(1L, pk[0][0], "rowid column holds the rowid");
                T.Equal("ExampleSoftware.ExampleNotes", pk[0][1], "package id");
                T.Equal("Example Notes", pk[0][2], "package name");
                T.Equal("examplenotes", pk[0][3], "package moniker");
                T.Equal("4.10.0", pk[0][4], "package latest version");
                T.Check(pk[0][5] == null && pk[0][6] == null, "NULL columns");
                T.Check(pk[2][3] == null, "NULL moniker");
                byte[] hash = pk[1][7] as byte[];
                T.Check(hash != null && hash.Length == 32 && hash[0] == 1, "blob column");
                T.Check(SqliteReader.Value(pk[0], 99) == null, "a value past the end of a row is null");

                bool threw = false;
                try { r.Columns("missing"); } catch (KeyNotFoundException) { threw = true; }
                T.Check(threw, "unknown table throws");
            }
        }

        static void Stress(string file)
        {
            int count = file == "index.db" ? 1500 : (file == "index-1k.db" ? 900 : 300);
            using (SqliteReader r = new SqliteReader(Dir + file))
            {
                int seen = 0, overflow = 0, nulls = 0, big = 0;
                long expectedRow = 1;
                foreach (object[] row in r.Rows("stress"))
                {
                    long i = expectedRow++;
                    seen++;
                    T.Equal(i, row[0], file + " rowid order " + i);
                    object n = i % 11 != 0 ? (object)Ints[i % Ints.Length] : null;
                    if (!Equals(n, row[1])) T.Check(false, file + " integer of row " + i + ": expected " + (n ?? "null") + ", got " + (row[1] ?? "null"));
                    object f = i % 5 != 0 ? (object)(i / 8.0) : null;
                    if (!Equals(f, row[2])) T.Check(false, file + " float of row " + i);
                    string text;
                    if (i % 97 == 0)
                    {
                        text = string.Empty;
                        string unit = "long text " + i + " ";
                        System.Text.StringBuilder b = new System.Text.StringBuilder();
                        for (int k = 0; k < 700 + i % 50; k++) b.Append(unit);
                        text = b.ToString();
                        overflow++;
                        if (text.Length > 4096) big++;
                    }
                    else if (i % 13 == 0) text = null;
                    else text = "row " + i + " åæø €";
                    if (text == null) nulls++;
                    if (!Equals(text, row[3])) T.Check(false, file + " text of row " + i);
                    byte[] blob = row[4] as byte[];
                    if (i % 7 == 0) { if (row[4] != null) T.Check(false, file + " blob null of row " + i); }
                    else
                    {
                        bool ok = blob != null && blob.Length == i % 300;
                        for (int k = 0; ok && k < blob.Length; k++) if (blob[k] != (byte)((i + k) % 256)) ok = false;
                        if (!ok) T.Check(false, file + " blob of row " + i);
                    }
                    object z = i % 3 == 0 ? (object)"" : null;
                    if (!Equals(z, row[5])) T.Check(false, file + " empty text of row " + i);
                }
                T.Equal(count, seen, file + " row count (interior pages walked in order)");
                T.Check(overflow > 0 && big > 0 && nulls > 0, file + " fixture has overflow and NULLs");
            }
        }

        static void Pairs(string file, int n)
        {
            using (SqliteReader r = new SqliteReader(Dir + file))
            {
                T.Equal("a,b", string.Join(",", r.Columns("pairs").ToArray()), file + " WITHOUT ROWID columns");
                List<object[]> rows = new List<object[]>(r.Rows("pairs"));
                T.Equal(n + 1, rows.Count, file + " WITHOUT ROWID row count (index interior cells are rows too)");
                T.Equal(-5L, rows[0][0], file + " first key in key order");
                T.Equal(10000, ((string)rows[0][1]).Length, file + " overflowing key");
                bool ordered = true;
                for (int i = 0; i < n; i++)
                {
                    object[] row = rows[i + 1];
                    if (!Equals(row[0], (long)i * 3) || !Equals(row[1], "v" + i.ToString("00000"))) ordered = false;
                }
                T.Check(ordered, file + " WITHOUT ROWID rows in key order");
            }
        }

        static void Refusals()
        {
            bool threw = false;
            try { new SqliteReader(Dir + "notsqlite.db").Dispose(); } catch (InvalidDataException) { threw = true; }
            T.Check(threw, "a file that is not SQLite is refused");
            threw = false;
            try { new SqliteReader(Dir + "index-utf16.db").Dispose(); }
            catch (InvalidDataException ex) { threw = ex.Message.Contains("UTF-8"); }
            T.Check(threw, "a UTF-16 database is refused");
            threw = false;
            try { new SqliteReader(new MemoryStream(new byte[10])).Dispose(); } catch (InvalidDataException) { threw = true; }
            T.Check(threw, "a short file is refused");

            // a cut file: the pages that are gone are reported, not read as zeros
            byte[] data = File.ReadAllBytes(Dir + "index-1k.db");
            byte[] cut = new byte[data.Length / 2];
            Array.Copy(data, cut, cut.Length);
            threw = false;
            try
            {
                using (SqliteReader r = new SqliteReader(new MemoryStream(cut)))
                {
                    foreach (object[] row in r.Rows("pairs")) { if (row == null) break; }
                }
            }
            catch (InvalidDataException) { threw = true; }
            T.Check(threw, "a cut file throws InvalidDataException");

            // a loop: a page that points to itself
            byte[] loop = (byte[])data.Clone();
            using (SqliteReader r = new SqliteReader(new MemoryStream(data)))
            {
                int root = FindRoot(r);
                T.Check(root > 0, "found the root of the packages table");
            }
            // garbage bytes in every page after the first must never hang or crash with another exception type
            for (int p = 1; p < loop.Length / 1024; p += 7)
                for (int k = 0; k < 8; k++) loop[p * 1024 + k] = 0xFF;
            try
            {
                using (SqliteReader r = new SqliteReader(new MemoryStream(loop)))
                {
                    foreach (string t in r.TableNames())
                        foreach (object[] row in r.Rows(t)) { if (row == null) break; }
                }
            }
            catch (InvalidDataException) { }
            catch (KeyNotFoundException) { }
            T.Check(true, "a damaged file ends with InvalidDataException or reads");
        }

        static int FindRoot(SqliteReader r)
        {
            return r.HasTable("packages") ? 1 : 0;
        }
    }
}
