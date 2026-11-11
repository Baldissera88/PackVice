using System;
using System.CodeDom.Compiler;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.CSharp;

namespace PackVice
{
    public class ScriptExeOptions
    {
        public string ScriptPath;
        public bool IncludeFolder;       // also bundle the other files in the script's folder
        public string OutputPath;
        public bool ConsoleApp = true;   // false: no console window
        public bool RequireAdmin;
        public bool UsePwsh;             // PowerShell 7 instead of Windows PowerShell
        public string IconFile;
        public string Product, Company, Description, Copyright;
        public string Version = "1.0.0.0";
    }

    // Wraps a script in a small .NET Framework 4.5 program, compiled with the C# compiler that ships with Windows.
    public static class ScriptCompiler
    {
        public static readonly string[] Extensions = { ".ps1", ".bat", ".cmd", ".vbs", ".js", ".wsf", ".py" };

        public static bool IsScript(string path)
        {
            return Array.IndexOf(Extensions, Path.GetExtension(path).ToLowerInvariant()) >= 0;
        }

        public static void Compile(ScriptExeOptions o, Action<string> log)
        {
            if (!File.Exists(o.ScriptPath)) throw new FileNotFoundException("Script not found.", o.ScriptPath);
            if (!IsScript(o.ScriptPath)) throw new ArgumentException("Supported scripts: " + string.Join(", ", Extensions));
            if (!Regex.IsMatch(o.Version ?? "", @"^\d{1,5}(\.\d{1,5}){1,3}$")) throw new ArgumentException("The version must look like 1.0.0.0.");
            foreach (string part in o.Version.Split('.'))
                if (int.Parse(part) > 65534) throw new ArgumentException("Each part of the version must be 65534 or less.");
            if (!string.IsNullOrEmpty(o.IconFile) && !File.Exists(o.IconFile)) throw new FileNotFoundException("Icon not found.", o.IconFile);

            string work = Path.Combine(Path.GetTempPath(), "PackVice", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                string scriptDir = Path.GetDirectoryName(Path.GetFullPath(o.ScriptPath));
                string entry = Path.GetFileName(o.ScriptPath);
                string payload = Path.Combine(work, "payload.zip");
                int count = 0;
                using (FileStream fs = new FileStream(payload, FileMode.CreateNew))
                using (ZipArchive za = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    if (o.IncludeFolder)
                    {
                        string outFull = Path.GetFullPath(o.OutputPath);
                        foreach (string f in Directory.GetFiles(scriptDir, "*", SearchOption.AllDirectories))
                        {
                            if (string.Equals(Path.GetFullPath(f), outFull, StringComparison.OrdinalIgnoreCase)) continue;
                            za.CreateEntryFromFile(f, f.Substring(scriptDir.Length + 1).Replace('\\', '/'), CompressionLevel.Optimal);
                            count++;
                        }
                    }
                    else
                    {
                        za.CreateEntryFromFile(o.ScriptPath, entry, CompressionLevel.Optimal);
                        count = 1;
                    }
                }
                log("Bundled " + count + " file(s)");

                string source = StubSource(o, entry);
                string src = Path.Combine(work, "stub.cs");
                File.WriteAllText(src, source, Encoding.UTF8);
                string manifest = Path.Combine(work, "app.manifest");
                File.WriteAllText(manifest, Manifest(o.RequireAdmin), Encoding.UTF8);

                Dictionary<string, string> po = new Dictionary<string, string>();
                po["CompilerVersion"] = "v4.0";
                using (CSharpCodeProvider csc = new CSharpCodeProvider(po))
                {
                    CompilerParameters cp = new CompilerParameters();
                    cp.GenerateExecutable = true;
                    cp.GenerateInMemory = false;
                    cp.OutputAssembly = Path.GetFullPath(o.OutputPath);
                    cp.ReferencedAssemblies.Add("System.dll");
                    cp.ReferencedAssemblies.Add("System.IO.Compression.dll");
                    cp.EmbeddedResources.Add(payload);
                    StringBuilder opts = new StringBuilder();
                    opts.Append(o.ConsoleApp ? "/target:exe" : "/target:winexe");
                    opts.Append(" /platform:anycpu /optimize+");
                    if (Environment.OSVersion.Platform == PlatformID.Win32NT)
                        opts.Append(" /win32manifest:\"" + manifest + "\"");
                    if (!string.IsNullOrEmpty(o.IconFile)) opts.Append(" /win32icon:\"" + Path.GetFullPath(o.IconFile) + "\"");
                    cp.CompilerOptions = opts.ToString();
                    cp.TempFiles = new TempFileCollection(work, false);
                    CompilerResults r = csc.CompileAssemblyFromFile(cp, src);
                    if (r.Errors.HasErrors)
                    {
                        StringBuilder sb = new StringBuilder("The compiler reported errors:");
                        foreach (CompilerError e in r.Errors)
                            if (!e.IsWarning) sb.AppendLine().Append(e.ErrorNumber + ": " + e.ErrorText);
                        throw new Exception(sb.ToString());
                    }
                }
                log("Created " + o.OutputPath);
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }

        static string Lit(string s) { return "@\"" + (s ?? "").Replace("\"", "\"\"") + "\""; }

        static string Manifest(bool admin)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n" +
                "<assembly manifestVersion=\"1.0\" xmlns=\"urn:schemas-microsoft-com:asm.v1\">\r\n" +
                "  <assemblyIdentity version=\"1.0.0.0\" name=\"PackVice.ScriptHost\"/>\r\n" +
                "  <trustInfo xmlns=\"urn:schemas-microsoft-com:asm.v2\">\r\n" +
                "    <security>\r\n" +
                "      <requestedPrivileges xmlns=\"urn:schemas-microsoft-com:asm.v3\">\r\n" +
                "        <requestedExecutionLevel level=\"" + (admin ? "requireAdministrator" : "asInvoker") + "\" uiAccess=\"false\"/>\r\n" +
                "      </requestedPrivileges>\r\n" +
                "    </security>\r\n" +
                "  </trustInfo>\r\n" +
                "  <compatibility xmlns=\"urn:schemas-microsoft-com:compatibility.v1\">\r\n" +
                "    <application>\r\n" +
                "      <supportedOS Id=\"{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}\"/>\r\n" +
                "    </application>\r\n" +
                "  </compatibility>\r\n" +
                "</assembly>\r\n";
        }

