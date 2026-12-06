using System.IO.Compression;

namespace AnnexureTools;

/// <summary>
/// Checks made on a picture's bytes before any picture reader is given them. A reader unpacks what it is handed, and a
/// small file can be written to unpack into thousands of megabytes.
/// </summary>
public static class PictureLimits
{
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
