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
        public override string ToString()
        {
            return Subject + "  (expires " + Expires.ToString("yyyy-MM-dd") + ", " + Store + ", " + Thumbprint.Substring(0, 8) + "...)";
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

        public static string Sign(IEnumerable<string> files, SigningCert cert, string pfxPath, string pfxPassword, string timestampUrl, out bool allValid)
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
