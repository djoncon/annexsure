using System.IO.Compression;

namespace AnnexureTools;

/// <summary>
/// Checks made on a picture's bytes before any picture reader is given them. A reader unpacks what it is handed, and a
/// small file can be written to unpack into thousands of megabytes.
/// </summary>
public static class PictureLimits
{
    /// <summary>
    /// The most dots along a side, and the most in all, of a picture that has to be unpacked before it can be drawn (a PNG, a GIF,
    /// a bitmap and the like). Unpacking takes some fourteen bytes of memory for every dot, so a picture of 32 million dots takes
    /// near half a gigabyte for a moment; one of 60 million was found to take two. A photograph (a JPEG) is not unpacked: it goes
    /// into the PDF as it is, and this limit is not asked of it.
    /// </summary>
    public const int MostDotsASide = 20_000;
    public const long MostDots = 32_000_000;

    /// <summary>
    /// How wide and how high a picture says it is, in dots, read from its opening bytes and from nothing else. Null for a kind
    /// whose size is not read here, and for a picture cut off before it has said.
    /// </summary>
    public static (long Width, long Height)? DeclaredSize(byte[] d)
    {
        if (d.Length >= 24 && d[0] == 0x89 && d[1] == 'P' && d[2] == 'N' && d[3] == 'G')
            return ((uint)(d[16] << 24 | d[17] << 16 | d[18] << 8 | d[19]), (uint)(d[20] << 24 | d[21] << 16 | d[22] << 8 | d[23]));
        if (d.Length >= 10 && d[0] == 'G' && d[1] == 'I' && d[2] == 'F') return (d[6] | d[7] << 8, d[8] | d[9] << 8);
        // A bitmap's height is written below nought where its rows run from the top down.
        if (d.Length >= 26 && d[0] == 'B' && d[1] == 'M') return (Math.Abs((long)BitConverter.ToInt32(d, 18)), Math.Abs((long)BitConverter.ToInt32(d, 22)));
        return null;
    }

    /// <summary>Whether a picture of this many dots is more than this program unpacks.</summary>
    public static bool TooLarge(long width, long height) => width > MostDotsASide || height > MostDotsASide || width * height > MostDots;

    /// <summary>Whether the picture says of itself that it is more than this program unpacks. Asked before any picture reader is given the bytes.</summary>
    public static bool TooLarge(byte[] d) => DeclaredSize(d) is var (width, height) && TooLarge(width, height);

    /// <summary>
    /// For a PNG: whether the picture's packed data unpacks to no more than a picture of the size it declares could need.
    /// The data is unpacked a little at a time and counted, never kept, and the count stops as soon as it passes that size.
    /// A PNG that is cut short or cannot be unpacked is not passed. Anything that is not a PNG is not this check's business, and is passed.
    /// </summary>
    public static bool WithinItsSize(byte[] d)
    {
        if (d.Length < 8 || d[0] != 0x89 || d[1] != 'P' || d[2] != 'N' || d[3] != 'G') return true;
        long limit = -1;
        var packed = new List<ArraySegment<byte>>();
        bool ended = false;
        for (long p = 8; p + 12 <= d.Length && !ended;)
        {
            long length = (uint)(d[p] << 24 | d[p + 1] << 16 | d[p + 2] << 8 | d[p + 3]);
            if (p + 12 + length > d.Length) return false;
            string kind = System.Text.Encoding.ASCII.GetString(d, (int)p + 4, 4);
            int at = (int)p + 8;
            if (kind == "IHDR")
            {
                if (length < 13 || limit >= 0) return false;
                long width = (uint)(d[at] << 24 | d[at + 1] << 16 | d[at + 2] << 8 | d[at + 3]), height = (uint)(d[at + 4] << 24 | d[at + 5] << 16 | d[at + 6] << 8 | d[at + 7]);
                int depth = d[at + 8], channels = d[at + 9] switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => 0 };
                if (width == 0 || height == 0 || width > 1_000_000 || height > 1_000_000 || channels == 0 || depth is not (1 or 2 or 4 or 8 or 16)) return false;
                // Each row is its dots and one byte more. A picture stored in passes (coarse first, then finer) has more rows than
                // it is high, so the allowance is doubled, and a little is added for a picture of a few dots.
                long row = (width * channels * depth + 7) / 8 + 1;
                limit = row * height * 2 + 1024;
            }
            else if (kind == "IDAT")
            {
                if (limit < 0) return false;
                packed.Add(new ArraySegment<byte>(d, at, (int)length));
            }
            else if (kind == "IEND") ended = true;
            p += 12 + length;
        }
        if (limit < 0 || !ended || packed.Count == 0) return false;
        try
        {
            using var unpacking = new ZLibStream(new Pieces(packed), CompressionMode.Decompress);
            var buffer = new byte[64 * 1024];
            long total = 0;
            for (int read; (read = unpacking.Read(buffer, 0, buffer.Length)) > 0;)
                if ((total += read) > limit) return false;
            return true;
        }
        catch (InvalidDataException) { return false; }
    }

    /// <summary>Several stretches of one array, read one after another as a single stream, without copying them.</summary>
    sealed class Pieces : Stream
    {
        readonly List<ArraySegment<byte>> _pieces;
        int _piece, _at;
        public Pieces(List<ArraySegment<byte>> pieces) => _pieces = pieces;
        public override int Read(byte[] buffer, int offset, int count)
        {
            while (_piece < _pieces.Count && _at >= _pieces[_piece].Count) { _piece++; _at = 0; }
            if (_piece >= _pieces.Count) return 0;
            var piece = _pieces[_piece];
            int take = Math.Min(count, piece.Count - _at);
            Array.Copy(piece.Array!, piece.Offset + _at, buffer, offset, take);
            _at += take;
            return take;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
