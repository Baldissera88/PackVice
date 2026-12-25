namespace PackVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    // A ZIP file with stored (not compressed) entries, written the way an MSIX needs it: the size of each local file header
    // is known, names are percent-encoded, and the end of the file is in the ZIP64 form.
    public sealed class ZipStoreWriter
    {
        sealed class Entry
        {
            public byte[] Name;
            public uint Crc;
            public long Size, Offset;
        }

        const long Max32 = 0xFFFFFFFFL;
        readonly Stream output;
        readonly BinaryWriter w;
        readonly List<Entry> entries = new List<Entry>();
        readonly HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly ushort time, date;
        bool finished;

        static readonly uint[] Table = MakeTable();

        public ZipStoreWriter(Stream stream)
        {
            if (stream == null || !stream.CanSeek || !stream.CanWrite) throw new ArgumentException("The ZIP needs a file to write to.");
            output = stream;
            w = new BinaryWriter(stream);
            DateTime now = DateTime.Now;
            time = (ushort)((now.Hour << 11) | (now.Minute << 5) | (now.Second / 2));
            date = (ushort)(((now.Year - 1980) << 9) | (now.Month << 5) | now.Day);
        }

        // The name of a part of a package as it is stored: / between folders, and the characters that a part name may not
        // hold as %XX of their UTF-8 bytes.
        public static string EncodeName(string name)
        {
            const string reserved = " !#$%&'()+,;=@[]^`{}";
            StringBuilder b = new StringBuilder();
            foreach (byte x in Encoding.UTF8.GetBytes(name))
            {
                char c = (char)x;
                if (c == '\\') b.Append('/');
                else if (x > 0x7E || x < 0x20 || reserved.IndexOf(c) >= 0) b.Append('%').Append(x.ToString("X2"));
                else b.Append(c);
            }
            return b.ToString();
        }

        // Adds an entry under a name that EncodeName made. block gets the content in pieces of blockSize bytes (the last may
        // be shorter). Returns the number of bytes of the local file header.
        public int Add(string storedName, Stream content, int blockSize, Action<byte[], int> block)
        {
            if (finished) throw new InvalidOperationException("The ZIP is finished.");
            if (string.IsNullOrEmpty(storedName) || !names.Add(storedName)) throw new ArgumentException("The package holds this file twice: " + storedName);
            Entry e = new Entry();
            e.Name = Encoding.ASCII.GetBytes(storedName);
            e.Offset = output.Position;
            bool big = content.CanSeek && content.Length >= Max32;
            Header(e, big);
            int headerSize = (int)(output.Position - e.Offset);

            byte[] buffer = new byte[blockSize > 0 ? blockSize : 65536];
            uint crc = 0xFFFFFFFF;
            while (true)
            {
                int n = 0, r;
                while (n < buffer.Length && (r = content.Read(buffer, n, buffer.Length - n)) > 0) n += r;
                if (n == 0) break;
                for (int i = 0; i < n; i++) crc = Table[(crc ^ buffer[i]) & 0xFF] ^ (crc >> 8);
                output.Write(buffer, 0, n);
                e.Size += n;
                if (block != null) block(buffer, n);
                if (n < buffer.Length) break;
            }
            e.Crc = crc ^ 0xFFFFFFFF;
            if (!big && e.Size >= Max32) throw new InvalidOperationException("A file grew while it was added: " + storedName);

            long end = output.Position;
            output.Position = e.Offset;
            Header(e, big);
            output.Position = end;
            entries.Add(e);
            return headerSize;
        }

        void Header(Entry e, bool big)
        {
            w.Write(0x04034b50u);
            w.Write((ushort)(big ? 45 : 20));
            w.Write((ushort)0);
            w.Write((ushort)0);
            w.Write(time);
            w.Write(date);
            w.Write(e.Crc);
            w.Write(big ? 0xFFFFFFFFu : (uint)e.Size);
            w.Write(big ? 0xFFFFFFFFu : (uint)e.Size);
            w.Write((ushort)e.Name.Length);
            w.Write((ushort)(big ? 20 : 0));
            w.Write(e.Name);
            if (big)
            {
                w.Write((ushort)1);
                w.Write((ushort)16);
                w.Write(e.Size);
                w.Write(e.Size);
            }
            w.Flush();
        }

        // Writes the central directory and the end records.
        public void Finish()
        {
            if (finished) return;
            finished = true;
            long start = output.Position;
            foreach (Entry e in entries)
            {
                bool bigSize = e.Size >= Max32, bigOffset = e.Offset >= Max32;
                int extra = (bigSize ? 16 : 0) + (bigOffset ? 8 : 0);
                w.Write(0x02014b50u);
                w.Write((ushort)45);
                w.Write((ushort)(extra > 0 ? 45 : 20));
                w.Write((ushort)0);
                w.Write((ushort)0);
                w.Write(time);
                w.Write(date);
                w.Write(e.Crc);
                w.Write(bigSize ? 0xFFFFFFFFu : (uint)e.Size);
                w.Write(bigSize ? 0xFFFFFFFFu : (uint)e.Size);
                w.Write((ushort)e.Name.Length);
                w.Write((ushort)(extra > 0 ? extra + 4 : 0));
                w.Write((ushort)0);
                w.Write((ushort)0);
                w.Write((ushort)0);
                w.Write(0u);
                w.Write(bigOffset ? 0xFFFFFFFFu : (uint)e.Offset);
                w.Write(e.Name);
                if (extra > 0)
                {
                    w.Write((ushort)1);
                    w.Write((ushort)extra);
                    if (bigSize) { w.Write(e.Size); w.Write(e.Size); }
                    if (bigOffset) w.Write(e.Offset);
                }
            }
            w.Flush();
            long size = output.Position - start;
            long record = output.Position;
            w.Write(0x06064b50u);
            w.Write(44L);
            w.Write((ushort)45);
            w.Write((ushort)45);
            w.Write(0u);
            w.Write(0u);
            w.Write((long)entries.Count);
            w.Write((long)entries.Count);
            w.Write(size);
            w.Write(start);
            w.Write(0x07064b50u);
            w.Write(0u);
            w.Write(record);
            w.Write(1u);
            w.Write(0x06054b50u);
            w.Write((ushort)0);
            w.Write((ushort)0);
            w.Write((ushort)0xFFFF);
            w.Write((ushort)0xFFFF);
            w.Write(0xFFFFFFFFu);
            w.Write(0xFFFFFFFFu);
            w.Write((ushort)0);
            w.Flush();
        }

        static uint[] MakeTable()
        {
            uint[] t = new uint[256];
            for (uint i = 0; i < 256; i++)
            {
                uint c = i;
                for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[i] = c;
            }
            return t;
        }
    }
}
