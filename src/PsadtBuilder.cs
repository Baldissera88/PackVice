namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    // Writes the PSADT package folder.
    public static class PsadtBuilder
    {
        public const string ExeName = "Invoke-AppDeployToolkit.exe";
        public const string InstallCommand = "Invoke-AppDeployToolkit.exe -DeploymentType Install -DeployMode Silent";
        public const string UninstallCommand = "Invoke-AppDeployToolkit.exe -DeploymentType Uninstall -DeployMode Silent";

        public const string ReadmeText =
            "This folder was made by PackVice in script only mode.\r\n" +
            "It holds Invoke-AppDeployToolkit.ps1 and the Files folder with the installer.\r\n" +
            "\r\n" +
            "To finish the package, download the PSAppDeployToolkit v4 template from\r\n" +
            PsadtToolkit.ReleasesPage + "\r\n" +
            "and copy everything except Invoke-AppDeployToolkit.ps1 and the Files folder into this folder.\r\n" +
            "The script was written for PSAppDeployToolkit " + PsadtScript.TestedVersion + ".\r\n" +
            "\r\n" +
            PsadtToolkit.LicenseNote + "\r\n";

        // Builds the folder p.OutputFolder and returns the package for Intune. templateFolder is the folder that has
        // Invoke-AppDeployToolkit.ps1 (PsadtToolkit.Prepare gives it), or null for script only mode.
        public static AppPackage Build(PsadtProject p, string templateFolder, IJob job)
        {
            if (p == null) throw new ArgumentNullException("p");
            if (string.IsNullOrEmpty(p.OutputFolder)) throw new InvalidOperationException("Choose an output folder.");
            if (string.IsNullOrEmpty(p.AppName)) throw new InvalidOperationException("Enter the app name.");
            AppPackage src = p.Package;
            string sourceFolder = src == null ? null : src.SourceFolder;
            if (string.IsNullOrEmpty(p.InstallerFile)) throw new InvalidOperationException("Choose the installer.");
            if (string.IsNullOrEmpty(sourceFolder) || !Directory.Exists(sourceFolder)) throw new InvalidOperationException("The source folder of the installer was not found.");
            string installer = Path.Combine(sourceFolder, p.InstallerFile);
            if (!File.Exists(installer)) throw new InvalidOperationException("The installer was not found: " + p.InstallerFile);

            string output = Path.GetFullPath(p.OutputFolder);
            string sourceFull = Path.GetFullPath(sourceFolder);
            if (Inside(output, sourceFull) && p.WholeSourceFolder)
                throw new InvalidOperationException("The output folder is inside the source folder. Choose another output folder.");
            if (Directory.Exists(output) && (Directory.GetFiles(output).Length > 0 || Directory.GetDirectories(output).Length > 0))
                throw new InvalidOperationException("The output folder is not empty.");
            Directory.CreateDirectory(output);

            string scriptText;
            List<string> warnings = new List<string>();
            if (templateFolder != null)
            {
                string root = PsadtToolkit.FindTemplateRoot(templateFolder);
                if (root == null) throw new InvalidOperationException("The PSADT template has no " + PsadtToolkit.ScriptName + ".");
                Say(job, 5, "Copying the PSADT template");
                CopyTree(root, output, job);
                string templateScript = File.ReadAllText(Path.Combine(output, PsadtToolkit.ScriptName), Encoding.UTF8);
                scriptText = PsadtScript.FillTemplate(templateScript, p, out warnings);
            }
            else
            {
                scriptText = PsadtScript.Generate(p);
            }
            Directory.CreateDirectory(Path.Combine(output, "Files"));

            Say(job, 40, "Copying the installer");
            string files = Path.Combine(output, "Files");
            if (p.WholeSourceFolder)
            {
                CopyTree(sourceFull, files, job);
            }
            else
            {
                CopyOne(sourceFull, p.InstallerFile, files);
                if (!string.IsNullOrEmpty(p.Transform) && File.Exists(Path.Combine(sourceFull, p.Transform))) CopyOne(sourceFull, p.Transform, files);
            }

            Say(job, 80, "Writing the script");
            WriteText(Path.Combine(output, PsadtToolkit.ScriptName), scriptText);
            if (templateFolder == null) File.WriteAllText(Path.Combine(output, "README-PackVice.txt"), ReadmeText, new UTF8Encoding(false));
            foreach (string w in warnings) Say(job, -1, w);

            if (src != null && !string.IsNullOrEmpty(src.IconPath) && File.Exists(src.IconPath)
                && src.IconPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                string assets = Path.Combine(output, "Assets");
                Directory.CreateDirectory(assets);
                File.Copy(src.IconPath, Path.Combine(assets, "AppIcon.png"), true);
            }
            Say(job, 100, "Done");
            return ToPackage(p, output, templateFolder != null);
        }

        // The Intune package for a PSADT folder.
        public static AppPackage ToPackage(PsadtProject p, string output, bool withToolkit)
        {
            AppPackage a = p.Package != null ? p.Package.Clone() : new AppPackage();
            a.Name = string.IsNullOrEmpty(p.AppName) ? a.Name : p.AppName;
            a.Publisher = string.IsNullOrEmpty(p.Vendor) ? a.Publisher : p.Vendor;
            a.Version = string.IsNullOrEmpty(p.AppVersion) ? a.Version : p.AppVersion;
            a.SourceFolder = output;
            a.SetupFile = ExeName;
            a.IntuneWinPath = null;
            a.InstallCommand = InstallCommand;
            a.UninstallCommand = UninstallCommand;
            a.IsMsi = false;
            a.ProductCode = null;
            a.ReturnCodes = ReturnCodes();
            string note = withToolkit
                ? "PSAppDeployToolkit package."
                : "PSAppDeployToolkit package without the toolkit. Copy the v4 template into the folder before you use it.";
            a.Notes = string.IsNullOrEmpty(a.Notes) ? note : a.Notes + " " + note;
            return a;
        }

        // The Intune defaults and the exit codes of the toolkit (60001 to 60012) as failed.
        public static List<ReturnCode> ReturnCodes()
        {
            List<ReturnCode> l = AppPackage.StandardReturnCodes();
            for (int c = 60001; c <= 60012; c++) l.Add(new ReturnCode(c, ReturnCodeKind.Failed));
            return l;
        }

        static void Say(IJob job, int percent, string text)
        {
            if (job == null) return;
            if (percent >= 0) job.Progress(percent, text);
            else job.Log(text);
        }

        static bool Inside(string path, string folder)
        {
            string f = folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string p = path.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return p.StartsWith(f, StringComparison.OrdinalIgnoreCase);
        }

        static void CopyOne(string sourceRoot, string relative, string targetRoot)
        {
            string from = Path.GetFullPath(Path.Combine(sourceRoot, relative));
            if (!Inside(from, sourceRoot)) throw new InvalidOperationException("The file is outside the source folder: " + relative);
            string to = Path.Combine(targetRoot, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(from, to, true);
        }

        static void CopyTree(string from, string to, IJob job)
        {
            Directory.CreateDirectory(to);
            foreach (string dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
            {
                Directory.CreateDirectory(Path.Combine(to, dir.Substring(from.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
            }
            foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                if (job != null) job.Cancel.ThrowIfCancellationRequested();
                string rel = file.Substring(from.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                File.Copy(file, Path.Combine(to, rel), true);
            }
        }

        // UTF-8 with a byte order mark, as the toolkit's own script has, so Windows PowerShell 5.1 reads it right.
        static void WriteText(string path, string text)
        {
            if (text.Length > 0 && text[0] == '﻿') text = text.Substring(1);
            byte[] body = new UTF8Encoding(false).GetBytes(text);
            byte[] all = new byte[body.Length + 3];
            all[0] = 0xEF;
            all[1] = 0xBB;
            all[2] = 0xBF;
            Array.Copy(body, 0, all, 3, body.Length);
            File.WriteAllBytes(path, all);
        }
    }
}
