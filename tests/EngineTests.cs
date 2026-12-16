namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    // The 0.0.2 engine checks (MSI build, .intunewin, EXE resources, script EXE, analyze, GUIDs) on generated temp files.
    public static class EngineTests
    {
        public static void Run()
        {
            Msi();
            Intune();
            Res();
            Script();
            Analyze();
            Guids();
        }

        static VersionFields Fields()
        {
            VersionFields v = new VersionFields();
            v.FileVersion = "3.4.5.6";
            v.ProductVersion = "3.4.5";
            v.CompanyName = "Example Software";
            v.ProductName = "PackVice Test";
            v.FileDescription = "Ærø test æøå";
            v.LegalCopyright = "MIT";
            v.OriginalFilename = "test.exe";
            v.InternalName = "test";
            v.Comments = "x";
            return v;
        }

        static void Msi()
        {
            if (!MsiTools.HaveMsiTools) { T.Skip("engine msi build (msibuild, msiinfo or gcab missing)"); return; }
            string dir = MsiTools.TempDir();
            try
            {
                string src = Path.Combine(dir, "src");
                Directory.CreateDirectory(Path.Combine(src, "sub"));
                File.WriteAllText(Path.Combine(src, "app.exe"), "MZ example");
                File.WriteAllText(Path.Combine(src, "sub", "readme.txt"), "hello");
                File.WriteAllText(Path.Combine(src, "tool.ps1"), "Write-Output 1");
                string msi = MsiTools.BuildDemoMsi(src, Path.Combine(dir, "demo.msi"), false);
                T.Check(File.Exists(msi) && new FileInfo(msi).Length > 1000, "msi: the MSI file is written");
                string props = MsiTools.Run("msiinfo", "export", msi, "Property");
                T.Check(props.Contains("ProductName\tExample Notes"), "msi: ProductName property");
                T.Check(props.Contains("ProductVersion\t1.2.3"), "msi: ProductVersion property");
                T.Check(props.Contains("UpgradeCode\t{11111111-2222-3333-4444-555555555555}"), "msi: UpgradeCode property");
                string files = MsiTools.Run("msiinfo", "export", msi, "File");
                T.Check(files.Contains("readme.txt") && files.Contains("app.exe"), "msi: File table has the files");
                string sc = MsiTools.Run("msiinfo", "export", msi, "Shortcut");
                T.Check(sc.Contains("Example Notes"), "msi: shortcut row");

                string wrap = MsiTools.BuildDemoMsi(src, Path.Combine(dir, "wrap.msi"), true);
                string ca = MsiTools.Run("msiinfo", "export", wrap, "CustomAction");
                T.Check(ca.Contains("tool.ps1"), "msi: wrap MSI has custom actions for the script");
            }
            finally { MsiTools.Cleanup(dir); }
        }

        static void Intune()
        {
            string dir = MsiTools.TempDir();
            try
            {
                string src = Path.Combine(dir, "src");
                Directory.CreateDirectory(Path.Combine(src, "data"));
                byte[] blob = new byte[300000];
                new Random(7).NextBytes(blob);
                File.WriteAllBytes(Path.Combine(src, "setup.exe"), blob);
                File.WriteAllText(Path.Combine(src, "data", "one.txt"), "one");
                string outDir = Path.Combine(dir, "out");
                string f = IntuneWin.Create(src, "setup.exe", outDir, delegate (string s) { });
                T.Check(File.Exists(f) && f.EndsWith(".intunewin"), "intune: .intunewin is written");
                string back = Path.Combine(dir, "back");
                IntuneWin.Extract(f, back, delegate (string s) { });
                string[] found = Directory.GetFiles(back, "setup.exe", SearchOption.AllDirectories);
                T.Check(found.Length == 1, "intune: setup.exe comes back");
                if (found.Length == 1) T.Check(Analyzer.Sha256(found[0]) == Analyzer.Sha256(Path.Combine(src, "setup.exe")), "intune: content is the same after extract");
                string[] one = Directory.GetFiles(back, "one.txt", SearchOption.AllDirectories);
                T.Check(one.Length == 1 && File.ReadAllText(one[0]) == "one", "intune: nested file comes back");
            }
            finally { MsiTools.Cleanup(dir); }
        }

        // A minimal .ico with one 16x16 image
        static byte[] TinyIco()
        {
            MemoryStream ms = new MemoryStream();
            BinaryWriter w = new BinaryWriter(ms);
            byte[] img = new byte[40 + 16 * 16 * 4 + 16 * 4];
            BitConverter.GetBytes(40).CopyTo(img, 0);
            BitConverter.GetBytes(16).CopyTo(img, 4);
            BitConverter.GetBytes(32).CopyTo(img, 8);
            BitConverter.GetBytes((short)1).CopyTo(img, 12);
            BitConverter.GetBytes((short)32).CopyTo(img, 14);
            w.Write((short)0); w.Write((short)1); w.Write((short)1);
            w.Write((byte)16); w.Write((byte)16); w.Write((byte)0); w.Write((byte)0);
            w.Write((short)1); w.Write((short)32);
            w.Write(img.Length); w.Write(22);
            w.Write(img);
            return ms.ToArray();
        }

        static void Res()
        {
            string dir = MsiTools.TempDir();
            try
            {
                string ico = Path.Combine(dir, "a.ico");
                File.WriteAllBytes(ico, TinyIco());
                List<ExeResources.IconImage> icons = ExeResources.ReadIco(ico);
                T.Check(icons.Count == 1 && icons[0].Width == 16, "res: icon is read");
                byte[] plain = ExeResources.BuildRes(Fields(), null);
                byte[] withIcon = ExeResources.BuildRes(Fields(), icons);
                T.Check(plain.Length > 100, "res: version resource is written");
                T.Check(withIcon.Length > plain.Length, "res: icon resources add to the file");
                string text = Encoding.Unicode.GetString(plain);
                T.Check(text.Contains("PackVice Test") && text.Contains("Example Software"), "res: version strings are in the resource");
                T.Check(text.Contains("Ærø test"), "res: non-ASCII text survives");
                try
                {
                    File.WriteAllText(Path.Combine(dir, "bad.ico"), "not an icon");
                    ExeResources.ReadIco(Path.Combine(dir, "bad.ico"));
                    T.Check(false, "res: a bad .ico is refused");
                }
                catch (InvalidDataException) { T.Check(true, "res: a bad .ico is refused"); }
            }
            finally { MsiTools.Cleanup(dir); }
        }

        static void Script()
        {
            string dir = MsiTools.TempDir();
            try
            {
                string ps = Path.Combine(dir, "tool.ps1");
                File.WriteAllText(ps, "Write-Output 'hello'");
                ScriptExeOptions o = new ScriptExeOptions();
                o.ScriptPath = ps;
                o.OutputPath = Path.Combine(dir, "tool.exe");
                o.Product = "Test Script";
                o.Company = "Example Software";
                o.Version = "2.1.0.7";
                o.Description = "Script \"quoted\" test";
                string stub = ScriptCompiler.StubSource(o, "tool.ps1");
                T.Check(stub.Contains("tool.ps1"), "script: stub names the script");
                T.Check(ScriptCompiler.IsScript("a.PS1") && !ScriptCompiler.IsScript("a.exe"), "script: extension check");
                try
                {
                    ScriptCompiler.Compile(o, delegate (string s) { });
                    T.Check(File.Exists(o.OutputPath), "script: EXE is written");
                    if (File.Exists(o.OutputPath)) T.Check(Analyzer.ReadPe(o.OutputPath).IsPe, "script: output is a PE file");
                }
                catch (Exception ex)
                {
                    if (Environment.OSVersion.Platform == PlatformID.Win32NT) T.Check(false, "script: compile failed: " + ex.Message);
                    else T.Skip("script compile (no C# compiler provider: " + ex.GetType().Name + ")");
                }
                try
                {
                    o.Version = "abc";
                    ScriptCompiler.Compile(o, delegate (string s) { });
                    T.Check(false, "script: a short version is refused");
                }
                catch (ArgumentException) { T.Check(true, "script: a short version is refused"); }
                catch (Exception ex) { T.Check(false, "script: a short version gives ArgumentException, got " + ex.GetType().Name); }
            }
            finally { MsiTools.Cleanup(dir); }
        }

        static void Analyze()
        {
            string dir = MsiTools.TempDir();
            try
            {
                string txt = Path.Combine(dir, "note.bin");
                File.WriteAllText(txt, "plain text");
                string d = Analyzer.Describe(txt);
                T.Check(d.Contains("SHA256:") && d.Contains("not a Windows program"), "analyze: a text file is not a PE");

                string exe = typeof(EngineTests).Assembly.Location;
                PeInfo pe = Analyzer.ReadPe(exe);
                T.Check(pe.IsPe && pe.IsDotNet, "analyze: the test EXE is a .NET PE file");
                string desc = Analyzer.Describe(exe);
                T.Check(desc.Contains("Architecture:") && desc.Contains("Installer type:"), "analyze: describes a program");
                T.Equal("1.0 KB", Analyzer.FormatSize(1024), "analyze: FormatSize");
                T.Equal("512 bytes", Analyzer.FormatSize(512), "analyze: FormatSize small");

                // An Inno-like stub: the marker text after a PE header is enough for the guess
                string inno = Path.Combine(dir, "setup.exe");
                byte[] data = File.ReadAllBytes(exe);
                byte[] mark = Encoding.ASCII.GetBytes("Inno Setup Setup Data (6.2.0)");
                byte[] all = new byte[data.Length + mark.Length];
                Buffer.BlockCopy(data, 0, all, 0, data.Length);
                Buffer.BlockCopy(mark, 0, all, data.Length, mark.Length);
                File.WriteAllBytes(inno, all);
                InstallerGuess g = Analyzer.GuessInstaller(inno, Analyzer.ReadPe(inno));
                T.Equal("Inno Setup", g.Type, "analyze: Inno Setup marker");
                T.Check(g.SilentInstall != null && g.SilentInstall.Contains("/VERYSILENT"), "analyze: Inno silent switches");
            }
            finally { MsiTools.Cleanup(dir); }
        }

        static void Guids()
        {
            // RFC 4122 example: version 5 of www.example.com in the DNS namespace
            Guid ns = new Guid("6ba7b810-9dad-11d1-80b4-00c04fd430c8");
            Guid g = MsiBuilder.StableGuid(ns, "www.example.com");
            T.Equal("2ed6657d-e927-568b-95e1-2665a8aea6a2", g.ToString(), "guid: version 5 name-based GUID");
            T.Check(g == MsiBuilder.StableGuid(ns, "www.example.com"), "guid: stable");
            T.Check(g != MsiBuilder.StableGuid(ns, "www.example.org"), "guid: differs by name");
        }
    }
}
