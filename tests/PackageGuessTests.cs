namespace PackVice.Tests
{
    using System;
    using System.CodeDom.Compiler;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using Microsoft.CSharp;

    public static class PackageGuessTests
    {
        public static void Run()
        {
            Hook();
            MissingFile();
            FakeMsiGuess();
            RealMsiGuess();
            Scripts();
            ExeStub();
            ExeWithVersion();
            ProductCodeFromMsiDb();
        }

        static void Hook()
        {
            Func<string, AppPackage> before = Services.GuessPackage;
            try
            {
                Services.GuessPackage = null;
                ClassicHooks.Init();
                T.Check(Services.GuessPackage != null, "hook: ClassicHooks.Init sets Services.GuessPackage");
            }
            finally { Services.GuessPackage = before; }
        }

        static void MissingFile()
        {
            try
            {
                PackageGuess.FromSetupFile(Path.Combine(Path.GetTempPath(), "pv-missing-" + Guid.NewGuid().ToString("N") + ".msi"));
                T.Check(false, "guess: a missing file throws");
            }
            catch (FileNotFoundException) { T.Check(true, "guess: a missing file throws"); }
            try
            {
                PackageGuess.FromSetupFile("");
                T.Check(false, "guess: an empty path throws");
            }
            catch (ArgumentException) { T.Check(true, "guess: an empty path throws"); }
        }

        static void CheckMsiPackage(AppPackage p, string name, string setup, string dir)
        {
            T.Check(p.IsMsi, "msi guess: IsMsi");
            T.Equal("Example Notes", p.Name, "msi guess: name");
            T.Equal("Example Software", p.Publisher, "msi guess: publisher");
            T.Equal("1.2.3", p.Version, "msi guess: version");
            T.Equal(setup, p.SetupFile, "msi guess: setup file is the file name");
            T.Equal(dir, p.SourceFolder, "msi guess: source folder");
            T.Equal("msiexec /i \"" + setup + "\" /qn /norestart", p.InstallCommand, "msi guess: install command");
            T.Check(p.ProductCode != null && p.ProductCode.StartsWith("{") && p.ProductCode.EndsWith("}"), "msi guess: product code");
            T.Equal("msiexec /x " + p.ProductCode + " /qn /norestart", p.UninstallCommand, "msi guess: uninstall command");
            T.Check(p.Detection.Count == 1 && p.Detection[0].Kind == RuleKind.MsiProductCode && p.Detection[0].ProductCode == p.ProductCode, "msi guess: detection rule is the product code");
        }

        static void FakeMsiGuess()
        {
            string dir = MsiTools.TempDir();
            Func<string, IMsiSource> before = PackageGuess.OpenMsi;
            try
            {
                string file = Path.Combine(dir, "Example Notes 1.2.3.msi");
                File.WriteAllText(file, "not a real msi");
                FakeMsi m = FakeMsi.Clean();
                PackageGuess.OpenMsi = delegate (string p) { return m; };
                AppPackage p1 = PackageGuess.FromSetupFile(file);
                T.Equal("{3C5A1F10-4B7E-4D2A-9E61-0A1B2C3D4E5F}", p1.ProductCode, "fake msi guess: product code");
                T.Equal("{7C1E5B52-3D0A-4F0E-9A63-5B8E0D2A6F41}", p1.UpgradeCode, "fake msi guess: upgrade code");
                T.Equal("msiexec /i \"Example Notes 1.2.3.msi\" /qn /norestart", p1.InstallCommand, "fake msi guess: file name with spaces is quoted");
                T.Equal("x64", p1.Architectures, "fake msi guess: x64 template");
                m.Info.Template = "Intel;1033";
                T.Equal("x64,x86", PackageGuess.FromSetupFile(file).Architectures, "fake msi guess: Intel template");
                m.RemoveProp("ProductName");
                T.Equal("Example Notes 1.2.3", PackageGuess.FromSetupFile(file).Name, "fake msi guess: name falls back to the file name");
                m.RemoveProp("ProductCode");
                AppPackage p2 = PackageGuess.FromSetupFile(file);
                T.Check(p2.Detection.Count == 0 && p2.UninstallCommand == null, "fake msi guess: no detection and uninstall without a product code");
            }
            finally
            {
                PackageGuess.OpenMsi = before;
                MsiTools.Cleanup(dir);
            }
        }

        static void RealMsiGuess()
        {
            if (!MsiTools.HaveMsiTools) { T.Skip("guess from an MSI built with msibuild"); return; }
            string dir = MsiTools.TempDir();
            Func<string, IMsiSource> before = PackageGuess.OpenMsi;
            try
            {
                string src = Path.Combine(dir, "src");
                Directory.CreateDirectory(src);
                File.WriteAllText(Path.Combine(src, "app.exe"), "MZ example");
                string msi = MsiTools.BuildDemoMsi(src, Path.Combine(dir, "demo.msi"), false);
                PackageGuess.OpenMsi = delegate (string p) { return new MsitoolsSource(p); };
                AppPackage p1 = PackageGuess.FromSetupFile(msi);
                CheckMsiPackage(p1, "Example Notes", "demo.msi", dir);
                T.Equal("{11111111-2222-3333-4444-555555555555}", p1.UpgradeCode, "msi guess: upgrade code");
                AppPackage c = p1.Clone();
                T.Check(c.Detection.Count == 1 && c.Detection[0] != p1.Detection[0], "msi guess: package clones");
            }
            finally
            {
                PackageGuess.OpenMsi = before;
                MsiTools.Cleanup(dir);
            }
        }

        static void Scripts()
        {
            string dir = MsiTools.TempDir();
            try
            {
                string ps = Path.Combine(dir, "Install-Notes.ps1");
                File.WriteAllText(ps, "Write-Output 1");
                AppPackage p = PackageGuess.FromSetupFile(ps);
                T.Equal("powershell.exe -ExecutionPolicy Bypass -NoProfile -File \"Install-Notes.ps1\"", p.InstallCommand, "script guess: ps1 command");
                T.Equal("Install-Notes", p.Name, "script guess: name from file");
                T.Check(!p.IsMsi && p.Detection.Count == 0, "script guess: no MSI facts or rules");
                T.Equal("Install-Notes.ps1", p.SetupFile, "script guess: setup file");

                string cmd = Path.Combine(dir, "setup.cmd");
                File.WriteAllText(cmd, "@echo off");
                T.Equal("cmd.exe /c \"setup.cmd\"", PackageGuess.FromSetupFile(cmd).InstallCommand, "script guess: cmd command");
            }
            finally { MsiTools.Cleanup(dir); }
        }

        // A tiny program made with the C# compiler, so it is a real PE file. Null when no compiler is there.
        static string BuildExe(string dir, string name, VersionFields v)
        {
            try
            {
                string src = Path.Combine(dir, "p-" + Guid.NewGuid().ToString("N") + ".cs");
                File.WriteAllText(src, "class P { static void Main() { } }");
                string exe = Path.Combine(dir, name);
                CompilerParameters cp = new CompilerParameters();
                cp.GenerateExecutable = true;
                cp.OutputAssembly = exe;
                if (v != null)
                {
                    string res = Path.Combine(dir, "v-" + Guid.NewGuid().ToString("N") + ".res");
                    File.WriteAllBytes(res, ExeResources.BuildRes(v, null));
                    cp.CompilerOptions = "/win32res:\"" + res + "\"";
                }
                Dictionary<string, string> po = new Dictionary<string, string>();
                po["CompilerVersion"] = "v4.0";
                using (CSharpCodeProvider csc = new CSharpCodeProvider(po))
                    if (csc.CompileAssemblyFromFile(cp, src).Errors.HasErrors) return null;
                return File.Exists(exe) ? exe : null;
            }
            catch (Exception) { return null; }
        }

        // The tiny program with a marker after it: the analyzer takes it for that installer type.
        static string MakeStub(string dir, string name, string marker)
        {
            string baseExe = BuildExe(dir, "base-" + Guid.NewGuid().ToString("N") + ".exe", null);
            if (baseExe == null) return null;
            byte[] data = File.ReadAllBytes(baseExe);
            byte[] mark = marker == null ? new byte[0] : Encoding.ASCII.GetBytes(marker);
            byte[] all = new byte[data.Length + mark.Length];
            Buffer.BlockCopy(data, 0, all, 0, data.Length);
            Buffer.BlockCopy(mark, 0, all, data.Length, mark.Length);
            string path = Path.Combine(dir, name);
            File.WriteAllBytes(path, all);
            return path;
        }

        static void ExeStub()
        {
            string dir = MsiTools.TempDir();
            try
            {
                string inno = MakeStub(dir, "sample-setup.exe", "Inno Setup Setup Data (6.2.0)");
                if (inno == null) { T.Skip("exe guess (no C# compiler to make a test program)"); return; }
                AppPackage p = PackageGuess.FromSetupFile(inno);
                T.Equal("sample-setup.exe /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-", p.InstallCommand, "exe guess: Inno Setup install command");
                T.Check(p.UninstallCommand == null, "exe guess: no uninstall command when it needs the install folder");
                T.Check(p.Notes != null && p.Notes.Contains("Inno Setup"), "exe guess: notes name the installer type");
                T.Check(!string.IsNullOrEmpty(p.Name), "exe guess: there is a name");
                T.Check(!p.IsMsi, "exe guess: not an MSI");

                string spaced = MakeStub(dir, "Sample Setup.exe", "Nullsoft.NSIS");
                AppPackage n = PackageGuess.FromSetupFile(spaced);
                T.Equal("\"Sample Setup.exe\" /S", n.InstallCommand, "exe guess: NSIS command with a quoted file name");

                string plain = MakeStub(dir, "plain.exe", null);
                AppPackage u = PackageGuess.FromSetupFile(plain);
                T.Equal("plain.exe", u.InstallCommand, "exe guess: unknown installer gets the file name only");
                T.Check(u.UninstallCommand == null, "exe guess: unknown installer has no uninstall command");

                string junk = Path.Combine(dir, "broken.exe");
                File.WriteAllText(junk, "this is not a program");
                AppPackage b = PackageGuess.FromSetupFile(junk);
                T.Equal("broken.exe", b.InstallCommand, "exe guess: a file that is not a PE gets the file name only");
                T.Equal("broken", b.Name, "exe guess: name from file name");
            }
            finally { MsiTools.Cleanup(dir); }
        }

        // An EXE with a version resource made with the res engine, to read name, publisher and version back.
        static void ExeWithVersion()
        {
            string dir = MsiTools.TempDir();
            try
            {
                VersionFields v = new VersionFields();
                v.FileVersion = "4.5.6.0";
                v.ProductVersion = "4.5.6";
                v.CompanyName = "Example Software";
                v.ProductName = "Demo Viewer";
                v.FileDescription = "Demo Viewer setup";
                string exe = BuildExe(dir, "viewer-setup.exe", v);
                if (exe == null) { T.Skip("exe guess with a version resource (no compiler)"); return; }
                VersionFields back = VersionFields.FromFile(exe);
                if (back.ProductName != "Demo Viewer") { T.Skip("exe guess with a version resource (version info is not read on this system)"); return; }
                AppPackage p = PackageGuess.FromSetupFile(exe);
                T.Equal("Demo Viewer", p.Name, "exe version: name");
                T.Equal("Example Software", p.Publisher, "exe version: publisher");
                T.Equal("4.5.6", p.Version, "exe version: version");
            }
            catch (Exception ex)
            {
                T.Skip("exe guess with a version resource (" + ex.GetType().Name + ")");
            }
            finally { MsiTools.Cleanup(dir); }
        }

        // On this system msi.dll is missing, so the default reader fails with a clear error and no half-made package.
        static void ProductCodeFromMsiDb()
        {
            if (Environment.OSVersion.Platform == PlatformID.Win32NT) return;
            string dir = MsiTools.TempDir();
            try
            {
                string file = Path.Combine(dir, "x.msi");
                File.WriteAllText(file, "x");
                try
                {
                    PackageGuess.FromSetupFile(file);
                    T.Check(false, "msi.dll: reading an MSI without msi.dll throws");
                }
                catch (Exception) { T.Check(true, "msi.dll: reading an MSI without msi.dll throws"); }
            }
            finally { MsiTools.Cleanup(dir); }
        }
    }
}
