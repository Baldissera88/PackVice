namespace PackVice
{
    using System;
    using System.Text;

    // The documentation as Markdown, for a wiki. Text is escaped so that a name cannot add markup or HTML. Pictures are
    // in the HTML file only.
    public static class PackageDocMarkdown
    {
        public static string Escape(string s)
        {
            if (s == null) return "";
            StringBuilder b = new StringBuilder(s.Length);
            foreach (char c in s.Replace("\r\n", "\n").Replace('\r', '\n'))
            {
                if (c == '&') b.Append("&amp;");
                else if (c == '<') b.Append("&lt;");
                else if (c == '>') b.Append("&gt;");
                else if (c == '\n') b.Append(' ');
                else if ("\\`*_[]|#!~".IndexOf(c) >= 0) b.Append('\\').Append(c);
                else if (c < ' ') b.Append(' ');
                else b.Append(c);
            }
            return b.ToString();
        }

        // A fence longer than any run of backticks in the code, so the code cannot end the block.
        static string Fence(string code)
        {
            int longest = 0, run = 0;
            foreach (char c in code)
            {
                run = c == '`' ? run + 1 : 0;
                if (run > longest) longest = run;
            }
            return new string('`', Math.Max(3, longest + 1));
        }

        public static string Write(DocModel m)
        {
            StringBuilder b = new StringBuilder();
            b.Append("# ").Append(Escape(m.Title)).Append('\n');
            foreach (DocSection s in m.Sections)
            {
                b.Append("\n## ").Append(Escape(s.Title)).Append('\n');
                foreach (DocBlock k in s.Blocks)
                {
                    if (k.Fields != null)
                    {
                        if (k.Fields.Count == 0) continue;
                        b.Append('\n');
                        foreach (string[] f in k.Fields) b.Append("- **").Append(Escape(f[0])).Append(":** ").Append(Escape(f[1])).Append('\n');
                    }
                    else if (k.Header != null)
                    {
                        b.Append('\n');
                        Row(b, k.Header);
                        b.Append('|');
                        for (int i = 0; i < k.Header.Length; i++) b.Append(" --- |");
                        b.Append('\n');
                        foreach (string[] row in k.Rows) Row(b, row);
                    }
                    else if (k.Code != null)
                    {
                        string code = k.Code.Replace("\r\n", "\n").Replace('\r', '\n');
                        string fence = Fence(code);
                        b.Append('\n').Append(Escape(k.Text)).Append(":\n\n").Append(fence).Append('\n').Append(code).Append('\n').Append(fence).Append('\n');
                    }
                    else if (k.ImageUri != null) b.Append("\nPicture in the HTML file: ").Append(Escape(k.Text)).Append('\n');
                    else b.Append('\n').Append(Escape(k.Text)).Append('\n');
                }
            }
            b.Append("\n---\n\n").Append(Escape(m.Footer)).Append('\n');
            return b.ToString();
        }

        static void Row(StringBuilder b, string[] cells)
        {
            b.Append('|');
            foreach (string c in cells) b.Append(' ').Append(Escape(c)).Append(" |");
            b.Append('\n');
        }
    }
}