        public static string StubSource(ScriptExeOptions o, string entry)
        {
            string ver = o.Version;
            string t = StubTemplate;
            t = t.Replace("%TITLE%", Lit(string.IsNullOrEmpty(o.Description) ? Path.GetFileNameWithoutExtension(entry) : o.Description));
            t = t.Replace("%DESCRIPTION%", Lit(string.IsNullOrEmpty(o.Description) ? Path.GetFileNameWithoutExtension(entry) : o.Description));
            t = t.Replace("%COMPANY%", Lit(o.Company));
            t = t.Replace("%PRODUCT%", Lit(string.IsNullOrEmpty(o.Product) ? Path.GetFileNameWithoutExtension(entry) : o.Product));
            t = t.Replace("%COPYRIGHT%", Lit(o.Copyright));
            t = t.Replace("%VERSION%", Lit(ver));
            t = t.Replace("%ENTRY%", Lit(entry));
            t = t.Replace("%KIND%", Lit(Path.GetExtension(entry).ToLowerInvariant()));
            t = t.Replace("%HIDDEN%", o.ConsoleApp ? "false" : "true");
            t = t.Replace("%PWSH%", o.UsePwsh ? "true" : "false");
            return t;
        }

        const string StubTemplate = @"using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;

[assembly: AssemblyTitle(%TITLE%)]
[assembly: AssemblyDescription(%DESCRIPTION%)]
[assembly: AssemblyCompany(%COMPANY%)]
[assembly: AssemblyProduct(%PRODUCT%)]
[assembly: AssemblyCopyright(%COPYRIGHT%)]
[assembly: AssemblyVersion(%VERSION%)]
[assembly: AssemblyFileVersion(%VERSION%)]
[assembly: AssemblyInformationalVersion(%VERSION%)]

// Built with PackVice. Extracts the bundled script to a temporary folder, runs it and returns its exit code.
static class PackViceScriptHost
{
    const string Entry = %ENTRY%;
    const string Kind = %KIND%;
    const bool Hidden = %HIDDEN%;
    const bool UsePwsh = %PWSH%;

