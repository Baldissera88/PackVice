namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text.RegularExpressions;
    using System.Threading;

    public sealed class GitHubRelease
    {
        public string Tag, Version, AssetName, Url;
        // The digest GitHub gives for the file, or null: older uploads have none.
        public string Sha256;
    }

    // The newest release of a GitHub repository and the one file of it to download.
    public static class GitHubReleases
    {
        static readonly Regex RxRepo = new Regex(@"^[A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9_.-]+$");

        // "owner/name", also from a github.com address. null when the text is neither.
        public static string Repository(string text)
        {
            string t = (text ?? "").Trim();
            if (t.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
            {
                string[] p = t.Substring(19).Split('/');
                t = p.Length >= 2 ? p[0] + "/" + p[1] : "";
            }
            if (t.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) t = t.Substring(0, t.Length - 4);
            return RxRepo.IsMatch(t) && !t.EndsWith("/.", StringComparison.Ordinal) && !t.EndsWith("/..", StringComparison.Ordinal) ? t : null;
        }

        public static string ApiUrl(string repository)
        {
            return "https://api.github.com/repos/" + repository + "/releases?per_page=30";
        }

        public static GitHubRelease Latest(IHttp http, string repository, string pattern, CancellationToken cancel)
        {
            string repo = Repository(repository);
            if (repo == null) throw new WingetException("The GitHub repository has the form owner/name.");
            if (http == null) throw new WingetException("Downloads are not available in this build.");
            Dictionary<string, string> headers = new Dictionary<string, string>();
            headers["Accept"] = "application/vnd.github+json";
            HttpResult r = http.GetText(ApiUrl(repo), headers, 8L * 1024 * 1024, cancel);
            if (r.Status == 404) throw new WingetException("GitHub has no repository " + repo + " that can be read.");
            if (r.Status == 403 || r.Status == 429) throw new WingetException("GitHub allows no more requests from this address for now. Try again later.");
            if (!r.Ok) throw new WingetException("GitHub could not be asked. " + (r.Error ?? "HTTP " + r.Status.ToString(CultureInfo.InvariantCulture)));
            return Pick(r.Text, pattern);
        }

        // The newest release that is not a draft or a prerelease, and its file that the pattern (with * and ?) names.
        public static GitHubRelease Pick(string json, string pattern)
        {
            List<object> list = Json.Parse(json) as List<object>;
            if (list == null) throw new WingetException("GitHub sent an answer that cannot be read.");
            Dictionary<string, object> best = null;
            string bestVersion = null;
            foreach (object o in list)
            {
                Dictionary<string, object> d = o as Dictionary<string, object>;
                if (d == null || IsTrue(d, "draft") || IsTrue(d, "prerelease")) continue;
                string version = VersionOf(Json.Text(Json.Get(d, "tag_name")));
                if (version == null) continue;
                if (best == null || WingetVersion.Compare(version, bestVersion) > 0) { best = d; bestVersion = version; }
            }
            if (best == null) throw new WingetException("The repository has no release with a version number.");

            GitHubRelease release = new GitHubRelease();
            release.Tag = Json.Text(Json.Get(best, "tag_name"));
            release.Version = bestVersion;
            List<Dictionary<string, object>> assets = new List<Dictionary<string, object>>();
            foreach (object o in (Json.Get(best, "assets") as List<object>) ?? new List<object>())
            {
                Dictionary<string, object> a = o as Dictionary<string, object>;
                if (a != null && !string.IsNullOrEmpty(Json.Text(Json.Get(a, "name")))) assets.Add(a);
            }
            List<Dictionary<string, object>> hits;
            if (string.IsNullOrWhiteSpace(pattern))
            {
                hits = Matching(assets, "*.msi");
                if (hits.Count == 0) hits = Matching(assets, "*.exe");
            }
            else hits = Matching(assets, pattern.Trim());
            if (hits.Count == 0) throw new WingetException("The release " + release.Tag + " has no file that matches " + (string.IsNullOrWhiteSpace(pattern) ? "*.msi or *.exe" : pattern.Trim()) + ".");
            if (hits.Count > 1) throw new WingetException("The release " + release.Tag + " has " + hits.Count.ToString(CultureInfo.InvariantCulture) + " files that match. Make the file name pattern narrower, such as *x64*.msi.");
            release.AssetName = Json.Text(Json.Get(hits[0], "name"));
            release.Url = Json.Text(Json.Get(hits[0], "browser_download_url"));
            string digest = Json.Text(Json.Get(hits[0], "digest"));
            if (digest != null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) && WingetDownload.IsSha256(digest.Substring(7)))
                release.Sha256 = digest.Substring(7).ToUpperInvariant();
            return release;
        }

        static bool IsTrue(Dictionary<string, object> d, string key)
        {
            object v = Json.Get(d, key);
            return v is bool && (bool)v;
        }

        // "v4.2.0" and "release-4.2.0" give "4.2.0"; a tag without a digit gives null.
        public static string VersionOf(string tag)
        {
            Match m = Regex.Match(tag ?? "", @"\d[0-9A-Za-z.+_-]*");
            return m.Success ? m.Value : null;
        }

        static List<Dictionary<string, object>> Matching(List<Dictionary<string, object>> assets, string pattern)
        {
            Regex rx = new Regex("^" + Regex.Escape(pattern).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase);
            return assets.FindAll(delegate (Dictionary<string, object> a) { return rx.IsMatch(Json.Text(Json.Get(a, "name"))); });
        }
    }
}
