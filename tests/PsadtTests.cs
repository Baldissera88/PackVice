namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Text;
    using System.Threading;

    public static class PsadtTests
    {
        const string Code = "{6F1C2A40-5B7D-4E19-9A3C-0D8E1F2B3C4D}";

        public static void Run()
        {
            Quoting();
            MsiCommands();
            ExeCommands();
            FromPackage();
            FillClassic();
            FillCrLf();
            FillDialogs();
            FillBlocks();
            MissingMarkers();
            GenerateScript();
            ParseRelease();
            LatestLookup();
            ZipSlip();
            PinnedHash();
            Dictionary<string, string> pinned = new Dictionary<string, string>(PsadtToolkit.KnownHashes);
            PsadtToolkit.KnownHashes.Clear();
            try
            {
                PrepareHash();
                PrepareUnverified();
                PrepareCache();
            }
            finally
            {
                foreach (KeyValuePair<string, string> kv in pinned) PsadtToolkit.KnownHashes[kv.Key] = kv.Value;
            }
            Builder();
            BuilderChecks();
        }

        static void PinnedHash()
        {
            string h;
            T.Check(PsadtToolkit.KnownHashes.TryGetValue(PsadtScript.TestedVersion, out h), "pinned: the tested PSADT version has a known hash");
            T.Check(h != null && System.Text.RegularExpressions.Regex.IsMatch(h, "^[0-9A-F]{64}$"), "pinned: the hash is 64 upper-case hex digits");
        }

        static PsadtProject Msi()
        {
            PsadtProject p = new PsadtProject();
            p.AppName = "Example Notes";
            p.Vendor = "Example Software";
            p.AppVersion = "4.2.0";
            p.Arch = "x64";
            p.Author = "Alex";
            p.ScriptDate = "2026-12-15";
            p.IsMsi = true;
            p.InstallerFile = "ExampleNotes.msi";
            p.UninstallProductCode = Code;
            p.CloseProcesses.Add("notes.exe");
            p.CloseProcesses.Add("notes-helper");
            return p;
        }

        static PsadtProject Exe()
        {
            PsadtProject p = new PsadtProject();
            p.AppName = "Sample Sync";
            p.Vendor = "Example Software";
            p.AppVersion = "1.0.3";
            p.IsMsi = false;
            p.InstallerFile = "SampleSyncSetup.exe";
            p.InstallArgs = "/S /D=C:\\Sample";
            p.UninstallCommand = "\"C:\\Program Files\\Sample Sync\\uninst.exe\" /S";
            p.ScriptDate = "2026-12-15";
            p.ShowWelcome = false;
            p.ShowProgress = false;
            return p;
        }

        static void Quoting()
        {
            T.Equal("'it''s'", PsadtScript.Q("it's"), "psadt: single quote is doubled");
            T.Equal("'a\u2019\u2019b'", PsadtScript.Q("a\u2019b"), "psadt: a typographic quote is doubled too");
            T.Equal("''", PsadtScript.Q(null), "psadt: null is empty");
        }

        static void MsiCommands()
        {
            PsadtProject p = Msi();
            p.Transform = "example.mst";
            p.InstallArgs = "ALLUSERS=1";
            List<string> install = PsadtScript.Commands(p, PsadtScript.MarkerInstall);
            T.Equal(1, install.Count, "msi: one install command");
            T.Equal("Start-ADTMsiProcess -Action Install -FilePath 'ExampleNotes.msi' -Transforms 'example.mst' -ArgumentList 'ALLUSERS=1'", install[0], "msi: install");
            T.Equal("Start-ADTMsiProcess -Action Uninstall -ProductCode '" + Code + "'", PsadtScript.Commands(p, PsadtScript.MarkerUninstall)[0], "msi: uninstall by product code");
            T.Equal("Start-ADTMsiProcess -Action Repair -FilePath 'ExampleNotes.msi'", PsadtScript.Commands(p, PsadtScript.MarkerRepair)[0], "msi: repair");
            p.Transform = null;
            p.InstallArgs = null;
            T.Equal("Start-ADTMsiProcess -Action Install -FilePath 'ExampleNotes.msi'", PsadtScript.Commands(p, PsadtScript.MarkerInstall)[0], "msi: plain install");
            p.UninstallProductCode = null;
            p.UninstallCommand = "msiexec /x " + Code + " /qn /norestart";
            T.Equal("Start-ADTMsiProcess -Action Uninstall -ProductCode '" + Code + "'", PsadtScript.Commands(p, PsadtScript.MarkerUninstall)[0], "msi: the code is taken from the uninstall command");
            p.UninstallCommand = null;
            T.Equal("Start-ADTMsiProcess -Action Uninstall -FilePath 'ExampleNotes.msi'", PsadtScript.Commands(p, PsadtScript.MarkerUninstall)[0], "msi: without a code, uninstall by file");
            p.AppName = "O'Brien";
            p.InstallerFile = "O'Brien.msi";
            T.Equal("Start-ADTMsiProcess -Action Install -FilePath 'O''Brien.msi'", PsadtScript.Commands(p, PsadtScript.MarkerInstall)[0], "msi: a quote in the file name is doubled");
        }

        static void ExeCommands()
        {
            PsadtProject p = Exe();
            T.Equal("Start-ADTProcess -FilePath 'SampleSyncSetup.exe' -ArgumentList '/S /D=C:\\Sample'", PsadtScript.Commands(p, PsadtScript.MarkerInstall)[0], "exe: install");
            T.Equal("Start-ADTProcess -FilePath 'C:\\Program Files\\Sample Sync\\uninst.exe' -ArgumentList '/S'", PsadtScript.Commands(p, PsadtScript.MarkerUninstall)[0], "exe: uninstall command is split");
            T.Equal("Start-ADTProcess -FilePath 'SampleSyncSetup.exe' -ArgumentList '/S /D=C:\\Sample'", PsadtScript.Commands(p, PsadtScript.MarkerRepair)[0], "exe: repair runs the install again");
            p.RepairArgs = "/repair";
            T.Equal("Start-ADTProcess -FilePath 'SampleSyncSetup.exe' -ArgumentList '/repair'", PsadtScript.Commands(p, PsadtScript.MarkerRepair)[0], "exe: repair arguments");
            p.InstallArgs = null;
            T.Equal("Start-ADTProcess -FilePath 'SampleSyncSetup.exe'", PsadtScript.Commands(p, PsadtScript.MarkerInstall)[0], "exe: no arguments");
            p.UninstallCommand = null;
            T.Equal("# No uninstall command was set.", PsadtScript.Commands(p, PsadtScript.MarkerUninstall)[0], "exe: no uninstall command");
            List<string> pre = PsadtScript.Commands(Msi(), PsadtScript.MarkerPreInstall);
            T.Equal("Show-ADTInstallationWelcome -CloseProcesses @('notes', 'notes-helper') -AllowDefer -DeferTimes 3 -CheckDiskSpace -PersistPrompt", pre[0], "pre: welcome with the processes (.exe removed)");
            T.Equal("Show-ADTInstallationProgress", pre[1], "pre: progress");
            PsadtProject quiet = Exe();
            T.Equal(0, PsadtScript.Commands(quiet, PsadtScript.MarkerPreInstall).Count, "pre: no dialogs when both are off");
            PsadtProject nop = Msi();
            nop.CloseProcesses.Clear();
            nop.DeferTimes = 5;
            T.Equal("Show-ADTInstallationWelcome -AllowDefer -DeferTimes 5 -CheckDiskSpace -PersistPrompt", PsadtScript.Commands(nop, PsadtScript.MarkerPreInstall)[0], "pre: welcome without processes");
        }

        static void FromPackage()
        {
            AppPackage a = new AppPackage();
            a.Name = "Example Notes";
            a.Publisher = "Example Software";
            a.Version = "4.2.0";
            a.SetupFile = "ExampleNotes.msi";
            a.IsMsi = true;
            a.ProductCode = Code;
            a.InstallCommand = "msiexec /i \"ExampleNotes.msi\" TRANSFORMS=\"x.mst\" ALLUSERS=1 /qn /norestart";
            a.UninstallCommand = "msiexec /x " + Code + " /qn /norestart";
            a.Architectures = "x64";
            PsadtProject p = PsadtProject.FromPackage(a);
            T.Check(p.IsMsi && p.UninstallProductCode == Code && p.Arch == "x64", "from package: MSI facts");
            T.Equal("x.mst", p.Transform, "from package: transform");
            T.Equal("ALLUSERS=1", p.InstallArgs, "from package: properties become arguments");
            a = new AppPackage();
            a.Name = "Sample Sync";
            a.SetupFile = "SampleSyncSetup.exe";
            a.InstallCommand = "\"SampleSyncSetup.exe\" /S /norestart";
            p = PsadtProject.FromPackage(a);
            T.Check(!p.IsMsi, "from package: EXE");
            T.Equal("/S /norestart", p.InstallArgs, "from package: EXE arguments");
            T.Equal(null, PsadtScript.ExeArguments("cmd /c install.bat", "SampleSyncSetup.exe"), "from package: a command that is not the setup file gives no arguments");
            T.Equal("", p.Arch, "from package: two architectures give no arch");
        }

        static string Template(string name)
        {
            return File.ReadAllText(Wp4Fixtures.Dir("psadt", name, "Invoke-AppDeployToolkit.ps1"), Encoding.UTF8);
        }

        static string Line(string text, string startsWith)
        {
            foreach (string l in text.Replace("\r\n", "\n").Split('\n')) if (l.Trim().StartsWith(startsWith, StringComparison.Ordinal)) return l.Trim();
            return null;
        }

        static void FillClassic()
        {
            string t = Template("template41");
            List<string> warnings;
            string s = PsadtScript.FillTemplate(t, Msi(), out warnings);
            T.Equal(0, warnings.Count, "fill: no warnings");
            T.Equal("AppVendor = 'Example Software'", Line(s, "AppVendor"), "fill: vendor");
            T.Equal("AppName = 'Example Notes'", Line(s, "AppName"), "fill: name");
            T.Equal("AppVersion = '4.2.0'", Line(s, "AppVersion"), "fill: version");
            T.Equal("AppArch = 'x64'", Line(s, "AppArch"), "fill: arch");
            T.Equal("AppLang = 'EN'", Line(s, "AppLang"), "fill: lang");
            T.Equal("AppRevision = '01'", Line(s, "AppRevision"), "fill: revision");
            T.Equal("AppScriptVersion = '1.0.0'", Line(s, "AppScriptVersion"), "fill: script version");
            T.Equal("AppScriptDate = '2026-12-15'", Line(s, "AppScriptDate"), "fill: date");
            T.Equal("AppScriptAuthor = 'Alex'", Line(s, "AppScriptAuthor"), "fill: author");
            T.Equal("AppProcessesToClose = @('notes', 'notes-helper')  # Example: @('excel', @{ Name = 'winword'; Description = 'Microsoft Word' })", Line(s, "AppProcessesToClose"), "fill: processes keep the template comment");
            T.Equal("AppSuccessExitCodes = @(0)", Line(s, "AppSuccessExitCodes"), "fill: other keys stay");
            T.Check(s.Contains("RequireAdmin = $true"), "fill: RequireAdmin stays");

            string[] lines = s.Split('\n');
            int install = Array.FindIndex(lines, delegate (string l) { return l.Trim() == PsadtScript.MarkerInstall; });
            T.Equal("    Start-ADTMsiProcess -Action Install -FilePath 'ExampleNotes.msi'", lines[install + 2], "fill: install command follows its marker with the marker's indent");
            int un = Array.FindIndex(lines, delegate (string l) { return l.Trim() == PsadtScript.MarkerUninstall; });
            T.Equal("    Start-ADTMsiProcess -Action Uninstall -ProductCode '" + Code + "'", lines[un + 2], "fill: uninstall command");
            int rep = Array.FindIndex(lines, delegate (string l) { return l.Trim() == PsadtScript.MarkerRepair; });
            T.Equal("    Start-ADTMsiProcess -Action Repair -FilePath 'ExampleNotes.msi'", lines[rep + 2], "fill: repair command");
            T.Check(s.Contains("## <Perform Post-Installation tasks here>") && s.Contains("if ($adtSession.UseDefaultMsi)"), "fill: the rest of the template is untouched");
            T.Equal(1, CountOf(s, "Start-ADTMsiProcess -Action Install"), "fill: install command once");
            // the template keeps its own welcome dialog, so the marker gets none
            int pre = Array.FindIndex(lines, delegate (string l) { return l.Trim() == PsadtScript.MarkerPreInstall; });
            T.Check(!lines[pre + 1].Contains("Show-ADTInstallationWelcome") && !lines[pre + 2].Contains("Show-ADTInstallationWelcome"), "fill: no second welcome dialog at the marker");
            T.Equal(1, CountOf(s, "Show-ADTInstallationWelcome @saiwParams"), "fill: the template welcome dialog stays once");

            PsadtProject exe = Exe();
            exe.Arch = "";
            s = PsadtScript.FillTemplate(t, exe, out warnings);
            T.Equal("AppArch = ''", Line(s, "AppArch"), "fill: empty arch");
            T.Equal("AppProcessesToClose = @()  # Example: @('excel', @{ Name = 'winword'; Description = 'Microsoft Word' })", Line(s, "AppProcessesToClose"), "fill: no processes keeps the line");
            T.Check(s.Contains("Start-ADTProcess -FilePath 'SampleSyncSetup.exe' -ArgumentList '/S /D=C:\\Sample'"), "fill: EXE install");
            T.Check(s.Contains("Start-ADTProcess -FilePath 'C:\\Program Files\\Sample Sync\\uninst.exe' -ArgumentList '/S'"), "fill: EXE uninstall");

            exe.AppName = "Bob's \"Sync\"";
            exe.Author = "O'Neil";
            s = PsadtScript.FillTemplate(t, exe, out warnings);
            T.Equal("AppName = 'Bob''s \"Sync\"'", Line(s, "AppName"), "fill: quotes in values are doubled");
            T.Equal("AppScriptAuthor = 'O''Neil'", Line(s, "AppScriptAuthor"), "fill: quote in the author");
            exe.ScriptDate = null;
            s = PsadtScript.FillTemplate(t, exe, out warnings);
            T.Equal("AppScriptDate = '" + DateTime.Now.ToString("yyyy-MM-dd") + "'", Line(s, "AppScriptDate"), "fill: no date means today");
        }

        static int CountOf(string text, string part)
        {
            int n = 0, i = 0;
            while ((i = text.IndexOf(part, i, StringComparison.Ordinal)) >= 0) { n++; i += part.Length; }
            return n;
        }

        static void FillCrLf()
        {
            string t = Template("template41").Replace("\r\n", "\n").Replace("\n", "\r\n");
            List<string> warnings;
            string s = PsadtScript.FillTemplate(t, Msi(), out warnings);
            T.Check(s.Contains("\r\n") && !System.Text.RegularExpressions.Regex.IsMatch(s, "[^\r]\n"), "crlf: Windows line endings are kept");
            T.Equal("AppName = 'Example Notes'", Line(s, "AppName"), "crlf: values are set");
            string lf = PsadtScript.FillTemplate(Template("template41").Replace("\r\n", "\n"), Msi(), out warnings);
            T.Check(!lf.Contains("\r"), "crlf: Unix line endings are kept");
            T.Equal(lf, s.Replace("\r\n", "\n"), "crlf: same result apart from the line endings");
        }

        static void FillDialogs()
        {
            string t = Template("template41");
            List<string> warnings;
            PsadtProject p = Msi();
            p.DeferTimes = 7;
            string s = PsadtScript.FillTemplate(t, p, out warnings);
            T.Check(s.Contains("DeferTimes = 7") && !s.Contains("DeferTimes = 3"), "dialogs: defer count is set in the template");
            T.Check(s.Contains("    Show-ADTInstallationWelcome @saiwParams") && s.Contains("    Show-ADTInstallationProgress"), "dialogs: both stay on");
            p.ShowWelcome = false;
            s = PsadtScript.FillTemplate(t, p, out warnings);
            T.Check(s.Contains("# Show-ADTInstallationWelcome @saiwParams"), "dialogs: welcome is commented out");
            T.Check(s.Contains("    Show-ADTInstallationProgress"), "dialogs: progress stays");
            p.ShowProgress = false;
            s = PsadtScript.FillTemplate(t, p, out warnings);
            T.Check(!System.Text.RegularExpressions.Regex.IsMatch(s, "(?m)^\\s*Show-ADTInstallationProgress"), "dialogs: every progress call is commented out");
            T.Equal(0, warnings.Count, "dialogs: no warnings");
        }

        static void FillBlocks()
        {
            List<string> warnings;
            string s = PsadtScript.FillTemplate(Template("template42"), Msi(), out warnings);
            T.Equal(0, warnings.Count, "blocks: no warnings");
            T.Equal("AppName = 'Example Notes'", Line(s, "AppName"), "blocks: session values");
            string[] lines = s.Split('\n');
            int install = Array.FindIndex(lines, delegate (string l) { return l.Trim() == "New-Variable -Name Install -Force -Value {"; });
            T.Equal("    Start-ADTMsiProcess -Action Install -FilePath 'ExampleNotes.msi'", lines[install + 1], "blocks: install command goes inside its block");
            int un = Array.FindIndex(lines, delegate (string l) { return l.Trim() == "New-Variable -Name Uninstall -Force -Value {"; });
            T.Equal("    Start-ADTMsiProcess -Action Uninstall -ProductCode '" + Code + "'", lines[un + 1], "blocks: uninstall command");
            int rep = Array.FindIndex(lines, delegate (string l) { return l.Trim() == "New-Variable -Name Repair -Force -Value {"; });
            T.Equal("    Start-ADTMsiProcess -Action Repair -FilePath 'ExampleNotes.msi'", lines[rep + 1], "blocks: repair command");
            T.Equal(1, CountOf(s, "Show-ADTInstallationWelcome"), "blocks: no second welcome dialog");
            T.Check(s.Contains("DeferTimes = 3"), "blocks: defer times");
        }

        static void MissingMarkers()
        {
            string t = Template("template41").Replace("## <Perform Uninstallation tasks here>", "## nothing here");
            List<string> warnings;
            string s = PsadtScript.FillTemplate(t, Msi(), out warnings);
            T.Check(warnings.Count >= 2, "markers: warnings for the missing marker and the fallback");
            T.Check(warnings.Exists(delegate (string w) { return w.Contains(PsadtScript.MarkerUninstall); }), "markers: the warning names the marker");
            T.Equal(PsadtScript.Generate(Msi()), s, "markers: PackVice's own script is used instead");
            s = PsadtScript.FillTemplate("not a script", Msi(), out warnings);
            T.Check(warnings.Count > 0 && s == PsadtScript.Generate(Msi()), "markers: an unrelated text falls back too");
            s = PsadtScript.FillTemplate("", Msi(), out warnings);
            T.Check(warnings.Count > 0 && s == PsadtScript.Generate(Msi()), "markers: an empty template falls back too");
            string noSession = Template("template41").Replace("$adtSession = @{", "$other = @{");
            PsadtScript.FillTemplate(noSession, Msi(), out warnings);
            T.Check(warnings.Exists(delegate (string w) { return w.Contains("$adtSession"); }), "markers: a missing session block is reported");
            string noKey = Template("template41").Replace("    AppRevision = '01'\n", "").Replace("    AppRevision = '01'\r\n", "");
            string filled = PsadtScript.FillTemplate(noKey, Msi(), out warnings);
            T.Check(warnings.Exists(delegate (string w) { return w.Contains("AppRevision"); }) && filled.Contains("AppName = 'Example Notes'"), "markers: a missing key is a warning only");
        }

        static void GenerateScript()
        {
            string s = PsadtScript.Generate(Msi());
            T.Check(s.Contains("[ValidateSet('Install', 'Uninstall', 'Repair')]") && s.Contains("DeploymentType") && s.Contains("DeployMode") && s.Contains("SuppressRebootPassThru") && s.Contains("TerminalServerMode") && s.Contains("DisableLogging"), "generate: parameters");
            T.Check(s.Contains("function Install-ADTDeployment") && s.Contains("function Uninstall-ADTDeployment") && s.Contains("function Repair-ADTDeployment"), "generate: the three deployment functions");
            T.Check(s.Contains("Open-ADTSession") && s.Contains("Close-ADTSession") && s.Contains("PSAppDeployToolkit\\PSAppDeployToolkit.psd1"), "generate: session and module import");
            T.Check(s.Contains("Guid = '" + PsadtScript.ModuleGuid + "'") && s.Contains("ModuleVersion = '" + PsadtScript.TestedVersion + "'"), "generate: module guid and tested version");
            T.Check(s.Contains("DeployAppScriptVersion = '" + PsadtScript.TestedVersion + "'"), "generate: script version");
            T.Equal("AppName = 'Example Notes'", Line(s, "AppName"), "generate: name");
            T.Equal("AppScriptAuthor = 'Alex'", Line(s, "AppScriptAuthor"), "generate: author");
            T.Check(s.Contains("Start-ADTMsiProcess -Action Install -FilePath 'ExampleNotes.msi'"), "generate: MSI install");
            T.Check(s.Contains("Show-ADTInstallationWelcome -CloseProcesses @('notes', 'notes-helper')"), "generate: welcome dialog");
            T.Check(!s.Contains("__VERSION__") && !s.Contains("__GUID__"), "generate: placeholders are filled");
            T.Check(s.Contains("\r\n") && !System.Text.RegularExpressions.Regex.IsMatch(s, "[^\r]\n"), "generate: Windows line endings");
            T.Check(!System.Text.RegularExpressions.Regex.IsMatch(s, "[=\\-*~_]{4,}"), "generate: no banner lines");
            string exe = PsadtScript.Generate(Exe());
            T.Check(exe.Contains("Start-ADTProcess -FilePath 'SampleSyncSetup.exe' -ArgumentList '/S /D=C:\\Sample'"), "generate: EXE install");
            T.Check(!exe.Contains("Show-ADTInstallationWelcome") || exe.Contains("# Show-ADTInstallationWelcome") || !exe.Contains("Show-ADTInstallationWelcome -CloseProcesses @("), "generate: no welcome dialog from PackVice when it is off");
            T.Check(!System.Text.RegularExpressions.Regex.IsMatch(exe, "(?m)^\\s*Show-ADTInstallationProgress"), "generate: no progress call when it is off");
        }

        // --- releases and downloads ---

        static string ReleaseJson(string tag, string assets, string extra)
        {
            return "{\"tag_name\":\"" + tag + "\",\"html_url\":\"https://github.com/PSAppDeployToolkit/PSAppDeployToolkit/releases/tag/" + tag + "\"," + (extra ?? "") + "\"assets\":[" + assets + "]}";
        }

        static string Asset(string name, string url, string digest)
        {
            return "{\"name\":\"" + name + "\",\"size\":12345,\"browser_download_url\":\"" + url + "\"" + (digest == null ? "" : ",\"digest\":\"" + digest + "\"") + "}";
        }

        const string Hex = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";

        static void ParseRelease()
        {
            string url = "https://github.com/PSAppDeployToolkit/PSAppDeployToolkit/releases/download/4.1.8/PSAppDeployToolkit_Template_v4.zip";
            PsadtRelease r = PsadtToolkit.ParseRelease(ReleaseJson("4.1.8", Asset("PSAppDeployToolkit_Template_v3.zip", "https://x/3", null) + "," + Asset("PSAppDeployToolkit_Template_v4_ZeroConfig.zip", "https://x/z", null) + "," + Asset(PsadtToolkit.TemplateAsset, url, "sha256:" + Hex.ToLowerInvariant()), null));
            T.Check(r.Usable && r.Problem == null, "release: usable");
            T.Equal("4.1.8", r.Version, "release: version");
            T.Equal(PsadtToolkit.TemplateAsset, r.AssetName, "release: the v4 template asset, not v3 or ZeroConfig");
            T.Equal(url, r.DownloadUrl, "release: download url");
            T.Equal(Hex, r.Sha256, "release: digest is upper-cased");
            T.Equal(12345L, r.Size, "release: size");

            r = PsadtToolkit.ParseRelease(ReleaseJson("4.1.8", Asset(PsadtToolkit.TemplateAsset, url, null), null));
            T.Check(r.Usable && r.Sha256 == null, "release: no digest");
            r = PsadtToolkit.ParseRelease(ReleaseJson("4.1.8", Asset(PsadtToolkit.TemplateAsset, url, "md5:abc"), null));
            T.Check(r.Sha256 == null, "release: a digest of another kind is ignored");
            r = PsadtToolkit.ParseRelease(ReleaseJson("v4.2.0", Asset("PSAppDeployToolkit_Template_v4_20261201.zip", url, null), null));
            T.Check(r.Usable && r.Version == "4.2.0", "release: a dated template zip name is found, a v prefix is dropped");
            r = PsadtToolkit.ParseRelease(ReleaseJson("4.2.0", Asset("PSAppDeployToolkit_Template_v4__main.7z", url, null), null));
            T.Check(!r.Usable && r.Problem.Contains(".7z"), "release: a .7z only release is explained");
            r = PsadtToolkit.ParseRelease(ReleaseJson("4.1.8", Asset("PSAppDeployToolkit_Template_v3.zip", url, null), null));
            T.Check(!r.Usable && r.Problem.Contains(PsadtToolkit.TemplateAsset), "release: no v4 template asset");
            r = PsadtToolkit.ParseRelease(ReleaseJson("5.0.0", Asset(PsadtToolkit.TemplateAsset, url, null), null));
            T.Check(!r.Usable && r.Problem.Contains("PSADT 4"), "release: another major version");
            r = PsadtToolkit.ParseRelease(ReleaseJson("4.2.0-rc1", Asset(PsadtToolkit.TemplateAsset, url, null), "\"prerelease\":true,"));
            T.Check(!r.Usable && r.Problem.Contains("pre-release"), "release: a pre-release is refused");
            r = PsadtToolkit.ParseRelease(ReleaseJson("4.1.8", Asset(PsadtToolkit.TemplateAsset, "http://example.com/t.zip", null), null));
            T.Check(!r.Usable, "release: a plain http address is refused");
            r = PsadtToolkit.ParseRelease("not json");
            T.Check(!r.Usable && r.Problem != null, "release: damaged JSON");
            r = PsadtToolkit.ParseRelease(null);
            T.Check(!r.Usable && r.Problem != null, "release: null JSON");
            r = PsadtToolkit.ParseRelease("{\"assets\":[]}");
            T.Check(!r.Usable, "release: no tag");
            T.Equal(null, PsadtToolkit.ParseDigest("sha256:xyz"), "digest: not hex");
            T.Equal(null, PsadtToolkit.ParseDigest(null), "digest: null");
        }

        sealed class FakeHttp : IHttp
        {
            public string Text;
            public int TextStatus = 200;
            public byte[] File;
            public string LastExpected;
            public string LastUrl;
            public int Downloads;
            public int TextCalls;
            public bool HonourExpected = true;

            public HttpResult GetText(string url, IDictionary<string, string> headers, long maxBytes, CancellationToken cancel)
            {
                TextCalls++;
                LastUrl = url;
                HttpResult r = new HttpResult();
                r.Status = TextStatus;
                r.Text = Text;
                return r;
            }

            public HttpResult Download(string url, string targetFile, string expectedSha256, long maxBytes, Action<long, long> progress, CancellationToken cancel)
            {
                Downloads++;
                LastUrl = url;
                LastExpected = expectedSha256;
                HttpResult r = new HttpResult();
                string actual = Sha(File);
                if (HonourExpected && expectedSha256 != null && !string.Equals(expectedSha256, actual, StringComparison.OrdinalIgnoreCase))
                {
                    r.Status = -2;
                    r.Sha256 = actual;
                    return r;
                }
                System.IO.File.WriteAllBytes(targetFile, File);
                r.Status = 200;
                r.Bytes = File.Length;
                r.Sha256 = actual;
                if (progress != null) progress(File.Length, File.Length);
                return r;
            }
        }

        static string Sha(byte[] b)
        {
            using (System.Security.Cryptography.SHA256 s = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(s.ComputeHash(b)).Replace("-", "");
        }

        static byte[] MakeZip(params string[] nameContent)
        {
            using (MemoryStream ms = new MemoryStream())
            {
                using (ZipArchive za = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    for (int i = 0; i + 1 < nameContent.Length; i += 2)
                    {
                        ZipArchiveEntry e = za.CreateEntry(nameContent[i]);
                        using (StreamWriter w = new StreamWriter(e.Open())) w.Write(nameContent[i + 1]);
                    }
                }
                return ms.ToArray();
            }
        }

        static byte[] TemplateZip()
        {
            return MakeZip("Invoke-AppDeployToolkit.ps1", "# template", "PSAppDeployToolkit/PSAppDeployToolkit.psd1", "@{}", "Config/config.psd1", "@{}", "COPYING.Lesser", "LGPL");
        }

        static void LatestLookup()
        {
            FakeHttp http = new FakeHttp();
            http.Text = ReleaseJson("4.1.8", Asset(PsadtToolkit.TemplateAsset, "https://github.com/x/t.zip", null), null);
            PsadtRelease r = PsadtToolkit.Latest(http, CancellationToken.None);
            T.Equal(PsadtToolkit.ReleaseApi, http.LastUrl, "latest: asks the releases/latest API");
            T.Check(r.Usable, "latest: parsed");
            http.TextStatus = 403;
            bool threw = false;
            try { PsadtToolkit.Latest(http, CancellationToken.None); } catch (InvalidOperationException ex) { threw = ex.Message.Contains("limiting"); }
            T.Check(threw, "latest: a rate limit is explained");
            threw = false;
            try { PsadtToolkit.Latest(null, CancellationToken.None); } catch (InvalidOperationException) { threw = true; }
            T.Check(threw, "latest: no HTTP service is refused");
        }

        static void ZipSlip()
        {
            string dir = Wp4Fixtures.Temp();
            try
            {
                string[] evil = { "../evil.txt", "..\\evil.txt", "a/../../evil.txt", "/abs/evil.txt", "C:\\evil.txt", "a/b/../../../evil.txt" };
                foreach (string name in evil)
                {
                    string zip = Path.Combine(dir, "evil.zip");
                    File.WriteAllBytes(zip, MakeZip("ok.txt", "fine", name, "bad"));
                    string target = Path.Combine(dir, "target");
                    if (Directory.Exists(target)) Directory.Delete(target, true);
                    Directory.CreateDirectory(target);
                    bool threw = false;
                    try { PsadtToolkit.ExtractZip(zip, target); } catch (InvalidDataException) { threw = true; }
                    T.Check(threw, "zip-slip: refused " + name);
                    T.Check(!File.Exists(Path.Combine(dir, "evil.txt")) && !File.Exists("/abs/evil.txt"), "zip-slip: nothing written outside for " + name);
                    T.Check(!File.Exists(Path.Combine(target, "ok.txt")), "zip-slip: the good entry is not extracted either for " + name);
                }
                string good = Path.Combine(dir, "good.zip");
                File.WriteAllBytes(good, MakeZip("a.txt", "1", "sub/b.txt", "2", "sub/deep/c..d.txt", "3"));
                string t2 = Path.Combine(dir, "t2");
                Directory.CreateDirectory(t2);
                PsadtToolkit.ExtractZip(good, t2);
                T.Check(File.Exists(Path.Combine(t2, "a.txt")) && File.Exists(Path.Combine(Path.Combine(t2, "sub"), "b.txt")), "zip: a normal archive is extracted");
                T.Check(File.Exists(Path.Combine(Path.Combine(Path.Combine(t2, "sub"), "deep"), "c..d.txt")), "zip: dots inside a name are fine");
            }
            finally { Wp4Fixtures.Delete(dir); }
        }

        static PsadtRelease Release(string digest)
        {
            PsadtRelease r = new PsadtRelease();
            r.Tag = "4.1.8";
            r.Version = "4.1.8";
            r.AssetName = PsadtToolkit.TemplateAsset;
            r.DownloadUrl = "https://github.com/x/PSAppDeployToolkit_Template_v4.zip";
            r.PageUrl = "https://github.com/PSAppDeployToolkit/PSAppDeployToolkit/releases/tag/4.1.8";
            r.Sha256 = digest;
            return r;
        }

        static void PrepareHash()
        {
            string dir = Wp4Fixtures.Temp();
            try
            {
                FakeHttp http = new FakeHttp();
                http.File = TemplateZip();
                string good = Sha(http.File);
                PsadtToolkitResult res = PsadtToolkit.Prepare(http, Release(good), dir, false, null);
                T.Check(res.Verified && !res.NeedsConfirm && res.Folder != null, "prepare: a matching digest is verified");
                T.Equal(good, http.LastExpected, "prepare: the digest is passed to the download");
                T.Check(File.Exists(Path.Combine(res.Folder, "Invoke-AppDeployToolkit.ps1")) && File.Exists(Path.Combine(res.Folder, "COPYING.Lesser")), "prepare: unpacked with the license file");
                T.Check(!Directory.Exists(Path.Combine(dir, "4.1.8.download")) && !Directory.Exists(Path.Combine(dir, "4.1.8.unpack")), "prepare: temporary folders are removed");

                string dir2 = Path.Combine(dir, "mismatch");
                http.Downloads = 0;
                bool threw = false;
                try { PsadtToolkit.Prepare(http, Release(Hex), dir2, false, null); } catch (InvalidDataException ex) { threw = ex.Message.Contains("SHA256"); }
                T.Check(threw, "prepare: a hash mismatch is refused");
                T.Check(!Directory.Exists(Path.Combine(dir2, "4.1.8")), "prepare: nothing is unpacked after a mismatch");
                T.Check(!File.Exists(Path.Combine(Path.Combine(dir2, "4.1.8.download"), "template.zip")), "prepare: the file is gone after a mismatch");

                // a fake that ignores the expected hash: PackVice still checks it
                http.HonourExpected = false;
                threw = false;
                try { PsadtToolkit.Prepare(http, Release(Hex), Path.Combine(dir, "mismatch2"), false, null); } catch (InvalidDataException) { threw = true; }
                T.Check(threw, "prepare: PackVice compares the hash itself too");
                http.HonourExpected = true;

                // known hash that disagrees with the published digest
                PsadtToolkit.KnownHashes["4.1.8"] = Hex;
                try
                {
                    threw = false;
                    try { PsadtToolkit.Prepare(http, Release(good), Path.Combine(dir, "conflict"), false, null); } catch (InvalidDataException ex) { threw = ex.Message.Contains("tested"); }
                    T.Check(threw, "prepare: a known hash that differs from the digest is refused");
                }
                finally { PsadtToolkit.KnownHashes.Clear(); }

                // known hash alone verifies
                PsadtToolkit.KnownHashes["4.1.8"] = good;
                try
                {
                    http.LastExpected = null;
                    res = PsadtToolkit.Prepare(http, Release(null), Path.Combine(dir, "known"), false, null);
                    T.Check(res.Verified && !res.NeedsConfirm && http.LastExpected == good, "prepare: a known hash verifies when there is no digest");
                }
                finally { PsadtToolkit.KnownHashes.Clear(); }

                threw = false;
                try { PsadtToolkit.Prepare(http, null, dir, false, null); } catch (InvalidOperationException) { threw = true; }
                T.Check(threw, "prepare: no release is refused");
                PsadtRelease bad = new PsadtRelease();
                bad.Problem = "No template.";
                threw = false;
                try { PsadtToolkit.Prepare(http, bad, dir, false, null); } catch (InvalidOperationException ex) { threw = ex.Message == "No template."; }
                T.Check(threw, "prepare: a release with a problem gives its text");
            }
            finally { Wp4Fixtures.Delete(dir); }
        }

        static void PrepareUnverified()
        {
            string dir = Wp4Fixtures.Temp();
            try
            {
                FakeHttp http = new FakeHttp();
                http.File = TemplateZip();
                PsadtToolkitResult res = PsadtToolkit.Prepare(http, Release(null), dir, false, null);
                T.Check(res.NeedsConfirm && !res.Verified && res.Folder == null, "unverified: asks first");
                T.Equal(Sha(http.File), res.Sha256, "unverified: shows the hash");
                T.Check(res.Message.Contains(res.Sha256) && res.Message.Contains("releases/tag/4.1.8"), "unverified: the message has the hash and the release page");
                T.Check(!Directory.Exists(Path.Combine(dir, "4.1.8")), "unverified: nothing is unpacked before the user agrees");
                int downloads = http.Downloads;
                res = PsadtToolkit.Prepare(http, Release(null), dir, true, null);
                T.Check(!res.NeedsConfirm && !res.Verified && res.Folder != null, "unverified: goes on after the user agrees");
                T.Equal(downloads, http.Downloads, "unverified: the file that was shown is the one used");
                T.Check(File.ReadAllText(Path.Combine(dir, Path.Combine("4.1.8", ".packvice-toolkit"))).StartsWith("unverified"), "unverified: the cache remembers it was not verified");
                res = PsadtToolkit.Prepare(http, Release(null), dir, false, null);
                T.Check(res.Folder != null && !res.Verified && !res.NeedsConfirm, "unverified: the cache is used later without asking again");
            }
            finally { Wp4Fixtures.Delete(dir); }
        }

        static void PrepareCache()
        {
            string dir = Wp4Fixtures.Temp();
            try
            {
                FakeHttp http = new FakeHttp();
                http.File = TemplateZip();
                string good = Sha(http.File);
                PsadtToolkit.Prepare(http, Release(good), dir, false, null);
                T.Equal(1, http.Downloads, "cache: first download");
                PsadtToolkitResult res = PsadtToolkit.Prepare(http, Release(good), dir, false, null);
                T.Equal(1, http.Downloads, "cache: the second call does not download");
                T.Check(res.Verified && res.Folder != null && res.Message.Contains("already"), "cache: verified from the marker");
                T.Check(PsadtToolkit.Cached(dir, "4.1.8") != null && PsadtToolkit.Cached(dir, "4.1.9") == null, "cache: lookup by version");
                T.Check(PsadtToolkit.Cached(dir, "../x") == null, "cache: a version with odd characters is a plain name");
                // no network at all with a cache
                res = PsadtToolkit.Prepare(null, Release(good), dir, false, null);
                T.Check(res.Folder != null, "cache: works without an HTTP service");
                // an archive inside a folder is found
                File.WriteAllBytes(Path.Combine(dir, "nested.zip"), MakeZip("Pack/Invoke-AppDeployToolkit.ps1", "x"));
                string n = Path.Combine(dir, "nested");
                Directory.CreateDirectory(n);
                PsadtToolkit.ExtractZip(Path.Combine(dir, "nested.zip"), n);
                T.Equal(Path.Combine(n, "Pack"), PsadtToolkit.FindTemplateRoot(n), "cache: the template root can be one folder down");
                T.Equal(null, PsadtToolkit.FindTemplateRoot(Path.Combine(dir, "none")), "cache: no folder, no root");
                // a download without the script is refused
                string d2 = Path.Combine(dir, "other");
                FakeHttp h2 = new FakeHttp();
                h2.File = MakeZip("readme.txt", "x");
                bool threw = false;
                try { PsadtToolkit.Prepare(h2, Release(Sha(h2.File)), d2, false, null); } catch (InvalidDataException) { threw = true; }
                T.Check(threw && !Directory.Exists(Path.Combine(d2, "4.1.8")), "cache: a zip without the script is refused and not kept");
            }
            finally { Wp4Fixtures.Delete(dir); }
        }

        // --- builder ---

        sealed class Job : IJob
        {
            public CancellationToken Cancel { get { return CancellationToken.None; } }
            public List<string> Lines = new List<string>();
            public int Last;
            public void Log(string text) { Lines.Add(text); }
            public void Progress(int percent, string text) { Last = percent; }
        }

        static string MakeSource(string dir)
        {
            string src = Path.Combine(dir, "src");
            Directory.CreateDirectory(Path.Combine(src, "data"));
            File.WriteAllText(Path.Combine(src, "ExampleNotes.msi"), "msi");
            File.WriteAllText(Path.Combine(src, "example.mst"), "mst");
            File.WriteAllText(Path.Combine(src, "other.txt"), "other");
            File.WriteAllText(Path.Combine(Path.Combine(src, "data"), "d.bin"), "d");
            return src;
        }

        static PsadtProject BuildProject(string dir, string src)
        {
            AppPackage a = new AppPackage();
            a.Name = "Example Notes";
            a.SourceFolder = src;
            a.SetupFile = "ExampleNotes.msi";
            a.Detection.Add(AppRule.MsiCode(Code));
            a.Architectures = "x64";
            PsadtProject p = Msi();
            p.Package = a;
            p.OutputFolder = Path.Combine(dir, "out");
            return p;
        }

        static void Builder()
        {
            string dir = Wp4Fixtures.Temp();
            try
            {
                string src = MakeSource(dir);
                PsadtProject p = BuildProject(dir, src);
                string icon = Path.Combine(dir, "icon.png");
                File.WriteAllBytes(icon, new byte[] { 1, 2, 3 });
                p.Package.IconPath = icon;
                Job job = new Job();
                AppPackage pkg = PsadtBuilder.Build(p, Wp4Fixtures.Dir("psadt", "template41"), job);
                string o = p.OutputFolder;
                T.Check(File.Exists(Path.Combine(o, "Invoke-AppDeployToolkit.ps1")), "build: script");
                T.Check(File.Exists(Path.Combine(Path.Combine(o, "PSAppDeployToolkit"), "PSAppDeployToolkit.psd1")) && File.Exists(Path.Combine(Path.Combine(o, "Config"), "config.psd1")), "build: the template is copied");
                T.Check(File.Exists(Path.Combine(Path.Combine(o, "Files"), "ExampleNotes.msi")) && File.Exists(Path.Combine(Path.Combine(Path.Combine(o, "Files"), "data"), "d.bin")) && File.Exists(Path.Combine(Path.Combine(o, "Files"), "other.txt")), "build: the whole source folder goes to Files");
                T.Check(File.Exists(Path.Combine(Path.Combine(o, "Assets"), "AppIcon.png")), "build: the icon goes to Assets");
                T.Check(!File.Exists(Path.Combine(o, "README-PackVice.txt")), "build: no readme with the toolkit");
                byte[] b = File.ReadAllBytes(Path.Combine(o, "Invoke-AppDeployToolkit.ps1"));
                T.Check(b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF, "build: the script has a byte order mark");
                string text = File.ReadAllText(Path.Combine(o, "Invoke-AppDeployToolkit.ps1"), Encoding.UTF8);
                T.Check(text.Contains("AppName = 'Example Notes'") && text.Contains("Start-ADTMsiProcess -Action Install -FilePath 'ExampleNotes.msi'"), "build: the script is filled");
                T.Check(Directory.Exists(src) && File.Exists(Path.Combine(src, "other.txt")) && !Directory.Exists(Path.Combine(src, "Files")), "build: the source folder is not changed");
                T.Equal(o, pkg.SourceFolder, "build: package source folder is the output");
                T.Equal("Invoke-AppDeployToolkit.exe", pkg.SetupFile, "build: package setup file");
                T.Equal("Invoke-AppDeployToolkit.exe -DeploymentType Install -DeployMode Silent", pkg.InstallCommand, "build: install command");
                T.Equal("Invoke-AppDeployToolkit.exe -DeploymentType Uninstall -DeployMode Silent", pkg.UninstallCommand, "build: uninstall command");
                T.Equal(1, pkg.Detection.Count, "build: the detection rules are kept");
                T.Check(pkg.Detection[0] != p.Package.Detection[0], "build: the rules are copies");
                T.Check(!pkg.IsMsi && pkg.ProductCode == null, "build: the package is not an MSI package");
                T.Equal(ReturnCodeKind.Failed, SandboxReport.KindOf(60008, pkg.ReturnCodes), "build: 60008 fails");
                T.Equal(ReturnCodeKind.Failed, SandboxReport.KindOf(60001, pkg.ReturnCodes), "build: 60001 fails");
                T.Equal(ReturnCodeKind.Failed, SandboxReport.KindOf(60012, pkg.ReturnCodes), "build: 60012 fails");
                T.Equal(ReturnCodeKind.Retry, SandboxReport.KindOf(1618, pkg.ReturnCodes), "build: 1618 retries");
                T.Equal(ReturnCodeKind.Success, SandboxReport.KindOf(0, pkg.ReturnCodes), "build: 0 succeeds");
                T.Equal(ReturnCodeKind.SoftReboot, SandboxReport.KindOf(3010, pkg.ReturnCodes), "build: 3010 is a soft restart");
                T.Equal(ReturnCodeKind.Failed, SandboxReport.KindOf(60013, pkg.ReturnCodes), "build: only 60001 to 60012 are listed");
                T.Check(pkg.Notes != null && pkg.Notes.Contains("PSAppDeployToolkit"), "build: a note");
                T.Equal(100, job.Last, "build: progress reaches 100");

                // only the installer and the transform
                string o2 = Path.Combine(dir, "out2");
                PsadtProject p2 = BuildProject(dir, src);
                p2.OutputFolder = o2;
                p2.WholeSourceFolder = false;
                p2.Transform = "example.mst";
                PsadtBuilder.Build(p2, Wp4Fixtures.Dir("psadt", "template41"), null);
                T.Check(File.Exists(Path.Combine(Path.Combine(o2, "Files"), "ExampleNotes.msi")) && File.Exists(Path.Combine(Path.Combine(o2, "Files"), "example.mst")), "build: installer and transform");
                T.Check(!File.Exists(Path.Combine(Path.Combine(o2, "Files"), "other.txt")) && !Directory.Exists(Path.Combine(Path.Combine(o2, "Files"), "data")), "build: nothing else in Files");

                // script only
                string o3 = Path.Combine(dir, "out3");
                PsadtProject p3 = BuildProject(dir, src);
                p3.OutputFolder = o3;
                AppPackage only = PsadtBuilder.Build(p3, null, null);
                T.Check(File.Exists(Path.Combine(o3, "Invoke-AppDeployToolkit.ps1")) && Directory.Exists(Path.Combine(o3, "Files")) && File.Exists(Path.Combine(o3, "README-PackVice.txt")), "script only: script, Files and readme");
                T.Check(!Directory.Exists(Path.Combine(o3, "PSAppDeployToolkit")), "script only: no toolkit");
                string readme = File.ReadAllText(Path.Combine(o3, "README-PackVice.txt"));
                T.Check(readme.Contains("except Invoke-AppDeployToolkit.ps1 and the Files folder") && readme.Contains("LGPL-3.0") && readme.Contains("4.1.8"), "script only: the readme says what to copy and names the license");
                T.Check(File.ReadAllText(Path.Combine(o3, "Invoke-AppDeployToolkit.ps1"), Encoding.UTF8).Contains("function Install-ADTDeployment"), "script only: PackVice's own script");
                T.Check(only.Notes.Contains("without the toolkit"), "script only: the package note says so");
            }
            finally { Wp4Fixtures.Delete(dir); }
        }

        static void BuilderChecks()
        {
            string dir = Wp4Fixtures.Temp();
            try
            {
                string src = MakeSource(dir);
                PsadtProject p = BuildProject(dir, src);
                p.OutputFolder = Path.Combine(dir, "full");
                Directory.CreateDirectory(p.OutputFolder);
                File.WriteAllText(Path.Combine(p.OutputFolder, "x.txt"), "x");
                bool threw = false;
                try { PsadtBuilder.Build(p, null, null); } catch (InvalidOperationException ex) { threw = ex.Message.Contains("not empty"); }
                T.Check(threw, "build checks: a folder with files is refused");

                p = BuildProject(dir, src);
                p.OutputFolder = Path.Combine(src, "psadt-out");
                threw = false;
                try { PsadtBuilder.Build(p, null, null); } catch (InvalidOperationException ex) { threw = ex.Message.Contains("inside the source folder"); }
                T.Check(threw, "build checks: an output folder inside the source is refused");

                p = BuildProject(dir, src);
                p.InstallerFile = "missing.msi";
                threw = false;
                try { PsadtBuilder.Build(p, null, null); } catch (InvalidOperationException ex) { threw = ex.Message.Contains("not found"); }
                T.Check(threw, "build checks: a missing installer is refused");

                p = BuildProject(dir, src);
                p.OutputFolder = null;
                threw = false;
                try { PsadtBuilder.Build(p, null, null); } catch (InvalidOperationException) { threw = true; }
                T.Check(threw, "build checks: no output folder is refused");

                p = BuildProject(dir, src);
                p.AppName = "";
                threw = false;
                try { PsadtBuilder.Build(p, null, null); } catch (InvalidOperationException) { threw = true; }
                T.Check(threw, "build checks: no app name is refused");

                p = BuildProject(dir, src);
                p.OutputFolder = Path.Combine(dir, "bad-template");
                threw = false;
                try { PsadtBuilder.Build(p, Path.Combine(dir, "nothing-here"), null); } catch (InvalidOperationException ex) { threw = ex.Message.Contains(PsadtToolkit.ScriptName); }
                T.Check(threw, "build checks: a template folder without the script is refused");

            }
            finally { Wp4Fixtures.Delete(dir); }
        }
    }
}
