using System;
using System.Collections.Generic;
using System.Text;

namespace PackVice
{
    // One self-contained HTML file (inline CSS, no script, every value escaped) and CSV text of a compare and its checks.
    public static class MsiReport
    {
        public const int MaxRowsPerTable = 2000;

        public static string Esc(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length + 16);
            foreach (char ch in s)
            {
                switch (ch)
                {
                    case '&': sb.Append("&amp;"); break;
                    case '<': sb.Append("&lt;"); break;
                    case '>': sb.Append("&gt;"); break;
                    case '"': sb.Append("&quot;"); break;
                    case '\'': sb.Append("&#39;"); break;
                    default:
                        if (ch < 32 && ch != '\t' && ch != '\n' && ch != '\r') sb.Append(' ');
                        else sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }

        const string Css =
            "body{font-family:'Segoe UI',Arial,sans-serif;font-size:14px;color:#1b1b1f;background:#f6f5f8;margin:0;padding:24px}" +
            "h1{font-size:22px;margin:0 0 4px}h2{font-size:17px;margin:28px 0 8px}h3{font-size:15px;margin:20px 0 6px}" +
            ".sub{color:#5f5d68;margin:0 0 16px}.box{background:#fff;border:1px solid #dcd9e3;border-radius:6px;padding:12px 16px;margin:8px 0}" +
            "table{border-collapse:collapse;background:#fff;margin:6px 0 12px;width:100%}" +
            "th,td{border:1px solid #dcd9e3;padding:4px 8px;text-align:left;vertical-align:top;font-size:13px}" +
            "th{background:#ece9f2}td.mono,.mono{font-family:Consolas,'Courier New',monospace;word-break:break-all}" +
            ".added{background:#e3f4e6}.removed{background:#fbe5e5}.changed{background:#fff4d6}" +
            ".old{background:#fbe5e5}.new{background:#e3f4e6}" +
            ".Error{color:#a1262b;font-weight:600}.Warning{color:#8a5a00;font-weight:600}.Info{color:#2d5f9a;font-weight:600}" +
            ".note{color:#5f5d68;font-size:12px}";

        public static string Html(MsiDiff d, List<MsiFinding> findings, string titleA, string titleB)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("<!DOCTYPE html>\n<html lang=\"en\"><head><meta charset=\"utf-8\"><title>");
            sb.Append(Esc(d != null ? "MSI comparison" : "MSI checks"));
            sb.Append("</title><style>").Append(Css).Append("</style></head><body>\n");
            if (d != null)
            {
                sb.Append("<h1>MSI comparison</h1>\n");
                sb.Append("<p class=\"sub\">").Append(Esc(titleA)).Append(" &rarr; ").Append(Esc(titleB)).Append("</p>\n");
                sb.Append("<div class=\"box\">").Append(Esc(d.SummaryLine())).Append("</div>\n");
                HtmlSummary(sb, d);
                HtmlTables(sb, d);
            }
            else
            {
                sb.Append("<h1>MSI checks</h1>\n<p class=\"sub\">").Append(Esc(titleA)).Append("</p>\n");
            }
            if (findings != null) HtmlFindings(sb, findings);
            sb.Append("<p class=\"note\">Made with PackVice.</p>\n</body></html>\n");
            return sb.ToString();
        }

        static void HtmlSummary(StringBuilder sb, MsiDiff d)
        {
            if (d.Summary.Count == 0) return;
            sb.Append("<h2>Summary information</h2>\n<table><tr><th>Field</th><th>Old</th><th>New</th></tr>\n");
            foreach (SummaryDiff s in d.Summary)
                sb.Append("<tr><td>").Append(Esc(s.Field)).Append("</td><td class=\"old mono\">").Append(Esc(s.Old))
                  .Append("</td><td class=\"new mono\">").Append(Esc(s.New)).Append("</td></tr>\n");
            sb.Append("</table>\n");
        }

        static void HtmlTables(StringBuilder sb, MsiDiff d)
        {
            bool any = false;
            foreach (TableDiff t in d.Tables) if (t.Status != DiffKind.Same) any = true;
            if (!any) return;
            sb.Append("<h2>Tables</h2>\n<table><tr><th>Table</th><th>Status</th><th>Rows added</th><th>Rows removed</th><th>Rows changed</th></tr>\n");
            foreach (TableDiff t in d.Tables)
            {
                if (t.Status == DiffKind.Same) continue;
                sb.Append("<tr class=\"").Append(RowClass(t.Status)).Append("\"><td>").Append(Esc(t.Name)).Append("</td><td>")
                  .Append(Esc(t.Status.ToString())).Append("</td><td>").Append(t.Added).Append("</td><td>").Append(t.Removed)
                  .Append("</td><td>").Append(t.Changed).Append("</td></tr>\n");
            }
            sb.Append("</table>\n");
            foreach (TableDiff t in d.Tables)
            {
                if (t.Status == DiffKind.Same) continue;
                sb.Append("<h3>").Append(Esc(t.Name)).Append(" (").Append(Esc(t.Status.ToString().ToLowerInvariant())).Append(")</h3>\n");
                if (t.ColumnChanges.Count > 0)
                {
                    sb.Append("<ul>");
                    foreach (string c in t.ColumnChanges) sb.Append("<li>").Append(Esc(c)).Append("</li>");
                    sb.Append("</ul>\n");
                }
                if (t.Rows.Count == 0) continue;
                sb.Append("<table><tr><th>Change</th><th>Key</th><th>Column</th><th>Old</th><th>New</th></tr>\n");
                int shown = 0;
                foreach (RowDiff r in t.Rows)
                {
                    if (shown >= MaxRowsPerTable) break;
                    shown++;
                    if (r.Kind == DiffKind.Changed)
                    {
                        foreach (CellDiff c in r.Cells)
                            sb.Append("<tr class=\"changed\"><td>Changed</td><td class=\"mono\">").Append(Esc(r.Key)).Append("</td><td>").Append(Esc(c.Column))
                              .Append("</td><td class=\"old mono\">").Append(Esc(c.Old)).Append("</td><td class=\"new mono\">").Append(Esc(c.New)).Append("</td></tr>\n");
                    }
                    else
                    {
                        bool added = r.Kind == DiffKind.Added;
                        sb.Append("<tr class=\"").Append(added ? "added" : "removed").Append("\"><td>").Append(added ? "Added" : "Removed")
                          .Append("</td><td class=\"mono\">").Append(Esc(r.Key)).Append("</td><td></td><td class=\"mono\">")
                          .Append(added ? "" : Esc(RowText(t.ColumnsOld, r.Old))).Append("</td><td class=\"mono\">")
                          .Append(added ? Esc(RowText(t.ColumnsNew, r.New)) : "").Append("</td></tr>\n");
                    }
                }
                sb.Append("</table>\n");
                if (t.Rows.Count > shown)
                    sb.Append("<p class=\"note\">").Append(t.Rows.Count - shown).Append(" more rows are not shown. Use the CSV export for all rows.</p>\n");
            }
        }

