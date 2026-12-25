namespace PackVice
{
    using System;
    using System.Text;

    // The documentation as one HTML file that needs nothing else: its own style, pictures inside, no scripts. Every text
    // is escaped, and addresses are shown as text, not as links.
    public static class PackageDocHtml
    {
        const string Style =
            "body{font-family:Segoe UI,Arial,sans-serif;color:#1b1b1f;background:#fff;max-width:920px;margin:32px auto;padding:0 24px;font-size:14px;line-height:1.45}\n"
            + "h1{font-size:26px;margin:0 0 4px}h2{font-size:17px;margin:28px 0 8px;border-bottom:2px solid #d9dbe3;padding-bottom:4px}\n"
            + "table{border-collapse:collapse;width:100%;margin:6px 0 12px}th,td{text-align:left;vertical-align:top;padding:5px 10px 5px 0;border-bottom:1px solid #e6e7ee;overflow-wrap:anywhere}\n"
            + "table.fields th{width:210px;font-weight:600}\n"
            + "pre{background:#f4f5f8;border:1px solid #e1e3ea;border-radius:6px;padding:8px 10px;white-space:pre-wrap;overflow-wrap:anywhere;font-family:Consolas,monospace;font-size:13px;margin:4px 0 12px}\n"
            + "h3{font-size:14px;margin:10px 0 0}img{max-width:100%;border:1px solid #d9dbe3}figure{margin:10px 0}figcaption,footer{color:#63656e;font-size:12px}footer{margin-top:28px}\n"
            + "@media print{body{margin:0;max-width:none;font-size:11pt}h2{break-after:avoid;page-break-after:avoid}tr,pre,figure{break-inside:avoid;page-break-inside:avoid}}\n";

        public static string Escape(string s)
        {
            if (s == null) return "";
            StringBuilder b = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (c == '&') b.Append("&amp;");
                else if (c == '<') b.Append("&lt;");
                else if (c == '>') b.Append("&gt;");
                else if (c == '"') b.Append("&quot;");
                else if (c == '\'') b.Append("&#39;");
                else if (c < ' ' && c != '\n' && c != '\r' && c != '\t') b.Append(' ');
                else b.Append(c);
            }
            return b.ToString();
        }

        // Text in a cell keeps its line breaks.
        static string Cell(string s)
        {
            return Escape(s).Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "<br>");
        }

        public static string Write(DocModel m)
        {
            StringBuilder b = new StringBuilder();
            b.Append("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n")
                .Append("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; img-src data:; style-src 'unsafe-inline'\">\n")
                .Append("<title>").Append(Escape(m.Title)).Append("</title>\n<style>\n").Append(Style).Append("</style>\n</head>\n<body>\n")
                .Append("<h1>").Append(Escape(m.Title)).Append("</h1>\n");
            foreach (DocSection s in m.Sections)
            {
                b.Append("<h2>").Append(Escape(s.Title)).Append("</h2>\n");
                foreach (DocBlock k in s.Blocks) Block(b, k);
            }
            b.Append("<footer>").Append(Escape(m.Footer)).Append("</footer>\n</body>\n</html>\n");
            return b.ToString();
        }

        static void Block(StringBuilder b, DocBlock k)
        {
            if (k.Fields != null)
            {
                if (k.Fields.Count == 0) return;
                b.Append("<table class=\"fields\">\n");
                foreach (string[] f in k.Fields) b.Append("<tr><th>").Append(Cell(f[0])).Append("</th><td>").Append(Cell(f[1])).Append("</td></tr>\n");
                b.Append("</table>\n");
            }
            else if (k.Header != null)
            {
                b.Append("<table>\n<tr>");
                foreach (string h in k.Header) b.Append("<th>").Append(Cell(h)).Append("</th>");
                b.Append("</tr>\n");
                foreach (string[] row in k.Rows)
                {
                    b.Append("<tr>");
                    foreach (string c in row) b.Append("<td>").Append(Cell(c)).Append("</td>");
                    b.Append("</tr>\n");
                }
                b.Append("</table>\n");
            }
            else if (k.Code != null) b.Append("<h3>").Append(Escape(k.Text)).Append("</h3>\n<pre>").Append(Escape(k.Code)).Append("</pre>\n");
            else if (k.ImageUri != null)
            {
                // Only a picture that PackVice put inside the file.
                if (k.ImageUri.StartsWith("data:image/png;base64,", StringComparison.Ordinal))
                    b.Append("<figure><img src=\"").Append(Escape(k.ImageUri)).Append("\" alt=\"").Append(Escape(k.Text))
                        .Append("\"><figcaption>").Append(Escape(k.Text)).Append("</figcaption></figure>\n");
            }
            else b.Append("<p>").Append(Cell(k.Text)).Append("</p>\n");
        }
    }
}
