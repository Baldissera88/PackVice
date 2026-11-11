using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using PackVice;

// Linux test harness: runs the builder SQL through msitools instead of msi.dll, and checks the other engines.
class MsibuildWriter : IMsiWriter
{
    readonly string msi;
    public readonly List<string> Statements = new List<string>();
    public MsibuildWriter(string path) { msi = path; }

    static string Run(string exe, params string[] args)
    {
        StringBuilder a = new StringBuilder();
        foreach (string x in args) a.Append(" \"" + x.Replace("\"", "\\\"") + "\"");
        ProcessStartInfo psi = new ProcessStartInfo(exe, a.ToString());
        psi.UseShellExecute = false;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        using (Process p = Process.Start(psi))
        {
            string o = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit();
            if (p.ExitCode != 0) throw new Exception(exe + " failed: " + o + "\nargs:" + a);
            return o;
        }
    }

    public void Exec(string sql, params object[] args)
    {
        if (sql.StartsWith("INSERT INTO `_Streams`"))
        {
            Run("msibuild", msi, "-a", (string)args[0], ((StreamFile)args[1]).Path);
            return;
        }
        if (args != null && args.Length > 0)
        {
            Match m = Regex.Match(sql, @"^INSERT INTO `(\w+)` \((.*)\) VALUES");
            string[] cols = m.Groups[2].Value.Split(',');
            List<string> c = new List<string>(), v = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == null) continue;
                if (args[i] is StreamFile) throw new Exception("binary insert not supported in test writer");
                c.Add(cols[i].Trim());
                v.Add(args[i] is int ? args[i].ToString() : "'" + args[i] + "'");
            }
            sql = "INSERT INTO `" + m.Groups[1].Value + "` (" + string.Join(", ", c) + ") VALUES (" + string.Join(", ", v) + ")";
        }
        Statements.Add(sql);
        Run("msibuild", msi, "-q", sql);
    }

    public void ImportIdt(string folder, string file) { Run("msibuild", msi, "-i", Path.Combine(folder, file)); }

    public void SetSummary(SummaryInfo s) { Run("msibuild", msi, "-s", s.Subject, s.Author, s.Template, s.RevisionNumber); }

    public void Commit() { }
}

class GcabCab : ICabMaker
{
    public void Make(string cabPath, List<KeyValuePair<string, string>> files)
    {
        string dir = Path.Combine(Path.GetDirectoryName(cabPath), "cabsrc");
        Directory.CreateDirectory(dir);
        List<string> args = new List<string> { "-c", "-z", cabPath };
        foreach (KeyValuePair<string, string> f in files)
        {
            File.Copy(f.Value, Path.Combine(dir, f.Key), true);
            args.Add(f.Key);
        }
        ProcessStartInfo psi = new ProcessStartInfo("gcab", "\"" + string.Join("\" \"", args) + "\"");
        psi.WorkingDirectory = dir;
        psi.UseShellExecute = false;
        using (Process p = Process.Start(psi)) { p.WaitForExit(); if (p.ExitCode != 0) throw new Exception("gcab failed"); }
    }
}

static class Tests
{
    static int Main(string[] args)
    {
        string mode = args[0];
        if (mode == "msi") return BuildMsi(args[1], args[2], args.Length > 3 ? args[3] : null);
        if (mode == "intune") { string f = IntuneWin.Create(args[1], args[2], args[3], Console.WriteLine); IntuneWin.Extract(f, args[4], Console.WriteLine); return 0; }
        if (mode == "res") { File.WriteAllBytes(args[1], ExeResources.BuildRes(Fields(), args.Length > 2 ? ExeResources.ReadIco(args[2]) : null)); return 0; }
        if (mode == "script")
        {
            ScriptExeOptions o = new ScriptExeOptions();
            o.ScriptPath = args[1];
            o.OutputPath = args[2];
            o.IncludeFolder = args.Length > 3 && args[3] == "folder";
            o.Product = "Test Script"; o.Company = "Daniel L. Baldissera"; o.Version = "2.1.0.7"; o.Description = "Script \"quoted\" test";
            ScriptCompiler.Compile(o, Console.WriteLine);
            return 0;
        }
        if (mode == "analyze") { Console.WriteLine(Analyzer.Describe(args[1])); return 0; }
        if (mode == "guid")
        {
            Console.WriteLine(MsiBuilder.StableGuid(new Guid("6ba7b810-9dad-11d1-80b4-00c04fd430c8"), "www.example.com"));
            return 0;
        }
        return 2;
    }

    static VersionFields Fields()
    {
        VersionFields v = new VersionFields();
        v.FileVersion = "3.4.5.6"; v.ProductVersion = "3.4.5";
        v.CompanyName = "Daniel L. Baldissera"; v.ProductName = "PackVice Test"; v.FileDescription = "Ærø test æøå";
        v.LegalCopyright = "MIT"; v.OriginalFilename = "test.exe"; v.InternalName = "test"; v.Comments = "x";
        return v;
    }

    static int BuildMsi(string folder, string output, string kind)
    {
        MsiProject p = new MsiProject();
        p.ProductName = "PackVice Demo";
        p.Manufacturer = "Daniel L. Baldissera";
        p.Version = "1.2.3";
        p.UpgradeCode = "{11111111-2222-3333-4444-555555555555}";
        p.Description = "Demo package";
        p.Files = MsiProject.FilesFromFolder(folder);
        if (kind == "wrap")
        {
            p.Root = InstallRoot.ProgramData;
            p.InstallCommand = MsiProject.CommandFor("tool.ps1", "-Mode Install");
            p.UninstallCommand = MsiProject.CommandFor("tool.ps1", "-Mode Uninstall");
        }
        else
        {
            ShortcutSpec s = new ShortcutSpec();
            s.RelativePath = "app.exe"; s.Name = "PackVice Demo App"; s.Desktop = true;
            p.Shortcuts.Add(s);
        }
        string work = Path.Combine(Path.GetTempPath(), "pvtest-" + Guid.NewGuid().ToString("N"));
        if (File.Exists(output)) File.Delete(output);
        MsibuildWriter w = new MsibuildWriter(output);
        MsiBuilder.Build(p, w, new GcabCab(), work, Console.WriteLine);
        Console.WriteLine("statements: " + w.Statements.Count);
        return 0;
    }
}
