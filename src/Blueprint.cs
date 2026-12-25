namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.RegularExpressions;

    // A company template: the values a team wants on every new package. An empty field leaves the package as it is.
    // It holds no passwords or keys; a signing certificate is named by its thumbprint only.
    public sealed class Blueprint
    {
        // Detection preference: keep what PackVice suggests, or use the MSI product code for MSI packages.
        public const string DetectionMsi = "msi";

        public string Id, Name;
        // Like "{Publisher} {Name} {Version}", for the Intune app name.
        public string NamePattern;
        public string Publisher, Owner, Developer, InformationUrl, PrivacyUrl, Notes;
        public string MsiManufacturer, PsadtVendor, PsadtAuthor, PsadtLogo;

        // Intune defaults. Null, 0 or an empty list means "leave as it is".
        public InstallContext? Context;
        public RestartBehavior? Restart;
        public int MaxRunMinutes;
        public List<ReturnCode> ReturnCodes = new List<ReturnCode>();
        public string Architectures, MinimumWindows;
        public List<AppRule> Requirements = new List<AppRule>();
        public List<AppAssignment> Assignments = new List<AppAssignment>();
        // showAll, showReboot or hideAll
        public string Notifications;
        public string Detection;

        // Like "C:\Packages\{Publisher}\{Name}\{Version}"
        public string OutputFolder;
        public string CertThumbprint;
        // For the update watch.
        public string PilotGroupId, PilotGroupName;
        public int PilotDays;

        // Keys of a newer PackVice, by part of the file. Written back unchanged.
        public Dictionary<string, object> Extra, PsadtExtra, IntuneExtra, PilotExtra;

        // The key in AppPackage.Extra and LibraryApp.Extra that says which blueprint was used.
        public const string ExtraKey = "blueprint";

        static bool Has(string s)
        {
            return !string.IsNullOrWhiteSpace(s);
        }

        // Writes the blueprint into the package. With overwrite every value of the blueprint wins; without it only a
        // field that is empty or still at its default is filled. Returns what was changed, in plain words.
        public List<string> Apply(AppPackage p, bool overwrite)
        {
            if (p == null) throw new ArgumentNullException("p");
            List<string> done = new List<string>();
            p.Publisher = Text(p.Publisher, Publisher, overwrite, "publisher", done);
            p.Owner = Text(p.Owner, Owner, overwrite, "owner", done);
            p.Developer = Text(p.Developer, Developer, overwrite, "developer", done);
            p.InformationUrl = Text(p.InformationUrl, InformationUrl, overwrite, "information URL", done);
            p.PrivacyUrl = Text(p.PrivacyUrl, PrivacyUrl, overwrite, "privacy URL", done);
            p.Notes = Text(p.Notes, Notes, overwrite, "notes", done);

            // The name is never empty on a package that has one, so the pattern is used only when the blueprint wins.
            if (overwrite && Has(NamePattern) && Has(p.Name))
            {
                string name = FormatName(p.Publisher, BaseName(p.Name, p.Publisher), p.Version);
                if (name.Length > 0 && name != p.Name)
                {
                    p.Name = name;
                    done.Add("name");
                }
            }

            if (Context.HasValue && p.Context != Context.Value && (overwrite || p.Context == InstallContext.System))
            {
                p.Context = Context.Value;
                done.Add("install behavior");
            }
            if (Restart.HasValue && p.Restart != Restart.Value && (overwrite || p.Restart == RestartBehavior.BasedOnReturnCode))
            {
                p.Restart = Restart.Value;
                done.Add("restart behavior");
            }
            if (MaxRunMinutes > 0 && p.MaxRunMinutes != MaxRunMinutes && (overwrite || p.MaxRunMinutes == 60))
            {
                p.MaxRunMinutes = MaxRunMinutes;
                done.Add("run time");
            }
            if (ReturnCodes.Count > 0 && !SameCodes(p.ReturnCodes, ReturnCodes) && (overwrite || SameCodes(p.ReturnCodes, AppPackage.StandardReturnCodes())))
            {
                p.ReturnCodes = new List<ReturnCode>();
                foreach (ReturnCode c in ReturnCodes) p.ReturnCodes.Add(new ReturnCode(c.Code, c.Kind));
                done.Add("return codes");
            }
            p.Architectures = Choice(p.Architectures, Architectures, "x64,x86", overwrite, "architectures", done);
            p.MinimumWindows = Choice(p.MinimumWindows, MinimumWindows, "v10_1607", overwrite, "minimum Windows", done);
            if (Requirements.Count > 0 && (overwrite || p.Requirements.Count == 0) && Rules(p.Requirements) != Rules(Requirements))
            {
                List<AppRule> rules = new List<AppRule>();
                foreach (AppRule r in Requirements) rules.Add(r.Clone());
                p.Requirements = rules;
                done.Add("requirements");
            }
            if (Assignments.Count > 0 && (overwrite || p.Assignments.Count == 0))
            {
                List<AppAssignment> list = new List<AppAssignment>();
                foreach (AppAssignment a in Assignments)
                {
                    AppAssignment copy = a.Clone();
                    if (Has(Notifications)) copy.Notifications = Notifications;
                    list.Add(copy);
                }
                if (Who(p.Assignments) != Who(list))
                {
                    p.Assignments = list;
                    done.Add("assignments");
                }
            }
            if (Has(Notifications))
            {
                bool changed = false;
                foreach (AppAssignment a in p.Assignments)
                {
                    if (a.Notifications == Notifications || (!overwrite && a.Notifications != "showAll")) continue;
                    a.Notifications = Notifications;
                    changed = true;
                }
                if (changed) done.Add("notifications");
            }
            if (Detection == DetectionMsi && p.IsMsi && Has(p.ProductCode) && (overwrite || p.Detection.Count == 0))
            {
                bool same = p.Detection.Count == 1 && p.Detection[0].Kind == RuleKind.MsiProductCode
                    && string.Equals(p.Detection[0].ProductCode, p.ProductCode, StringComparison.OrdinalIgnoreCase);
                if (!same)
                {
                    p.Detection = new List<AppRule>();
                    p.Detection.Add(AppRule.MsiCode(p.ProductCode));
                    done.Add("detection rule");
                }
            }
            if (Has(Id))
            {
                // A copy: a clone of a package shares the dictionary.
                Dictionary<string, object> extra = p.Extra == null ? new Dictionary<string, object>() : new Dictionary<string, object>(p.Extra);
                extra[ExtraKey] = Id;
                p.Extra = extra;
            }
            return done;
        }

        static string Text(string now, string value, bool overwrite, string what, List<string> done)
        {
            if (!Has(value) || now == value || (!overwrite && Has(now))) return now;
            done.Add(what);
            return value;
        }

        static string Choice(string now, string value, string standard, bool overwrite, string what, List<string> done)
        {
            if (!Has(value) || now == value || (!overwrite && Has(now) && now != standard)) return now;
            done.Add(what);
            return value;
        }

        static bool SameCodes(List<ReturnCode> a, List<ReturnCode> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++) if (a[i].Code != b[i].Code || a[i].Kind != b[i].Kind) return false;
            return true;
        }

        static string Rules(List<AppRule> rules)
        {
            JsonWriter w = new JsonWriter(true);
            w.Begin(null);
            LibraryJson.WriteRules(w, "rules", rules);
            w.End();
            return w.ToString();
        }

        static string Who(List<AppAssignment> list)
        {
            StringBuilder b = new StringBuilder();
            foreach (AppAssignment a in list)
                b.Append(a.Intent).Append('|').Append(a.Target).Append('|').Append(a.GroupId).Append('|').Append(a.GroupName).Append('|')
                    .Append(a.Exclude).Append('|').Append(a.Notifications).Append('\n');
            return b.ToString();
        }

        // ---------- patterns ----------

        // The pattern without the tokens that have no value, with single spaces.
        static string Shape(string pattern, string publisher, string version)
        {
            string s = pattern ?? "";
            if (!Has(publisher)) s = s.Replace("{Publisher}", "");
            if (!Has(version)) s = s.Replace("{Version}", "");
            return Regex.Replace(s, @"\s+", " ").Trim(' ', '-', '_');
        }

        public string FormatName(string publisher, string name, string version)
        {
            string s = Shape(NamePattern, publisher, version);
            s = s.Replace("{Publisher}", (publisher ?? "").Trim()).Replace("{Name}", (name ?? "").Trim()).Replace("{Version}", (version ?? "").Trim());
            return Regex.Replace(s, @"\s+", " ").Trim();
        }

        // The app name inside a name that the pattern already made, also for an older version; else the name itself.
        // So the pattern is never applied twice.
        public string BaseName(string name, string publisher)
        {
            string s = Shape(NamePattern, publisher, "1.0");
            if (!Has(name) || s.IndexOf("{Name}", StringComparison.Ordinal) < 0) return name;
            StringBuilder rx = new StringBuilder("^");
            foreach (string part in Regex.Split(s, @"(\{Publisher\}|\{Name\}|\{Version\}| )"))
            {
                if (part == "{Publisher}") rx.Append(Regex.Escape((publisher ?? "").Trim()));
                else if (part == "{Name}") rx.Append("(?<n>.+?)");
                else if (part == "{Version}") rx.Append(@"v?\d+(?:\.\d+)+[\w.+\-]*");
                else if (part == " ") rx.Append(@"\s+");
                else rx.Append(Regex.Escape(part));
            }
            rx.Append('$');
            Match m = Regex.Match(name.Trim(), rx.ToString(), RegexOptions.IgnoreCase);
            return m.Success ? m.Groups["n"].Value : name;
        }

        // The output folder for one app, or null when the blueprint has none. A value of the app can never add a level
        // to the path or climb out of it.
        public string OutputFor(string publisher, string name, string version)
        {
            if (!Has(OutputFolder)) return null;
            string s = OutputFolder.Trim()
                .Replace("{Publisher}", Segment(publisher)).Replace("{Name}", Segment(Has(NamePattern) ? BaseName(name, publisher) : name))
                .Replace("{Version}", Segment(version));
            bool unc = s.StartsWith("\\\\", StringComparison.Ordinal);
            string rest = unc ? s.Substring(2) : s;
            rest = Regex.Replace(rest, @"\\{2,}", "\\");
            rest = Regex.Replace(rest, "/{2,}", "/");
            if (rest.Length > 3) rest = rest.TrimEnd('\\', '/');
            return unc ? "\\\\" + rest : rest;
        }

        static string Segment(string value)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in (value ?? "").Trim())
                b.Append(c < ' ' || "\\/:*?\"<>|".IndexOf(c) >= 0 ? '_' : c);
            return b.ToString().Trim(' ', '.');
        }
    }
}
