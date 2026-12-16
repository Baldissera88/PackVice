namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    // Rules for Build MSI that need no window: an MSI is not wrapped in another MSI, and a setup file can be tested before the build.
    public static class MsiWrapRules
    {
        public static bool IsMsiFile(string path)
        {
            return !string.IsNullOrEmpty(path) && path.Trim().Trim('"').EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
        }

        // True when an installer from winget, or its file, is an MSI already (type msi or wix, or a .msi file).
        public static bool IsMsiInstaller(WingetInstaller i, string file)
        {
            return IsMsiFile(file) || (i != null && WingetPackageBuilder.IsMsiType(i.EffectiveType));
        }

        // The MSI file that a command would run (the install or the uninstall command names it), or null.
        public static PackageFile MsiRunBy(IEnumerable<PackageFile> files, params string[] commands)
        {
            if (files == null) return null;
            foreach (PackageFile f in files)
            {
                if (f == null || !IsMsiFile(f.RelativePath)) continue;
                foreach (string c in commands)
                    if (!string.IsNullOrEmpty(c) && c.IndexOf(f.RelativePath, StringComparison.OrdinalIgnoreCase) >= 0) return f;
            }
            return null;
        }

        // The one setup file of the form, an MSI or an EXE, or null when there is none or more than one.
        public static PackageFile SoleSetup(IList<PackageFile> files)
        {
            if (files == null || files.Count != 1) return null;
            string ext = Path.GetExtension(files[0].RelativePath ?? "").ToLowerInvariant();
            return ext == ".msi" || ext == ".exe" ? files[0] : null;
        }

        // The package for testing a setup file of the form as it is. installCommand is the install command of the form
        // ("[INSTALLDIR]setup.exe /S"); its arguments are used for an EXE. guess reads the file (PackageGuess).
        public static AppPackage PackageForSetup(PackageFile f, string installCommand, Func<string, AppPackage> guess)
        {
            AppPackage p = null;
            try { p = guess == null ? null : guess(f.Source); } catch (Exception) { }
            if (p == null) p = new AppPackage();
            if (string.IsNullOrEmpty(p.SourceFolder)) p.SourceFolder = Path.GetDirectoryName(Path.GetFullPath(f.Source));
            if (string.IsNullOrEmpty(p.SetupFile)) p.SetupFile = Path.GetFileName(f.Source);
            string name = p.SetupFile;
            if (IsMsiFile(name))
            {
                p.IsMsi = true;
                if (string.IsNullOrEmpty(p.InstallCommand)) p.InstallCommand = "msiexec /i \"" + name + "\" /qn /norestart";
            }
            else
            {
                string args = MsiProject.ArgumentsAfter(installCommand, f.RelativePath);
                if (!string.IsNullOrEmpty(args)) p.InstallCommand = (name.IndexOf(' ') >= 0 ? "\"" + name + "\"" : name) + " " + args.Trim();
            }
            return p;
        }

        // 64-bit unless the file is a readable 32-bit program: the architecture of a wrapper follows the installer.
        public static bool Is64Bit(PeInfo pe)
        {
            return pe == null || !pe.IsPe || pe.Is64Bit;
        }
    }
}
