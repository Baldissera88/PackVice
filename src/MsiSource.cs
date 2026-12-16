using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;

namespace PackVice
{
    // Reads one MSI, or an MSI with an MST applied, through msi.dll. With an MST the MSI is copied to a temp file first,
    // so the original is never touched.
    public sealed class MsiDbSource : IMsiSource
    {
        MsiDatabase db;
        string tempCopy;
        readonly string path;
        readonly Dictionary<string, MsiTable> cache = new Dictionary<string, MsiTable>(StringComparer.Ordinal);

        MsiDbSource(MsiDatabase d, string msiPath, string temp)
        {
            db = d;
            path = msiPath;
            tempCopy = temp;
        }

        public string Path { get { return path; } }

        public static MsiDbSource Open(string msiPath, string mstPath)
        {
            if (string.IsNullOrEmpty(msiPath)) throw new ArgumentException("No MSI file was given.");
            if (!File.Exists(msiPath)) throw new FileNotFoundException("The MSI file was not found.", msiPath);
            if (string.IsNullOrEmpty(mstPath))
                return new MsiDbSource(MsiDatabase.Open(msiPath, MsiNative.MSIDBOPEN_READONLY), msiPath, null);

            if (!File.Exists(mstPath)) throw new FileNotFoundException("The MST file was not found.", mstPath);
            string temp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PackVice-src-" + Guid.NewGuid().ToString("N") + ".msi");
            File.Copy(msiPath, temp, true);
            try
            {
                File.SetAttributes(temp, FileAttributes.Normal);
                MsiDatabase d = MsiDatabase.Open(temp, MsiNative.MSIDBOPEN_TRANSACT);
                try { d.ApplyTransform(mstPath, MsiDatabase.IgnoreTransformErrors); }
                catch (Exception)
                {
                    d.Dispose();
                    throw;
                }
                return new MsiDbSource(d, msiPath, temp);
            }
            catch (Exception)
            {
                TryDelete(temp);
                throw;
            }
        }

        public List<string> Tables()
        {
            List<string> names = db.GetTables();
            if (!names.Contains("_Streams")) names.Add("_Streams");
            names.Sort(StringComparer.Ordinal);
            return names;
        }

        public MsiTable Load(string table)
        {
            MsiTable t;
            if (cache.TryGetValue(table, out t)) return t;
            t = db.LoadTable(table);
            cache[table] = t;
            return t;
        }

        public SummaryInfo Summary()
        {
            return db.GetSummary();
        }

        public string StreamHash(string table, object[] row, int column)
        {
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "PackVice-cell-" + Guid.NewGuid().ToString("N") + ".bin");
            try
            {
                MsiTable t = Load(table);
                db.ExportBinary(t, row, column, tmp);
                using (FileStream fs = File.OpenRead(tmp))
                using (SHA256 sha = SHA256.Create())
                    return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
            }
            catch (Exception)
            {
                return null;
            }
            finally { TryDelete(tmp); }
        }

        public void Dispose()
        {
            if (db != null)
            {
                db.Dispose();
                db = null;
            }
            if (tempCopy != null)
            {
                TryDelete(tempCopy);
                tempCopy = null;
            }
        }

        static void TryDelete(string file)
        {
            try { if (File.Exists(file)) File.Delete(file); }
            catch (Exception) { }
        }
    }
}
