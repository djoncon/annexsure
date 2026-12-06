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
/// Reads the 'compound file' that an Outlook message (.msg) is kept in: a small file system inside one
/// file. Written for this program, from the published description of the format, using nothing outside .NET.
/// Reading takes the whole file into memory and checks every step, so a damaged or hostile file is refused and
/// cannot send the reader round in circles. The program writes no such file.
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
            var taken = new HashSet<uint>();
            for (long guard = 0; s != EndOfChain && (length < 0 || data.Length < length); guard++)
            {
                if (s >= fat.Length || guard > sectors || !taken.Add(s)) throw Damaged("a chain of its pieces is broken");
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
        long StreamSize(int id)
        {
            if (major == 3) return U32(directory, id * EntrySize + 120);
            ulong size = BitConverter.ToUInt64(directory, id * EntrySize + 120);
            if (size > long.MaxValue) throw Damaged("a part of it claims a size no file can have");
            return (long)size;
        }
        if (StreamSize(0) > file.Length) throw Damaged("its small-stream area is larger than the file");
        byte[] mini = StreamSize(0) == 0 ? Array.Empty<byte>() : Chain(U32(directory, 116), StreamSize(0));
        byte[] miniFatBytes = U32(file, 60) >= DifatSector ? Array.Empty<byte>() : Chain(U32(file, 60), -1);
        uint cutoff = U32(file, 56);

        long claimed = 0;
        byte[] StreamData(int id)
        {
            long length = StreamSize(id);
            uint start = U32(directory, id * EntrySize + 116);
            if (length == 0) return Array.Empty<byte>();
            if (length > file.Length) throw Damaged("a part of it claims to be larger than the file");
            // No two parts share a piece of the file, so together they cannot hold more than the file does. A file can be written
            // in which hundreds of parts all claim the same piece: read as it asks, a file of a megabyte would take hundreds.
            claimed += length;
            if (claimed > file.Length) throw Damaged("its parts together claim more than the file holds");
            if (length >= cutoff) return Chain(start, length);
            var data = new byte[length];
            uint s = start;
            // A piece that comes round a second time means the chain leads back into itself: the data would be the same pieces over and over.
            var taken = new HashSet<uint>();
            for (int done = 0, guard = 0; done < length; guard++)
            {
                if (s >= miniFatBytes.Length / 4 || (long)s * MiniSize >= mini.Length || guard > mini.Length / MiniSize || !taken.Add(s)) throw Damaged("a chain of its small pieces is broken");
                int take = (int)Math.Min(MiniSize, Math.Min(length - done, mini.Length - (long)s * MiniSize));
                Array.Copy(mini, (long)s * MiniSize, data, done, take);
                done += MiniSize;
                s = U32(miniFatBytes, (int)s * 4);
            }
            return data;
        }

        // The contents are walked with lists kept here, never by a routine calling itself: a file can be made with thousands
        // of storages each inside the last, and following those by calling deeper and deeper would end the program outright.
        var seen = new HashSet<uint> { 0 };
        var root = new CfbEntry { Name = "Root Entry", IsStorage = true };
        var storages = new Stack<(CfbEntry Storage, uint First, int Depth)>();
        storages.Push((root, U32(directory, 76), 0));
        while (storages.Count > 0)
        {
            var (storage, first, depth) = storages.Pop();
            if (depth > MostNesting) throw Damaged($"its storages lie more than {MostNesting} deep, one inside another, which no real message's do");
            // The entries of one storage are kept as a tree, joined left and right. They are taken left to right.
            var above = new Stack<uint>();
            uint id = first;
            while (id != NoStream || above.Count > 0)
            {
                for (; id != NoStream; id = U32(directory, (int)id * EntrySize + 68))
                {
                    if (id >= count || !seen.Add(id)) throw Damaged("its list of contents is tangled");
                    above.Push(id);
                }
                uint here = above.Pop();
                int at = (int)here * EntrySize;
                if (directory[at + 66] is 1 or 2)
                {
                    int nameBytes = Math.Clamp(U16(directory, at + 64) - 2, 0, 62) & ~1;
                    var entry = new CfbEntry { Name = Encoding.Unicode.GetString(directory, at, nameBytes), IsStorage = directory[at + 66] == 1 };
                    storage.Children.Add(entry);
                    if (entry.IsStorage) storages.Push((entry, U32(directory, at + 76), depth + 1));
                    else entry.Data = StreamData((int)here);
                }
                id = U32(directory, at + 72);
            }
        }
        return root;
    }

    /// <summary>How deep storages may lie one inside another. A message attached to a message attached to a message, and so on, goes two deeper each time.</summary>
    public const int MostNesting = 64;

    static int U16(byte[] b, int at) => b[at] | b[at + 1] << 8;
    static uint U32(byte[] b, int at) => BitConverter.ToUInt32(b, at);
}
