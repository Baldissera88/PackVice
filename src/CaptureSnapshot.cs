namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Text;
    using System.Threading;
    using Microsoft.Win32;

    // One file or folder in a folder that the snapshot reads.
    public sealed class ScanEntry
    {
        public string Name;
        public bool IsFolder;
        // A junction or symbolic link: not followed.
        public bool IsLink;
        public long Size, ModifiedTicks;
    }

    // Reads folders. Tests use a fake.
    public interface IFileScan
    {
        // The files and folders directly in a folder, or null when it is not there. Throws when it cannot be read.
        IList<ScanEntry> List(string folder);
    }

    // A registry reader that also knows which text values are REG_EXPAND_SZ.
    public interface IRegExpandNames
    {
        ICollection<string> ExpandNames(RegHive hive, string path, bool view32);
    }

    public sealed class LocalFileScan : IFileScan
    {
        public IList<ScanEntry> List(string folder)
        {
            DirectoryInfo d = new DirectoryInfo(folder);
            if (!d.Exists) return null;
            List<ScanEntry> list = new List<ScanEntry>();
            foreach (FileSystemInfo i in d.GetFileSystemInfos())
            {
                try
                {
                    ScanEntry e = new ScanEntry();
                    e.Name = i.Name;
                    e.IsLink = (i.Attributes & FileAttributes.ReparsePoint) != 0;
                    FileInfo f = i as FileInfo;
                    e.IsFolder = f == null;
                    if (f != null)
                    {
                        e.Size = f.Length;
                        e.ModifiedTicks = f.LastWriteTimeUtc.Ticks;
                    }
                    list.Add(e);
                }
                // A file that went away meanwhile.
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return list;
        }
    }

    // The registry of this PC with the kinds of the text values. Windows only.
    public sealed class CaptureRegReader : IRegReader, IRegExpandNames
    {
        readonly LocalRegReader inner = new LocalRegReader();

        public string Computer { get { return null; } }
        public string[] SubKeys(RegHive hive, string path, bool view32) { return inner.SubKeys(hive, path, view32); }
        public Dictionary<string, object> Values(RegHive hive, string path, bool view32) { return inner.Values(hive, path, view32); }

        public ICollection<string> ExpandNames(RegHive hive, string path, bool view32)
        {
            List<string> names = new List<string>();
            try
            {
                using (RegistryKey root = RegistryKey.OpenBaseKey(RegPaths.Native(hive), view32 ? RegistryView.Registry32 : RegistryView.Registry64))
                using (RegistryKey k = root.OpenSubKey(path))
                {
                    if (k == null) return names;
                    foreach (string n in k.GetValueNames())
                        if (k.GetValueKind(n) == RegistryValueKind.ExpandString) names.Add(n);
                }
            }
            catch (Exception) { }
            return names;
        }

        public void Dispose() { }
    }

    public struct SnapshotFile
    {
        public long Size, ModifiedTicks;
    }

    public sealed class SnapshotKey
    {
        // "HKLM" or "HKCU"
        public string Root;
        public bool View32;
        public string Path;
        public bool HasSubKeys;
        public Dictionary<string, object> Values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        // The names of the REG_EXPAND_SZ values.
        public HashSet<string> Expand = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static string Id(string root, bool view32, string path)
        {
            return root + "|" + (view32 ? "1" : "0") + "|" + path;
        }
    }

    // The files and registry of a PC at one moment, and the file format of it (.pvsnap).
    public sealed class CaptureSnapshot
    {
        const string Magic = "PVSNAP1";

        public bool Is64Bit;
        public Dictionary<string, string> Roots = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, SnapshotFile> Files = new Dictionary<string, SnapshotFile>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, SnapshotKey> Keys = new Dictionary<string, SnapshotKey>(StringComparer.OrdinalIgnoreCase);
        public List<string> Problems = new List<string>();

        // The folders whose files are read. A folder under another one is read once, as itself.
        static readonly string[] ScanRoots = { "ProgramFiles64", "ProgramFiles", "CommonFiles64", "CommonFiles", "CommonAppData", "ProgramMenu",
            "Desktop", "System64", "System", "UserProfile" };

        public static CaptureSnapshot Take(IFileScan files, IRegReader reg, Dictionary<string, string> roots, bool is64Bit, CancellationToken cancel)
        {
            CaptureSnapshot s = new CaptureSnapshot();
            s.Is64Bit = is64Bit;
            foreach (KeyValuePair<string, string> r in roots) s.Roots[r.Key] = r.Value.TrimEnd('\\', '/');
            HashSet<string> done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in ScanRoots)
            {
                string root;
                if (s.Roots.TryGetValue(name, out root)) s.ScanFolder(files, root, done, 0, cancel);
            }
            if (reg != null)
            {
                s.ScanKey(reg, RegHive.LocalMachine, "HKLM", "SOFTWARE", false, 0, cancel);
                if (is64Bit) s.ScanKey(reg, RegHive.LocalMachine, "HKLM", "SOFTWARE", true, 0, cancel);
                s.ScanKey(reg, RegHive.LocalMachine, "HKLM", @"SYSTEM\CurrentControlSet\Services", false, 0, cancel);
                s.ScanKey(reg, RegHive.CurrentUser, "HKCU", "Software", false, 0, cancel);
            }
            return s;
        }

        static string Join(string folder, string name)
        {
            return folder + (folder.IndexOf('\\') >= 0 || folder.EndsWith(":", StringComparison.Ordinal) ? "\\" : "/") + name;
        }

        void ScanFolder(IFileScan scan, string folder, HashSet<string> done, int depth, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (depth > 40 || !done.Add(folder)) return;
            IList<ScanEntry> entries;
            try { entries = scan.List(folder); }
            catch (Exception ex)
            {
                Problem("Not read: " + folder + " (" + ex.Message + ")");
                return;
            }
            if (entries == null) return;
            foreach (ScanEntry e in entries)
            {
                string path = Join(folder, e.Name);
                if (e.IsFolder)
                {
                    if (!e.IsLink) ScanFolder(scan, path, done, depth + 1, cancel);
                    continue;
                }
                SnapshotFile f = new SnapshotFile();
                f.Size = e.Size;
                f.ModifiedTicks = e.ModifiedTicks;
                Files[path] = f;
            }
        }

        void ScanKey(IRegReader reg, RegHive hive, string root, string path, bool view32, int depth, CancellationToken cancel)
        {
            cancel.ThrowIfCancellationRequested();
            if (depth > 40) return;
            string[] subs;
            Dictionary<string, object> values;
            try
            {
                subs = reg.SubKeys(hive, path, view32);
                values = reg.Values(hive, path, view32);
            }
            catch (Exception ex)
            {
                Problem("Not read: " + root + "\\" + path + " (" + ex.Message + ")");
                return;
            }
            if (values == null) return;
            SnapshotKey k = new SnapshotKey();
            k.Root = root;
            k.View32 = view32;
            k.Path = path;
            foreach (KeyValuePair<string, object> v in values) if (v.Value != null) k.Values[v.Key] = v.Value;
            IRegExpandNames kinds = reg as IRegExpandNames;
            if (kinds != null && k.Values.Count > 0)
                foreach (string n in kinds.ExpandNames(hive, path, view32)) k.Expand.Add(n);
            Keys[SnapshotKey.Id(root, view32, path)] = k;
            if (subs == null) return;
            foreach (string sub in subs)
            {
                // The 32-bit keys have their own walk.
                if (depth == 0 && string.Equals(path, "SOFTWARE", StringComparison.OrdinalIgnoreCase) && string.Equals(sub, "WOW6432Node", StringComparison.OrdinalIgnoreCase)) continue;
                k.HasSubKeys = true;
                ScanKey(reg, hive, root, path + "\\" + sub, view32, depth + 1, cancel);
            }
        }

        void Problem(string text)
        {
            if (Problems.Count < 200) Problems.Add(text);
        }

        // ---------- the file ----------

        public void Save(string path)
        {
            using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (GZipStream gz = new GZipStream(fs, CompressionLevel.Fastest))
            using (BinaryWriter w = new BinaryWriter(gz, new UTF8Encoding(false)))
            {
                w.Write(Magic);
                w.Write(Is64Bit);
                w.Write(Roots.Count);
                foreach (KeyValuePair<string, string> r in Roots) { w.Write(r.Key); w.Write(r.Value); }
                w.Write(Files.Count);
                foreach (KeyValuePair<string, SnapshotFile> f in Files) { w.Write(f.Key); w.Write(f.Value.Size); w.Write(f.Value.ModifiedTicks); }
                w.Write(Keys.Count);
                foreach (SnapshotKey k in Keys.Values)
                {
                    w.Write(k.Root);
                    w.Write(k.View32);
                    w.Write(k.Path);
                    w.Write(k.HasSubKeys);
                    w.Write(k.Values.Count);
                    foreach (KeyValuePair<string, object> v in k.Values)
                    {
                        w.Write(v.Key);
                        w.Write(k.Expand.Contains(v.Key));
                        WriteValue(w, v.Value);
                    }
                }
                w.Write(Problems.Count);
                foreach (string p in Problems) w.Write(p);
            }
        }

        static void WriteValue(BinaryWriter w, object v)
        {
            string[] multi = v as string[];
            byte[] bytes = v as byte[];
            if (v is int) { w.Write((byte)1); w.Write((int)v); }
            else if (v is long) { w.Write((byte)2); w.Write((long)v); }
            else if (multi != null)
            {
                w.Write((byte)3);
                w.Write(multi.Length);
                foreach (string s in multi) w.Write(s ?? "");
            }
            else if (bytes != null) { w.Write((byte)4); w.Write(bytes.Length); w.Write(bytes); }
            else { w.Write((byte)0); w.Write(Convert.ToString(v)); }
        }

        static object ReadValue(BinaryReader r)
        {
            byte tag = r.ReadByte();
            if (tag == 1) return r.ReadInt32();
            if (tag == 2) return r.ReadInt64();
            if (tag == 3)
            {
                string[] multi = new string[r.ReadInt32()];
                for (int i = 0; i < multi.Length; i++) multi[i] = r.ReadString();
                return multi;
            }
            if (tag == 4) return r.ReadBytes(r.ReadInt32());
            return r.ReadString();
        }

        public static CaptureSnapshot Load(string path)
        {
            try
            {
                using (FileStream fs = File.OpenRead(path))
                using (GZipStream gz = new GZipStream(fs, CompressionMode.Decompress))
                using (BinaryReader r = new BinaryReader(gz, Encoding.UTF8))
                {
                    if (r.ReadString() != Magic) throw new InvalidDataException("This is not a PackVice snapshot.");
                    CaptureSnapshot s = new CaptureSnapshot();
                    s.Is64Bit = r.ReadBoolean();
                    for (int i = r.ReadInt32(); i > 0; i--) { string k = r.ReadString(); s.Roots[k] = r.ReadString(); }
                    for (int i = r.ReadInt32(); i > 0; i--)
                    {
                        string name = r.ReadString();
                        SnapshotFile f = new SnapshotFile();
                        f.Size = r.ReadInt64();
                        f.ModifiedTicks = r.ReadInt64();
                        s.Files[name] = f;
                    }
                    for (int i = r.ReadInt32(); i > 0; i--)
                    {
                        SnapshotKey k = new SnapshotKey();
                        k.Root = r.ReadString();
                        k.View32 = r.ReadBoolean();
                        k.Path = r.ReadString();
                        k.HasSubKeys = r.ReadBoolean();
                        for (int n = r.ReadInt32(); n > 0; n--)
                        {
                            string name = r.ReadString();
                            if (r.ReadBoolean()) k.Expand.Add(name);
                            k.Values[name] = ReadValue(r);
                        }
                        s.Keys[SnapshotKey.Id(k.Root, k.View32, k.Path)] = k;
                    }
                    for (int i = r.ReadInt32(); i > 0; i--) s.Problems.Add(r.ReadString());
                    return s;
                }
            }
            catch (EndOfStreamException) { throw new InvalidDataException("The snapshot file is cut off."); }
        }
    }
}
