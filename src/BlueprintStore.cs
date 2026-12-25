namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // The blueprints: one .pvblueprint file each. The folder comes from the policy BlueprintFolder, else it is the
    // Blueprints folder of a library that was moved (so a team shares both), else %APPDATA%\PackVice\Blueprints.
    public sealed class BlueprintStore
    {
        public const string Extension = ".pvblueprint";
        const long MaxFile = 1024 * 1024;

        readonly string folder;

        public BlueprintStore(string folder)
        {
            if (string.IsNullOrEmpty(folder)) throw new ArgumentNullException("folder");
            this.folder = folder;
        }

        public string Folder { get { return folder; } }

        public static string ResolveFolder()
        {
            string p = Policy.Text(PolicyNames.BlueprintFolder);
            if (!string.IsNullOrEmpty(p)) return p;
            string library = LibraryStore.ResolveRoot();
            if (!string.Equals(library, LibraryStore.DefaultRoot(), StringComparison.OrdinalIgnoreCase)) return Path.Combine(library, "Blueprints");
            return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PackVice"), "Blueprints");
        }

        public static BlueprintStore Default()
        {
            return new BlueprintStore(ResolveFolder());
        }

        // Every blueprint, by name. A file that cannot be read is skipped and named in problems.
        public List<Blueprint> List(List<string> problems)
        {
            List<Blueprint> list = new List<Blueprint>();
            try
            {
                if (!Directory.Exists(folder)) return list;
                string[] files = Directory.GetFiles(folder, "*" + Extension);
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (string f in files)
                {
                    try
                    {
                        Blueprint b = ReadFile(f);
                        if (Find(list, b.Id) == null) list.Add(b);
                    }
                    catch (Exception ex)
                    {
                        if (problems != null) problems.Add(Path.GetFileName(f) + " cannot be read. " + ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                if (problems != null) problems.Add("The blueprint folder cannot be read. " + ex.Message);
            }
            list.Sort(delegate (Blueprint a, Blueprint b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return list;
        }

        public static Blueprint ReadFile(string file)
        {
            Blueprint b = BlueprintJson.Read(Encoding.UTF8.GetString(SafeIo.ReadLimited(file, MaxFile)));
            if (!ValidId(b.Id)) b.Id = IdFromName(b.Name);
            return b;
        }

        public static Blueprint Find(IList<Blueprint> list, string id)
        {
            foreach (Blueprint b in list) if (string.Equals(b.Id, id, StringComparison.OrdinalIgnoreCase)) return b;
            return null;
        }

        public static Blueprint FindName(IList<Blueprint> list, string name)
        {
            foreach (Blueprint b in list) if (string.Equals(b.Name, (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) return b;
            return null;
        }

        // The name that the policy Blueprint forces, or null.
        public static string ForcedName
        {
            get { return Policy.Text(PolicyNames.Blueprint); }
        }

        // The blueprint to choose first: the forced one, else the default one. Null when there is none, also when the
        // forced one is not in the list.
        public static Blueprint Active(IList<Blueprint> list)
        {
            string forced = ForcedName;
            if (forced != null) return FindName(list, forced);
            return Find(list, Settings.Get(PrefKeys.ActiveBlueprint));
        }

        static bool ValidId(string id)
        {
            if (string.IsNullOrEmpty(id) || id.Length > 64) return false;
            foreach (char c in id) if (!(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'z') && !(c >= 'A' && c <= 'Z') && c != '-') return false;
            return true;
        }

        static string IdFromName(string name)
        {
            return LibraryStore.Slug(name);
        }

        string FileOf(Blueprint b)
        {
            string tail = b.Id.Length > 6 ? b.Id.Substring(0, 6) : b.Id;
            return Path.Combine(folder, LibraryStore.Slug(b.Name) + "-" + tail + Extension);
        }

        List<string> FilesOf(string id)
        {
            List<string> found = new List<string>();
            if (!Directory.Exists(folder)) return found;
            foreach (string f in Directory.GetFiles(folder, "*" + Extension))
            {
                try { if (string.Equals(ReadFile(f).Id, id, StringComparison.OrdinalIgnoreCase)) found.Add(f); }
                catch (Exception) { }
            }
            return found;
        }

        // Writes the blueprint. Two blueprints cannot have the same name: the policy picks one by its name.
        public void Save(Blueprint b)
        {
            if (b == null) throw new ArgumentNullException("b");
            if (string.IsNullOrWhiteSpace(b.Name)) throw new ArgumentException("The blueprint needs a name.");
            b.Name = b.Name.Trim();
            if (!ValidId(b.Id)) b.Id = Guid.NewGuid().ToString("N");
            Blueprint other = FindName(List(null), b.Name);
            if (other != null && !string.Equals(other.Id, b.Id, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("There is already a blueprint called " + b.Name + ". Choose another name.");
            Directory.CreateDirectory(folder);
            List<string> old = FilesOf(b.Id);
            string file = FileOf(b);
            SafeIo.WriteAtomic(file, BlueprintJson.Write(b), new UTF8Encoding(false));
            foreach (string f in old) if (!string.Equals(f, file, StringComparison.OrdinalIgnoreCase)) File.Delete(f);
        }

        public void Delete(string id)
        {
            foreach (string f in FilesOf(id)) File.Delete(f);
        }

        // A copy under a new name, not saved yet.
        public Blueprint Duplicate(Blueprint b)
        {
            Blueprint copy = BlueprintJson.Read(BlueprintJson.Write(b));
            copy.Id = Guid.NewGuid().ToString("N");
            copy.Name = FreeName(b.Name);
            return copy;
        }

        string FreeName(string name)
        {
            List<Blueprint> list = List(null);
            string free = name;
            for (int n = 2; FindName(list, free) != null; n++) free = name + " (" + n.ToString(CultureInfo.InvariantCulture) + ")";
            return free;
        }

        // Adds a .pvblueprint file. One that is already here is not replaced: the import gets a new id and name.
        public Blueprint Import(string file)
        {
            Blueprint b = ReadFile(file);
            if (Find(List(null), b.Id) != null) b.Id = Guid.NewGuid().ToString("N");
            b.Name = FreeName(b.Name.Trim());
            Save(b);
            return b;
        }

        public static void Export(Blueprint b, string file)
        {
            SafeIo.WriteAtomic(file, BlueprintJson.Write(b), new UTF8Encoding(false));
        }

        // Keeps with a library app which blueprint it was made with, for its documentation. Never throws.
        public static void Remember(LibraryStore library, string appId, string blueprintId)
        {
            if (library == null || string.IsNullOrEmpty(appId) || string.IsNullOrEmpty(blueprintId)) return;
            try
            {
                LibraryApp app = library.Load(appId);
                if (app == null) return;
                object now;
                if (app.Extra != null && app.Extra.TryGetValue(Blueprint.ExtraKey, out now) && blueprintId.Equals(now)) return;
                if (app.Extra == null) app.Extra = new Dictionary<string, object>();
                app.Extra[Blueprint.ExtraKey] = blueprintId;
                library.Save(app);
            }
            catch (Exception) { }
        }
    }
}
