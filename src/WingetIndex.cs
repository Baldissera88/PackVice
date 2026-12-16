namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.IO.Compression;
    using System.Text;
    using System.Threading;

    // Searches the winget community index (the V2 index in source2.msix, index.db inside Public/): ids, names, monikers and tags.
    // The index has no versions or manifests, so Find and GetManifest go to the catalog it is given (GitHubCatalog).
    //
    // Layout of the V2 index (winget-cli, src/AppInstallerRepositoryCore/Microsoft/Schema/2_0):
    //   metadata(name, value)            majorVersion = 2, minorVersion
    //   packages(rowid, id, name, moniker, latest_version, arp_min_version, arp_max_version, hash)
    //   tags2(rowid, tag)                tags2_map(tag, package)  WITHOUT ROWID, package = packages.rowid
    // The reader finds every table and column by name.
    public sealed class IndexCatalog : IWingetCatalog
    {
        public const string Url = "https://cdn.winget.microsoft.com/cache/source2.msix";
        public const string EntryName = "Public/index.db";
        public const int MaxResults = 100;
        const long MaxDownload = 400L * 1024 * 1024;
        const long MaxIndex = 1024L * 1024 * 1024;

        sealed class Entry
        {
            public string Id, Name, Moniker, Latest, Hay;
            public List<string> Tags = new List<string>();
        }

        readonly IHttp http;
        readonly IWingetCatalog manifests;
        readonly string folder;
        readonly int maxAgeHours;
        List<Entry> entries = new List<Entry>();

        // Where the index of this PC may be: the Microsoft.Winget.Source package of the App Installer. Tests replace it.
        public Func<List<string>> SystemIndexCandidates = DefaultSystemCandidates;

        public IndexCatalog(IHttp http, IWingetCatalog manifests, string folder, int maxAgeHours)
        {
            this.http = http;
            this.manifests = manifests;
            this.folder = folder;
            this.maxAgeHours = Math.Max(1, maxAgeHours);
        }

        public bool Loaded { get; private set; }
        // "downloaded", "cache", "cache (old)" or "Windows copy".
        public string Source { get; private set; }
        public DateTime IndexUtc { get; private set; }
        public int Count { get { return entries.Count; } }
        // Why the index is not there, as a text for the page. Also set (with Loaded true) when a download failed and an old copy is used.
        public string Problem { get; private set; }
        public string CachedFile { get { return Path.Combine(folder, "index.db"); } }

        public double AgeHours
        {
            get { return Loaded ? Math.Max(0, (DateTime.UtcNow - IndexUtc).TotalHours) : 0; }
        }

        public static string DefaultFolder()
        {
            return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PackVice"), "Winget");
        }

        static List<string> DefaultSystemCandidates()
        {
            List<string> found = new List<string>();
            try
            {
                string pf = Environment.GetEnvironmentVariable("ProgramFiles");
                if (string.IsNullOrEmpty(pf)) return found;
                string apps = Path.Combine(pf, "WindowsApps");
                if (!Directory.Exists(apps)) return found;
                string[] dirs = Directory.GetDirectories(apps, "Microsoft.Winget.Source_*_8wekyb3d8bbwe");
                Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
                for (int i = dirs.Length - 1; i >= 0; i--)
                {
                    string f = Path.Combine(Path.Combine(dirs[i], "Public"), "index.db");
                    if (File.Exists(f)) found.Add(f);
                }
            }
            catch (Exception) { }
            return found;
        }

        // ---------- loading ----------

        // Gets the index ready: a cache that is young enough, else the copy of this PC, else a download. forceDownload skips
        // the young copies. An old copy is used when the download fails. False when nothing could be read (see Problem).
        public bool Load(bool forceDownload, Action<long, long> progress, CancellationToken cancel)
        {
            Problem = null;
            string cached = CachedFile;
            if (!forceDownload)
            {
                if (File.Exists(cached) && AgeOf(cached) <= maxAgeHours && TryOpen(cached, "cache")) return true;
                foreach (string sys in Candidates())
                    if (AgeOf(sys) <= maxAgeHours && TryOpen(sys, "Windows copy")) return true;
            }
            string error = null;
            if (http == null) error = "Downloads are not available in this build.";
            else error = DownloadIndex(progress, cancel);
            if (error == null) return true;
            string formatProblem = Problem;
            if (File.Exists(cached) && TryOpen(cached, "cache (old)")) { Problem = error; return true; }
            foreach (string sys in Candidates())
                if (TryOpen(sys, "Windows copy")) { Problem = error; return true; }
            Problem = formatProblem ?? error;
            return false;
        }

        List<string> Candidates()
        {
            Func<List<string>> f = SystemIndexCandidates;
            try { return f == null ? new List<string>() : f(); }
            catch (Exception) { return new List<string>(); }
        }

        static double AgeOf(string file)
        {
            try { return (DateTime.UtcNow - File.GetLastWriteTimeUtc(file)).TotalHours; }
            catch (Exception) { return double.MaxValue; }
        }

        // Null when the index is downloaded, unpacked and open; else the text of the problem.
        string DownloadIndex(Action<long, long> progress, CancellationToken cancel)
        {
            string tmp = Path.Combine(folder, "source2.msix.part");
            string next = Path.Combine(folder, "index.db.part");
            try
            {
                Directory.CreateDirectory(folder);
                HttpResult r = http.Download(Url, tmp, null, MaxDownload, progress, cancel);
                if (r == null || !r.Ok) return "The winget index could not be downloaded. " + (r == null ? "" : (r.Error ?? "")).Trim();
                using (FileStream fs = new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (ZipArchive zip = new ZipArchive(fs, ZipArchiveMode.Read))
                {
                    ZipArchiveEntry entry = null;
                    foreach (ZipArchiveEntry e in zip.Entries)
                        if (string.Equals(e.FullName.Replace('\\', '/'), EntryName, StringComparison.OrdinalIgnoreCase)) { entry = e; break; }
                    if (entry == null) return "The winget download has no index in it.";
                    using (Stream src = entry.Open())
                    using (FileStream dst = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        byte[] buf = new byte[81920];
                        long total = 0;
                        int n;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            total += n;
                            if (total > MaxIndex) return "The winget index is larger than expected.";
                            dst.Write(buf, 0, n);
                        }
                    }
                }
                List<Entry> check;
                string reason = Read(next, out check);
                if (reason != null) { Problem = reason; return reason; }
                SafeIo.Commit(next, CachedFile);
                File.SetLastWriteTimeUtc(CachedFile, DateTime.UtcNow);
                return TryOpen(CachedFile, "downloaded") ? null : (Problem ?? "The winget index cannot be read.");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { return "The winget index could not be unpacked. " + ex.Message; }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
                try { if (File.Exists(next)) File.Delete(next); } catch (Exception) { }
            }
        }

        bool TryOpen(string file, string source)
        {
            List<Entry> list;
            string reason = Read(file, out list);
            if (reason != null) { Problem = reason; return false; }
            entries = list;
            Loaded = true;
            Source = source;
            try { IndexUtc = File.GetLastWriteTimeUtc(file); } catch (Exception) { IndexUtc = DateTime.UtcNow; }
            Problem = null;
            return true;
        }

        // Null when read; else why not.
        static string Read(string file, out List<Entry> list)
        {
            list = new List<Entry>();
            try
            {
                using (SqliteReader r = new SqliteReader(file))
                {
                    string major = null, minor = null;
                    if (r.HasTable("metadata"))
                    {
                        int ni = r.ColumnIndex("metadata", "name"), vi = r.ColumnIndex("metadata", "value");
                        foreach (object[] row in r.Rows("metadata"))
                        {
                            string n = SqliteReader.Value(row, ni) as string;
                            string v = SqliteReader.Value(row, vi) as string;
                            if (n == "majorVersion") major = v;
                            else if (n == "minorVersion") minor = v;
                        }
                    }
                    if (major != "2" || !r.HasTable("packages"))
                        return "The winget index has a format PackVice does not know (version " + (major ?? "?") + "." + (minor ?? "?") + "). Use Look up by ID.";
                    int rid = r.ColumnIndex("packages", "rowid"), id = r.ColumnIndex("packages", "id"), name = r.ColumnIndex("packages", "name");
                    int mon = r.ColumnIndex("packages", "moniker"), latest = r.ColumnIndex("packages", "latest_version");
                    if (rid < 0 || id < 0 || name < 0) return "The winget index has a format PackVice does not know (the packages table has other columns). Use Look up by ID.";
                    Dictionary<long, Entry> byRow = new Dictionary<long, Entry>();
                    foreach (object[] row in r.Rows("packages"))
                    {
                        Entry e = new Entry();
                        e.Id = SqliteReader.Value(row, id) as string;
                        e.Name = SqliteReader.Value(row, name) as string;
                        e.Moniker = SqliteReader.Value(row, mon) as string;
                        e.Latest = SqliteReader.Value(row, latest) as string;
                        object key = SqliteReader.Value(row, rid);
                        if (string.IsNullOrEmpty(e.Id) || !(key is long)) continue;
                        if (e.Name == null) e.Name = e.Id;
                        byRow[(long)key] = e;
                        list.Add(e);
                    }
                    if (r.HasTable("tags2") && r.HasTable("tags2_map"))
                    {
                        Dictionary<long, string> tags = new Dictionary<long, string>();
                        int tr = r.ColumnIndex("tags2", "rowid"), tt = r.ColumnIndex("tags2", "tag");
                        foreach (object[] row in r.Rows("tags2"))
                        {
                            object k = SqliteReader.Value(row, tr);
                            string t = SqliteReader.Value(row, tt) as string;
                            if (k is long && t != null) tags[(long)k] = t;
                        }
                        int mt = r.ColumnIndex("tags2_map", "tag"), mp = r.ColumnIndex("tags2_map", "package");
                        foreach (object[] row in r.Rows("tags2_map"))
                        {
                            object tk = SqliteReader.Value(row, mt), pk = SqliteReader.Value(row, mp);
                            Entry e;
                            string t;
                            if (tk is long && pk is long && byRow.TryGetValue((long)pk, out e) && tags.TryGetValue((long)tk, out t)) e.Tags.Add(t);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                list = new List<Entry>();
                return "The winget index cannot be read. " + ex.Message;
            }
            foreach (Entry e in list)
            {
                StringBuilder b = new StringBuilder();
                b.Append(e.Id).Append(' ').Append(e.Name).Append(' ').Append(e.Moniker).Append(' ').Append(string.Join(" ", e.Tags.ToArray()));
                e.Hay = b.ToString().ToLowerInvariant();
            }
            return null;
        }

        // ---------- IWingetCatalog ----------

        static WingetPackage ToPackage(Entry e)
        {
            WingetPackage p = new WingetPackage();
            p.Id = e.Id;
            p.Name = e.Name;
            p.Publisher = e.Id.Split('.')[0];
            p.Moniker = e.Moniker;
            p.LatestVersion = e.Latest;
            if (!string.IsNullOrEmpty(e.Latest)) p.Versions.Add(e.Latest);
            p.Tags = new List<string>(e.Tags);
            return p;
        }

        // Every word of the search text must be in the id, name, moniker or a tag. Closest first.
        public List<WingetPackage> Search(string term, CancellationToken cancel)
        {
            List<WingetPackage> result = new List<WingetPackage>();
            string[] words = (term ?? "").Trim().ToLowerInvariant().Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0 || !Loaded) return result;
            string whole = string.Join(" ", words);
            List<KeyValuePair<int, Entry>> hits = new List<KeyValuePair<int, Entry>>();
            foreach (Entry e in entries)
            {
                bool all = true;
                foreach (string w in words)
                    if (e.Hay.IndexOf(w, StringComparison.Ordinal) < 0) { all = false; break; }
                if (!all) continue;
                hits.Add(new KeyValuePair<int, Entry>(Score(e, whole, words[0]), e));
            }
            hits.Sort(delegate (KeyValuePair<int, Entry> a, KeyValuePair<int, Entry> b)
            {
                int c = a.Key.CompareTo(b.Key);
                return c != 0 ? c : string.Compare(a.Value.Name, b.Value.Name, StringComparison.OrdinalIgnoreCase);
            });
            for (int i = 0; i < hits.Count && i < MaxResults; i++) result.Add(ToPackage(hits[i].Value));
            return result;
        }

        static int Score(Entry e, string whole, string first)
        {
            string id = e.Id.ToLowerInvariant(), name = e.Name.ToLowerInvariant(), mon = (e.Moniker ?? "").ToLowerInvariant();
            if (id == whole || name == whole || mon == whole) return 0;
            if (name.StartsWith(whole, StringComparison.Ordinal) || mon.StartsWith(whole, StringComparison.Ordinal)) return 1;
            if (name.Contains(whole)) return 2;
            if (id.Contains(whole)) return 3;
            if (name.Contains(first) || mon.Contains(first)) return 4;
            return 5;
        }

        public WingetPackage Find(string id, CancellationToken cancel)
        {
            id = (id ?? "").Trim();
            Entry hit = null;
            foreach (Entry e in entries)
                if (string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase)) { hit = e; break; }
            if (manifests == null) return hit == null ? null : ToPackage(hit);
            WingetPackage p;
            try { p = manifests.Find(hit == null ? id : hit.Id, cancel); }
            catch (WingetException)
            {
                // The index still tells the latest version, so a package can be shown when GitHub cannot be asked.
                if (hit == null) throw;
                return ToPackage(hit);
            }
            if (p == null && hit != null) return ToPackage(hit);
            if (p != null && hit != null)
            {
                if (string.IsNullOrEmpty(p.Moniker)) p.Moniker = hit.Moniker;
                if (p.Versions.Count == 0 && !string.IsNullOrEmpty(hit.Latest)) { p.Versions.Add(hit.Latest); p.LatestVersion = hit.Latest; }
            }
            return p;
        }

        public WingetManifest GetManifest(string id, string version, CancellationToken cancel)
        {
            if (manifests == null) return null;
            return manifests.GetManifest(id, version, cancel);
        }
    }
}
