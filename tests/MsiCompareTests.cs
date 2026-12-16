namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    public static class MsiCompareTests
    {
        public static void Run()
        {
            Identical();
            Rows();
            TwoColumnKey();
            Tables();
            ColumnTypeChange();
            SummaryChange();
            PackageCodeOption();
            BinaryCells();
            SystemTables();
            ReportHtml();
            ReportCsv();
            RealMsi();
            TransformFlags();
        }

        // The compare page opens an MSI with a transform in the way Orca does: conflicts do not stop it.
        static void TransformFlags()
        {
            T.Equal(0x3F, MsiDatabase.IgnoreTransformErrors, "transform: all six error conditions are ignored");
            T.Check((MsiDatabase.IgnoreTransformErrors & 0x01) != 0 && (MsiDatabase.IgnoreTransformErrors & 0x02) != 0, "transform: existing row added and missing row deleted are ignored");
        }

        static FakeMsi Base()
        {
            FakeMsi m = new FakeMsi();
            m.Prop("ProductName", "Example Notes").Prop("ProductVersion", "1.0.0").Prop("Manufacturer", "Example Software");
            m.AddTable("File", "*File:s72", "Component_:s72", "FileName:l255", "FileSize:i4", "Sequence:i2");
            m.Row("File", "F1", "C1", "notes.exe", 1000, 1);
            m.Row("File", "F2", "C1", "notes.chm", 500, 2);
            m.Row("File", "F3", "C1", "old.dll", 40, 3);
            m.AddTable("FeatureComponents", "*Feature_:s38", "*Component_:s72");
            m.Row("FeatureComponents", "Main", "C1");
            m.Row("FeatureComponents", "Main", "C2");
            return m;
        }

        static MsiDiff Cmp(FakeMsi a, FakeMsi b)
        {
            return MsiCompare.Compare(a, b, new MsiCompareOptions());
        }

        static void Identical()
        {
            MsiDiff d = Cmp(Base(), Base());
            T.Check(!d.HasChanges, "compare: equal sources have no changes");
            T.Equal("No differences.", d.SummaryLine(), "compare: summary line for equal sources");
            foreach (TableDiff t in d.Tables) T.Equal(DiffKind.Same, t.Status, "compare: table " + t.Name + " is the same");
        }

        static void Rows()
        {
            FakeMsi a = Base(), b = Base();
            MsiTable f = b.Data["File"];
            f.Rows.RemoveAll(delegate (object[] r) { return (string)r[0] == "F3"; });
            f.Rows[0][3] = 2048;                      // F1 size changed
            f.Rows[1][2] = "notes.pdf";               // F2 name changed
            b.Row("File", "F4", "C1", "new.dll", 10, 4);
            MsiDiff d = Cmp(a, b);
            TableDiff t = d.Find("File");
            T.Equal(DiffKind.Changed, t.Status, "compare: File table changed");
            T.Equal(1, t.Added, "compare: one row added");
            T.Equal(1, t.Removed, "compare: one row removed");
            T.Equal(2, t.Changed, "compare: two rows changed");
            T.Equal(1, d.TablesChanged, "compare: one table changed");
            T.Equal(1, d.RowsAdded, "compare: total rows added");
            RowDiff added = null, removed = null, f1 = null;
            foreach (RowDiff r in t.Rows)
            {
                if (r.Kind == DiffKind.Added) added = r;
                if (r.Kind == DiffKind.Removed) removed = r;
                if (r.Kind == DiffKind.Changed && r.Key == "F1") f1 = r;
            }
            T.Check(added != null && added.Key == "F4" && added.New != null && added.Old == null, "compare: added row F4");
            T.Check(removed != null && removed.Key == "F3" && removed.Old != null && removed.New == null, "compare: removed row F3");
            T.Check(f1 != null && f1.Cells.Count == 1, "compare: F1 has one changed cell");
            if (f1 != null)
            {
                T.Equal("FileSize", f1.Cells[0].Column, "compare: changed column name");
                T.Equal("1000", f1.Cells[0].Old, "compare: old cell");
                T.Equal("2048", f1.Cells[0].New, "compare: new cell");
            }
            T.Equal(DiffKind.Same, d.Find("FeatureComponents").Status, "compare: other table is the same");
            T.Check(d.SummaryLine().Contains("1 added") || d.SummaryLine().Contains("Rows: 1 added"), "compare: summary line counts rows");
        }

        static void TwoColumnKey()
        {
            FakeMsi a = Base(), b = Base();
            b.Data["FeatureComponents"].Rows.RemoveAll(delegate (object[] r) { return (string)r[1] == "C2"; });
            b.Row("FeatureComponents", "Extra", "C1");
            MsiDiff d = Cmp(a, b);
            TableDiff t = d.Find("FeatureComponents");
            T.Equal(1, t.Added, "key: added with two key columns");
            T.Equal(1, t.Removed, "key: removed with two key columns");
            T.Equal(0, t.Changed, "key: none changed");
            bool keyOk = false;
            foreach (RowDiff r in t.Rows) if (r.Kind == DiffKind.Added && r.Key == "Extra/C1") keyOk = true;
            T.Check(keyOk, "key: the key joins both columns with /");
            bool removedOk = false;
            foreach (RowDiff r in t.Rows) if (r.Kind == DiffKind.Removed && r.Key == "Main/C2") removedOk = true;
            T.Check(removedOk, "key: removed key is Main/C2");
        }

        static void Tables()
        {
            FakeMsi a = Base(), b = Base();
            a.AddTable("Shortcut", "*Shortcut:s72", "Name:l128");
            a.Row("Shortcut", "S1", "Notes");
            b.AddTable("Registry", "*Registry:s72", "Key:s255");
            b.Row("Registry", "R1", "SOFTWARE\\Example");
            b.Row("Registry", "R2", "SOFTWARE\\Sample");
            MsiDiff d = Cmp(a, b);
            T.Equal(DiffKind.Removed, d.Find("Shortcut").Status, "tables: removed table");
            T.Equal(DiffKind.Added, d.Find("Registry").Status, "tables: added table");
            T.Equal(2, d.Find("Registry").Added, "tables: rows of an added table count as added");
            T.Equal(1, d.Find("Shortcut").Removed, "tables: rows of a removed table count as removed");
            T.Equal(1, d.TablesAdded, "tables: total added");
            T.Equal(1, d.TablesRemoved, "tables: total removed");
            T.Equal(0, d.TablesChanged, "tables: none changed");
        }

        static void ColumnTypeChange()
        {
            FakeMsi a = Base(), b = Base();
            b.Data["File"].Columns[3].Type = "i2";
            b.Data["File"].Columns.Add(new MsiColumn { Name = "Extra", Type = "S20" });
            List<object[]> grown = new List<object[]>();
            foreach (object[] r in b.Data["File"].Rows)
            {
                object[] n = new object[r.Length + 1];
                Array.Copy(r, n, r.Length);
                grown.Add(n);
            }
            b.Data["File"].Rows.Clear();
            b.Data["File"].Rows.AddRange(grown);
            MsiDiff d = Cmp(a, b);
            TableDiff t = d.Find("File");
            T.Equal(DiffKind.Changed, t.Status, "columns: table with column changes is changed");
            bool typeChange = false, added = false;
            foreach (string c in t.ColumnChanges)
            {
                if (c.Contains("FileSize") && c.Contains("i4") && c.Contains("i2")) typeChange = true;
                if (c.Contains("Extra") && c.Contains("added")) added = true;
            }
            T.Check(typeChange, "columns: type change is listed");
            T.Check(added, "columns: added column is listed");
            T.Equal(0, t.Changed, "columns: rows are not reported as changed because of a new column");
        }

        static void SummaryChange()
        {
            FakeMsi a = Base(), b = Base();
            b.Info.Comments = "Second build";
            b.Info.Template = "Intel;1033";
            MsiDiff d = Cmp(a, b);
            T.Check(d.HasChanges, "summary: a summary change is a change");
            bool comments = false, template = false;
            foreach (SummaryDiff s in d.Summary)
            {
                if (s.Field == "Comments" && s.Old == "" && s.New == "Second build") comments = true;
                if (s.Field.StartsWith("Platform") && s.Old == "x64;1033" && s.New == "Intel;1033") template = true;
            }
            T.Check(comments, "summary: comments");
            T.Check(template, "summary: platform");
        }

        static void PackageCodeOption()
        {
            FakeMsi a = Base(), b = Base();
            b.Info.RevisionNumber = "{BBBBBBBB-0000-0000-0000-000000000002}";
            T.Check(!Cmp(a, b).HasChanges, "package code: ignored by default");
            MsiCompareOptions o = new MsiCompareOptions();
            o.IgnorePackageCode = false;
            MsiDiff d = MsiCompare.Compare(a, b, o);
            bool found = false;
            foreach (SummaryDiff s in d.Summary) if (s.Field == "Package code") found = true;
            T.Check(found, "package code: shown when asked");
        }

        static void BinaryCells()
        {
            FakeMsi a = Base(), b = Base();
            foreach (FakeMsi m in new FakeMsi[] { a, b })
            {
                m.AddTable("Binary", "*Name:s72", "Data:v0");
                m.Row("Binary", "same.bin", BinaryMarker.Instance);
                m.Row("Binary", "diff.bin", BinaryMarker.Instance);
            }
            a.Hashes["Binary|same.bin"] = "AAAA1111AAAA1111AAAA1111";
            b.Hashes["Binary|same.bin"] = "AAAA1111AAAA1111AAAA1111";
            a.Hashes["Binary|diff.bin"] = "BBBB2222BBBB2222BBBB2222";
            b.Hashes["Binary|diff.bin"] = "CCCC3333CCCC3333CCCC3333";
            MsiDiff d = Cmp(a, b);
            TableDiff t = d.Find("Binary");
            T.Equal(1, t.Changed, "binary: only the cell with another hash is changed");
            T.Equal("diff.bin", t.Rows[0].Key, "binary: the changed row");
            T.Check(t.Rows[0].Cells[0].Old.Contains("bbbb2222") && t.Rows[0].Cells[0].New.Contains("cccc3333"), "binary: cells show the start of the hash");
        }

        static void SystemTables()
        {
            FakeMsi a = Base(), b = Base();
            a.AddTable("_Streams", "*Name:s62", "Data:V0");
            b.AddTable("_Streams", "*Name:s62", "Data:V0");
            b.Row("_Streams", "cab1.cab", BinaryMarker.Instance);
            MsiDiff hidden = Cmp(a, b);
            T.Check(hidden.Find("_Streams") == null && !hidden.HasChanges, "system tables: hidden by default");
            MsiCompareOptions o = new MsiCompareOptions();
            o.HideSystemTables = false;
            MsiDiff shown = MsiCompare.Compare(a, b, o);
            T.Check(shown.Find("_Streams") != null && shown.Find("_Streams").Added == 1, "system tables: shown when asked");
        }

        static MsiDiff SampleDiff(out List<MsiFinding> findings)
        {
            FakeMsi a = Base(), b = Base();
            b.Row("File", "F9", "C1", "<script>alert(1)</script>.dll", 1, 9);
            b.Data["File"].Rows[0][2] = "a & b \"quoted\" <b>.exe";
            b.Info.Comments = "<img src=x onerror=alert(1)>";
            findings = new List<MsiFinding>();
            findings.Add(new MsiFinding("PV999", FindingSeverity.Warning, "Title <script>x</script>", "Explain & \"more\"", "File", "<k>"));
            return Cmp(a, b);
        }

        static void ReportHtml()
        {
            List<MsiFinding> f;
            MsiDiff d = SampleDiff(out f);
            string html = MsiReport.Html(d, f, "old <1>.msi", "new & 2.msi");
            string low = html.ToLowerInvariant();
            T.Check(!low.Contains("<script"), "report: no script tag");
            T.Check(!low.Contains("onerror=alert") || low.Contains("&lt;img src=x onerror=alert"), "report: attribute text is escaped");
            T.Check(!html.Contains("<img"), "report: no raw img tag from a cell");
            T.Check(html.Contains("&lt;script&gt;alert(1)&lt;/script&gt;.dll"), "report: cell text is escaped");
            T.Check(html.Contains("a &amp; b &quot;quoted&quot; &lt;b&gt;.exe"), "report: changed cell is escaped");
            T.Check(html.Contains("old &lt;1&gt;.msi") && html.Contains("new &amp; 2.msi"), "report: titles are escaped");
            T.Check(html.Contains("Title &lt;script&gt;x&lt;/script&gt;") && html.Contains("&lt;k&gt;"), "report: findings are escaped");
            T.Check(html.StartsWith("<!DOCTYPE html>") && html.Contains("<style>") && !low.Contains("<link") && !low.Contains("src=\"http"), "report: self-contained");
            string checksOnly = MsiReport.Html(null, f, "one.msi", null);
            T.Check(checksOnly.Contains("MSI checks") && !checksOnly.ToLowerInvariant().Contains("<script"), "report: checks only");
        }

        static void ReportCsv()
        {
            List<MsiFinding> f;
            MsiDiff d = SampleDiff(out f);
            string csv = MsiReport.CsvDiff(d);
            string[] lines = csv.Split(new string[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            T.Equal("Table,Key,Change,Column,Old,New", lines[0], "csv: diff header");
            T.Check(csv.Contains("File,F1,Changed,FileName,notes.exe,"), "csv: changed cell row");
            T.Check(csv.Contains("File,F9,Added,"), "csv: added row");
            T.Check(csv.Contains("(summary)"), "csv: summary row");
            string fc = MsiReport.CsvFindings(f);
            T.Check(fc.StartsWith("Id,Severity,Title,Table,Key,Explanation\r\n"), "csv: findings header");
            T.Check(fc.Contains("PV999,Warning,"), "csv: finding row");
            T.Check(fc.Contains("\"Explain & \"\"more\"\"\""), "csv: quotes are doubled");
            FakeMsi a = Base(), b = Base();
            b.Data["File"].Rows[0][2] = "=cmd|' /C calc'!A0";
            string danger = MsiReport.CsvDiff(Cmp(a, b));
            T.Check(danger.Contains(",'=cmd|") && !danger.Contains(",=cmd"), "csv: a cell that starts with = gets a quote in front");
        }

        static void RealMsi()
        {
            if (!MsiTools.HaveMsiTools) { T.Skip("compare of two MSI files built with msitools"); return; }
            string dir = MsiTools.TempDir();
            try
            {
                string s1 = Path.Combine(dir, "s1"), s2 = Path.Combine(dir, "s2");
                Directory.CreateDirectory(s1);
                Directory.CreateDirectory(s2);
                File.WriteAllText(Path.Combine(s1, "app.exe"), "MZ one");
                File.WriteAllText(Path.Combine(s2, "app.exe"), "MZ one");
                File.WriteAllText(Path.Combine(s2, "extra.txt"), "extra");
                string m1 = MsiTools.BuildDemoMsi(s1, Path.Combine(dir, "a.msi"), false);
                string m2 = MsiTools.BuildDemoMsi(s2, Path.Combine(dir, "b.msi"), false);
                using (MsitoolsSource a = new MsitoolsSource(m1))
                using (MsitoolsSource b = new MsitoolsSource(m2))
                {
                    MsiDiff d = MsiCompare.Compare(a, b, new MsiCompareOptions());
                    TableDiff file = d.Find("File");
                    T.Check(file != null && file.Added == 1, "real msi: the extra file is a new row");
                    bool code = false;
                    TableDiff prop = d.Find("Property");
                    if (prop != null)
                        foreach (RowDiff r in prop.Rows) if (r.Key == "ProductCode") code = true;
                    T.Check(code, "real msi: each build has its own ProductCode");
                    string html = MsiReport.Html(d, MsiChecks.Run(b), "a.msi", "b.msi");
                    T.Check(!html.ToLowerInvariant().Contains("<script"), "real msi: report has no script");
                }
            }
            finally { MsiTools.Cleanup(dir); }
        }
    }
}
