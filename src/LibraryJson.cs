namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    // AppPackage and AppRule to and from the JSON of a library file. Enums are written as their names. Keys that this
    // version does not know are kept in Extra and written back, so a file of a newer PackVice does not lose fields.
    public static class LibraryJson
    {
        static readonly string[] RuleKeys =
        {
            "kind", "op", "value", "check32On64", "productCode", "path", "fileOrFolder", "fileCheck", "keyPath", "valueName",
            "registryCheck", "scriptText", "runAs32Bit", "enforceSignatureCheck", "output", "runAsUser", "displayName"
        };

        static readonly string[] PackageKeys =
        {
            "name", "publisher", "version", "description", "notes", "informationUrl", "privacyUrl", "developer", "owner", "iconPath",
            "sourceFolder", "setupFile", "intuneWinPath", "installCommand", "uninstallCommand", "context", "restart", "maxRunMinutes",
            "allowAvailableUninstall", "returnCodes", "detection", "requirements", "architectures", "minimumWindows", "isMsi",
            "productCode", "upgradeCode", "wingetId", "wingetVersion", "installerUrl", "installerSha256", "libraryAppId",
            "intuneAppId", "tenantId", "assignments"
        };

        // ---------- helpers ----------

        public static string Utc(DateTime t)
        {
            if (t == DateTime.MinValue) return null;
            return t.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        }

        // DateTime.MinValue when the text is empty or not a date.
        public static DateTime ParseUtc(string s)
        {
            DateTime t;
            if (!string.IsNullOrEmpty(s) && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) return t;
            return DateTime.MinValue;
        }

        public static string Str(Dictionary<string, object> d, string key)
        {
            object v = Json.Get(d, key);
            return v == null ? null : Json.Text(v);
        }

        public static bool Bool(Dictionary<string, object> d, string key, bool fallback)
        {
            object v = Json.Get(d, key);
            if (v is bool) return (bool)v;
            string s = v as string;
            if (s == "true") return true;
            if (s == "false") return false;
            return fallback;
        }

        public static int Int(Dictionary<string, object> d, string key, int fallback)
        {
            long? n = Json.Long(Json.Get(d, key));
            if (n.HasValue && n.Value >= int.MinValue && n.Value <= int.MaxValue) return (int)n.Value;
            return fallback;
        }

        public static T Enum<T>(Dictionary<string, object> d, string key, T fallback) where T : struct
        {
            string s = Str(d, key);
            T r;
            if (!string.IsNullOrEmpty(s) && System.Enum.TryParse<T>(s, true, out r) && System.Enum.IsDefined(typeof(T), r)) return r;
            return fallback;
        }

        // The keys of d that are not in known, or null when there are none.
        public static Dictionary<string, object> Unknown(Dictionary<string, object> d, string[] known)
        {
            Dictionary<string, object> extra = null;
            if (d == null) return null;
            foreach (KeyValuePair<string, object> kv in d)
            {
                if (Array.IndexOf(known, kv.Key) >= 0) continue;
                if (extra == null) extra = new Dictionary<string, object>();
                extra[kv.Key] = kv.Value;
            }
            return extra;
        }

        public static void WriteValue(JsonWriter w, string key, object v)
        {
            if (v == null) w.Null(key);
            else if (v is string) w.Str(key, (string)v);
            else if (v is bool) w.Bool(key, (bool)v);
            else if (v is long) w.Num(key, (long)v);
            else if (v is double) w.Num(key, (double)v);
            else w.Raw(key, Json.Text(v));
        }

        public static void WriteExtra(JsonWriter w, Dictionary<string, object> extra)
        {
            if (extra == null) return;
            foreach (KeyValuePair<string, object> kv in extra) WriteValue(w, kv.Key, kv.Value);
        }

        static void StrIf(JsonWriter w, string key, string value)
        {
            if (!string.IsNullOrEmpty(value)) w.Str(key, value);
        }

        // ---------- rules ----------

        public static void WriteRule(JsonWriter w, string key, AppRule r)
        {
            w.Begin(key);
            w.Str("kind", r.Kind.ToString());
            if (r.Op != CompareOp.NotConfigured) w.Str("op", r.Op.ToString());
            StrIf(w, "value", r.Value);
            if (r.Check32On64) w.Bool("check32On64", true);
            StrIf(w, "productCode", r.ProductCode);
            StrIf(w, "path", r.Path);
            StrIf(w, "fileOrFolder", r.FileOrFolder);
            if (r.Kind == RuleKind.File) w.Str("fileCheck", r.FileCheck.ToString());
            StrIf(w, "keyPath", r.KeyPath);
            StrIf(w, "valueName", r.ValueName);
            if (r.Kind == RuleKind.Registry) w.Str("registryCheck", r.RegistryCheck.ToString());
            StrIf(w, "scriptText", r.ScriptText);
            if (r.RunAs32Bit) w.Bool("runAs32Bit", true);
            if (r.EnforceSignatureCheck) w.Bool("enforceSignatureCheck", true);
            if (r.Output != ScriptOutput.None) w.Str("output", r.Output.ToString());
            if (r.RunAsUser) w.Bool("runAsUser", true);
            StrIf(w, "displayName", r.DisplayName);
            WriteExtra(w, r.Extra);
            w.End();
        }

        public static AppRule ReadRule(Dictionary<string, object> d)
        {
            AppRule r = new AppRule();
            if (d == null) return r;
            r.Kind = Enum<RuleKind>(d, "kind", RuleKind.File);
            r.Op = Enum<CompareOp>(d, "op", CompareOp.NotConfigured);
            r.Value = Str(d, "value");
            r.Check32On64 = Bool(d, "check32On64", false);
            r.ProductCode = Str(d, "productCode");
            r.Path = Str(d, "path");
            r.FileOrFolder = Str(d, "fileOrFolder");
            r.FileCheck = Enum<FileCheck>(d, "fileCheck", FileCheck.Exists);
            r.KeyPath = Str(d, "keyPath");
            r.ValueName = Str(d, "valueName");
            r.RegistryCheck = Enum<RegistryCheck>(d, "registryCheck", RegistryCheck.Exists);
            r.ScriptText = Str(d, "scriptText");
            r.RunAs32Bit = Bool(d, "runAs32Bit", false);
            r.EnforceSignatureCheck = Bool(d, "enforceSignatureCheck", false);
            r.Output = Enum<ScriptOutput>(d, "output", ScriptOutput.None);
            r.RunAsUser = Bool(d, "runAsUser", false);
            r.DisplayName = Str(d, "displayName");
            r.Extra = Unknown(d, RuleKeys);
            return r;
        }

        public static void WriteRules(JsonWriter w, string key, IList<AppRule> rules)
        {
            w.BeginArray(key);
            if (rules != null)
                foreach (AppRule r in rules) WriteRule(w, null, r);
            w.End();
        }

        public static List<AppRule> ReadRules(object list)
        {
            List<AppRule> rules = new List<AppRule>();
            List<object> l = list as List<object>;
            if (l == null) return rules;
            foreach (object o in l)
            {
                Dictionary<string, object> d = o as Dictionary<string, object>;
                if (d != null) rules.Add(ReadRule(d));
            }
            return rules;
        }

        // ---------- packages ----------

        static void WriteReturnCodes(JsonWriter w, List<ReturnCode> codes)
        {
            w.BeginArray("returnCodes");
            foreach (ReturnCode c in codes)
            {
                w.Begin(null);
                w.Num("code", c.Code);
                w.Str("kind", c.Kind.ToString());
                w.End();
            }
            w.End();
        }

        static void WriteAssignments(JsonWriter w, List<AppAssignment> list)
        {
            w.BeginArray("assignments");
            foreach (AppAssignment a in list)
            {
                w.Begin(null);
                w.Str("intent", a.Intent.ToString());
                w.Str("target", a.Target.ToString());
                StrIf(w, "groupId", a.GroupId);
                StrIf(w, "groupName", a.GroupName);
                if (a.Exclude) w.Bool("exclude", true);
                StrIf(w, "notifications", a.Notifications);
                w.End();
            }
            w.End();
        }

        // The whole package.
        public static void WritePackage(JsonWriter w, string key, AppPackage p)
        {
            w.Begin(key);
            StrIf(w, "name", p.Name);
            StrIf(w, "publisher", p.Publisher);
            StrIf(w, "version", p.Version);
            StrIf(w, "description", p.Description);
            StrIf(w, "notes", p.Notes);
            StrIf(w, "informationUrl", p.InformationUrl);
            StrIf(w, "privacyUrl", p.PrivacyUrl);
            StrIf(w, "developer", p.Developer);
            StrIf(w, "owner", p.Owner);
            StrIf(w, "iconPath", p.IconPath);
            StrIf(w, "sourceFolder", p.SourceFolder);
            StrIf(w, "setupFile", p.SetupFile);
            StrIf(w, "intuneWinPath", p.IntuneWinPath);
            StrIf(w, "installCommand", p.InstallCommand);
            StrIf(w, "uninstallCommand", p.UninstallCommand);
            WriteBehavior(w, p);
            WriteRules(w, "detection", p.Detection);
            WriteRules(w, "requirements", p.Requirements);
            w.Bool("isMsi", p.IsMsi);
            StrIf(w, "productCode", p.ProductCode);
            StrIf(w, "upgradeCode", p.UpgradeCode);
            StrIf(w, "wingetId", p.WingetId);
            StrIf(w, "wingetVersion", p.WingetVersion);
            StrIf(w, "installerUrl", p.InstallerUrl);
            StrIf(w, "installerSha256", p.InstallerSha256);
            StrIf(w, "libraryAppId", p.LibraryAppId);
            StrIf(w, "intuneAppId", p.IntuneAppId);
            StrIf(w, "tenantId", p.TenantId);
            WriteAssignments(w, p.Assignments);
            WriteExtra(w, p.Extra);
            w.End();
        }

        static void WriteBehavior(JsonWriter w, AppPackage p)
        {
            w.Str("context", p.Context.ToString());
            w.Str("restart", p.Restart.ToString());
            w.Num("maxRunMinutes", (long)p.MaxRunMinutes);
            w.Bool("allowAvailableUninstall", p.AllowAvailableUninstall);
            WriteReturnCodes(w, p.ReturnCodes);
            StrIf(w, "architectures", p.Architectures);
            StrIf(w, "minimumWindows", p.MinimumWindows);
        }

        // The part of a package that stays the same from version to version: context, restart, run time, return codes,
        // requirements, architectures, minimum Windows and assignments.
        public static void WriteTemplate(JsonWriter w, string key, AppPackage p)
        {
            w.Begin(key);
            WriteBehavior(w, p);
            WriteRules(w, "requirements", p.Requirements);
            WriteAssignments(w, p.Assignments);
            WriteExtra(w, p.Extra);
            w.End();
        }

        // Missing keys keep the defaults of a new AppPackage. Reads both a whole package and a template.
        public static AppPackage ReadPackage(Dictionary<string, object> d)
        {
            AppPackage p = new AppPackage();
            if (d == null) return p;
            p.Name = Str(d, "name");
            p.Publisher = Str(d, "publisher");
            p.Version = Str(d, "version");
            p.Description = Str(d, "description");
            p.Notes = Str(d, "notes");
            p.InformationUrl = Str(d, "informationUrl");
            p.PrivacyUrl = Str(d, "privacyUrl");
            p.Developer = Str(d, "developer");
            p.Owner = Str(d, "owner");
            p.IconPath = Str(d, "iconPath");
            p.SourceFolder = Str(d, "sourceFolder");
            p.SetupFile = Str(d, "setupFile");
            p.IntuneWinPath = Str(d, "intuneWinPath");
            p.InstallCommand = Str(d, "installCommand");
            p.UninstallCommand = Str(d, "uninstallCommand");
            p.Context = Enum<InstallContext>(d, "context", InstallContext.System);
            p.Restart = Enum<RestartBehavior>(d, "restart", RestartBehavior.BasedOnReturnCode);
            p.MaxRunMinutes = Int(d, "maxRunMinutes", 60);
            p.AllowAvailableUninstall = Bool(d, "allowAvailableUninstall", true);

            List<object> codes = Json.Get(d, "returnCodes") as List<object>;
            if (codes != null)
            {
                p.ReturnCodes = new List<ReturnCode>();
                foreach (object o in codes)
                {
                    Dictionary<string, object> c = o as Dictionary<string, object>;
                    if (c == null) continue;
                    p.ReturnCodes.Add(new ReturnCode(Int(c, "code", 0), Enum<ReturnCodeKind>(c, "kind", ReturnCodeKind.Failed)));
                }
            }
            p.Detection = ReadRules(Json.Get(d, "detection"));
            p.Requirements = ReadRules(Json.Get(d, "requirements"));
            string arch = Str(d, "architectures");
            if (!string.IsNullOrEmpty(arch)) p.Architectures = arch;
            string min = Str(d, "minimumWindows");
            if (!string.IsNullOrEmpty(min)) p.MinimumWindows = min;
            p.IsMsi = Bool(d, "isMsi", false);
            p.ProductCode = Str(d, "productCode");
            p.UpgradeCode = Str(d, "upgradeCode");
            p.WingetId = Str(d, "wingetId");
            p.WingetVersion = Str(d, "wingetVersion");
            p.InstallerUrl = Str(d, "installerUrl");
            p.InstallerSha256 = Str(d, "installerSha256");
            p.LibraryAppId = Str(d, "libraryAppId");
            p.IntuneAppId = Str(d, "intuneAppId");
            p.TenantId = Str(d, "tenantId");

            List<object> assigns = Json.Get(d, "assignments") as List<object>;
            if (assigns != null)
            {
                foreach (object o in assigns)
                {
                    Dictionary<string, object> a = o as Dictionary<string, object>;
                    if (a == null) continue;
                    AppAssignment x = new AppAssignment();
                    x.Intent = Enum<AssignmentIntent>(a, "intent", AssignmentIntent.Required);
                    x.Target = Enum<AssignmentTarget>(a, "target", AssignmentTarget.Group);
                    x.GroupId = Str(a, "groupId");
                    x.GroupName = Str(a, "groupName");
                    x.Exclude = Bool(a, "exclude", false);
                    string n = Str(a, "notifications");
                    if (!string.IsNullOrEmpty(n)) x.Notifications = n;
                    p.Assignments.Add(x);
                }
            }
            p.Extra = Unknown(d, PackageKeys);
            return p;
        }
    }
}
