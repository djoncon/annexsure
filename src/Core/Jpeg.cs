namespace AnnexureTools;

/// <summary>
/// Two things a photograph needs before it goes into a bundle, done on the file's bytes without touching the picture
/// itself: reading which way up the camera says it is, and removing the camera's notes (location, device, date,
/// thumbnail, comments). The picture data is copied exactly; nothing is recompressed.
/// </summary>
public static class Jpeg
{
    public static bool IsJpeg(byte[] d) => d.Length > 3 && d[0] == 0xFF && d[1] == 0xD8;

    /// <summary>Each segment before the picture data: (marker, where the segment starts, its whole length). Null if the file is not as expected.</summary>
    static List<(int Marker, int Start, int Length)>? Segments(byte[] d, out int dataStart)
    {
        dataStart = 0;
        if (!IsJpeg(d)) return null;
        var list = new List<(int, int, int)>();
        int i = 2;
        while (i + 4 <= d.Length)
        {
            if (d[i] != 0xFF) return null;
            int marker = d[i + 1];
            if (marker == 0xFF) { i++; continue; }                                  // padding
            if (marker == 0xDA || marker == 0xD9) { dataStart = i; return list; }   // picture data starts (or the file ends)
            if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7)) { list.Add((marker, i, 2)); i += 2; continue; }
            int len = (d[i + 2] << 8) | d[i + 3];
            if (len < 2 || i + 2 + len > d.Length) return null;
            list.Add((marker, i, 2 + len));
            i += 2 + len;
        }
        return null;
    }

    static bool StartsWith(byte[] d, int at, int end, string ascii)
    {
        if (at + ascii.Length > end) return false;
        for (int k = 0; k < ascii.Length; k++) if (d[at + k] != (byte)ascii[k]) return false;
        return true;
    }

    /// <summary>The camera's orientation note, 1 to 8. 1 (already upright) if there is none or it cannot be read.</summary>
    public static int Orientation(byte[] d)
    {
        var segs = Segments(d, out _);
        if (segs == null) return 1;
        foreach (var (marker, start, length) in segs)
        {
            int end = start + length, t = start + 10;                               // t: start of the TIFF block inside "Exif\0\0"
            if (marker != 0xE1 || !StartsWith(d, start + 4, end, "Exif\0\0") || t + 8 > end) continue;
            bool little = d[t] == (byte)'I' && d[t + 1] == (byte)'I';
            if (!little && !(d[t] == (byte)'M' && d[t + 1] == (byte)'M')) return 1;
            int U16(int p) => little ? d[p] | (d[p + 1] << 8) : (d[p] << 8) | d[p + 1];
            long U32(int p) => little ? (uint)(d[p] | (d[p + 1] << 8) | (d[p + 2] << 16) | (d[p + 3] << 24)) : (uint)((d[p] << 24) | (d[p + 1] << 16) | (d[p + 2] << 8) | d[p + 3]);
            long dir = t + U32(t + 4);
            if (dir + 2 > end) return 1;
            int count = U16((int)dir);
            for (int k = 0; k < count; k++)
            {
                long e = dir + 2 + 12L * k;
                if (e + 12 > end) return 1;
                if (U16((int)e) != 0x0112) continue;
                int v = U16((int)e + 8);
                return v is >= 1 and <= 8 ? v : 1;
            }
            return 1;
        }
        return 1;
    }

    /// <summary>
    /// The same picture without the camera's notes. Kept: what is needed to draw it correctly (the JFIF header, a colour
    /// profile, Adobe's colour marker). Removed: EXIF (including location and thumbnail), XMP, IPTC, comments and any
    /// other application notes. A file that is not laid out as expected is returned unchanged.
    /// </summary>
    public static byte[] StripMetadata(byte[] d)
    {
        var segs = Segments(d, out int dataStart);
        if (segs == null) return d;
        using var ms = new MemoryStream(d.Length);
        ms.Write(d, 0, 2);
        foreach (var (marker, start, length) in segs)
        {
            int end = start + length;
            bool note = marker == 0xFE || (marker >= 0xE0 && marker <= 0xEF);
            bool needed = (marker == 0xE0 && (StartsWith(d, start + 4, end, "JFIF\0") || StartsWith(d, start + 4, end, "JFXX\0")))
                          || (marker == 0xE2 && StartsWith(d, start + 4, end, "ICC_PROFILE\0"))
                          || (marker == 0xEE && StartsWith(d, start + 4, end, "Adobe"));
            if (!note || needed) ms.Write(d, start, length);
        }
        ms.Write(d, dataStart, d.Length - dataStart);
        return ms.ToArray();
    }
}
