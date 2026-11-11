using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PackVice
{
    public class VersionFields
    {
        public string FileVersion = "1.0.0.0";
        public string ProductVersion = "1.0.0.0";
        public string CompanyName, FileDescription, ProductName, LegalCopyright, OriginalFilename, InternalName, Comments, LegalTrademarks;
        public bool IsDll;

        public static VersionFields FromFile(string path)
        {
            VersionFields v = new VersionFields();
            v.IsDll = path.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
            try
            {
                FileVersionInfo i = FileVersionInfo.GetVersionInfo(path);
                v.FileVersion = i.FileMajorPart + "." + i.FileMinorPart + "." + i.FileBuildPart + "." + i.FilePrivatePart;
                v.ProductVersion = string.IsNullOrEmpty(i.ProductVersion) ? v.FileVersion : i.ProductVersion;
                v.CompanyName = i.CompanyName;
                v.FileDescription = i.FileDescription;
                v.ProductName = i.ProductName;
                v.LegalCopyright = i.LegalCopyright;
                v.OriginalFilename = i.OriginalFilename;
                v.InternalName = i.InternalName;
                v.Comments = i.Comments;
                v.LegalTrademarks = i.LegalTrademarks;
            }
            catch { }
            return v;
        }
    }

    public static class ExeResources
    {
        // ---- VS_VERSIONINFO ----

        class Node
        {
            public string Key;
            public byte[] Value;
            public int ValueLength;   // in WORDs for text, bytes for binary
            public ushort Type;       // 1 text, 0 binary
            public List<Node> Children = new List<Node>();
        }

        static Node Text(string key, string value)
        {
            Node n = new Node();
            n.Key = key;
            n.Type = 1;
            n.Value = Encoding.Unicode.GetBytes((value ?? "") + "\0");
            n.ValueLength = (value ?? "").Length + 1;
            return n;
        }

        static void Pad(MemoryStream ms)
        {
            while (ms.Length % 4 != 0) ms.WriteByte(0);
        }

        static byte[] Serialize(Node n)
        {
            MemoryStream ms = new MemoryStream();
            BinaryWriter w = new BinaryWriter(ms);
            w.Write((ushort)0);
            w.Write((ushort)n.ValueLength);
            w.Write(n.Type);
            w.Write(Encoding.Unicode.GetBytes(n.Key + "\0"));
            Pad(ms);
            if (n.Value != null) w.Write(n.Value);
            foreach (Node c in n.Children)
            {
                Pad(ms);
                w.Write(Serialize(c));
            }
            byte[] b = ms.ToArray();
            b[0] = (byte)(b.Length & 0xFF);
            b[1] = (byte)(b.Length >> 8);
            return b;
        }

        static void ParseVersion(string s, out uint ms, out uint ls)
        {
            ushort[] p = new ushort[4];
            string[] parts = (s ?? "").Split('.', ',');
            for (int i = 0; i < 4 && i < parts.Length; i++)
            {
                ushort v;
                ushort.TryParse(parts[i].Trim(), out v);
                p[i] = v;
            }
            ms = ((uint)p[0] << 16) | p[1];
            ls = ((uint)p[2] << 16) | p[3];
        }

        public static byte[] BuildVersionInfo(VersionFields f)
        {
            MemoryStream fixedInfo = new MemoryStream();
            BinaryWriter w = new BinaryWriter(fixedInfo);
            uint fms, fls, pms, pls;
            ParseVersion(f.FileVersion, out fms, out fls);
            ParseVersion(f.ProductVersion, out pms, out pls);
            w.Write(0xFEEF04BDu);
            w.Write(0x00010000u);
            w.Write(fms); w.Write(fls);
            w.Write(pms); w.Write(pls);
            w.Write(0x3Fu);        // file flags mask
            w.Write(0u);           // file flags
            w.Write(0x00040004u);  // VOS_NT_WINDOWS32
            w.Write(f.IsDll ? 2u : 1u);
            w.Write(0u);
            w.Write(0u); w.Write(0u);

            Node root = new Node();
            root.Key = "VS_VERSION_INFO";
            root.Type = 0;
            root.Value = fixedInfo.ToArray();
            root.ValueLength = 52;

            Node table = new Node();
            table.Key = "040904B0";
            table.Type = 1;
            Action<string, string> add = delegate (string k, string v) { if (!string.IsNullOrEmpty(v)) table.Children.Add(Text(k, v)); };
            add("CompanyName", f.CompanyName);
            add("FileDescription", f.FileDescription);
            add("FileVersion", f.FileVersion);
            add("InternalName", f.InternalName);
            add("LegalCopyright", f.LegalCopyright);
            add("LegalTrademarks", f.LegalTrademarks);
            add("OriginalFilename", f.OriginalFilename);
            add("ProductName", f.ProductName);
            add("ProductVersion", f.ProductVersion);
            add("Comments", f.Comments);

            Node sfi = new Node();
            sfi.Key = "StringFileInfo";
            sfi.Type = 1;
            sfi.Children.Add(table);

            Node var = new Node();
            var.Key = "Translation";
            var.Type = 0;
            var.Value = BitConverter.GetBytes((uint)(0x0409 | (1200 << 16)));
            var.ValueLength = 4;
            Node vfi = new Node();
            vfi.Key = "VarFileInfo";
            vfi.Type = 1;
            vfi.Children.Add(var);

            root.Children.Add(sfi);
            root.Children.Add(vfi);
            return Serialize(root);
        }

        // ---- Icons ----

        public class IconImage
        {
            public byte Width, Height, Colors;
            public ushort Planes, BitCount;
            public byte[] Data;
        }

        public static List<IconImage> ReadIco(string path)
        {
            byte[] b = File.ReadAllBytes(path);
            if (b.Length < 6 || BitConverter.ToUInt16(b, 0) != 0 || BitConverter.ToUInt16(b, 2) != 1)
                throw new InvalidDataException("This is not an .ico file.");
            int count = BitConverter.ToUInt16(b, 4);
            List<IconImage> list = new List<IconImage>();
            for (int i = 0; i < count; i++)
            {
                int e = 6 + i * 16;
                IconImage img = new IconImage();
                img.Width = b[e];
                img.Height = b[e + 1];
                img.Colors = b[e + 2];
                img.Planes = BitConverter.ToUInt16(b, e + 4);
                img.BitCount = BitConverter.ToUInt16(b, e + 6);
                int size = BitConverter.ToInt32(b, e + 8);
                int off = BitConverter.ToInt32(b, e + 12);
                if (off < 0 || size <= 0 || off + size > b.Length) throw new InvalidDataException("The .ico file is damaged.");
                img.Data = new byte[size];
                Buffer.BlockCopy(b, off, img.Data, 0, size);
                list.Add(img);
            }
            if (list.Count == 0) throw new InvalidDataException("The .ico file has no images.");
            return list;
        }

        public static byte[] BuildGroupIcon(List<IconImage> images, List<ushort> ids)
        {
            MemoryStream ms = new MemoryStream();
            BinaryWriter w = new BinaryWriter(ms);
            w.Write((ushort)0);
            w.Write((ushort)1);
            w.Write((ushort)images.Count);
            for (int i = 0; i < images.Count; i++)
            {
                IconImage img = images[i];
                w.Write(img.Width);
                w.Write(img.Height);
                w.Write(img.Colors);
                w.Write((byte)0);
                w.Write(img.Planes);
                w.Write(img.BitCount);
                w.Write(img.Data.Length);
                w.Write(ids[i]);
            }
            return ms.ToArray();
        }

        // ---- Reading what the file has (Windows only) ----

        class ResId
        {
            public string Name;
            public ushort Id;
            public bool IsId { get { return Name == null; } }
        }

        static List<ResId> Names(IntPtr module, int type)
        {
            List<ResId> list = new List<ResId>();
            ResNative.EnumResNameProc proc = delegate (IntPtr m, IntPtr t, IntPtr name, IntPtr p)
            {
                ResId r = new ResId();
                long v = name.ToInt64();
                if ((v >> 16) == 0) r.Id = (ushort)v;
                else r.Name = Marshal.PtrToStringUni(name);
                list.Add(r);
                return true;
            };
            ResNative.EnumResourceNames(module, (IntPtr)type, proc, IntPtr.Zero);
            GC.KeepAlive(proc);
            return list;
        }

        static List<ushort> Languages(IntPtr module, int type, ResId name)
        {
            List<ushort> langs = new List<ushort>();
            ResNative.EnumResLangProc proc = delegate (IntPtr m, IntPtr t, IntPtr n, ushort lang, IntPtr p) { langs.Add(lang); return true; };
            IntPtr namePtr = name.IsId ? (IntPtr)name.Id : Marshal.StringToHGlobalUni(name.Name);
            try { ResNative.EnumResourceLanguages(module, (IntPtr)type, namePtr, proc, IntPtr.Zero); }
            finally { if (!name.IsId) Marshal.FreeHGlobal(namePtr); }
            GC.KeepAlive(proc);
            return langs;
        }

        static byte[] Load(IntPtr module, int type, ResId name, ushort lang)
        {
            IntPtr namePtr = name.IsId ? (IntPtr)name.Id : Marshal.StringToHGlobalUni(name.Name);
            try
            {
                IntPtr info = ResNative.FindResourceEx(module, (IntPtr)type, namePtr, lang);
                if (info == IntPtr.Zero) return null;
                uint size = ResNative.SizeofResource(module, info);
                IntPtr data = ResNative.LockResource(ResNative.LoadResource(module, info));
                byte[] b = new byte[size];
                Marshal.Copy(data, b, 0, (int)size);
                return b;
            }
            finally { if (!name.IsId) Marshal.FreeHGlobal(namePtr); }
        }

        class Plan
        {
            public List<KeyValuePair<ResId, ushort>> DeleteVersions = new List<KeyValuePair<ResId, ushort>>();
            public ushort VersionLang = 1033;
            public ResId Group;
            public ushort GroupLang = 1033;
            public List<ushort> OldIconIds = new List<ushort>();
            public HashSet<ushort> AllIconIds = new HashSet<ushort>();
        }

        static Plan Inspect(string path)
        {
            Plan plan = new Plan();
            IntPtr m = ResNative.LoadLibraryEx(path, IntPtr.Zero, ResNative.LOAD_LIBRARY_AS_DATAFILE | ResNative.LOAD_LIBRARY_AS_IMAGE_RESOURCE);
            if (m == IntPtr.Zero) m = ResNative.LoadLibraryEx(path, IntPtr.Zero, ResNative.LOAD_LIBRARY_AS_DATAFILE);
            if (m == IntPtr.Zero) throw new Win32Error("Opening " + Path.GetFileName(path));
            try
            {
                foreach (ResId v in Names(m, ResNative.RT_VERSION))
                    foreach (ushort lang in Languages(m, ResNative.RT_VERSION, v))
                    {
                        plan.DeleteVersions.Add(new KeyValuePair<ResId, ushort>(v, lang));
                        if (v.IsId && v.Id == 1) plan.VersionLang = lang;
                    }
                foreach (ResId i in Names(m, ResNative.RT_ICON))
                    if (i.IsId) plan.AllIconIds.Add(i.Id);
                List<ResId> groups = Names(m, ResNative.RT_GROUP_ICON);
                if (groups.Count > 0)
                {
                    plan.Group = groups[0];
                    List<ushort> langs = Languages(m, ResNative.RT_GROUP_ICON, plan.Group);
                    if (langs.Count > 0)
                    {
                        plan.GroupLang = langs[0];
                        byte[] g = Load(m, ResNative.RT_GROUP_ICON, plan.Group, plan.GroupLang);
                        if (g != null && g.Length >= 6)
                        {
                            int n = BitConverter.ToUInt16(g, 4);
                            for (int k = 0; k < n && 6 + k * 14 + 14 <= g.Length; k++)
                                plan.OldIconIds.Add(BitConverter.ToUInt16(g, 6 + k * 14 + 12));
                        }
                    }
                }
            }
            finally { ResNative.FreeLibrary(m); }
            return plan;
        }

        public class Win32Error : Exception
        {
            public Win32Error(string what) : base(what + " failed: " + new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message) { }
        }

        static void Update(IntPtr h, int type, ResId name, ushort lang, byte[] data)
        {
            IntPtr namePtr = name.IsId ? (IntPtr)name.Id : Marshal.StringToHGlobalUni(name.Name);
            try
            {
                if (!ResNative.UpdateResource(h, (IntPtr)type, namePtr, lang, data, data == null ? 0u : (uint)data.Length))
                    throw new Win32Error("Updating a resource");
            }
            finally { if (!name.IsId) Marshal.FreeHGlobal(namePtr); }
        }

        static ResId Id(ushort id) { ResId r = new ResId(); r.Id = id; return r; }

        // Replaces the version information and, if an icon is given, the main icon. Writes to a copy first.
        public static void Apply(string exePath, string outputPath, VersionFields version, string icoPath, Action<string> log)
        {
            string tmp = outputPath + ".packvice.tmp";
            File.Copy(exePath, tmp, true);
            try
            {
                Plan plan = Inspect(tmp);
                List<IconImage> icons = string.IsNullOrEmpty(icoPath) ? null : ReadIco(icoPath);

                IntPtr h = ResNative.BeginUpdateResource(tmp, false);
                if (h == IntPtr.Zero) throw new Win32Error("Opening " + Path.GetFileName(exePath) + " for changes");
                bool ok = false;
                try
                {
                    if (version != null)
                    {
                        foreach (KeyValuePair<ResId, ushort> d in plan.DeleteVersions) Update(h, ResNative.RT_VERSION, d.Key, d.Value, null);
                        Update(h, ResNative.RT_VERSION, Id(1), plan.VersionLang, BuildVersionInfo(version));
                        log("Version information replaced");
                    }
                    if (icons != null)
                    {
                        ResId group = plan.Group ?? Id(1);
                        if (plan.Group != null)
                        {
                            Update(h, ResNative.RT_GROUP_ICON, plan.Group, plan.GroupLang, null);
                            foreach (ushort id in plan.OldIconIds)
                                if (plan.AllIconIds.Contains(id)) Update(h, ResNative.RT_ICON, Id(id), plan.GroupLang, null);
                        }
                        HashSet<ushort> taken = new HashSet<ushort>(plan.AllIconIds);
                        foreach (ushort id in plan.OldIconIds) taken.Remove(id);
                        List<ushort> ids = new List<ushort>();
                        ushort next = 1;
                        foreach (IconImage img in icons)
                        {
                            while (taken.Contains(next)) next++;
                            ids.Add(next);
                            taken.Add(next);
                            Update(h, ResNative.RT_ICON, Id(next), plan.GroupLang, img.Data);
                        }
                        Update(h, ResNative.RT_GROUP_ICON, group, plan.GroupLang, BuildGroupIcon(icons, ids));
                        log("Icon replaced (" + icons.Count + " image(s))");
                    }
                    ok = true;
                }
                finally
                {
                    if (!ResNative.EndUpdateResource(h, !ok) && ok) throw new Win32Error("Saving the resources");
                }
                if (File.Exists(outputPath)) File.Delete(outputPath);
                File.Move(tmp, outputPath);
                log("Saved " + outputPath);
            }
            finally
            {
                if (File.Exists(tmp)) try { File.Delete(tmp); } catch { }
            }
        }

        // A .res file with the version and icon, for compilers that take /win32res. Used by the tests too.
        public static byte[] BuildRes(VersionFields version, List<IconImage> icons)
        {
            MemoryStream ms = new MemoryStream();
            WriteResEntry(ms, 0, 0, 0, new byte[0]);
            if (version != null) WriteResEntry(ms, ResNative.RT_VERSION, 1, 1033, BuildVersionInfo(version));
            if (icons != null)
            {
                List<ushort> ids = new List<ushort>();
                for (int i = 0; i < icons.Count; i++)
                {
                    ids.Add((ushort)(i + 1));
                    WriteResEntry(ms, ResNative.RT_ICON, (ushort)(i + 1), 1033, icons[i].Data);
                }
                WriteResEntry(ms, ResNative.RT_GROUP_ICON, 1, 1033, BuildGroupIcon(icons, ids));
            }
            return ms.ToArray();
        }

        static void WriteResEntry(MemoryStream ms, int type, ushort name, ushort lang, byte[] data)
        {
            BinaryWriter w = new BinaryWriter(ms);
            w.Write(data.Length);
            w.Write(32);
            w.Write((ushort)0xFFFF); w.Write((ushort)type);
            w.Write((ushort)0xFFFF); w.Write(name);
            w.Write(0u);
            w.Write((ushort)(type == 0 ? 0 : 0x1030));
            w.Write(lang);
            w.Write(0u);
            w.Write(0u);
            w.Write(data);
            while (ms.Length % 4 != 0) ms.WriteByte(0);
        }
    }
}
