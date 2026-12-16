namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;

    // A fake IHttp: answers from a table, records what was asked, and writes downloads from a table. No network.
    public sealed class FakeWingetHttp : IQuarantineHttp
    {
        public Dictionary<string, HttpResult> Answers = new Dictionary<string, HttpResult>(StringComparer.Ordinal);
        public Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        public List<string> Requests = new List<string>();
        public List<string> Downloads = new List<string>();

        public void Text(string url, string text)
        {
            HttpResult r = new HttpResult();
            r.Status = 200;
            r.Text = text;
            Answers[url] = r;
        }

        public HttpResult GetText(string url, IDictionary<string, string> headers, long maxBytes, CancellationToken cancel)
        {
            Requests.Add(url);
            HttpResult r;
            if (Answers.TryGetValue(url, out r)) return r;
            HttpResult nf = new HttpResult();
            nf.Status = 404;
            nf.Error = "Not found";
            return nf;
        }

        public HttpResult Download(string url, string targetFile, string expectedSha256, long maxBytes, Action<long, long> progress, CancellationToken cancel)
        {
            return Download(url, targetFile, expectedSha256, maxBytes, progress, cancel, null);
        }

        public HttpResult Download(string url, string targetFile, string expectedSha256, long maxBytes, Action<long, long> progress, CancellationToken cancel, string quarantineFile)
        {
            Downloads.Add(url);
            HttpResult r = new HttpResult();
            byte[] data;
            if (!Files.TryGetValue(url, out data))
            {
                r.Status = 404;
                r.Error = "Not found";
                return r;
            }
            string sha = WingetTests.Sha(data);
            r.Sha256 = sha;
            r.Bytes = data.Length;
            if (!string.IsNullOrEmpty(expectedSha256) && !string.Equals(expectedSha256, sha, StringComparison.OrdinalIgnoreCase))
            {
                r.Status = -2;
                r.Error = "The hash does not match.";
                if (!string.IsNullOrEmpty(quarantineFile)) File.WriteAllBytes(quarantineFile, data);
                return r;
            }
            File.WriteAllBytes(targetFile, data);
            r.Status = 200;
            return r;
        }
    }

    public static class WingetTests
    {
        const string Id = "ExampleSoftware.ExampleNotes";
        const string TreeLatest = "https://api.github.com/repos/microsoft/winget-pkgs/git/trees/master:manifests/e/ExampleSoftware/ExampleNotes?recursive=1";
        const string Raw = "https://raw.githubusercontent.com/microsoft/winget-pkgs/master/manifests/e/ExampleSoftware/ExampleNotes/";

        public static string Sha(byte[] data)
        {
            using (SHA256 s = SHA256.Create())
            {
                StringBuilder b = new StringBuilder();
                foreach (byte x in s.ComputeHash(data)) b.Append(x.ToString("X2"));
                return b.ToString();
            }
        }

        static string Y(params string[] lines)
        {
            return string.Join("\n", lines) + "\n";
        }

        const string Hash1 = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";

        static string VersionYaml(string v)
        {
            return Y("PackageIdentifier: " + Id, "PackageVersion: " + v, "DefaultLocale: en-US", "ManifestType: version", "ManifestVersion: 1.6.0");
        }

        static string InstallerYaml(string v, string url, string sha)
        {
            return Y(
                "# Created with a test",
                "PackageIdentifier: " + Id,
                "PackageVersion: " + v,
                "InstallerType: inno",
                "Scope: machine",
                "InstallerSwitches:",
                "  Custom: /LOG=\"C:\\Temp\\notes.log\"",
                "Installers:",
                "- Architecture: x64",
                "  InstallerUrl: " + url,
                "  InstallerSha256: " + sha,
                "- Architecture: x86",
                "  InstallerType: msi",
                "  Scope: user",
                "  InstallerUrl: https://downloads.example.com/ExampleNotes-" + v + "-x86.msi",
                "  InstallerSha256: " + Hash1,
                "  ProductCode: '{6F1C2B3A-1111-4222-8333-444455556666}'",
                "  AppsAndFeaturesEntries:",
                "  - DisplayName: Example Notes",
                "    UpgradeCode: '{AAAA2B3A-1111-4222-8333-444455556666}'",
                "ManifestType: installer",
                "ManifestVersion: 1.6.0");
        }

        static string LocaleYaml(string v)
        {
            return Y(
                "PackageIdentifier: " + Id,
                "PackageVersion: " + v,
                "PackageLocale: en-US",
                "Publisher: Example Software",
                "PublisherUrl: https://example.com/",
                "PackageName: Example Notes",
                "PackageUrl: https://example.com/notes",
                "License: Proprietary",
                "ShortDescription: Note taking app.",
                "Description: |-",
                "  Take notes.",
                "  Keep them.",
                "Moniker: examplenotes",
                "Tags:",
                "- notes",
                "- sample",
                "ManifestType: defaultLocale",
                "ManifestVersion: 1.6.0");
        }

        public static void Run()
        {
            Yaml();
            Versions();
            Manifests();
            Switches();
            Builder();
            Architectures();
            Paths();
            Catalog();
            Search();
            Download();
        }

        // ---------- YAML ----------

        static void Yaml()
        {
            string doc = Y(
                "# comment",
                "---",
                "Name: Example Notes   # trailing comment",
                "Url: https://example.com/a#b",
                "Quoted: \"line\\none \\u0041\"",
                "Single: 'it''s'",
                "Empty:",
                "Tilde: ~",
                "Version: 1.10",
                "Folded: >-",
                "  one",
                "  two",
                "",
                "  three",
                "Literal: |",
                "  a",
                "   b",
                "",
                "Next: x",
                "Flow: [x64, 'arm64', \"x86\"]",
                "Empty flow: []",
                "Long: first",
                "  second",
                "Items:",
                "- a",
                "- b # c",
                "- Key: v",
                "  Other: w",
                "- - nested",
                "  - list",
                "Deep:",
                "  Inner:",
                "    - 1",
                "    - 2",
                "  Back: yes");
            Dictionary<string, object> d = WingetYaml.ParseMap(doc);
            T.Equal("Example Notes", WingetYaml.Str(d, "Name"), "yaml plain scalar and comment");
            T.Equal("https://example.com/a#b", WingetYaml.Str(d, "Url"), "yaml hash inside a word is kept");
            T.Equal("line\none A", WingetYaml.Str(d, "Quoted"), "yaml double quoted escapes");
            T.Equal("it's", WingetYaml.Str(d, "Single"), "yaml single quoted");
            T.Check(d.ContainsKey("Empty") && d["Empty"] == null, "yaml empty value is null");
            T.Check(d["Tilde"] == null, "yaml tilde is null");
            T.Equal("1.10", WingetYaml.Str(d, "Version"), "yaml keeps 1.10 as text");
            T.Equal("one two\nthree", WingetYaml.Str(d, "Folded"), "yaml folded block");
            T.Equal("a\n b\n", WingetYaml.Str(d, "Literal"), "yaml literal block keeps the clip newline");
            T.Equal("x", WingetYaml.Str(d, "Next"), "yaml key after a block");
            List<string> flow = WingetYaml.Strings(d, "Flow");
            T.Equal(3, flow.Count, "yaml flow count");
            T.Equal("arm64", flow[1], "yaml flow quoted item");
            T.Equal(0, WingetYaml.Strings(d, "Empty flow").Count, "yaml empty flow");
            T.Equal("first second", WingetYaml.Str(d, "Long"), "yaml plain scalar over two lines");
            List<object> items = WingetYaml.List(d["Items"]);
            T.Equal(4, items.Count, "yaml sequence length");
            T.Equal("b", items[1], "yaml sequence item with comment");
            T.Equal("w", WingetYaml.Str(WingetYaml.Map(items[2]), "Other"), "yaml sequence of mappings");
            T.Equal("list", (string)WingetYaml.List(items[3])[1], "yaml nested sequence");
            Dictionary<string, object> deep = WingetYaml.Map(d["Deep"]);
            T.Equal("yes", WingetYaml.Str(deep, "Back"), "yaml back to the outer key");
            T.Equal("2", (string)WingetYaml.List(WingetYaml.Map(deep)["Inner"])[1], "yaml deep list");
            T.Check(WingetYaml.ParseMap("name: x")["NAME"] != null, "yaml keys compare without case");

            T.Check(Throws("a:\n\tb: 1"), "yaml tab indent refused");
            T.Check(Throws("a: &x 1"), "yaml anchor refused");
            T.Check(Throws("a: {b: 1}"), "yaml flow mapping refused");
            T.Check(Throws("a: \"open"), "yaml open quote refused");
            T.Check(Throws("a: 1\n b: 2\nc"), "yaml bad structure refused");
            try { WingetYaml.Parse("a: 1\n  - x\nb: &y 2"); T.Check(false, "yaml error expected"); }
            catch (FormatException ex) { T.Check(ex.Message.StartsWith("Line ", StringComparison.Ordinal), "yaml error has a line number: " + ex.Message); }
            T.Check(WingetYaml.ParseMap("").Count == 0, "yaml empty document");
        }

        static bool Throws(string yaml)
        {
            try { WingetYaml.Parse(yaml); return false; }
            catch (FormatException) { return true; }
        }

        // ---------- version order ----------

        static void Versions()
        {
            T.Check(WingetVersion.Compare("4.10.0", "4.2.0") > 0, "version 4.10.0 is newer than 4.2.0");
            T.Check(WingetVersion.Compare("1.0", "1.0.0") == 0, "version 1.0 equals 1.0.0");
            T.Check(WingetVersion.Compare("1.0.0-beta", "1.0.0") < 0, "version pre-release is older");
            T.Check(WingetVersion.Compare("v2.0", "1.9.9") > 0, "version with v prefix");
            T.Check(WingetVersion.Compare("2024.05.01", "2024.5.1") == 0, "version leading zeros");
            List<string> l = new List<string>(new string[] { "4.1.0", "4.10.0", "4.2.0", "3.9" });
            WingetVersion.SortNewestFirst(l);
            T.Equal("4.10.0,4.2.0,4.1.0,3.9", string.Join(",", l.ToArray()), "versions sorted newest first");
        }

        // ---------- manifests ----------

        static void Manifests()
        {
            WingetManifest m = WingetManifest.Merge(VersionYaml("4.2.0"), InstallerYaml("4.2.0", "https://downloads.example.com/ExampleNotes-4.2.0.exe", Hash1), LocaleYaml("4.2.0"));
            T.Equal(Id, m.Id, "merged id");
            T.Equal("4.2.0", m.Version, "merged version");
            T.Equal("Example Notes", m.Name, "merged name from the locale file");
            T.Equal("Example Software", m.Publisher, "merged publisher");
            T.Equal("https://example.com/notes", m.PackageUrl, "merged package url");
            T.Equal("Take notes.\nKeep them.", m.Description, "merged description block");
            T.Equal("en-US", m.DefaultLocale, "merged default locale");
            T.Equal(2, m.Tags.Count, "merged tags");
            T.Equal(2, m.Installers.Count, "merged installer count");

            WingetInstaller x64 = m.Installers[0];
            T.Equal("x64", x64.Architecture, "installer arch");
            T.Equal("inno", x64.InstallerType, "root-level installer type is inherited");
            T.Equal("machine", x64.Scope, "root-level scope is inherited");
            T.Equal("/LOG=\"C:\\Temp\\notes.log\"", x64.Custom, "root-level switches are inherited");
            T.Equal(Hash1, x64.Sha256, "installer hash");

            WingetInstaller x86 = m.Installers[1];
            T.Equal("msi", x86.InstallerType, "installer type overrides the root");
            T.Equal("user", x86.Scope, "installer scope overrides the root");
            T.Equal("{6F1C2B3A-1111-4222-8333-444455556666}", x86.ProductCode, "product code");
            T.Equal("{AAAA2B3A-1111-4222-8333-444455556666}", x86.UpgradeCode, "upgrade code from Apps and features");
            T.Equal("/LOG=\"C:\\Temp\\notes.log\"", x86.Custom, "custom switch reaches the second installer");

            string single = Y(
                "PackageIdentifier: " + Id,
                "PackageVersion: 1.0.0",
                "PackageName: Example Notes",
                "Publisher: Example Software",
                "License: MIT",
                "ShortDescription: Notes.",
                "Installers:",
                "- Architecture: x64",
                "  InstallerType: zip",
                "  NestedInstallerType: portable",
                "  NestedInstallerFiles:",
                "  - RelativeFilePath: notes/notes.exe",
                "  InstallerUrl: https://downloads.example.com/n.zip",
                "  InstallerSha256: " + Hash1,
                "  InstallerSwitches:",
                "    SilentWithProgress: /passive",
                "ManifestType: singleton");
            WingetManifest s = WingetManifest.Parse(single);
            T.Equal("1.0.0", s.Version, "singleton version");
            T.Equal("portable", s.Installers[0].EffectiveType, "zip uses the nested type");
            T.Equal("notes/notes.exe", s.Installers[0].NestedInstallerFiles[0], "nested file");
            T.Equal("/passive", s.Installers[0].SilentWithProgress, "silent with progress");

            bool threw = false;
            try { WingetManifest.Parse("PackageVersion: 1"); } catch (FormatException) { threw = true; }
            T.Check(threw, "manifest without an id is refused");
            threw = false;
            try { WingetManifest.Parse("PackageIdentifier: A.B\nPackageVersion: 1"); } catch (FormatException) { threw = true; }
            T.Check(threw, "manifest without installers is refused");
        }

        // ---------- switches ----------

        static void Switches()
        {
            string w;
            T.Equal("msiexec /i \"a.msi\" /qn /norestart", WingetPackageBuilder.DefaultSilent("msi", "a.msi", out w), "default msi");
            T.Equal("msiexec /i \"a.msi\" /qn /norestart", WingetPackageBuilder.DefaultSilent("wix", "a.msi", out w), "default wix");
            T.Equal("setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-", WingetPackageBuilder.DefaultSilent("inno", "setup.exe", out w), "default inno");
            T.Equal("setup.exe /S", WingetPackageBuilder.DefaultSilent("nullsoft", "setup.exe", out w), "default nullsoft");
            T.Equal("\"my setup.exe\" /quiet /norestart", WingetPackageBuilder.DefaultSilent("burn", "my setup.exe", out w), "default burn quotes a name with a space");
            T.Check(WingetPackageBuilder.DefaultSilent("exe", "setup.exe", out w) == null && w != null, "exe has no default and a warning");
            T.Check(WingetPackageBuilder.DefaultSilent("msix", "a.msix", out w) == null && w.StartsWith("Not a Win32 app", StringComparison.Ordinal), "msix is not a Win32 app");
            T.Check(WingetPackageBuilder.DefaultSilent("appx", "a.appx", out w) == null && w.StartsWith("Not a Win32 app", StringComparison.Ordinal), "appx is not a Win32 app");
            T.Check(WingetPackageBuilder.DefaultSilent("portable", "a.exe", out w) == null && w == "Needs a script to copy it.", "portable needs a script");

            WingetInstaller i = new WingetInstaller();
            i.InstallerType = "exe";
            i.Silent = "/silent";
            i.Custom = "/NOUPDATE";
            List<string> warn = new List<string>();
            T.Equal("setup.exe /silent /NOUPDATE", WingetPackageBuilder.InstallCommand(i, "setup.exe", warn), "manifest switches win over the defaults");
            T.Equal(0, warn.Count, "no warning when the manifest has switches");
            i.Silent = null;
            i.SilentWithProgress = "/passive";
            T.Equal("setup.exe /passive /NOUPDATE", WingetPackageBuilder.InstallCommand(i, "setup.exe", warn), "progress switch is the second choice");
            T.Equal(1, warn.Count, "progress switch warns");
            i.InstallerType = "zip";
            i.NestedInstallerType = "nullsoft";
            i.Silent = null;
            i.SilentWithProgress = null;
            i.Custom = null;
            T.Equal("setup.exe /S", WingetPackageBuilder.InstallCommand(i, "setup.exe", new List<string>()), "zip uses the nested type");
        }

        // ---------- AppPackage ----------

        static void Architectures()
        {
            T.Equal("x64,x86", WingetPackageBuilder.MapArchitecture("x86"), "winget x86 is offered to x64 and x86 devices");
            T.Equal("x64", WingetPackageBuilder.MapArchitecture("x64"), "winget x64 stays x64");
            T.Equal("arm64", WingetPackageBuilder.MapArchitecture("arm64"), "winget arm64 stays arm64");
            T.Equal("x64,x86", WingetPackageBuilder.MapArchitecture("arm"), "winget arm (32-bit) is not mapped to arm64");
            T.Equal("x64,x86", WingetPackageBuilder.MapArchitecture("neutral"), "winget neutral");
            T.Equal("x64,x86", WingetPackageBuilder.MapArchitecture(null), "no architecture");
            T.Equal("x64,x86", WingetPackageBuilder.MapArchitecture(" X86 "), "architecture ignores case and spaces");
        }

        static void Builder()
        {
            WingetManifest m = WingetManifest.Merge(VersionYaml("4.2.0"), InstallerYaml("4.2.0", "https://downloads.example.com/ExampleNotes-4.2.0.exe", Hash1), LocaleYaml("4.2.0"));
            string dir = Path.Combine(Path.GetTempPath(), "pvwg-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Func<string, AppPackage> saved = Services.GuessPackage;
            try
            {
                Directory.CreateDirectory(dir);
                // exe (inno, machine)
                string exe = Path.Combine(dir, "ExampleNotes-4.2.0.exe");
                AppPackage p = WingetPackageBuilder.Build(m, m.Installers[0], exe);
                T.Equal("Example Notes", p.Name, "package name");
                T.Equal("Example Software", p.Publisher, "package publisher");
                T.Equal("4.2.0", p.Version, "package version");
                T.Equal("Take notes.\nKeep them.", p.Description, "package description");
                T.Equal("https://example.com/notes", p.InformationUrl, "package information url");
                T.Equal(dir, p.SourceFolder, "package source folder");
                T.Equal("ExampleNotes-4.2.0.exe", p.SetupFile, "package setup file");
                T.Equal("ExampleNotes-4.2.0.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /LOG=\"C:\\Temp\\notes.log\"", p.InstallCommand, "package install command from inno defaults and the custom switch");
                T.Check(string.IsNullOrEmpty(p.UninstallCommand), "no uninstall command for an exe");
                T.Equal(0, p.Detection.Count, "no detection rule for an exe");
                T.Check(p.Notes != null && p.Notes.Contains("Test in Sandbox"), "the note points to Test in Sandbox");
                T.Equal("x64", p.Architectures, "package architecture");
                T.Equal(InstallContext.System, p.Context, "package context machine");
                T.Equal(Id, p.WingetId, "winget id");
                T.Equal("4.2.0", p.WingetVersion, "winget version");
                T.Equal(Hash1, p.InstallerSha256, "installer hash");
                T.Equal("https://downloads.example.com/ExampleNotes-4.2.0.exe", p.InstallerUrl, "installer url");

                // msi (user scope, product code from the manifest)
                string msi = Path.Combine(dir, "ExampleNotes-4.2.0-x86.msi");
                p = WingetPackageBuilder.Build(m, m.Installers[1], msi);
                T.Equal(InstallContext.User, p.Context, "package context user");
                T.Equal("x64,x86", p.Architectures, "package arch x86 runs on x64 too");
                T.Equal("msiexec /i \"ExampleNotes-4.2.0-x86.msi\" /qn /norestart /LOG=\"C:\\Temp\\notes.log\"", p.InstallCommand, "msi install command");
                T.Equal("msiexec /x {6F1C2B3A-1111-4222-8333-444455556666} /qn /norestart", p.UninstallCommand, "msi uninstall command");
                T.Equal(1, p.Detection.Count, "msi detection rule count");
                T.Equal(RuleKind.MsiProductCode, p.Detection[0].Kind, "msi detection rule kind");
                T.Equal("{6F1C2B3A-1111-4222-8333-444455556666}", p.Detection[0].ProductCode, "msi detection rule code");
                T.Equal("{AAAA2B3A-1111-4222-8333-444455556666}", p.UpgradeCode, "upgrade code");
                T.Check(p.IsMsi, "msi flag");

                // the MSI file itself, read by the guess service
                File.WriteAllText(msi, "x");
                Services.GuessPackage = delegate (string path)
                {
                    AppPackage g = new AppPackage();
                    g.IsMsi = true;
                    g.ProductCode = "{9999AAAA-1111-4222-8333-444455556666}";
                    g.UpgradeCode = "{BBBBAAAA-1111-4222-8333-444455556666}";
                    return g;
                };
                p = WingetPackageBuilder.Build(m, m.Installers[1], msi);
                T.Equal("{9999AAAA-1111-4222-8333-444455556666}", p.ProductCode, "guess fills the product code");
                T.Equal("{9999AAAA-1111-4222-8333-444455556666}", p.Detection[0].ProductCode, "guess replaces the detection code");
                T.Equal("msiexec /x {9999AAAA-1111-4222-8333-444455556666} /qn /norestart", p.UninstallCommand, "guess fills the uninstall command");
                T.Equal("{BBBBAAAA-1111-4222-8333-444455556666}", p.UpgradeCode, "guess fills the upgrade code");
                Services.GuessPackage = delegate (string path) { throw new InvalidOperationException("unreadable"); };
                List<string> warnings = new List<string>();
                p = WingetPackageBuilder.Build(m, m.Installers[1], msi, warnings);
                T.Check(warnings.Exists(delegate (string w) { return w.Contains("unreadable"); }), "a guess that fails becomes a warning");

                // msix
                WingetInstaller ix = new WingetInstaller();
                ix.InstallerType = "msix";
                ix.Architecture = "arm64";
                ix.Url = "https://downloads.example.com/n.msix";
                ix.Sha256 = Hash1;
                p = WingetPackageBuilder.Build(m, ix, Path.Combine(dir, "n.msix"));
                T.Check(string.IsNullOrEmpty(p.InstallCommand), "msix has no install command");
                T.Check(p.Notes.StartsWith("Not a Win32 app", StringComparison.Ordinal), "msix note");
                T.Equal("arm64", p.Architectures, "arm64 architecture");
            }
            finally
            {
                Services.GuessPackage = saved;
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        // ---------- ids and paths ----------

        static void Paths()
        {
            T.Equal("manifests/e/ExampleSoftware/ExampleNotes", GitHubCatalog.PackagePath(Id), "package path");
            T.Equal("manifests/7/7zip/7zip", GitHubCatalog.PackagePath("7zip.7zip"), "package path for a digit");
            T.Equal("manifests/s/Sample/Sync/Pro", GitHubCatalog.PackagePath("Sample.Sync.Pro"), "package path with three parts");
            T.Check(!GitHubCatalog.IsValidId("../x"), "id with slashes is refused");
            T.Check(!GitHubCatalog.IsValidId("a..b"), "id with an empty part is refused");
            T.Check(!GitHubCatalog.IsValidId("a b.c"), "id with a space is refused");
            T.Check(GitHubCatalog.IsValidId("Demo.Viewer-2_x+"), "id with a dash, underscore and plus");
            bool threw = false;
            try { GitHubCatalog.PackagePath("nodot/../x"); } catch (WingetException) { threw = true; }
            T.Check(threw, "path of a bad id throws");
            T.Equal(Raw + "4.2.0/" + Id + ".installer.yaml", GitHubCatalog.ManifestFileUrl("manifests/e/ExampleSoftware/ExampleNotes", "4.2.0", Id + ".installer.yaml"), "manifest url");
        }

        // ---------- GitHub catalog ----------

        static string TreeJson()
        {
            string[] files =
            {
                "4.1.0/" + Id + ".installer.yaml", "4.1.0/" + Id + ".yaml", "4.1.0/" + Id + ".locale.en-US.yaml",
                "4.2.0/" + Id + ".installer.yaml", "4.2.0/" + Id + ".yaml", "4.2.0/" + Id + ".locale.en-US.yaml",
                "4.10.0/" + Id + ".installer.yaml", "4.10.0/" + Id + ".yaml", "4.10.0/" + Id + ".locale.en-US.yaml",
                "4.3.0/" + Id + ".locale.en-US.yaml",
                "Extra/1.0/" + Id + ".Extra.installer.yaml"
            };
            StringBuilder b = new StringBuilder("{\"sha\":\"abc\",\"truncated\":false,\"tree\":[{\"path\":\"4.1.0\",\"type\":\"tree\"}");
            foreach (string f in files) b.Append(",{\"path\":\"" + f + "\",\"type\":\"blob\"}");
            return b.Append("]}").ToString();
        }

        static FakeWingetHttp Repo()
        {
            FakeWingetHttp http = new FakeWingetHttp();
            http.Text(TreeLatest, TreeJson());
            http.Text(Raw + "4.10.0/" + Id + ".yaml", VersionYaml("4.10.0"));
            http.Text(Raw + "4.10.0/" + Id + ".installer.yaml", InstallerYaml("4.10.0", "https://downloads.example.com/ExampleNotes-4.10.0.exe", Hash1));
            http.Text(Raw + "4.10.0/" + Id + ".locale.en-US.yaml", LocaleYaml("4.10.0"));
            http.Text(Raw + "4.2.0/" + Id + ".yaml", Y(
                "PackageIdentifier: " + Id, "PackageVersion: 4.2.0", "PackageName: Example Notes", "Publisher: Example Software",
                "License: MIT", "ShortDescription: Notes.", "Installers:", "- Architecture: x64", "  InstallerType: nullsoft",
                "  InstallerUrl: https://downloads.example.com/ExampleNotes-4.2.0.exe", "  InstallerSha256: " + Hash1));
            return http;
        }

        static void Catalog()
        {
            FakeWingetHttp http = Repo();
            GitHubCatalog cat = new GitHubCatalog(http);
            WingetPackage p = cat.Find(Id, CancellationToken.None);
            T.Check(p != null, "find returns the package");
            T.Equal(Id, p.Id, "found id");
            T.Equal("4.10.0,4.2.0,4.1.0", string.Join(",", p.Versions.ToArray()), "versions newest first, only folders with an installer or version file");
            T.Equal("4.10.0", p.LatestVersion, "latest version");
            T.Equal("Example Notes", p.Name, "name from the latest manifest");
            T.Equal("examplenotes", p.Moniker, "moniker from the latest manifest");
            T.Equal(TreeLatest, http.Requests[0], "one tree call for the package");

            int before = http.Requests.Count;
            WingetManifest m = cat.GetManifest(Id, "4.10.0", CancellationToken.None);
            T.Equal(before, http.Requests.Count, "the manifest that find read is cached");
            T.Equal(2, m.Installers.Count, "merged manifest from three files");
            T.Equal("Example Notes", m.Name, "manifest name");

            WingetManifest single = cat.GetManifest(Id, "4.2.0", CancellationToken.None);
            T.Equal("nullsoft", single.Installers[0].InstallerType, "singleton file");
            T.Check(cat.GetManifest(Id, "9.9.9", CancellationToken.None) == null, "a version that is not there gives null");

            // the user types the id in lower case: the folder is found by walking the listing
            FakeWingetHttp h2 = Repo();
            h2.Text("https://api.github.com/repos/microsoft/winget-pkgs/git/trees/master:manifests/e", "{\"tree\":[{\"path\":\"ExampleSoftware\",\"type\":\"tree\"},{\"path\":\"Other\",\"type\":\"tree\"}]}");
            h2.Text("https://api.github.com/repos/microsoft/winget-pkgs/git/trees/master:manifests/e/ExampleSoftware", "{\"tree\":[{\"path\":\"ExampleNotes\",\"type\":\"tree\"}]}");
            GitHubCatalog c2 = new GitHubCatalog(h2);
            WingetPackage q = c2.Find("examplesoftware.examplenotes", CancellationToken.None);
            T.Check(q != null, "find with other capitals");
            T.Equal(Id, q.Id, "capitals of the repository are used");
            T.Equal("4.10.0", q.LatestVersion, "versions found after the walk");

            // unknown id
            T.Check(new GitHubCatalog(new FakeWingetHttp()).Find("Nothing.Here", CancellationToken.None) == null, "unknown id gives null");

            // bad id
            bool threw = false;
            try { cat.Find("not an id", CancellationToken.None); } catch (WingetException) { threw = true; }
            T.Check(threw, "bad id throws");

            // rate limit
            FakeWingetHttp limited = new FakeWingetHttp();
            HttpResult r = new HttpResult();
            r.Status = 403;
            r.Headers["X-RateLimit-Remaining"] = "0";
            r.Headers["X-RateLimit-Reset"] = "1893456000";
            limited.Answers[TreeLatest] = r;
            try
            {
                new GitHubCatalog(limited).Find(Id, CancellationToken.None);
                T.Check(false, "rate limit expected");
            }
            catch (WingetException ex)
            {
                T.Check(ex.RateLimited, "rate limit flag");
                T.Equal(new DateTime(2030, 1, 1, 0, 0, 0, DateTimeKind.Utc), ex.ResetUtc, "reset time");
                T.Check(ex.Message.StartsWith("GitHub's limit for this network is used up until ", StringComparison.Ordinal), "rate limit text: " + ex.Message);
            }
            HttpResult plain403 = new HttpResult();
            plain403.Status = 403;
            plain403.Headers["X-RateLimit-Remaining"] = "12";
            FakeWingetHttp forbidden = new FakeWingetHttp();
            forbidden.Answers[TreeLatest] = plain403;
            try { new GitHubCatalog(forbidden).Find(Id, CancellationToken.None); T.Check(false, "403 expected"); }
            catch (WingetException ex) { T.Check(!ex.RateLimited, "a 403 with calls left is not a rate limit"); }
            HttpResult down = new HttpResult();
            down.Status = 0;
            down.Error = "No connection.";
            FakeWingetHttp offline = new FakeWingetHttp();
            offline.Answers[TreeLatest] = down;
            try { new GitHubCatalog(offline).Find(Id, CancellationToken.None); T.Check(false, "offline expected"); }
            catch (WingetException ex) { T.Check(ex.Message.Contains("No connection."), "offline text"); }
        }

        static void Search()
        {
            FakeWingetHttp http = new FakeWingetHttp();
            string api = "https://api.github.com/repos/microsoft/winget-pkgs/git/trees/master:";
            http.Text(api + "manifests/e", "{\"tree\":[{\"path\":\"ExampleSoftware\",\"type\":\"tree\"},{\"path\":\"ExamplesLtd\",\"type\":\"tree\"},{\"path\":\"Other\",\"type\":\"tree\"},{\"path\":\"readme.md\",\"type\":\"blob\"}]}");
            http.Text(api + "manifests/e/ExampleSoftware", "{\"tree\":[{\"path\":\"ExampleNotes\",\"type\":\"tree\"},{\"path\":\"SampleSync\",\"type\":\"tree\"}]}");
            http.Text(api + "manifests/e/ExamplesLtd", "{\"tree\":[{\"path\":\"Viewer\",\"type\":\"tree\"}]}");
            GitHubCatalog cat = new GitHubCatalog(http);

            List<WingetPackage> r = cat.Search("examplesoftware.notes", CancellationToken.None);
            T.Equal(1, r.Count, "search by id part count");
            T.Equal(Id, r[0].Id, "search by id part");

            r = cat.Search("ExampleSoftware.", CancellationToken.None);
            T.Equal(2, r.Count, "search by publisher with a dot");

            r = cat.Search("example", CancellationToken.None);
            T.Equal(3, r.Count, "search by publisher name lists the packages of every matching publisher");
            T.Equal("ExamplesLtd.Viewer", r[0].Id, "search order: publishers by name");

            T.Equal(0, cat.Search("x", CancellationToken.None).Count, "one letter is not searched");
            T.Equal(0, cat.Search("a/b", CancellationToken.None).Count, "bad characters are not searched");
            T.Equal(0, cat.Search("zzz", CancellationToken.None).Count, "no publisher gives no result");
            int calls = http.Requests.Count;
            cat.Search("example", CancellationToken.None);
            T.Equal(calls, http.Requests.Count, "listings are cached for the next search");
        }

        // ---------- download ----------

        static void Download()
        {
            WingetManifest m = WingetManifest.Merge(VersionYaml("4.2.0"), InstallerYaml("4.2.0", "https://downloads.example.com/ExampleNotes-4.2.0.exe", Hash1), LocaleYaml("4.2.0"));
            byte[] data = Encoding.ASCII.GetBytes("installer bytes");
            m.Installers[0].Sha256 = Sha(data).ToLowerInvariant();
            FakeWingetHttp http = new FakeWingetHttp();
            http.Files[m.Installers[0].Url] = data;
            string root = Path.Combine(Path.GetTempPath(), "pvdl-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                string expected = Path.Combine(Path.Combine(Path.Combine(Path.Combine(root, Id), "4.2.0"), "x64-machine"), "ExampleNotes-4.2.0.exe");
                T.Equal(expected, WingetDownload.TargetFile(root, m, m.Installers[0]), "download target path");
                string file = WingetDownload.Download(http, m, m.Installers[0], root, null, CancellationToken.None);
                T.Equal(expected, file, "download returns the file");
                T.Check(File.Exists(file), "downloaded file exists");
                T.Equal(1, http.Downloads.Count, "one download");
                WingetDownload.Download(http, m, m.Installers[0], root, null, CancellationToken.None);
                T.Equal(1, http.Downloads.Count, "a file with the right hash is not downloaded again");

                // hash mismatch
                WingetInstaller bad = m.Installers[1];
                http.Files[bad.Url] = data;
                try { WingetDownload.Download(http, m, bad, root, null, CancellationToken.None); T.Check(false, "mismatch expected"); }
                catch (WingetMismatchException ex)
                {
                    T.Check(ex.Message.Contains("did not match"), "mismatch text: " + ex.Message);
                    WingetMismatch.Discard(ex.Facts);
                }
                T.Check(!File.Exists(WingetDownload.TargetFile(root, m, bad)), "nothing is left after a mismatch");

                // no hash, no https, path tricks
                WingetInstaller nohash = new WingetInstaller();
                nohash.Url = "https://downloads.example.com/a.exe";
                try { WingetDownload.Download(http, m, nohash, root, null, CancellationToken.None); T.Check(false, "no hash expected"); }
                catch (WingetException ex) { T.Check(ex.Message.Contains("no SHA256"), "no hash text"); }
                WingetInstaller plain = new WingetInstaller();
                plain.Url = "http://downloads.example.com/a.exe";
                plain.Sha256 = Hash1;
                try { WingetDownload.Download(http, m, plain, root, null, CancellationToken.None); T.Check(false, "http expected"); }
                catch (WingetException ex) { T.Check(ex.Message.Contains("https"), "http text"); }
                WingetManifest evil = new WingetManifest();
                evil.Id = "..\\..\\Evil";
                evil.Version = "../1";
                WingetInstaller ei = new WingetInstaller();
                ei.Architecture = "x64";
                ei.Url = "https://downloads.example.com/..%2f..%2fx.exe";
                string target = Path.GetFullPath(WingetDownload.TargetFile(root, evil, ei));
                T.Check(target.StartsWith(Path.GetFullPath(root), StringComparison.Ordinal), "target stays in the download folder: " + target);

                // a server error
                WingetInstaller missing = new WingetInstaller();
                missing.Url = "https://downloads.example.com/gone.exe";
                missing.Sha256 = Hash1;
                try { WingetDownload.Download(http, m, missing, root, null, CancellationToken.None); T.Check(false, "404 expected"); }
                catch (WingetException ex) { T.Check(ex.Message.StartsWith("The download failed", StringComparison.Ordinal), "download failed text"); }

                T.Equal("ExampleNotes-4.2.0.exe", WingetDownload.FileName(m, m.Installers[0]), "file name from the url");
                WingetInstaller noname = new WingetInstaller();
                noname.Url = "https://downloads.example.com/get";
                noname.InstallerType = "msi";
                T.Equal(Id + "-4.2.0.msi", WingetDownload.FileName(m, noname), "file name from the type when the url has none");
            }
            finally
            {
                try { Directory.Delete(root, true); } catch (Exception) { }
            }
        }
    }
}
