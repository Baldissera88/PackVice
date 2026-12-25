namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;

    // What is new or changed between two snapshots.
    public static class CaptureDiff
    {
        const string ServicesKey = @"SYSTEM\CurrentControlSet\Services\";

        public static CaptureData Compare(CaptureSnapshot before, CaptureSnapshot after)
        {
            if (before == null || after == null) throw new ArgumentNullException(before == null ? "before" : "after");
            CaptureData d = new CaptureData();
            d.Is64Bit = after.Is64Bit;
            d.CreatedUtc = DateTime.UtcNow;
            foreach (KeyValuePair<string, string> r in after.Roots) d.Roots[r.Key] = r.Value;
            d.Problems.AddRange(after.Problems);
            Files(d, before, after);
            Registry(d, before, after);
            Services(d, before, after);
            CaptureFilters.Apply(d, null);
            return d;
        }

        static void Files(CaptureData d, CaptureSnapshot before, CaptureSnapshot after)
        {
            List<string> paths = new List<string>(after.Files.Keys);
            paths.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string path in paths)
            {
                SnapshotFile now = after.Files[path], old;
                string change = "added";
                if (before.Files.TryGetValue(path, out old))
                {
                    if (old.Size == now.Size && old.ModifiedTicks == now.ModifiedTicks) continue;
                    change = "changed";
                }
                string token, rel;
                if (!CaptureTokens.Split(after.Roots, path, out token, out rel)) continue;
                bool menu = token == "ProgramMenu" || token == "Desktop" || token == "UserProgramMenu" || token == "UserDesktop";
                if (menu && path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                {
                    CapturedShortcut s = new CapturedShortcut();
                    s.Change = change;
                    s.Path = path;
                    s.Token = token;
                    s.Relative = rel;
                    string file = rel.Substring(rel.LastIndexOf('\\') + 1);
                    s.Name = file.Substring(0, file.Length - 4);
                    d.Shortcuts.Add(s);
                    continue;
                }
                CapturedFile f = new CapturedFile();
                f.Change = change;
                f.Path = path;
                f.Token = token;
                f.Relative = rel;
                f.Size = now.Size;
                // Set to the name of the copy when the copy is made; until then the file counts as kept.
                f.Stored = "";
                d.Files.Add(f);
            }
        }

        static bool Same(object a, object b)
        {
            string[] sa = a as string[], sb = b as string[];
            if (sa != null || sb != null)
            {
                if (sa == null || sb == null || sa.Length != sb.Length) return false;
                for (int i = 0; i < sa.Length; i++) if (sa[i] != sb[i]) return false;
                return true;
            }
            byte[] ba = a as byte[], bb = b as byte[];
            if (ba != null || bb != null)
            {
                if (ba == null || bb == null || ba.Length != bb.Length) return false;
                for (int i = 0; i < ba.Length; i++) if (ba[i] != bb[i]) return false;
                return true;
            }
            return Equals(a, b);
        }

        public static string TypeOf(object v, bool expand)
        {
            if (v is int) return "dword";
            if (v is long) return "qword";
            if (v is string[]) return "multi";
            if (v is byte[]) return "binary";
            return expand ? "expand" : "sz";
        }

        static void Registry(CaptureData d, CaptureSnapshot before, CaptureSnapshot after)
        {
            List<string> ids = new List<string>(after.Keys.Keys);
            ids.Sort(StringComparer.OrdinalIgnoreCase);
            foreach (string id in ids)
            {
                SnapshotKey k = after.Keys[id], old;
                bool had = before.Keys.TryGetValue(id, out old);
                // A new key with nothing in it is made by the package too.
                if (!had && k.Values.Count == 0)
                {
                    if (!k.HasSubKeys && !SharedTwin(after, before, k, null)) d.Registry.Add(Entry(k, null));
                    continue;
                }
                List<string> names = new List<string>(k.Values.Keys);
                names.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (string name in names)
                {
                    object was = null;
                    bool existed = had && old.Values.TryGetValue(name, out was);
                    if (existed && Same(was, k.Values[name]) && old.Expand.Contains(name) == k.Expand.Contains(name)) continue;
                    if (SharedTwin(after, before, k, name)) continue;
                    CapturedRegistry r = Entry(k, name);
                    r.Change = existed ? "changed" : "added";
                    d.Registry.Add(r);
                }
            }
        }

        static CapturedRegistry Entry(SnapshotKey k, string name)
        {
            CapturedRegistry r = new CapturedRegistry();
            r.Root = k.Root;
            r.View32 = k.View32;
            r.Key = k.Path;
            r.Name = name;
            if (name != null)
            {
                r.Value = k.Values[name];
                r.Type = TypeOf(r.Value, k.Expand.Contains(name));
            }
            return r;
        }

        // Some keys are one key for 32-bit and 64-bit programs. Their change in the 32-bit view is the same change.
        static bool SharedTwin(CaptureSnapshot after, CaptureSnapshot before, SnapshotKey k, string name)
        {
            if (!k.View32 || !IsShared(k.Path)) return false;
            SnapshotKey twin, old;
            string id = SnapshotKey.Id(k.Root, false, k.Path);
            if (!after.Keys.TryGetValue(id, out twin)) return false;
            bool had = before.Keys.TryGetValue(id, out old);
            if (name == null) return !had && twin.Values.Count == 0;
            object now;
            if (!twin.Values.TryGetValue(name, out now) || !Same(now, k.Values[name])) return false;
            object was;
            return !had || !old.Values.TryGetValue(name, out was) || !Same(was, now);
        }

        static bool IsShared(string path)
        {
            if (path.StartsWith(@"SOFTWARE\Policies\", StringComparison.OrdinalIgnoreCase)) return true;
            if (path.StartsWith(@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\", StringComparison.OrdinalIgnoreCase)) return true;
            if (!path.StartsWith(@"SOFTWARE\Classes\", StringComparison.OrdinalIgnoreCase)) return false;
            string rest = path.Substring(17);
            int slash = rest.IndexOf('\\');
            string first = slash < 0 ? rest : rest.Substring(0, slash);
            foreach (string redirected in new string[] { "CLSID", "Interface", "TypeLib", "DirectShow", "Media Foundation", "AppID" })
                if (first.Equals(redirected, StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        static void Services(CaptureData d, CaptureSnapshot before, CaptureSnapshot after)
        {
            foreach (SnapshotKey k in after.Keys.Values)
            {
                if (k.Root != "HKLM" || !k.Path.StartsWith(ServicesKey, StringComparison.OrdinalIgnoreCase)) continue;
                string name = k.Path.Substring(ServicesKey.Length);
                if (name.Length == 0 || name.IndexOf('\\') >= 0 || before.Keys.ContainsKey(SnapshotKey.Id(k.Root, k.View32, k.Path))) continue;
                string image = Text(k, "ImagePath");
                if (image == null) continue;
                int type = Number(k, "Type", 16);
                if ((type & 0x30) == 0)
                {
                    d.Problems.Add("The driver " + name + " is not captured: drivers are not supported.");
                    continue;
                }
                CapturedService s = new CapturedService();
                s.Name = name;
                s.DisplayName = Text(k, "DisplayName") ?? name;
                s.Description = Text(k, "Description");
                s.ImagePath = image;
                s.Account = Text(k, "ObjectName");
                s.Start = Number(k, "Start", 3);
                s.Type = type & 0x30;
                s.ErrorControl = Number(k, "ErrorControl", 1);
                object deps;
                if (k.Values.TryGetValue("DependOnService", out deps) && deps is string[]) s.Dependencies = (string[])deps;
                d.Services.Add(s);
            }
            d.Services.Sort(delegate (CapturedService a, CapturedService b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
        }

        static string Text(SnapshotKey k, string name)
        {
            object o;
            string s = k.Values.TryGetValue(name, out o) ? o as string : null;
            return string.IsNullOrEmpty(s) ? null : s;
        }

        static int Number(SnapshotKey k, string name, int fallback)
        {
            object o;
            return k.Values.TryGetValue(name, out o) && o is int ? (int)o : fallback;
        }

        // Copies the added and changed files into <folder>\files under short names, so that long paths do not stop the copy,
        // and marks each file with the name of its copy.
        public static void CopyFiles(CaptureData d, string folder, Action<string> log)
        {
            string files = Path.Combine(folder, "files");
            Directory.CreateDirectory(files);
            d.FilesFolder = files;
            int n = 0;
            foreach (CapturedFile f in d.Files)
            {
                f.Stored = null;
                if (!CaptureFilters.KeepCopy(f)) continue;
                n++;
                string ext = Extension(f.Relative);
                string name = "f" + n.ToString("D6", CultureInfo.InvariantCulture) + ext;
                try
                {
                    File.Copy(f.Path, Path.Combine(files, name), true);
                    f.Stored = name;
                }
                catch (Exception ex)
                {
                    d.Problems.Add("Not copied: " + f.Path + " (" + ex.Message + ")");
                    if (log != null) log("Not copied: " + f.Path);
                }
            }
            CaptureFilters.Apply(d, null);
        }

        static string Extension(string rel)
        {
            int dot = rel.LastIndexOf('.'), slash = rel.LastIndexOf('\\');
            if (dot <= slash || rel.Length - dot > 9) return "";
            for (int i = dot + 1; i < rel.Length; i++) if (!char.IsLetterOrDigit(rel[i])) return "";
            return rel.Substring(dot);
        }
    }
}
