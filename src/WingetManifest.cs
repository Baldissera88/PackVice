namespace PackVice
{
    using System;
    using System.Collections.Generic;

    // A package in the winget community source, as a search or a look-up by id gives it.
    public sealed class WingetPackage
    {
        public string Id, Name, Publisher, Moniker, LatestVersion;
        // Newest first, by winget version order.
        public List<string> Versions = new List<string>();
        public List<string> Tags = new List<string>();
    }

    // One entry of AppsAndFeaturesEntries: what the installer writes to Apps and features.
    public sealed class WingetArpEntry
    {
        public string DisplayName, DisplayVersion, Publisher, ProductCode, UpgradeCode, InstallerType;
    }

    // One installer of a manifest, with the root-level fields it did not set itself already filled in.
    public sealed class WingetInstaller
    {
        public string Architecture, Scope, InstallerType, NestedInstallerType, Url, Sha256, Locale, ProductCode, UpgradeCode;
        public string Silent, SilentWithProgress, Custom, ElevationRequirement;
        // RelativeFilePath of each nested installer of a zip.
        public List<string> NestedInstallerFiles = new List<string>();
        public List<WingetArpEntry> AppsAndFeaturesEntries = new List<WingetArpEntry>();

        // The type that decides the switches: the nested type of a zip, else InstallerType.
        public string EffectiveType
        {
            get
            {
                string t = (InstallerType ?? "").Trim().ToLowerInvariant();
                if (t == "zip" && !string.IsNullOrEmpty(NestedInstallerType)) return NestedInstallerType.Trim().ToLowerInvariant();
                return t;
            }
        }

        // The product code of the installer, or the first one in Apps and features.
        public string AnyProductCode
        {
            get
            {
                if (!string.IsNullOrEmpty(ProductCode)) return ProductCode;
                foreach (WingetArpEntry e in AppsAndFeaturesEntries)
                    if (!string.IsNullOrEmpty(e.ProductCode)) return e.ProductCode;
                return null;
            }
        }
    }

    // One version of a package: names, links and installers.
    public sealed class WingetManifest
    {
        public string Id, Version, Name, Publisher, PublisherUrl, PackageUrl, License, ShortDescription, Description, ReleaseNotesUrl, PrivacyUrl, Moniker, DefaultLocale;
        public List<string> Tags = new List<string>();
        public List<WingetInstaller> Installers = new List<WingetInstaller>();

        // A manifest in one file (singleton, or the merged file of the winget CDN).
        public static WingetManifest Parse(string singleton)
        {
            return FromMap(WingetYaml.ParseMap(singleton));
        }

        // The three files of a multi-file manifest: version, installer and default locale (locale may be null).
        public static WingetManifest Merge(string version, string installer, string locale)
        {
            if (string.IsNullOrEmpty(installer)) throw new FormatException("The installer file of the manifest is missing.");
            Dictionary<string, object> all = WingetYaml.ParseMap(installer);
            string[] skip = { "ManifestType", "ManifestVersion", "PackageLocale" };
            Dictionary<string, object> v = string.IsNullOrEmpty(version) ? null : WingetYaml.ParseMap(version);
            Dictionary<string, object> l = string.IsNullOrEmpty(locale) ? null : WingetYaml.ParseMap(locale);
            Overlay(all, v, skip);
            Overlay(all, l, skip);
            return FromMap(all);
        }

        // Adds keys of from that all does not have. The installer file wins for the keys both files have.
        static void Overlay(Dictionary<string, object> all, Dictionary<string, object> from, string[] skip)
        {
            if (from == null) return;
            foreach (KeyValuePair<string, object> kv in from)
            {
                if (Array.IndexOf(skip, kv.Key) >= 0) continue;
                if (!all.ContainsKey(kv.Key)) all[kv.Key] = kv.Value;
            }
        }

        static WingetManifest FromMap(Dictionary<string, object> root)
        {
            WingetManifest m = new WingetManifest();
            m.Id = WingetYaml.Str(root, "PackageIdentifier");
            if (string.IsNullOrEmpty(m.Id)) throw new FormatException("The manifest has no PackageIdentifier.");
            m.Version = WingetYaml.Str(root, "PackageVersion");
            m.Name = WingetYaml.Str(root, "PackageName");
            m.Publisher = WingetYaml.Str(root, "Publisher");
            m.PublisherUrl = WingetYaml.Str(root, "PublisherUrl");
            m.PackageUrl = WingetYaml.Str(root, "PackageUrl");
            m.License = WingetYaml.Str(root, "License");
            m.ShortDescription = WingetYaml.Str(root, "ShortDescription");
            m.Description = WingetYaml.Str(root, "Description");
            m.ReleaseNotesUrl = WingetYaml.Str(root, "ReleaseNotesUrl");
            m.PrivacyUrl = WingetYaml.Str(root, "PrivacyUrl");
            m.Moniker = WingetYaml.Str(root, "Moniker");
            m.DefaultLocale = WingetYaml.Str(root, "DefaultLocale");
            m.Tags = WingetYaml.Strings(root, "Tags");

            List<object> list = WingetYaml.List(WingetYaml.Get(root, "Installers"));
            if (list == null) throw new FormatException("The manifest has no installers.");
            foreach (object o in list)
            {
                Dictionary<string, object> d = o as Dictionary<string, object>;
                if (d == null) continue;
                m.Installers.Add(ReadInstaller(root, d));
            }
            return m;
        }

        // The installer's own value, else the root-level value.
        static string Pick(Dictionary<string, object> d, Dictionary<string, object> root, string key)
        {
            string v = WingetYaml.Str(d, key);
            if (string.IsNullOrEmpty(v)) v = WingetYaml.Str(root, key);
            return string.IsNullOrEmpty(v) ? null : v;
        }

        static WingetInstaller ReadInstaller(Dictionary<string, object> root, Dictionary<string, object> d)
        {
            WingetInstaller i = new WingetInstaller();
            i.Architecture = WingetYaml.Str(d, "Architecture");
            i.Url = WingetYaml.Str(d, "InstallerUrl");
            i.Sha256 = WingetYaml.Str(d, "InstallerSha256");
            i.Locale = Pick(d, root, "InstallerLocale");
            i.Scope = Pick(d, root, "Scope");
            i.InstallerType = Pick(d, root, "InstallerType");
            i.NestedInstallerType = Pick(d, root, "NestedInstallerType");
            i.ProductCode = Pick(d, root, "ProductCode");
            i.ElevationRequirement = Pick(d, root, "ElevationRequirement");

            List<object> nested = WingetYaml.List(WingetYaml.Get(d, "NestedInstallerFiles"));
            if (nested == null) nested = WingetYaml.List(WingetYaml.Get(root, "NestedInstallerFiles"));
            if (nested != null)
            {
                foreach (object n in nested)
                {
                    string rel = WingetYaml.Str(n as Dictionary<string, object>, "RelativeFilePath");
                    if (!string.IsNullOrEmpty(rel)) i.NestedInstallerFiles.Add(rel);
                }
            }

            Dictionary<string, object> own = WingetYaml.Map(WingetYaml.Get(d, "InstallerSwitches"));
            Dictionary<string, object> top = WingetYaml.Map(WingetYaml.Get(root, "InstallerSwitches"));
            i.Silent = Switch(own, top, "Silent");
            i.SilentWithProgress = Switch(own, top, "SilentWithProgress");
            i.Custom = Switch(own, top, "Custom");

            List<object> arp = WingetYaml.List(WingetYaml.Get(d, "AppsAndFeaturesEntries"));
            if (arp == null) arp = WingetYaml.List(WingetYaml.Get(root, "AppsAndFeaturesEntries"));
            if (arp != null)
            {
                foreach (object o in arp)
                {
                    Dictionary<string, object> e = o as Dictionary<string, object>;
                    if (e == null) continue;
                    WingetArpEntry a = new WingetArpEntry();
                    a.DisplayName = WingetYaml.Str(e, "DisplayName");
                    a.DisplayVersion = WingetYaml.Str(e, "DisplayVersion");
                    a.Publisher = WingetYaml.Str(e, "Publisher");
                    a.ProductCode = WingetYaml.Str(e, "ProductCode");
                    a.UpgradeCode = WingetYaml.Str(e, "UpgradeCode");
                    a.InstallerType = WingetYaml.Str(e, "InstallerType");
                    i.AppsAndFeaturesEntries.Add(a);
                }
            }
            foreach (WingetArpEntry a in i.AppsAndFeaturesEntries)
            {
                if (!string.IsNullOrEmpty(a.UpgradeCode)) { i.UpgradeCode = a.UpgradeCode; break; }
            }
            return i;
        }

        static string Switch(Dictionary<string, object> own, Dictionary<string, object> top, string key)
        {
            string v = WingetYaml.Str(own, key);
            if (string.IsNullOrEmpty(v)) v = WingetYaml.Str(top, key);
            return string.IsNullOrEmpty(v) ? null : v;
        }
    }

    // Winget's version order: parts split at dots, numbers compare as numbers, a part with a text tail ("0-beta") is older than the bare number.
    public static class WingetVersion
    {
        public static int Compare(string a, string b)
        {
            List<string> pa = Split(a), pb = Split(b);
            int n = Math.Max(pa.Count, pb.Count);
            for (int i = 0; i < n; i++)
            {
                string x = i < pa.Count ? pa[i] : "0";
                string y = i < pb.Count ? pb[i] : "0";
                int c = ComparePart(x, y);
                if (c != 0) return c;
            }
            return 0;
        }

        // Newest first. Equal versions keep their order.
        public static void SortNewestFirst(List<string> versions)
        {
            if (versions == null) return;
            List<KeyValuePair<int, string>> items = new List<KeyValuePair<int, string>>();
            for (int i = 0; i < versions.Count; i++) items.Add(new KeyValuePair<int, string>(i, versions[i]));
            items.Sort(delegate (KeyValuePair<int, string> p, KeyValuePair<int, string> q)
            {
                int c = Compare(q.Value, p.Value);
                return c != 0 ? c : p.Key.CompareTo(q.Key);
            });
            versions.Clear();
            foreach (KeyValuePair<int, string> p in items) versions.Add(p.Value);
        }

        static List<string> Split(string v)
        {
            List<string> parts = new List<string>();
            if (string.IsNullOrEmpty(v)) { parts.Add("0"); return parts; }
            v = v.Trim();
            if (v.Length > 1 && (v[0] == 'v' || v[0] == 'V') && char.IsDigit(v[1])) v = v.Substring(1);
            parts.AddRange(v.Split('.'));
            return parts;
        }

        static int ComparePart(string x, string y)
        {
            string nx, rx, ny, ry;
            SplitPart(x, out nx, out rx);
            SplitPart(y, out ny, out ry);
            if (nx.Length != ny.Length) return nx.Length < ny.Length ? -1 : 1;
            int c = string.CompareOrdinal(nx, ny);
            if (c != 0) return c < 0 ? -1 : 1;
            if (rx.Length == 0 && ry.Length == 0) return 0;
            if (rx.Length == 0) return 1;
            if (ry.Length == 0) return -1;
            c = string.Compare(rx, ry, StringComparison.OrdinalIgnoreCase);
            return c < 0 ? -1 : (c > 0 ? 1 : 0);
        }

        static void SplitPart(string p, out string number, out string rest)
        {
            int k = 0;
            while (k < p.Length && p[k] >= '0' && p[k] <= '9') k++;
            number = p.Substring(0, k).TrimStart('0');
            rest = p.Substring(k);
        }
    }
}
