using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace PackVice
{
    public class SigningCert
    {
        public string Thumbprint;
        public string Subject;
        public DateTime Expires;
        public string Store;
        // The whole subject, such as "CN=Example Software, C=DK".
        public string SubjectName;
        public override string ToString()
        {
            return Subject + "  (expires " + Expires.ToString("yyyy-MM-dd") + ", " + Store + ", " + Thumbprint.Substring(0, 8) + "...)";
        }
    }

    // The Authenticode result of one file.
    public sealed class SignatureInfo
    {
        // Valid, NotSigned, HashMismatch, NotTrusted, UnknownError ... as Get-AuthenticodeSignature says it.
        public string Status = "Unknown";
        public string Message;
        // The common name of the signer, like "Google LLC", and the whole subject.
        public string Signer;
        public string Subject;
        public bool Valid { get { return string.Equals(Status, "Valid", StringComparison.OrdinalIgnoreCase); } }

        // Reads the lines of Signer.VerifyScriptOne: "Status=...", "Message=...", "Signer=...", "Subject=...".
        public static SignatureInfo Parse(string output)
        {
            SignatureInfo s = new SignatureInfo();
            foreach (string raw in (output ?? "").Split('\n'))
            {
                string line = raw.Trim();
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq), v = line.Substring(eq + 1).Trim();
                if (k == "Status" && v.Length > 0) s.Status = v;
                else if (k == "Message") s.Message = v;
                else if (k == "Signer" && v.Length > 0) s.Signer = v;
                else if (k == "Subject" && v.Length > 0) s.Subject = v;
            }
            return s;
        }
    }

    // Signs with Set-AuthenticodeSignature, which is built into Windows PowerShell and handles EXE, DLL, MSI, PS1 and more.
    public static class Signer
    {
        public static List<SigningCert> FindCodeSigningCerts()
        {
            List<SigningCert> list = new List<SigningCert>();
            foreach (StoreLocation loc in new StoreLocation[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
            {
                X509Store store = new X509Store(StoreName.My, loc);
                try
                {
                    store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
                    foreach (X509Certificate2 c in store.Certificates)
                    {
                        if (!c.HasPrivateKey || c.NotAfter < DateTime.Now) continue;
                        bool codeSigning = false;
                        foreach (X509Extension e in c.Extensions)
                        {
                            X509EnhancedKeyUsageExtension eku = e as X509EnhancedKeyUsageExtension;
                            if (eku == null) continue;
                            foreach (System.Security.Cryptography.Oid o in eku.EnhancedKeyUsages)
                                if (o.Value == "1.3.6.1.5.5.7.3.3") codeSigning = true;
                        }
                        if (!codeSigning) continue;
                        SigningCert s = new SigningCert();
                        s.Thumbprint = c.Thumbprint;
                        s.Subject = c.GetNameInfo(X509NameType.SimpleName, false);
                        s.SubjectName = c.Subject;
                        s.Expires = c.NotAfter;
                        s.Store = loc == StoreLocation.CurrentUser ? "CurrentUser" : "LocalMachine";
                        list.Add(s);
                    }
                }
                catch { }
                finally { store.Close(); }
            }
            return list;
        }

        static string RunPowerShell(string script, Dictionary<string, string> env, out int exitCode)
        {
            string ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(script));
            ProcessStartInfo psi = new ProcessStartInfo(ps, "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            foreach (KeyValuePair<string, string> kv in env) psi.EnvironmentVariables[kv.Key] = kv.Value ?? "";
            using (Process p = Process.Start(psi))
            {
                StringBuilder err = new StringBuilder();
                p.ErrorDataReceived += delegate (object s, DataReceivedEventArgs e) { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
                p.BeginErrorReadLine();
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                exitCode = p.ExitCode;
                string e2;
                lock (err) e2 = err.ToString();
                return (output + e2).Trim();
            }
        }

        const string SignScript = @"$ErrorActionPreference = 'Stop'
if ($env:PV_PFX) {
    $flags = [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::Exportable
    $cert = New-Object Security.Cryptography.X509Certificates.X509Certificate2($env:PV_PFX, $env:PV_PFXPW, $flags)
} else {
    $cert = Get-ChildItem -Path ""Cert:\$($env:PV_STORE)\My\$($env:PV_THUMB)""
}
$params = @{ Certificate = $cert; HashAlgorithm = 'SHA256'; IncludeChain = 'NotRoot' }
if ($env:PV_TS) { $params.TimestampServer = $env:PV_TS }
$failed = 0
foreach ($file in ($env:PV_FILES -split '\|')) {
    if (-not $file) { continue }
    $r = Set-AuthenticodeSignature -FilePath $file @params
    if ($r.Status -ne 'Valid') { $failed++ }
    '{0}: {1} {2}' -f (Split-Path $file -Leaf), $r.Status, $r.StatusMessage
}
exit $failed
";

        const string VerifyScript = @"foreach ($file in ($env:PV_FILES -split '\|')) {
    if (-not $file) { continue }
    $s = Get-AuthenticodeSignature -FilePath $file
    '{0}' -f (Split-Path $file -Leaf)
    '  Status:     {0}' -f $s.Status
    '  Message:    {0}' -f $s.StatusMessage
    if ($s.SignerCertificate) {
        '  Signer:     {0}' -f $s.SignerCertificate.Subject
        '  Issuer:     {0}' -f $s.SignerCertificate.Issuer
        '  Thumbprint: {0}' -f $s.SignerCertificate.Thumbprint
        '  Expires:    {0:yyyy-MM-dd}' -f $s.SignerCertificate.NotAfter
    }
    if ($s.TimeStamperCertificate) { '  Timestamp:  {0}' -f $s.TimeStamperCertificate.Subject } else { '  Timestamp:  none' }
    ''
}
";

        const string VerifyOneScript = @"$s = Get-AuthenticodeSignature -LiteralPath $env:PV_FILES
'Status={0}' -f $s.Status
'Message={0}' -f ($s.StatusMessage -replace '[\r\n]+', ' ')
if ($s.SignerCertificate) {
    'Signer={0}' -f $s.SignerCertificate.GetNameInfo([Security.Cryptography.X509Certificates.X509NameType]::SimpleName, $false)
    'Subject={0}' -f $s.SignerCertificate.Subject
}
";

        // The signature of one EXE or MSI. Never throws: a file that cannot be checked is reported as not valid.
        public static SignatureInfo VerifyFile(string file)
        {
            try
            {
                Dictionary<string, string> env = new Dictionary<string, string>();
                env["PV_FILES"] = file;
                int code;
                SignatureInfo s = SignatureInfo.Parse(RunPowerShell(VerifyOneScript, env, out code));
                if (s.Status == "Unknown") s.Message = "The signature could not be read.";
                return s;
            }
            catch (Exception ex)
            {
                SignatureInfo s = new SignatureInfo();
                s.Status = "Unknown";
                s.Message = "The signature could not be checked: " + ex.Message;
                return s;
            }
        }

        // The newest tool of the Windows SDK, such as signtool.exe, or null. kitsBin: tests give their own folder.
        public static string FindKitTool(string tool, string kitsBin = null)
        {
            try
            {
                if (kitsBin == null)
                {
                    string pf = Environment.GetEnvironmentVariable("ProgramFiles(x86)");
                    if (string.IsNullOrEmpty(pf)) pf = Environment.GetEnvironmentVariable("ProgramFiles");
                    if (string.IsNullOrEmpty(pf)) return null;
                    kitsBin = Path.Combine(Path.Combine(Path.Combine(pf, "Windows Kits"), "10"), "bin");
                }
                if (!Directory.Exists(kitsBin)) return null;
                string best = null;
                Version bestVersion = null;
                foreach (string dir in Directory.GetDirectories(kitsBin))
                {
                    Version v;
                    string file = Path.Combine(Path.Combine(dir, "x64"), tool);
                    if (!Version.TryParse(Path.GetFileName(dir), out v) || !File.Exists(file)) continue;
                    if (bestVersion == null || v > bestVersion) { best = file; bestVersion = v; }
                }
                if (best != null) return best;
                string plain = Path.Combine(Path.Combine(kitsBin, "x64"), tool);
                return File.Exists(plain) ? plain : null;
            }
            catch (Exception) { return null; }
        }

        // "CN=Example, O=Example" and "CN=Example,O=Example" are the same subject. The order of the parts counts.
        public static bool SameSubject(string a, string b)
        {
            return string.Equals(PlainSubject(a), PlainSubject(b), StringComparison.Ordinal);
        }

        static string PlainSubject(string s)
        {
            List<string> parts = new List<string>();
            StringBuilder part = new StringBuilder();
            bool quoted = false;
            foreach (char c in (s ?? "") + ",")
            {
                if (c == '"') quoted = !quoted;
                if (c != ',' || quoted) { part.Append(c); continue; }
                string p = part.ToString().Trim();
                part.Length = 0;
                if (p.Length == 0) continue;
                int eq = p.IndexOf('=');
                if (eq > 0)
                {
                    string key = p.Substring(0, eq).Trim().ToUpperInvariant();
                    // Two names of the same attribute.
                    if (key == "ST") key = "S";
                    p = key + "=" + p.Substring(eq + 1).Trim().Trim('"');
                }
                parts.Add(p);
            }
            return string.Join("\n", parts.ToArray());
        }

        // The subject of a .pfx file. Throws for a wrong password or a broken file.
        public static string PfxSubject(string path, string password)
        {
            X509Certificate2 c = new X509Certificate2(path, password ?? "");
            try { return c.Subject; }
            finally { c.Reset(); }
        }

        // signtool sign for one certificate of the store. A .pfx goes through PowerShell, so its password is on no command line.
        public static string SignToolArguments(string file, string thumbprint, bool machineStore, string timestampUrl)
        {
            StringBuilder a = new StringBuilder("sign /fd SHA256 /sha1 " + thumbprint);
            if (machineStore) a.Append(" /sm");
            if (!string.IsNullOrEmpty(timestampUrl)) a.Append(" /tr \"" + timestampUrl.Replace("\"", "") + "\" /td SHA256");
            a.Append(" \"" + file + "\"");
            return a.ToString();
        }

        static string SignWithSignTool(string signtool, string file, SigningCert cert, string timestampUrl, out bool ok)
        {
            ProcessStartInfo psi = new ProcessStartInfo(signtool, SignToolArguments(file, cert.Thumbprint, cert.Store == "LocalMachine", timestampUrl));
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            using (Process p = Process.Start(psi))
            {
                StringBuilder err = new StringBuilder();
                p.ErrorDataReceived += delegate (object s, DataReceivedEventArgs e) { if (e.Data != null) lock (err) err.AppendLine(e.Data); };
                p.BeginErrorReadLine();
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                ok = p.ExitCode == 0;
                string problem;
                lock (err) problem = err.ToString().Trim();
                return Path.GetFileName(file) + ": " + (ok ? "Signed (signtool)" : "Failed. " + (problem.Length > 0 ? problem : output.Trim()));
            }
        }

        public static string Sign(IEnumerable<string> files, SigningCert cert, string pfxPath, string pfxPassword, string timestampUrl, out bool allValid)
        {
            List<string> all = new List<string>(files), packages = new List<string>();
            string signtool = cert != null && string.IsNullOrEmpty(pfxPath) ? FindKitTool("signtool.exe") : null;
            if (signtool != null)
                for (int i = all.Count - 1; i >= 0; i--)
                    if (MsixReader.IsPackage(all[i])) { packages.Insert(0, all[i]); all.RemoveAt(i); }
            StringBuilder report = new StringBuilder();
            allValid = true;
            foreach (string package in packages)
            {
                bool ok;
                report.AppendLine(SignWithSignTool(signtool, package, cert, timestampUrl, out ok));
                allValid &= ok;
            }
            if (all.Count > 0)
            {
                bool ok;
                report.AppendLine(SignWithPowerShell(all, cert, pfxPath, pfxPassword, timestampUrl, out ok));
                allValid &= ok;
            }
            return report.ToString().Trim();
        }

        static string SignWithPowerShell(IEnumerable<string> files, SigningCert cert, string pfxPath, string pfxPassword, string timestampUrl, out bool allValid)
        {
            Dictionary<string, string> env = new Dictionary<string, string>();
            env["PV_FILES"] = string.Join("|", files);
            env["PV_TS"] = timestampUrl ?? "";
            if (!string.IsNullOrEmpty(pfxPath))
            {
                env["PV_PFX"] = pfxPath;
                env["PV_PFXPW"] = pfxPassword ?? "";
            }
            else
            {
                if (cert == null) throw new ArgumentException("Choose a certificate or a .pfx file.");
                env["PV_THUMB"] = cert.Thumbprint;
                env["PV_STORE"] = cert.Store;
            }
            int code;
            string output = RunPowerShell(SignScript, env, out code);
            allValid = code == 0;
            return output;
        }

        public static string Verify(IEnumerable<string> files)
        {
            Dictionary<string, string> env = new Dictionary<string, string>();
            env["PV_FILES"] = string.Join("|", files);
            int code;
            return RunPowerShell(VerifyScript, env, out code);
        }
    }
}
