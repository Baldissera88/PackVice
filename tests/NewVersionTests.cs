namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    public static class NewVersionTests
    {
        static LibraryApp MsiApp()
        {
            LibraryStore s = new LibraryStore(Path.Combine(Path.GetTempPath(), "pv-unused"));
            LibraryApp app = s.FromPackage(LibraryTests.Sample("4.2.0"));
            app.IntuneAppId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
            app.Versions[0].SourceFolder = "C:\\Packages\\Example Notes\\4.2.0";
            return app;
        }

        static AppPackage MsiGuess(string version, string code)
        {
            AppPackage g = new AppPackage();
            g.IsMsi = true;
            g.Version = version;
            g.ProductCode = code;
            g.UpgradeCode = "{BBBBAAAA-1111-4222-8333-444455556666}";
            g.InstallCommand = "msiexec /i \"x.msi\" /qn /norestart";
            return g;
        }

        static LibraryApp ExeApp()
        {
            AppPackage p = new AppPackage();
            p.Name = "Sample Sync";
            p.Publisher = "Example Software";
            p.Version = "2.1.0";
            p.SetupFile = "SampleSync-2.1.0.exe";
            p.InstallCommand = "SampleSync-2.1.0.exe /S";
            p.UninstallCommand = "\"C:\\Program Files\\Sample Sync\\uninstall.exe\" /S";
            AppRule file = new AppRule();
            file.Kind = RuleKind.File;
            file.Path = "C:\\Program Files\\Sample Sync";
            file.FileOrFolder = "sync.exe";
            file.FileCheck = FileCheck.Version;
            file.Op = CompareOp.GreaterThanOrEqual;
            file.Value = "2.1.0";
            p.Detection.Add(file);
            AppRule reg = new AppRule();
            reg.Kind = RuleKind.Registry;
            reg.KeyPath = "HKEY_LOCAL_MACHINE\\SOFTWARE\\Example Software\\Sample Sync";
            reg.RegistryCheck = RegistryCheck.Exists;
            p.Detection.Add(reg);
            AppRule reqScript = new AppRule();
            reqScript.Kind = RuleKind.Script;
            reqScript.ScriptText = "Write-Output 'ok'";
            p.Requirements.Add(reqScript);
            p.Assignments.Add(new AppAssignment());
            LibraryStore s = new LibraryStore(Path.Combine(Path.GetTempPath(), "pv-unused"));
            return s.FromPackage(p);
        }

        public static void Run()
        {
            MsiToMsi();
            ExeToExe();
            ScriptRule();
            Versions();
            Paths();
        }

        static void MsiToMsi()
        {
            LibraryApp app = MsiApp();
            string path = Path.Combine(Path.Combine(Path.GetTempPath(), "pv-new"), "ExampleNotes-4.3.0.msi");
            NewVersionPlan plan = NewVersionPlanner.Plan(app, path, MsiGuess("4.3.0", "{7A7A7A7A-1111-4222-8333-444455556666}"));
            AppPackage p = plan.Package;
            T.Equal("4.3.0", p.Version, "msi: new version");
            T.Equal("4.2.0", plan.OldVersion, "msi: old version");
            T.Equal("4.3.0", plan.NewVersion, "msi: plan version");
            T.Equal("ExampleNotes-4.3.0.msi", p.SetupFile, "msi: setup file");
            T.Equal(Path.GetDirectoryName(path), p.SourceFolder, "msi: source folder");
            T.Equal("msiexec /i \"ExampleNotes-4.3.0.msi\" /qn /norestart", p.InstallCommand, "msi: install command has the new file");
            T.Equal("msiexec /x {7A7A7A7A-1111-4222-8333-444455556666} /qn /norestart", p.UninstallCommand, "msi: uninstall command has the new code");
            T.Equal("{7A7A7A7A-1111-4222-8333-444455556666}", p.ProductCode, "msi: product code");
            T.Equal("{BBBBAAAA-1111-4222-8333-444455556666}", p.UpgradeCode, "msi: upgrade code");
            T.Equal(1, p.Detection.Count, "msi: detection count");
            T.Equal("{7A7A7A7A-1111-4222-8333-444455556666}", p.Detection[0].ProductCode, "msi: detection rule has the new code");
            T.Equal("{6F1C2B3A-1111-4222-8333-444455556666}", app.Versions[0].Detection[0].ProductCode, "msi: the library app is not changed");
            T.Equal(app.Id, p.LibraryAppId, "msi: library app id");
            T.Equal("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee", p.IntuneAppId, "msi: Intune app id for update or supersede");
            T.Equal(InstallContext.User, p.Context, "msi: template context carries over");
            T.Equal(1, p.Requirements.Count, "msi: requirements carry over");
            T.Equal(1, p.Assignments.Count, "msi: assignments carry over");
            T.Equal(6, p.ReturnCodes.Count, "msi: return codes carry over");
            T.Check(p.IntuneWinPath == null, "msi: the old build is not carried over");
            T.Check(plan.Changes.Exists(delegate (string c) { return c.StartsWith("Version: 4.2.0 to 4.3.0", StringComparison.Ordinal); }), "msi: version change listed");
            T.Check(plan.Changes.Exists(delegate (string c) { return c.StartsWith("Product code: ", StringComparison.Ordinal); }), "msi: product code change listed");
            T.Check(plan.Changes.Exists(delegate (string c) { return c.StartsWith("Setup file: ExampleNotes-4.2.0.msi to ExampleNotes-4.3.0.msi", StringComparison.Ordinal); }), "msi: setup file change listed");
            T.Equal(0, plan.Warnings.Count, "msi: no warnings: " + string.Join(" | ", plan.Warnings.ToArray()));
        }

        static void ExeToExe()
        {
            LibraryApp app = ExeApp();
            string path = Path.Combine(Path.Combine(Path.GetTempPath(), "pv-new"), "SampleSync-2.2.0.exe");
            AppPackage g = new AppPackage();
            g.Version = "2.2.0";
            NewVersionPlan plan = NewVersionPlanner.Plan(app, path, g);
            AppPackage p = plan.Package;
            T.Equal("SampleSync-2.2.0.exe /S", p.InstallCommand, "exe: file name in the install command");
            T.Equal("\"C:\\Program Files\\Sample Sync\\uninstall.exe\" /S", p.UninstallCommand, "exe: uninstall command stays");
            T.Equal("2.2.0", p.Version, "exe: version");
            T.Equal("2.2.0", p.Detection[0].Value, "exe: version rule value");
            T.Equal(CompareOp.GreaterThanOrEqual, p.Detection[0].Op, "exe: version rule operator stays");
            T.Equal(RuleKind.Registry, p.Detection[1].Kind, "exe: other rules stay");
            T.Check(!p.IsMsi, "exe: not an msi");
            T.Equal(0, plan.Warnings.Count, "exe: no warnings: " + string.Join(" | ", plan.Warnings.ToArray()));
            T.Equal("2.1.0", app.Versions[0].Detection[0].Value, "exe: the library app is not changed");

            // the setup file keeps its name: only the version rule changes
            string same = Path.Combine(Path.Combine(Path.GetTempPath(), "pv-new"), "SampleSync-2.1.0.exe");
            plan = NewVersionPlanner.Plan(app, same, g);
            T.Equal("SampleSync-2.1.0.exe /S", plan.Package.InstallCommand, "exe: same name keeps the command");
        }

        static void ScriptRule()
        {
            LibraryApp app = ExeApp();
            AppRule script = new AppRule();
            script.Kind = RuleKind.Script;
            script.ScriptText = "if ((Get-Item 'C:\\Program Files\\Sample Sync\\sync.exe').VersionInfo.FileVersion -eq '2.1.0') { Write-Output 'yes' }";
            app.Versions[0].Detection.Add(script);
            AppRule pathRule = new AppRule();
            pathRule.Kind = RuleKind.File;
            pathRule.Path = "C:\\Program Files\\Sample Sync 2.1.0";
            pathRule.FileOrFolder = "sync.exe";
            app.Versions[0].Detection.Add(pathRule);
            AppPackage g = new AppPackage();
            g.Version = "2.2.0";
            NewVersionPlan plan = NewVersionPlanner.Plan(app, Path.Combine(Path.GetTempPath(), "SampleSync-2.2.0.exe"), g);
            T.Check(plan.Warnings.Exists(delegate (string w) { return w.Contains("script contains the old version 2.1.0"); }), "a script rule with the old version warns: " + string.Join(" | ", plan.Warnings.ToArray()));
            T.Check(plan.Warnings.Exists(delegate (string w) { return w.Contains("path") && w.Contains("2.1.0"); }), "a rule path with the old version warns");
            T.Equal(script.ScriptText, plan.Package.Detection[2].ScriptText, "the script text is not changed");
        }

        static void Versions()
        {
            LibraryApp app = ExeApp();
            string path = Path.Combine(Path.GetTempPath(), "SampleSync-2.0.0.exe");
            AppPackage g = new AppPackage();
            g.Version = "2.0.0";
            NewVersionPlan plan = NewVersionPlanner.Plan(app, path, g);
            T.Check(plan.Warnings.Exists(delegate (string w) { return w.Contains("is not higher"); }), "a lower version warns");
            T.Equal("2.0.0", plan.Package.Version, "a lower version is still the version of the file");

            plan = NewVersionPlanner.Plan(app, path, new AppPackage());
            T.Check(plan.Package.Version == null, "a missing version is left empty");
            T.Check(plan.Warnings.Exists(delegate (string w) { return w.Contains("Type the version"); }), "a missing version asks for it");

            plan = NewVersionPlanner.Plan(app, path, null);
            T.Check(plan.Warnings.Exists(delegate (string w) { return w.Contains("could not be read"); }), "an unreadable file warns");
            T.Check(plan.Package.Version == null, "no guess, no version");

            LibraryApp empty = ExeApp();
            empty.Versions.Clear();
            plan = NewVersionPlanner.Plan(empty, path, g);
            T.Check(plan.Warnings.Exists(delegate (string w) { return w.Contains("no version yet"); }), "an app without versions warns");
            T.Equal("2.0.0", plan.Package.Version, "an app without versions takes the guessed version");
        }

        static void Paths()
        {
            // the old version in a sub folder name and Windows paths on any platform
            LibraryApp app = ExeApp();
            app.Versions[0].SetupFile = "bin\\SampleSync-2.1.0.exe";
            app.Versions[0].InstallCommand = "\"bin\\SampleSync-2.1.0.exe\" /S";
            string path = Path.Combine(Path.GetTempPath(), "SampleSync-2.2.0.exe");
            AppPackage g = new AppPackage();
            g.Version = "2.2.0";
            NewVersionPlan plan = NewVersionPlanner.Plan(app, path, g);
            T.Equal("\"bin\\SampleSync-2.2.0.exe\" /S", plan.Package.InstallCommand, "the file name is replaced inside a path in the command");
        }
    }
}
