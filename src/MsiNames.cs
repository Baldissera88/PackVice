using System.Text;

namespace PackVice
{
    // Names for rows that hold a file, such as a row of the Icon or the Binary table.
    public static class MsiNames
    {
        // A key made from a file name: letters, digits, underscores and periods, not starting with a digit or a period,
        // at most 72 characters, as Windows Installer wants for an identifier. "Example App.ico" -> "Example_App.ico".
        public static string FromFile(string path)
        {
            // Both separators, so a Windows path gives the same name wherever this runs.
            string name = path ?? "";
            int cut = name.LastIndexOfAny(new char[] { '\\', '/' });
            if (cut >= 0) name = name.Substring(cut + 1);
            StringBuilder sb = new StringBuilder();
            foreach (char c in name)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '.';
                sb.Append(ok ? c : '_');
            }
            string s = sb.ToString();
            if (s.Length == 0) return "File";
            if (char.IsDigit(s[0]) || s[0] == '.') s = "_" + s;
            if (s.Length > 72) s = s.Substring(0, 72);
            return s;
        }
    }
}
