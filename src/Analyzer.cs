using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace PackVice
{
    public class PeInfo
    {
        public bool IsPe;
        public string Machine;
        public bool Is64Bit;
        public bool IsDotNet;
        public bool IsDll;
        public string Subsystem;
        public bool HasSignature;
        public long OverlayOffset;
        public long OverlaySize;
        public List<string> Sections = new List<string>();
    }

    public class InstallerGuess
    {
        public string Type = "Unknown";
        public string Confidence = "low";
        public string SilentInstall;
        public string SilentUninstall;
        public string Extract;
        public List<string> Notes = new List<string>();
    }

    public static class Analyzer
    {
        public static PeInfo ReadPe(string path)
        {
            PeInfo info = new PeInfo();
            using (FileStream fs = File.OpenRead(path))
            using (BinaryReader br = new BinaryReader(fs))
            {
                if (fs.Length < 0x40 || br.ReadUInt16() != 0x5A4D) return info;
                fs.Position = 0x3C;
                int peOff = br.ReadInt32();
                if (peOff <= 0 || peOff > fs.Length - 24) return info;
                fs.Position = peOff;
                if (br.ReadUInt32() != 0x00004550) return info;
                info.IsPe = true;
                ushort machine = br.ReadUInt16();
                ushort sections = br.ReadUInt16();
                fs.Position += 12;
                ushort optSize = br.ReadUInt16();
                ushort characteristics = br.ReadUInt16();
                info.IsDll = (characteristics & 0x2000) != 0;
                switch (machine)
                {
                    case 0x14c: info.Machine = "x86"; break;
                    case 0x8664: info.Machine = "x64"; info.Is64Bit = true; break;
                    case 0xAA64: info.Machine = "ARM64"; info.Is64Bit = true; break;
                    case 0x1c4: info.Machine = "ARM"; break;
                    default: info.Machine = "0x" + machine.ToString("X"); break;
                }
                long optStart = fs.Position;
                ushort magic = br.ReadUInt16();
                bool pe32plus = magic == 0x20b;
                fs.Position = optStart + 68;
                ushort subsystem = br.ReadUInt16();
                info.Subsystem = subsystem == 2 ? "Windows GUI" : subsystem == 3 ? "Console" : "Other (" + subsystem + ")";
                long dirStart = optStart + (pe32plus ? 112 : 96);
                long certOffset = 0, certSize = 0;
                if (optSize >= (pe32plus ? 112 : 96) + 8 * 15)
                {
                    fs.Position = dirStart + 4 * 8;
                    certOffset = br.ReadUInt32();
                    certSize = br.ReadUInt32();
                    fs.Position = dirStart + 14 * 8;
                    uint clrRva = br.ReadUInt32();
                    info.IsDotNet = clrRva != 0;
                }
                info.HasSignature = certOffset != 0 && certSize != 0;

                fs.Position = optStart + optSize;
                long end = 0;
                for (int i = 0; i < sections; i++)
                {
                    byte[] name = br.ReadBytes(8);
                    info.Sections.Add(Encoding.ASCII.GetString(name).TrimEnd('\0'));
                    fs.Position += 8;
                    uint rawSize = br.ReadUInt32();
                    uint rawPtr = br.ReadUInt32();
                    fs.Position += 16;
                    if (rawPtr + rawSize > end) end = rawPtr + rawSize;
                }
                long fileEnd = fs.Length;
                if (info.HasSignature && certOffset + certSize >= fileEnd - 8 && certOffset >= end) fileEnd = certOffset;
                if (end < fileEnd)
                {
                    info.OverlayOffset = end;
                    info.OverlaySize = fileEnd - end;
                }
            }
            return info;
        }

        static byte[] ReadRange(string path, long offset, int count)
        {
            using (FileStream fs = File.OpenRead(path))
            {
                if (offset >= fs.Length) return new byte[0];
                fs.Position = offset;
                int n = (int)Math.Min(count, fs.Length - offset);
                byte[] buf = new byte[n];
                int read = 0;
                while (read < n)
                {
                    int r = fs.Read(buf, read, n - read);
                    if (r <= 0) break;
                    read += r;
                }
                return buf;
            }
        }

        static int IndexOf(byte[] hay, byte[] needle)
        {
            if (needle.Length == 0 || hay.Length < needle.Length) return -1;
            byte first = needle[0];
            int last = hay.Length - needle.Length;
            for (int i = 0; i <= last; i++)
            {
                if (hay[i] != first) continue;
                int j = 1;
                while (j < needle.Length && hay[i + j] == needle[j]) j++;
                if (j == needle.Length) return i;
            }
            return -1;
        }

        static bool Has(byte[] data, string text)
        {
            return IndexOf(data, Encoding.ASCII.GetBytes(text)) >= 0 || IndexOf(data, Encoding.Unicode.GetBytes(text)) >= 0;
        }

        static bool HasBytes(byte[] data, params byte[] sig) { return IndexOf(data, sig) >= 0; }

        public static InstallerGuess GuessInstaller(string path, PeInfo pe)
        {
            InstallerGuess g = new InstallerGuess();
            string exe = Path.GetFileName(path);
            byte[] head = ReadRange(path, 0, 16 * 1024 * 1024);
            byte[] overlay = pe.OverlaySize > 0 ? ReadRange(path, pe.OverlayOffset, 4 * 1024 * 1024) : new byte[0];

            if (pe.Sections.Contains(".wixburn"))
            {
                g.Type = "WiX Burn bundle";
                g.Confidence = "high";
                g.SilentInstall = exe + " /quiet /norestart";
                g.SilentUninstall = exe + " /uninstall /quiet /norestart";
                g.Extract = exe + " /layout \"C:\\Temp\\Layout\"  (downloads and saves all packages)";
                g.Notes.Add("A bundle often holds several MSI and EXE packages. Each one can also be deployed on its own after /layout.");
            }
            else if (Has(overlay, "Inno Setup Setup Data") || Has(head, "Inno Setup Setup Data") || Has(head, "JR.Inno.Setup"))
            {
                g.Type = "Inno Setup";
                g.Confidence = "high";
                g.SilentInstall = exe + " /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-";
                g.SilentUninstall = "\"C:\\Program Files\\<App>\\unins000.exe\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART";
                g.Extract = "innounp -x " + exe + "  (third-party tool)";
                g.Notes.Add("Add /DIR=\"C:\\Path\" to choose the folder, and /LOG=\"C:\\Windows\\Temp\\setup.log\" for a log.");
                g.Notes.Add("Add /MERGETASKS=\"!desktopicon\" to skip optional tasks such as a desktop icon, if the setup offers them.");
            }
            else if (Has(head, "Nullsoft.NSIS") || Has(overlay, "NullsoftInst") || Has(head, "NullsoftInst"))
            {
                g.Type = "NSIS (Nullsoft)";
                g.Confidence = "high";
                g.SilentInstall = exe + " /S";
                g.SilentUninstall = "\"C:\\Program Files\\<App>\\uninstall.exe\" /S";
                g.Extract = "7z x " + exe + "  (7-Zip can open most NSIS installers)";
                g.Notes.Add("/S is case sensitive. /D=C:\\Path must come last and without quotes.");
                if (Has(head, "electron") || Has(overlay, "app-64.7z") || Has(overlay, "app-32.7z"))
                    g.Notes.Add("Looks like an Electron app (electron-builder). Many of these install per user unless you add /allusers.");
            }
            else if (Has(head, "InstallShield"))
            {
                g.Type = "InstallShield";
                g.Confidence = "medium";
                g.SilentInstall = exe + " /s /v\"/qn /norestart\"   (Basic MSI)\r\n" + exe + " /s /f1\"C:\\Temp\\setup.iss\"   (InstallScript, record setup.iss with /r first)";
                g.SilentUninstall = "msiexec /x {ProductCode} /qn   (Basic MSI)";
                g.Extract = exe + " /a   or   " + exe + " /x \"C:\\Temp\\Extract\"   or   " + exe + " /b\"C:\\Temp\\Extract\" /v\"/qb\"  (keeps the cached MSI)";
                g.Notes.Add("If the package contains an MSI, extract it and deploy the MSI directly with an MST.");
            }
            else if (Has(head, "Advanced Installer"))
            {
                g.Type = "Advanced Installer";
                g.Confidence = "high";
                g.SilentInstall = exe + " /exenoui /qn /norestart";
                g.SilentUninstall = exe + " /x /exenoui /qn";
                g.Extract = exe + " /extract \"C:\\Temp\\Extract\"";
                g.Notes.Add("Most Advanced Installer EXEs wrap an MSI. Extracting it gives you the MSI for direct deployment.");
            }
            else if (Has(head, "SquirrelSetup") || Has(head, "Squirrel.Windows") || Has(overlay, "Update.exe"))
            {
                g.Type = "Squirrel (per-user installer)";
                g.Confidence = "medium";
                g.SilentInstall = exe + " --silent";
                g.SilentUninstall = "\"%LocalAppData%\\<App>\\Update.exe\" --uninstall -s";
                g.Notes.Add("Squirrel installs into the user profile. Look for a vendor machine-wide MSI for Intune and ConfigMgr.");
            }
            else if (Has(head, "Setup Factory"))
            {
                g.Type = "Setup Factory";
                g.Confidence = "medium";
                g.SilentInstall = exe + " /S";
                g.SilentUninstall = "\"C:\\Program Files\\<App>\\uninstall.exe\" /S";
            }
            else if (Has(head, "InstallAware"))
            {
                g.Type = "InstallAware";
                g.Confidence = "medium";
                g.SilentInstall = exe + " /s";
                g.SilentUninstall = exe + " /s MODIFY=FALSE REMOVE=TRUE UNINSTALL=YES";
            }
            else if (Has(head, "WiseMain") || Has(head, "Wise Installation"))
            {
                g.Type = "Wise Installer";
                g.Confidence = "medium";
                g.SilentInstall = exe + " /s";
                g.SilentUninstall = "\"C:\\Windows\\Unwise.exe\" /s \"<path to install.log>\"";
            }
            else if (HasBytes(overlay, 0x37, 0x7A, 0xBC, 0xAF, 0x27, 0x1C))
            {
                g.Type = "7-Zip self-extracting archive";
                g.Confidence = "high";
                g.SilentInstall = exe + " -y   (extracts, and runs the setup inside if the archive is set up to)";
                g.Extract = "7z x " + exe;
                g.Notes.Add("Extract it and look at what is inside. Often it is an MSI or another setup.");
            }
            else if (HasBytes(overlay, 0x52, 0x61, 0x72, 0x21, 0x1A, 0x07))
            {
                g.Type = "WinRAR self-extracting archive";
                g.Confidence = "high";
                g.SilentInstall = exe + " /S";
                g.Extract = "7z x " + exe;
            }
            else if (overlay.Length >= 4 && overlay[0] == 0x50 && overlay[1] == 0x4B && overlay[2] == 0x03 && overlay[3] == 0x04)
            {
                g.Type = "ZIP self-extracting archive";
                g.Confidence = "medium";
                g.Extract = "7z x " + exe + "   (or rename to .zip)";
            }

            int msiAt = IndexOf(overlay, new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 });
            if (msiAt >= 0)
                g.Notes.Add("An MSI-type file (compound file) is embedded at offset 0x" + (pe.OverlayOffset + msiAt).ToString("X") + ". Extract the EXE to get it.");

            if (g.Type == "Unknown")
            {
                if (pe.IsDotNet) g.Notes.Add("This is a .NET program. If it is a setup, try " + exe + " /? to list its switches.");
                g.SilentInstall = "Try in a test VM: " + exe + " /?   then  /S,  /silent,  /quiet,  /qn,  -s";
                g.Notes.Add("No known installer engine was found. Check the vendor documentation for silent switches.");
            }
            return g;
        }

        public static string Describe(string path)
        {
            StringBuilder sb = new StringBuilder();
            string ext = Path.GetExtension(path).ToLowerInvariant();
            FileInfo fi = new FileInfo(path);
            sb.AppendLine(fi.Name);
            sb.AppendLine(new string('-', Math.Min(60, Math.Max(10, fi.Name.Length))));
            sb.AppendLine("Size:            " + FormatSize(fi.Length));
            sb.AppendLine("Modified:        " + fi.LastWriteTime.ToString("yyyy-MM-dd HH:mm"));
            sb.AppendLine("SHA256:          " + Sha256(path));

            if (MsixReader.IsPackage(path))
            {
                MsixReader.Describe(path, sb);
                return sb.ToString();
            }

            if (ext == ".msi" || ext == ".msp" || ext == ".mst")
            {
                if (ext == ".msi") DescribeMsi(path, sb);
                return sb.ToString();
            }

            PeInfo pe = ReadPe(path);
            if (!pe.IsPe)
            {
                sb.AppendLine("This is not a Windows program (no PE header).");
                return sb.ToString();
            }

            try
            {
                FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                sb.AppendLine();
                if (!string.IsNullOrWhiteSpace(v.ProductName)) sb.AppendLine("Product name:    " + v.ProductName.Trim());
                if (!string.IsNullOrWhiteSpace(v.CompanyName)) sb.AppendLine("Company:         " + v.CompanyName.Trim());
                if (!string.IsNullOrWhiteSpace(v.FileDescription)) sb.AppendLine("Description:     " + v.FileDescription.Trim());
                if (!string.IsNullOrWhiteSpace(v.ProductVersion)) sb.AppendLine("Product version: " + v.ProductVersion.Trim());
                if (!string.IsNullOrWhiteSpace(v.FileVersion)) sb.AppendLine("File version:    " + v.FileVersion.Trim());
                if (!string.IsNullOrWhiteSpace(v.OriginalFilename)) sb.AppendLine("Original name:   " + v.OriginalFilename.Trim());
            }
            catch { }

            sb.AppendLine();
            sb.AppendLine("Architecture:    " + pe.Machine + (pe.IsDll ? " DLL" : "") + (pe.IsDotNet ? " (.NET)" : ""));
            sb.AppendLine("Subsystem:       " + pe.Subsystem);
            sb.AppendLine("Signed:          " + (pe.HasSignature ? "Yes (check validity on the Sign page)" : "No"));
            sb.AppendLine("Overlay data:    " + (pe.OverlaySize > 0 ? FormatSize(pe.OverlaySize) + " after the program" : "None"));

            if (pe.IsDll) return sb.ToString();

            InstallerGuess g = GuessInstaller(path, pe);
            sb.AppendLine();
            sb.AppendLine("Installer type:  " + g.Type + (g.Type == "Unknown" ? "" : "  (" + g.Confidence + " confidence)"));
            if (g.SilentInstall != null) { sb.AppendLine(); sb.AppendLine("Silent install:"); sb.AppendLine("  " + g.SilentInstall.Replace("\r\n", "\r\n  ")); }
            if (g.SilentUninstall != null) { sb.AppendLine(); sb.AppendLine("Silent uninstall:"); sb.AppendLine("  " + g.SilentUninstall); }
            if (g.Extract != null) { sb.AppendLine(); sb.AppendLine("Extract:"); sb.AppendLine("  " + g.Extract); }
            if (g.Notes.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Notes:");
                foreach (string n in g.Notes) sb.AppendLine("  - " + n);
            }
            sb.AppendLine();
            sb.AppendLine("Detection for Intune: after a test install, check the vendor uninstall key under");
            sb.AppendLine("  HKLM\\SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall");
            sb.AppendLine("  HKLM\\SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall");
            sb.AppendLine("and use DisplayVersion, or the version of the main program file.");
            return sb.ToString();
        }

        public static void DescribeMsi(string path, StringBuilder sb)
        {
            try
            {
                using (MsiDatabase db = MsiDatabase.Open(path, MsiNative.MSIDBOPEN_READONLY))
                {
                    Dictionary<string, string> props = db.GetProperties();
                    SummaryInfo s = db.GetSummary();
                    Func<string, string> P = delegate (string k) { string v; return props.TryGetValue(k, out v) ? v : ""; };
                    sb.AppendLine();
                    sb.AppendLine("Product name:    " + P("ProductName"));
                    sb.AppendLine("Manufacturer:    " + P("Manufacturer"));
                    sb.AppendLine("Version:         " + P("ProductVersion"));
                    sb.AppendLine("Product code:    " + P("ProductCode"));
                    sb.AppendLine("Upgrade code:    " + P("UpgradeCode"));
                    sb.AppendLine("Package code:    " + s.RevisionNumber);
                    sb.AppendLine("Platform:        " + s.Template);
                    string scope = P("ALLUSERS") == "1" ? "Per machine" : P("ALLUSERS") == "2" ? (P("MSIINSTALLPERUSER") == "1" ? "Dual purpose, per user by default" : "Dual purpose, per machine by default") : "Per user (ALLUSERS not set)";
                    sb.AppendLine("Install scope:   " + scope);
                    sb.AppendLine("Files:           " + db.CountRows("File"));
                    sb.AppendLine("Custom actions:  " + db.CountRows("CustomAction"));
                    sb.AppendLine("Services:        " + db.CountRows("ServiceInstall"));
                    sb.AppendLine("Created by:      " + s.AppName);
                    List<string> pub = new List<string>();
                    foreach (KeyValuePair<string, string> kv in props)
                        if (kv.Key.ToUpperInvariant() == kv.Key && kv.Key.Length > 1 && !kv.Key.StartsWith("ARP") && !kv.Key.StartsWith("WIX") && kv.Key != "ALLUSERS" && !kv.Key.StartsWith("MSI"))
                            pub.Add(kv.Key + "=" + kv.Value);
                    if (pub.Count > 0)
                    {
                        sb.AppendLine();
                        sb.AppendLine("Public properties you can set on the command line or in an MST:");
                        foreach (string x in pub) sb.AppendLine("  " + (x.Length > 100 ? x.Substring(0, 100) + "..." : x));
                    }
                    string name = Path.GetFileName(path);
                    sb.AppendLine();
                    sb.AppendLine("Silent install:");
                    sb.AppendLine("  msiexec /i \"" + name + "\" /qn /norestart /l*v \"%WINDIR%\\Temp\\" + Path.GetFileNameWithoutExtension(name) + ".log\"");
                    sb.AppendLine("  with a transform: msiexec /i \"" + name + "\" TRANSFORMS=\"custom.mst\" /qn /norestart");
                    sb.AppendLine();
                    sb.AppendLine("Silent uninstall:");
                    sb.AppendLine("  msiexec /x " + P("ProductCode") + " /qn /norestart");
                    sb.AppendLine();
                    sb.AppendLine("Detection for Intune: MSI product code " + P("ProductCode") + ", version " + P("ProductVersion") + " or greater.");
                }
            }
            catch (Exception ex)
            {
                sb.AppendLine("Could not read the MSI: " + ex.Message);
            }
        }

        public static string FormatSize(long n)
        {
            if (n >= 1L << 30) return (n / (double)(1L << 30)).ToString("0.00") + " GB";
            if (n >= 1L << 20) return (n / (double)(1L << 20)).ToString("0.0") + " MB";
            if (n >= 1024) return (n / 1024.0).ToString("0.0") + " KB";
            return n + " bytes";
        }

        public static string Sha256(string path)
        {
            using (FileStream fs = File.OpenRead(path))
            using (System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
        }
    }
}
