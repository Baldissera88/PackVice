namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    // A winget download that differs from the manifest: quarantine, the rules for keeping it, and the package. No network and
    // no real signatures: the verifier and the file reader are fakes.
    public static class WingetMismatchTests
    {
        const string Hash = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";

        static SignatureInfo Sig(string status, string signer)
        {
            SignatureInfo s = new SignatureInfo();
            s.Status = status;
            s.Signer = signer;
            s.Subject = signer == null ? null : "CN=" + signer + ", O=" + signer;
            return s;
        }

        static WingetManifest Manifest()
        {
            WingetManifest m = new WingetManifest();
            m.Id = "ExampleSoftware.ExampleNotes";
            m.Name = "Example Notes";
            m.Publisher = "Example Software";
            m.Version = "159.0.8154.59";
            WingetInstaller i = new WingetInstaller();
            i.Architecture = "x86";
            i.Scope = "machine";
            i.InstallerType = "wix";
            i.Url = "https://downloads.example.com/notes-standalone.msi";
            i.Sha256 = Hash;
            i.ProductCode = "{11111111-1111-4111-8111-111111111111}";
            m.Installers.Add(i);
            return m;
        }

        public static void Run()
        {
            Func<string, SignatureInfo> oldV = WingetMismatch.Verifier;
            Func<string, AppPackage> oldR = WingetMismatch.Reader;
            Func<string, object> oldP = Policy.Source;
            try
            {
                Quarantine();
                Rules();
                Publisher();
                PackageUpdate();
                MsiRules();
                SignatureText();
            }
            finally
            {
                WingetMismatch.Verifier = oldV;
                WingetMismatch.Reader = oldR;
                Policy.Source = oldP;
            }
        }

        static void Quarantine()
        {
            WingetMismatch.Verifier = delegate (string f) { return Sig("Valid", "Example Software Ltd"); };
            WingetMismatch.Reader = delegate (string f)
            {
                AppPackage p = new AppPackage();
                p.Name = "Example Notes"; p.Version = "159.0.8154.108"; p.Publisher = "Example Software Ltd";
                p.ProductCode = "{22222222-2222-4222-8222-222222222222}"; p.UpgradeCode = "{33333333-3333-4333-8333-333333333333}";
                return p;
            };
            WingetManifest m = Manifest();
            WingetInstaller i = m.Installers[0];
            FakeWingetHttp http = new FakeWingetHttp();
            http.Files[i.Url] = Encoding.ASCII.GetBytes("a newer build");
            string root = Path.Combine(Path.GetTempPath(), "pvmm-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                WingetMismatchException mx = null;
                try { WingetDownload.Download(http, m, i, root, null, CancellationToken.None); }
                catch (WingetMismatchException ex) { mx = ex; }
                T.Check(mx != null, "mismatch: quarantined instead of deleted");
                if (mx == null) return;
                T.Check(File.Exists(mx.Facts.File), "mismatch: the file is kept in quarantine");
                T.Check(!File.Exists(WingetDownload.TargetFile(root, m, i)), "mismatch: nothing in the download folder yet");
                T.Equal(Hash, mx.Facts.ExpectedSha256, "mismatch: expected hash");
                T.Equal(WingetTests.Sha(Encoding.ASCII.GetBytes("a newer build")), mx.Facts.ActualSha256, "mismatch: actual hash");
                T.Check(mx.Facts.Signature.Valid, "mismatch: signature read");
                T.Equal("159.0.8154.108", mx.Facts.ProductVersion, "mismatch: version of the file");
                T.Equal("notes-standalone.msi", mx.Facts.FileName, "mismatch: real file name");

                string q = mx.Facts.File;
                string kept = WingetMismatch.MoveToDownloads(mx.Facts, m, i, root);
                T.Check(File.Exists(kept) && !File.Exists(q), "keep: moved out of quarantine");
                T.Equal("notes-standalone.msi", Path.GetFileName(kept), "keep: real file name");
                T.Check(kept.StartsWith(root, StringComparison.Ordinal) && kept.Contains("159.0.8154.108"), "keep: folder of the real version");

                AppPackage p = WingetMismatch.BuildPackage(mx.Facts, m, i, kept);
                T.Equal("159.0.8154.108", p.Version, "package: real version");
                T.Equal(mx.Facts.ActualSha256, p.InstallerSha256, "package: real hash");
                T.Equal("{22222222-2222-4222-8222-222222222222}", p.ProductCode, "package: real product code");
                T.Equal("msiexec /x {22222222-2222-4222-8222-222222222222} /qn /norestart", p.UninstallCommand, "package: uninstall with the real code");
                T.Equal(1, p.Detection.Count, "package: one detection rule");
                T.Equal("{22222222-2222-4222-8222-222222222222}", p.Detection[0].ProductCode, "package: detection with the real code");
                T.Check(p.Notes != null && p.Notes.Contains("differs from the winget manifest") && p.Notes.Contains("Example Software Ltd"), "package: note about the difference");
                T.Equal("159.0.8154.59", p.WingetVersion, "package: winget version stays the manifest's");

                // delete path
                WingetMismatchException m2 = null;
                try { WingetDownload.Download(http, m, i, root, null, CancellationToken.None); }
                catch (WingetMismatchException ex) { m2 = ex; }
                string q2 = m2.Facts.File;
                WingetMismatch.Discard(m2.Facts);
                T.Check(!File.Exists(q2) && !Directory.Exists(Path.GetDirectoryName(q2)), "delete: file and quarantine folder are gone");
            }
            finally { try { Directory.Delete(root, true); } catch (Exception) { } }
        }

        static void Rules()
        {
            WingetManifest m = Manifest();
            MismatchFacts good = new MismatchFacts();
            good.Signature = Sig("Valid", "Example Software Ltd");
            MismatchDecision d = WingetMismatch.Decide(good, m, false);
            T.Check(d.CanKeep && d.Warning == null, "decide: valid signature and matching publisher can be kept");

            MismatchFacts other = new MismatchFacts();
            other.Signature = Sig("Valid", "Somebody Else Inc");
            d = WingetMismatch.Decide(other, m, false);
            T.Check(d.CanKeep && d.Warning != null, "decide: valid but another signer can be kept with a warning");

            MismatchFacts unsigned = new MismatchFacts();
            unsigned.Signature = Sig("NotSigned", null);
            d = WingetMismatch.Decide(unsigned, m, false);
            T.Check(!d.CanKeep && d.Reason.Contains("not signed"), "decide: not signed cannot be kept");

            MismatchFacts bad = new MismatchFacts();
            bad.Signature = Sig("HashMismatch", "Example Software Ltd");
            d = WingetMismatch.Decide(bad, m, false);
            T.Check(!d.CanKeep && d.Reason.Contains("HashMismatch"), "decide: invalid signature cannot be kept");

            d = WingetMismatch.Decide(good, m, true);
            T.Check(!d.CanKeep && d.BlockedByPolicy && d.Reason.Contains("policy"), "decide: policy blocks even a valid file");

            Policy.Source = delegate (string n) { return n == PolicyNames.BlockHashMismatch ? (object)1 : null; };
            T.Check(Policy.IsOn(PolicyNames.BlockHashMismatch), "policy: BlockWingetHashMismatch is read");
            T.Equal("BlockWingetHashMismatch", PolicyNames.BlockHashMismatch, "policy: name");
            Policy.Source = delegate (string n) { return null; };
            T.Check(!Policy.IsOn(PolicyNames.BlockHashMismatch), "policy: off by default");

            // the verifier throws: not valid
            WingetMismatch.Verifier = delegate (string f) { throw new InvalidOperationException("no powershell"); };
            WingetMismatch.Reader = delegate (string f) { throw new InvalidOperationException("no msi"); };
            string tmp = Path.Combine(Path.GetTempPath(), "pvmm-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".msi");
            File.WriteAllText(tmp, "x");
            try
            {
                MismatchFacts f = WingetMismatch.Inspect(tmp, Hash, Hash);
                T.Check(!WingetMismatch.Decide(f, m, false).CanKeep, "inspect: a failed check never allows keeping");
            }
            finally { File.Delete(tmp); }
        }

        static void Publisher()
        {
            T.Check(WingetMismatch.PublisherMatches("Google LLC", "Google LLC"), "publisher: equal");
            T.Check(WingetMismatch.PublisherMatches("Google LLC", "Google"), "publisher: ending ignored");
            T.Check(WingetMismatch.PublisherMatches("Mozilla Corporation", "Mozilla"), "publisher: corporation");
            T.Check(WingetMismatch.PublisherMatches("Example Software Ltd", null, "ExampleSoftware"), "publisher: from the id, no spaces");
            T.Check(!WingetMismatch.PublisherMatches("Somebody Else Inc", "Example Software", "ExampleSoftware"), "publisher: different");
            T.Check(!WingetMismatch.PublisherMatches(null, "Example Software"), "publisher: no signer");
        }

        static void PackageUpdate()
        {
            // An EXE: version and hash change, no product code
            WingetManifest m = Manifest();
            m.Installers[0].InstallerType = "inno";
            m.Installers[0].ProductCode = null;
            MismatchFacts f = new MismatchFacts();
            f.ActualSha256 = "ABCD";
            f.ProductVersion = "9.9.9";
            f.Signature = Sig("Valid", "Example Software Ltd");
            AppPackage p = WingetMismatch.BuildPackage(f, m, m.Installers[0], Path.Combine(Path.GetTempPath(), "setup.exe"));
            T.Equal("9.9.9", p.Version, "exe package: real version");
            T.Equal("ABCD", p.InstallerSha256, "exe package: real hash");
            T.Check(!p.IsMsi && string.IsNullOrEmpty(p.ProductCode), "exe package: no product code");
        }

        static void MsiRules()
        {
            T.Check(MsiWrapRules.IsMsiFile("C:\\a\\Setup.MSI"), "msi: by extension");
            T.Check(!MsiWrapRules.IsMsiFile("setup.exe"), "msi: exe is not");
            WingetInstaller wix = new WingetInstaller();
            wix.InstallerType = "wix";
            T.Check(MsiWrapRules.IsMsiInstaller(wix, "x.bin"), "msi: wix type");
            WingetInstaller inno = new WingetInstaller();
            inno.InstallerType = "inno";
            T.Check(!MsiWrapRules.IsMsiInstaller(inno, "setup.exe"), "msi: inno is not");
            T.Check(MsiWrapRules.IsMsiInstaller(inno, "setup.msi"), "msi: file name wins");

            List<PackageFile> files = new List<PackageFile>();
            files.Add(new PackageFile("C:\\p\\a.msi", "a.msi"));
            files.Add(new PackageFile("C:\\p\\b.txt", "b.txt"));
            T.Check(MsiWrapRules.MsiRunBy(files, "\"[INSTALLDIR]a.msi\" /qn") != null, "msi: run on install is found");
            T.Check(MsiWrapRules.MsiRunBy(files, "", null) == null, "msi: a payload MSI that is not run is fine");
            T.Check(MsiWrapRules.SoleSetup(files) == null, "msi: two files have no sole setup");
            files.RemoveAt(1);
            T.Equal("a.msi", MsiWrapRules.SoleSetup(files).RelativePath, "msi: sole setup");

            string dir = Path.Combine(Path.GetTempPath(), "pvmw-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            try
            {
                PackageFile exe = new PackageFile(Path.Combine(dir, "setup.exe"), "setup.exe");
                AppPackage pe = MsiWrapRules.PackageForSetup(exe, "\"[INSTALLDIR]setup.exe\" /S", null);
                T.Equal("setup.exe /S", pe.InstallCommand, "test setup: exe with the arguments of the form");
                PackageFile msi = new PackageFile(Path.Combine(dir, "a b.msi"), "a b.msi");
                AppPackage pm = MsiWrapRules.PackageForSetup(msi, null, null);
                T.Equal("msiexec /i \"a b.msi\" /qn /norestart", pm.InstallCommand, "test setup: msi default command");
                T.Check(pm.IsMsi, "test setup: msi flag");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }

            PeInfo x86 = new PeInfo(); x86.IsPe = true; x86.Is64Bit = false;
            PeInfo x64 = new PeInfo(); x64.IsPe = true; x64.Is64Bit = true;
            T.Check(!MsiWrapRules.Is64Bit(x86), "wrap: a 32-bit setup gives 32-bit");
            T.Check(MsiWrapRules.Is64Bit(x64) && MsiWrapRules.Is64Bit(new PeInfo()) && MsiWrapRules.Is64Bit(null), "wrap: 64-bit otherwise");
        }

        static void SignatureText()
        {
            SignatureInfo s = SignatureInfo.Parse("Status=Valid\nMessage=Signature verified.\nSigner=Google LLC\nSubject=CN=Google LLC, O=Google LLC\n");
            T.Check(s.Valid && s.Signer == "Google LLC" && s.Subject.StartsWith("CN="), "signature: parsed");
            SignatureInfo n = SignatureInfo.Parse("Status=NotSigned\nMessage=The file is not digitally signed.");
            T.Check(!n.Valid && n.Signer == null, "signature: not signed");
            T.Check(!SignatureInfo.Parse("").Valid, "signature: empty is not valid");
        }
    }
}
