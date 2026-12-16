namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using System.Threading;

    // A problem with the winget catalog that the page can show as it is.
    public sealed class WingetException : Exception
    {
        // GitHub's limit for this network is used up.
        public bool RateLimited;
        // When the limit is free again (UTC), or DateTime.MinValue when it is not known.
        public DateTime ResetUtc = DateTime.MinValue;

        public WingetException(string message) : base(message) { }
    }

    // Where the Winget page gets packages and manifests. GitHubCatalog is the one in 3.0.0.
    public interface IWingetCatalog
    {
        // Packages that match a search text. Never null. Throws WingetException.
        List<WingetPackage> Search(string term, CancellationToken cancel);
        // One package by id with its versions (newest first), or null when there is none. Throws WingetException.
        WingetPackage Find(string id, CancellationToken cancel);
        // The manifest of one version, or null when there is none. Throws WingetException and FormatException.
        WingetManifest GetManifest(string id, string version, CancellationToken cancel);
    }

    // Reads the winget community repository (microsoft/winget-pkgs) over HTTPS: the folder listing through api.github.com
    // (one call for a package, no account, 60 calls an hour per address) and the manifests from raw.githubusercontent.com.
    public sealed class GitHubCatalog : IWingetCatalog
    {
        public const string TreeUrl = "https://api.github.com/repos/microsoft/winget-pkgs/git/trees/master:";
        public const string RawUrl = "https://raw.githubusercontent.com/microsoft/winget-pkgs/master/";
        public const int MaxResults = 50;
        public const int MaxPublishers = 5;
        const long MaxTreeBytes = 8L * 1024 * 1024;
        const long MaxManifestBytes = 2L * 1024 * 1024;

        readonly IHttp http;
        readonly object sync = new object();
        readonly Dictionary<string, List<TreeItem>> trees = new Dictionary<string, List<TreeItem>>(StringComparer.Ordinal);
        readonly Dictionary<string, string> paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, WingetManifest> manifests = new Dictionary<string, WingetManifest>(StringComparer.OrdinalIgnoreCase);

        public GitHubCatalog(IHttp http)
        {
            if (http == null) throw new ArgumentNullException("http");
            this.http = http;
        }

        sealed class TreeItem
        {
            public string Path;
            public bool IsDir;
        }

        // ---------- ids and paths ----------

        public static bool IsValidId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 128) return false;
            foreach (char c in id)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '_' || c == '+';
                if (!ok) return false;
            }
            foreach (string s in id.Split('.'))
                if (s.Length == 0) return false;
            return true;
        }

        // The folder of a package in the repository: ExampleSoftware.ExampleNotes gives manifests/e/ExampleSoftware/ExampleNotes.
        public static string PackagePath(string id)
        {
            if (!IsValidId(id)) throw new WingetException("This is not a winget package id. Use the form Publisher.Package.");
            return "manifests/" + char.ToLowerInvariant(id[0]).ToString() + "/" + id.Replace('.', '/');
        }

        // The raw file of a package version, like .../ExampleNotes/4.2.0/ExampleSoftware.ExampleNotes.installer.yaml.
        public static string ManifestFileUrl(string packagePath, string version, string fileName)
        {
            return RawUrl + EscapePath(packagePath) + "/" + Uri.EscapeDataString(version) + "/" + Uri.EscapeDataString(fileName);
        }

        public static string TreeApiUrl(string path, bool recursive)
        {
            return TreeUrl + EscapePath(path) + (recursive ? "?recursive=1" : "");
        }

        static string EscapePath(string path)
        {
            string[] parts = path.Split('/');
            for (int i = 0; i < parts.Length; i++) parts[i] = Uri.EscapeDataString(parts[i]);
            return string.Join("/", parts);
        }

        static void CheckVersion(string version)
        {
            bool bad = string.IsNullOrEmpty(version) || version == ".." || version.IndexOf('/') >= 0 || version.IndexOf('\\') >= 0;
            if (bad) throw new WingetException("This is not a version of a package.");
        }

        // ---------- HTTP ----------

        static Dictionary<string, string> ApiHeaders()
        {
            Dictionary<string, string> h = new Dictionary<string, string>();
            h["Accept"] = "application/vnd.github+json";
            return h;
        }

        // The answer, or null for 404. Throws WingetException for everything else that is not 200.
        HttpResult Get(string url, long max, bool api, CancellationToken cancel)
        {
            HttpResult r = http.GetText(url, api ? ApiHeaders() : null, max, cancel);
            if (r == null) throw new WingetException("GitHub did not answer.");
            if (r.Ok) return r;
            if (r.Status == 404) return null;
            if (r.Status == 403 || r.Status == 429)
            {
                string left;
                bool limited = r.Headers.TryGetValue("X-RateLimit-Remaining", out left) && left != null && left.Trim() == "0";
                if (limited || r.Status == 429) throw RateLimit(r);
            }
            if (r.Status <= 0) throw new WingetException("GitHub could not be reached. " + (r.Error ?? ""));
            throw new WingetException("GitHub answered " + r.Status.ToString(CultureInfo.InvariantCulture) + ".");
        }

        static WingetException RateLimit(HttpResult r)
        {
            string reset;
            long epoch;
            if (r.Headers.TryGetValue("X-RateLimit-Reset", out reset) && long.TryParse((reset ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out epoch) && epoch > 0 && epoch < 253402300799L)
            {
                DateTime utc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(epoch);
                WingetException e = new WingetException("GitHub's limit for this network is used up until " + utc.ToLocalTime().ToString("HH:mm", CultureInfo.CurrentCulture) + ".");
                e.RateLimited = true;
                e.ResetUtc = utc;
                return e;
            }
            WingetException x = new WingetException("GitHub's limit for this network is used up. Try again in a few minutes.");
            x.RateLimited = true;
            return x;
        }

        // The entries of a folder in the repository, or null when the folder does not exist.
        List<TreeItem> Tree(string path, bool recursive, CancellationToken cancel)
        {
            string key = (recursive ? "r:" : "n:") + path;
            lock (sync)
            {
                List<TreeItem> hit;
                if (trees.TryGetValue(key, out hit)) return hit;
            }
            HttpResult r = Get(TreeApiUrl(path, recursive), MaxTreeBytes, true, cancel);
            List<TreeItem> list = null;
            if (r != null)
            {
                Dictionary<string, object> d = Json.Parse(r.Text) as Dictionary<string, object>;
                List<object> arr = Json.Get(d, "tree") as List<object>;
                if (arr == null) throw new WingetException("GitHub sent a folder list that PackVice does not understand.");
                list = new List<TreeItem>();
                foreach (object o in arr)
                {
                    Dictionary<string, object> e = o as Dictionary<string, object>;
                    string p = Json.Text(Json.Get(e, "path"));
                    string t = Json.Text(Json.Get(e, "type"));
                    if (string.IsNullOrEmpty(p)) continue;
                    TreeItem item = new TreeItem();
                    item.Path = p;
                    item.IsDir = t == "tree";
                    list.Add(item);
                }
            }
            lock (sync) { trees[key] = list; }
            return list;
        }

        // Folder names inside a folder. Never null.
        List<string> Dirs(string path, CancellationToken cancel)
        {
            List<string> names = new List<string>();
            List<TreeItem> items = Tree(path, false, cancel);
            if (items == null) return names;
            foreach (TreeItem t in items)
                if (t.IsDir && t.Path.IndexOf('/') < 0) names.Add(t.Path);
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        // The folder of a package with the capitals the repository uses, found by walking the folders. Null when there is none.
        string Canonical(string id, CancellationToken cancel)
        {
            string cached;
            lock (sync) { if (paths.TryGetValue(id, out cached)) return cached; }
            string dir = "manifests/" + char.ToLowerInvariant(id[0]).ToString();
            foreach (string seg in id.Split('.'))
            {
                string found = null;
                foreach (string name in Dirs(dir, cancel))
                {
                    if (string.Equals(name, seg, StringComparison.OrdinalIgnoreCase)) { found = name; break; }
                }
                if (found == null) return null;
                dir += "/" + found;
            }
            lock (sync) { paths[id] = dir; }
            return dir;
        }

        static string IdOfPath(string packagePath)
        {
            string[] parts = packagePath.Split('/');
            return string.Join(".", parts, 2, parts.Length - 2);
        }

        // ---------- IWingetCatalog ----------

        public WingetPackage Find(string id, CancellationToken cancel)
        {
            id = (id ?? "").Trim();
            string path = PackagePath(id);
            string known;
            lock (sync) { if (paths.TryGetValue(id, out known)) path = known; }
            List<TreeItem> items = Tree(path, true, cancel);
            if (items == null)
            {
                path = Canonical(id, cancel);
                if (path == null) return null;
                items = Tree(path, true, cancel);
                if (items == null) return null;
            }
            lock (sync) { paths[id] = path; }
            string canon = IdOfPath(path);
            string installerName = (canon + ".installer.yaml").ToLowerInvariant();
            string singleName = (canon + ".yaml").ToLowerInvariant();

            WingetPackage p = new WingetPackage();
            p.Id = canon;
            string[] segs = canon.Split('.');
            p.Publisher = segs[0];
            p.Name = segs[segs.Length - 1];
            foreach (TreeItem t in items)
            {
                if (t.IsDir) continue;
                int slash = t.Path.IndexOf('/');
                if (slash <= 0 || t.Path.IndexOf('/', slash + 1) >= 0) continue;
                string file = t.Path.Substring(slash + 1).ToLowerInvariant();
                if (file != installerName && file != singleName) continue;
                string ver = t.Path.Substring(0, slash);
                if (!p.Versions.Contains(ver)) p.Versions.Add(ver);
            }
            WingetVersion.SortNewestFirst(p.Versions);
            if (p.Versions.Count > 0)
            {
                p.LatestVersion = p.Versions[0];
                try
                {
                    WingetManifest m = GetManifest(canon, p.LatestVersion, cancel);
                    if (m != null)
                    {
                        if (!string.IsNullOrEmpty(m.Name)) p.Name = m.Name;
                        if (!string.IsNullOrEmpty(m.Publisher)) p.Publisher = m.Publisher;
                        p.Moniker = m.Moniker;
                        p.Tags = m.Tags;
                    }
                }
                catch (FormatException) { }
                catch (WingetException ex) { if (ex.RateLimited) throw; }
            }
            return p;
        }

        public WingetManifest GetManifest(string id, string version, CancellationToken cancel)
        {
            id = (id ?? "").Trim();
            PackagePath(id);
            CheckVersion(version);
            string cacheKey = id + "|" + version;
            lock (sync)
            {
                WingetManifest hit;
                if (manifests.TryGetValue(cacheKey, out hit)) return hit;
            }
            string path;
            lock (sync) { if (!paths.TryGetValue(id, out path)) path = null; }
            bool resolved = path != null;
            if (path == null) path = PackagePath(id);
            WingetManifest m = Fetch(path, resolved ? IdOfPath(path) : id, version, cancel);
            if (m == null && !resolved)
            {
                string canon = Canonical(id, cancel);
                if (canon != null && canon != path) m = Fetch(canon, IdOfPath(canon), version, cancel);
            }
            if (m != null) lock (sync) { manifests[cacheKey] = m; }
            return m;
        }

        WingetManifest Fetch(string path, string id, string version, CancellationToken cancel)
        {
            HttpResult main = Get(ManifestFileUrl(path, version, id + ".yaml"), MaxManifestBytes, false, cancel);
            if (main == null) return null;
            Dictionary<string, object> top = WingetYaml.ParseMap(main.Text);
            if (WingetYaml.Get(top, "Installers") != null) return WingetManifest.Parse(main.Text);

            HttpResult inst = Get(ManifestFileUrl(path, version, id + ".installer.yaml"), MaxManifestBytes, false, cancel);
            if (inst == null) throw new FormatException("The installer file of this version is not in the repository.");
            string locale = WingetYaml.Str(top, "DefaultLocale");
            if (string.IsNullOrEmpty(locale)) locale = "en-US";
            HttpResult loc = Get(ManifestFileUrl(path, version, id + ".locale." + locale + ".yaml"), MaxManifestBytes, false, cancel);
            return WingetManifest.Merge(main.Text, inst.Text, loc == null ? null : loc.Text);
        }

        public List<WingetPackage> Search(string term, CancellationToken cancel)
        {
            List<WingetPackage> result = new List<WingetPackage>();
            string t = (term ?? "").Trim().ToLowerInvariant().Replace(" ", "");
            if (t.Length < 2) return result;
            foreach (char c in t)
            {
                bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '.' || c == '-' || c == '_' || c == '+';
                if (!ok) return result;
            }
            int dot = t.IndexOf('.');
            string pubTerm = dot < 0 ? t : t.Substring(0, dot);
            string pkgTerm = dot < 0 ? "" : t.Substring(dot + 1);
            if (pubTerm.Length == 0) return result;

            string letterDir = "manifests/" + pubTerm[0].ToString();
            List<string> publishers = new List<string>();
            foreach (string pub in Dirs(letterDir, cancel))
            {
                string lp = pub.ToLowerInvariant();
                bool hit = dot < 0 ? lp.Contains(pubTerm) : lp.StartsWith(pubTerm, StringComparison.Ordinal);
                if (hit) publishers.Add(pub);
            }
            publishers.Sort(delegate (string a, string b)
            {
                int ra = Rank(a, pubTerm), rb = Rank(b, pubTerm);
                return ra != rb ? ra.CompareTo(rb) : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });

            int used = 0;
            foreach (string pub in publishers)
            {
                if (used++ >= MaxPublishers || result.Count >= MaxResults) break;
                foreach (string pkg in Dirs(letterDir + "/" + pub, cancel))
                {
                    if (pkgTerm.Length > 0 && pkg.ToLowerInvariant().IndexOf(pkgTerm, StringComparison.Ordinal) < 0) continue;
                    WingetPackage p = new WingetPackage();
                    p.Id = pub + "." + pkg;
                    p.Publisher = pub;
                    p.Name = pkg;
                    result.Add(p);
                    if (result.Count >= MaxResults) break;
                }
            }
            return result;
        }

        static int Rank(string name, string term)
        {
            string l = name.ToLowerInvariant();
            if (l == term) return 0;
            if (l.StartsWith(term, StringComparison.Ordinal)) return 1;
            return 2;
        }
    }
}
