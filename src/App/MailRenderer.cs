using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using AnnexureTools;
using MigraDoc.DocumentObjectModel;
using MigraDoc.Rendering;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Content;
using PdfSharp.Pdf.Content.Objects;
using PdfSharp.Pdf.IO;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace AnnexureTools.App;

/// <summary>
/// Draws an email's page with MigraDoc, from the blocks Core has decided on, and reads the finished PDF's text
/// back. It is given text and the bytes of pictures and nothing else: no HTML, no address, no path. So there is
/// nothing here that could fetch or open anything.
/// </summary>
public sealed class MailRenderer : IMailRenderer
{
    const double PageWidthCm = 17.0, PageHeightCm = 24.0;
    const string Mono = WindowsFonts.MonoFamily;

    /// <summary>
    /// What each picture asked about became, so that it is worked out once. It is kept only for as long as the email's own
    /// copy of the picture is: once an email has been dealt with and its pictures are let go, what was made from them goes
    /// too, so a long run does not hold every picture it has seen.
    /// </summary>
    readonly System.Runtime.CompilerServices.ConditionalWeakTable<byte[], Known> _known = new();

    /// <param name="Made">The picture in a form that can be put on the page, or null.</param>
    /// <param name="Moving">Whether it holds more than one frame.</param>
    sealed record Known(byte[]? Made, bool Moving);

    /// <summary>How many pictures are remembered at this moment, for the self-test.</summary>
    internal int Remembered => _known.Count();

    public bool CanDraw(byte[] picture) => Drawable(picture) != null;

    public bool OnlyFirstFrame(byte[] picture) => Drawable(picture) != null && _known.TryGetValue(picture, out var known) && known.Moving;

    public bool CanWrite(int character) => WindowsFonts.CanWrite(character);

    /// <summary>
    /// The picture in a form that can be put on the page, or null. A kind the PDF library does not read (a GIF, say)
    /// is handed to Windows' own picture reader on this computer and kept as a PNG. Only the bytes given are read.
    /// </summary>
    byte[]? Drawable(byte[] picture)
    {
        if (_known.TryGetValue(picture, out var known)) return known.Made;
        byte[]? made = null;
        bool moving = false;
        try
        {
            // Asked before any picture reader sees the bytes: a picture that claims to be enormous, or one that unpacks to far more than it claims.
            if (SensibleSize(picture) && PictureLimits.WithinItsSize(picture))
            {
                byte[] prepared = Prepared(picture);
                if (Opens(prepared))
                {
                    made = prepared;
                    moving = MovingPng(picture);
                }
                else
                {
                    var (png, frames) = ThroughWindows(picture).GetAwaiter().GetResult();
                    if (png != null && Opens(png)) made = png;
                    moving = made != null && frames > 1;
                }
            }
        }
        catch { made = null; moving = false; }
        _known.AddOrUpdate(picture, new Known(made, moving));
        return made;
    }

    static bool Opens(byte[] bytes)
    {
        try
        {
            using var ms = Visible(bytes);
            using var image = XImage.FromStream(ms);
            return image.PixelWidth > 0 && image.PixelHeight > 0;
        }
        catch { return false; }
    }