    static int Main(string[] args)
    {
        string dir = Path.Combine(Path.GetTempPath(), ""PackVice-"" + Guid.NewGuid().ToString(""N""));
        try
        {
            Directory.CreateDirectory(dir);
            string root = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(""payload.zip""))
            using (ZipArchive z = new ZipArchive(s, ZipArchiveMode.Read))
            {
                foreach (ZipArchiveEntry e in z.Entries)
                {
                    string dest = Path.GetFullPath(Path.Combine(dir, e.FullName));
                    if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase) || e.FullName.EndsWith(""/"")) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    using (Stream i = e.Open())
                    using (FileStream o = File.Create(dest))
                        i.CopyTo(o);
                }
            }

            string script = Path.Combine(dir, Entry);
            string rest = Join(args);
            string sys = Environment.SystemDirectory;
            ProcessStartInfo psi;
            switch (Kind)
            {
                case "".ps1"":
                    string ps = UsePwsh ? FindPwsh() : Path.Combine(sys, @""WindowsPowerShell\v1.0\powershell.exe"");
                    psi = new ProcessStartInfo(ps, ""-NoProfile -ExecutionPolicy Bypass "" + (Hidden ? ""-NonInteractive -WindowStyle Hidden "" : """") + ""-File "" + Quote(script) + (rest.Length > 0 ? "" "" + rest : """"));
                    break;
                case "".bat"":
                case "".cmd"":
                    psi = new ProcessStartInfo(Path.Combine(sys, ""cmd.exe""), ""/d /c \"""" + Quote(script) + (rest.Length > 0 ? "" "" + rest : """") + ""\"""");
                    break;
                case "".py"":
                    psi = new ProcessStartInfo(FindPython(), Quote(script) + (rest.Length > 0 ? "" "" + rest : """"));
                    break;
                default:
                    psi = new ProcessStartInfo(Path.Combine(sys, Hidden ? ""wscript.exe"" : ""cscript.exe""), ""//NoLogo "" + Quote(script) + (rest.Length > 0 ? "" "" + rest : """"));
                    break;
            }
            psi.UseShellExecute = false;
            psi.CreateNoWindow = Hidden;
            psi.EnvironmentVariables[""PACKVICE_EXE""] = Assembly.GetExecutingAssembly().Location;
            psi.EnvironmentVariables[""PACKVICE_DIR""] = dir;
            using (Process p = Process.Start(psi))
            {
                p.WaitForExit();
                return p.ExitCode;
            }
        }
        catch (Exception ex)
        {
            if (!Hidden) Console.Error.WriteLine(ex.Message);
            return 1;
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    static string FindPwsh()
    {
        string pf = Environment.GetEnvironmentVariable(""ProgramFiles"") ?? @""C:\Program Files"";
        string p = Path.Combine(pf, @""PowerShell\7\pwsh.exe"");
        if (File.Exists(p)) return p;
        return OnPath(""pwsh.exe"") ?? Path.Combine(Environment.SystemDirectory, @""WindowsPowerShell\v1.0\powershell.exe"");
    }

    static string FindPython()
    {
        string py = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), ""py.exe"");
        if (File.Exists(py)) return py;
        return OnPath(""py.exe"") ?? OnPath(""python.exe"") ?? ""python.exe"";
    }

    static string OnPath(string exe)
    {
        foreach (string d in (Environment.GetEnvironmentVariable(""PATH"") ?? """").Split(';'))
        {
            try
            {
                string p = Path.Combine(d.Trim().Trim('""'), exe);
                if (d.Trim().Length > 0 && File.Exists(p)) return p;
            }
            catch { }
        }
        return null;
    }

    static string Join(string[] args)
    {
        StringBuilder sb = new StringBuilder();
        foreach (string a in args)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(Quote(a));
        }
        return sb.ToString();
    }

    // Quotes one argument by the rules of CommandLineToArgvW.
    static string Quote(string a)
    {
        if (a.Length > 0 && a.IndexOfAny(new char[] { ' ', '\t', '""' }) < 0) return a;
        StringBuilder sb = new StringBuilder(""\"""");
        int slashes = 0;
        foreach (char c in a)
        {
            if (c == '\\') { slashes++; continue; }
            if (c == '""') sb.Append('\\', slashes * 2 + 1).Append('""');
            else sb.Append('\\', slashes).Append(c);
            slashes = 0;
        }
        sb.Append('\\', slashes * 2).Append('""');
        return sb.ToString();
    }
}
";
    }
}
