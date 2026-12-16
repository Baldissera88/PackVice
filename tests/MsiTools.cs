namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;

    // Runs the builder SQL through msitools instead of msi.dll.
    public class MsibuildWriter : IMsiWriter
    {
        readonly string msi;
        public readonly List<string> Statements = new List<string>();
        public MsibuildWriter(string path) { msi = path; }

        public void Exec(string sql, params object[] args)
        {
            if (sql.StartsWith("INSERT INTO `_Streams`"))
            {
                MsiTools.Run("msibuild", msi, "-a", (string)args[0], ((StreamFile)args[1]).Path);
                return;
            }
            if (args != null && args.Length > 0)
            {
                Match m = Regex.Match(sql, @"^INSERT INTO `(\w+)` \((.*)\) VALUES");
                string[] cols = m.Groups[2].Value.Split(',');
                List<string> c = new List<string>(), v = new List<string>();
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i] == null) continue;
                    if (args[i] is StreamFile) throw new Exception("binary insert not supported in test writer");
                    c.Add(cols[i].Trim());
                    v.Add(args[i] is int ? args[i].ToString() : "'" + args[i] + "'");
                }
                sql = "INSERT INTO `" + m.Groups[1].Value + "` (" + string.Join(", ", c.ToArray()) + ") VALUES (" + string.Join(", ", v.ToArray()) + ")";
            }
            Statements.Add(sql);
            MsiTools.Run("msibuild", msi, "-q", sql);
        }

        public void ImportIdt(string folder, string file) { MsiTools.Run("msibuild", msi, "-i", Path.Combine(folder, file)); }

        public void SetSummary(SummaryInfo s) { MsiTools.Run("msibuild", msi, "-s", s.Subject, s.Author, s.Template, s.RevisionNumber); }

        public void Commit() { }
    }

    public class GcabCab : ICabMaker
    {
        public void Make(string cabPath, List<KeyValuePair<string, string>> files)
        {
            string dir = Path.Combine(Path.GetDirectoryName(cabPath), "cabsrc");
            Directory.CreateDirectory(dir);
            List<string> args = new List<string>();
            args.Add("-c");
            args.Add("-z");
            args.Add(cabPath);
            foreach (KeyValuePair<string, string> f in files)
            {
                File.Copy(f.Value, Path.Combine(dir, f.Key), true);
                args.Add(f.Key);
            }
            ProcessStartInfo psi = new ProcessStartInfo("gcab", "\"" + string.Join("\" \"", args.ToArray()) + "\"");
            psi.WorkingDirectory = dir;
            psi.UseShellExecute = false;
            using (Process p = Process.Start(psi)) { p.WaitForExit(); if (p.ExitCode != 0) throw new Exception("gcab failed"); }
        }
    }

    // Helpers for the engine tests.
    public static class MsiTools
    {
        public static bool Have(string tool)
        {
            string path = Environment.GetEnvironmentVariable("PATH") ?? "";
            foreach (string d in path.Split(Path.PathSeparator))
            {
                if (d.Length == 0) continue;
                try { if (File.Exists(Path.Combine(d, tool))) return true; }
                catch (Exception) { }
            }
            return false;
        }

        public static bool HaveMsiTools { get { return Have("msibuild") && Have("msiinfo") && Have("gcab"); } }

        public static string Run(string exe, params string[] args)
        {
            StringBuilder a = new StringBuilder();
            foreach (string x in args) a.Append(" \"" + x.Replace("\"", "\\\"") + "\"");
            ProcessStartInfo psi = new ProcessStartInfo(exe, a.ToString().Trim());
            psi.UseShellExecute = false;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.StandardOutputEncoding = Encoding.UTF8;
            using (Process p = Process.Start(psi))
            {
                string err = null;
                System.Threading.Thread t = new System.Threading.Thread(delegate () { err = p.StandardError.ReadToEnd(); });
                t.Start();
                string o = p.StandardOutput.ReadToEnd();
                t.Join();
                p.WaitForExit();
                if (p.ExitCode != 0) throw new Exception(exe + " failed: " + o + err + "\nargs:" + a);
                return o;
            }
        }

        public static string TempDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "pvtest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        public static void Cleanup(string dir)
        {
            try { Directory.Delete(dir, true); }
            catch (Exception) { }
        }

        public static string BuildDemoMsi(string folder, string output, bool wrap)
        {
            MsiProject p = new MsiProject();
            p.ProductName = "Example Notes";
            p.Manufacturer = "Example Software";
            p.Version = "1.2.3";
            p.UpgradeCode = "{11111111-2222-3333-4444-555555555555}";
            p.Description = "Demo package";
            p.Files = MsiProject.FilesFromFolder(folder);
            if (wrap)
            {
                p.Root = InstallRoot.ProgramData;
                p.InstallCommand = MsiProject.CommandFor("tool.ps1", "-Mode Install");
                p.UninstallCommand = MsiProject.CommandFor("tool.ps1", "-Mode Uninstall");
            }
            else
            {
                ShortcutSpec s = new ShortcutSpec();
                s.RelativePath = "app.exe";
                s.Name = "Example Notes";
                s.Desktop = true;
                p.Shortcuts.Add(s);
            }
            string work = Path.Combine(Path.GetTempPath(), "pvtest-" + Guid.NewGuid().ToString("N"));
            if (File.Exists(output)) File.Delete(output);
            MsibuildWriter w = new MsibuildWriter(output);
            MsiBuilder.Build(p, w, new GcabCab(), work, delegate (string s) { });
            MsiTools.Cleanup(work);
            return output;
        }
    }

    // Reads an MSI through msiinfo (msitools), so the tests can run on Linux where msi.dll is not there.
    public sealed class MsitoolsSource : IMsiSource
    {
        readonly string path;
        readonly Dictionary<string, MsiTable> cache = new Dictionary<string, MsiTable>(StringComparer.Ordinal);
        List<string> tables;

        public MsitoolsSource(string msi) { path = msi; }

        public string Path { get { return path; } }

        public List<string> Tables()
        {
            if (tables == null)
            {
                tables = new List<string>();
                foreach (string l in MsiTools.Run("msiinfo", "tables", path).Replace("\r", "").Split('\n'))
                    if (l.Trim().Length > 0 && !l.StartsWith("_SummaryInformation") && !l.StartsWith("_ForceCodepage")) tables.Add(l.Trim());
                tables.Add("_Streams");
                tables.Sort(StringComparer.Ordinal);
            }
            return tables;
        }

        public MsiTable Load(string table)
        {
            MsiTable t;
            if (cache.TryGetValue(table, out t)) return t;
            t = new MsiTable();
            t.Name = table;
            if (table == "_Streams")
            {
                MsiColumn n = new MsiColumn(); n.Name = "Name"; n.Type = "s62"; n.IsKey = true;
                MsiColumn d = new MsiColumn(); d.Name = "Data"; d.Type = "V0";
                t.Columns.Add(n);
                t.Columns.Add(d);
                foreach (string l in MsiTools.Run("msiinfo", "streams", path).Replace("\r", "").Split('\n'))
                    if (l.Trim().Length > 0) t.Rows.Add(new object[] { l.Trim(), BinaryMarker.Instance });
                cache[table] = t;
                return t;
            }
            string[] lines = MsiTools.Run("msiinfo", "export", path, table).Replace("\r", "").Split('\n');
            string[] names = lines[0].Split('\t'), types = lines[1].Split('\t'), keys = lines[2].Split('\t');
            for (int i = 0; i < names.Length; i++)
            {
                MsiColumn c = new MsiColumn();
                c.Name = names[i];
                c.Type = types[i];
                c.IsKey = Array.IndexOf(keys, names[i], 1) >= 0;
                t.Columns.Add(c);
            }
            for (int li = 3; li < lines.Length; li++)
            {
                if (lines[li].Length == 0) continue;
                string[] cells = lines[li].Split('\t');
                object[] row = new object[names.Length];
                for (int i = 0; i < row.Length; i++)
                {
                    string v = i < cells.Length ? cells[i] : "";
                    if (v.Length == 0) row[i] = null;
                    else if (t.Columns[i].IsBinary) row[i] = BinaryMarker.Instance;
                    else if (t.Columns[i].IsInteger) row[i] = int.Parse(v);
                    else row[i] = v;
                }
                t.Rows.Add(row);
            }
            cache[table] = t;
            return t;
        }

        public SummaryInfo Summary()
        {
            SummaryInfo s = new SummaryInfo();
            foreach (string l in MsiTools.Run("msiinfo", "suminfo", path).Replace("\r", "").Split('\n'))
            {
                int i = l.IndexOf(": ", StringComparison.Ordinal);
                if (i < 0) continue;
                string k = l.Substring(0, i).Trim(), v = l.Substring(i + 2).Trim();
                if (k == "Title") s.Title = v;
                else if (k == "Subject") s.Subject = v;
                else if (k == "Author") s.Author = v;
                else if (k == "Keywords") s.Keywords = v;
                else if (k == "Comments") s.Comments = v;
                else if (k == "Template") s.Template = v;
                else if (k.StartsWith("Revision")) s.RevisionNumber = v;
            }
            return s;
        }

        public string StreamHash(string table, object[] row, int column) { return null; }

        public void Dispose() { }
    }

    // A small MSI in memory, to test compare and checks without any tool. AddTable gives the columns as "Name:type" and
    // a "*" before the name of a key column.
    public sealed class FakeMsi : IMsiSource
    {
        public string FilePath = "fake.msi";
        public SummaryInfo Info = new SummaryInfo();
        public readonly Dictionary<string, MsiTable> Data = new Dictionary<string, MsiTable>(StringComparer.Ordinal);
        // "table|key" -> hash, for binary cells
        public readonly Dictionary<string, string> Hashes = new Dictionary<string, string>(StringComparer.Ordinal);

        public FakeMsi()
        {
            Info.Template = "x64;1033";
            Info.RevisionNumber = "{AAAAAAAA-0000-0000-0000-000000000001}";
        }

        public string Path { get { return FilePath; } }

        public List<string> Tables()
        {
            List<string> l = new List<string>(Data.Keys);
            l.Sort(StringComparer.Ordinal);
            return l;
        }

        public MsiTable Load(string table)
        {
            MsiTable t;
            if (!Data.TryGetValue(table, out t)) throw new Exception("No table " + table);
            return t;
        }

        public SummaryInfo Summary() { return Info; }

        public string StreamHash(string table, object[] row, int column)
        {
            string k = table + "|" + Convert.ToString(row[0]);
            string h;
            return Hashes.TryGetValue(k, out h) ? h : null;
        }

        public void Dispose() { }

        public MsiTable AddTable(string name, params string[] columns)
        {
            MsiTable t = new MsiTable();
            t.Name = name;
            foreach (string c in columns)
            {
                MsiColumn col = new MsiColumn();
                string n = c;
                if (n.StartsWith("*")) { col.IsKey = true; n = n.Substring(1); }
                int i = n.IndexOf(':');
                col.Name = n.Substring(0, i);
                col.Type = n.Substring(i + 1);
                t.Columns.Add(col);
            }
            Data[name] = t;
            return t;
        }

        public FakeMsi Row(string table, params object[] cells)
        {
            Data[table].Rows.Add(cells);
            return this;
        }

        public FakeMsi Prop(string name, string value)
        {
            if (!Data.ContainsKey("Property")) AddTable("Property", "*Property:s72", "Value:l0");
            Row("Property", name, value);
            return this;
        }

        public FakeMsi RemoveProp(string name)
        {
            MsiTable t = Data["Property"];
            t.Rows.RemoveAll(delegate (object[] r) { return (string)r[0] == name; });
            return this;
        }

        // A package that triggers none of the checks.
        public static FakeMsi Clean()
        {
            FakeMsi m = new FakeMsi();
            m.FilePath = "clean.msi";
            m.Prop("ProductName", "Example Notes").Prop("Manufacturer", "Example Software").Prop("ProductVersion", "1.2.3")
             .Prop("ProductCode", "{3C5A1F10-4B7E-4D2A-9E61-0A1B2C3D4E5F}").Prop("UpgradeCode", "{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}")
             .Prop("ALLUSERS", "1").Prop("MSIRESTARTMANAGERCONTROL", "Disable");
            m.AddTable("Component", "*Component:s72", "ComponentId:S38", "Directory_:s72", "Attributes:i2", "Condition:S255", "KeyPath:S72");
            m.Row("Component", "C_Main", "{5B1D0E22-6C3F-4A8B-8E7D-1F2A3B4C5D6E}", "INSTALLDIR", 256, null, "F_Main");
            m.Row("Component", "C_Help", "{6C2E1F33-7D40-4B9C-9F8E-2A3B4C5D6E7F}", "INSTALLDIR", 256, null, "F_Help");
            m.AddTable("File", "*File:s72", "Component_:s72", "FileName:l255", "FileSize:i4", "Version:S72", "Language:S20", "Attributes:I2", "Sequence:i2");
            m.Row("File", "F_Main", "C_Main", "notes.exe", 1000, "1.2.3.0", null, null, 1);
            m.Row("File", "F_Help", "C_Help", "notes.chm", 500, null, null, null, 2);
            m.AddTable("Media", "*DiskId:i2", "LastSequence:i2", "DiskPrompt:L64", "Cabinet:S255", "VolumeLabel:S32", "Source:S72");
            m.Row("Media", 1, 2, null, "#cab1.cab", null, null);
            m.AddTable("_Streams", "*Name:s62", "Data:V0");
            m.Row("_Streams", "cab1.cab", BinaryMarker.Instance);
            m.AddTable("Upgrade", "*UpgradeCode:s38", "*VersionMin:S20", "*VersionMax:S20", "*Language:S255", "*Attributes:i4", "Remove:S255", "ActionProperty:s72");
            m.Row("Upgrade", "{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}", null, "1.2.3", null, 256, null, "PREVIOUSVERSIONSINSTALLED");
            m.AddTable("InstallExecuteSequence", "*Action:s72", "Condition:S255", "Sequence:I2");
            m.Row("InstallExecuteSequence", "InstallValidate", null, 1400);
            m.Row("InstallExecuteSequence", "RemoveExistingProducts", null, 1410);
            m.Row("InstallExecuteSequence", "InstallFinalize", null, 6600);
            m.AddTable("InstallUISequence", "*Action:s72", "Condition:S255", "Sequence:I2");
            m.Row("InstallUISequence", "CostFinalize", null, 1000);
            m.AddTable("CustomAction", "*Action:s72", "Type:i2", "Source:S72", "Target:L255");
            m.Row("CustomAction", "SetData", 51, "CustomActionData", "[INSTALLDIR]");
            return m;
        }
    }
}