    /// <summary>The picture as a PNG, made by Windows. Of a moving picture, the first frame. See-through areas become white.</summary>
    static async Task<(byte[]? Png, uint Frames)> ThroughWindows(byte[] picture)
    {
        using var source = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(source.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(picture);
            await writer.StoreAsync();
            await writer.FlushAsync();
        }
        source.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(source);
        uint w = decoder.PixelWidth, h = decoder.PixelHeight;
        uint frames = decoder.FrameCount;
        if (w == 0 || h == 0 || w > 20000 || h > 20000 || (long)w * h > 60_000_000) return (null, frames);
        var data = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight, new BitmapTransform(),
            ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
        byte[] bgra = data.DetachPixelData();
        if (bgra.Length != (long)w * h * 4) return (null, frames);
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            int a = bgra[i + 3];
            if (a == 255) continue;
            bgra[i] = (byte)((bgra[i] * a + 255 * (255 - a)) / 255);
            bgra[i + 1] = (byte)((bgra[i + 1] * a + 255 * (255 - a)) / 255);
            bgra[i + 2] = (byte)((bgra[i + 2] * a + 255 * (255 - a)) / 255);
            bgra[i + 3] = 255;
        }
        using var made = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, made);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, w, h, 96, 96, bgra);
        await encoder.FlushAsync();
        uint size = (uint)made.Size;
        using var reader = new DataReader(made.GetInputStreamAt(0));
        await reader.LoadAsync(size);
        var bytes = new byte[size];
        reader.ReadBytes(bytes);
        return (bytes, frames);
    }

    /// <summary>Whether a PNG is a moving one: it says so in a part named 'acTL' that comes before the picture itself.</summary>
    static bool MovingPng(byte[] d)
    {
        if (d.Length < 16 || d[0] != 0x89 || d[1] != 'P' || d[2] != 'N' || d[3] != 'G') return false;
        for (long p = 8; p + 8 <= d.Length;)
        {
            long length = (uint)(d[p] << 24 | d[p + 1] << 16 | d[p + 2] << 8 | d[p + 3]);
            string kind = Encoding.ASCII.GetString(d, (int)p + 4, 4);
            if (kind == "acTL") return true;
            if (kind is "IDAT" or "IEND") return false;
            p += 12 + length;
        }
        return false;
    }

    /// <summary>A photograph loses its camera notes (where and when it was taken) before it is drawn, as in a bundle.</summary>
    static byte[] Prepared(byte[] picture) => Jpeg.IsJpeg(picture) ? Jpeg.StripMetadata(picture) : picture;

    static MemoryStream Visible(byte[] bytes) => new(bytes, 0, bytes.Length, writable: false, publiclyVisible: true);

    /// <summary>A picture that claims to be enormous is not opened: unpacking it could take all the computer's memory.</summary>
    static bool SensibleSize(byte[] d)
    {
        long w = 1, h = 1;
        if (d.Length > 24 && d[0] == 0x89 && d[1] == 'P') { w = (uint)(d[16] << 24 | d[17] << 16 | d[18] << 8 | d[19]); h = (uint)(d[20] << 24 | d[21] << 16 | d[22] << 8 | d[23]); }
        else if (d.Length > 10 && d[0] == 'G' && d[1] == 'I' && d[2] == 'F') { w = d[6] | d[7] << 8; h = d[8] | d[9] << 8; }
        else if (d.Length > 26 && d[0] == 'B' && d[1] == 'M') { w = Math.Abs((long)BitConverter.ToInt32(d, 18)); h = Math.Abs((long)BitConverter.ToInt32(d, 22)); }
        return w > 0 && h > 0 && w <= 20000 && h <= 20000 && w * h <= 60_000_000;
    }

    public List<string> Render(IReadOnlyList<MailBlock> blocks, string title, string outPdf)
    {
        if (GlobalFontSettings.FontResolver == null) GlobalFontSettings.FontResolver = new WindowsFonts();
        try
        {
            var document = new Document();
            document.Info.Title = title;
            var normal = document.Styles["Normal"]!;
            normal.Font.Name = WindowsFonts.Family;
            normal.Font.Size = 10;
            var section = document.AddSection();
            section.PageSetup.PageFormat = PageFormat.A4;
            section.PageSetup.LeftMargin = section.PageSetup.RightMargin = Unit.FromCentimeter(2);
            section.PageSetup.TopMargin = section.PageSetup.BottomMargin = Unit.FromCentimeter(2);

            foreach (var block in blocks)
            {
                switch (block)
                {
                    case MailParagraph p:
                    {
                        var paragraph = section.AddParagraph();
                        paragraph.Format.SpaceAfter = Unit.FromPoint(p.Heading > 0 ? 8 : 6);
                        paragraph.Format.LeftIndent = Unit.FromCentimeter(0.75 * Math.Min(p.Indent, 8));
                        double size = p.Heading switch { 0 => 10, 1 => 14, 2 => 13, 3 => 12, _ => 11 };
                        Write(paragraph, p.Runs, size, p.Heading > 0, breakEvery: 20);
                        break;
                    }
                    case MailPicture picture:
                    {
                        byte[] bytes = Drawable(picture.Data) ?? throw new ToolException($"the picture '{picture.Name}' could not be drawn");
                        double widthCm, heightCm;
                        using (var ms = Visible(bytes))
                        using (var measured = XImage.FromStream(ms))
                        {
                            widthCm = measured.PointWidth / 72 * 2.54;
                            heightCm = measured.PointHeight / 72 * 2.54;
                        }
                        double scale = Math.Min(1, Math.Min(PageWidthCm / widthCm, PageHeightCm / heightCm));
                        var image = section.AddImage("base64:" + Convert.ToBase64String(bytes));
                        image.LockAspectRatio = true;
                        image.Width = Unit.FromCentimeter(Math.Max(0.05, widthCm * scale));
                        section.AddParagraph().Format.SpaceAfter = Unit.FromPoint(2);
                        break;
                    }
                    case MailTable t:
                    {
                        int columns = Math.Max(1, t.Rows.Max(r => r.Count));
                        var table = section.AddTable();
                        table.Borders.Width = 0.5;
                        table.LeftPadding = table.RightPadding = Unit.FromPoint(3);
                        for (int c = 0; c < columns; c++) table.AddColumn(Unit.FromCentimeter(PageWidthCm / columns));
                        foreach (var cells in t.Rows)
                        {
                            var row = table.AddRow();
                            for (int c = 0; c < cells.Count && c < columns; c++)
                                Write(row.Cells[c].AddParagraph(), cells[c], 9, false, breakEvery: Math.Max(4, 36 / columns));
                        }
                        section.AddParagraph().Format.SpaceAfter = Unit.FromPoint(2);
                        break;
                    }
                    case MailRule:
                    {
                        var line = section.AddParagraph();
                        line.Format.Borders.Bottom.Width = 0.75;
                        line.Format.SpaceBefore = Unit.FromPoint(2);
                        line.Format.SpaceAfter = Unit.FromPoint(8);
                        break;
                    }
                }
            }
            var renderer = new PdfDocumentRenderer { Document = document };
            renderer.RenderDocument();
            using (var file = new FileStream(outPdf, FileMode.CreateNew, FileAccess.Write))
                renderer.PdfDocument.Save(file, false);
        }
        catch (Exception e) when (e is not ToolException && e is not IOException && e is not UnauthorizedAccessException)
        {
            throw new ToolException($"the email's page could not be drawn ({e.GetType().Name}: {e.Message.Split('\n')[0].Trim().TrimEnd('.')})");
        }
        return ReadBack(outPdf);
    }

    /// <summary>Puts runs into a paragraph. Each stretch of text goes in a font that has its letters.</summary>
    static void Write(Paragraph paragraph, IReadOnlyList<MailRun> runs, double size, bool bold, int breakEvery)
    {
        foreach (var run in runs)
        {
            // Text set as typed keeps its spaces: an ordinary space would be closed up, so each is made one that is not.
            // The mark that joins emoji into one picture has no shape, and this program does not join them: it is not written.
            string[] lines = (run.Mono ? run.Text.Replace(' ', '\u00A0') : run.Text).Replace("\u200D", "").Split('\n');
            for (int l = 0; l < lines.Length; l++)
            {
                if (l > 0) paragraph.AddLineBreak();
                foreach (var (text, family) in ByFont(Breakable(lines[l], breakEvery), run.Mono))
                {
                    var formatted = paragraph.AddFormattedText(text);
                    formatted.Font.Name = family;
                    formatted.Font.Size = size;
                    formatted.Font.Bold = bold || run.Bold;
                    formatted.Font.Italic = run.Italic;
                    if (run.Underline) formatted.Font.Underline = Underline.Single;
                }
            }
        }
    }

    static IEnumerable<(string Text, string Family)> ByFont(string text, bool mono)
    {
        string home = mono ? Mono : WindowsFonts.Family, family = home;
        int start = 0;
        for (int i = 0; i < text.Length;)
        {
            // An emoji is written as two halves that only mean something together, so they are taken together.
            bool pair = char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
            int c = pair ? char.ConvertToUtf32(text[i], text[i + 1]) : text[i];
            string f = c is ' ' or 0x200B ? family : WindowsFonts.FamilyFor(c, home);
            if (f != family)
            {
                if (i > start) yield return (text[start..i], family);
                start = i; family = f;
            }
            i += pair ? 2 : 1;
        }
        if (text.Length > start) yield return (text[start..], family);
    }

    /// <summary>
    /// A line is only ever broken at a space. A long web address, or writing that uses no spaces, would run off the
    /// edge of the page, so places where a line may be broken are marked inside it. The mark itself is not drawn.
    /// </summary>
    static string Breakable(string text, int every)
    {
        var made = new StringBuilder(text.Length + 16);
        int sinceBreak = 0;
        foreach (char c in text)
        {
            bool noSpaces = c >= 0x2E80 && c <= 0xFFEF && !(c >= 0xAC00 && c <= 0xF8FF);       // Chinese and Japanese are written without spaces
            if (c == ' ') sinceBreak = 0;
            else if (((noSpaces && sinceBreak > 0) || sinceBreak >= every) && !char.IsLowSurrogate(c)) { made.Append('\u200B'); sinceBreak = 0; }
            made.Append(c);
            if (c != ' ') sinceBreak++;
        }
        return made.ToString();
    }

    // ------------------------------------------------------------------ reading the text back

    /// <summary>
    /// The text of a PDF this class has just written, read from the file itself: each piece of text the pages
    /// draw, in the order they draw it. A letter the PDF cannot account for comes back as U+FFFD.
    /// Only text that begins on its page is given back. A piece the PDF places beyond the page's edges is in the
    /// file but is not on the paper, so it does not count as read back, and the check of the text then fails.
    /// </summary>
    public static List<string> ReadBack(string pdf)
    {
        var pieces = new List<string>();
        using var document = PdfReader.Open(pdf, PdfDocumentOpenMode.Import);
        var western = Charsets.Find("windows-1252")!;
        foreach (var page in document.Pages)
        {
            var fonts = page.Elements.GetDictionary("/Resources")?.Elements.GetDictionary("/Font");
            var maps = new Dictionary<string, Dictionary<int, string>?>();
            Dictionary<int, string>? MapOf(string name)
            {
                if (maps.TryGetValue(name, out var known)) return known;
                Dictionary<int, string>? map = null;
                var font = fonts?.Elements.GetDictionary(name);
                if (font != null && font.Elements.GetName("/Encoding") == "/Identity-H")
                {
                    map = new Dictionary<int, string>();
                    var toUnicode = font.Elements.GetDictionary("/ToUnicode");
                    if (toUnicode?.Stream != null) ReadMap(Encoding.ASCII.GetString(toUnicode.Stream.UnfilteredValue), map);
                }
                return maps[name] = map;
            }
            string Decode(string raw, Dictionary<int, string>? map)
            {
                if (map == null) return western.GetString(raw.Select(ch => (byte)ch).ToArray());      // one byte to a letter
                var text = new StringBuilder();
                for (int i = 0; i + 1 < raw.Length; i += 2)                                             // two bytes to a letter, looked up in the font's own table
                    text.Append(map.TryGetValue(raw[i] << 8 | (raw[i + 1] & 0xFF), out var s) ? s : "\uFFFD");
                if (raw.Length % 2 == 1) text.Append('\uFFFD');
                return text.ToString();
            }
            Dictionary<int, string>? current = null;
            // Where the next piece of text begins is followed through the page's instructions: the page's own
            // frame of reference (set by 'cm', kept and restored by 'q' and 'Q') and, within it, the place of the line of text.
            var box = page.Elements.ContainsKey("/CropBox") ? page.CropBox : page.MediaBox;
            double left = Math.Min(box.X1, box.X2), right = Math.Max(box.X1, box.X2), foot = Math.Min(box.Y1, box.Y2), head = Math.Max(box.Y1, box.Y2);
            double[] frame = { 1, 0, 0, 1, 0, 0 }, line = { 1, 0, 0, 1, 0, 0 };
            var kept = new Stack<double[]>();
            double leading = 0;
            static double[] Times(double[] m, double[] n) => new[]
            {
                m[0] * n[0] + m[1] * n[2], m[0] * n[1] + m[1] * n[3], m[2] * n[0] + m[3] * n[2], m[2] * n[1] + m[3] * n[3],
                m[4] * n[0] + m[5] * n[2] + n[4], m[4] * n[1] + m[5] * n[3] + n[5],
            };
            static double Number(CObject o) => o is CReal r ? r.Value : o is CInteger n ? n.Value : 0;
            static double[]? Six(CSequence operands) => operands.Count >= 6 ? Enumerable.Range(0, 6).Select(k => Number(operands[k])).ToArray() : null;
            void Down(double x, double y) => line = Times(new[] { 1, 0, 0, 1, x, y }, line);
            bool OnThePage()
            {
                var at = Times(line, frame);
                return at[4] >= left - 0.5 && at[4] <= right + 0.5 && at[5] >= foot - 0.5 && at[5] <= head + 0.5;
            }
            foreach (var item in ContentReader.ReadContent(page))
            {
                if (item is not COperator op) continue;
                switch (op.OpCode.Name)
                {
                    case "q": kept.Push(frame); break;
                    case "Q": if (kept.Count > 0) frame = kept.Pop(); break;
                    case "cm": if (Six(op.Operands) is { } change) frame = Times(change, frame); break;
                    case "BT": line = new double[] { 1, 0, 0, 1, 0, 0 }; break;
                    case "Tm": if (Six(op.Operands) is { } set) line = set; break;
                    case "TL": if (op.Operands.Count > 0) leading = Number(op.Operands[0]); break;
                    case "Td": case "TD":
                        if (op.Operands.Count < 2) break;
                        if (op.OpCode.Name == "TD") leading = -Number(op.Operands[1]);
                        Down(Number(op.Operands[0]), Number(op.Operands[1]));
                        break;
                    case "T*": Down(0, -leading); break;
                    case "Tf":
                        if (op.Operands.Count > 0 && op.Operands[0] is CName name) current = MapOf(name.Name);
                        break;
                    case "Tj": case "'": case "\"":
                        if (op.OpCode.Name != "Tj") Down(0, -leading);
                        if (OnThePage() && op.Operands.OfType<CString>().LastOrDefault() is CString shown) pieces.Add(Decode(shown.Value, current));
                        break;
                    case "TJ":
                        if (OnThePage() && op.Operands.Count > 0 && op.Operands[0] is CArray array)
                            pieces.Add(string.Concat(array.OfType<CString>().Select(s => Decode(s.Value, current))));
                        break;
                }
            }
        }
        return pieces;
    }

    /// <summary>Reads a font's table of which number stands for which letter.</summary>
    static void ReadMap(string cmap, Dictionary<int, string> map)
    {
        static string Letters(string hex)
        {
            var text = new StringBuilder();
            // The PDF library writes a character beyond the first 65,536 (an emoji, say) as its number, in five or six digits.
            if (hex.Length is 5 or 6 && int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture) is var number && number is > 0xFFFF and <= 0x10FFFF) return char.ConvertFromUtf32(number);
            for (int i = 0; i + 4 <= hex.Length; i += 4) text.Append((char)int.Parse(hex.AsSpan(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            return text.ToString();
        }
        static int Number(string hex) => int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        foreach (Match block in Regex.Matches(cmap, @"beginbfchar(.*?)endbfchar", RegexOptions.Singleline))
            foreach (Match m in Regex.Matches(block.Groups[1].Value, @"<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>"))
                map[Number(m.Groups[1].Value)] = Letters(m.Groups[2].Value);
        foreach (Match block in Regex.Matches(cmap, @"beginbfrange(.*?)endbfrange", RegexOptions.Singleline))
        {
            foreach (Match m in Regex.Matches(block.Groups[1].Value, @"<([0-9A-Fa-f]+)>\s*<([0-9A-Fa-f]+)>\s*(?:<([0-9A-Fa-f]+)>|\[((?:\s*<[0-9A-Fa-f]+>)+)\s*\])"))
            {
                int low = Number(m.Groups[1].Value), high = Number(m.Groups[2].Value);
                if (high < low || high - low > 65535) continue;
                if (m.Groups[3].Success)
                {
                    string first = Letters(m.Groups[3].Value);
                    for (int code = low; code <= high && first.Length > 0; code++)
                        map[code] = first[..^1] + (char)(first[^1] + (code - low));
                }
                else
                {
                    var each = Regex.Matches(m.Groups[4].Value, @"<([0-9A-Fa-f]+)>");
                    for (int code = low; code <= high && code - low < each.Count; code++) map[code] = Letters(each[code - low].Groups[1].Value);
                }
            }
        }
    }
}
