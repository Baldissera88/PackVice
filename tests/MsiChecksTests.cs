namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    public static class MsiChecksTests
    {
        public static void Run()
        {
            CleanMsi();
            Pv001to005();
            Pv006to012();
            Pv013to022();
            Severities();
            BrokenTable();
            RealMsi();
        }

        static bool Has(List<MsiFinding> l, string id)
        {
            foreach (MsiFinding f in l) if (f.Id == id) return true;
            return false;
        }

        static List<MsiFinding> Check(FakeMsi m) { return MsiChecks.Run(m); }

        static void Triggers(string id, FakeMsi m, string what)
        {
            T.Check(Has(Check(m), id), id + ": " + what);
        }

        static string Names(List<MsiFinding> l)
        {
            List<string> s = new List<string>();
            foreach (MsiFinding f in l) s.Add(f.Id + " " + f.Title);
            return string.Join("; ", s.ToArray());
        }

        static void CleanMsi()
        {
            List<MsiFinding> l = Check(FakeMsi.Clean());
            T.Check(l.Count == 0, "clean MSI triggers nothing, got: " + Names(l));
        }

        static void Pv001to005()
        {
            FakeMsi m = FakeMsi.Clean();
            m.RemoveProp("ProductCode");
            Triggers("PV001", m, "ProductCode missing");
            m = FakeMsi.Clean();
            m.RemoveProp("ProductCode").Prop("ProductCode", "not-a-guid");
            Triggers("PV001", m, "ProductCode not a GUID");

            m = FakeMsi.Clean();
            m.RemoveProp("UpgradeCode");
            Triggers("PV002", m, "UpgradeCode missing");

            foreach (string v in new string[] { "x.y.z", "300.1.1", "1.2.70000", "1", "1.2.3.x" })
            {
                m = FakeMsi.Clean();
                m.RemoveProp("ProductVersion").Prop("ProductVersion", v);
                Triggers("PV003", m, "ProductVersion " + v);
            }
            m = FakeMsi.Clean();
            m.RemoveProp("ProductVersion");
            Triggers("PV003", m, "ProductVersion missing");
            m = FakeMsi.Clean();
            m.RemoveProp("ProductVersion").Prop("ProductVersion", "255.255.65535");
            T.Check(!Has(Check(m), "PV003"), "PV003: the largest valid version is fine");

            m = FakeMsi.Clean();
            m.RemoveProp("ProductVersion").Prop("ProductVersion", "1.2.3.4");
            Triggers("PV004", m, "fourth version part");
            T.Check(!Has(Check(m), "PV003"), "PV003: a fourth part is not an error");

            m = FakeMsi.Clean();
            m.RemoveProp("ALLUSERS");
            Triggers("PV005", m, "ALLUSERS not set");
            m = FakeMsi.Clean();
            m.RemoveProp("ALLUSERS").Prop("ALLUSERS", "2");
            Triggers("PV005", m, "ALLUSERS is 2");
        }

        static void Pv006to012()
        {
            FakeMsi m = FakeMsi.Clean();
            m.Data["Upgrade"].Rows.Clear();
            Triggers("PV006", m, "no Upgrade row");
            m = FakeMsi.Clean();
            m.Data["InstallExecuteSequence"].Rows.RemoveAll(delegate (object[] r) { return (string)r[0] == "RemoveExistingProducts"; });
            Triggers("PV006", m, "no RemoveExistingProducts");

            m = FakeMsi.Clean();
            m.Data["InstallExecuteSequence"].Rows.RemoveAll(delegate (object[] r) { return (string)r[0] == "RemoveExistingProducts"; });
            m.Row("InstallExecuteSequence", "RemoveExistingProducts", null, 6700);
            Triggers("PV007", m, "RemoveExistingProducts after InstallFinalize");
            T.Check(!Has(Check(m), "PV006"), "PV006: not raised when the action is there");

            string[] bad = { "[TempFolder]setup.exe", "%TEMP%\\run.exe", "[AppDataFolder]x\\a.exe /s", "[LocalAppDataFolder]a.exe" };
            foreach (string target in bad)
            {
                m = FakeMsi.Clean();
                m.Row("CustomAction", "RunIt", 50, "SETUPEXE", target);
                Triggers("PV008", m, "EXE from " + target);
            }
            m = FakeMsi.Clean();
            m.Row("CustomAction", "RunIt", 34, "TempFolder", "run.exe");
            Triggers("PV008", m, "EXE in a temp directory id");
            m = FakeMsi.Clean();
            m.Row("CustomAction", "RunIt", 50, "SETUPEXE", "[INSTALLDIR]run.exe");
            T.Check(!Has(Check(m), "PV008"), "PV008: not raised for a program in the install folder");

            m = FakeMsi.Clean();
            m.Row("CustomAction", "Deferred", 1025, "Helper", "Run");        // DLL, in script, impersonated
            Triggers("PV009", m, "deferred action without no-impersonate");
            m = FakeMsi.Clean();
            m.Row("CustomAction", "Deferred", 3073, "Helper", "Run");        // plus 0x800
            T.Check(!Has(Check(m), "PV009"), "PV009: not raised with no-impersonate");

            m = FakeMsi.Clean();
            m.Row("CustomAction", "ShowMsg", 1, "Helper", "Run");
            m.Row("InstallUISequence", "ShowMsg", null, 1010);
            Triggers("PV010", m, "action only in the UI sequence");
            m = FakeMsi.Clean();
            m.Row("CustomAction", "ShowMsg", 1, "Helper", "Run");
            m.Row("InstallUISequence", "ShowMsg", null, 1010);
            m.Row("InstallExecuteSequence", "ShowMsg", null, 1011);
            T.Check(!Has(Check(m), "PV010"), "PV010: not raised when the action is also in the execute sequence");

            m = FakeMsi.Clean();
            m.Row("InstallExecuteSequence", "ForceReboot", null, 6500);
            Triggers("PV011", m, "ForceReboot");
            m = FakeMsi.Clean();
            m.Row("InstallExecuteSequence", "ScheduleReboot", null, 6500);
            Triggers("PV011", m, "ScheduleReboot");
            m = FakeMsi.Clean();
            m.Prop("REBOOT", "Force");
            Triggers("PV011", m, "REBOOT=Force");
            m = FakeMsi.Clean();
            m.Prop("REBOOT", "ReallySuppress");
            T.Check(!Has(Check(m), "PV011"), "PV011: not raised for ReallySuppress");

            m = FakeMsi.Clean();
            m.Prop("ARPSYSTEMCOMPONENT", "1");
            Triggers("PV012", m, "ARPSYSTEMCOMPONENT");
        }

        static void Pv013to022()
        {
            FakeMsi m = FakeMsi.Clean();
            m.Data["Component"].Rows[0][1] = null;
            Triggers("PV013", m, "component without ComponentId");

            m = FakeMsi.Clean();
            m.Data["Component"].Rows[1][1] = m.Data["Component"].Rows[0][1];
            Triggers("PV014", m, "same ComponentId twice");
            T.Check(!Has(Check(m), "PV013"), "PV013: not raised for a valid duplicate id");

            m = FakeMsi.Clean();
            m.Data["Component"].Rows[0][5] = null;
            Triggers("PV015", m, "component without KeyPath");

            m = FakeMsi.Clean();
            m.Info.Template = "Intel;1033";
            Triggers("PV016", m, "Intel package with 64-bit components");
            m = FakeMsi.Clean();
            foreach (object[] r in m.Data["Component"].Rows) r[3] = 0;
            Triggers("PV016", m, "x64 package without 64-bit components");

            m = FakeMsi.Clean();
            m.Data["_Streams"].Rows.Clear();
            Triggers("PV017", m, "cabinet not in _Streams");

            foreach (int type in new int[] { 7, 23, 39 })
            {
                m = FakeMsi.Clean();
                m.Row("CustomAction", "Nested", type, "Inner", "");
                Triggers("PV018", m, "nested install type " + type);
            }

            m = FakeMsi.Clean();
            m.AddTable("LaunchCondition", "*Condition:s255", "Description:l255");
            m.Row("LaunchCondition", "VersionNT >= 603", "Needs Windows 8.1 or later");
            Triggers("PV019", m, "launch condition");

            m = FakeMsi.Clean();
            m.AddTable("ServiceInstall", "*ServiceInstall:s72", "Name:s255", "DisplayName:L255", "ServiceType:i4", "StartType:i4", "ErrorControl:i4", "Component_:s72");
            m.Row("ServiceInstall", "SI1", "SampleSync", "Sample Sync", 16, 2, 1, "C_Main");
            Triggers("PV020", m, "service without ServiceControl");
            m.AddTable("ServiceControl", "*ServiceControl:s72", "Name:l255", "Event:i2", "Arguments:L255", "Wait:I2", "Component_:s72");
            m.Row("ServiceControl", "SC1", "SampleSync", 2, null, 1, "C_Main");
            Triggers("PV020", m, "service control that only stops it");
            m.Data["ServiceControl"].Rows.Clear();
            m.Row("ServiceControl", "SC1", "SampleSync", 0x82, null, 1, "C_Main");
            T.Check(!Has(Check(m), "PV020"), "PV020: not raised when the service is deleted on uninstall");

            m = FakeMsi.Clean();
            m.RemoveProp("Manufacturer");
            Triggers("PV021", m, "Manufacturer missing");
            m = FakeMsi.Clean();
            m.RemoveProp("ProductName");
            Triggers("PV021", m, "ProductName missing");

            m = FakeMsi.Clean();
            m.RemoveProp("MSIRESTARTMANAGERCONTROL");
            Triggers("PV022", m, "no MSIRESTARTMANAGERCONTROL");
        }

        static void Severities()
        {
            FakeMsi m = FakeMsi.Clean();
            m.RemoveProp("ProductCode");
            m.RemoveProp("ALLUSERS");
            m.Prop("ARPSYSTEMCOMPONENT", "1");
            List<MsiFinding> l = Check(m);
            T.Equal(1, MsiChecks.Count(l, FindingSeverity.Error), "severity: one error");
            T.Equal(1, MsiChecks.Count(l, FindingSeverity.Warning), "severity: one warning");
            T.Equal(1, MsiChecks.Count(l, FindingSeverity.Info), "severity: one info");
            foreach (MsiFinding f in l)
                T.Check(f.Title.Length > 0 && f.Explanation.Length > 0 && f.Id.StartsWith("PV"), "severity: finding " + f.Id + " has text");
        }

        // A table that cannot be read must not stop the other checks
        sealed class Throwing : IMsiSource
        {
            readonly FakeMsi inner = FakeMsi.Clean();
            public string Path { get { return "x.msi"; } }
            public List<string> Tables() { return inner.Tables(); }
            public MsiTable Load(string table)
            {
                if (table == "CustomAction") throw new InvalidOperationException("damaged table");
                return inner.Load(table);
            }
            public SummaryInfo Summary() { return inner.Summary(); }
            public string StreamHash(string table, object[] row, int column) { return null; }
            public void Dispose() { }
        }

        static void BrokenTable()
        {
            List<MsiFinding> l = MsiChecks.Run(new Throwing());
            T.Check(Has(l, "PV008") && Has(l, "PV009"), "broken table: the checks that read it report that they could not run");
            T.Check(!Has(l, "PV001") && !Has(l, "PV013"), "broken table: the other checks still run");
        }

        static void RealMsi()
        {
            if (!MsiTools.HaveMsiTools) { T.Skip("checks on an MSI built with msitools"); return; }
            string dir = MsiTools.TempDir();
            try
            {
                string src = Path.Combine(dir, "src");
                Directory.CreateDirectory(src);
                File.WriteAllText(Path.Combine(src, "app.exe"), "MZ example");
                string msi = MsiTools.BuildDemoMsi(src, Path.Combine(dir, "demo.msi"), false);
                using (MsitoolsSource s = new MsitoolsSource(msi))
                {
                    List<MsiFinding> l = MsiChecks.Run(s);
                    T.Check(!Has(l, "PV001") && !Has(l, "PV002") && !Has(l, "PV003") && !Has(l, "PV013") && !Has(l, "PV017"),
                        "real msi: a package from the builder has no basic errors, got: " + Names(l));
                    T.Check(!Has(l, "PV009") && !Has(l, "PV008"), "real msi: no custom action findings for a plain package");
                }
            }
            finally { MsiTools.Cleanup(dir); }
        }
    }
}
