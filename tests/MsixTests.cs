namespace PackVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;
    using System.Xml;

    public static class MsixTests
    {
        public static void Run()
        {
            Zip();
            BlockMap();
            Manifest();
            Build();
            Signing();
            Command();
        }

        // Bytes that differ from block to block.
        static byte[] Data(int length)
        {
            byte[] b = new byte[length];
            for (int i = 0; i < length; i++) b[i] = (byte)(i * 31 + i / 65536);
            return b;
        }

        static string Sha(byte[] b, int from, int count)
        {
            using (SHA256 s = SHA256.Create()) return Convert.ToBase64String(s.ComputeHash(b, from, count));
        }

        static ushort U16(byte[] b, long at) { return BitConverter.ToUInt16(b, (int)at); }
        static uint U32(byte[] b, long at) { return BitConverter.ToUInt32(b, (int)at); }

        // python3 reads every entry and checks its CRC.
        static void CheckWithPython(string zip, string what)
        {
            if (!MsiTools.Have("python3")) { T.Skip(what + " (python3)"); return; }
            string o = MsiTools.Run("python3", "-I", "-m", "zipfile", "-t", zip);
            T.Check(!o.Contains("Error") && !o.Contains("bad"), what + ": python3 -m zipfile -t: " + o);
        }

        static void Zip()
        {
            string dir = MsiTools.TempDir();
            try
            {
                T.Equal("VFS/a%20b/c%5B1%5D%2B%23.txt", ZipStoreWriter.EncodeName("VFS\\a b\\c[1]+#.txt"), "zip name: reserved characters");
                T.Equal("%C3%A6.exe", ZipStoreWriter.EncodeName("\u00e6.exe"), "zip name: UTF-8 bytes");
                T.Equal("a-b_c.~d", ZipStoreWriter.EncodeName("a-b_c.~d"), "zip name: the others stay");

                string zip = Path.Combine(dir, "a.zip");
                int[] sizes = { 0, 1, 65536, 65537 };
                Dictionary<string, int> headers = new Dictionary<string, int>();
                using (FileStream fs = new FileStream(zip, FileMode.Create, FileAccess.ReadWrite))
                {
                    ZipStoreWriter w = new ZipStoreWriter(fs);
                    foreach (int n in sizes)
                    {
                        int blocks = 0;
                        long total = 0;
                        headers["f" + n] = w.Add("f" + n, new MemoryStream(Data(n)), 65536, delegate (byte[] b, int c) { blocks++; total += c; });
                        T.Check(total == n && blocks == (n + 65535) / 65536, "zip: blocks of " + n);
                    }
                    bool twice = false;
                    try { w.Add("F1", new MemoryStream(), 65536, null); }
                    catch (ArgumentException) { twice = true; }
                    T.Check(twice, "zip: a name is added once");
                    w.Finish();
                }
                using (ZipArchive za = ZipFile.OpenRead(zip))
                {
                    T.Equal(sizes.Length, za.Entries.Count, "zip: ZipArchive reads the entries");
                    foreach (int n in sizes)
                        using (Stream s = za.GetEntry("f" + n).Open())
                        using (MemoryStream m = new MemoryStream())
                        {
                            s.CopyTo(m);
                            T.Check(m.Length == n && Sha(m.ToArray(), 0, n) == Sha(Data(n), 0, n), "zip: content of " + n);
                        }
                }
                CheckWithPython(zip, "zip");

                // The local header of the first entry has the size that was returned, and the end is ZIP64.
                byte[] all = File.ReadAllBytes(zip);
                T.Check(U32(all, 0) == 0x04034b50 && 30 + U16(all, 26) + U16(all, 28) == headers["f0"], "zip: local header size");
                long end = all.Length - 22;
                T.Check(U32(all, end) == 0x06054b50 && U16(all, end + 8) == 0xFFFF && U32(all, end + 16) == 0xFFFFFFFF, "zip: the end record points to ZIP64");
                T.Check(U32(all, end - 20) == 0x07064b50 && U32(all, end - 20 - 56) == 0x06064b50, "zip: ZIP64 record and locator");
            }
            finally { MsiTools.Cleanup(dir); }
        }

        static void BlockMap()
        {
            // Hand-computed: SHA-256 of one zero byte, and of 65536 and 1 bytes of the pattern.
            T.Equal("bjQLnP+zepicpUTmu3gKLHiQHT+zNzh2hRGjBhevoB0=", MsixBlockMap.Hash(new byte[1], 1), "block map: the hash of one zero byte");
            byte[] data = Data(65537);
            BlockMapFile f = new BlockMapFile();
            f.Name = @"VFS\ProgramFilesX64\a b.bin";
            f.Size = 65537;
            f.LfhSize = 77;
            f.Hashes.Add(Sha(data, 0, 65536));
            f.Hashes.Add(Sha(data, 65536, 1));
            BlockMapFile empty = new BlockMapFile();
            empty.Name = "empty.txt";
            empty.LfhSize = 39;
            string xml = Encoding.UTF8.GetString(MsixBlockMap.Write(new BlockMapFile[] { f, empty }));
            T.Check(xml.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\" standalone=\"no\"?><BlockMap", StringComparison.Ordinal), "block map: declaration: " + xml.Substring(0, 60));
            T.Check(xml.Contains("<File Name=\"VFS\\ProgramFilesX64\\a b.bin\" Size=\"65537\" LfhSize=\"77\"><Block Hash=\"" + f.Hashes[0] + "\" /><Block Hash=\"" + f.Hashes[1] + "\" /></File>"), "block map: a file with two blocks");
            T.Check(xml.Contains("<File Name=\"empty.txt\" Size=\"0\" LfhSize=\"39\" />"), "block map: an empty file has no block");
        }

        static void Manifest()
        {
            T.Check(MsixManifest.PublisherProblem("CN=Example Software, O=Example, C=DK") == null, "publisher: a full subject");
            T.Check(MsixManifest.PublisherProblem("CN=\"Example, Inc.\", C=DK") == null, "publisher: a quoted comma");
            T.Check(MsixManifest.PublisherProblem("Example") != null && MsixManifest.PublisherProblem("") != null && MsixManifest.PublisherProblem("CN=a,C=DK") != null, "publisher: other text");
            T.Equal("ExampleNotes4.2", MsixManifest.CleanName("Example Notes (4.2)"), "package name");
            T.Check(MsixManifest.CleanName("\u00e6").Length >= 3 && MsixManifest.CleanName("ab").Length >= 3, "package name: at least 3");
            T.Equal("1.2.0.0", MsixManifest.CleanVersion("1.2"), "version: four parts");
            T.Check(MsixManifest.CleanVersion("1.2.3.4.5") == null && MsixManifest.CleanVersion("1.70000") == null && MsixManifest.CleanVersion("a") == null, "version: not a version");
        }

        static MsixOptions Options()
        {
            MsixOptions o = new MsixOptions();
            o.Name = "ExampleNotes";
            o.Publisher = "CN=Example Software, C=DK";
            o.PublisherDisplayName = "Example Software";
            o.DisplayName = "Example Notes & more";
            o.Version = "4.2.1.0";
            o.Compress = false;
            return o;
        }

        static string Build_(string dir, out MsixResult result, out CaptureData d)
        {
            d = CaptureTests.WithFiles(dir);
            // A program of more than one block, an empty file and a name with characters that are encoded.
            CapturedFile exe = d.Files.Find(delegate (CapturedFile f) { return f.Relative.EndsWith("notes.exe", StringComparison.Ordinal); });
            File.WriteAllBytes(Path.Combine(d.FilesFolder, exe.Stored), Data(65537));
            CapturedFile chm = d.Files.Find(delegate (CapturedFile f) { return f.Relative.EndsWith("notes.chm", StringComparison.Ordinal); });
            chm.Relative = @"Example\Notes\help\my notes [1].chm";
            File.WriteAllBytes(Path.Combine(d.FilesFolder, chm.Stored), new byte[0]);
            string msix = Path.Combine(dir, "notes.msix");
            result = MsixBuilder.Build(d, Options(), msix, null);
            return msix;
        }

        static byte[] Entry(ZipArchive za, string name)
        {
            using (Stream s = za.GetEntry(name).Open())
            using (MemoryStream m = new MemoryStream())
            {
                s.CopyTo(m);
                return m.ToArray();
            }
        }

        static void Build()
        {
            string dir = MsiTools.TempDir();
            Action<string, IList<CapturedRegistry>> hive = MsixBuilder.WriteHive;
            try
            {
                List<CapturedRegistry> written = new List<CapturedRegistry>();
                MsixBuilder.WriteHive = delegate (string file, IList<CapturedRegistry> values) { written.AddRange(values); File.WriteAllText(file, "hive"); };
                MsixResult result;
                CaptureData d;
                string msix = Build_(dir, out result, out d);
                T.Check(result.Applications == 1 && !result.UsedMakeappx, "msix: one app for the two shortcuts to it");
                T.Check(result.Warnings.Exists(delegate (string w) { return w.Contains("ExampleSvc"); }), "msix: the service is named as left out");
                T.Check(written.Count > 0 && written.TrueForAll(delegate (CapturedRegistry r) { return MsixRegistryHive.HivePath(r) != null; }), "msix: only HKLM\\SOFTWARE goes to Registry.dat");
                T.Equal(@"REGISTRY\MACHINE\SOFTWARE\WOW6432Node\Example32", MsixRegistryHive.HivePath(written.Find(delegate (CapturedRegistry r) { return r.View32; })), "msix: the 32-bit path in the hive");
                CheckWithPython(msix, "msix");

                byte[] raw = File.ReadAllBytes(msix);
                using (ZipArchive za = ZipFile.OpenRead(msix))
                {
                    List<string> names = new List<string>();
                    foreach (ZipArchiveEntry e in za.Entries) names.Add(e.FullName);
                    T.Check(names.Contains("VFS/ProgramFilesX64/Example/Notes/notes.exe") && names.Contains("VFS/ProgramFilesX64/Example/Notes/help/my%20notes%20%5B1%5D.chm"), "msix: VFS paths, encoded");
                    T.Check(names.Contains("VFS/Common%20AppData/Vendor/settings.ini") && names.Contains("VFS/SystemX64/example.dll") && names.Contains("Registry.dat"), "msix: other folders and the hive");
                    T.Check(!names.Exists(delegate (string n) { return n.Contains("user.cfg") || n.EndsWith(".lnk"); }), "msix: no per-user files, no links");
                    T.Equal("[Content_Types].xml", names[names.Count - 1], "msix: content types last");
                    T.Equal("AppxBlockMap.xml", names[names.Count - 2], "msix: then the block map");

                    XmlDocument map = new XmlDocument();
                    map.Load(new MemoryStream(Entry(za, "AppxBlockMap.xml")));
                    XmlNodeList files = map.GetElementsByTagName("File");
                    T.Equal(names.Count - 2, files.Count, "block map: every part but itself and the content types");
                    bool hashes = true, headers = true, sizes = true;
                    int at = 0, i = 0;
                    foreach (XmlElement file in files)
                    {
                        // The local headers lie one after the other: each is LfhSize long and then the content.
                        int lfh = int.Parse(file.GetAttribute("LfhSize")), size = int.Parse(file.GetAttribute("Size"));
                        headers &= U32(raw, at) == 0x04034b50 && lfh == 30 + U16(raw, at + 26) + U16(raw, at + 28);
                        byte[] content = Entry(za, names[i++]);
                        sizes &= content.Length == size && ZipStoreWriter.EncodeName(file.GetAttribute("Name")) == names[i - 1];
                        XmlNodeList blocks = file.GetElementsByTagName("Block");
                        hashes &= blocks.Count == (size + 65535) / 65536;
                        for (int b = 0; b < blocks.Count; b++)
                            hashes &= ((XmlElement)blocks[b]).GetAttribute("Hash") == Sha(content, b * 65536, Math.Min(65536, size - b * 65536));
                        at += lfh + size;
                    }
                    T.Check(headers, "block map: LfhSize is what was written");
                    T.Check(sizes, "block map: names and sizes");
                    T.Check(hashes, "block map: a hash for each 64 KB block");

                    XmlDocument types = new XmlDocument();
                    types.Load(new MemoryStream(Entry(za, "[Content_Types].xml")));
                    string t = types.OuterXml;
                    T.Check(t.Contains("Extension=\"exe\"") && t.Contains("Extension=\"png\"") && t.Contains("PartName=\"/AppxBlockMap.xml\"") && t.Contains("PartName=\"/AppxManifest.xml\""), "content types: " + t);

                    XmlDocument manifest = new XmlDocument();
                    manifest.Load(new MemoryStream(Entry(za, "AppxManifest.xml")));
                    XmlNamespaceManager ns = new XmlNamespaceManager(manifest.NameTable);
                    ns.AddNamespace("m", "http://schemas.microsoft.com/appx/manifest/foundation/windows10");
                    ns.AddNamespace("uap", "http://schemas.microsoft.com/appx/manifest/uap/windows10");
                    ns.AddNamespace("rescap", "http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities");
                    XmlElement identity = (XmlElement)manifest.SelectSingleNode("/m:Package/m:Identity", ns);
                    T.Check(identity.GetAttribute("Publisher") == "CN=Example Software, C=DK" && identity.GetAttribute("Version") == "4.2.1.0" && identity.GetAttribute("ProcessorArchitecture") == "x64", "manifest: identity");
                    XmlElement app = (XmlElement)manifest.SelectSingleNode("//m:Application", ns);
                    T.Equal(@"VFS\ProgramFilesX64\Example\Notes\notes.exe", app.GetAttribute("Executable"), "manifest: the program");
                    T.Equal("Windows.FullTrustApplication", app.GetAttribute("EntryPoint"), "manifest: full trust");
                    XmlElement visual = (XmlElement)app.SelectSingleNode("uap:VisualElements", ns);
                    T.Check(names.Contains(visual.GetAttribute("Square44x44Logo").Replace('\\', '/')) && names.Contains(visual.GetAttribute("Square150x150Logo").Replace('\\', '/')) && names.Contains("Assets/StoreLogo.png"), "manifest: the logos are there");
                    T.Check(manifest.SelectSingleNode("//rescap:Capability[@Name='runFullTrust']", ns) != null, "manifest: runFullTrust");
                    byte[] logo = Entry(za, visual.GetAttribute("Square44x44Logo").Replace('\\', '/'));
                    T.Check(logo.Length > 8 && logo[1] == 'P' && logo[2] == 'N' && logo[19] == 44, "manifest: the logo is a 44 pixel PNG");
                }

                MsixInfo info = MsixReader.Read(msix);
                T.Check(info.Name == "ExampleNotes" && info.Version == "4.2.1.0" && info.DisplayName == "Example Notes & more" && !info.Signed, "reader: identity");
                T.Check(info.Capabilities.Count == 1 && info.Applications.Count == 1 && info.Applications[0].Contains("notes.exe") && info.MinVersion == "10.0.17763.0", "reader: apps and capabilities");
                string report = Analyzer.Describe(msix);
                T.Check(report.Contains("Package name:    ExampleNotes") && report.Contains("Not signed") && report.Contains("runFullTrust"), "analyze: an msix");

                // Without a shortcut the biggest program is taken; without a program there is no package.
                foreach (CapturedShortcut s in d.Shortcuts) s.Selected = false;
                MsixResult r2 = MsixBuilder.Build(d, Options(), Path.Combine(dir, "b.msix"), null);
                T.Check(r2.Applications == 1 && r2.Warnings.Exists(delegate (string w) { return w.Contains("no shortcut"); }), "msix: a program without a shortcut");
                foreach (CapturedFile f in d.Files) if (f.Relative.EndsWith(".exe", StringComparison.Ordinal)) f.Selected = false;
                bool refused = false;
                try { MsixBuilder.Build(d, Options(), Path.Combine(dir, "c.msix"), null); }
                catch (ArgumentException) { refused = true; }
                T.Check(refused, "msix: no program, no package");

                MsixBuilder.WriteHive = null;
                foreach (CapturedFile f in d.Files) if (!f.Fixed) f.Selected = true;
                MsixResult r3 = MsixBuilder.Build(d, Options(), Path.Combine(dir, "d.msix"), null);
                T.Check(r3.Warnings.Exists(delegate (string w) { return w.Contains("only be written on Windows"); }), "msix: no hive off Windows, and it is said");

                bool notOne = false;
                string other = Path.Combine(dir, "other.msix");
                using (ZipArchive za = ZipFile.Open(other, ZipArchiveMode.Create)) za.CreateEntry("a.txt");
                try { MsixReader.Read(other); }
                catch (InvalidDataException) { notOne = true; }
                T.Check(notOne && Analyzer.Describe(other).Contains("Could not read the package"), "reader: another zip");
            }
            finally
            {
                MsixBuilder.WriteHive = hive;
                MsiTools.Cleanup(dir);
            }
        }

        static void Signing()
        {
            T.Check(Signer.SameSubject("CN=Example, O=Example, C=DK", "CN=Example,O=Example,C=DK"), "subject: spaces");
            T.Check(Signer.SameSubject("CN=A, ST=Zealand", "cn=A, S=Zealand"), "subject: names of attributes");
            T.Check(!Signer.SameSubject("CN=A, C=DK", "C=DK, CN=A") && !Signer.SameSubject("CN=A", "CN=B"), "subject: order and value");
            T.Check(Signer.SameSubject("CN=\"A, B\", C=DK", "CN=\"A, B\",C=DK"), "subject: a quoted comma");
            T.Equal("sign /fd SHA256 /sha1 ABC /tr \"http://timestamp.example\" /td SHA256 \"C:\\a b.msix\"", Signer.SignToolArguments(@"C:\a b.msix", "ABC", false, "http://timestamp.example"), "signtool: arguments");
            T.Check(Signer.SignToolArguments("a.msix", "ABC", true, "").Contains(" /sm "), "signtool: the machine store");

            string dir = MsiTools.TempDir();
            try
            {
                foreach (string v in new string[] { "10.0.19041.0", "10.0.26100.0", "10.0.9000.0" })
                {
                    Directory.CreateDirectory(Path.Combine(Path.Combine(dir, v), "x64"));
                    if (v != "10.0.9000.0") File.WriteAllText(Path.Combine(Path.Combine(Path.Combine(dir, v), "x64"), "signtool.exe"), "");
                }
                T.Check(Signer.FindKitTool("signtool.exe", dir).Contains("10.0.26100.0"), "kit tool: the newest version");
                T.Check(Signer.FindKitTool("makeappx.exe", dir) == null, "kit tool: not there");
            }
            finally { MsiTools.Cleanup(dir); }
        }

        static void Command()
        {
            string dir = MsiTools.TempDir();
            string log = Cli.LogFolder;
            Action<MsiProject, string, Action<string>> build = CliBuild.BuildMsiFile;
            Func<string> makeappx = MsixBuilder.FindMakeappx;
            try
            {
                Cli.LogFolder = dir;
                MsixBuilder.FindMakeappx = delegate { return null; };
                List<MsiProject> built = new List<MsiProject>();
                CliBuild.BuildMsiFile = delegate (MsiProject p, string output, Action<string> l) { built.Add(p); File.WriteAllText(output, "msi"); };
                string pvcap = Path.Combine(dir, "notes.pvcap");
                CaptureData d = CaptureTests.WithFiles(dir);
                d.SetupFile = "notes-setup.exe";
                CaptureFile.Save(d, pvcap);
                StringWriter o = new StringWriter(), e = new StringWriter();
                T.Equal(CliExit.Ok, Cli.Run(new string[] { "build", "msi", "--capture", pvcap, "--manufacturer", "Example", "--version", "4.2.1" }, o, e, CancellationToken.None), "cli: build msi from a capture: " + e);
                T.Check(File.Exists(Path.Combine(dir, "notes-setup 4.2.1.msi")) && built[0].ProductName == "notes-setup" && built[0].Files.Count > 0, "cli: the msi and its project");
                Cli.Run(new string[] { "build", "msi", "--capture", pvcap, "--manufacturer", "Example", "--version", "4.3.0" }, o, e, CancellationToken.None);
                T.Equal(built[0].UpgradeCode, built[1].UpgradeCode, "cli: the upgrade code stays for the same product");

                string msix = Path.Combine(dir, "out.msix");
                T.Equal(CliExit.Ok, Cli.Run(new string[] { "build", "msix", "--capture", pvcap, "--publisher", "CN=Example Software", "--out", msix }, o, e, CancellationToken.None), "cli: build msix: " + e);
                MsixInfo info = MsixReader.Read(msix);
                T.Check(info.Name == "notes-setup" && info.PublisherDisplayName == "Example Software" && info.Version == "1.0.0.0", "cli: msix identity");
                T.Equal(CliExit.Usage, Cli.Run(new string[] { "build", "msix", "--capture", pvcap }, o, e, CancellationToken.None), "cli: msix needs a publisher");
                T.Equal(CliExit.Usage, Cli.Run(new string[] { "build", "msix", "--project", pvcap, "--publisher", "CN=A" }, o, e, CancellationToken.None), "cli: msix is not built from a project");
                T.Equal(CliExit.Usage, Cli.Run(new string[] { "build", "msi", "--capture", Path.Combine(dir, "no.pvcap") }, o, e, CancellationToken.None), "cli: a missing file");

                string project = Path.Combine(dir, "p.pvproj");
                MsiProject plain = new MsiProject();
                plain.ProductName = "Plain";
                plain.Manufacturer = "Example";
                plain.UpgradeCode = "{11111111-2222-3333-4444-555555555556}";
                plain.InstallCommand = "cmd /c exit 0";
                using (FileStream fs = File.Create(project)) new System.Xml.Serialization.XmlSerializer(typeof(MsiProject)).Serialize(fs, plain);
                T.Equal(CliExit.Ok, Cli.Run(new string[] { "build", "msi", "--project", project }, o, e, CancellationToken.None), "cli: build msi from a project: " + e);
                T.Check(File.Exists(Path.Combine(dir, "Plain 1.0.0.msi")), "cli: the file name");
                T.Equal("Example, Inc.", CliBuild.CommonName("CN=\"Example, Inc.\", C=DK"), "cli: the CN");
            }
            finally
            {
                Cli.LogFolder = log;
                CliBuild.BuildMsiFile = build;
                MsixBuilder.FindMakeappx = makeappx;
                MsiTools.Cleanup(dir);
            }
        }
    }
}
