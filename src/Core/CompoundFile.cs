using System.Text;

namespace AnnexureTools;

/// <summary>One thing inside a compound file: a storage (which holds others, as a folder does) or a stream (which holds bytes, as a file does).</summary>
public sealed class CfbEntry
{
    public string Name = "";
    public bool IsStorage;
    public byte[] Data = Array.Empty<byte>();
    public List<CfbEntry> Children = new();

    public CfbEntry? Child(string name) => Children.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public static CfbEntry Storage(string name, params CfbEntry[] children) => new() { Name = name, IsStorage = true, Children = children.ToList() };
    public static CfbEntry Stream(string name, byte[] data) => new() { Name = name, Data = data };
}

/// <summary>
/// Reads and writes the 'compound file' that an Outlook message (.msg) is kept in: a small file system inside one
/// file. Written for this program, from the published description of the format, using nothing outside .NET.
/// Reading takes the whole file into memory and checks every step, so a damaged or hostile file is refused and
/// cannot send the reader round in circles. The program itself writes no such file: writing is used only by the tests, to make invented messages.
/// </summary>
public static class CompoundFile
{
    const uint EndOfChain = 0xFFFFFFFE, Free = 0xFFFFFFFF, FatSector = 0xFFFFFFFD, DifatSector = 0xFFFFFFFC, NoStream = 0xFFFFFFFF;
    const int MiniCutoff = 4096, MiniSize = 64, EntrySize = 128, HeaderDifat = 109;
    static readonly byte[] Signature = { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };

    public static bool LooksLikeOne(byte[] file) => file.Length >= 8 && file.AsSpan(0, 8).SequenceEqual(Signature);

    static ToolException Damaged(string what) => new($"the file is damaged ({what}), so it could not be read");

    // ------------------------------------------------------------------ reading

    /// <summary>The root storage, with everything beneath it read into memory.</summary>
    public static CfbEntry Read(byte[] file)
    {
        if (!LooksLikeOne(file)) throw new ToolException("this is not a file of the kind Outlook saves a message in");
        if (file.Length < 512) throw Damaged("it is cut short");
        int major = U16(file, 26), shift = U16(file, 30), miniShift = U16(file, 32);
        if (U16(file, 28) != 0xFFFE || !((major == 3 && shift == 9) || (major == 4 && shift == 12)) || miniShift != 6) throw Damaged("its opening lines are not as they should be");
        int size = 1 << shift;
        long sectors = Math.Max(0, ((long)file.Length - size + size - 1) / size);
        if (sectors > int.MaxValue / 4) throw Damaged("it is too large");
        int Offset(uint sector)
        {
            if (sector >= sectors) throw Damaged("it points outside itself");
            return checked((int)((sector + 1) * (long)size));
        }
        // A sector cut short by the end of the file reads as zeros beyond the end.
        byte[] Sector(uint sector)
        {
            var buffer = new byte[size];
            int at = Offset(sector), have = Math.Max(0, Math.Min(size, file.Length - at));
            Array.Copy(file, at, buffer, 0, have);
            return buffer;
        }

        // The list of sectors that hold the allocation table: 109 in the header, the rest in sectors of their own.
        var fatSectors = new List<uint>();
        for (int i = 0; i < HeaderDifat; i++) { uint s = U32(file, 76 + 4 * i); if (s < FatSector) fatSectors.Add(s); }
        uint next = U32(file, 68);
        for (int guard = 0; next < DifatSector; guard++)
        {
            if (guard > sectors) throw Damaged("its list of tables goes round in a circle");
            var difat = Sector(next);
            for (int i = 0; i < size / 4 - 1; i++) { uint s = U32(difat, 4 * i); if (s < FatSector) fatSectors.Add(s); }
            next = U32(difat, size - 4);
        }
        if (fatSectors.Count > sectors) throw Damaged("its table is larger than the file");
        var fat = new uint[fatSectors.Count * (size / 4)];
        for (int i = 0; i < fatSectors.Count; i++)
        {
            var sector = Sector(fatSectors[i]);
            for (int j = 0; j < size / 4; j++) fat[i * (size / 4) + j] = U32(sector, 4 * j);
        }

        byte[] Chain(uint start, long length)
        {
            // length < 0: read to the end of the chain
            var data = new MemoryStream();
            uint s = start;
            for (long guard = 0; s != EndOfChain && (length < 0 || data.Length < length); guard++)
            {
                if (s >= fat.Length || guard > sectors) throw Damaged("a chain of its pieces is broken");
                data.Write(Sector(s), 0, size);
                s = fat[s];
            }
            if (length >= 0)
            {
                if (data.Length < length) throw Damaged("a part of it is cut short");
                data.SetLength(length);
            }
            return data.ToArray();
        }

        byte[] directory = Chain(U32(file, 48), -1);
        int count = directory.Length / EntrySize;
        if (count == 0 || directory[66] != 5) throw Damaged("it has no root");
        long StreamSize(int id) => major == 3 ? U32(directory, id * EntrySize + 120) : checked((long)BitConverter.ToUInt64(directory, id * EntrySize + 120));
        if (StreamSize(0) > file.Length) throw Damaged("its small-stream area is larger than the file");
        byte[] mini = StreamSize(0) == 0 ? Array.Empty<byte>() : Chain(U32(directory, 116), StreamSize(0));
        byte[] miniFatBytes = U32(file, 60) >= DifatSector ? Array.Empty<byte>() : Chain(U32(file, 60), -1);
        uint cutoff = U32(file, 56);

        byte[] StreamData(int id)
        {
            long length = StreamSize(id);
            uint start = U32(directory, id * EntrySize + 116);
            if (length == 0) return Array.Empty<byte>();
            if (length > file.Length) throw Damaged("a part of it claims to be larger than the file");
            if (length >= cutoff) return Chain(start, length);
            var data = new byte[length];
            uint s = start;
            for (int done = 0, guard = 0; done < length; guard++)
            {
                if (s >= miniFatBytes.Length / 4 || (long)s * MiniSize >= mini.Length || guard > mini.Length / MiniSize) throw Damaged("a chain of its small pieces is broken");
                int take = (int)Math.Min(MiniSize, Math.Min(length - done, mini.Length - (long)s * MiniSize));
                Array.Copy(mini, (long)s * MiniSize, data, done, take);
                done += MiniSize;
                s = U32(miniFatBytes, (int)s * 4);
            }
            return data;
        }

        var seen = new HashSet<uint>();
        CfbEntry Load(uint id)
        {
            int at = (int)id * EntrySize;
            int nameBytes = Math.Clamp(U16(directory, at + 64) - 2, 0, 62) & ~1;
            var entry = new CfbEntry { Name = Encoding.Unicode.GetString(directory, at, nameBytes), IsStorage = directory[at + 66] is 1 or 5 };
            if (entry.IsStorage) Siblings(U32(directory, at + 76), entry.Children, 0);
            else entry.Data = StreamData((int)id);
            return entry;
        }
        // The entries of one storage are kept as a tree, joined left and right.
        void Siblings(uint id, List<CfbEntry> into, int depth)
        {
            if (id == NoStream) return;
            if (id >= count || !seen.Add(id) || depth > 4096) throw Damaged("its list of contents is tangled");
            int at = (int)id * EntrySize;
            Siblings(U32(directory, at + 68), into, depth + 1);
            if (directory[at + 66] is 1 or 2) into.Add(Load(id));
            Siblings(U32(directory, at + 72), into, depth + 1);
        }
        seen.Add(0);
        var root = new CfbEntry { Name = "Root Entry", IsStorage = true };
        Siblings(U32(directory, 76), root.Children, 0);
        return root;
    }

