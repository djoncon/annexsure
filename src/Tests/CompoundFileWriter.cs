using System.Text;

namespace AnnexureTools.Tests;

/// <summary>
/// Writes the 'compound file' that an Outlook message (.msg) is kept in, so that the tests can make invented
/// messages for the reader. Only the tests use it: the program itself writes no such file.
/// </summary>
public static class CompoundFileWriter
{
    const uint EndOfChain = 0xFFFFFFFE, Free = 0xFFFFFFFF, FatSector = 0xFFFFFFFD, DifatSector = 0xFFFFFFFC, NoStream = 0xFFFFFFFF;
    const int MiniCutoff = 4096, MiniSize = 64, EntrySize = 128, HeaderDifat = 109;
    static readonly byte[] Signature = { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 };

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
}
