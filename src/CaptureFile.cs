namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.IO.Compression;
    using System.Text;

    // A capture on disk: a folder with capture.json and files\, or the same as one zip file (.pvcap).
    public static class CaptureFile
    {
        public const string DataFile = "capture.json";
        public const string ShortcutsFile = "shortcuts.json";
        public const string Schema = "packvice.capture/1";
        const long MaxJson = 256L * 1024 * 1024;

        public static string ToJson(CaptureData d)
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Str("schema", Schema);
            w.Str("setup", d.SetupFile);
            w.Str("arguments", d.Arguments);
            w.Bool("silent", d.Silent);
            w.Str("createdUtc", d.CreatedUtc.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
            w.Bool("is64Bit", d.Is64Bit);
            w.Begin("roots");
            foreach (KeyValuePair<string, string> r in d.Roots) w.Str(r.Key, r.Value);
            w.End();
            w.BeginArray("files");
            foreach (CapturedFile f in d.Files)
            {
                Begin(w, f);
                w.Str("path", f.Path);
                w.Str("token", f.Token);
                w.Str("relative", f.Relative);
                w.Num("size", f.Size);
                w.Str("stored", f.Stored);
                w.End();
            }
            w.End();
            w.BeginArray("registry");
            foreach (CapturedRegistry r in d.Registry)
            {
                Begin(w, r);
                w.Str("root", r.Root);
                w.Bool("view32", r.View32);
                w.Str("key", r.Key);
                w.Str("name", r.Name);
                w.Str("type", r.Type);
                string[] multi = r.Value as string[];
                byte[] bytes = r.Value as byte[];
                if (multi != null)
                {
                    w.BeginArray("value");
                    foreach (string s in multi) w.Str(null, s);
                    w.End();
                }
                else if (bytes != null) w.Str("value", Convert.ToBase64String(bytes));
                else w.Str("value", r.Value == null ? null : Convert.ToString(r.Value, CultureInfo.InvariantCulture));
                w.End();
            }
            w.End();
            w.BeginArray("shortcuts");
            foreach (CapturedShortcut s in d.Shortcuts)
            {
                Begin(w, s);
                w.Str("path", s.Path);
                w.Str("token", s.Token);
                w.Str("relative", s.Relative);
                w.Str("name", s.Name);
                w.Str("target", s.Target);
                w.Str("arguments", s.Arguments);
                w.Str("workingDirectory", s.WorkingDirectory);
                w.Str("description", s.Description);
                w.Str("iconLocation", s.IconLocation);
                w.End();
            }
            w.End();
            w.BeginArray("services");
            foreach (CapturedService s in d.Services)
            {
                Begin(w, s);
                w.Str("name", s.Name);
                w.Str("displayName", s.DisplayName);
                w.Str("description", s.Description);
                w.Str("imagePath", s.ImagePath);
                w.Str("account", s.Account);
                w.Num("start", (long)s.Start);
                w.Num("type", (long)s.Type);
                w.Num("errorControl", (long)s.ErrorControl);
                w.BeginArray("dependencies");
                foreach (string x in s.Dependencies) w.Str(null, x);
                w.End();
                w.End();
            }
            w.End();
            w.BeginArray("problems");
            foreach (string p in d.Problems) w.Str(null, p);
            w.End();
            w.End();
            return w.ToString();
        }

        static void Begin(JsonWriter w, CaptureItem i)
        {
            w.Begin(null);
            w.Str("change", i.Change);
            w.Str("reason", i.Reason);
            w.Bool("fixed", i.Fixed);
            w.Bool("selected", i.Selected);
        }

        static void Read(Dictionary<string, object> d, CaptureItem i)
        {
            i.Change = Str(d, "change") ?? "added";
            i.Reason = Str(d, "reason");
            i.Fixed = Flag(d, "fixed");
            i.Selected = Flag(d, "selected");
        }

        static string Str(Dictionary<string, object> d, string key) { return Json.Text(Json.Get(d, key)); }
        static bool Flag(Dictionary<string, object> d, string key) { object o = Json.Get(d, key); return o is bool && (bool)o; }
        static int Int(Dictionary<string, object> d, string key, int fallback)
        {
            long? n = Json.Long(Json.Get(d, key));
            return n.HasValue ? (int)n.Value : fallback;
        }

        static List<Dictionary<string, object>> Objects(Dictionary<string, object> d, string key)
        {
            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
            List<object> l = Json.Get(d, key) as List<object>;
            if (l != null)
                foreach (object o in l) { Dictionary<string, object> x = o as Dictionary<string, object>; if (x != null) list.Add(x); }
            return list;
        }

        static string[] Strings(object o)
        {
            List<string> r = new List<string>();
            List<object> l = o as List<object>;
            if (l != null) foreach (object x in l) r.Add(Json.Text(x) ?? "");
            return r.ToArray();
        }

        public static CaptureData FromJson(string json)
        {
            bool complete;
            Dictionary<string, object> d = Json.Parse(json, out complete) as Dictionary<string, object>;
            if (d == null || !complete || Str(d, "schema") != Schema) throw new InvalidDataException("This is not a PackVice capture, or it is from a newer PackVice.");
            CaptureData c = new CaptureData();
            c.SetupFile = Str(d, "setup");
            c.Arguments = Str(d, "arguments");
            c.Silent = Flag(d, "silent");
            DateTime t;
            if (DateTime.TryParse(Str(d, "createdUtc"), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) c.CreatedUtc = t;
            c.Is64Bit = Flag(d, "is64Bit");
            Dictionary<string, object> roots = Json.Get(d, "roots") as Dictionary<string, object>;
            if (roots != null) foreach (KeyValuePair<string, object> r in roots) c.Roots[r.Key] = Json.Text(r.Value);
            foreach (Dictionary<string, object> o in Objects(d, "files"))
            {
                CapturedFile f = new CapturedFile();
                Read(o, f);
                f.Path = Str(o, "path");
                f.Token = Str(o, "token");
                f.Relative = Str(o, "relative");
                f.Size = Json.Long(Json.Get(o, "size")) ?? 0;
                f.Stored = Str(o, "stored");
                if (f.Stored != null && f.Stored.Length == 0) f.Stored = null;
                // The names come from a file that someone else may have made: they stay inside their folders.
                if (!SafeRelative(f.Relative) || (f.Stored != null && !SafeName(f.Stored)) || CaptureTokens.Find(f.Token) == null)
                    throw new InvalidDataException("The capture holds a file name that is not allowed: " + f.Relative);
                c.Files.Add(f);
            }
            foreach (Dictionary<string, object> o in Objects(d, "registry"))
            {
                CapturedRegistry r = new CapturedRegistry();
                Read(o, r);
                r.Root = Str(o, "root") == "HKCU" ? "HKCU" : "HKLM";
                r.View32 = Flag(o, "view32");
                r.Key = Str(o, "key") ?? "";
                r.Name = Str(o, "name");
                r.Type = Str(o, "type") ?? "key";
                string value = Str(o, "value");
                int n;
                long big;
                switch (r.Type)
                {
                    case "dword": r.Value = int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n) ? n : 0; break;
                    case "qword": r.Value = long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out big) ? big : 0L; break;
                    case "multi": r.Value = Strings(Json.Get(o, "value")); break;
                    case "binary": r.Value = Convert.FromBase64String(value ?? ""); break;
                    case "key": r.Value = null; break;
                    default: r.Value = value ?? ""; break;
                }
                c.Registry.Add(r);
            }
            foreach (Dictionary<string, object> o in Objects(d, "shortcuts"))
            {
                CapturedShortcut s = new CapturedShortcut();
                Read(o, s);
                s.Path = Str(o, "path");
                s.Token = Str(o, "token");
                s.Relative = Str(o, "relative");
                s.Name = Str(o, "name");
                s.Target = Str(o, "target");
                s.Arguments = Str(o, "arguments");
                s.WorkingDirectory = Str(o, "workingDirectory");
                s.Description = Str(o, "description");
                s.IconLocation = Str(o, "iconLocation");
                c.Shortcuts.Add(s);
            }
            foreach (Dictionary<string, object> o in Objects(d, "services"))
            {
                CapturedService s = new CapturedService();
                Read(o, s);
                s.Name = Str(o, "name");
                s.DisplayName = Str(o, "displayName");
                s.Description = Str(o, "description");
                s.ImagePath = Str(o, "imagePath");
                s.Account = Str(o, "account");
                s.Start = Int(o, "start", 3);
                s.Type = Int(o, "type", 16);
                s.ErrorControl = Int(o, "errorControl", 1);
                s.Dependencies = Strings(Json.Get(o, "dependencies"));
                c.Services.Add(s);
            }
            c.Problems.AddRange(Strings(Json.Get(d, "problems")));
            return c;
        }

        static bool SafeName(string name)
        {
            return name.Length > 0 && name.IndexOfAny(new char[] { '\\', '/', ':' }) < 0 && name != "." && name != "..";
        }

        static bool SafeRelative(string rel)
        {
            if (string.IsNullOrEmpty(rel) || rel.IndexOf(':') >= 0 || rel[0] == '\\' || rel[0] == '/') return false;
            foreach (string part in rel.Split('\\', '/')) if (part == ".." || part == "." || part.Length == 0) return false;
            return true;
        }

        // Writes capture.json into a folder that already holds files\.
        public static void SaveFolder(CaptureData d, string folder)
        {
            SafeIo.WriteAtomic(Path.Combine(folder, DataFile), ToJson(d), new UTF8Encoding(false));
        }

        // Reads a capture folder, with what WScript.Shell said about the shortcuts (shortcuts.json) filled in.
        public static CaptureData LoadFolder(string folder)
        {
            string file = Path.Combine(folder, DataFile);
            if (!File.Exists(file)) throw new FileNotFoundException("The capture was not found in " + folder + ".");
            CaptureData d = FromJson(Encoding.UTF8.GetString(SafeIo.ReadLimited(file, MaxJson)).TrimStart('\uFEFF'));
            d.FilesFolder = Path.Combine(folder, "files");
            string links = Path.Combine(folder, ShortcutsFile);
            if (File.Exists(links)) MergeShortcuts(d, Encoding.UTF8.GetString(SafeIo.ReadLimited(links, MaxJson)).TrimStart('\uFEFF'));
            return d;
        }

        // [{"path":...,"target":...,"arguments":...}] or one object.
        public static void MergeShortcuts(CaptureData d, string json)
        {
            object o = Json.Parse(json);
            List<object> list = o as List<object>;
            if (list == null) { list = new List<object>(); if (o != null) list.Add(o); }
            foreach (object item in list)
            {
                Dictionary<string, object> x = item as Dictionary<string, object>;
                if (x == null) continue;
                string path = Str(x, "path");
                foreach (CapturedShortcut s in d.Shortcuts)
                {
                    if (!string.Equals(s.Path, path, StringComparison.OrdinalIgnoreCase)) continue;
                    s.Target = Str(x, "target");
                    s.Arguments = Str(x, "arguments");
                    s.WorkingDirectory = Str(x, "workingDirectory");
                    s.Description = Str(x, "description");
                    s.IconLocation = Str(x, "iconLocation");
                }
            }
        }

        // One .pvcap file with the data and the kept copies.
        public static void Save(CaptureData d, string pvcap)
        {
            string tmp = pvcap + ".tmp";
            try
            {
                using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                using (ZipArchive za = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    ZipArchiveEntry e = za.CreateEntry(DataFile, CompressionLevel.Optimal);
                    using (Stream s = e.Open())
                    {
                        byte[] b = new UTF8Encoding(false).GetBytes(ToJson(d));
                        s.Write(b, 0, b.Length);
                    }
                    foreach (CapturedFile f in d.Files)
                    {
                        if (f.Stored == null) continue;
                        using (Stream s = za.CreateEntry("files/" + f.Stored, CompressionLevel.Fastest).Open())
                        using (FileStream from = File.OpenRead(Path.Combine(d.FilesFolder, f.Stored)))
                            from.CopyTo(s);
                    }
                }
                SafeIo.Commit(tmp, pvcap);
            }
            finally
            {
                if (File.Exists(tmp)) File.Delete(tmp);
            }
        }

        // Extracts a .pvcap into a folder and reads it. Only capture.json and the files it names are written.
        public static CaptureData Load(string pvcap, string folder)
        {
            using (ZipArchive za = ZipFile.OpenRead(pvcap))
            {
                ZipArchiveEntry data = za.GetEntry(DataFile);
                if (data == null) throw new InvalidDataException("This is not a PackVice capture.");
                if (data.Length > MaxJson) throw new InvalidDataException("The capture is too large.");
                CaptureData d;
                using (StreamReader r = new StreamReader(data.Open(), Encoding.UTF8)) d = FromJson(r.ReadToEnd());
                string files = Path.Combine(folder, "files");
                Directory.CreateDirectory(files);
                d.FilesFolder = files;
                foreach (CapturedFile f in d.Files)
                {
                    if (f.Stored == null) continue;
                    ZipArchiveEntry e = za.GetEntry("files/" + f.Stored);
                    if (e == null) throw new InvalidDataException("A file is missing in the capture: " + f.Relative);
                    using (Stream from = e.Open())
                    using (FileStream to = File.Create(Path.Combine(files, f.Stored)))
                        from.CopyTo(to);
                }
                return d;
            }
        }
    }
}
