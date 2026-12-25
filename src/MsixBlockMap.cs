namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Xml;

    public sealed class BlockMapFile
    {
        // The path in the package with \ between the folders, not encoded.
        public string Name;
        public long Size;
        public int LfhSize;
        // SHA-256 of each 64 KB block, in base64. None for an empty file.
        public List<string> Hashes = new List<string>();
    }

    // AppxBlockMap.xml: what Windows checks every part of a package against.
    public static class MsixBlockMap
    {
        public const int BlockSize = 65536;
        public const string FileName = "AppxBlockMap.xml";
        const string Namespace = "http://schemas.microsoft.com/appx/2010/blockmap";

        public static string Hash(byte[] data, int count)
        {
            using (SHA256 sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(data, 0, count));
        }

        public static byte[] Write(IList<BlockMapFile> files)
        {
            MemoryStream m = new MemoryStream();
            XmlWriterSettings s = new XmlWriterSettings();
            s.Encoding = new UTF8Encoding(false);
            using (XmlWriter x = XmlWriter.Create(m, s))
            {
                x.WriteStartDocument(false);
                x.WriteStartElement("BlockMap", Namespace);
                x.WriteAttributeString("HashMethod", "http://www.w3.org/2001/04/xmlenc#sha256");
                foreach (BlockMapFile f in files)
                {
                    x.WriteStartElement("File", Namespace);
                    x.WriteAttributeString("Name", f.Name);
                    x.WriteAttributeString("Size", f.Size.ToString(CultureInfo.InvariantCulture));
                    x.WriteAttributeString("LfhSize", f.LfhSize.ToString(CultureInfo.InvariantCulture));
                    foreach (string h in f.Hashes)
                    {
                        // A stored block has no Size attribute: that is for compressed blocks.
                        x.WriteStartElement("Block", Namespace);
                        x.WriteAttributeString("Hash", h);
                        x.WriteEndElement();
                    }
                    x.WriteEndElement();
                }
                x.WriteEndElement();
                x.WriteEndDocument();
            }
            return m.ToArray();
        }
    }
}
