using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace PackVice
{
    public enum InstallRoot { ProgramFiles, ProgramData }

    public class PackageFile
    {
        public string Source;
        public string RelativePath;
        // A standard folder such as "ProgramFiles64" (CaptureTokens) that RelativePath is under. null: the install folder.
        public string Root;
        public PackageFile() { }
        public PackageFile(string source, string relativePath) { Source = source; RelativePath = relativePath; }
    }

    public class ShortcutSpec
    {
        public string RelativePath;
        public string Name;
        public bool StartMenu = true;
        public bool Desktop;
        public string Arguments;
        // The Root of the target file, and a folder under Programs for the Start menu shortcut.
        public string Root;
        public string Folder;
    }

    // One row of the Registry table. Name, Value and Key are as Windows Installer reads them: Name "+" with no Value
    // only makes the key, a number is "#1", and [ ] are properties.
    public class RegistrySpec
    {
        // 1 HKCU, 2 HKLM
        public int Root = 2;
        public string Key;
        public string Name;
        public string Value;
        // Written by a 32-bit component, so to the 32-bit view.
        public bool View32;
    }

    // A Windows service whose program is one of the files of the package.
    public class ServiceSpec
    {
        // The program: the Root and RelativePath of a PackageFile
        public string Root;
        public string RelativePath;
        public string Name;
        public string DisplayName;
        public string Description;
        public string Arguments;
        // null: LocalSystem
        public string StartName;
        // 2 automatic, 3 manual, 4 disabled
        public int StartType = 3;
        // 16 own process, 32 shared process
        public int ServiceType = 16;
        public int ErrorControl = 1;
        public string[] Dependencies = new string[0];
    }

    public class MsiProject
    {
        public string ProductName;
        public string Manufacturer;
        public string Version = "1.0.0";
        public string UpgradeCode;
        public string Description;
        public bool Is64Bit = true;
        public InstallRoot Root = InstallRoot.ProgramFiles;
        public string IconFile;
        public bool HideInPrograms;
        public List<PackageFile> Files = new List<PackageFile>();
        public List<ShortcutSpec> Shortcuts = new List<ShortcutSpec>();
        public List<RegistrySpec> Registry = new List<RegistrySpec>();
        public List<ServiceSpec> Services = new List<ServiceSpec>();
        public string InstallCommand;
        public string UninstallCommand;
        public bool IgnoreExitCodes;
        public bool UninstallOnUpgrade;

        public static List<PackageFile> FilesFromFolder(string folder)
        {
            List<PackageFile> list = new List<PackageFile>();
            string root = Path.GetFullPath(folder).TrimEnd('\\', '/');
            string[] all = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
            Array.Sort(all, StringComparer.OrdinalIgnoreCase);
            foreach (string f in all)
                list.Add(new PackageFile(f, f.Substring(root.Length + 1).Replace('/', '\\')));
            return list;
        }

        // The arguments of a command that starts with the setup file itself ("setup.exe /S", "\"C:\\x\\setup.exe\" /S"), or null
        // when the command starts with another program.
        public static string ArgumentsAfter(string command, string fileName)
        {
            if (string.IsNullOrEmpty(command) || string.IsNullOrEmpty(fileName)) return null;
            string c = command.Trim();
            string first, rest;
            if (c.StartsWith("\""))
            {
                int end = c.IndexOf('"', 1);
                if (end < 0) return null;
                first = c.Substring(1, end - 1);
                rest = c.Substring(end + 1);
            }
            else
            {
                int sp = c.IndexOf(' ');
                first = sp < 0 ? c : c.Substring(0, sp);
                rest = sp < 0 ? "" : c.Substring(sp + 1);
            }
            int slash = Math.Max(first.LastIndexOf('\\'), first.LastIndexOf('/'));
            string name = slash >= 0 ? first.Substring(slash + 1) : first;
            if (name.StartsWith("[INSTALLDIR]", StringComparison.OrdinalIgnoreCase)) name = name.Substring(12);
            if (!string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase)) return null;
            return rest.Trim();
        }

        // Default silent command line for running a payload file from the install folder.
        public static string CommandFor(string relativePath, string arguments)
        {
            string path = "[INSTALLDIR]" + relativePath;
            string args = string.IsNullOrEmpty(arguments) ? "" : " " + arguments;
            string ext = Path.GetExtension(relativePath).ToLowerInvariant();
            switch (ext)
            {
                case ".ps1":
                    return "\"[System64Folder]WindowsPowerShell\\v1.0\\powershell.exe\" -NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + path + "\"" + args;
                case ".bat":
                case ".cmd":
                    return "\"[System64Folder]cmd.exe\" /c \"\"" + path + "\"" + args + "\"";
                case ".vbs":
                case ".js":
                case ".wsf":
                    return "\"[System64Folder]cscript.exe\" //NoLogo //B \"" + path + "\"" + args;
                case ".py":
                    return "\"[WindowsFolder]py.exe\" \"" + path + "\"" + args;
                default:
                    return "\"" + path + "\"" + args;
            }
        }
    }

    public interface ICabMaker
    {
        // files: key inside the cabinet, then the source path, in sequence order
        void Make(string cabPath, List<KeyValuePair<string, string>> files);
    }

    public class MakecabCab : ICabMaker
    {
        public void Make(string cabPath, List<KeyValuePair<string, string>> files)
        {
            string dir = Path.GetDirectoryName(cabPath);
            string ddf = Path.Combine(dir, "files.ddf");
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(".OPTION EXPLICIT");
            sb.AppendLine(".Set CabinetNameTemplate=" + Path.GetFileName(cabPath));
            sb.AppendLine(".Set DiskDirectoryTemplate=\"" + dir + "\"");
            sb.AppendLine(".Set Cabinet=on");
            sb.AppendLine(".Set Compress=on");
            sb.AppendLine(".Set CompressionType=MSZIP");
            sb.AppendLine(".Set MaxDiskSize=0");
            sb.AppendLine(".Set FolderSizeThreshold=0");
            sb.AppendLine(".Set UniqueFiles=on");
            sb.AppendLine(".Set RptFileName=nul");
            sb.AppendLine(".Set InfFileName=nul");
            foreach (KeyValuePair<string, string> f in files)
                sb.AppendLine("\"" + f.Value + "\" " + f.Key);
            File.WriteAllText(ddf, sb.ToString(), Encoding.Default);

            string makecab = Path.Combine(Environment.SystemDirectory, "makecab.exe");
            ProcessStartInfo psi = new ProcessStartInfo(makecab, "/F \"" + ddf + "\"");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.WorkingDirectory = dir;
            using (Process p = Process.Start(psi))
            {
                string output = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                if (p.ExitCode != 0 || !File.Exists(cabPath))
                    throw new Exception("makecab failed (exit code " + p.ExitCode + "):\r\n" + output.Trim());
            }
        }
    }

    public static class MsiBuilder
    {
        public static void Validate(MsiProject p)
        {
            if (string.IsNullOrWhiteSpace(p.ProductName)) throw new ArgumentException("Enter a product name.");
            if (string.IsNullOrWhiteSpace(p.Manufacturer)) throw new ArgumentException("Enter a manufacturer.");
            if (!Regex.IsMatch(p.Version ?? "", @"^\d{1,3}\.\d{1,3}(\.\d{1,5})?$"))
                throw new ArgumentException("The version must look like 1.2.3 (major and minor up to 255, build up to 65535).");
            string[] v = p.Version.Split('.');
            if (int.Parse(v[0]) > 255 || int.Parse(v[1]) > 255 || (v.Length > 2 && int.Parse(v[2]) > 65535))
                throw new ArgumentException("The version must look like 1.2.3 (major and minor up to 255, build up to 65535).");
            Guid g;
            if (!Guid.TryParse(p.UpgradeCode ?? "", out g)) throw new ArgumentException("The upgrade code must be a GUID.");
            if (p.Files.Count > 32000) throw new ArgumentException("An MSI built here can hold up to 32000 files.");
            foreach (PackageFile f in p.Files)
                if (Path.GetExtension(f.RelativePath).Equals(".msi", StringComparison.OrdinalIgnoreCase) &&
                    (Mentions(p.InstallCommand, f.RelativePath) || Mentions(p.UninstallCommand, f.RelativePath)))
                    throw new ArgumentException("An MSI cannot run another MSI during its own installation. Use an MST transform for the MSI instead.");
            foreach (PackageFile f in p.Files)
            {
                if (f.Root == null) continue;
                CaptureToken t = CaptureTokens.Find(f.Root);
                if (t == null || t.MsiDirectory == null) throw new ArgumentException("A per-machine MSI cannot install into " + f.Root + ".");
                if (!p.Is64Bit && f.Root.EndsWith("64", StringComparison.Ordinal)) throw new ArgumentException("A 32-bit MSI cannot install into " + f.Root + ".");
                foreach (string part in f.RelativePath.Split('\\', '/'))
                    if (part.Length == 0 || part == "." || part == "..") throw new ArgumentException("This file name is not allowed: " + f.RelativePath);
            }
            foreach (RegistrySpec r in p.Registry)
                if (string.IsNullOrEmpty(r.Key) || r.Key.Length > 255 || (r.Name != null && r.Name.Length > 255))
                    throw new ArgumentException("A registry key or value name is empty or longer than 255 characters: " + r.Key);
            if (p.Files.Count == 0 && p.Registry.Count == 0 && string.IsNullOrWhiteSpace(p.InstallCommand))
                throw new ArgumentException("Add at least one file or an install command.");
            if (!string.IsNullOrEmpty(p.IconFile) && !p.IconFile.EndsWith(".ico", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The product icon must be an .ico file.");
        }

        static bool Mentions(string cmd, string rel)
        {
            return !string.IsNullOrEmpty(cmd) && cmd.IndexOf(rel, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static string Guid38(Guid g) { return "{" + g.ToString().ToUpperInvariant() + "}"; }

        // Name-based GUID (RFC 4122 version 5), so a file keeps its component GUID in every build with the same upgrade code.
        public static Guid StableGuid(Guid ns, string name)
        {
            byte[] nsb = ns.ToByteArray();
            SwapGuidBytes(nsb);
            byte[] nameBytes = Encoding.UTF8.GetBytes(name);
            byte[] data = new byte[nsb.Length + nameBytes.Length];
            Buffer.BlockCopy(nsb, 0, data, 0, nsb.Length);
            Buffer.BlockCopy(nameBytes, 0, data, nsb.Length, nameBytes.Length);
            byte[] hash;
            using (SHA1 sha = SHA1.Create()) hash = sha.ComputeHash(data);
            byte[] g = new byte[16];
            Array.Copy(hash, g, 16);
            g[6] = (byte)((g[6] & 0x0F) | 0x50);
            g[8] = (byte)((g[8] & 0x3F) | 0x80);
            SwapGuidBytes(g);
            return new Guid(g);
        }

        static void SwapGuidBytes(byte[] b)
        {
            Swap(b, 0, 3); Swap(b, 1, 2); Swap(b, 4, 5); Swap(b, 6, 7);
        }

        static void Swap(byte[] b, int i, int j) { byte t = b[i]; b[i] = b[j]; b[j] = t; }

        static readonly Regex ShortOk = new Regex(@"^[A-Za-z0-9_\-]{1,8}(\.[A-Za-z0-9_\-]{1,3})?$");

        class Namer
        {
            int counter;
            readonly HashSet<string> used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // "SHORT|Long name" as the Directory, File and Shortcut tables expect.
            public string FileName(string longName) { return Name(longName, false); }

            public string DirName(string longName) { return Name(longName, true); }

            string Name(string longName, bool dir)
            {
                if (ShortOk.IsMatch(longName) && used.Add(longName)) return longName;
                string ext = dir ? "" : Path.GetExtension(longName);
                ext = Regex.Replace(ext.TrimStart('.'), @"[^A-Za-z0-9_\-]", "");
                if (ext.Length > 3) ext = ext.Substring(0, 3);
                string s;
                do
                {
                    counter++;
                    s = "PV" + counter.ToString("D6") + (ext.Length > 0 ? "." + ext : "");
                } while (!used.Add(s));
                return s + "|" + longName;
            }
        }

        static string Ident(string prefix, int n, string name)
        {
            string s = Regex.Replace(name, @"[^A-Za-z0-9_.]", "_");
            if (s.Length > 32) s = s.Substring(0, 32);
            return prefix + n.ToString("D4") + "_" + s;
        }

        static void Insert(IMsiWriter w, string table, string columns, params object[] values)
        {
            StringBuilder q = new StringBuilder();
            for (int i = 0; i < values.Length; i++) q.Append(i == 0 ? "?" : ", ?");
            string cols = "`" + columns.Replace(",", "`, `") + "`";
            w.Exec("INSERT INTO `" + table + "` (" + cols + ") VALUES (" + q + ")", values);
        }

        public static void CreateSchema(IMsiWriter w, bool shortcuts, bool customActions, bool icons)
        {
            w.Exec("CREATE TABLE `Property` (`Property` CHAR(72) NOT NULL, `Value` LONGCHAR NOT NULL LOCALIZABLE PRIMARY KEY `Property`)");
            w.Exec("CREATE TABLE `Directory` (`Directory` CHAR(72) NOT NULL, `Directory_Parent` CHAR(72), `DefaultDir` CHAR(255) NOT NULL LOCALIZABLE PRIMARY KEY `Directory`)");
            w.Exec("CREATE TABLE `Component` (`Component` CHAR(72) NOT NULL, `ComponentId` CHAR(38), `Directory_` CHAR(72) NOT NULL, `Attributes` SHORT NOT NULL, `Condition` CHAR(255), `KeyPath` CHAR(72) PRIMARY KEY `Component`)");
            w.Exec("CREATE TABLE `Feature` (`Feature` CHAR(38) NOT NULL, `Feature_Parent` CHAR(38), `Title` CHAR(64) LOCALIZABLE, `Description` CHAR(255) LOCALIZABLE, `Display` SHORT, `Level` SHORT NOT NULL, `Directory_` CHAR(72), `Attributes` SHORT NOT NULL PRIMARY KEY `Feature`)");
            w.Exec("CREATE TABLE `FeatureComponents` (`Feature_` CHAR(38) NOT NULL, `Component_` CHAR(72) NOT NULL PRIMARY KEY `Feature_`, `Component_`)");
            w.Exec("CREATE TABLE `File` (`File` CHAR(72) NOT NULL, `Component_` CHAR(72) NOT NULL, `FileName` CHAR(255) NOT NULL LOCALIZABLE, `FileSize` LONG NOT NULL, `Version` CHAR(72), `Language` CHAR(20), `Attributes` SHORT, `Sequence` SHORT NOT NULL PRIMARY KEY `File`)");
            w.Exec("CREATE TABLE `Media` (`DiskId` SHORT NOT NULL, `LastSequence` SHORT NOT NULL, `DiskPrompt` CHAR(64) LOCALIZABLE, `Cabinet` CHAR(255), `VolumeLabel` CHAR(32), `Source` CHAR(72) PRIMARY KEY `DiskId`)");
            w.Exec("CREATE TABLE `InstallExecuteSequence` (`Action` CHAR(72) NOT NULL, `Condition` CHAR(255), `Sequence` SHORT PRIMARY KEY `Action`)");
            w.Exec("CREATE TABLE `InstallUISequence` (`Action` CHAR(72) NOT NULL, `Condition` CHAR(255), `Sequence` SHORT PRIMARY KEY `Action`)");
            w.Exec("CREATE TABLE `Upgrade` (`UpgradeCode` CHAR(38) NOT NULL, `VersionMin` CHAR(20), `VersionMax` CHAR(20), `Language` CHAR(255), `Attributes` LONG NOT NULL, `Remove` CHAR(255), `ActionProperty` CHAR(72) NOT NULL PRIMARY KEY `UpgradeCode`, `VersionMin`, `VersionMax`, `Language`, `Attributes`)");
            w.Exec("CREATE TABLE `LaunchCondition` (`Condition` CHAR(255) NOT NULL, `Description` CHAR(255) NOT NULL LOCALIZABLE PRIMARY KEY `Condition`)");
            if (shortcuts)
                w.Exec("CREATE TABLE `Shortcut` (`Shortcut` CHAR(72) NOT NULL, `Directory_` CHAR(72) NOT NULL, `Name` CHAR(128) NOT NULL LOCALIZABLE, `Component_` CHAR(72) NOT NULL, `Target` CHAR(72) NOT NULL, `Arguments` CHAR(255), `Description` CHAR(255) LOCALIZABLE, `Hotkey` SHORT, `Icon_` CHAR(72), `IconIndex` SHORT, `ShowCmd` SHORT, `WkDir` CHAR(72) PRIMARY KEY `Shortcut`)");
            if (customActions)
                w.Exec("CREATE TABLE `CustomAction` (`Action` CHAR(72) NOT NULL, `Type` SHORT NOT NULL, `Source` CHAR(72), `Target` LONGCHAR PRIMARY KEY `Action`)");
            if (icons)
                w.Exec("CREATE TABLE `Icon` (`Name` CHAR(72) NOT NULL, `Data` OBJECT NOT NULL PRIMARY KEY `Name`)");
        }

        // The tables that only packages with registry values or services have.
        static void CreateExtraSchema(IMsiWriter w, bool registry, bool services)
        {
            if (registry)
                w.Exec("CREATE TABLE `Registry` (`Registry` CHAR(72) NOT NULL, `Root` SHORT NOT NULL, `Key` CHAR(255) NOT NULL LOCALIZABLE, `Name` CHAR(255) LOCALIZABLE, `Value` LONGCHAR LOCALIZABLE, `Component_` CHAR(72) NOT NULL PRIMARY KEY `Registry`)");
            if (services)
            {
                w.Exec("CREATE TABLE `ServiceInstall` (`ServiceInstall` CHAR(72) NOT NULL, `Name` CHAR(255) NOT NULL, `DisplayName` CHAR(255) LOCALIZABLE, `ServiceType` LONG NOT NULL, `StartType` LONG NOT NULL, `ErrorControl` LONG NOT NULL, `LoadOrderGroup` CHAR(255), `Dependencies` CHAR(255), `StartName` CHAR(255), `Password` CHAR(255), `Arguments` CHAR(255), `Component_` CHAR(72) NOT NULL, `Description` CHAR(255) LOCALIZABLE PRIMARY KEY `ServiceInstall`)");
                w.Exec("CREATE TABLE `ServiceControl` (`ServiceControl` CHAR(72) NOT NULL, `Name` CHAR(255) NOT NULL LOCALIZABLE, `Event` SHORT NOT NULL, `Arguments` CHAR(255) LOCALIZABLE, `Wait` SHORT, `Component_` CHAR(72) NOT NULL PRIMARY KEY `ServiceControl`)");
            }
        }

        // The key of a file among all the folders of a package.
        static string FileId(string root, string relativePath)
        {
            return (root ?? "") + "|" + relativePath;
        }

        public static void Build(MsiProject p, IMsiWriter w, ICabMaker cab, string workDir, Action<string> log)
        {
            Validate(p);
            Guid upgrade = Guid.Parse(p.UpgradeCode);
            string productCode = Guid38(Guid.NewGuid());
            string packageCode = Guid38(Guid.NewGuid());
            string version = p.Version.Split('.').Length == 2 ? p.Version + ".0" : p.Version;
            bool hasIcon = !string.IsNullOrEmpty(p.IconFile);
            bool hasCa = !string.IsNullOrWhiteSpace(p.InstallCommand) || !string.IsNullOrWhiteSpace(p.UninstallCommand);
            bool hasShortcuts = p.Shortcuts.Count > 0;

            // The database codepage, so names with æ, ø, å and similar characters are stored correctly.
            Directory.CreateDirectory(workDir);
            File.WriteAllText(Path.Combine(workDir, "_ForceCodepage.idt"), "\r\n\r\n1252\t_ForceCodepage\r\n", Encoding.ASCII);
            w.ImportIdt(workDir, "_ForceCodepage.idt");

            CreateSchema(w, hasShortcuts, hasCa, hasIcon);
            CreateExtraSchema(w, p.Registry.Count > 0, p.Services.Count > 0);
            log("Tables created");

            // Properties
            Insert(w, "Property", "Property,Value", "ProductCode", productCode);
            Insert(w, "Property", "Property,Value", "ProductName", p.ProductName);
            Insert(w, "Property", "Property,Value", "ProductVersion", version);
            Insert(w, "Property", "Property,Value", "Manufacturer", p.Manufacturer);
            Insert(w, "Property", "Property,Value", "ProductLanguage", "1033");
            Insert(w, "Property", "Property,Value", "UpgradeCode", Guid38(upgrade));
            Insert(w, "Property", "Property,Value", "ALLUSERS", "1");
            Insert(w, "Property", "Property,Value", "ARPNOMODIFY", "1");
            Insert(w, "Property", "Property,Value", "SecureCustomProperties", "PV_UPGRADE_DETECTED;PV_DOWNGRADE_DETECTED");
            if (!string.IsNullOrWhiteSpace(p.Description)) Insert(w, "Property", "Property,Value", "ARPCOMMENTS", p.Description);
            if (p.HideInPrograms) Insert(w, "Property", "Property,Value", "ARPSYSTEMCOMPONENT", "1");
            if (hasIcon)
            {
                Insert(w, "Icon", "Name,Data", "ProductIcon.ico", new StreamFile(p.IconFile));
                Insert(w, "Property", "Property,Value", "ARPPRODUCTICON", "ProductIcon.ico");
            }

            // Upgrades: remove older versions, block downgrades
            Insert(w, "Upgrade", "UpgradeCode,VersionMax,Attributes,ActionProperty", Guid38(upgrade), version, 1, "PV_UPGRADE_DETECTED");
            Insert(w, "Upgrade", "UpgradeCode,VersionMin,Attributes,ActionProperty", Guid38(upgrade), version, 2, "PV_DOWNGRADE_DETECTED");
            Insert(w, "LaunchCondition", "Condition,Description", "NOT PV_DOWNGRADE_DETECTED", "A newer version of [ProductName] is already installed.");

            // Directories
            Namer namer = new Namer();
            string pf = p.Root == InstallRoot.ProgramData ? "CommonAppDataFolder" : (p.Is64Bit ? "ProgramFiles64Folder" : "ProgramFilesFolder");
            Insert(w, "Directory", "Directory,DefaultDir", "TARGETDIR", "SourceDir");
            HashSet<string> standard = new HashSet<string>(StringComparer.Ordinal);
            Action<string> declare = delegate (string folder)
            {
                if (standard.Add(folder)) Insert(w, "Directory", "Directory,Directory_Parent,DefaultDir", folder, "TARGETDIR", ".");
            };
            declare(pf);
            Insert(w, "Directory", "Directory,Directory_Parent,DefaultDir", "MANUFACTURERDIR", pf, namer.DirName(p.Manufacturer.Trim()));
            Insert(w, "Directory", "Directory,Directory_Parent,DefaultDir", "INSTALLDIR", "MANUFACTURERDIR", namer.DirName(p.ProductName.Trim()));
            if (p.Shortcuts.Exists(s => s.StartMenu)) declare("ProgramMenuFolder");
            if (p.Shortcuts.Exists(s => s.Desktop)) declare("DesktopFolder");

            // Folders are made as they are needed, under the install folder or under a standard folder.
            Dictionary<string, string> dirKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int dirN = 0;
            Func<string, string, string> dirKey = null;
            dirKey = delegate (string root, string rel)
            {
                string k, id = FileId(root, rel);
                if (dirKeys.TryGetValue(id, out k)) return k;
                if (rel.Length == 0)
                {
                    if (root == null) return "INSTALLDIR";
                    declare(root);
                    return root;
                }
                string pk = dirKey(root, RelDir(rel));
                string name = RelName(rel);
                k = Ident("D", ++dirN, name);
                Insert(w, "Directory", "Directory,Directory_Parent,DefaultDir", k, pk, namer.DirName(name));
                dirKeys[id] = k;
                return k;
            };

            // Feature
            Insert(w, "Feature", "Feature,Title,Display,Level,Directory_,Attributes", "ProductFeature", Truncate(p.ProductName, 64), 1, 1, "INSTALLDIR", 0);

            // Files and components, one component per file
            List<KeyValuePair<string, string>> cabFiles = new List<KeyValuePair<string, string>>();
            Dictionary<string, string> fileKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> compOfFile = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int seq = 0;
            int compAttr = p.Is64Bit ? 256 : 0;
            foreach (PackageFile f in p.Files)
            {
                seq++;
                FileInfo fi = new FileInfo(f.Source);
                CaptureToken token = f.Root == null ? null : CaptureTokens.Find(f.Root);
                string dk = dirKey(token == null ? null : token.MsiDirectory, RelDir(f.RelativePath));
                int attr = compAttr;
                if (token != null)
                {
                    if (f.Root == "ProgramFiles" || f.Root == "CommonFiles" || f.Root == "System") attr = 0;
                    // Files that other programs may use too are counted, so an uninstall leaves them while they are needed.
                    if (f.Root.StartsWith("System", StringComparison.Ordinal) || f.Root.StartsWith("CommonFiles", StringComparison.Ordinal) || f.Root == "Windows") attr |= 8;
                }
                string fk = Ident("F", seq, RelName(f.RelativePath));
                string ck = Ident("C", seq, RelName(f.RelativePath));
                string under = token == null ? p.Root.ToString() : "[" + token.Name + "]";
                string cguid = Guid38(StableGuid(upgrade, "component|" + (p.Is64Bit ? "x64|" : "x86|") + under + "|" + f.RelativePath.ToLowerInvariant()));
                Insert(w, "Component", "Component,ComponentId,Directory_,Attributes,KeyPath", ck, cguid, dk, attr, fk);
                Insert(w, "FeatureComponents", "Feature_,Component_", "ProductFeature", ck);
                string fileVersion = FileVersion(f.Source);
                if (fileVersion != null)
                    Insert(w, "File", "File,Component_,FileName,FileSize,Version,Language,Attributes,Sequence", fk, ck, namer.FileName(RelName(f.RelativePath)), (int)fi.Length, fileVersion, "0", 0, seq);
                else
                    Insert(w, "File", "File,Component_,FileName,FileSize,Attributes,Sequence", fk, ck, namer.FileName(RelName(f.RelativePath)), (int)fi.Length, 0, seq);
                cabFiles.Add(new KeyValuePair<string, string>(fk, fi.FullName));
                fileKeys[FileId(f.Root, f.RelativePath)] = fk;
                compOfFile[FileId(f.Root, f.RelativePath)] = ck;
            }
            log("Added " + p.Files.Count + " file(s)");

            // Shortcuts
            int scN = 0;
            foreach (ShortcutSpec s in p.Shortcuts)
            {
                string fk, ck;
                if (!fileKeys.TryGetValue(FileId(s.Root, s.RelativePath), out fk)) throw new ArgumentException("The shortcut target " + s.RelativePath + " is not in the package.");
                ck = compOfFile[FileId(s.Root, s.RelativePath)];
                CaptureToken token = s.Root == null ? null : CaptureTokens.Find(s.Root);
                string wk = dirKey(token == null ? null : token.MsiDirectory, RelDir(s.RelativePath));
                string name = string.IsNullOrWhiteSpace(s.Name) ? Path.GetFileNameWithoutExtension(RelName(s.RelativePath)) : s.Name.Trim();
                foreach (string folder in new string[] { s.StartMenu ? "ProgramMenuFolder" : null, s.Desktop ? "DesktopFolder" : null })
                {
                    if (folder == null) continue;
                    scN++;
                    object icon = hasIcon ? (object)"ProductIcon.ico" : null;
                    string place = folder == "ProgramMenuFolder" && !string.IsNullOrEmpty(s.Folder) ? dirKey(folder, s.Folder) : folder;
                    Insert(w, "Shortcut", "Shortcut,Directory_,Name,Component_,Target,Arguments,Icon_,WkDir",
                        Ident("S", scN, name), place, namer.FileName(name), ck, "[#" + fk + "]", string.IsNullOrEmpty(s.Arguments) ? null : s.Arguments, icon, wk);
                }
            }

            // Registry: one component for each key, so that its values come and go together
            Dictionary<string, string> regComps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            int regN = 0;
            foreach (RegistrySpec r in p.Registry)
            {
                string id = "registry|" + (r.View32 || !p.Is64Bit ? "x86|" : "x64|") + r.Root + "|" + r.Key.ToLowerInvariant();
                string rk = "RG" + (++regN).ToString("D6");
                string ck;
                if (!regComps.TryGetValue(id, out ck))
                {
                    ck = "R" + (regComps.Count + 1).ToString("D5");
                    regComps[id] = ck;
                    // Attribute 4: the key path is a registry value.
                    Insert(w, "Component", "Component,ComponentId,Directory_,Attributes,KeyPath", ck, Guid38(StableGuid(upgrade, id)), "INSTALLDIR", (r.View32 ? 0 : compAttr) | 4, rk);
                    Insert(w, "FeatureComponents", "Feature_,Component_", "ProductFeature", ck);
                }
                Insert(w, "Registry", "Registry,Root,Key,Name,Value,Component_", rk, r.Root, r.Key, string.IsNullOrEmpty(r.Name) ? null : r.Name, string.IsNullOrEmpty(r.Value) ? null : r.Value, ck);
            }
            if (p.Registry.Count > 0) log("Added " + p.Registry.Count + " registry value(s)");

            // Services: the program of each is the key file of its component
            int svN = 0;
            foreach (ServiceSpec s in p.Services)
            {
                string ck;
                if (!compOfFile.TryGetValue(FileId(s.Root, s.RelativePath), out ck)) throw new ArgumentException("The program of the service " + s.Name + " is not in the package.");
                svN++;
                string deps = s.Dependencies == null || s.Dependencies.Length == 0 ? null : string.Join("[~]", s.Dependencies) + "[~][~]";
                Insert(w, "ServiceInstall", "ServiceInstall,Name,DisplayName,ServiceType,StartType,ErrorControl,Dependencies,StartName,Arguments,Component_,Description",
                    Ident("SI", svN, s.Name), s.Name, Empty(s.DisplayName), s.ServiceType, s.StartType, s.ErrorControl, deps, Empty(s.StartName), Empty(s.Arguments), ck, Empty(s.Description));
                // Stop on install and uninstall, remove on uninstall, and start an automatic service after the install.
                Insert(w, "ServiceControl", "ServiceControl,Name,Event,Wait,Component_", Ident("SC", svN, s.Name), s.Name, 2 | 32 | 128 | (s.StartType == 2 ? 1 : 0), 1, ck);
            }
            if (svN > 0) log("Added " + svN + " service(s)");

            // Install and uninstall commands: deferred, as LocalSystem, working folder INSTALLDIR
            int caBase = 34 + 1024 + 2048 + (p.IgnoreExitCodes ? 64 : 0);
            if (!string.IsNullOrWhiteSpace(p.InstallCommand))
                Insert(w, "CustomAction", "Action,Type,Source,Target", "PV_RunInstall", caBase, "INSTALLDIR", p.InstallCommand.Trim());
            if (!string.IsNullOrWhiteSpace(p.UninstallCommand))
                Insert(w, "CustomAction", "Action,Type,Source,Target", "PV_RunUninstall", caBase, "INSTALLDIR", p.UninstallCommand.Trim());

            // Media and cabinet
            if (cabFiles.Count > 0)
            {
                string cabPath = Path.Combine(workDir, "product.cab");
                cab.Make(cabPath, cabFiles);
                Insert(w, "Media", "DiskId,LastSequence,Cabinet", 1, seq, "#product.cab");
                Insert(w, "_Streams", "Name,Data", "product.cab", new StreamFile(cabPath));
                log("Compressed files into the package");
            }
            else
            {
                Insert(w, "Media", "DiskId,LastSequence", 1, 0);
            }

            // Sequences
            object[][] ui = {
                new object[] { "FindRelatedProducts", null, 25 },
                new object[] { "LaunchConditions", null, 100 },
                new object[] { "ValidateProductID", null, 700 },
                new object[] { "CostInitialize", null, 800 },
                new object[] { "FileCost", null, 900 },
                new object[] { "CostFinalize", null, 1000 },
                new object[] { "MigrateFeatureStates", null, 1200 },
                new object[] { "ExecuteAction", null, 1300 },
            };
            foreach (object[] r in ui) Insert(w, "InstallUISequence", "Action,Condition,Sequence", r);

            List<object[]> exec = new List<object[]>
            {
                new object[] { "FindRelatedProducts", null, 25 },
                new object[] { "LaunchConditions", null, 100 },
                new object[] { "ValidateProductID", null, 700 },
                new object[] { "CostInitialize", null, 800 },
                new object[] { "FileCost", null, 900 },
                new object[] { "CostFinalize", null, 1000 },
                new object[] { "MigrateFeatureStates", null, 1200 },
                new object[] { "InstallValidate", null, 1400 },
                new object[] { "RemoveExistingProducts", null, 1401 },
                new object[] { "InstallInitialize", null, 1500 },
                new object[] { "ProcessComponents", null, 1600 },
                new object[] { "UnpublishFeatures", null, 1800 },
                new object[] { "RemoveFiles", null, 3500 },
                new object[] { "InstallFiles", null, 4000 },
                new object[] { "RegisterUser", null, 6000 },
                new object[] { "RegisterProduct", null, 6100 },
                new object[] { "PublishFeatures", null, 6300 },
                new object[] { "PublishProduct", null, 6400 },
                new object[] { "InstallFinalize", null, 6600 },
            };
            if (p.Registry.Count > 0)
            {
                exec.Add(new object[] { "RemoveRegistryValues", null, 2600 });
                exec.Add(new object[] { "WriteRegistryValues", null, 5000 });
            }
            if (p.Services.Count > 0)
            {
                exec.Add(new object[] { "StopServices", "VersionNT", 1900 });
                exec.Add(new object[] { "DeleteServices", "VersionNT", 2000 });
                exec.Add(new object[] { "InstallServices", "VersionNT", 5800 });
                exec.Add(new object[] { "StartServices", "VersionNT", 5900 });
            }
            if (hasShortcuts)
            {
                exec.Add(new object[] { "RemoveShortcuts", null, 3200 });
                exec.Add(new object[] { "CreateShortcuts", null, 4500 });
            }
            if (!string.IsNullOrWhiteSpace(p.UninstallCommand))
                exec.Add(new object[] { "PV_RunUninstall", p.UninstallOnUpgrade ? "REMOVE~=\"ALL\"" : "REMOVE~=\"ALL\" AND NOT UPGRADINGPRODUCTCODE", 3400 });
            if (!string.IsNullOrWhiteSpace(p.InstallCommand))
                exec.Add(new object[] { "PV_RunInstall", "NOT Installed AND NOT REMOVE", 4100 });
            foreach (object[] r in exec) Insert(w, "InstallExecuteSequence", "Action,Condition,Sequence", r);
            log("Sequences written");

            SummaryInfo si = new SummaryInfo();
            si.Codepage = 1252;
            si.Title = "Installation Database";
            si.Subject = p.ProductName;
            si.Author = p.Manufacturer;
            si.Keywords = "Installer";
            si.Comments = string.IsNullOrWhiteSpace(p.Description) ? "This installer database contains the logic and data required to install " + p.ProductName + "." : p.Description;
            si.Template = (p.Is64Bit ? "x64" : "Intel") + ";1033";
            si.RevisionNumber = packageCode;
            si.Created = DateTime.Now;
            si.LastSaved = DateTime.Now;
            si.PageCount = 500;
            si.WordCount = 2;
            si.Security = 2;
            si.AppName = "PackVice " + AppInfo.Version;
            w.SetSummary(si);
            w.Commit();
            log("Product code " + productCode);
        }

        static string Empty(string s) { return string.IsNullOrEmpty(s) ? null : s; }

        // Relative paths in a package always use backslashes, on any platform.
        static string RelDir(string rel)
        {
            int i = rel.Replace('/', '\\').LastIndexOf('\\');
            return i < 0 ? "" : rel.Substring(0, i);
        }

        static string RelName(string rel)
        {
            int i = rel.Replace('/', '\\').LastIndexOf('\\');
            return i < 0 ? rel : rel.Substring(i + 1);
        }

        static string Truncate(string s, int n) { return s.Length <= n ? s : s.Substring(0, n); }

        static string FileVersion(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext != ".exe" && ext != ".dll" && ext != ".sys" && ext != ".ocx" && ext != ".cpl" && ext != ".drv") return null;
            try
            {
                FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                if (v.FileMajorPart == 0 && v.FileMinorPart == 0 && v.FileBuildPart == 0 && v.FilePrivatePart == 0) return null;
                return v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart + "." + v.FilePrivatePart;
            }
            catch { return null; }
        }

        // Builds an MSI with the Windows Installer API and makecab.
        public static void BuildFile(MsiProject p, string outputMsi, Action<string> log)
        {
            Validate(p);
            string work = Path.Combine(Path.GetTempPath(), "PackVice", Guid.NewGuid().ToString("N"));
            string tmpMsi = Path.Combine(work, "package.msi");
            Directory.CreateDirectory(work);
            try
            {
                using (MsiDatabase db = MsiDatabase.Open(tmpMsi, MsiNative.MSIDBOPEN_CREATE))
                    Build(p, db, new MakecabCab(), work, log);
                File.Copy(tmpMsi, outputMsi, true);
            }
            finally
            {
                try { Directory.Delete(work, true); } catch { }
            }
        }
    }
}
