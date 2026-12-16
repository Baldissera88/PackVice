namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    // What PackVice found out about a file that did not match the SHA256 of the manifest.
    public sealed class MismatchFacts
    {
        public string File;
        public string FileName;
        public string ExpectedSha256, ActualSha256;
        public SignatureInfo Signature = new SignatureInfo();
        // From the file itself: the MSI properties, or the version info of an EXE.
        public string ProductName, ProductVersion, Publisher, ProductCode, UpgradeCode;
        public bool IsMsi;
    }

    // A download that is not what the manifest says. The file is in quarantine until the user decides.
    public sealed class WingetMismatchException : Exception
    {
        public readonly MismatchFacts Facts;
        public readonly WingetManifest Manifest;
        public readonly WingetInstaller Installer;

        public WingetMismatchException(string message, MismatchFacts facts, WingetManifest m, WingetInstaller i) : base(message)
        {
            Facts = facts;
            Manifest = m;
            Installer = i;
        }
    }

    // What may be done with a mismatched file.
    public sealed class MismatchDecision
    {
        public bool CanKeep;
        public bool BlockedByPolicy;
        // Why the file cannot be kept (shown beside Delete), or null.
        public string Reason;
        // A warning beside Keep, or null: the signer does not look like the publisher in the manifest.
        public string Warning;
    }

    public static class WingetMismatch
    {
        // Tests replace both. The defaults check the real file.
        public static Func<string, SignatureInfo> Verifier = Signer.VerifyFile;
        public static Func<string, AppPackage> Reader = delegate (string f) { return Services.GuessPackage == null ? null : Services.GuessPackage(f); };

        public static string QuarantineFolder()
        {
            return Path.Combine(Path.Combine(Path.GetTempPath(), "PackVice"), "quarantine");
        }

        // A new file name in the quarantine folder, with the real file name so the signature check sees the right type.
        public static string NewQuarantineFile(string fileName)
        {
            string dir = Path.Combine(QuarantineFolder(), Guid.NewGuid().ToString("N").Substring(0, 12));
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, fileName);
        }

        // Reads signature and product facts of a file. Never throws.
        public static MismatchFacts Inspect(string file, string expectedSha256, string actualSha256)
        {
            MismatchFacts f = new MismatchFacts();
            f.File = file;
            f.FileName = Path.GetFileName(file);
            f.ExpectedSha256 = expectedSha256;
            f.ActualSha256 = actualSha256;
            f.IsMsi = file.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
            try
            {
                Func<string, SignatureInfo> v = Verifier;
                SignatureInfo s = v == null ? null : v(file);
                if (s != null) f.Signature = s;
            }
            catch (Exception ex) { f.Signature = new SignatureInfo(); f.Signature.Message = "The signature could not be checked: " + ex.Message; }
            try
            {
                Func<string, AppPackage> r = Reader;
                AppPackage p = r == null ? null : r(file);
                if (p != null)
                {
                    f.ProductName = p.Name;
                    f.ProductVersion = p.Version;
                    f.Publisher = p.Publisher;
                    f.ProductCode = p.ProductCode;
                    f.UpgradeCode = p.UpgradeCode;
                }
            }
            catch (Exception) { }
            return f;
        }

        // Keep is allowed only for a valid signature, and never when the policy forbids it. A signer that does not
        // look like the manifest publisher gives a warning, not a block.
        public static MismatchDecision Decide(MismatchFacts f, WingetManifest m, bool blockedByPolicy)
        {
            MismatchDecision d = new MismatchDecision();
            if (blockedByPolicy)
            {
                d.BlockedByPolicy = true;
                d.Reason = "This is blocked by policy: your organization does not allow a download that differs from the manifest to be kept.";
                return d;
            }
            if (f == null || f.Signature == null || !f.Signature.Valid)
            {
                string status = f != null && f.Signature != null ? f.Signature.Status : null;
                string why = string.Equals(status, "NotSigned", StringComparison.OrdinalIgnoreCase)
                    ? "The file is not signed."
                    : "The signature is not valid" + (!string.IsNullOrEmpty(status) ? " (" + status + ")" : "") + ".";
                d.Reason = why + " PackVice keeps only a signed file that differs from the manifest.";
                return d;
            }
            d.CanKeep = true;
            string signer = f.Signature.Signer;
            if (m != null && !PublisherMatches(signer, m.Publisher, IdPublisher(m.Id)))
                d.Warning = "The file is signed by " + (string.IsNullOrEmpty(signer) ? "an unknown signer" : signer) + ", which does not look like the publisher in the manifest (" + (m.Publisher ?? "none") + "). Check before you keep it.";
            return d;
        }

        static string IdPublisher(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            int dot = id.IndexOf('.');
            return dot > 0 ? id.Substring(0, dot) : id;
        }

        static readonly string[] Suffixes = { "incorporated", "corporation", "limited", "company", "gmbh", "corp", "inc", "llc", "ltd", "plc", "ag", "sa", "bv", "co" };

        static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder b = new StringBuilder();
            foreach (string word in s.ToLowerInvariant().Split(new char[] { ' ', ',', '.', '-', '_', '(', ')' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (Array.IndexOf(Suffixes, word) >= 0) continue;
                foreach (char c in word) if (char.IsLetterOrDigit(c)) b.Append(c);
            }
            return b.ToString();
        }

        // True when the name in the certificate and one of the manifest names contain each other, ignoring case, spaces
        // and endings like LLC or Inc.
        public static bool PublisherMatches(string signer, params string[] names)
        {
            string a = Norm(signer);
            if (a.Length < 3) return false;
            foreach (string n in names)
            {
                string b = Norm(n);
                if (b.Length < 3) continue;
                if (a.IndexOf(b, StringComparison.Ordinal) >= 0 || b.IndexOf(a, StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        static void RemoveEmptyDir(string dir)
        {
            try
            {
                if (dir == null || !Directory.Exists(dir)) return;
                string root = Path.GetFullPath(QuarantineFolder());
                if (Path.GetFullPath(dir).StartsWith(root, StringComparison.OrdinalIgnoreCase) && Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir);
            }
            catch (Exception) { }
        }

        // Deletes the quarantine file and its folder.
        public static void Discard(MismatchFacts f)
        {
            if (f == null || string.IsNullOrEmpty(f.File)) return;
            try { if (File.Exists(f.File)) File.Delete(f.File); } catch (Exception) { }
            RemoveEmptyDir(Path.GetDirectoryName(f.File));
        }

        // Moves the kept file into the download folder under its real file name, in a folder for the version it really is.
        // Returns the new path.
        public static string MoveToDownloads(MismatchFacts f, WingetManifest m, WingetInstaller i, string root)
        {
            if (string.IsNullOrEmpty(root)) root = WingetDownload.DefaultFolder();
            string sha = f.ActualSha256 ?? "x";
            string version = !string.IsNullOrEmpty(f.ProductVersion) ? f.ProductVersion : m.Version + "-" + sha.Substring(0, Math.Min(8, sha.Length));
            WingetManifest asKept = new WingetManifest();
            asKept.Id = m.Id;
            asKept.Version = version;
            string target = WingetDownload.TargetFile(root, asKept, i);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            string old = f.File;
            SafeIo.Commit(old, target);
            RemoveEmptyDir(Path.GetDirectoryName(old));
            f.File = target;
            return target;
        }

        // The package for a kept file: the manifest values where the file says nothing, the file's own values where it does.
        public static AppPackage BuildPackage(MismatchFacts f, WingetManifest m, WingetInstaller i, string keptFile)
        {
            AppPackage p = WingetPackageBuilder.Build(m, i, keptFile);
            if (!string.IsNullOrEmpty(f.ProductVersion)) p.Version = f.ProductVersion;
            p.InstallerSha256 = f.ActualSha256;
            if (f.IsMsi && !string.IsNullOrEmpty(f.ProductCode))
            {
                p.IsMsi = true;
                p.ProductCode = f.ProductCode;
                bool has = false;
                foreach (AppRule r in p.Detection)
                    if (r.Kind == RuleKind.MsiProductCode) { r.ProductCode = f.ProductCode; has = true; }
                if (!has) p.Detection.Add(AppRule.MsiCode(f.ProductCode));
                p.UninstallCommand = "msiexec /x " + f.ProductCode + " /qn /norestart";
                if (!string.IsNullOrEmpty(f.UpgradeCode)) p.UpgradeCode = f.UpgradeCode;
            }
            string note = "Downloaded file differs from the winget manifest (newer vendor build); signature valid: "
                + (string.IsNullOrEmpty(f.Signature.Subject) ? f.Signature.Signer : f.Signature.Subject);
            p.Notes = string.IsNullOrEmpty(p.Notes) ? note : p.Notes + "\n" + note;
            return p;
        }
    }
}
