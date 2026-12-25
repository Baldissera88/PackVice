namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Xml;

    public sealed class MsixApplication
    {
        public string Id;
        // The program in the package, with \ between the folders.
        public string Executable;
        public string DisplayName;
        public string Logo150, Logo44;
    }

    // AppxManifest.xml of a desktop app that runs with full trust.
    public sealed class MsixManifest
    {
        public const string FileName = "AppxManifest.xml";
        const string Foundation = "http://schemas.microsoft.com/appx/manifest/foundation/windows10";
        const string Uap = "http://schemas.microsoft.com/appx/manifest/uap/windows10";
        const string Rescap = "http://schemas.microsoft.com/appx/manifest/foundation/windows10/restrictedcapabilities";

        public string Name, Publisher, Version, DisplayName, PublisherDisplayName, Description, StoreLogo;
        public string Architecture = "x64";
        public List<MsixApplication> Applications = new List<MsixApplication>();

        // The form that the manifest schema asks of a publisher, such as "CN=Example Software, O=Example, C=DK".
        const string Part = @"(CN|L|O|OU|E|C|S|STREET|T|G|I|SN|DC|SERIALNUMBER|Description|PostalCode|POBox|Phone|X21Address|dnQualifier|(OID\.(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*))+))=(([^,+=""<>#;])+|""[^""]*(""""[^""]*)*"")";
        static readonly Regex PublisherForm = new Regex("^" + Part + "(, " + Part + ")*$");

        public static string PublisherProblem(string publisher)
        {
            if (string.IsNullOrEmpty(publisher)) return "Enter the publisher, the subject of your certificate, such as CN=Example Software.";
            return PublisherForm.IsMatch(publisher) ? null : "The publisher must be written like the subject of a certificate, such as CN=Example Software, O=Example, C=DK.";
        }

        // A package name from a product name: letters, numbers, dots and hyphens, 3 to 50 characters.
        public static string CleanName(string name)
        {
            string s = Regex.Replace(name ?? "", @"[^A-Za-z0-9.\-]", "");
            s = Regex.Replace(s, @"\.{2,}", ".").Trim('.');
            if (s.Length > 50) s = s.Substring(0, 50).TrimEnd('.');
            return s.Length >= 3 ? s : (s + "App").TrimStart('.') + (s.Length == 0 ? "Package" : "");
        }

        // "1.2" and "1.2.3" as "1.2.0.0" and "1.2.3.0", or null when it is not a version.
        public static string CleanVersion(string version)
        {
            string[] p = (version ?? "").Trim().Split('.');
            if (p.Length < 1 || p.Length > 4) return null;
            string[] r = { "0", "0", "0", "0" };
            for (int i = 0; i < p.Length; i++)
            {
                int n;
                if (!int.TryParse(p[i], NumberStyles.None, CultureInfo.InvariantCulture, out n) || n > 65535) return null;
                r[i] = n.ToString(CultureInfo.InvariantCulture);
            }
            return string.Join(".", r);
        }

        public string Problem()
        {
            if (Name == null || !Regex.IsMatch(Name, @"^[A-Za-z0-9.\-]{3,50}$") || Name.StartsWith(".", StringComparison.Ordinal) || Name.EndsWith(".", StringComparison.Ordinal))
                return "The package name must be 3 to 50 letters, numbers, dots or hyphens.";
            string p = PublisherProblem(Publisher);
            if (p != null) return p;
            if (Version == null || CleanVersion(Version) != Version) return "The version must look like 1.2.3.0, each part 65535 or less.";
            if (string.IsNullOrWhiteSpace(DisplayName)) return "Enter a display name.";
            if (string.IsNullOrWhiteSpace(PublisherDisplayName)) return "Enter the publisher name that people see.";
            if (Applications.Count == 0) return "An MSIX needs at least one program to start.";
            return null;
        }

        public byte[] ToBytes()
        {
            string problem = Problem();
            if (problem != null) throw new ArgumentException(problem);
            MemoryStream m = new MemoryStream();
            XmlWriterSettings s = new XmlWriterSettings();
            s.Encoding = new UTF8Encoding(false);
            s.Indent = true;
            using (XmlWriter x = XmlWriter.Create(m, s))
            {
                x.WriteStartElement("Package", Foundation);
                x.WriteAttributeString("xmlns", "uap", null, Uap);
                x.WriteAttributeString("xmlns", "rescap", null, Rescap);
                x.WriteAttributeString("IgnorableNamespaces", "uap rescap");

                x.WriteStartElement("Identity", Foundation);
                x.WriteAttributeString("Name", Name);
                x.WriteAttributeString("Publisher", Publisher);
                x.WriteAttributeString("Version", Version);
                x.WriteAttributeString("ProcessorArchitecture", Architecture);
                x.WriteEndElement();

                x.WriteStartElement("Properties", Foundation);
                x.WriteElementString("DisplayName", Foundation, DisplayName);
                x.WriteElementString("PublisherDisplayName", Foundation, PublisherDisplayName);
                x.WriteElementString("Logo", Foundation, StoreLogo);
                x.WriteEndElement();

                x.WriteStartElement("Dependencies", Foundation);
                x.WriteStartElement("TargetDeviceFamily", Foundation);
                x.WriteAttributeString("Name", "Windows.Desktop");
                x.WriteAttributeString("MinVersion", "10.0.17763.0");
                x.WriteAttributeString("MaxVersionTested", "10.0.26100.0");
                x.WriteEndElement();
                x.WriteEndElement();

                x.WriteStartElement("Resources", Foundation);
                x.WriteStartElement("Resource", Foundation);
                x.WriteAttributeString("Language", "en-us");
                x.WriteEndElement();
                x.WriteEndElement();

                x.WriteStartElement("Applications", Foundation);
                foreach (MsixApplication a in Applications)
                {
                    x.WriteStartElement("Application", Foundation);
                    x.WriteAttributeString("Id", a.Id);
                    x.WriteAttributeString("Executable", a.Executable);
                    x.WriteAttributeString("EntryPoint", "Windows.FullTrustApplication");
                    x.WriteStartElement("VisualElements", Uap);
                    x.WriteAttributeString("DisplayName", a.DisplayName);
                    x.WriteAttributeString("Description", string.IsNullOrWhiteSpace(Description) ? a.DisplayName : Description);
                    x.WriteAttributeString("BackgroundColor", "transparent");
                    x.WriteAttributeString("Square150x150Logo", a.Logo150);
                    x.WriteAttributeString("Square44x44Logo", a.Logo44);
                    x.WriteEndElement();
                    x.WriteEndElement();
                }
                x.WriteEndElement();

                x.WriteStartElement("Capabilities", Foundation);
                x.WriteStartElement("Capability", Rescap);
                x.WriteAttributeString("Name", "runFullTrust");
                x.WriteEndElement();
                x.WriteEndElement();
                x.WriteEndElement();
            }
            return m.ToArray();
        }
    }
}
