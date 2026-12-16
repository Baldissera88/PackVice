namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;

    // Turns a winget manifest and one of its installers into an AppPackage.
    public static class WingetPackageBuilder
    {
        public const string NotWin32 = "Not a Win32 app. Add it in Intune as a line-of-business app.";
        public const string PortableNote = "Needs a script to copy it.";
        public const string NoSilentNote = "No silent switch is known for this installer. It may show a window. Find the switch, or test it in the Sandbox.";
        public const string NoUninstallNote = "No uninstall command yet. Find it with Test in Sandbox.";
        public const string NoDetectionNote = "No detection rule yet. Find one with Test in Sandbox.";

        // The switches that winget would use for a type when the manifest has none, or null. msi and wix are used with msiexec /i.
        public static string DefaultSwitches(string installerType)
        {
            switch ((installerType ?? "").Trim().ToLowerInvariant())
            {
                case "msi":
                case "wix": return "/qn /norestart";
                case "inno": return "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-";
                case "nullsoft": return "/S";
                case "burn": return "/quiet /norestart";
                default: return null;
            }
        }

        public static bool IsMsiType(string installerType)
        {
            string t = (installerType ?? "").Trim().ToLowerInvariant();
            return t == "msi" || t == "wix";
        }

        // The silent install command of a type for a file, or null when the type has no default (exe, msix, appx, portable, others).
        // warning is the text to show for those.
        public static string DefaultSilent(string installerType, string fileName, out string warning)
        {
            warning = null;
            string t = (installerType ?? "").Trim().ToLowerInvariant();
            if (t == "msix" || t == "appx") { warning = NotWin32; return null; }
            if (t == "portable") { warning = PortableNote; return null; }
            string sw = DefaultSwitches(t);
            if (sw == null) { warning = NoSilentNote; return null; }
            if (IsMsiType(t)) return "msiexec /i \"" + fileName + "\" " + sw;
            return QuoteIfNeeded(fileName) + " " + sw;
        }

        // The install command for an installer: the manifest's switches, else the defaults of its type. Warnings are added to the list.
        public static string InstallCommand(WingetInstaller i, string fileName, List<string> warnings)
        {
            string type = i.EffectiveType;
            string silent = i.Silent;
            if (string.IsNullOrEmpty(silent) && !string.IsNullOrEmpty(i.SilentWithProgress))
            {
                silent = i.SilentWithProgress;
                warnings.Add("The manifest only lists a switch that shows progress. A progress window may show.");
            }
            string custom = string.IsNullOrEmpty(i.Custom) ? "" : " " + i.Custom.Trim();
            string warn;
            if (string.IsNullOrEmpty(silent))
            {
                string cmd = DefaultSilent(type, fileName, out warn);
                if (cmd != null) return cmd + custom;
                if (warn != null) warnings.Add(warn);
                if (type == "msix" || type == "appx" || type == "portable") return null;
                return QuoteIfNeeded(fileName) + custom;
            }
            if (type == "msix" || type == "appx") { warnings.Add(NotWin32); return null; }
            if (type == "portable") { warnings.Add(PortableNote); return null; }
            if (IsMsiType(type)) return "msiexec /i \"" + fileName + "\" " + silent.Trim() + custom;
            return QuoteIfNeeded(fileName) + " " + silent.Trim() + custom;
        }

        static string QuoteIfNeeded(string file)
        {
            return file.IndexOf(' ') >= 0 ? "\"" + file + "\"" : file;
        }

        static string Braced(string code)
        {
            code = code.Trim();
            if (!code.StartsWith("{", StringComparison.Ordinal)) code = "{" + code;
            if (!code.EndsWith("}", StringComparison.Ordinal)) code = code + "}";
            return code;
        }

        public static string MapArchitecture(string arch)
        {
            switch ((arch ?? "").Trim().ToLowerInvariant())
            {
                case "x64": return "x64";
                case "x86": return "x64,x86";   // 32-bit installers run on x64 Windows, so do not limit the app to x86 devices
                case "arm64": return "arm64";
                default: return "x64,x86";
            }
        }

        // The manifest and installer as an app package. Warnings go into Notes, one per line.
        public static AppPackage Build(WingetManifest m, WingetInstaller i, string downloadedFile)
        {
            List<string> warnings = new List<string>();
            AppPackage p = Build(m, i, downloadedFile, warnings);
            if (warnings.Count > 0) p.Notes = string.Join("\n", warnings.ToArray());
            return p;
        }

        public static AppPackage Build(WingetManifest m, WingetInstaller i, string downloadedFile, List<string> warnings)
        {
            if (m == null) throw new ArgumentNullException("m");
            if (i == null) throw new ArgumentNullException("i");
            if (warnings == null) warnings = new List<string>();
            AppPackage p = new AppPackage();
            p.Name = string.IsNullOrEmpty(m.Name) ? m.Id : m.Name;
            p.Publisher = m.Publisher;
            p.Version = m.Version;
            p.Description = string.IsNullOrEmpty(m.Description) ? m.ShortDescription : m.Description;
            p.InformationUrl = string.IsNullOrEmpty(m.PackageUrl) ? m.PublisherUrl : m.PackageUrl;
            p.PrivacyUrl = m.PrivacyUrl;
            p.Architectures = MapArchitecture(i.Architecture);
            p.Context = string.Equals(i.Scope, "user", StringComparison.OrdinalIgnoreCase) ? InstallContext.User : InstallContext.System;
            p.WingetId = m.Id;
            p.WingetVersion = m.Version;
            p.InstallerUrl = i.Url;
            p.InstallerSha256 = i.Sha256;

            string file = null;
            if (!string.IsNullOrEmpty(downloadedFile))
            {
                p.SourceFolder = Path.GetDirectoryName(downloadedFile);
                file = Path.GetFileName(downloadedFile);
            }
            string type = i.EffectiveType;
            string setup = file;
            if (string.Equals(i.InstallerType, "zip", StringComparison.OrdinalIgnoreCase))
            {
                warnings.Add("The download is a ZIP file. Extract it into the source folder before you build the package.");
                if (i.NestedInstallerFiles.Count > 0) setup = i.NestedInstallerFiles[0].Replace('/', '\\');
            }
            p.SetupFile = setup;

            if (setup != null) p.InstallCommand = InstallCommand(i, setup, warnings);

            string code = i.AnyProductCode;
            if (IsMsiType(type))
            {
                p.IsMsi = true;
                if (!string.IsNullOrEmpty(code))
                {
                    string braced = Braced(code);
                    p.ProductCode = braced;
                    p.UninstallCommand = "msiexec /x " + braced + " /qn /norestart";
                    p.Detection.Add(AppRule.MsiCode(braced));
                }
                p.UpgradeCode = i.UpgradeCode;
            }
            else if (type != "msix" && type != "appx" && type != "portable")
            {
                warnings.Add(NoUninstallNote);
                warnings.Add(NoDetectionNote);
            }

            FillFromGuess(p, downloadedFile, warnings);
            if (IsMsiType(type) && p.Detection.Count == 0) warnings.Add(NoDetectionNote);
            if (IsMsiType(type) && string.IsNullOrEmpty(p.UninstallCommand)) warnings.Add(NoUninstallNote);
            return p;
        }

        // Reads the MSI itself when it is there, so the product code and upgrade code come from the file.
        static void FillFromGuess(AppPackage p, string file, List<string> warnings)
        {
            Func<string, AppPackage> guess = Services.GuessPackage;
            if (guess == null || string.IsNullOrEmpty(file) || !file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase) || !File.Exists(file)) return;
            try
            {
                AppPackage g = guess(file);
                if (g == null) return;
                if (g.IsMsi) p.IsMsi = true;
                if (!string.IsNullOrEmpty(g.ProductCode))
                {
                    p.ProductCode = g.ProductCode;
                    bool has = false;
                    foreach (AppRule r in p.Detection)
                        if (r.Kind == RuleKind.MsiProductCode) { r.ProductCode = g.ProductCode; has = true; }
                    if (!has) p.Detection.Add(AppRule.MsiCode(g.ProductCode));
                    p.UninstallCommand = "msiexec /x " + g.ProductCode + " /qn /norestart";
                }
                if (!string.IsNullOrEmpty(g.UpgradeCode)) p.UpgradeCode = g.UpgradeCode;
                if (string.IsNullOrEmpty(p.Version)) p.Version = g.Version;
            }
            catch (Exception ex)
            {
                warnings.Add("The MSI could not be read: " + ex.Message);
            }
        }
    }

    // Downloads an installer to the download folder and checks it against the SHA256 of the manifest.
    public static class WingetDownload
    {
        public const long MaxBytes = 4L * 1024 * 1024 * 1024;

        // %USERPROFILE%\Downloads\PackVice, or the folder in Settings.
        public static string DefaultFolder()
        {
            string set = Settings.Get(PrefKeys.DownloadFolder);
            if (!string.IsNullOrEmpty(set)) return set;
            return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"), "PackVice");
        }

        // <root>\<Id>\<Version>\<arch>-<scope>\<file>. Does not create anything.
        public static string TargetFile(string root, WingetManifest m, WingetInstaller i)
        {
            string arch = string.IsNullOrEmpty(i.Architecture) ? "any" : i.Architecture;
            string scope = string.IsNullOrEmpty(i.Scope) ? "default" : i.Scope;
            string dir = Path.Combine(Path.Combine(Path.Combine(root, Safe(m.Id)), Safe(m.Version)), Safe(arch) + "-" + Safe(scope));
            return Path.Combine(dir, FileName(m, i));
        }

        public static string FileName(WingetManifest m, WingetInstaller i)
        {
            string name = null;
            try
            {
                Uri u = new Uri(i.Url);
                string[] segs = u.Segments;
                if (segs.Length > 0) name = Uri.UnescapeDataString(segs[segs.Length - 1]).Trim('/');
            }
            catch (Exception) { }
            name = Safe(name);
            if (name.Length == 0 || name.IndexOf('.') < 0)
            {
                string ext = ".exe";
                string t = (i.InstallerType ?? "").ToLowerInvariant();
                if (t == "msi" || t == "wix") ext = ".msi";
                else if (t == "msix") ext = ".msix";
                else if (t == "appx") ext = ".appx";
                else if (t == "zip") ext = ".zip";
                name = Safe(m.Id) + "-" + Safe(m.Version) + ext;
            }
            return name;
        }

        // A file or folder name part: no path characters, no leading dots.
        static string Safe(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder b = new StringBuilder();
            char[] bad = Path.GetInvalidFileNameChars();
            foreach (char c in s)
            {
                if (c == '/' || c == '\\' || c == ':' || Array.IndexOf(bad, c) >= 0) b.Append('_');
                else b.Append(c);
            }
            return b.ToString().Trim().TrimStart('.').TrimEnd('.', ' ');
        }

        public static bool IsSha256(string s)
        {
            if (s == null || s.Length != 64) return false;
            foreach (char c in s)
            {
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex) return false;
            }
            return true;
        }

        // Downloads the installer and returns the full path of the file. A file that is already there with the right hash is kept.
        // Throws WingetException with a text for the page.
        public static string Download(IHttp http, WingetManifest m, WingetInstaller i, string root, Action<long, long> progress, CancellationToken cancel)
        {
            if (http == null) throw new WingetException("Downloads are not available in this build.");
            if (string.IsNullOrEmpty(i.Url) || !i.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                throw new WingetException("The manifest does not give an https address for this installer.");
            if (!IsSha256(i.Sha256)) throw new WingetException("The manifest has no SHA256 for this installer, so PackVice does not download it.");
            if (string.IsNullOrEmpty(root)) root = DefaultFolder();
            string file = TargetFile(root, m, i);
            if (File.Exists(file) && string.Equals(HashOf(file), i.Sha256, StringComparison.OrdinalIgnoreCase)) return file;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            IQuarantineHttp qh = http as IQuarantineHttp;
            string quarantine = qh != null ? WingetMismatch.NewQuarantineFile(Path.GetFileName(file)) : null;
            HttpResult r = qh != null
                ? qh.Download(i.Url, file, i.Sha256, MaxBytes, progress, cancel, quarantine)
                : http.Download(i.Url, file, i.Sha256, MaxBytes, progress, cancel);
            if (r == null) throw new WingetException("The download did not start.");
            if (r.Status == -2)
            {
                if (quarantine != null && File.Exists(quarantine))
                {
                    MismatchFacts facts = WingetMismatch.Inspect(quarantine, i.Sha256, r.Sha256 ?? HashOf(quarantine));
                    throw new WingetMismatchException("The download did not match the SHA256 in the manifest. The file is kept to be checked.", facts, m, i);
                }
                throw new WingetException("The download did not match the SHA256 in the manifest. The file was deleted.");
            }
            if (quarantine != null) WingetMismatch.Discard(new MismatchFacts { File = quarantine });
            if (!r.Ok)
            {
                try { if (File.Exists(file)) File.Delete(file); } catch (Exception) { }
                throw new WingetException("The download failed. " + (r.Error ?? ("The server answered " + r.Status + ".")));
            }
            return file;
        }

        static string HashOf(string file)
        {
            try
            {
                using (FileStream fs = File.OpenRead(file))
                using (SHA256 sha = SHA256.Create())
                {
                    byte[] h = sha.ComputeHash(fs);
                    StringBuilder b = new StringBuilder();
                    foreach (byte x in h) b.Append(x.ToString("X2"));
                    return b.ToString();
                }
            }
            catch (Exception) { return null; }
        }
    }
}