        static string RowClass(DiffKind k)
        {
            return k == DiffKind.Added ? "added" : k == DiffKind.Removed ? "removed" : "changed";
        }

        static void HtmlFindings(StringBuilder sb, List<MsiFinding> findings)
        {
            sb.Append("<h2>Checks</h2>\n");
            if (findings.Count == 0)
            {
                sb.Append("<div class=\"box\">No findings.</div>\n");
                return;
            }
            sb.Append("<table><tr><th>Id</th><th>Severity</th><th>Finding</th><th>Where</th><th>Explanation</th></tr>\n");
            foreach (MsiFinding f in findings)
            {
                string where = f.Table.Length == 0 ? "" : f.Key.Length == 0 ? f.Table : f.Table + " / " + f.Key;
                sb.Append("<tr><td>").Append(Esc(f.Id)).Append("</td><td class=\"").Append(f.Severity.ToString()).Append("\">").Append(f.Severity.ToString())
                  .Append("</td><td>").Append(Esc(f.Title)).Append("</td><td class=\"mono\">").Append(Esc(where)).Append("</td><td>")
                  .Append(Esc(f.Explanation)).Append("</td></tr>\n");
            }
            sb.Append("</table>\n");
        }

        // "Column=value; Column=value" for a whole row.
        public static string RowText(List<MsiColumn> cols, object[] row)
        {
            if (row == null) return "";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < row.Length; i++)
            {
                if (i > 0) sb.Append("; ");
                sb.Append(cols != null && i < cols.Count ? cols[i].Name : "Column" + (i + 1)).Append('=').Append(MsiCompare.CellText(row[i]));
            }
            return sb.ToString();
        }

        static void Line(StringBuilder sb, params string[] cells)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(SafeIo.CsvCell(cells[i], ","));
            }
            sb.Append("\r\n");
        }

        // Table, Key, Change, Column, Old, New
        public static string CsvDiff(MsiDiff d)
        {
            StringBuilder sb = new StringBuilder();
            Line(sb, "Table", "Key", "Change", "Column", "Old", "New");
            if (d == null) return sb.ToString();
            foreach (SummaryDiff s in d.Summary) Line(sb, "(summary)", s.Field, "Changed", s.Field, s.Old, s.New);
            foreach (TableDiff t in d.Tables)
            {
                if (t.Status == DiffKind.Same) continue;
                if (t.Status == DiffKind.Added) Line(sb, t.Name, "", "Table added", "", "", "");
                else if (t.Status == DiffKind.Removed) Line(sb, t.Name, "", "Table removed", "", "", "");
                foreach (string c in t.ColumnChanges) Line(sb, t.Name, "", "Column", c, "", "");
                foreach (RowDiff r in t.Rows)
                {
                    if (r.Kind == DiffKind.Changed)
                        foreach (CellDiff c in r.Cells) Line(sb, t.Name, r.Key, "Changed", c.Column, c.Old, c.New);
                    else if (r.Kind == DiffKind.Added) Line(sb, t.Name, r.Key, "Added", "", "", RowText(t.ColumnsNew, r.New));
                    else Line(sb, t.Name, r.Key, "Removed", "", RowText(t.ColumnsOld, r.Old), "");
                }
            }
            return sb.ToString();
        }

        // Id, Severity, Title, Table, Key, Explanation
        public static string CsvFindings(List<MsiFinding> findings)
        {
            StringBuilder sb = new StringBuilder();
            Line(sb, "Id", "Severity", "Title", "Table", "Key", "Explanation");
            if (findings == null) return sb.ToString();
            foreach (MsiFinding f in findings) Line(sb, f.Id, f.Severity.ToString(), f.Title, f.Table, f.Key, f.Explanation);
            return sb.ToString();
        }

        // Both parts in one text, with an empty line between them.
        public static string Csv(MsiDiff d, List<MsiFinding> findings)
        {
            if (d == null) return CsvFindings(findings);
            if (findings == null) return CsvDiff(d);
            return CsvDiff(d) + "\r\n" + CsvFindings(findings);
        }
    }
}
