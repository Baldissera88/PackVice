using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace PackVice
{
    public class MsiException : Exception
    {
        public int Code { get; private set; }

        public MsiException(string message, int code) : base(message)
        {
            Code = code;
        }

        internal static void Check(int rc, string what)
        {
            if (rc == MsiNative.ERROR_SUCCESS) return;
            string detail = LastError();
            string text = what + " failed (error " + rc + ")";
            if (!string.IsNullOrEmpty(detail)) text += ": " + detail;
            throw new MsiException(text, rc);
        }

        static string LastError()
        {
            IntPtr rec = MsiNative.MsiGetLastErrorRecord();
            if (rec == IntPtr.Zero) return null;
            try
            {
                uint size = 1024;
                StringBuilder sb = new StringBuilder((int)size);
                if (MsiNative.MsiFormatRecord(IntPtr.Zero, rec, sb, ref size) == 0) return sb.ToString();
                return null;
            }
            finally { MsiNative.MsiCloseHandle(rec); }
        }
    }

    // Marks a parameter that should be loaded into a binary column from a file.
    public sealed class StreamFile
    {
        public readonly string Path;
        public StreamFile(string path) { Path = path; }
    }

    public interface IMsiWriter
    {
        void Exec(string sql, params object[] args);
        void ImportIdt(string folder, string file);
        void SetSummary(SummaryInfo info);
        void Commit();
    }

    public class MsiColumn
    {
        public string Name;
        public string Type;
        public bool IsKey;

        public bool IsInteger { get { char c = char.ToLowerInvariant(Type[0]); return c == 'i' || c == 'j'; } }
        public bool IsBinary { get { return char.ToLowerInvariant(Type[0]) == 'v'; } }
        public bool IsNullable { get { return char.IsUpper(Type[0]); } }
        public int Size { get { int n; int.TryParse(Type.Substring(1), out n); return n; } }

        public string Describe()
        {
            string kind = IsBinary ? "Binary" : IsInteger ? (Size == 2 ? "Short integer" : "Long integer") : (Size == 0 ? "String" : "String(" + Size + ")");
            if (char.ToLowerInvariant(Type[0]) == 'l') kind += ", localizable";
            if (IsNullable) kind += ", nullable";
            if (IsKey) kind += ", key";
            return kind;
        }
    }

    public class MsiTable
    {
        public string Name;
        public List<MsiColumn> Columns = new List<MsiColumn>();
        public List<object[]> Rows = new List<object[]>();
    }

    public class SummaryInfo
    {
        public int Codepage = 1252;
        public string Title, Subject, Author, Keywords, Comments, Template, LastSavedBy, RevisionNumber, AppName;
        public DateTime? Created, LastSaved;
        public int PageCount, WordCount, Security;
    }

    public sealed class MsiDatabase : IMsiWriter, IDisposable
    {
        IntPtr handle;
        public string Path { get; private set; }

        public IntPtr Handle { get { return handle; } }

        MsiDatabase(IntPtr h, string path)
        {
            handle = h;
            Path = path;
        }

        public static MsiDatabase Open(string path, int mode)
        {
            IntPtr h;
            MsiException.Check(MsiNative.MsiOpenDatabase(path, (IntPtr)mode, out h), "Opening " + System.IO.Path.GetFileName(path));
            return new MsiDatabase(h, path);
        }

        public void Dispose()
        {
            if (handle != IntPtr.Zero)
            {
                MsiNative.MsiCloseHandle(handle);
                handle = IntPtr.Zero;
            }
        }

        public void Commit()
        {
            MsiException.Check(MsiNative.MsiDatabaseCommit(handle), "Saving the database");
        }

        static void SetParams(IntPtr rec, object[] args)
        {
            for (int i = 0; i < args.Length; i++)
            {
                uint f = (uint)(i + 1);
                object a = args[i];
                if (a == null) continue;
                if (a is int) MsiException.Check(MsiNative.MsiRecordSetInteger(rec, f, (int)a), "Setting a value");
                else if (a is StreamFile) MsiException.Check(MsiNative.MsiRecordSetStream(rec, f, ((StreamFile)a).Path), "Reading " + ((StreamFile)a).Path);
                else MsiException.Check(MsiNative.MsiRecordSetString(rec, f, Convert.ToString(a)), "Setting a value");
            }
        }

        public void Exec(string sql, params object[] args)
        {
            IntPtr view;
            MsiException.Check(MsiNative.MsiDatabaseOpenView(handle, sql, out view), "Query " + sql);
            IntPtr rec = IntPtr.Zero;
            try
            {
                if (args != null && args.Length > 0)
                {
                    rec = MsiNative.MsiCreateRecord((uint)args.Length);
                    SetParams(rec, args);
                }
                MsiException.Check(MsiNative.MsiViewExecute(view, rec), "Query " + sql);
            }
            finally
            {
                if (rec != IntPtr.Zero) MsiNative.MsiCloseHandle(rec);
                MsiNative.MsiViewClose(view);
                MsiNative.MsiCloseHandle(view);
            }
        }

        public void ImportIdt(string folder, string file)
        {
            MsiException.Check(MsiNative.MsiDatabaseImport(handle, folder, file), "Importing " + file);
        }

        public void ExportIdt(string table, string folder, string file)
        {
            MsiException.Check(MsiNative.MsiDatabaseExport(handle, table, folder, file), "Exporting " + table);
        }

        internal static string GetString(IntPtr rec, uint field)
        {
            uint size = 256;
            StringBuilder sb = new StringBuilder((int)size + 1);
            int rc = MsiNative.MsiRecordGetString(rec, field, sb, ref size);
            if (rc == MsiNative.ERROR_MORE_DATA)
            {
                size++;
                sb = new StringBuilder((int)size + 1);
                rc = MsiNative.MsiRecordGetString(rec, field, sb, ref size);
            }
            MsiException.Check(rc, "Reading a value");
            return sb.ToString();
        }

        public List<string[]> Query(string sql, params object[] args)
        {
            List<string[]> result = new List<string[]>();
            IntPtr view;
            MsiException.Check(MsiNative.MsiDatabaseOpenView(handle, sql, out view), "Query " + sql);
            IntPtr prm = IntPtr.Zero;
            try
            {
                if (args != null && args.Length > 0)
                {
                    prm = MsiNative.MsiCreateRecord((uint)args.Length);
                    SetParams(prm, args);
                }
                MsiException.Check(MsiNative.MsiViewExecute(view, prm), "Query " + sql);
                IntPtr rec;
                while (MsiNative.MsiViewFetch(view, out rec) == MsiNative.ERROR_SUCCESS)
                {
                    uint n = MsiNative.MsiRecordGetFieldCount(rec);
                    string[] row = new string[n];
                    for (uint i = 1; i <= n; i++)
                        row[i - 1] = MsiNative.MsiRecordIsNull(rec, i) ? null : GetString(rec, i);
                    result.Add(row);
                    MsiNative.MsiCloseHandle(rec);
                }
            }
            finally
            {
                if (prm != IntPtr.Zero) MsiNative.MsiCloseHandle(prm);
                MsiNative.MsiViewClose(view);
                MsiNative.MsiCloseHandle(view);
            }
            return result;
        }

        public bool TableExists(string table)
        {
            return Query("SELECT `Name` FROM `_Tables` WHERE `Name` = ?", table).Count > 0;
        }

        public List<string> GetTables()
        {
            List<string> names = new List<string>();
            foreach (string[] r in Query("SELECT `Name` FROM `_Tables`")) names.Add(r[0]);
            names.Sort(StringComparer.Ordinal);
            return names;
        }

        public string GetProperty(string name)
        {
            if (!TableExists("Property")) return null;
            List<string[]> r = Query("SELECT `Value` FROM `Property` WHERE `Property` = ?", name);
            return r.Count > 0 ? r[0][0] : null;
        }

        public Dictionary<string, string> GetProperties()
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!TableExists("Property")) return d;
            foreach (string[] r in Query("SELECT `Property`, `Value` FROM `Property`")) d[r[0]] = r[1];
            return d;
        }

        public int CountRows(string table)
        {
            if (!TableExists(table)) return 0;
            return Query("SELECT * FROM `" + table + "`").Count;
        }

        List<string> PrimaryKeys(string table)
        {
            IntPtr rec;
            List<string> keys = new List<string>();
            if (MsiNative.MsiDatabaseGetPrimaryKeys(handle, table, out rec) != 0) return keys;
            try
            {
                uint n = MsiNative.MsiRecordGetFieldCount(rec);
                for (uint i = 1; i <= n; i++) keys.Add(GetString(rec, i));
            }
            finally { MsiNative.MsiCloseHandle(rec); }
            return keys;
        }

        public MsiTable LoadTable(string table)
        {
            MsiTable t = new MsiTable();
            t.Name = table;
            List<string> keys = PrimaryKeys(table);
            IntPtr view;
            MsiException.Check(MsiNative.MsiDatabaseOpenView(handle, "SELECT * FROM `" + table + "`", out view), "Opening table " + table);
            try
            {
                MsiException.Check(MsiNative.MsiViewExecute(view, IntPtr.Zero), "Reading table " + table);
                IntPtr names, types;
                MsiException.Check(MsiNative.MsiViewGetColumnInfo(view, MsiNative.MSICOLINFO_NAMES, out names), "Reading columns");
                MsiException.Check(MsiNative.MsiViewGetColumnInfo(view, MsiNative.MSICOLINFO_TYPES, out types), "Reading columns");
                uint n = MsiNative.MsiRecordGetFieldCount(names);
                for (uint i = 1; i <= n; i++)
                {
                    MsiColumn c = new MsiColumn();
                    c.Name = GetString(names, i);
                    c.Type = GetString(types, i);
                    c.IsKey = keys.Contains(c.Name);
                    t.Columns.Add(c);
                }
                MsiNative.MsiCloseHandle(names);
                MsiNative.MsiCloseHandle(types);

                IntPtr rec;
                while (MsiNative.MsiViewFetch(view, out rec) == MsiNative.ERROR_SUCCESS)
                {
                    object[] row = new object[n];
                    for (uint i = 1; i <= n; i++)
                    {
                        MsiColumn c = t.Columns[(int)i - 1];
                        if (MsiNative.MsiRecordIsNull(rec, i)) row[i - 1] = null;
                        else if (c.IsBinary) row[i - 1] = BinaryMarker.Instance;
                        else if (c.IsInteger) row[i - 1] = MsiNative.MsiRecordGetInteger(rec, i);
                        else row[i - 1] = GetString(rec, i);
                    }
                    t.Rows.Add(row);
                    MsiNative.MsiCloseHandle(rec);
                }
            }
            finally
            {
                MsiNative.MsiViewClose(view);
                MsiNative.MsiCloseHandle(view);
            }
            return t;
        }

        static string KeyWhere(MsiTable t, List<object> args, object[] keyRow)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < t.Columns.Count; i++)
            {
                if (!t.Columns[i].IsKey) continue;
                sb.Append(sb.Length == 0 ? " WHERE " : " AND ");
                sb.Append('`').Append(t.Columns[i].Name).Append("` = ?");
                args.Add(keyRow[i]);
            }
            return sb.ToString();
        }

        // Fetches one row as a live record so it can be changed or deleted.
        IntPtr OpenRow(MsiTable t, object[] keyRow, out IntPtr view)
        {
            List<object> args = new List<object>();
            string sql = "SELECT * FROM `" + t.Name + "`" + KeyWhere(t, args, keyRow);
            MsiException.Check(MsiNative.MsiDatabaseOpenView(handle, sql, out view), "Finding the row");
            IntPtr prm = MsiNative.MsiCreateRecord((uint)args.Count);
            try
            {
                SetParams(prm, args.ToArray());
                MsiException.Check(MsiNative.MsiViewExecute(view, prm), "Finding the row");
            }
            finally { MsiNative.MsiCloseHandle(prm); }
            IntPtr rec;
            if (MsiNative.MsiViewFetch(view, out rec) != MsiNative.ERROR_SUCCESS)
            {
                MsiNative.MsiViewClose(view);
                MsiNative.MsiCloseHandle(view);
                view = IntPtr.Zero;
                throw new MsiException("The row was not found in " + t.Name + ".", 0);
            }
            return rec;
        }

        static void CloseRow(IntPtr view, IntPtr rec)
        {
            if (rec != IntPtr.Zero) MsiNative.MsiCloseHandle(rec);
            if (view != IntPtr.Zero)
            {
                MsiNative.MsiViewClose(view);
                MsiNative.MsiCloseHandle(view);
            }
        }

        static void SetField(IntPtr rec, MsiColumn c, uint f, object v)
        {
            if (c.IsBinary)
            {
                StreamFile sf = v as StreamFile;
                if (sf != null) MsiException.Check(MsiNative.MsiRecordSetStream(rec, f, sf.Path), "Reading " + sf.Path);
                else if (v == null) MsiNative.MsiRecordSetString(rec, f, null);
                return;
            }
            if (v == null || (v is string && ((string)v).Length == 0 && c.IsInteger)) { MsiNative.MsiRecordSetString(rec, f, null); return; }
            if (c.IsInteger)
            {
                int n;
                if (v is int) n = (int)v;
                else if (!int.TryParse(Convert.ToString(v).Trim(), out n))
                    throw new MsiException("Column " + c.Name + " needs a whole number.", 0);
                MsiException.Check(MsiNative.MsiRecordSetInteger(rec, f, n), "Setting " + c.Name);
            }
            else
            {
                string s = Convert.ToString(v);
                MsiException.Check(MsiNative.MsiRecordSetString(rec, f, s.Length == 0 ? null : s), "Setting " + c.Name);
            }
        }

        public void InsertRow(MsiTable t, object[] values)
        {
            IntPtr view;
            MsiException.Check(MsiNative.MsiDatabaseOpenView(handle, "SELECT * FROM `" + t.Name + "`", out view), "Opening " + t.Name);
            IntPtr rec = MsiNative.MsiCreateRecord((uint)t.Columns.Count);
            try
            {
                MsiException.Check(MsiNative.MsiViewExecute(view, IntPtr.Zero), "Opening " + t.Name);
                for (int i = 0; i < t.Columns.Count; i++) SetField(rec, t.Columns[i], (uint)(i + 1), values[i]);
                MsiException.Check(MsiNative.MsiViewModify(view, MsiNative.MSIMODIFY_INSERT, rec), "Adding the row to " + t.Name);
            }
            finally { CloseRow(view, rec); }
        }

        public void DeleteRow(MsiTable t, object[] keyRow)
        {
            IntPtr view;
            IntPtr rec = OpenRow(t, keyRow, out view);
            try { MsiException.Check(MsiNative.MsiViewModify(view, MsiNative.MSIMODIFY_DELETE, rec), "Deleting the row"); }
            finally { CloseRow(view, rec); }
        }

        // Changes a row. Binary columns keep their data unless a StreamFile is passed.
        public void UpdateRow(MsiTable t, object[] oldRow, object[] newRow)
        {
            bool keyChanged = false;
            for (int i = 0; i < t.Columns.Count; i++)
                if (t.Columns[i].IsKey && !Equals(Convert.ToString(oldRow[i]), Convert.ToString(newRow[i]))) keyChanged = true;

            IntPtr view;
            IntPtr rec = OpenRow(t, oldRow, out view);
            try
            {
                if (!keyChanged)
                {
                    for (int i = 0; i < t.Columns.Count; i++)
                    {
                        if (t.Columns[i].IsKey) continue;
                        if (t.Columns[i].IsBinary && !(newRow[i] is StreamFile)) continue;
                        SetField(rec, t.Columns[i], (uint)(i + 1), newRow[i]);
                    }
                    MsiException.Check(MsiNative.MsiViewModify(view, MsiNative.MSIMODIFY_UPDATE, rec), "Saving the row");
                    return;
                }

                // A key change is a delete plus an insert. Binary data is carried over through temp files.
                object[] values = (object[])newRow.Clone();
                List<string> temps = new List<string>();
                try
                {
                    for (int i = 0; i < t.Columns.Count; i++)
                    {
                        if (!t.Columns[i].IsBinary || values[i] is StreamFile) continue;
                        if (MsiNative.MsiRecordIsNull(rec, (uint)(i + 1))) { values[i] = null; continue; }
                        string tmp = System.IO.Path.GetTempFileName();
                        temps.Add(tmp);
                        File.WriteAllBytes(tmp, ReadStream(rec, (uint)(i + 1)));
                        values[i] = new StreamFile(tmp);
                    }
                    MsiException.Check(MsiNative.MsiViewModify(view, MsiNative.MSIMODIFY_DELETE, rec), "Changing the row key");
                    CloseRow(view, rec);
                    rec = IntPtr.Zero;
                    view = IntPtr.Zero;
                    try { InsertRow(t, values); }
                    catch
                    {
                        object[] restore = (object[])oldRow.Clone();
                        for (int i = 0; i < t.Columns.Count; i++)
                            if (t.Columns[i].IsBinary) restore[i] = values[i];
                        try { InsertRow(t, restore); } catch { }
                        throw;
                    }
                }
                finally
                {
                    foreach (string f in temps) try { File.Delete(f); } catch { }
                }
            }
            finally { CloseRow(view, rec); }
        }

        static byte[] ReadStream(IntPtr rec, uint field)
        {
            MemoryStream ms = new MemoryStream();
            byte[] buf = new byte[65536];
            while (true)
            {
                uint size = (uint)buf.Length;
                MsiException.Check(MsiNative.MsiRecordReadStream(rec, field, buf, ref size), "Reading binary data");
                if (size == 0) break;
                ms.Write(buf, 0, (int)size);
            }
            return ms.ToArray();
        }

        public void ExportBinary(MsiTable t, object[] row, int column, string file)
        {
            IntPtr view;
            IntPtr rec = OpenRow(t, row, out view);
            try { File.WriteAllBytes(file, ReadStream(rec, (uint)(column + 1))); }
            finally { CloseRow(view, rec); }
        }

        public void ImportBinary(MsiTable t, object[] row, int column, string file)
        {
            object[] n = (object[])row.Clone();
            n[column] = new StreamFile(file);
            UpdateRow(t, row, n);
        }

        public void DropTable(string table)
        {
            Exec("DROP TABLE `" + table + "`");
        }

        // Writes the differences between this database and the reference into an MST.
        public void GenerateTransform(MsiDatabase reference, string mstPath)
        {
            if (File.Exists(mstPath)) File.Delete(mstPath);
            int rc = MsiNative.MsiDatabaseGenerateTransform(handle, reference.handle, mstPath, 0, 0);
            if (rc == 232) throw new MsiException("There are no changes to save in a transform.", rc);
            MsiException.Check(rc, "Creating the transform");
            // Validate on product code only, so the MST also works when ProductVersion changes in a later build.
            MsiException.Check(MsiNative.MsiCreateTransformSummaryInfo(handle, reference.handle, mstPath, 0, 0x0002), "Writing the transform summary");
        }

        public void ApplyTransform(string mstPath)
        {
            ApplyTransform(mstPath, 0);
        }

        // The error conditions that Orca ignores: add an existing row, delete a missing row, add an existing table,
        // delete a missing table, update a missing row and a changed code page.
        public const int IgnoreTransformErrors = 0x3F;

        public void ApplyTransform(string mstPath, int errorConditions)
        {
            MsiException.Check(MsiNative.MsiDatabaseApplyTransform(handle, mstPath, errorConditions), "Applying " + System.IO.Path.GetFileName(mstPath));
        }

        public SummaryInfo GetSummary()
        {
            IntPtr h;
            MsiException.Check(MsiNative.MsiGetSummaryInformation(handle, null, 0, out h), "Reading summary information");
            try
            {
                SummaryInfo s = new SummaryInfo();
                s.Codepage = SumInt(h, 1);
                s.Title = SumStr(h, 2);
                s.Subject = SumStr(h, 3);
                s.Author = SumStr(h, 4);
                s.Keywords = SumStr(h, 5);
                s.Comments = SumStr(h, 6);
                s.Template = SumStr(h, 7);
                s.LastSavedBy = SumStr(h, 8);
                s.RevisionNumber = SumStr(h, 9);
                s.Created = SumTime(h, 12);
                s.LastSaved = SumTime(h, 13);
                s.PageCount = SumInt(h, 14);
                s.WordCount = SumInt(h, 15);
                s.AppName = SumStr(h, 18);
                s.Security = SumInt(h, 19);
                return s;
            }
            finally { MsiNative.MsiCloseHandle(h); }
        }

        static string SumStr(IntPtr h, uint pid)
        {
            uint type; int iv; FILETIME ft = new FILETIME();
            uint size = 512;
            StringBuilder sb = new StringBuilder((int)size + 1);
            int rc = MsiNative.MsiSummaryInfoGetProperty(h, pid, out type, out iv, ref ft, sb, ref size);
            if (rc == MsiNative.ERROR_MORE_DATA)
            {
                size++;
                sb = new StringBuilder((int)size + 1);
                rc = MsiNative.MsiSummaryInfoGetProperty(h, pid, out type, out iv, ref ft, sb, ref size);
            }
            return rc == 0 && type == MsiNative.VT_LPSTR ? sb.ToString() : null;
        }

        static int SumInt(IntPtr h, uint pid)
        {
            uint type; int iv; FILETIME ft = new FILETIME();
            uint size = 0;
            StringBuilder sb = new StringBuilder(1);
            int rc = MsiNative.MsiSummaryInfoGetProperty(h, pid, out type, out iv, ref ft, sb, ref size);
            return (rc == 0 || rc == MsiNative.ERROR_MORE_DATA) && (type == MsiNative.VT_I2 || type == MsiNative.VT_I4) ? iv : 0;
        }

        static DateTime? SumTime(IntPtr h, uint pid)
        {
            uint type; int iv; FILETIME ft = new FILETIME();
            uint size = 0;
            StringBuilder sb = new StringBuilder(1);
            int rc = MsiNative.MsiSummaryInfoGetProperty(h, pid, out type, out iv, ref ft, sb, ref size);
            if ((rc != 0 && rc != MsiNative.ERROR_MORE_DATA) || type != MsiNative.VT_FILETIME) return null;
            long ticks = ((long)(uint)ft.dwHighDateTime << 32) | (uint)ft.dwLowDateTime;
            try { return DateTime.FromFileTimeUtc(ticks).ToLocalTime(); } catch { return null; }
        }

        public void SetSummary(SummaryInfo s)
        {
            IntPtr h;
            MsiException.Check(MsiNative.MsiGetSummaryInformation(handle, null, 20, out h), "Opening summary information");
            try
            {
                SetInt(h, 1, MsiNative.VT_I2, s.Codepage);
                SetStr(h, 2, s.Title);
                SetStr(h, 3, s.Subject);
                SetStr(h, 4, s.Author);
                SetStr(h, 5, s.Keywords);
                SetStr(h, 6, s.Comments);
                SetStr(h, 7, s.Template);
                SetStr(h, 8, s.LastSavedBy);
                SetStr(h, 9, s.RevisionNumber);
                if (s.Created.HasValue) SetTime(h, 12, s.Created.Value);
                if (s.LastSaved.HasValue) SetTime(h, 13, s.LastSaved.Value);
                SetInt(h, 14, MsiNative.VT_I4, s.PageCount);
                SetInt(h, 15, MsiNative.VT_I4, s.WordCount);
                SetStr(h, 18, s.AppName);
                SetInt(h, 19, MsiNative.VT_I4, s.Security);
                MsiException.Check(MsiNative.MsiSummaryInfoPersist(h), "Saving summary information");
            }
            finally { MsiNative.MsiCloseHandle(h); }
        }

        static void SetStr(IntPtr h, uint pid, string v)
        {
            if (v == null) return;
            FILETIME ft = new FILETIME();
            MsiException.Check(MsiNative.MsiSummaryInfoSetProperty(h, pid, MsiNative.VT_LPSTR, 0, ref ft, v), "Setting summary property " + pid);
        }

        static void SetInt(IntPtr h, uint pid, uint type, int v)
        {
            FILETIME ft = new FILETIME();
            MsiException.Check(MsiNative.MsiSummaryInfoSetProperty(h, pid, type, v, ref ft, null), "Setting summary property " + pid);
        }

        static void SetTime(IntPtr h, uint pid, DateTime v)
        {
            long t = v.ToFileTimeUtc();
            FILETIME ft = new FILETIME();
            ft.dwLowDateTime = (int)(t & 0xFFFFFFFF);
            ft.dwHighDateTime = (int)(t >> 32);
            MsiException.Check(MsiNative.MsiSummaryInfoSetProperty(h, pid, MsiNative.VT_FILETIME, 0, ref ft, null), "Setting summary property " + pid);
        }
    }

    public sealed class BinaryMarker
    {
        public static readonly BinaryMarker Instance = new BinaryMarker();
        public override string ToString() { return "[Binary data]"; }
    }
}
