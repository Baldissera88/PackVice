namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.IO.Compression;
    using System.Security.Cryptography.Pkcs;
    using System.Text;
    using System.Xml;

    public sealed class MsixInfo
    {
        public string Name, Publisher, Version, Architecture, DisplayName, PublisherDisplayName, Description, MinVersion;
        public List<string> Capabilities = new List<string>();
        // "Id: executable"
        public List<string> Applications = new List<string>();
        public bool Signed;
        // The subject of the signing certificate, or null when it cannot be read.
        public string Signer;
        public int Files;
        public long ContentSize;
    }

    // What is in an .msix or .appx package.
    public static class MsixReader
    {
        const string SignatureName = "AppxSignature.p7x";
        const long MaxPart = 16L * 1024 * 1024;

        public static bool IsPackage(string path)
        {
            string ext = Path.GetExtension(path ?? "").ToLowerInvariant();
            return ext == ".msix" || ext == ".appx";
        }

        public static MsixInfo Read(string path)
        {
            using (ZipArchive za = ZipFile.OpenRead(path))
            {
                ZipArchiveEntry manifest = za.GetEntry(MsixManifest.FileName);
                if (manifest == null) throw new InvalidDataException("This is not an MSIX or APPX package: it has no AppxManifest.xml.");
                MsixInfo info = new MsixInfo();
                XmlDocument doc = new XmlDocument();
                doc.XmlResolver = null;
                XmlReaderSettings settings = new XmlReaderSettings();
                settings.DtdProcessing = DtdProcessing.Prohibit;
                settings.XmlResolver = null;
                using (MemoryStream m = new MemoryStream(Bytes(manifest), false))
                using (XmlReader r = XmlReader.Create(m, settings)) doc.Load(r);

                XmlElement identity = First(doc, "Identity");
                if (identity != null)
                {
                    info.Name = identity.GetAttribute("Name");
                    info.Publisher = identity.GetAttribute("Publisher");
                    info.Version = identity.GetAttribute("Version");
                    info.Architecture = identity.GetAttribute("ProcessorArchitecture");
                }
                XmlElement properties = First(doc, "Properties");
                if (properties != null)
                {
                    foreach (XmlNode n in properties.ChildNodes)
                    {
                        if (n.LocalName == "DisplayName") info.DisplayName = n.InnerText;
                        else if (n.LocalName == "PublisherDisplayName") info.PublisherDisplayName = n.InnerText;
                        else if (n.LocalName == "Description") info.Description = n.InnerText;
                    }
                }
                XmlElement family = First(doc, "TargetDeviceFamily");
                if (family != null) info.MinVersion = family.GetAttribute("MinVersion");
                foreach (XmlElement a in All(doc, "Application"))
                    info.Applications.Add(a.GetAttribute("Id") + ": " + a.GetAttribute("Executable"));
                foreach (XmlElement c in All(doc, "Capabilities"))
                    foreach (XmlNode n in c.ChildNodes)
                    {
                        XmlElement e = n as XmlElement;
                        if (e != null) info.Capabilities.Add(e.GetAttribute("Name"));
                    }

                foreach (ZipArchiveEntry e in za.Entries)
                {
                    info.Files++;
                    info.ContentSize += e.Length;
                }
                ZipArchiveEntry signature = za.GetEntry(SignatureName);
                if (signature != null)
                {
                    info.Signed = true;
                    info.Signer = SignerOf(Bytes(signature));
                }
                return info;
            }
        }

        static byte[] Bytes(ZipArchiveEntry e)
        {
            if (e.Length > MaxPart) throw new InvalidDataException("A part of the package is too large: " + e.FullName);
            using (Stream s = SafeIo.Limit(e.Open(), MaxPart))
            using (MemoryStream m = new MemoryStream())
            {
                s.CopyTo(m);
                return m.ToArray();
            }
        }

        // AppxSignature.p7x is "PKCX" and then a PKCS #7 signature.
        static string SignerOf(byte[] p7x)
        {
            try
            {
                if (p7x.Length < 5) return null;
                byte[] body = new byte[p7x.Length - 4];
                Array.Copy(p7x, 4, body, 0, body.Length);
                SignedCms cms = new SignedCms();
                cms.Decode(body);
                return cms.SignerInfos.Count > 0 && cms.SignerInfos[0].Certificate != null ? cms.SignerInfos[0].Certificate.Subject : null;
            }
            catch (Exception) { return null; }
        }

        static XmlElement First(XmlDocument doc, string name)
        {
            List<XmlElement> l = All(doc, name);
            return l.Count > 0 ? l[0] : null;
        }

        static List<XmlElement> All(XmlDocument doc, string name)
        {
            List<XmlElement> l = new List<XmlElement>();
            foreach (XmlNode n in doc.GetElementsByTagName("*"))
                if (n.LocalName == name) l.Add((XmlElement)n);
            return l;
        }

        // The lines of the Analyze report.
        public static void Describe(string path, StringBuilder sb)
        {
            MsixInfo i;
            try { i = Read(path); }
            catch (Exception ex)
            {
                sb.AppendLine("Could not read the package: " + ex.Message);
                return;
            }
            sb.AppendLine();
            sb.AppendLine("Display name:    " + i.DisplayName);
            sb.AppendLine("Publisher name:  " + i.PublisherDisplayName);
            sb.AppendLine("Package name:    " + i.Name);
            sb.AppendLine("Version:         " + i.Version);
            sb.AppendLine("Publisher:       " + i.Publisher);
            sb.AppendLine("Architecture:    " + (string.IsNullOrEmpty(i.Architecture) ? "neutral" : i.Architecture));
            sb.AppendLine("Minimum Windows: " + i.MinVersion);
            sb.AppendLine("Content:         " + i.Files.ToString(CultureInfo.InvariantCulture) + " files, " + Analyzer.FormatSize(i.ContentSize));
            sb.AppendLine();
            sb.AppendLine("Capabilities:    " + (i.Capabilities.Count == 0 ? "none" : string.Join(", ", i.Capabilities.ToArray())));
            sb.AppendLine();
            sb.AppendLine("Apps:");
            if (i.Applications.Count == 0) sb.AppendLine("  none");
            foreach (string a in i.Applications) sb.AppendLine("  " + a);
            sb.AppendLine();
            if (!i.Signed) sb.AppendLine("Signature:       Not signed. Windows installs only signed packages. Sign it on the Sign page.");
            else
            {
                sb.AppendLine("Signature:       Signed by " + (i.Signer ?? "a certificate that could not be read"));
                sb.AppendLine("                 Check that it is valid on the Sign page.");
                if (i.Signer != null && !Signer.SameSubject(i.Signer, i.Publisher))
                    sb.AppendLine("                 The signer differs from the publisher in the manifest, so Windows will not install it.");
            }
            sb.AppendLine();
            sb.AppendLine("Silent install (for all users):");
            sb.AppendLine("  Add-AppxProvisionedPackage -Online -PackagePath \"" + Path.GetFileName(path) + "\" -SkipLicense");
            sb.AppendLine("For one user:");
            sb.AppendLine("  Add-AppxPackage -Path \"" + Path.GetFileName(path) + "\"");
        }
    }
}
