namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.IO.Compression;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;

    // One version of a library app: where its files are, its commands and its detection, and whether it was published.
    public sealed class LibraryVersion
    {
        public string Version = "";
        public DateTime AddedUtc = DateTime.MinValue;
        public string SourceFolder, SetupFile, Sha256, InstallCommand, UninstallCommand, ProductCode, UpgradeCode;
        public List<AppRule> Detection = new List<AppRule>();
        // The kept build, relative to the app folder (builds\4.2.0\ExampleNotes.intunewin), or a full path, or null.
        public string IntuneWin;
        public string IntuneAppId;
        public DateTime PublishedUtc = DateTime.MinValue;
        // "passed", "failed" or null
        public string Sandbox;
        public string Notes;
        public string WingetVersion, InstallerUrl;
        public Dictionary<string, object> Extra;
    }

    // An app of the library: the same app over many versions, with the settings every version shares.
    public sealed class LibraryApp
    {
        public string Id;
        public long Revision;
        public string Name, Publisher, Description, Notes, InformationUrl, Icon;
        public DateTime CreatedUtc = DateTime.MinValue, UpdatedUtc = DateTime.MinValue;
        public string UpdatedBy;
        public string WingetId;
        public string TenantId, IntuneAppId;
        // Context, restart, run time, return codes, requirements, architectures, minimum Windows and assignments.
        public AppPackage Template = new AppPackage();
        public List<LibraryVersion> Versions = new List<LibraryVersion>();
        // The folder name inside the library root. Set by the store.
        public string FolderName;
        public Dictionary<string, object> Extra;

        // The highest version (by winget order); of equal ones the one added last. Null when there is none.
        public LibraryVersion Latest
        {
            get
            {
                LibraryVersion best = null;
                foreach (LibraryVersion v in Versions)
                    if (best == null || WingetVersion.Compare(v.Version, best.Version) >= 0) best = v;
                return best;
            }
        }

        public LibraryVersion Find(string version)
        {
            foreach (LibraryVersion v in Versions)
                if (string.Equals(v.Version, version, StringComparison.OrdinalIgnoreCase)) return v;
            return null;
        }
    }

    public class LibraryException : Exception
    {
        public LibraryException(string message) : base(message) { }
    }

    // The app on disk has a newer revision than the one that was loaded.
    public sealed class LibraryConflictException : LibraryException
    {
        public long DiskRevision, LoadedRevision;

        public LibraryConflictException(long disk, long loaded)
            : base("Someone else changed this app. Reload, or keep your changes and overwrite.")
        {
            DiskRevision = disk;
            LoadedRevision = loaded;
        }
    }

    // The library folder: one folder per app with app.json, an icon and kept builds.
    public sealed class LibraryStore
    {
        public const string Schema = "packvice.app/1";
        const long MaxAppJson = 4L * 1024 * 1024;
        const int MaxEntries = 20000;
        const long MaxUnpacked = 16L * 1024 * 1024 * 1024;

        readonly string root;

        public LibraryStore(string root)
        {
            if (string.IsNullOrEmpty(root)) throw new ArgumentNullException("root");
            this.root = root;
        }

        public string Root { get { return root; } }

        // ---------- where ----------

        public static string DefaultRoot()
        {
            return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PackVice"), "Library");
        }

        // Policy LibraryFolder, then the setting, then %APPDATA%\PackVice\Library.
        public static string ResolveRoot()
        {
            string p = Policy.Text(PolicyNames.LibraryFolder);
            if (!string.IsNullOrEmpty(p)) return p;
            string s = Settings.Get(PrefKeys.LibraryFolder);
            if (!string.IsNullOrEmpty(s) && s.Trim().Length > 0) return s.Trim();
            return DefaultRoot();
        }

        public static bool IsFixedByPolicy
        {
            get { return !string.IsNullOrEmpty(Policy.Text(PolicyNames.LibraryFolder)); }
        }

        // A UNC path or a mapped network drive.
        public static bool IsShared(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            if (path.StartsWith("\\\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)) return true;
            try
            {
                string full = Path.GetFullPath(path);
                string r = Path.GetPathRoot(full);
                if (!string.IsNullOrEmpty(r) && r.Length >= 2 && r[1] == ':')
                {
                    DriveInfo di = new DriveInfo(r.Substring(0, 1));
                    return di.DriveType == DriveType.Network;
                }
            }
            catch (Exception) { }
            return false;
        }

        // ---------- names ----------

        public static string NewId()
        {
            return Guid.NewGuid().ToString("N");
        }

        static bool ValidId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length < 6 || id.Length > 64) return false;
            foreach (char c in id)
            {
                bool ok = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '-';
                if (!ok) return false;
            }
            return true;
        }

        public static string Slug(string name)
        {
            StringBuilder b = new StringBuilder();
            bool dash = false;
            foreach (char c in (name ?? "").ToLowerInvariant())
            {
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                {
                    b.Append(c);
                    dash = false;
                }
                else if (!dash && b.Length > 0)
                {
                    b.Append('-');
                    dash = true;
                }
                if (b.Length >= 40) break;
            }
            string s = b.ToString().Trim('-');
            return s.Length == 0 ? "app" : s;
        }

        public static string FolderNameFor(string name, string id)
        {
            return Slug(name) + "-" + id.Substring(0, 6).ToLowerInvariant();
        }

        public string FolderOf(LibraryApp app)
        {
            string name = app.FolderName;
            if (string.IsNullOrEmpty(name)) name = FolderNameFor(app.Name, app.Id);
            return Path.Combine(root, name);
        }

        public string IconPath(LibraryApp app)
        {
            if (string.IsNullOrEmpty(app.Icon) || app.Icon.IndexOfAny(new char[] { '/', '\\' }) >= 0) return null;
            string f = Path.Combine(FolderOf(app), app.Icon);
            return File.Exists(f) ? f : null;
        }

        // ---------- read and write app.json ----------

        public static string WriteApp(LibraryApp a)
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Str("schema", Schema);
            w.Str("id", a.Id);
            w.Num("revision", a.Revision);
            w.Str("name", a.Name);
            w.Str("publisher", a.Publisher);
            w.Str("description", a.Description);
            w.Str("notes", a.Notes);
            w.Str("informationUrl", a.InformationUrl);
            w.Str("icon", a.Icon);
            w.Str("createdUtc", LibraryJson.Utc(a.CreatedUtc));
            w.Str("updatedUtc", LibraryJson.Utc(a.UpdatedUtc));
            w.Str("updatedBy", a.UpdatedBy);
            w.Str("wingetId", a.WingetId);
            w.Begin("intune");
            w.Str("tenantId", a.TenantId);
            w.Str("appId", a.IntuneAppId);
            w.End();
            LibraryJson.WriteTemplate(w, "template", a.Template ?? new AppPackage());
            w.BeginArray("versions");
            foreach (LibraryVersion v in a.Versions)
            {
                w.Begin(null);
                w.Str("version", v.Version);
                w.Str("addedUtc", LibraryJson.Utc(v.AddedUtc));
                w.Str("sourceFolder", v.SourceFolder);
                w.Str("setupFile", v.SetupFile);
                w.Str("sha256", v.Sha256);
                w.Str("installCommand", v.InstallCommand);
                w.Str("uninstallCommand", v.UninstallCommand);
                w.Str("productCode", v.ProductCode);
                w.Str("upgradeCode", v.UpgradeCode);
                LibraryJson.WriteRules(w, "detection", v.Detection);
                w.Str("intunewin", v.IntuneWin);
                w.Str("intuneAppId", v.IntuneAppId);
                w.Str("publishedUtc", LibraryJson.Utc(v.PublishedUtc));
                w.Str("sandbox", v.Sandbox);
                w.Str("notes", v.Notes);
                w.Str("wingetVersion", v.WingetVersion);
                w.Str("installerUrl", v.InstallerUrl);
                LibraryJson.WriteExtra(w, v.Extra);
                w.End();
            }
            w.End();
            LibraryJson.WriteExtra(w, a.Extra);
            w.End();
            return w.ToString();
        }

        static readonly string[] AppKeys =
        {
            "schema", "id", "revision", "name", "publisher", "description", "notes", "informationUrl", "icon", "createdUtc",
            "updatedUtc", "updatedBy", "wingetId", "intune", "template", "versions"
        };

        static readonly string[] VersionKeys =
        {
            "version", "addedUtc", "sourceFolder", "setupFile", "sha256", "installCommand", "uninstallCommand", "productCode",
            "upgradeCode", "detection", "intunewin", "intuneAppId", "publishedUtc", "sandbox", "notes", "wingetVersion", "installerUrl"
        };

        // Throws FormatException with a text for the user.
        public static LibraryApp ReadApp(string json)
        {
            Dictionary<string, object> d = Json.Parse(json) as Dictionary<string, object>;
            if (d == null) throw new FormatException("app.json is not a JSON object.");
            string schema = LibraryJson.Str(d, "schema");
            if (schema == null || !schema.StartsWith("packvice.app/", StringComparison.Ordinal)) throw new FormatException("app.json is not a PackVice app file.");
            if (!schema.StartsWith("packvice.app/1", StringComparison.Ordinal) || (schema.Length > "packvice.app/1".Length && char.IsDigit(schema["packvice.app/1".Length])))
                throw new FormatException("app.json was made by a newer PackVice (" + schema + ").");
            LibraryApp a = new LibraryApp();
            a.Id = LibraryJson.Str(d, "id");
            if (!ValidId(a.Id)) throw new FormatException("app.json has no valid id.");
            long? rev = Json.Long(Json.Get(d, "revision"));
            a.Revision = rev.HasValue && rev.Value >= 0 ? rev.Value : 0;
            a.Name = LibraryJson.Str(d, "name");
            a.Publisher = LibraryJson.Str(d, "publisher");
            a.Description = LibraryJson.Str(d, "description");
            a.Notes = LibraryJson.Str(d, "notes");
            a.InformationUrl = LibraryJson.Str(d, "informationUrl");
            a.Icon = LibraryJson.Str(d, "icon");
            a.CreatedUtc = LibraryJson.ParseUtc(LibraryJson.Str(d, "createdUtc"));
            a.UpdatedUtc = LibraryJson.ParseUtc(LibraryJson.Str(d, "updatedUtc"));
            a.UpdatedBy = LibraryJson.Str(d, "updatedBy");
            a.WingetId = LibraryJson.Str(d, "wingetId");
            Dictionary<string, object> intune = Json.Get(d, "intune") as Dictionary<string, object>;
            a.TenantId = LibraryJson.Str(intune, "tenantId");
            a.IntuneAppId = LibraryJson.Str(intune, "appId");
            a.Template = LibraryJson.ReadPackage(Json.Get(d, "template") as Dictionary<string, object>);
            List<object> vs = Json.Get(d, "versions") as List<object>;
            if (vs != null)
            {
                foreach (object o in vs)
                {
                    Dictionary<string, object> vd = o as Dictionary<string, object>;
                    if (vd == null) continue;
                    LibraryVersion v = new LibraryVersion();
                    v.Version = LibraryJson.Str(vd, "version") ?? "";
                    v.AddedUtc = LibraryJson.ParseUtc(LibraryJson.Str(vd, "addedUtc"));
                    v.SourceFolder = LibraryJson.Str(vd, "sourceFolder");
                    v.SetupFile = LibraryJson.Str(vd, "setupFile");
                    v.Sha256 = LibraryJson.Str(vd, "sha256");
                    v.InstallCommand = LibraryJson.Str(vd, "installCommand");
                    v.UninstallCommand = LibraryJson.Str(vd, "uninstallCommand");
                    v.ProductCode = LibraryJson.Str(vd, "productCode");
                    v.UpgradeCode = LibraryJson.Str(vd, "upgradeCode");
                    v.Detection = LibraryJson.ReadRules(Json.Get(vd, "detection"));
                    v.IntuneWin = LibraryJson.Str(vd, "intunewin");
                    v.IntuneAppId = LibraryJson.Str(vd, "intuneAppId");
                    v.PublishedUtc = LibraryJson.ParseUtc(LibraryJson.Str(vd, "publishedUtc"));
                    v.Sandbox = LibraryJson.Str(vd, "sandbox");
                    v.Notes = LibraryJson.Str(vd, "notes");
                    v.WingetVersion = LibraryJson.Str(vd, "wingetVersion");
                    v.InstallerUrl = LibraryJson.Str(vd, "installerUrl");
                    v.Extra = LibraryJson.Unknown(vd, VersionKeys);
                    a.Versions.Add(v);
                }
            }
            a.Extra = LibraryJson.Unknown(d, AppKeys);
            return a;
        }

        LibraryApp ReadFolder(string folder)
        {
            string file = Path.Combine(folder, "app.json");
            byte[] data = SafeIo.ReadLimited(file, MaxAppJson);
            LibraryApp a = ReadApp(new UTF8Encoding(false).GetString(data));
            a.FolderName = Path.GetFileName(folder);
            return a;
        }

        // ---------- list, load, save, delete ----------

        // Every app in the library, by name. An app.json that cannot be read is skipped and named in problems.
        public List<LibraryApp> List(List<string> problems)
        {
            List<LibraryApp> list = new List<LibraryApp>();
            if (!Directory.Exists(root)) return list;
            string[] dirs;
            try { dirs = Directory.GetDirectories(root); }
            catch (Exception ex)
            {
                if (problems != null) problems.Add("The library folder cannot be read. " + ex.Message);
                return list;
            }
            Array.Sort(dirs, StringComparer.OrdinalIgnoreCase);
            foreach (string dir in dirs)
            {
                string name = Path.GetFileName(dir);
                if (name.StartsWith(".", StringComparison.Ordinal)) continue;
                if (!File.Exists(Path.Combine(dir, "app.json"))) continue;
                try { list.Add(ReadFolder(dir)); }
                catch (Exception ex)
                {
                    if (problems != null) problems.Add(name + ": app.json cannot be read. " + ex.Message);
                }
            }
            list.Sort(delegate (LibraryApp a, LibraryApp b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return list;
        }

        string FindFolder(string id)
        {
            if (!ValidId(id) || !Directory.Exists(root)) return null;
            string tail = "-" + id.Substring(0, 6).ToLowerInvariant();
            foreach (string dir in Directory.GetDirectories(root))
            {
                string name = Path.GetFileName(dir);
                if (name.StartsWith(".", StringComparison.Ordinal) || !name.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) continue;
                if (IdIn(dir) == id) return dir;
            }
            foreach (string dir in Directory.GetDirectories(root))
            {
                if (Path.GetFileName(dir).StartsWith(".", StringComparison.Ordinal)) continue;
                if (IdIn(dir) == id) return dir;
            }
            return null;
        }

        string IdIn(string dir)
        {
            try
            {
                string f = Path.Combine(dir, "app.json");
                if (!File.Exists(f)) return null;
                Dictionary<string, object> d = Json.Parse(new UTF8Encoding(false).GetString(SafeIo.ReadLimited(f, MaxAppJson))) as Dictionary<string, object>;
                return LibraryJson.Str(d, "id");
            }
            catch (Exception) { return null; }
        }

        // The app, or null when there is none with this id. Throws LibraryException when its app.json is damaged.
        public LibraryApp Load(string id)
        {
            string dir = FindFolder(id);
            if (dir == null) return null;
            try { return ReadFolder(dir); }
            catch (Exception ex) { throw new LibraryException(Path.GetFileName(dir) + ": app.json cannot be read. " + ex.Message); }
        }

        public void Save(LibraryApp app)
        {
            Save(app, false);
        }

        // Writes app.json. Throws LibraryConflictException when the file on disk has another revision than the app was loaded with,
        // unless overwrite is true. The revision goes up by one.
        public void Save(LibraryApp app, bool overwrite)
        {
            if (app == null) throw new ArgumentNullException("app");
            if (string.IsNullOrEmpty(app.Id)) app.Id = NewId();
            if (!ValidId(app.Id)) throw new LibraryException("The app has no valid id.");
            if (string.IsNullOrEmpty(app.Name)) throw new LibraryException("The app needs a name.");
            string folder = FolderOf(app);
            Directory.CreateDirectory(folder);
            string file = Path.Combine(folder, "app.json");
            using (FileStream gate = OpenLock(folder))
            {
                long disk = -1;
                if (File.Exists(file))
                {
                    try
                    {
                        LibraryApp onDisk = ReadApp(new UTF8Encoding(false).GetString(SafeIo.ReadLimited(file, MaxAppJson)));
                        if (onDisk.Id != app.Id) throw new LibraryException("Another app is stored in the folder " + Path.GetFileName(folder) + ".");
                        disk = onDisk.Revision;
                    }
                    catch (LibraryException) { throw; }
                    catch (Exception ex)
                    {
                        throw new LibraryException("The app.json of " + Path.GetFileName(folder) + " cannot be read, so it was not changed. " + ex.Message);
                    }
                }
                if (disk >= 0 && !overwrite && disk != app.Revision) throw new LibraryConflictException(disk, app.Revision);
                long next = (disk >= 0 && overwrite ? disk : app.Revision) + 1;
                DateTime now = DateTime.UtcNow;
                if (app.CreatedUtc == DateTime.MinValue) app.CreatedUtc = now;
                long oldRevision = app.Revision;
                DateTime oldUpdated = app.UpdatedUtc;
                string oldBy = app.UpdatedBy;
                app.Revision = next;
                app.UpdatedUtc = now;
                app.UpdatedBy = Environment.UserName;
                try { SafeIo.WriteAtomic(file, WriteApp(app), new UTF8Encoding(false)); }
                catch (Exception)
                {
                    app.Revision = oldRevision;
                    app.UpdatedUtc = oldUpdated;
                    app.UpdatedBy = oldBy;
                    throw;
                }
                app.FolderName = Path.GetFileName(folder);
            }
        }

        // A short lock on the app folder, so two PCs saving at the same moment do not both pass the revision check.
        static FileStream OpenLock(string folder)
        {
            string path = Path.Combine(folder, "app.lock");
            for (int i = 0; i < 30; i++)
            {
                try { return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
                catch (IOException) { Thread.Sleep(100); }
            }
            throw new LibraryException("Someone else is saving this app right now. Try again in a moment.");
        }

        // Moves the app folder to <root>\.deleted\. Nothing is lost for good.
        public void Delete(string id)
        {
            string dir = FindFolder(id);
            if (dir == null) return;
            string bin = Path.Combine(root, ".deleted");
            Directory.CreateDirectory(bin);
            string stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
            string target = Path.Combine(bin, Path.GetFileName(dir) + "-" + stamp);
            int n = 1;
            while (Directory.Exists(target)) target = Path.Combine(bin, Path.GetFileName(dir) + "-" + stamp + "-" + (n++).ToString(CultureInfo.InvariantCulture));
            Directory.Move(dir, target);
        }

        // ---------- icon and builds ----------

        // Copies an image into the app folder as icon.<ext> and sets app.Icon. Call Save afterwards.
        public void SetIcon(LibraryApp app, string imageFile)
        {
            string ext = Path.GetExtension(imageFile ?? "").ToLowerInvariant();
            if (ext != ".png" && ext != ".jpg" && ext != ".jpeg" && ext != ".bmp" && ext != ".ico") throw new LibraryException("The icon must be a PNG, JPG, BMP or ICO file.");
            string folder = FolderOf(app);
            Directory.CreateDirectory(folder);
            string name = "icon" + ext;
            File.Copy(imageFile, Path.Combine(folder, name), true);
            app.Icon = name;
        }

        // The folder for the kept build of a version: <app folder>\builds\<version>.
        public string BuildsFolder(LibraryApp app, string version)
        {
            return Path.Combine(Path.Combine(FolderOf(app), "builds"), SafeName(version));
        }

        // Copies a .intunewin into builds\<version>\ and sets the version's IntuneWin. Call Save afterwards.
        public void KeepBuild(LibraryApp app, LibraryVersion v, string intunewinFile)
        {
            string dir = BuildsFolder(app, v.Version);
            Directory.CreateDirectory(dir);
            string name = Path.GetFileName(intunewinFile);
            File.Copy(intunewinFile, Path.Combine(dir, name), true);
            v.IntuneWin = "builds\\" + SafeName(v.Version) + "\\" + name;
        }

        static string SafeName(string s)
        {
            StringBuilder b = new StringBuilder();
            char[] bad = Path.GetInvalidFileNameChars();
            foreach (char c in s ?? "")
                b.Append(c == '/' || c == '\\' || c == ':' || Array.IndexOf(bad, c) >= 0 ? '_' : c);
            string r = b.ToString().Trim().TrimStart('.');
            return r.Length == 0 ? "version" : r;
        }

        // ---------- export and import ----------

        // Writes the app folder as a zip with the extension .pvapp. Returns the file.
        public string Export(string id, string pvappFile)
        {
            string dir = FindFolder(id);
            if (dir == null) throw new LibraryException("The app is not in the library.");
            string tmp = pvappFile + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            try
            {
                using (FileStream fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                using (ZipArchive zip = new ZipArchive(fs, ZipArchiveMode.Create))
                {
                    string prefix = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
                    {
                        string n = Path.GetFileName(f);
                        if (n.EndsWith(".lock", StringComparison.OrdinalIgnoreCase) || n.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                        string full = Path.GetFullPath(f);
                        if (!full.StartsWith(prefix, StringComparison.Ordinal)) continue;
                        string entryName = full.Substring(prefix.Length).Replace(Path.DirectorySeparatorChar, '/');
                        ZipArchiveEntry e = zip.CreateEntry(entryName, CompressionLevel.Optimal);
                        using (Stream es = e.Open())
                        using (FileStream src = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                            src.CopyTo(es);
                    }
                }
                SafeIo.Commit(tmp, pvappFile);
            }
            catch (Exception)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
                throw;
            }
            return pvappFile;
        }

        // Adds an exported app to the library. An app with the same id that is already here is not touched: the import
        // becomes a second app with a new id.
        public LibraryApp Import(string pvappFile)
        {
            if (!File.Exists(pvappFile)) throw new LibraryException("The file is not there.");
            Directory.CreateDirectory(root);
            string temp = Path.Combine(root, ".import-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            bool moved = false;
            try
            {
                Unpack(pvappFile, temp);
                string file = Path.Combine(temp, "app.json");
                if (!File.Exists(file)) throw new LibraryException("The file is not a PackVice app. It has no app.json.");
                LibraryApp app;
                try { app = ReadApp(new UTF8Encoding(false).GetString(SafeIo.ReadLimited(file, MaxAppJson))); }
                catch (FormatException ex) { throw new LibraryException("The file is not a usable PackVice app. " + ex.Message); }
                bool newId = FindFolder(app.Id) != null;
                if (newId) app.Id = NewId();
                string name = FolderNameFor(app.Name, app.Id);
                string target = Path.Combine(root, name);
                int n = 2;
                while (Directory.Exists(target)) target = Path.Combine(root, name + "-" + (n++).ToString(CultureInfo.InvariantCulture));
                Directory.Move(temp, target);
                moved = true;
                app.FolderName = Path.GetFileName(target);
                if (newId) SafeIo.WriteAtomic(Path.Combine(target, "app.json"), WriteApp(app), new UTF8Encoding(false));
                return app;
            }
            finally
            {
                if (!moved)
                {
                    try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch (Exception) { }
                }
            }
        }

        static void Unpack(string zipFile, string target)
        {
            Directory.CreateDirectory(target);
            string prefix = Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            using (FileStream fs = new FileStream(zipFile, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (ZipArchive zip = new ZipArchive(fs, ZipArchiveMode.Read))
            {
                if (zip.Entries.Count > MaxEntries) throw new LibraryException("The file has too many files in it.");
                long total = 0;
                foreach (ZipArchiveEntry e in zip.Entries) total += e.Length;
                if (total > MaxUnpacked) throw new LibraryException("The file is too large to unpack.");
                long budget = MaxUnpacked;
                byte[] buf = new byte[81920];
                foreach (ZipArchiveEntry e in zip.Entries)
                {
                    string name = e.FullName.Replace('\\', '/');
                    if (name.EndsWith("/", StringComparison.Ordinal)) continue;
                    bool bad = name.StartsWith("/", StringComparison.Ordinal) || name.IndexOf(':') >= 0;
                    foreach (string seg in name.Split('/'))
                        if (seg.Length == 0 || seg == "." || seg == "..") bad = true;
                    if (bad) throw new LibraryException("The file holds a path that is not allowed: " + e.FullName);
                    string dest = Path.GetFullPath(Path.Combine(target, name.Replace('/', Path.DirectorySeparatorChar)));
                    if (!dest.StartsWith(prefix, StringComparison.Ordinal)) throw new LibraryException("The file holds a path that is not allowed: " + e.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    using (Stream src = e.Open())
                    using (FileStream dst = new FileStream(dest, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        int n;
                        while ((n = src.Read(buf, 0, buf.Length)) > 0)
                        {
                            budget -= n;
                            if (budget < 0) throw new LibraryException("The file is too large to unpack.");
                            dst.Write(buf, 0, n);
                        }
                    }
                }
            }
        }

        // ---------- packages ----------

        // The package of one version, for the pages that take an AppPackage.
        public AppPackage ToPackage(LibraryApp app, LibraryVersion v)
        {
            return PackageFor(app, v, FolderOf(app));
        }

        // folder: the app folder (to find the kept build and the icon), or null.
        public static AppPackage PackageFor(LibraryApp app, LibraryVersion v, string folder)
        {
            AppPackage p = (app.Template ?? new AppPackage()).Clone();
            p.Detection = new List<AppRule>();
            p.Name = app.Name;
            p.Publisher = app.Publisher;
            p.Description = app.Description;
            p.Notes = app.Notes;
            p.InformationUrl = app.InformationUrl;
            p.WingetId = app.WingetId;
            p.LibraryAppId = app.Id;
            p.TenantId = app.TenantId;
            p.IntuneAppId = app.IntuneAppId;
            if (!string.IsNullOrEmpty(app.Icon) && folder != null && app.Icon.IndexOfAny(new char[] { '/', '\\' }) < 0)
            {
                string icon = Path.Combine(folder, app.Icon);
                if (File.Exists(icon)) p.IconPath = icon;
            }
            if (v == null) return p;
            p.Version = v.Version;
            p.SourceFolder = v.SourceFolder;
            p.SetupFile = v.SetupFile;
            p.InstallerSha256 = v.Sha256;
            p.InstallCommand = v.InstallCommand;
            p.UninstallCommand = v.UninstallCommand;
            p.ProductCode = v.ProductCode;
            p.UpgradeCode = v.UpgradeCode;
            p.IsMsi = !string.IsNullOrEmpty(v.SetupFile) && v.SetupFile.EndsWith(".msi", StringComparison.OrdinalIgnoreCase);
            foreach (AppRule r in v.Detection) p.Detection.Add(r.Clone());
            p.WingetVersion = v.WingetVersion;
            p.InstallerUrl = v.InstallerUrl;
            if (!string.IsNullOrEmpty(v.IntuneAppId)) p.IntuneAppId = v.IntuneAppId;
            if (!string.IsNullOrEmpty(v.IntuneWin))
            {
                string w = v.IntuneWin.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
                // Only a file inside the app folder counts. A path from an imported app.json that points elsewhere is ignored.
                if (folder != null)
                {
                    try
                    {
                        string root = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                        string full = Path.GetFullPath(Path.IsPathRooted(w) ? w : Path.Combine(folder, w));
                        if (full.StartsWith(root, StringComparison.OrdinalIgnoreCase)) p.IntuneWinPath = full;
                    }
                    catch (Exception) { }
                }
            }
            return p;
        }

        // The part of a package that every version shares.
        public static AppPackage TemplateOf(AppPackage p)
        {
            AppPackage t = new AppPackage();
            t.Context = p.Context;
            t.Restart = p.Restart;
            t.MaxRunMinutes = p.MaxRunMinutes;
            t.AllowAvailableUninstall = p.AllowAvailableUninstall;
            t.ReturnCodes = new List<ReturnCode>();
            foreach (ReturnCode c in p.ReturnCodes) t.ReturnCodes.Add(new ReturnCode(c.Code, c.Kind));
            foreach (AppRule r in p.Requirements) t.Requirements.Add(r.Clone());
            t.Architectures = p.Architectures;
            t.MinimumWindows = p.MinimumWindows;
            foreach (AppAssignment a in p.Assignments) t.Assignments.Add(a.Clone());
            return t;
        }

        // A version entry from a package. The hash is of the setup file when it is there.
        public static LibraryVersion VersionFromPackage(AppPackage p)
        {
            return VersionFromPackage(p, true);
        }

        // hashSetup false skips reading the setup file (the caller hashes it later, off the UI thread).
        public static LibraryVersion VersionFromPackage(AppPackage p, bool hashSetup)
        {
            LibraryVersion v = new LibraryVersion();
            v.Version = p.Version ?? "";
            v.AddedUtc = DateTime.UtcNow;
            v.SourceFolder = p.SourceFolder;
            v.SetupFile = p.SetupFile;
            v.Sha256 = null;
            string setup = p.SetupPath;
            if (hashSetup && setup != null && File.Exists(setup)) v.Sha256 = HashFile(setup);
            if (v.Sha256 == null) v.Sha256 = p.InstallerSha256;
            v.InstallCommand = p.InstallCommand;
            v.UninstallCommand = p.UninstallCommand;
            v.ProductCode = p.ProductCode;
            v.UpgradeCode = p.UpgradeCode;
            foreach (AppRule r in p.Detection) v.Detection.Add(r.Clone());
            v.IntuneWin = p.IntuneWinPath;
            v.IntuneAppId = p.IntuneAppId;
            v.WingetVersion = p.WingetVersion;
            v.InstallerUrl = p.InstallerUrl;
            return v;
        }

        public static string HashFile(string file)
        {
            try
            {
                using (FileStream fs = File.OpenRead(file))
                using (SHA256 sha = SHA256.Create())
                {
                    StringBuilder b = new StringBuilder();
                    foreach (byte x in sha.ComputeHash(fs)) b.Append(x.ToString("X2", CultureInfo.InvariantCulture));
                    return b.ToString();
                }
            }
            catch (Exception) { return null; }
        }

        // A new app (revision 0, not saved yet) from a package. Its first version is the package's version.
        public LibraryApp FromPackage(AppPackage p)
        {
            return FromPackage(p, true);
        }

        public LibraryApp FromPackage(AppPackage p, bool hashSetup)
        {
            LibraryApp a = new LibraryApp();
            a.Id = NewId();
            a.Name = string.IsNullOrEmpty(p.Name) ? "Untitled app" : p.Name;
            a.Publisher = p.Publisher;
            a.Description = p.Description;
            a.Notes = p.Notes;
            a.InformationUrl = p.InformationUrl;
            a.WingetId = p.WingetId;
            a.TenantId = p.TenantId;
            a.IntuneAppId = p.IntuneAppId;
            a.CreatedUtc = DateTime.UtcNow;
            a.Template = TemplateOf(p);
            a.Versions.Add(VersionFromPackage(p, hashSetup));
            a.FolderName = FolderNameFor(a.Name, a.Id);
            return a;
        }

        // Adds the package as a version of the app. A version with the same number is replaced; its publish info stays
        // when the setup file is the same. Call Save afterwards.
        public LibraryVersion AddVersion(LibraryApp app, AppPackage p)
        {
            LibraryVersion nv = VersionFromPackage(p);
            LibraryVersion old = app.Find(nv.Version);
            if (old != null)
            {
                nv.AddedUtc = old.AddedUtc;
                bool same = !string.IsNullOrEmpty(nv.Sha256) && string.Equals(nv.Sha256, old.Sha256, StringComparison.OrdinalIgnoreCase);
                if (same)
                {
                    nv.IntuneAppId = old.IntuneAppId;
                    nv.PublishedUtc = old.PublishedUtc;
                    nv.Sandbox = old.Sandbox;
                    if (string.IsNullOrEmpty(nv.IntuneWin)) nv.IntuneWin = old.IntuneWin;
                }
                nv.Notes = old.Notes;
                app.Versions[app.Versions.IndexOf(old)] = nv;
            }
            else app.Versions.Add(nv);
            if (string.IsNullOrEmpty(app.WingetId)) app.WingetId = p.WingetId;
            return nv;
        }
    }

    // Start-up hook (StartupHooks in Ui.Registry.cs): records published apps in the library.
    public static class LibraryHooks
    {
        static bool subscribed;

        // Tests replace it to point at a temporary library. The default is the library folder of the user.
        public static Func<LibraryStore> StoreFactory = delegate () { return new LibraryStore(LibraryStore.ResolveRoot()); };

        public static void Init()
        {
            if (subscribed) return;
            subscribed = true;
            AppEvents.Published += OnPublished;
        }

        static void OnPublished(PublishResult r)
        {
            try { Record(r); }
            catch (Exception) { }
        }

        // Writes the Intune app id, the tenant and the time to the version of the library app that was published.
        // False when the package is not from the library or the version is not there.
        public static bool Record(PublishResult r)
        {
            if (r == null || r.Package == null || string.IsNullOrEmpty(r.Package.LibraryAppId) || string.IsNullOrEmpty(r.AppId)) return false;
            Func<LibraryStore> make = StoreFactory;
            if (make == null) return false;
            LibraryStore store = make();
            for (int attempt = 0; attempt < 4; attempt++)
            {
                LibraryApp app = store.Load(r.Package.LibraryAppId);
                if (app == null) return false;
                LibraryVersion v = app.Find(r.Package.Version);
                if (v == null) return false;
                v.IntuneAppId = r.AppId;
                v.PublishedUtc = r.Utc == DateTime.MinValue ? DateTime.UtcNow : r.Utc.ToUniversalTime();
                if (!string.IsNullOrEmpty(r.TenantId)) app.TenantId = r.TenantId;
                app.IntuneAppId = r.AppId;
                try
                {
                    store.Save(app);
                    return true;
                }
                catch (LibraryConflictException) { }
            }
            return false;
        }
    }
}
