namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using System.Text.RegularExpressions;

    public enum InstalledScope { Machine, User }

    // One entry of the Uninstall key (Programs and Features).
    public sealed class InstalledApp
    {
        public string Name, Version, Publisher, ProductCode, KeyName, KeyPath;
        public InstalledScope Scope = InstalledScope.Machine;
        public bool View32;
        public string UserSid;
        public string UninstallString, QuietUninstallString, InstallLocation, InstallDate, DisplayIcon;
        public long EstimatedSizeKB;
        public bool IsMsi, SystemComponent, IsUpdate;
        // null for this PC
        public string Computer;

        public string ScopeText { get { return Scope == InstalledScope.Machine ? "Machine" : "User"; } }
    }

    public static class InstalledAppsReader
    {
        // The values the list needs. A remote reader fetches only these.
        public static readonly string[] ValueNames =
        {
            "DisplayName", "DisplayVersion", "Publisher", "UninstallString", "QuietUninstallString", "InstallLocation", "InstallDate",
            "EstimatedSize", "DisplayIcon", "WindowsInstaller", "SystemComponent", "ParentKeyName", "ReleaseType"
        };

        static readonly Regex GuidKey = new Regex(@"^\{[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}\}$", RegexOptions.Compiled);
        static readonly Regex UserSid = new Regex(@"^S-1-5-21-[0-9-]+$", RegexOptions.Compiled);

        public static bool IsGuid(string s)
        {
            return s != null && GuidKey.IsMatch(s);
        }

        // allUsers: the loaded profiles of the users (HKU). Otherwise this PC reads HKCU and another PC only the machine keys.
        public static List<InstalledApp> Read(IRegReader reg, bool allUsers, List<string> problems)
        {
            List<InstalledApp> apps = new List<InstalledApp>();
            if (problems == null) problems = new List<string>();
            IValueFilter filter = reg as IValueFilter;
            if (filter != null) filter.Limit(ValueNames);
            try
            {
                bool wmi = reg is WmiRegReader;
                string pc = reg.Computer ?? "this PC";
                string path = RegPaths.Uninstall;
                ReadKey(reg, apps, problems, RegHive.LocalMachine, path, false, InstalledScope.Machine, null, "HKLM 64-bit", pc, wmi);
                ReadKey(reg, apps, problems, RegHive.LocalMachine, path, true, InstalledScope.Machine, null, "HKLM 32-bit", pc, wmi);
                bool local = reg.Computer == null;
                if (local && !allUsers)
                {
                    ReadKey(reg, apps, problems, RegHive.CurrentUser, path, false, InstalledScope.User, CurrentSid(), "HKCU", pc, wmi);
                }
                else if (allUsers)
                {
                    string[] sids = null;
                    try { sids = reg.SubKeys(RegHive.Users, "", false); }
                    catch (Exception ex) { AddProblem(problems, "HKU: " + RegReadErrors.Explain(ex, pc, wmi)); }
                    if (sids != null)
                    {
                        foreach (string sid in sids)
                        {
                            if (!UserSid.IsMatch(sid)) continue;
                            ReadKey(reg, apps, problems, RegHive.Users, sid + "\\" + path, false, InstalledScope.User, sid, "HKU " + sid, pc, wmi);
                        }
                    }
                }
            }
            finally
            {
                if (filter != null) filter.Limit(null);
            }
            apps.Sort(delegate (InstalledApp a, InstalledApp b)
            {
                int c = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
                if (c != 0) return c;
                return string.Compare(a.Version, b.Version, StringComparison.OrdinalIgnoreCase);
            });
            return apps;
        }

        static string CurrentSid()
        {
            try
            {
                System.Security.Principal.WindowsIdentity id = System.Security.Principal.WindowsIdentity.GetCurrent();
                return id != null && id.User != null ? id.User.Value : null;
            }
            catch (Exception) { return null; }
        }

        static void AddProblem(List<string> problems, string text)
        {
            if (!problems.Contains(text)) problems.Add(text);
        }

        static void ReadKey(IRegReader reg, List<InstalledApp> apps, List<string> problems, RegHive hive, string path, bool view32,
            InstalledScope scope, string sid, string label, string pc, bool wmi)
        {
            string[] names;
            try { names = reg.SubKeys(hive, path, view32); }
            catch (Exception ex)
            {
                AddProblem(problems, label + ": " + RegReadErrors.Explain(ex, pc, wmi));
                return;
            }
            if (names == null) return;
            foreach (string name in names)
            {
                try
                {
                    Dictionary<string, object> v = reg.Values(hive, path + "\\" + name, view32);
                    if (v == null) continue;
                    InstalledApp a = Build(v, name, hive, sid, view32, scope, reg.Computer);
                    if (a != null) apps.Add(a);
                }
                catch (Exception ex)
                {
                    AddProblem(problems, label + "\\" + name + ": " + RegReadErrors.Explain(ex, pc, wmi));
                }
            }
        }

        // null when the key has no usable DisplayName.
        public static InstalledApp Build(Dictionary<string, object> v, string keyName, RegHive hive, string sid, bool view32, InstalledScope scope, string computer)
        {
            string name = Str(v, "DisplayName");
            if (string.IsNullOrEmpty(name)) return null;
            InstalledApp a = new InstalledApp();
            a.Name = name;
            a.Version = Str(v, "DisplayVersion");
            a.Publisher = Str(v, "Publisher");
            a.KeyName = keyName;
            a.Scope = scope;
            a.View32 = view32;
            a.UserSid = sid;
            a.Computer = computer;
            a.UninstallString = Str(v, "UninstallString");
            a.QuietUninstallString = Str(v, "QuietUninstallString");
            a.InstallLocation = Str(v, "InstallLocation");
            a.DisplayIcon = Str(v, "DisplayIcon");
            a.InstallDate = Date(Str(v, "InstallDate"));
            a.EstimatedSizeKB = Num(v, "EstimatedSize");
            a.SystemComponent = Num(v, "SystemComponent") == 1;
            bool wi = Num(v, "WindowsInstaller") == 1;
            bool guid = IsGuid(keyName);
            a.IsMsi = wi || (guid && a.UninstallString != null && a.UninstallString.IndexOf("msiexec", StringComparison.OrdinalIgnoreCase) >= 0);
            if (a.IsMsi && guid) a.ProductCode = keyName.ToUpperInvariant();
            string parent = Str(v, "ParentKeyName");
            string release = Str(v, "ReleaseType");
            a.IsUpdate = !string.IsNullOrEmpty(parent) || IsUpdateRelease(release);
            string root = hive == RegHive.LocalMachine ? "HKEY_LOCAL_MACHINE\\" + RegPaths.Uninstall
                : hive == RegHive.CurrentUser ? "HKEY_CURRENT_USER\\" + RegPaths.Uninstall
                : "HKEY_USERS\\" + sid + "\\" + RegPaths.Uninstall;
            a.KeyPath = root + "\\" + keyName;
            return a;
        }

        static bool IsUpdateRelease(string r)
        {
            if (string.IsNullOrEmpty(r)) return false;
            return r.Equals("Security Update", StringComparison.OrdinalIgnoreCase) || r.Equals("Update Rollup", StringComparison.OrdinalIgnoreCase)
                || r.Equals("Hotfix", StringComparison.OrdinalIgnoreCase) || r.Equals("Update", StringComparison.OrdinalIgnoreCase)
                || r.Equals("Critical Update", StringComparison.OrdinalIgnoreCase) || r.Equals("Service Pack", StringComparison.OrdinalIgnoreCase);
        }

        static string Str(Dictionary<string, object> v, string name)
        {
            object o;
            if (!v.TryGetValue(name, out o) || o == null) return null;
            string s = o as string;
            if (s == null)
            {
                if (o is int || o is long) s = Convert.ToString(o, CultureInfo.InvariantCulture);
                else return null;
            }
            s = s.Trim();
            return s.Length == 0 ? null : s;
        }

        static long Num(Dictionary<string, object> v, string name)
        {
            object o;
            if (!v.TryGetValue(name, out o) || o == null) return 0;
            if (o is int) return (int)o < 0 ? 0 : (int)o;
            if (o is long) return (long)o < 0 ? 0 : (long)o;
            long n;
            string s = o as string;
            if (s != null && long.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n) && n >= 0) return n;
            return 0;
        }

        // yyyyMMdd becomes yyyy-MM-dd; anything else is kept as it is.
        static string Date(string s)
        {
            if (s == null) return null;
            DateTime d;
            if (s.Length == 8 && DateTime.TryParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out d))
                return d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            return s;
        }

        public static readonly string[] CsvColumns =
        {
            "Name", "Version", "Publisher", "Scope", "32-bit", "Product code", "Install date", "Size (KB)", "Install location",
            "Uninstall string", "Quiet uninstall string", "Display icon", "Key", "User SID", "MSI", "System component", "Update", "Computer"
        };

        public static string Csv(IList<InstalledApp> apps, string sep)
        {
            if (string.IsNullOrEmpty(sep)) sep = ",";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < CsvColumns.Length; i++)
            {
                if (i > 0) sb.Append(sep);
                sb.Append(SafeIo.CsvCell(CsvColumns[i], sep));
            }
            sb.Append("\r\n");
            foreach (InstalledApp a in apps)
            {
                string[] cells =
                {
                    a.Name, a.Version, a.Publisher, a.ScopeText, a.View32 ? "yes" : "no", a.ProductCode, a.InstallDate,
                    a.EstimatedSizeKB > 0 ? a.EstimatedSizeKB.ToString(CultureInfo.InvariantCulture) : "", a.InstallLocation,
                    a.UninstallString, a.QuietUninstallString, a.DisplayIcon, a.KeyPath, a.UserSid, a.IsMsi ? "yes" : "no",
                    a.SystemComponent ? "yes" : "no", a.IsUpdate ? "yes" : "no", a.Computer
                };
                for (int i = 0; i < cells.Length; i++)
                {
                    if (i > 0) sb.Append(sep);
                    sb.Append(SafeIo.CsvCell(cells[i], sep));
                }
                sb.Append("\r\n");
            }
            return sb.ToString();
        }

        // UTF-8 with a byte order mark, so Excel reads the letters right.
        public static void ExportCsv(string path, IList<InstalledApp> apps, string sep)
        {
            byte[] body = new UTF8Encoding(false).GetBytes(Csv(apps, sep));
            byte[] all = new byte[body.Length + 3];
            all[0] = 0xEF;
            all[1] = 0xBB;
            all[2] = 0xBF;
            Array.Copy(body, 0, all, 3, body.Length);
            SafeIo.WriteAtomic(path, all);
        }
    }
}
