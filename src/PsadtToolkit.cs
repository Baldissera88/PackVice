namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.IO.Compression;
    using System.Security.Cryptography;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    // A PSADT release that has the v4 template.
    public sealed class PsadtRelease
    {
        public string Tag, Version, AssetName, DownloadUrl, PageUrl;
        // Upper-case hex from the digest field of the asset, or null
        public string Sha256;
        public long Size;
        // Set when the release cannot be used. The text is for the user.
        public string Problem;

        public bool Usable { get { return Problem == null && DownloadUrl != null; } }
    }

    public sealed class PsadtToolkitResult
    {
        // The folder that holds Invoke-AppDeployToolkit.ps1
        public string Folder;
        public string Version;
        public string Sha256;
        // The hash was checked against a published hash.
        public bool Verified;
        // No published hash: the page shows Sha256 and the release page and asks before it goes on.
        public bool NeedsConfirm;
        public string Message;
    }

    // Finds, downloads, checks and caches the PSADT v4 template.
    public static class PsadtToolkit
    {
        public const string ReleaseApi = "https://api.github.com/repos/PSAppDeployToolkit/PSAppDeployToolkit/releases/latest";
        public const string ReleasesPage = "https://github.com/PSAppDeployToolkit/PSAppDeployToolkit/releases";
        public const string TemplateAsset = "PSAppDeployToolkit_Template_v4.zip";
        public const string LicenseNote = "PSAppDeployToolkit is a separate project under the LGPL-3.0 license. PackVice downloads it from its GitHub releases when you ask, and does not change it.";
        public const string ScriptName = "Invoke-AppDeployToolkit.ps1";
        const string VerifiedMarker = ".packvice-toolkit";
        const long MaxDownload = 500L * 1024 * 1024;
        const long MaxUnpacked = 1500L * 1024 * 1024;
        const int MaxEntries = 20000;

        // Version -> SHA256 (upper-case hex) of the template zip, for the releases PackVice was tested with.
        public static readonly Dictionary<string, string> KnownHashes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "4.1.8", "50CB8D32973FC7648060A48CAD63912ECB5CACA5A70754F37E83AA06BD380283" }
        };

        // Reads the answer of the releases/latest API. Never throws: a release that cannot be used has Problem set.
        public static PsadtRelease ParseRelease(string json)
        {
            PsadtRelease r = new PsadtRelease();
            Dictionary<string, object> d = null;
            try { d = Json.Parse(json) as Dictionary<string, object>; }
            catch (Exception) { }
            if (d == null)
            {
                r.Problem = "GitHub did not give a release description.";
                return r;
            }
            r.Tag = Json.Text(Json.Get(d, "tag_name"));
            r.PageUrl = Json.Text(Json.Get(d, "html_url")) ?? ReleasesPage;
            if (string.IsNullOrEmpty(r.Tag))
            {
                r.Problem = "GitHub did not give a release description.";
                return r;
            }
            r.Version = r.Tag.Trim().TrimStart('v', 'V');
            Version v;
            if (!Version.TryParse(r.Version.Split('-')[0], out v) || v.Major != 4)
            {
                r.Problem = "The newest PSADT release is " + r.Tag + ". PackVice works with PSADT 4.";
                return r;
            }
            if (Json.Text(Json.Get(d, "prerelease")) == "true" || Json.Text(Json.Get(d, "draft")) == "true")
            {
                r.Problem = "The newest PSADT release is a pre-release. Use script only mode, or download the toolkit yourself.";
                return r;
            }
            List<object> assets = Json.Get(d, "assets") as List<object>;
            Dictionary<string, object> chosen = null;
            bool only7z = false;
            if (assets != null)
            {
                foreach (object o in assets)
                {
                    Dictionary<string, object> a = o as Dictionary<string, object>;
                    string name = a == null ? null : Json.Text(Json.Get(a, "name"));
                    if (name == null) continue;
                    if (name.Equals(TemplateAsset, StringComparison.OrdinalIgnoreCase)) { chosen = a; break; }
                }
                if (chosen == null)
                {
                    foreach (object o in assets)
                    {
                        Dictionary<string, object> a = o as Dictionary<string, object>;
                        string name = a == null ? null : Json.Text(Json.Get(a, "name"));
                        if (name == null || name.IndexOf("Template_v4", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (name.IndexOf("ZeroConfig", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                        if (name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) { chosen = a; break; }
                        if (name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase)) only7z = true;
                    }
                }
            }
            if (chosen == null)
            {
                r.Problem = only7z
                    ? "This PSADT release only has the template as a .7z file, which PackVice cannot unpack. Use script only mode, or download the toolkit yourself."
                    : "This PSADT release has no v4 template zip (" + TemplateAsset + "). Use script only mode, or download the toolkit yourself.";
                return r;
            }
            r.AssetName = Json.Text(Json.Get(chosen, "name"));
            r.DownloadUrl = Json.Text(Json.Get(chosen, "browser_download_url"));
            long? size = Json.Long(Json.Get(chosen, "size"));
            r.Size = size.HasValue ? size.Value : 0;
            r.Sha256 = ParseDigest(Json.Text(Json.Get(chosen, "digest")));
            if (string.IsNullOrEmpty(r.DownloadUrl) || !r.DownloadUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                r.DownloadUrl = null;
                r.Problem = "The release gives no safe download address.";
            }
            return r;
        }

        // "sha256:abc..." gives "ABC...". Anything else gives null.
        public static string ParseDigest(string digest)
        {
            if (string.IsNullOrEmpty(digest)) return null;
            string d = digest.Trim();
            if (!d.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) return null;
            d = d.Substring(7).Trim();
            if (!Regex.IsMatch(d, "^[0-9A-Fa-f]{64}$")) return null;
            return d.ToUpperInvariant();
        }

        public static PsadtRelease Latest(IHttp http, CancellationToken cancel)
        {
            if (http == null) throw new InvalidOperationException("Downloads are not available in this build.");
            Dictionary<string, string> h = new Dictionary<string, string>();
            h["Accept"] = "application/vnd.github+json";
            HttpResult res = http.GetText(ReleaseApi, h, 2L * 1024 * 1024, cancel);
            if (res == null || !res.Ok)
            {
                string why = res == null ? "no answer" : (res.Status == 403 || res.Status == 429 ? "GitHub is limiting requests, try again later" : (res.Error ?? ("status " + res.Status.ToString(CultureInfo.InvariantCulture))));
                throw new InvalidOperationException("The PSADT release could not be looked up (" + why + ").");
            }
            return ParseRelease(res.Text);
        }

        public static string DefaultCacheRoot()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"PackVice\PSADT");
        }

        // The cached template of a version, or null.
        public static string Cached(string cacheRoot, string version)
        {
            string dest = Path.Combine(cacheRoot, SafeName(version));
            if (!Directory.Exists(dest) || !File.Exists(Path.Combine(dest, VerifiedMarker))) return null;
            return FindTemplateRoot(dest);
        }

        // The newest template in the cache and its version, or null. Used when GitHub cannot be reached.
        public static string NewestCached(string cacheRoot, out string version)
        {
            version = null;
            if (string.IsNullOrEmpty(cacheRoot) || !Directory.Exists(cacheRoot)) return null;
            Version best = null;
            string bestFolder = null;
            foreach (string dir in Directory.GetDirectories(cacheRoot))
            {
                string name = Path.GetFileName(dir);
                Version v;
                if (!Version.TryParse(name.Split('-')[0], out v)) continue;
                string root = Cached(cacheRoot, name);
                if (root == null) continue;
                if (best == null || v > best) { best = v; bestFolder = root; version = name; }
            }
            return bestFolder;
        }

        static string SafeName(string v)
        {
            StringBuilder sb = new StringBuilder();
            foreach (char c in v ?? "") sb.Append(char.IsLetterOrDigit(c) || c == '.' || c == '-' ? c : '_');
            return sb.Length == 0 ? "unknown" : sb.ToString();
        }

        // Downloads the template (or uses the cache), checks its hash and unpacks it.
        // Without a published hash it stops with NeedsConfirm until the caller passes acceptUnverified.
        public static PsadtToolkitResult Prepare(IHttp http, PsadtRelease rel, string cacheRoot, bool acceptUnverified, IJob job)
        {
            if (rel == null || !rel.Usable) throw new InvalidOperationException(rel != null && rel.Problem != null ? rel.Problem : "There is no PSADT release to download.");
            if (string.IsNullOrEmpty(cacheRoot)) cacheRoot = DefaultCacheRoot();
            PsadtToolkitResult result = new PsadtToolkitResult();
            result.Version = rel.Version;
            string cached = Cached(cacheRoot, rel.Version);
            if (cached != null)
            {
                result.Folder = cached;
                string note = File.ReadAllText(Path.Combine(Path.Combine(cacheRoot, SafeName(rel.Version)), VerifiedMarker));
                result.Verified = note.StartsWith("verified", StringComparison.Ordinal);
                result.Message = "PSADT " + rel.Version + " is already downloaded.";
                return result;
            }
            if (http == null) throw new InvalidOperationException("Downloads are not available in this build.");

            string known;
            KnownHashes.TryGetValue(rel.Version, out known);
            if (known != null) known = known.ToUpperInvariant();
            if (rel.Sha256 != null && known != null && rel.Sha256 != known)
                throw new InvalidDataException("The hash that GitHub gives for this release does not match the hash PackVice was tested with. The download was refused.");
            string expected = rel.Sha256 ?? known;

            string dest = Path.Combine(cacheRoot, SafeName(rel.Version));
            string pending = dest + ".download";
            Directory.CreateDirectory(pending);
            string zip = Path.Combine(pending, "template.zip");
            string actual = null;
            if (expected == null && acceptUnverified && File.Exists(zip))
            {
                actual = HashFile(zip);
            }
            else
            {
                if (File.Exists(zip)) File.Delete(zip);
                CancellationToken cancel = job == null ? CancellationToken.None : job.Cancel;
                Action<long, long> progress = delegate (long done, long total)
                {
                    if (job != null) job.Progress(total > 0 ? (int)(done * 100 / total) : -1, "Downloading PSADT " + rel.Version);
                };
                HttpResult res = http.Download(rel.DownloadUrl, zip, expected, MaxDownload, progress, cancel);
                if (res == null) throw new InvalidOperationException("The download of PSADT failed.");
                if (res.Status == -2)
                {
                    TryDelete(zip);
                    throw new InvalidDataException("The download does not match its SHA256 hash. The file was deleted.");
                }
                if (!res.Ok)
                {
                    TryDelete(zip);
                    throw new InvalidOperationException("The download of PSADT failed" + (string.IsNullOrEmpty(res.Error) ? " (status " + res.Status.ToString(CultureInfo.InvariantCulture) + ")." : ": " + res.Error));
                }
                actual = res.Sha256 != null ? res.Sha256.ToUpperInvariant() : HashFile(zip);
                if (expected != null && actual != expected)
                {
                    TryDelete(zip);
                    throw new InvalidDataException("The download does not match its SHA256 hash. The file was deleted.");
                }
            }
            result.Sha256 = actual;
            result.Verified = expected != null;
            if (!result.Verified && !acceptUnverified)
            {
                result.NeedsConfirm = true;
                result.Message = "PackVice could not check this download against a published hash. SHA256: " + actual + ". Release page: " + rel.PageUrl + ". Use it only if you trust it.";
                return result;
            }

            string work = dest + ".unpack";
            if (Directory.Exists(work)) Directory.Delete(work, true);
            Directory.CreateDirectory(work);
            try
            {
                ExtractZip(zip, work);
                if (FindTemplateRoot(work) == null) throw new InvalidDataException("The download does not hold " + ScriptName + ".");
                if (Directory.Exists(dest)) Directory.Delete(dest, true);
                Directory.Move(work, dest);
            }
            catch (Exception)
            {
                try { if (Directory.Exists(work)) Directory.Delete(work, true); } catch (Exception) { }
                throw;
            }
            File.WriteAllText(Path.Combine(dest, VerifiedMarker), (result.Verified ? "verified " : "unverified ") + actual);
            try { Directory.Delete(pending, true); } catch (Exception) { }
            result.Folder = FindTemplateRoot(dest);
            result.Message = "PSADT " + rel.Version + " is ready.";
            return result;
        }

        static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { }
        }

        public static string HashFile(string path)
        {
            using (FileStream fs = File.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
            }
        }

        // The folder that has Invoke-AppDeployToolkit.ps1: the folder itself, or its only sub folder that has it.
        public static string FindTemplateRoot(string folder)
        {
            if (folder == null || !Directory.Exists(folder)) return null;
            if (File.Exists(Path.Combine(folder, ScriptName))) return folder;
            foreach (string sub in Directory.GetDirectories(folder))
                if (File.Exists(Path.Combine(sub, ScriptName))) return sub;
            return null;
        }

        // Unpacks a zip. Every entry is checked first: a name that leaves the target folder refuses the whole archive.
        public static void ExtractZip(string zipFile, string targetFolder)
        {
            string root = Path.GetFullPath(targetFolder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            using (ZipArchive za = ZipFile.OpenRead(zipFile))
            {
                if (za.Entries.Count > MaxEntries) throw new InvalidDataException("The archive has too many files.");
                long total = 0;
                List<KeyValuePair<ZipArchiveEntry, string>> plan = new List<KeyValuePair<ZipArchiveEntry, string>>();
                foreach (ZipArchiveEntry e in za.Entries)
                {
                    string name = e.FullName.Replace('\\', '/');
                    if (name.Length == 0) continue;
                    if (name.StartsWith("/", StringComparison.Ordinal) || name.IndexOf(':') >= 0 || name.IndexOf('\0') >= 0)
                        throw new InvalidDataException("The archive holds a path outside the target folder: " + e.FullName);
                    foreach (string part in name.Split('/'))
                        if (part == "..") throw new InvalidDataException("The archive holds a path outside the target folder: " + e.FullName);
                    string full = Path.GetFullPath(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)));
                    if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase) && full + Path.DirectorySeparatorChar != root)
                        throw new InvalidDataException("The archive holds a path outside the target folder: " + e.FullName);
                    total += e.Length;
                    if (total > MaxUnpacked) throw new InvalidDataException("The archive is too large when unpacked.");
                    plan.Add(new KeyValuePair<ZipArchiveEntry, string>(e, full));
                }
                foreach (KeyValuePair<ZipArchiveEntry, string> kv in plan)
                {
                    bool dir = kv.Key.FullName.EndsWith("/", StringComparison.Ordinal) || kv.Key.FullName.EndsWith("\\", StringComparison.Ordinal);
                    if (dir)
                    {
                        Directory.CreateDirectory(kv.Value);
                        continue;
                    }
                    Directory.CreateDirectory(Path.GetDirectoryName(kv.Value));
                    kv.Key.ExtractToFile(kv.Value, true);
                }
            }
        }
    }
}
