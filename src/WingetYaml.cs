namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    // Reads the YAML subset that winget manifests use: block mappings, block sequences (of scalars and of mappings), plain,
    // single-quoted and double-quoted scalars, # comments, | and > blocks, and flow sequences of scalars like [x64, arm64].
    // The result is Dictionary<string, object> (keys compare without case), List<object> or string, like Json.
    // Every scalar is a string, so a version like 1.10 stays as it is. Anything else throws FormatException with the line number.
    public static class WingetYaml
    {
        public static object Parse(string text)
        {
            if (text == null) throw new FormatException("There is no text to read.");
            return new Reader(text).Document();
        }

        // A document that must be a mapping.
        public static Dictionary<string, object> ParseMap(string text)
        {
            object o = Parse(text);
            Dictionary<string, object> d = o as Dictionary<string, object>;
            if (d == null) throw new FormatException("The manifest is not a list of keys and values.");
            return d;
        }

        public static Dictionary<string, object> Map(object o)
        {
            return o as Dictionary<string, object>;
        }

        public static List<object> List(object o)
        {
            return o as List<object>;
        }

        // The value under a key (string, mapping or list), or null.
        public static object Get(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) ? v : null;
        }

        // The scalar under a key, or null.
        public static string Str(Dictionary<string, object> d, string key)
        {
            if (d == null) return null;
            object v;
            if (!d.TryGetValue(key, out v)) return null;
            string s = v as string;
            return s == null ? null : s;
        }

        // The scalars of a sequence under a key (a lone scalar counts as one item). Never null.
        public static List<string> Strings(Dictionary<string, object> d, string key)
        {
            List<string> r = new List<string>();
            if (d == null) return r;
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return r;
            string s = v as string;
            if (s != null) { r.Add(s); return r; }
            List<object> l = v as List<object>;
            if (l != null)
            {
                foreach (object o in l)
                {
                    string e = o as string;
                    if (e != null) r.Add(e);
                }
            }
            return r;
        }

        sealed class Reader
        {
            string[] lines;
            int i;

            public Reader(string text)
            {
                if (text.Length > 0 && text[0] == '﻿') text = text.Substring(1);
                lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            }

            Exception Fail(int index, string message)
            {
                return new FormatException("Line " + (index + 1).ToString(CultureInfo.InvariantCulture) + ": " + message);
            }

            int IndentOf(int index)
            {
                string s = lines[index];
                int n = 0;
                while (n < s.Length && s[n] == ' ') n++;
                if (n < s.Length && s[n] == '\t') throw Fail(index, "A tab cannot be used to indent.");
                return n;
            }

            bool Blank(int index)
            {
                string t = lines[index].Trim();
                return t.Length == 0 || t[0] == '#';
            }

            // Moves i to the next line that holds content. False at the end.
            bool Next()
            {
                while (i < lines.Length && Blank(i)) i++;
                return i < lines.Length;
            }

            public object Document()
            {
                i = 0;
                if (!Next()) return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                string first = lines[i].Trim();
                if (first == "---" || first.StartsWith("--- #", StringComparison.Ordinal)) i++;
                // A line "..." ends the document.
                for (int k = i; k < lines.Length; k++)
                {
                    if (lines[k].TrimEnd() == "...")
                    {
                        string[] cut = new string[k];
                        Array.Copy(lines, cut, k);
                        lines = cut;
                        break;
                    }
                }
                return Run();
            }

            object Run()
            {
                if (!Next()) return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                object v = Node(0);
                if (Next())
                {
                    string t = lines[i].Trim();
                    if (t == "---" || t.StartsWith("--- ", StringComparison.Ordinal)) throw Fail(i, "A file with more than one document is not supported.");
                    throw Fail(i, "This line does not fit the structure above it.");
                }
                return v;
            }

            static bool IsSeq(string t)
            {
                return t == "-" || t.StartsWith("- ", StringComparison.Ordinal);
            }

            // A node whose lines are indented at least minIndent.
            object Node(int minIndent)
            {
                if (!Next()) return null;
                int indent = IndentOf(i);
                if (indent < minIndent) return null;
                string t = lines[i].Substring(indent);
                if (IsSeq(t)) return Seq(indent);
                string key, rest;
                if (SplitKey(t, i, out key, out rest)) return Mapping(indent);
                int at = i;
                i++;
                return Scalar(t, minIndent - 1, at);
            }

            object Seq(int indent)
            {
                List<object> list = new List<object>();
                while (Next())
                {
                    int ind = IndentOf(i);
                    if (ind < indent) break;
                    string t = lines[i].Substring(ind);
                    if (!IsSeq(t))
                    {
                        if (ind > indent) throw Fail(i, "The indentation is not right.");
                        break;
                    }
                    if (ind > indent) throw Fail(i, "The indentation is not right.");
                    int offset = 1;
                    while (offset < t.Length && t[offset] == ' ') offset++;
                    string content = t.Substring(offset);
                    if (content.Trim().Length == 0 || content.TrimStart()[0] == '#')
                    {
                        i++;
                        list.Add(Node(indent + 1));
                    }
                    else
                    {
                        lines[i] = new string(' ', indent + offset) + content;
                        list.Add(Node(indent + 1));
                    }
                }
                return list;
            }

            object Mapping(int indent)
            {
                Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                while (Next())
                {
                    int ind = IndentOf(i);
                    if (ind < indent) break;
                    if (ind > indent) throw Fail(i, "The indentation is not right.");
                    string t = lines[i].Substring(ind);
                    string key, rest;
                    if (!SplitKey(t, i, out key, out rest))
                    {
                        if (IsSeq(t)) break;
                        throw Fail(i, "Expected a key followed by a colon.");
                    }
                    int at = i;
                    i++;
                    object value;
                    string r = rest.Trim();
                    if (r.Length == 0 || r[0] == '#')
                    {
                        value = null;
                        if (Next())
                        {
                            int ni = IndentOf(i);
                            string nt = lines[i].Substring(ni);
                            if (ni > indent) value = Node(indent + 1);
                            else if (ni == indent && IsSeq(nt)) value = Seq(indent);
                        }
                    }
                    else value = Scalar(r, indent, at);
                    d[key] = value;
                }
                return d;
            }

            // Finds "key:" at the start of a line's content. rest is what follows the colon.
            bool SplitKey(string t, int index, out string key, out string rest)
            {
                key = null;
                rest = null;
                if (t.StartsWith("? ", StringComparison.Ordinal)) throw Fail(index, "A key with a question mark is not supported.");
                if (t.Length == 0) return false;
                if (t[0] == '"' || t[0] == '\'')
                {
                    int end = QuoteEnd(t, 0);
                    if (end < 0) return false;
                    int p = end + 1;
                    while (p < t.Length && t[p] == ' ') p++;
                    if (p >= t.Length || t[p] != ':') return false;
                    if (p + 1 < t.Length && t[p + 1] != ' ') return false;
                    key = Unquote(t.Substring(0, end + 1), index);
                    rest = t.Substring(p + 1);
                    return true;
                }
                if (t[0] == '[' || t[0] == '{' || t[0] == '#') return false;
                for (int p = 0; p < t.Length; p++)
                {
                    if (t[p] == '#' && p > 0 && t[p - 1] == ' ') return false;
                    if (t[p] != ':') continue;
                    if (p + 1 < t.Length && t[p + 1] != ' ') continue;
                    if (p == 0) return false;
                    key = t.Substring(0, p).Trim();
                    rest = t.Substring(p + 1);
                    return true;
                }
                return false;
            }

            // The index of the closing quote of the quoted text that starts at start, or -1.
            static int QuoteEnd(string t, int start)
            {
                char q = t[start];
                for (int p = start + 1; p < t.Length; p++)
                {
                    if (q == '"')
                    {
                        if (t[p] == '\\') { p++; continue; }
                        if (t[p] == '"') return p;
                    }
                    else if (t[p] == '\'')
                    {
                        if (p + 1 < t.Length && t[p + 1] == '\'') { p++; continue; }
                        return p;
                    }
                }
                return -1;
            }

            // A scalar, a flow sequence or a block scalar whose first text is text. parentIndent: the indent of the key or dash.
            object Scalar(string text, int parentIndent, int at)
            {
                text = text.Trim();
                char c = text.Length > 0 ? text[0] : ' ';
                if (c == '|' || c == '>') return Block(text, parentIndent, at);
                if (c == '"' || c == '\'') return Quoted(text, at);
                if (c == '[') return Flow(text, at);
                if (c == '{')
                {
                    if (StripComment(text).Trim() == "{}") return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                    throw Fail(at, "A mapping in braces is not supported.");
                }
                if (c == '&' || c == '*' || c == '!') throw Fail(at, "Anchors, aliases and tags are not supported.");
                StringBuilder b = new StringBuilder(StripComment(text).Trim());
                while (i < lines.Length)
                {
                    int k = i;
                    while (k < lines.Length && Blank(k)) k++;
                    if (k >= lines.Length || IndentOf(k) <= parentIndent) break;
                    string more = StripComment(lines[k].Trim()).Trim();
                    b.Append(' ').Append(more);
                    i = k + 1;
                }
                string v = b.ToString();
                if (v == "~" || v == "null") return null;
                return v;
            }

            object Quoted(string text, int at)
            {
                char q = text[0];
                string all = text;
                int end = QuoteEnd(all, 0);
                while (end < 0)
                {
                    if (i >= lines.Length) throw Fail(at, "The quoted text is not closed.");
                    all += " " + lines[i].Trim();
                    i++;
                    end = QuoteEnd(all, 0);
                }
                string after = all.Substring(end + 1).Trim();
                if (after.Length > 0 && after[0] != '#') throw Fail(at, "There is text after the closing quote.");
                string inner = all.Substring(0, end + 1);
                return Unquote(inner, at);
            }

            static string Unquote(string q, int at)
            {
                char kind = q[0];
                string s = q.Substring(1, q.Length - 2);
                if (kind == '\'') return s.Replace("''", "'");
                if (s.IndexOf('\\') < 0) return s;
                StringBuilder b = new StringBuilder();
                for (int p = 0; p < s.Length; p++)
                {
                    char c = s[p];
                    if (c != '\\' || p + 1 >= s.Length) { b.Append(c); continue; }
                    char n = s[++p];
                    switch (n)
                    {
                        case 'n': b.Append('\n'); break;
                        case 't': b.Append('\t'); break;
                        case 'r': b.Append('\r'); break;
                        case '0': b.Append('\0'); break;
                        case 'a': b.Append('\a'); break;
                        case 'b': b.Append('\b'); break;
                        case 'e': b.Append('\u001b'); break;
                        case 'f': b.Append('\f'); break;
                        case 'v': b.Append('\v'); break;
                        case ' ': b.Append(' '); break;
                        case '/': b.Append('/'); break;
                        case '"': b.Append('"'); break;
                        case '\\': b.Append('\\'); break;
                        case 'N': b.Append('\u0085'); break;
                        case '_': b.Append(' '); break;
                        case 'x': b.Append(Hex(s, ref p, 2, at)); break;
                        case 'u': b.Append(Hex(s, ref p, 4, at)); break;
                        default: b.Append('\\').Append(n); break;
                    }
                }
                return b.ToString();
            }

            static string Hex(string s, ref int p, int digits, int at)
            {
                int start = p + 1;
                if (start + digits > s.Length) throw new FormatException("Line " + (at + 1).ToString(CultureInfo.InvariantCulture) + ": A \\u or \\x escape is cut short.");
                int code;
                if (!int.TryParse(s.Substring(start, digits), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code))
                    throw new FormatException("Line " + (at + 1).ToString(CultureInfo.InvariantCulture) + ": A \\u or \\x escape is not hexadecimal.");
                p += digits;
                return ((char)code).ToString();
            }

            object Flow(string text, int at)
            {
                string all = StripComment(text).Trim();
                while (all.IndexOf(']') < 0 || OutsideQuotesBalance(all) != 0)
                {
                    if (i >= lines.Length) throw Fail(at, "The list in brackets is not closed.");
                    all += " " + StripComment(lines[i].Trim()).Trim();
                    i++;
                }
                int close = all.LastIndexOf(']');
                if (all.Substring(close + 1).Trim().Length > 0) throw Fail(at, "There is text after the closing bracket.");
                string inner = all.Substring(1, close - 1);
                List<object> list = new List<object>();
                if (inner.Trim().Length == 0) return list;
                int start = 0;
                char q = ' ';
                for (int p = 0; p <= inner.Length; p++)
                {
                    char c = p < inner.Length ? inner[p] : ',';
                    if (q != ' ')
                    {
                        if (q == '"' && c == '\\') { p++; continue; }
                        if (c == q) q = ' ';
                        continue;
                    }
                    if ((c == '"' || c == '\'') && inner.Substring(start, p - start).Trim().Length == 0) { q = c; continue; }
                    if (c == '[' || c == '{') throw Fail(at, "A list inside a list is not supported.");
                    if (c != ',') continue;
                    string item = inner.Substring(start, p - start).Trim();
                    start = p + 1;
                    if (item.Length == 0) continue;
                    if (item[0] == '"' || item[0] == '\'')
                    {
                        int end = QuoteEnd(item, 0);
                        if (end != item.Length - 1) throw Fail(at, "The quoted text in the list is not right.");
                        list.Add(Unquote(item, at));
                    }
                    else list.Add(item);
                }
                return list;
            }

            // 0 when the brackets of text are closed (quotes respected).
            static int OutsideQuotesBalance(string text)
            {
                int depth = 0;
                char q = ' ';
                for (int p = 0; p < text.Length; p++)
                {
                    char c = text[p];
                    if (q != ' ')
                    {
                        if (q == '"' && c == '\\') { p++; continue; }
                        if (c == q) q = ' ';
                        continue;
                    }
                    if (c == '"' || c == '\'') q = c;
                    else if (c == '[') depth++;
                    else if (c == ']') depth--;
                }
                return depth;
            }

            object Block(string header, int parentIndent, int at)
            {
                string h = StripComment(header).Trim();
                bool folded = h[0] == '>';
                char chomp = 'c';
                int explicitIndent = 0;
                for (int p = 1; p < h.Length; p++)
                {
                    char c = h[p];
                    if (c == '-' || c == '+') chomp = c;
                    else if (c >= '1' && c <= '9') explicitIndent = c - '0';
                    else throw Fail(at, "The block header is not right.");
                }
                List<string> body = new List<string>();
                int blockIndent = explicitIndent > 0 ? parentIndent + explicitIndent : -1;
                while (i < lines.Length)
                {
                    string line = lines[i];
                    if (line.Trim().Length == 0)
                    {
                        body.Add("");
                        i++;
                        continue;
                    }
                    int ind = IndentOf(i);
                    if (ind <= parentIndent) break;
                    if (blockIndent < 0) blockIndent = ind;
                    if (ind < blockIndent) break;
                    body.Add(line.Substring(blockIndent).TrimEnd('\r'));
                    i++;
                }
                // Blank lines before the next key belong to the block only as trailing newlines.
                int trailing = 0;
                while (body.Count > 0 && body[body.Count - 1].Length == 0)
                {
                    body.RemoveAt(body.Count - 1);
                    trailing++;
                }
                StringBuilder b = new StringBuilder();
                if (!folded) b.Append(string.Join("\n", body.ToArray()));
                else
                {
                    int blanks = 0;
                    bool any = false;
                    foreach (string l in body)
                    {
                        if (l.Length == 0) { blanks++; continue; }
                        if (any)
                        {
                            if (blanks == 0) b.Append(' ');
                            else b.Append('\n', blanks);
                        }
                        b.Append(l);
                        any = true;
                        blanks = 0;
                    }
                }
                if (body.Count > 0)
                {
                    if (chomp == 'c') b.Append('\n');
                    else if (chomp == '+') b.Append('\n', 1 + trailing);
                }
                return b.ToString();
            }

            // Removes a # comment that starts a word, outside quotes.
            static string StripComment(string s)
            {
                char q = ' ';
                for (int p = 0; p < s.Length; p++)
                {
                    char c = s[p];
                    if (q != ' ')
                    {
                        if (q == '"' && c == '\\') { p++; continue; }
                        if (c == q) q = ' ';
                        continue;
                    }
                    if ((c == '"' || c == '\'') && (p == 0 || s[p - 1] == ' ' || s[p - 1] == '[' || s[p - 1] == ',')) { q = c; continue; }
                    if (c == '#' && (p == 0 || s[p - 1] == ' ' || s[p - 1] == '\t')) return s.Substring(0, p);
                }
                return s;
            }
        }
    }
}