    // ------------------------------------------------------------------ writing

    /// <summary>A complete compound file holding the root storage's contents, in the older layout that every reader accepts (512-byte sectors).</summary>
    public static byte[] Write(CfbEntry root)
    {
        const int size = 512, perSector = size / 4;
        // The directory: the root first, then every entry, each storage's contents joined as a balanced tree in the order the format lays down.
        var entries = new List<(CfbEntry Entry, uint Left, uint Right, uint Child)> { (root, NoStream, NoStream, NoStream) };
        void Place(CfbEntry storage, int id)
        {
            var sorted = storage.Children.OrderBy(c => c.Name.Length).ThenBy(c => c.Name.ToUpperInvariant(), StringComparer.Ordinal).ToList();
            int first = entries.Count;
            foreach (var child in sorted) entries.Add((child, NoStream, NoStream, NoStream));
            uint Tree(int low, int high)
            {
                if (low > high) return NoStream;
                int middle = (low + high) / 2;
                var e = entries[first + middle];
                entries[first + middle] = (e.Entry, Tree(low, middle - 1), Tree(middle + 1, high), e.Child);
                return (uint)(first + middle);
            }
            var self = entries[id];
            entries[id] = (self.Entry, self.Left, self.Right, Tree(0, sorted.Count - 1));
            for (int i = 0; i < sorted.Count; i++)
            {
                if (sorted[i].Name.Length is 0 or > 31) throw new ToolException($"a name inside the message is too long to be saved ({sorted[i].Name})");
                if (sorted[i].IsStorage) Place(sorted[i], first + i);
            }
        }
        Place(root, 0);

        // Small streams share one area, cut into 64-byte pieces. Larger ones each take whole sectors.
        var mini = new MemoryStream();
        var miniFat = new List<uint>();
        var start = new uint[entries.Count];
        var big = new List<int>();
        for (int i = 1; i < entries.Count; i++)
        {
            var e = entries[i].Entry;
            start[i] = EndOfChain;
            if (e.IsStorage) { start[i] = 0; continue; }
            if (e.Data.Length == 0) continue;
            if (e.Data.Length >= MiniCutoff) { big.Add(i); continue; }
            int pieces = (e.Data.Length + MiniSize - 1) / MiniSize;
            start[i] = (uint)miniFat.Count;
            for (int p = 0; p < pieces; p++) miniFat.Add(p == pieces - 1 ? EndOfChain : (uint)(miniFat.Count + 1));
            mini.Write(e.Data, 0, e.Data.Length);
            mini.SetLength((long)miniFat.Count * MiniSize);
            mini.Position = mini.Length;
        }
        while (miniFat.Count % perSector != 0) miniFat.Add(Free);

        int Sectors(long bytes) => (int)((bytes + size - 1) / size);
        int dirSectors = Sectors((long)entries.Count * EntrySize), miniFatSectors = miniFat.Count / perSector, miniSectors = Sectors(mini.Length);
        long bigSectors = big.Sum(i => (long)Sectors(entries[i].Entry.Data.Length));
        long other = dirSectors + miniFatSectors + miniSectors + bigSectors;
        // The table has to list its own sectors too, and beyond 109 of them, the sectors that list those.
        int fatSectors = 1, difatSectors = 0;
        while (true)
        {
            difatSectors = fatSectors <= HeaderDifat ? 0 : (fatSectors - HeaderDifat + perSector - 2) / (perSector - 1);
            if ((long)fatSectors * perSector >= other + fatSectors + difatSectors) break;
            fatSectors++;
        }
        long total = other + fatSectors + difatSectors;
        if ((total + 1) * size > int.MaxValue) throw new ToolException("the message is too large to be saved");

        var fat = new uint[fatSectors * perSector];
        Array.Fill(fat, Free);
        uint at = 0;
        uint Run(int length, uint mark = 0)
        {
            uint first = at;
            for (int i = 0; i < length; i++, at++) fat[at] = mark != 0 ? mark : i == length - 1 ? EndOfChain : at + 1;
            return length == 0 ? EndOfChain : first;
        }
        uint fatStart = Run(fatSectors, FatSector), difatStart = Run(difatSectors, DifatSector);
        uint dirStart = Run(dirSectors), miniFatStart = Run(miniFatSectors), miniStart = Run(miniSectors);
        foreach (int i in big) start[i] = Run(Sectors(entries[i].Entry.Data.Length));

        var file = new byte[(total + 1) * size];
        void Put32(int offset, uint value) => BitConverter.TryWriteBytes(file.AsSpan(offset, 4), value);
        void Put16(int offset, int value) => BitConverter.TryWriteBytes(file.AsSpan(offset, 2), (ushort)value);
        int Offset(uint sector) => (int)((sector + 1) * size);

        Signature.CopyTo(file, 0);
        Put16(24, 0x3E); Put16(26, 3); Put16(28, 0xFFFE); Put16(30, 9); Put16(32, 6);
        Put32(44, (uint)fatSectors); Put32(48, dirStart); Put32(56, MiniCutoff);
        Put32(60, miniFatSectors == 0 ? EndOfChain : miniFatStart); Put32(64, (uint)miniFatSectors);
        Put32(68, difatSectors == 0 ? EndOfChain : difatStart); Put32(72, (uint)difatSectors);
        for (int i = 0; i < HeaderDifat; i++) Put32(76 + 4 * i, i < fatSectors ? fatStart + (uint)i : Free);
        for (int d = 0, listed = HeaderDifat; d < difatSectors; d++)
        {
            int sector = Offset(difatStart + (uint)d);
            for (int i = 0; i < perSector - 1; i++, listed++) Put32(sector + 4 * i, listed < fatSectors ? fatStart + (uint)listed : Free);
            Put32(sector + size - 4, d == difatSectors - 1 ? EndOfChain : difatStart + (uint)d + 1);
        }
        for (int i = 0; i < fat.Length; i++) Put32(Offset(fatStart) + 4 * i, fat[i]);
        for (int i = 0; i < miniFat.Count; i++) Put32(Offset(miniFatStart) + 4 * i, miniFat[i]);
        if (mini.Length > 0) mini.ToArray().CopyTo(file, Offset(miniStart));
        foreach (int i in big) entries[i].Entry.Data.CopyTo(file, Offset(start[i]));

        for (int i = 0; i < dirSectors * (size / EntrySize); i++)
        {
            int e = Offset(dirStart) + i * EntrySize;
            if (i >= entries.Count) { Put32(e + 68, NoStream); Put32(e + 72, NoStream); Put32(e + 76, NoStream); continue; }
            var (entry, left, right, child) = entries[i];
            string name = i == 0 ? "Root Entry" : entry.Name;
            Encoding.Unicode.GetBytes(name).CopyTo(file, e);
            Put16(e + 64, name.Length * 2 + 2);
            file[e + 66] = (byte)(i == 0 ? 5 : entry.IsStorage ? 1 : 2);
            file[e + 67] = 1;
            Put32(e + 68, left); Put32(e + 72, right); Put32(e + 76, child);
            Put32(e + 116, i == 0 ? (mini.Length == 0 ? EndOfChain : miniStart) : start[i]);
            Put32(e + 120, i == 0 ? (uint)mini.Length : entry.IsStorage ? 0 : (uint)entry.Data.Length);
        }
        return file;
    }

    static int U16(byte[] b, int at) => b[at] | b[at + 1] << 8;
    static uint U32(byte[] b, int at) => BitConverter.ToUInt32(b, at);
}
