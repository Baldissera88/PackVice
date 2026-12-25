namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Drawing;
    using System.Drawing.Drawing2D;
    using System.Drawing.Imaging;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Xml;

    public sealed class MsixOptions
    {
        // The package name (identity), the certificate subject, what people see, and the four-part version.
        public string Name, Publisher, PublisherDisplayName, DisplayName, Version, Description;
        // Use makeappx.exe, which compresses, when the Windows SDK is on this PC.
        public bool Compress = true;
    }

    public sealed class MsixResult
    {
        public List<string> Warnings = new List<string>();
        public int Files, Applications;
        public bool UsedMakeappx;
    }

    // Makes an MSIX of the ticked parts of a capture.
    public static class MsixBuilder
    {
        // Writes Registry.dat; null where that cannot be done. Tests replace it.
        internal static Action<string, IList<CapturedRegistry>> WriteHive = MsixRegistryHive.Supported
            ? new Action<string, IList<CapturedRegistry>>(MsixRegistryHive.Write) : null;

        // The path of makeappx.exe, or null. Tests replace it.
        internal static Func<string> FindMakeappx = delegate { return Signer.FindKitTool("makeappx.exe"); };

        sealed class Part
        {
            public string Name;          // in the package, with /
            public string Source;        // a file, or
            public byte[] Data;          // the content

            public Stream Open()
            {
                return Data != null ? (Stream)new MemoryStream(Data, false) : new FileStream(Source, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
        }

        // Where a captured file is in the package, or null when packages have no place for it.
        public static string PackagePath(CapturedFile f)
        {
            CaptureToken t = CaptureTokens.Find(f.Token);
            if (t == null || t.VfsFolder == null) return null;
            return "VFS/" + t.VfsFolder + "/" + f.Relative.Replace('\\', '/');
        }

        public static MsixResult Build(CaptureData d, MsixOptions o, string output, Action<string> log)
        {
            if (d == null) throw new ArgumentNullException("d");
            MsixResult result = new MsixResult();
            string work = Path.Combine(Path.GetTempPath(), "PackVice", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(work);
            try
            {
                List<Part> parts = new List<Part>();
                HashSet<string> taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, CapturedFile> packaged = new Dictionary<string, CapturedFile>(StringComparer.OrdinalIgnoreCase);
                foreach (CapturedFile f in d.Files)
                {
                    if (!f.Selected || f.Fixed || string.IsNullOrEmpty(f.Stored)) continue;
                    string name = PackagePath(f);
                    if (name == null || !taken.Add(name)) continue;
                    Part p = new Part();
                    p.Name = name;
                    p.Source = Path.Combine(d.FilesFolder, f.Stored);
                    parts.Add(p);
                    packaged[f.Token + "|" + f.Relative] = f;
                }

                MsixManifest m = new MsixManifest();
                m.Name = o.Name;
                m.Publisher = o.Publisher;
                m.PublisherDisplayName = o.PublisherDisplayName;
                m.DisplayName = o.DisplayName;
                m.Description = o.Description;
                m.Version = o.Version;
                m.Architecture = d.Is64Bit ? "x64" : "x86";
                m.StoreLogo = @"Assets\StoreLogo.png";
                List<CapturedFile> programs = Programs(d, packaged, m, result.Warnings);
                if (programs.Count == 0) throw new ArgumentException("An MSIX needs at least one program to start. Tick a shortcut to a program, or the program itself.");
                string problem = m.Problem();
                if (problem != null) throw new ArgumentException(problem);

                for (int i = 0; i < programs.Count; i++)
                {
                    string source = Path.Combine(d.FilesFolder, programs[i].Stored);
                    using (Bitmap icon = ProgramIcon(source, m.Applications[i].DisplayName))
                    {
                        if (i == 0) parts.Add(Png(icon, 50, "Assets/StoreLogo.png"));
                        parts.Add(Png(icon, 150, m.Applications[i].Logo150.Replace('\\', '/')));
                        parts.Add(Png(icon, 44, m.Applications[i].Logo44.Replace('\\', '/')));
                    }
                }

                List<CapturedRegistry> registry = new List<CapturedRegistry>();
                int leftKeys = 0;
                foreach (CapturedRegistry r in d.Registry)
                {
                    if (!r.Selected || r.Fixed) continue;
                    if (MsixRegistryHive.HivePath(r) != null) registry.Add(r);
                    else leftKeys++;
                }
                if (leftKeys > 0) result.Warnings.Add(leftKeys.ToString(CultureInfo.InvariantCulture) + " registry value(s) outside HKLM\\SOFTWARE are left out: a package cannot hold them.");
                if (registry.Count > 0)
                {
                    if (WriteHive == null) result.Warnings.Add("The registry values are left out: Registry.dat can only be written on Windows.");
                    else
                    {
                        Part hive = new Part();
                        hive.Name = MsixRegistryHive.FileName;
                        hive.Source = Path.Combine(work, MsixRegistryHive.FileName);
                        WriteHive(hive.Source, registry);
                        parts.Add(hive);
                    }
                }
                foreach (CapturedService s in d.Services)
                    if (s.Selected) result.Warnings.Add("The service " + s.Name + " is left out: services are not converted to MSIX.");

                Part manifest = new Part();
                manifest.Name = MsixManifest.FileName;
                manifest.Data = m.ToBytes();
                parts.Add(manifest);
                result.Files = parts.Count;
                result.Applications = m.Applications.Count;

                string tmp = Path.Combine(work, "package.msix");
                string makeappx = o.Compress ? FindMakeappx() : null;
                if (makeappx != null)
                {
                    result.UsedMakeappx = true;
                    Pack(makeappx, parts, Path.Combine(work, "stage"), tmp, log);
                }
                else
                {
                    using (FileStream fs = new FileStream(tmp, FileMode.Create, FileAccess.ReadWrite)) Write(parts, fs);
                }
                File.Copy(tmp, output, true);
                if (log != null) log("Built " + output);
                return result;
            }
            finally
            {
                try { Directory.Delete(work, true); }
                catch (Exception) { }
            }
        }

        // One Application for each Start menu shortcut to a program; without one, the desktop shortcuts or a program.
        static List<CapturedFile> Programs(CaptureData d, Dictionary<string, CapturedFile> packaged, MsixManifest m, List<string> warnings)
        {
            List<CapturedFile> programs = new List<CapturedFile>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (bool desktop in new bool[] { false, true })
            {
                foreach (CapturedShortcut s in d.Shortcuts)
                {
                    if (!s.Selected || desktop != (s.Token == "Desktop" || s.Token == "UserDesktop")) continue;
                    string token, rel;
                    CapturedFile f;
                    if (!CaptureTokens.Split(d.Roots, s.Target, out token, out rel) || !packaged.TryGetValue(token + "|" + rel, out f)
                        || !rel.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    {
                        warnings.Add("The shortcut " + s.Name + " is left out: it does not start a program of the package.");
                        continue;
                    }
                    if (!seen.Add(f.Token + "|" + f.Relative)) continue;
                    if (!string.IsNullOrEmpty(s.Arguments)) warnings.Add("The arguments of the shortcut " + s.Name + " are not carried over.");
                    Add(m, ids, s.Name, f);
                    programs.Add(f);
                }
                if (programs.Count > 0) return programs;
            }
            CapturedFile best = null;
            foreach (CapturedFile f in packaged.Values)
            {
                if (!f.Relative.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                if (f.Relative.IndexOf("unins", StringComparison.OrdinalIgnoreCase) >= 0 || f.Relative.IndexOf("update", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (best == null || f.Size > best.Size) best = f;
            }
            if (best != null)
            {
                warnings.Add("There is no shortcut, so the package starts " + best.Relative + ".");
                Add(m, ids, m.DisplayName, best);
                programs.Add(best);
            }
            return programs;
        }

        static void Add(MsixManifest m, HashSet<string> ids, string name, CapturedFile f)
        {
            StringBuilder id = new StringBuilder();
            foreach (char c in name ?? "")
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (id.Length > 0 && c >= '0' && c <= '9')) id.Append(c);
            string start = id.Length == 0 ? "App" : id.ToString(0, Math.Min(id.Length, 60));
            string unique = start;
            for (int i = 2; !ids.Add(unique); i++) unique = start + i.ToString(CultureInfo.InvariantCulture);
            MsixApplication a = new MsixApplication();
            a.Id = unique;
            a.DisplayName = string.IsNullOrWhiteSpace(name) ? unique : name;
            a.Executable = PackagePath(f).Replace('/', '\\');
            a.Logo150 = @"Assets\" + unique + ".150.png";
            a.Logo44 = @"Assets\" + unique + ".44.png";
            m.Applications.Add(a);
        }

        // The icon of the program, or a plain tile with the first letter when it has none that can be read.
        static Bitmap ProgramIcon(string exe, string name)
        {
            try
            {
                using (Icon i = Icon.ExtractAssociatedIcon(exe))
                    if (i != null) return i.ToBitmap();
            }
            catch (Exception) { }
            Bitmap b = new Bitmap(150, 150, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
            using (Font f = new Font(FontFamily.GenericSansSerif, 72, FontStyle.Bold, GraphicsUnit.Pixel))
            using (StringFormat center = new StringFormat())
            {
                g.Clear(Color.FromArgb(70, 84, 120));
                center.Alignment = center.LineAlignment = StringAlignment.Center;
                string letter = string.IsNullOrEmpty(name) ? "A" : name.Substring(0, 1).ToUpperInvariant();
                g.DrawString(letter, f, Brushes.White, new RectangleF(0, 0, 150, 150), center);
            }
            return b;
        }

        static Part Png(Bitmap icon, int size, string name)
        {
            using (Bitmap b = new Bitmap(size, size, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(icon, new Rectangle(0, 0, size, size));
                }
                using (MemoryStream m = new MemoryStream())
                {
                    b.Save(m, ImageFormat.Png);
                    Part p = new Part();
                    p.Name = name;
                    p.Data = m.ToArray();
                    return p;
                }
            }
        }

        // The package written by PackVice: the files, the manifest, the block map and the content types.
        static void Write(List<Part> parts, Stream output)
        {
            ZipStoreWriter zip = new ZipStoreWriter(output);
            List<BlockMapFile> map = new List<BlockMapFile>();
            List<string> stored = new List<string>();
            foreach (Part p in parts)
            {
                BlockMapFile f = new BlockMapFile();
                f.Name = p.Name.Replace('/', '\\');
                string name = ZipStoreWriter.EncodeName(p.Name);
                using (Stream s = p.Open())
                    f.LfhSize = zip.Add(name, s, MsixBlockMap.BlockSize, delegate (byte[] buffer, int count)
                    {
                        f.Size += count;
                        f.Hashes.Add(MsixBlockMap.Hash(buffer, count));
                    });
                map.Add(f);
                stored.Add(name);
            }
            using (MemoryStream m = new MemoryStream(MsixBlockMap.Write(map), false))
                zip.Add(MsixBlockMap.FileName, m, MsixBlockMap.BlockSize, null);
            using (MemoryStream m = new MemoryStream(ContentTypes(stored), false))
                zip.Add("[Content_Types].xml", m, MsixBlockMap.BlockSize, null);
            zip.Finish();
        }

        static string ContentType(string extension)
        {
            switch (extension)
            {
                case "exe":
                case "dll": return "application/x-msdownload";
                case "png": return "image/png";
                case "jpg":
                case "jpeg": return "image/jpeg";
                case "ico": return "image/vnd.microsoft.icon";
                case "xml": return "application/vnd.ms-appx.manifest+xml";
                case "txt": return "text/plain";
                case "htm":
                case "html": return "text/html";
                default: return "application/octet-stream";
            }
        }

        public static byte[] ContentTypes(IList<string> storedNames)
        {
            const string ns = "http://schemas.openxmlformats.org/package/2006/content-types";
            SortedDictionary<string, string> extensions = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            List<KeyValuePair<string, string>> overrides = new List<KeyValuePair<string, string>>();
            foreach (string name in storedNames)
            {
                int slash = name.LastIndexOf('/'), dot = name.LastIndexOf('.');
                if (name == MsixManifest.FileName) overrides.Add(new KeyValuePair<string, string>("/" + name, "application/vnd.ms-appx.manifest+xml"));
                else if (dot <= slash || dot == name.Length - 1) overrides.Add(new KeyValuePair<string, string>("/" + name, "application/octet-stream"));
                else
                {
                    string ext = name.Substring(dot + 1).ToLowerInvariant();
                    extensions[ext] = ContentType(ext);
                }
            }
            overrides.Add(new KeyValuePair<string, string>("/" + MsixBlockMap.FileName, "application/vnd.ms-appx.blockmap+xml"));
            MemoryStream m = new MemoryStream();
            XmlWriterSettings s = new XmlWriterSettings();
            s.Encoding = new UTF8Encoding(false);
            using (XmlWriter x = XmlWriter.Create(m, s))
            {
                x.WriteStartElement("Types", ns);
                foreach (KeyValuePair<string, string> e in extensions)
                {
                    x.WriteStartElement("Default", ns);
                    x.WriteAttributeString("Extension", e.Key);
                    x.WriteAttributeString("ContentType", e.Value);
                    x.WriteEndElement();
                }
                foreach (KeyValuePair<string, string> o in overrides)
                {
                    x.WriteStartElement("Override", ns);
                    x.WriteAttributeString("PartName", o.Key);
                    x.WriteAttributeString("ContentType", o.Value);
                    x.WriteEndElement();
                }
                x.WriteEndElement();
            }
            return m.ToArray();
        }

        // makeappx makes its own block map and content types, and compresses.
        static void Pack(string makeappx, List<Part> parts, string stage, string output, Action<string> log)
        {
            foreach (Part p in parts)
            {
                string to = Path.Combine(stage, p.Name.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(to));
                using (Stream from = p.Open())
                using (FileStream file = File.Create(to)) from.CopyTo(file);
            }
            ProcessStartInfo psi = new ProcessStartInfo(makeappx, "pack /o /d \"" + stage + "\" /p \"" + output + "\"");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            using (Process process = Process.Start(psi))
            {
                string text = process.StandardOutput.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode != 0 || !File.Exists(output))
                    throw new InvalidOperationException("makeappx failed (exit code " + process.ExitCode.ToString(CultureInfo.InvariantCulture) + "):\r\n" + text.Trim());
            }
            if (log != null) log("Packed with makeappx.");
        }
    }
}
