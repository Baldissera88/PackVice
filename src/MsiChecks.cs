using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace PackVice
{
    public enum FindingSeverity { Error, Warning, Info }

    public sealed class MsiFinding
    {
        public string Id;
        public FindingSeverity Severity;
        public string Title, Explanation;
        // The table and key of the row that caused it, or empty.
        public string Table = "", Key = "";

        public MsiFinding() { }

        public MsiFinding(string id, FindingSeverity severity, string title, string explanation, string table, string key)
        {
            Id = id;
            Severity = severity;
            Title = title;
            Explanation = explanation;
            Table = table ?? "";
            Key = key ?? "";
        }
    }

    // Checks of one MSI (or MSI + MST) for things that go wrong in Intune and ConfigMgr deployments.
    // Each check is a small method that adds findings to the context.
    public static class MsiChecks
    {
        static readonly Regex GuidText = new Regex(@"^\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}$", RegexOptions.CultureInvariant);

        sealed class Ctx
        {
            public IMsiSource Source;
            public List<MsiFinding> Findings = new List<MsiFinding>();
            public Dictionary<string, string> Props = new Dictionary<string, string>(StringComparer.Ordinal);
            HashSet<string> tableNames;
            readonly Dictionary<string, MsiTable> tables = new Dictionary<string, MsiTable>(StringComparer.Ordinal);

            public Ctx(IMsiSource s)
            {
                Source = s;
                tableNames = new HashSet<string>(s.Tables(), StringComparer.Ordinal);
                MsiTable p = Table("Property");
                if (p != null)
                    foreach (object[] r in p.Rows) Props[Str(p, r, "Property")] = Str(p, r, "Value");
            }

            // null when the table is not in the MSI.
            public MsiTable Table(string name)
            {
                MsiTable t;
                if (tables.TryGetValue(name, out t)) return t;
                if (!tableNames.Contains(name)) return null;
                t = Source.Load(name);
                tables[name] = t;
                return t;
            }

            public List<object[]> Rows(string name, out MsiTable t)
            {
                t = Table(name);
                return t == null ? new List<object[]>() : t.Rows;
            }

            public string Prop(string name)
            {
                string v;
                return Props.TryGetValue(name, out v) ? v : null;
            }

            public static int Col(MsiTable t, string name)
            {
                for (int i = 0; i < t.Columns.Count; i++)
                    if (string.Equals(t.Columns[i].Name, name, StringComparison.Ordinal)) return i;
                return -1;
            }

            public static string Str(MsiTable t, object[] r, string col)
            {
                int i = Col(t, col);
                if (i < 0 || i >= r.Length || r[i] == null) return "";
                return Convert.ToString(r[i], CultureInfo.InvariantCulture) ?? "";
            }

            public static int Int(MsiTable t, object[] r, string col)
            {
                int i = Col(t, col);
                if (i < 0 || i >= r.Length || r[i] == null) return 0;
                if (r[i] is int) return (int)r[i];
                int n;
                return int.TryParse(Convert.ToString(r[i], CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) ? n : 0;
            }

            public static string Key(MsiTable t, object[] r)
            {
                List<string> k = new List<string>();
                for (int i = 0; i < t.Columns.Count; i++)
                    if (t.Columns[i].IsKey) k.Add(r[i] == null ? "" : Convert.ToString(r[i], CultureInfo.InvariantCulture));
                if (k.Count == 0 && r.Length > 0) k.Add(r[0] == null ? "" : Convert.ToString(r[0], CultureInfo.InvariantCulture));
                return string.Join("/", k.ToArray());
            }

            public void Add(string id, FindingSeverity sev, string title, string explanation, string table, string key)
            {
                Findings.Add(new MsiFinding(id, sev, title, explanation, table, key));
            }
        }

        delegate void Check(Ctx c);

        static readonly KeyValuePair<string, Check>[] All =
        {
            new KeyValuePair<string, Check>("PV001", Pv001), new KeyValuePair<string, Check>("PV002", Pv002),
            new KeyValuePair<string, Check>("PV003", Pv003), new KeyValuePair<string, Check>("PV004", Pv004),
            new KeyValuePair<string, Check>("PV005", Pv005), new KeyValuePair<string, Check>("PV006", Pv006),
            new KeyValuePair<string, Check>("PV007", Pv007), new KeyValuePair<string, Check>("PV008", Pv008),
            new KeyValuePair<string, Check>("PV009", Pv009), new KeyValuePair<string, Check>("PV010", Pv010),
            new KeyValuePair<string, Check>("PV011", Pv011), new KeyValuePair<string, Check>("PV012", Pv012),
            new KeyValuePair<string, Check>("PV013", Pv013), new KeyValuePair<string, Check>("PV014", Pv014),
            new KeyValuePair<string, Check>("PV015", Pv015), new KeyValuePair<string, Check>("PV016", Pv016),
            new KeyValuePair<string, Check>("PV017", Pv017), new KeyValuePair<string, Check>("PV018", Pv018),
            new KeyValuePair<string, Check>("PV019", Pv019), new KeyValuePair<string, Check>("PV020", Pv020),
            new KeyValuePair<string, Check>("PV021", Pv021), new KeyValuePair<string, Check>("PV022", Pv022)
        };

        public static List<MsiFinding> Run(IMsiSource s)
        {
            if (s == null) throw new ArgumentNullException("s");
            Ctx c = new Ctx(s);
            foreach (KeyValuePair<string, Check> k in All)
            {
                try { k.Value(c); }
                catch (Exception ex)
                {
                    c.Add(k.Key, FindingSeverity.Info, "This check could not run", ex.Message, "", "");
                }
            }
            return c.Findings;
        }

        public static int Count(List<MsiFinding> list, FindingSeverity sev)
        {
            int n = 0;
            foreach (MsiFinding f in list) if (f.Severity == sev) n++;
            return n;
        }

        static bool IsGuid(string s)
        {
            return s != null && GuidText.IsMatch(s);
        }

        // ProductVersion parts, or null when it is not numbers separated by dots.
        static int[] VersionParts(string v)
        {
            if (string.IsNullOrEmpty(v)) return null;
            string[] p = v.Split('.');
            int[] n = new int[p.Length];
            for (int i = 0; i < p.Length; i++)
            {
                if (p[i].Length == 0 || p[i].Length > 9) return null;
                foreach (char ch in p[i]) if (ch < '0' || ch > '9') return null;
                n[i] = int.Parse(p[i], CultureInfo.InvariantCulture);
            }
            return n;
        }

        static void Pv001(Ctx c)
        {
            string v = c.Prop("ProductCode");
            if (IsGuid(v)) return;
            c.Add("PV001", FindingSeverity.Error, "ProductCode is missing or not a GUID",
                "Windows Installer identifies the product by its ProductCode, written as a GUID in braces. Without a valid one the package cannot be installed, detected or removed.",
                "Property", "ProductCode");
        }

        static void Pv002(Ctx c)
        {
            string v = c.Prop("UpgradeCode");
            if (IsGuid(v)) return;
            c.Add("PV002", FindingSeverity.Error, string.IsNullOrEmpty(v) ? "UpgradeCode is missing" : "UpgradeCode is not a GUID",
                "Without an UpgradeCode, later versions cannot upgrade this one. Every release of the product should keep the same UpgradeCode.",
                "Property", "UpgradeCode");
        }

        static void Pv003(Ctx c)
        {
            string v = c.Prop("ProductVersion");
            int[] p = VersionParts(v);
            bool ok = p != null && p.Length >= 2 && p[0] <= 255 && p[1] <= 255 && (p.Length < 3 || p[2] <= 65535);
            if (ok) return;
            c.Add("PV003", FindingSeverity.Error, string.IsNullOrEmpty(v) ? "ProductVersion is missing" : "ProductVersion is not valid: " + v,
                "Use the form major.minor.build, with major and minor up to 255 and build up to 65535. Windows Installer cannot compare other forms.",
                "Property", "ProductVersion");
        }

        static void Pv004(Ctx c)
        {
            int[] p = VersionParts(c.Prop("ProductVersion"));
            if (p == null || p.Length < 4) return;
            c.Add("PV004", FindingSeverity.Warning, "ProductVersion has a fourth part",
                "Windows Installer ignores the fourth part, so 1.2.3.4 and 1.2.3.5 count as the same version and a major upgrade between them does not run.",
                "Property", "ProductVersion");
        }

        static void Pv005(Ctx c)
        {
            if (c.Prop("ALLUSERS") == "1") return;
            string v = c.Prop("ALLUSERS");
            c.Add("PV005", FindingSeverity.Warning, v == null ? "ALLUSERS is not set (per-user install)" : "ALLUSERS is " + v + " (not per-machine)",
                "With Intune in the system context a per-user or dual-purpose package may install for the wrong account, or not for the user. Set ALLUSERS to 1 for a per-machine install.",
                "Property", "ALLUSERS");
        }

        static string Upper(string s) { return (s ?? "").ToUpperInvariant(); }

        static int SequenceOf(Ctx c, string table, string action)
        {
            MsiTable t;
            foreach (object[] r in c.Rows(table, out t))
                if (Ctx.Str(t, r, "Action") == action) return Ctx.Int(t, r, "Sequence");
            return int.MinValue;
        }

        static void Pv006(Ctx c)
        {
            string code = c.Prop("UpgradeCode");
            if (!IsGuid(code)) return;
            MsiTable t;
            bool upgradeRow = false;
            foreach (object[] r in c.Rows("Upgrade", out t))
                if (Upper(Ctx.Str(t, r, "UpgradeCode")) == Upper(code)) upgradeRow = true;
            bool remove = SequenceOf(c, "InstallExecuteSequence", "RemoveExistingProducts") != int.MinValue;
            if (upgradeRow && remove) return;
            c.Add("PV006", FindingSeverity.Warning, !upgradeRow ? "No Upgrade row for the UpgradeCode" : "RemoveExistingProducts is not scheduled",
                "Without an Upgrade row for its own UpgradeCode and the RemoveExistingProducts action, older versions stay installed next to this one (no major upgrade).",
                !upgradeRow ? "Upgrade" : "InstallExecuteSequence", !upgradeRow ? code : "RemoveExistingProducts");
        }

        static void Pv007(Ctx c)
        {
            int rep = SequenceOf(c, "InstallExecuteSequence", "RemoveExistingProducts");
            int fin = SequenceOf(c, "InstallExecuteSequence", "InstallFinalize");
            if (rep == int.MinValue || fin == int.MinValue || rep <= fin) return;
            c.Add("PV007", FindingSeverity.Info, "RemoveExistingProducts runs after InstallFinalize",
                "Old versions are removed only at the end of the install. Files and settings of the new version are written first and the old version's removal can undo shared parts. Consider scheduling it after InstallValidate.",
                "InstallExecuteSequence", "RemoveExistingProducts");
        }

        static int BaseType(int type) { return type & 0x3F; }

        static bool IsExeType(int type)
        {
            int b = BaseType(type);
            return b == 2 || b == 18 || b == 34 || b == 50;
        }

        static readonly string[] TempMarkers =
        {
            "[TempFolder]", "%TEMP%", "%TMP%", "[AppDataFolder]", "[LocalAppDataFolder]", "%APPDATA%", "%LOCALAPPDATA%"
        };

        static readonly string[] TempDirs = { "TempFolder", "AppDataFolder", "LocalAppDataFolder" };

        static void Pv008(Ctx c)
        {
            MsiTable t;
            foreach (object[] r in c.Rows("CustomAction", out t))
            {
                int type = Ctx.Int(t, r, "Type");
                if (!IsExeType(type)) continue;
                string src = Ctx.Str(t, r, "Source"), tgt = Ctx.Str(t, r, "Target");
                bool hit = false;
                foreach (string m in TempMarkers)
                    if (src.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0 || tgt.IndexOf(m, StringComparison.OrdinalIgnoreCase) >= 0) hit = true;
                if (BaseType(type) == 34 && Array.IndexOf(TempDirs, src) >= 0) hit = true;
                if (!hit) continue;
                c.Add("PV008", FindingSeverity.Warning, "Custom action runs a program from a temporary or user folder",
                    "Programs in the temp or user profile folders are blocked by AppLocker and WDAC, and the folder is a different one when the install runs as SYSTEM.",
                    "CustomAction", Ctx.Key(t, r));
            }
        }

        static void Pv009(Ctx c)
        {
            MsiTable t;
            foreach (object[] r in c.Rows("CustomAction", out t))
            {
                int type = Ctx.Int(t, r, "Type");
                if ((type & 0x400) == 0 || (type & 0x800) != 0) continue;
                c.Add("PV009", FindingSeverity.Warning, "Deferred custom action runs as the user",
                    "A deferred action without the no-impersonate flag (0x800) runs as the installing user, not as SYSTEM, when a user starts the install. It can fail without admin rights.",
                    "CustomAction", Ctx.Key(t, r));
            }
        }

        static void Pv010(Ctx c)
        {
            MsiTable ca, ui, ex;
            List<object[]> cas = c.Rows("CustomAction", out ca);
            if (cas.Count == 0) return;
            HashSet<string> exec = new HashSet<string>(StringComparer.Ordinal);
            foreach (object[] r in c.Rows("InstallExecuteSequence", out ex)) exec.Add(Ctx.Str(ex, r, "Action"));
            HashSet<string> actions = new HashSet<string>(StringComparer.Ordinal);
            foreach (object[] r in cas) actions.Add(Ctx.Str(ca, r, "Action"));
            foreach (object[] r in c.Rows("InstallUISequence", out ui))
            {
                string a = Ctx.Str(ui, r, "Action");
                if (!actions.Contains(a) || exec.Contains(a)) continue;
                c.Add("PV010", FindingSeverity.Warning, "Custom action only in InstallUISequence",
                    "The action runs only when the install shows a user interface. A silent install (/qn) skips it.",
                    "InstallUISequence", a);
            }
        }

        static void Pv011(Ctx c)
        {
            string[] tables = { "InstallExecuteSequence", "InstallUISequence" };
            foreach (string tn in tables)
            {
                MsiTable t;
                foreach (object[] r in c.Rows(tn, out t))
                {
                    string a = Ctx.Str(t, r, "Action");
                    if (a != "ScheduleReboot" && a != "ForceReboot") continue;
                    c.Add("PV011", FindingSeverity.Warning, a + " is in the " + tn,
                        "The device restarts during the install. Intune and ConfigMgr report this as a reboot, and a restart in the middle of a deployment can interrupt others.",
                        tn, a);
                }
            }
            string reboot = c.Prop("REBOOT");
            if (!string.IsNullOrEmpty(reboot) && reboot.StartsWith("F", StringComparison.OrdinalIgnoreCase))
                c.Add("PV011", FindingSeverity.Warning, "REBOOT is set to Force",
                    "The device restarts at the end of the install, whatever the install state.", "Property", "REBOOT");
        }

        static void Pv012(Ctx c)
        {
            if (c.Prop("ARPSYSTEMCOMPONENT") != "1") return;
            c.Add("PV012", FindingSeverity.Info, "The product is hidden in Apps (ARPSYSTEMCOMPONENT is 1)",
                "Users do not see it in Apps and Features. Detect it by its product code, not by the name of its uninstall entry.",
                "Property", "ARPSYSTEMCOMPONENT");
        }

        static bool IsGuidOrEmpty(string s) { return IsGuid(s); }

        static void Pv013(Ctx c)
        {
            MsiTable t;
            foreach (object[] r in c.Rows("Component", out t))
            {
                if (IsGuidOrEmpty(Ctx.Str(t, r, "ComponentId"))) continue;
                c.Add("PV013", FindingSeverity.Error, "Component without a ComponentId GUID",
                    "Windows Installer cannot track, repair or remove the files of a component that has no ComponentId.",
                    "Component", Ctx.Key(t, r));
            }
        }

        static void Pv014(Ctx c)
        {
            MsiTable t;
            Dictionary<string, List<string>> ids = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            List<string> order = new List<string>();
            foreach (object[] r in c.Rows("Component", out t))
            {
                string id = Upper(Ctx.Str(t, r, "ComponentId"));
                if (id.Length == 0) continue;
                List<string> l;
                if (!ids.TryGetValue(id, out l)) { l = new List<string>(); ids[id] = l; order.Add(id); }
                l.Add(Ctx.Key(t, r));
            }
            foreach (string id in order)
            {
                if (ids[id].Count < 2) continue;
                c.Add("PV014", FindingSeverity.Error, "The same ComponentId is used by " + ids[id].Count + " components",
                    "A ComponentId must belong to one component. With a shared id, Windows Installer counts them as one, and removing one can delete files of the other. Components: " + string.Join(", ", ids[id].ToArray()) + ".",
                    "Component", string.Join(", ", ids[id].ToArray()));
            }
        }

        static void Pv015(Ctx c)
        {
            MsiTable t;
            foreach (object[] r in c.Rows("Component", out t))
            {
                if (Ctx.Str(t, r, "KeyPath").Length > 0) continue;
                c.Add("PV015", FindingSeverity.Warning, "Component without a KeyPath",
                    "Without a KeyPath, Windows Installer uses the component's directory as the key and cannot tell reliably whether it is installed.",
                    "Component", Ctx.Key(t, r));
            }
        }

        static void Pv016(Ctx c)
        {
            SummaryInfo s = c.Source.Summary();
            string template = s == null ? "" : (s.Template ?? "");
            string platform = template.Split(';')[0].Trim();
            bool is64 = platform.IndexOf("64", StringComparison.OrdinalIgnoreCase) >= 0;
            MsiTable t;
            int comps = 0, c64 = 0;
            foreach (object[] r in c.Rows("Component", out t))
            {
                comps++;
                if ((Ctx.Int(t, r, "Attributes") & 256) != 0) c64++;
            }
            if (comps == 0) return;
            if (!is64 && c64 > 0)
                c.Add("PV016", FindingSeverity.Error, "The package is 32-bit but " + c64 + " components are 64-bit",
                    "The platform in the summary information is " + (platform.Length == 0 ? "Intel" : platform) + ", but some components have the 64-bit attribute. The install fails or puts the files in the wrong place. Set the platform to x64.",
                    "_SummaryInformation", "Template");
            else if (is64 && c64 == 0)
                c.Add("PV016", FindingSeverity.Error, "The package is 64-bit but no component is 64-bit",
                    "The platform in the summary information is " + platform + ", but no component has the 64-bit attribute. Files go to the 32-bit locations of a 64-bit package.",
                    "_SummaryInformation", "Template");
        }

        static void Pv017(Ctx c)
        {
            MsiTable m;
            List<object[]> media = c.Rows("Media", out m);
            if (media.Count == 0) return;
            MsiTable st;
            HashSet<string> streams = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object[] r in c.Rows("_Streams", out st)) streams.Add(Ctx.Str(st, r, "Name"));
            foreach (object[] r in media)
            {
                string cab = Ctx.Str(m, r, "Cabinet");
                if (!cab.StartsWith("#", StringComparison.Ordinal)) continue;
                if (streams.Contains(cab.Substring(1))) continue;
                c.Add("PV017", FindingSeverity.Error, "The embedded cabinet " + cab.Substring(1) + " is not in the package",
                    "The Media table points to a cabinet inside the MSI, but there is no stream with that name. The install fails with missing files.",
                    "Media", Ctx.Key(m, r));
            }
        }

        static void Pv018(Ctx c)
        {
            MsiTable t;
            foreach (object[] r in c.Rows("CustomAction", out t))
            {
                int b = BaseType(Ctx.Int(t, r, "Type"));
                if (b != 7 && b != 23 && b != 39) continue;
                c.Add("PV018", FindingSeverity.Warning, "Nested installation custom action",
                    "Starting another MSI from inside an install is not supported by Windows Installer. Use a chained setup, or two deployments with a dependency.",
                    "CustomAction", Ctx.Key(t, r));
            }
        }

        static void Pv019(Ctx c)
        {
            MsiTable t;
            foreach (object[] r in c.Rows("LaunchCondition", out t))
                c.Add("PV019", FindingSeverity.Info, "Launch condition: " + Ctx.Str(t, r, "Description"),
                    "If this condition is false, a silent install ends with exit code 1603 and the message is not shown. Condition: " + Ctx.Str(t, r, "Condition"),
                    "LaunchCondition", Ctx.Key(t, r));
        }

        static void Pv020(Ctx c)
        {
            MsiTable si, sc;
            List<object[]> installs = c.Rows("ServiceInstall", out si);
            if (installs.Count == 0) return;
            List<object[]> controls = c.Rows("ServiceControl", out sc);
            foreach (object[] r in installs)
            {
                string name = Ctx.Str(si, r, "Name");
                bool removes = false;
                foreach (object[] k in controls)
                    if (Ctx.Str(sc, k, "Name") == name && (Ctx.Int(sc, k, "Event") & 0x80) != 0) removes = true;
                if (removes) continue;
                c.Add("PV020", FindingSeverity.Warning, "Service " + name + " is not removed on uninstall",
                    "There is no ServiceControl row that deletes the service when the product is uninstalled. The service stays behind.",
                    "ServiceInstall", Ctx.Key(si, r));
            }
        }

        static void Pv021(Ctx c)
        {
            string[] names = { "Manufacturer", "ProductName" };
            foreach (string n in names)
            {
                if (!string.IsNullOrEmpty(c.Prop(n))) continue;
                c.Add("PV021", FindingSeverity.Warning, n + " is missing",
                    "The field is empty in Apps and Features and in Intune.", "Property", n);
            }
        }

        static void Pv022(Ctx c)
        {
            MsiTable t;
            if (c.Rows("File", out t).Count == 0) return;
            if (c.Prop("MSIRESTARTMANAGERCONTROL") != null) return;
            c.Add("PV022", FindingSeverity.Info, "MSIRESTARTMANAGERCONTROL is not set",
                "When files are in use the Restart Manager can ask to close programs or ask for a restart. For a silent install consider MSIRESTARTMANAGERCONTROL=Disable and a REBOOT=ReallySuppress command line.",
                "Property", "MSIRESTARTMANAGERCONTROL");
        }
    }
}
