using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;

namespace AnnexureTools.App;

/// <summary>
/// Carries out the page instructions from Core using PDFsharp. This file decides nothing about
/// layout: every position and every piece of text arrives already worked out.
/// </summary>
public sealed class PdfSharpEngine : IPdfEngine, IDisposable
{
    /// <summary>
    /// How a source page sits in its file. As displayed (after any rotation): the size of the whole sheet, and
    /// where the visible part (the crop) starts within it. The visible part's size is what Inspect reports.
    /// StoredW and StoredH are the sheet's size as stored, before rotation; OriginX and OriginY are where its corner
    /// sits in the file's own coordinates (usually 0,0). Simple: not cropped, not turned, corner at 0,0.
    /// </summary>
    sealed record Box(double FullW, double FullH, double Left, double Top, double StoredW, double StoredH, int Rotation, double OriginX, double OriginY, bool Simple)
    {
        /// <summary>
        /// How far PDFsharp misplaces the sheet when it is drawn at the given scale and its corner is not at 0,0
        /// (found by measuring PDFsharp 6.2.4's output; zero for an ordinary page).
        /// </summary>
        public (double X, double Y) Drift(double s) => Rotation switch
        {
            90 => (-OriginX + s * OriginY, OriginY + s * OriginX),
            180 => (-OriginX * (1 + s), OriginY * (1 + s)),
            270 => (-OriginX - s * OriginY, OriginY - s * OriginX),
            _ => (-OriginX * (1 - s), OriginY * (1 - s)),
        };
    }

    readonly Dictionary<string, PdfDocument> _imports = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, SourceInfo> _info = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, List<Box>> _boxes = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, int> _orientation = new(StringComparer.OrdinalIgnoreCase);
    readonly XGraphics _measure = XGraphics.CreateMeasureContext(new XSize(Layout.A4W, Layout.A4H), XGraphicsUnit.Point, XPageDirection.Downwards);
    readonly PageRenderer? _renderer;

    public PdfSharpEngine()
    {
        if (GlobalFontSettings.FontResolver == null) GlobalFontSettings.FontResolver = new WindowsFonts();
        _renderer = PageRenderer.TryCreate();
    }

    public string Name => "PDFsharp" + (CanRasterise ? " + Windows page renderer" : " (no page renderer)");
    public bool CanRasterise => _renderer != null;

    static bool IsPicture(string path) => Layout.Pictures.Contains(Path.GetExtension(path));

    // ------------------------------------------------------------------ reading sources
    public SourceInfo Inspect(string path)
    {
        if (_info.TryGetValue(path, out var known)) return known;
        SourceInfo info;
        if (IsPicture(path))
        {
            try
            {
                var (img, keep, orientation) = OpenPicture(path);
                using (keep) using (img)
                    info = new SourceInfo(new[] { orientation >= 5 ? new PageInfo(img.PointHeight, img.PointWidth) : new PageInfo(img.PointWidth, img.PointHeight) });
                _orientation[path] = orientation;
            }
            catch (Exception e) { throw new ToolException($"the picture could not be read ({e.Message})"); }
        }
        else
        {
            var doc = Import(path);
            var pages = new List<PageInfo>();
            var boxes = new List<Box>();
            for (int i = 0; i < doc.PageCount; i++)
            {
                var page = doc.Pages[i];
                var box = Measure(page, out double w, out double h);
                boxes.Add(box);
                pages.Add(new PageInfo(w, h, HasMarkup(page)));
            }
            _boxes[path] = boxes;
            info = new SourceInfo(pages);
        }
        _info[path] = info;
        return info;
    }

    /// <summary>Works out the visible part of a page (its crop box, kept within the sheet) as it is displayed.</summary>
    static Box Measure(PdfPage page, out double width, out double height)
    {
        var m = page.MediaBox;
        double mx0 = Math.Min(m.X1, m.X2), mx1 = Math.Max(m.X1, m.X2), my0 = Math.Min(m.Y1, m.Y2), my1 = Math.Max(m.Y1, m.Y2);
        double cx0 = mx0, cx1 = mx1, cy0 = my0, cy1 = my1;
        bool cropped = false;
        if (page.Elements.ContainsKey("/CropBox"))
        {
            var c = page.CropBox;
            double x0 = Math.Max(mx0, Math.Min(c.X1, c.X2)), x1 = Math.Min(mx1, Math.Max(c.X1, c.X2));
            double y0 = Math.Max(my0, Math.Min(c.Y1, c.Y2)), y1 = Math.Min(my1, Math.Max(c.Y1, c.Y2));
            if (x1 - x0 > 1 && y1 - y0 > 1)
            {
                cropped = Math.Abs(x0 - mx0) + Math.Abs(x1 - mx1) + Math.Abs(y0 - my0) + Math.Abs(y1 - my1) > 0.5;
                cx0 = x0; cx1 = x1; cy0 = y0; cy1 = y1;
            }
        }
        double mw = mx1 - mx0, mh = my1 - my0, cw = cx1 - cx0, ch = cy1 - cy0;
        int rotation = ((page.Rotate % 360) + 360) % 360;
        bool simple = !cropped && rotation == 0 && Math.Abs(mx0) < 0.01 && Math.Abs(my0) < 0.01;
        switch (rotation)
        {
            case 90: width = ch; height = cw; return new Box(mh, mw, cy0 - my0, cx0 - mx0, mw, mh, 90, mx0, my0, false);
            case 180: width = cw; height = ch; return new Box(mw, mh, mx1 - cx1, cy0 - my0, mw, mh, 180, mx0, my0, false);
            case 270: width = ch; height = cw; return new Box(mh, mw, my1 - cy1, mx1 - cx1, mw, mh, 270, mx0, my0, false);
            default: width = cw; height = ch; return new Box(mw, mh, cx0 - mx0, my1 - cy1, mw, mh, 0, mx0, my0, simple);
        }
    }

    /// <summary>
    /// True if the page carries anything that is not part of the page itself and so is lost when the page is
    /// placed on a new sheet: filled-in form fields, comments, highlights, stamps. Links do not count.
    /// </summary>
    static bool HasMarkup(PdfPage page)
    {
        try
        {
            var annots = page.Elements.GetArray("/Annots");
            if (annots == null) return false;
            for (int i = 0; i < annots.Elements.Count; i++)
            {
                var item = annots.Elements[i];
                var dict = item is PdfReference r ? r.Value as PdfDictionary : item as PdfDictionary;
                if (dict == null) continue;
                string subtype = dict.Elements.GetName("/Subtype");
                if (subtype is not ("/Link" or "/Popup")) return true;
            }
        }
        catch { /* an annotation list that cannot be read is treated as none */ }
        return false;
    }

    PdfDocument Import(string path)
    {
        if (_imports.TryGetValue(path, out var doc)) return doc;
        try
        {
            if (PdfReader.TestPdfFile(path) == 0) throw new ToolException("the file is not a PDF, or it is damaged");
            doc = PdfReader.Open(path, PdfDocumentOpenMode.Import);     // read-only
        }
        catch (ToolException) { throw; }
        catch (PdfReaderException e)
        {
            throw new ToolException(e.Message.Contains("password", StringComparison.OrdinalIgnoreCase) || e.Message.Contains("encrypt", StringComparison.OrdinalIgnoreCase)
                ? "the PDF is password-protected. Remove the password first"
                : $"the PDF could not be opened ({e.Message})");
        }
        catch (Exception e) { throw new ToolException($"the PDF could not be opened ({e.Message})"); }
        _imports[path] = doc;
        return doc;
    }

    /// <summary>
    /// Opens a picture. A JPEG is read without the camera's notes (location, device, date), so none of them reach the
    /// bundle; its orientation note is returned so the picture can be drawn the right way up. Dispose both results.
    /// </summary>
    static (XImage Image, IDisposable? Keep, int Orientation) OpenPicture(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (!Jpeg.IsJpeg(bytes)) return (XImage.FromFile(path), null, 1);
        int orientation = Jpeg.Orientation(bytes);
        byte[] clean = Jpeg.StripMetadata(bytes);
        // PDFsharp reads the picture straight from the stream's buffer, so the buffer must be visible to it.
        var ms = new MemoryStream(clean, 0, clean.Length, writable: false, publiclyVisible: true);
        return (XImage.FromStream(ms), ms, orientation);
    }

    // ------------------------------------------------------------------ text
    /// <summary>Text is drawn in runs, each in a font that has its letters (Arial has no Chinese, Korean, Thai ...).</summary>
    static IEnumerable<(string Text, XFont Font)> Runs(string text, FontKind kind, double size)
    {
        var style = kind == FontKind.Bold ? XFontStyleEx.Bold : XFontStyleEx.Regular;
        int start = 0;
        string family = WindowsFonts.Family;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            string f = c == ' ' ? family : WindowsFonts.FamilyFor(c);     // a space stays with the run before it
            if (f == family) continue;
            if (i > start) yield return (text[start..i], new XFont(family, size, style));
            start = i; family = f;
        }
        if (text.Length > start) yield return (text[start..], new XFont(family, size, style));
    }

    public double MeasureText(string text, FontKind font, double size) => Runs(text, font, size).Sum(r => _measure.MeasureString(r.Text, r.Font).Width);

    static void DrawText(XGraphics gfx, TextOp t)
    {
        var brush = new XSolidBrush(Gray(t.Gray));
        double x = t.X;
        foreach (var (text, font) in Runs(t.Text, t.Font, t.Size))
        {
            gfx.DrawString(text, font, brush, new XPoint(x, t.Y), XStringFormats.Default);
            x += gfx.MeasureString(text, font).Width;
        }
    }

    // ------------------------------------------------------------------ writing
    /// <summary>Draws a picture into the box, turned or mirrored as its orientation note (1 to 8) says.</summary>
    static void DrawPicture(XGraphics gfx, XImage img, double x, double y, double w, double h, int orientation)
    {
        if (orientation <= 1) { gfx.DrawImage(img, x, y, w, h); return; }
        double angle = orientation switch { 3 or 4 => 180, 6 or 7 => 90, 8 or 5 => 270, _ => 0 };
        bool mirror = orientation is 2 or 4 or 5 or 7;
        double dw = orientation >= 5 ? h : w, dh = orientation >= 5 ? w : h;      // the picture's own shape, before it is turned
        var state = gfx.Save();
        gfx.TranslateTransform(x + w / 2, y + h / 2);
        gfx.RotateTransform(angle);
        if (mirror) gfx.ScaleTransform(-1, 1);
        gfx.DrawImage(img, -dw / 2, -dh / 2, dw, dh);
        gfx.Restore(state);
    }

    public void Write(IReadOnlyList<PageOp> pages, IReadOnlyList<Bookmark> bookmarks, string title, string outPath)
    {
        if (File.Exists(outPath)) throw new ToolException($"'{Path.GetFileName(outPath)}' already exists. It was not overwritten.");
        using var doc = new PdfDocument();
        doc.Info.Title = title;
        doc.Info.Author = "";
        doc.Info.Subject = "";
        doc.Info.Keywords = "";
        doc.Info.Creator = "Annexsure";
        var made = new List<PdfPage>();
        var forms = new Dictionary<string, XPdfForm>(StringComparer.OrdinalIgnoreCase);
        var keep = new List<IDisposable>();
        try
        {
            foreach (var op in pages)
            {
                if (op.CopyAsIs && op.Source != null && !IsPicture(op.Source))
                {
                    made.Add(doc.AddPage(Import(op.Source).Pages[op.SourcePage]));      // exact copy of the page
                    continue;
                }
                var page = doc.AddPage();
                double x = op.X, y = op.Y, w = op.W, h = op.H;
                if (op.CopyAsIs && op.Source != null)                                    // a picture used as a whole page
                {
                    var size = Inspect(op.Source).Pages[0];
                    page.Width = XUnit.FromPoint(size.Width);
                    page.Height = XUnit.FromPoint(size.Height);
                    x = 0; y = 0; w = size.Width; h = size.Height;
                }
                else
                {
                    page.Width = XUnit.FromPoint(Layout.A4W);
                    page.Height = XUnit.FromPoint(Layout.A4H);
                }
                using (var gfx = XGraphics.FromPdfPage(page))
                {
                    if (op.Source != null)
                    {
                        if (IsPicture(op.Source))
                        {
                            Inspect(op.Source);
                            byte[]? small = op.RasterDpi > 0 && _renderer != null ? _renderer.ShrinkPicture(op.Source, w, op.RasterDpi, op.JpegQuality) : null;
                            if (small != null)                  // already the right way up, and without the camera's notes
                            {
                                var ms = new MemoryStream(small, 0, small.Length, writable: false, publiclyVisible: true);
                                keep.Add(ms);
                                var img = XImage.FromStream(ms);
                                keep.Add(img);
                                gfx.DrawImage(img, x, y, w, h);
                            }
                            else
                            {
                                var (img, stream, _) = OpenPicture(op.Source);
                                if (stream != null) keep.Add(stream);
                                keep.Add(img);                  // kept open until the PDF has been saved
                                DrawPicture(gfx, img, x, y, w, h, _orientation.GetValueOrDefault(op.Source, 1));
                            }
                        }
                        else if (op.RasterDpi > 0 && _renderer != null)
                        {
                            byte[] jpeg = _renderer.Render(op.Source, op.SourcePage, w, h, op.RasterDpi, op.JpegQuality);
                            var ms = new MemoryStream(jpeg, 0, jpeg.Length, writable: false, publiclyVisible: true);
                            keep.Add(ms);
                            var img = XImage.FromStream(ms);
                            keep.Add(img);
                            gfx.DrawImage(img, x, y, w, h);
                        }
                        else
                        {
                            Inspect(op.Source);
                            var box = _boxes[op.Source][op.SourcePage];
                            if (!forms.TryGetValue(op.Source, out var form)) forms[op.Source] = form = XPdfForm.FromFile(op.Source);
                            form.PageNumber = op.SourcePage + 1;      // PDFsharp counts pages from 1 here
                            if (box.Simple) gfx.DrawImage(form, x, y, w, h);
                            else
                            {
                                // A cropped or turned page. Show what a PDF reader shows: place the whole sheet so that its
                                // visible part lands on the box, and cut off everything outside the box.
                                // PDFsharp wants a rectangle of the sheet's stored (unturned) shape, and draws a turned sheet
                                // from that rectangle's bottom-left corner - so the rectangle is placed by that corner.
                                double scale = w / Inspect(op.Source).Pages[op.SourcePage].Width;
                                double sheetX = x - box.Left * scale, sheetY = y - box.Top * scale;       // where the whole sheet, as displayed, goes
                                double fw = box.StoredW * scale, fh = box.StoredH * scale;
                                var drift = box.Drift(scale);
                                var state = gfx.Save();
                                gfx.IntersectClip(new XRect(x, y, w, h));
                                gfx.DrawImage(form, sheetX - drift.X, sheetY + box.FullH * scale - fh - drift.Y, fw, fh);
                                gfx.Restore(state);
                            }
                        }
                    }
                    foreach (var line in op.Lines)
                        gfx.DrawLine(new XPen(Gray(line.Gray), line.Width), line.X1, line.Y1, line.X2, line.Y2);
                    foreach (var t in op.Texts) DrawText(gfx, t);
                    foreach (var link in op.Links)
                    {
                        var rect = gfx.Transformer.WorldToDefaultPage(new XRect(link.X, link.Y, link.W, link.H));
                        page.AddDocumentLink(new PdfRectangle(rect), link.TargetPage + 1);      // PDFsharp counts pages from 1 here
                    }
                }
                made.Add(page);
            }
            PdfOutline? parent = null;
            foreach (var b in bookmarks)
            {
                if (b.PageIndex < 0 || b.PageIndex >= made.Count) continue;
                if (b.Level <= 1 || parent == null) parent = doc.Outlines.Add(b.Title, made[b.PageIndex], true);
                else parent.Outlines.Add(b.Title, made[b.PageIndex], true);
            }
            if (made.Count == 0) throw new ToolException("there are no pages to write");
            doc.Save(outPath);
        }
        finally
        {
            foreach (var f in forms.Values) f.Dispose();
            for (int i = keep.Count - 1; i >= 0; i--) keep[i].Dispose();
        }
    }

    static XColor Gray(double g)
    {
        int v = (int)Math.Round(Math.Clamp(g, 0, 1) * 255);
        return XColor.FromArgb(v, v, v);
    }

    public void Dispose()
    {
        foreach (var d in _imports.Values) d.Dispose();
        _measure.Dispose();
        _renderer?.Dispose();
    }
}

/// <summary>Gives PDFsharp the fonts that come with Windows. Nothing is downloaded.</summary>
public sealed class WindowsFonts : IFontResolver
{
    public const string Family = "Arial";
    /// <summary>A typewriter face, for text an email sets that way.</summary>
    public const string MonoFamily = "AnnexureToolsMono";
    const string Cjk = "AnnexureToolsCjk", Korean = "AnnexureToolsKorean", Thai = "AnnexureToolsThai", Indic = "AnnexureToolsIndic";
    /// <summary>Windows' own fonts of emoji and of symbols. They are asked for only by an email's page.</summary>
    const string Emoji = "AnnexureToolsEmoji", Symbol = "AnnexureToolsSymbol";
    static readonly string Dir = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);

    /// <summary>The font files to try for each family, in order. Which are present depends on the copy of Windows.</summary>
    static readonly Dictionary<string, string[]> Files = new()
    {
        [Cjk] = new[] { "msyh.ttc", "simhei.ttf", "Deng.ttf", "simsun.ttc", "msgothic.ttc" },
        [Korean] = new[] { "malgun.ttf", "gulim.ttc" },
        [Thai] = new[] { "LeelawUI.ttf", "tahoma.ttf" },
        [Indic] = new[] { "Nirmala.ttc", "Nirmala.ttf" },
        [Emoji] = new[] { "seguiemj.ttf" },
        [Symbol] = new[] { "seguisym.ttf" },
    };

    /// <summary>The family that has this letter.</summary>
    public static string FamilyFor(char c)
    {
        if (c < 0x0900) return Family;
        if (c <= 0x0DFF) return Indic;
        if (c >= 0x0E00 && c <= 0x0E7F) return Thai;
        if ((c >= 0x1100 && c <= 0x11FF) || (c >= 0x3130 && c <= 0x318F) || (c >= 0xAC00 && c <= 0xD7AF)) return Korean;
        if (c >= 0x2E80 && c <= 0xFFEF && !(c >= 0xD800 && c <= 0xF8FF)) return Cjk;
        return Family;
    }

    /// <summary>
    /// The family to write a character of an email's page in: the usual one if its font has the character, and
    /// otherwise the first of the others that has. If none has it, the usual one, which will draw an empty box.
    /// </summary>
    /// <param name="home">The family the surrounding text is in.</param>
    public static string FamilyFor(int character, string home)
    {
        string usual = character <= 0xFFFF && FamilyFor((char)character) is var other && other != Family ? other : home;
        if (character < 0x80 || Has(usual, character)) return usual;
        foreach (string family in character > 0xFFFF ? new[] { Emoji, Symbol, Cjk, Family } : new[] { Family, Symbol, Emoji, Cjk, Korean, Thai, Indic })
            if (Has(family, character)) return family;
        return usual;
    }

    /// <summary>Whether a font this program uses has the character.</summary>
    public static bool CanWrite(int character) => Has(FamilyFor(character, Family), character);

    static readonly Dictionary<string, HashSet<int>> Coverage = new();

    /// <summary>Whether the family's font has a shape for the character, by the font's own table.</summary>
    static bool Has(string family, int character)
    {
        lock (Coverage)
        {
            if (!Coverage.TryGetValue(family, out var held))
            {
                held = new HashSet<int>();
                try
                {
                    string? face = Files.TryGetValue(family, out var files) ? files.FirstOrDefault(f => File.Exists(Path.Combine(Dir, f))) : family == MonoFamily ? "cour.ttf" : "arial.ttf";
                    if (face != null && File.Exists(Path.Combine(Dir, face))) ReadCoverage(FirstFace(File.ReadAllBytes(Path.Combine(Dir, face))), held);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is IndexOutOfRangeException || e is ArgumentException) { }
                Coverage[family] = held;
            }
            return held.Contains(character);
        }
    }

    /// <summary>Reads, from a font's 'cmap' table, every character the font has a shape for.</summary>
    static void ReadCoverage(byte[] d, HashSet<int> held)
    {
        int U16(int p) => (d[p] << 8) | d[p + 1];
        long U32(int p) => ((long)d[p] << 24) | ((long)d[p + 1] << 16) | ((long)d[p + 2] << 8) | d[p + 3];
        int tables = U16(4), cmap = -1;
        for (int i = 0; i < tables; i++)
        {
            int rec = 12 + 16 * i;
            if (d[rec] == 'c' && d[rec + 1] == 'm' && d[rec + 2] == 'a' && d[rec + 3] == 'p') cmap = (int)U32(rec + 8);
        }
        if (cmap < 0) return;
        int count = U16(cmap + 2);
        for (int i = 0; i < count; i++)
        {
            int rec = cmap + 4 + 8 * i, platform = U16(rec), encoding = U16(rec + 2), at = cmap + (int)U32(rec + 4);
            if (!(platform == 0 || (platform == 3 && encoding is 1 or 10))) continue;        // the tables that go by Unicode
            int format = U16(at);
            if (format == 4)
            {
                int segments = U16(at + 6) / 2, ends = at + 14, starts = ends + 2 * segments + 2, deltas = starts + 2 * segments, offsets = deltas + 2 * segments;
                for (int s = 0; s < segments; s++)
                {
                    int start = U16(starts + 2 * s), end = U16(ends + 2 * s), delta = U16(deltas + 2 * s), offset = U16(offsets + 2 * s);
                    for (int c = start; c <= end && c < 0xFFFF; c++)
                    {
                        int glyph = offset == 0 ? (c + delta) & 0xFFFF : U16(offsets + 2 * s + offset + 2 * (c - start));
                        if (glyph != 0) held.Add(c);
                    }
                }
            }
            else if (format == 12)
            {
                long groups = U32(at + 12);
                for (long g = 0; g < groups && g < 100_000; g++)
                {
                    int rec12 = at + 16 + 12 * (int)g;
                    long start = U32(rec12), end = U32(rec12 + 4), glyph = U32(rec12 + 8);
                    for (long c = start; c <= end && c <= 0x10FFFF; c++) if (glyph + (c - start) != 0) held.Add((int)c);
                }
            }
        }
    }

    public FontResolverInfo? ResolveTypeface(string familyName, bool isBold, bool isItalic)
    {
        if (Files.TryGetValue(familyName, out var files))
            foreach (var f in files)
                if (File.Exists(Path.Combine(Dir, f))) return new FontResolverInfo(f, isBold, false);   // bold is simulated
        if (familyName == MonoFamily && File.Exists(Path.Combine(Dir, "cour.ttf")))
        {
            string mono = isBold && isItalic ? "courbi.ttf" : isBold ? "courbd.ttf" : isItalic ? "couri.ttf" : "cour.ttf";
            return new FontResolverInfo(File.Exists(Path.Combine(Dir, mono)) ? mono : "cour.ttf");
        }
        // Slanted letters are asked for only by an email's page. Nothing in a bundle uses them.
        string slanted = isBold ? "arialbi.ttf" : "ariali.ttf";
        if (isItalic && File.Exists(Path.Combine(Dir, slanted))) return new FontResolverInfo(slanted);
        return new FontResolverInfo(isBold ? "arialbd.ttf" : "arial.ttf");
    }

    public byte[]? GetFont(string faceName)
    {
        string path = Path.Combine(Dir, faceName);
        if (!File.Exists(path)) throw new ToolException($"The Windows font '{faceName}' was not found in {Dir}.");
        return FirstFace(File.ReadAllBytes(path));
    }

    /// <summary>
    /// Many Windows fonts come as a collection (.ttc): several fonts in one file. PDFsharp wants a single font,
    /// so this copies the first one out. A file that is already a single font is returned as it is.
    /// </summary>
    static byte[] FirstFace(byte[] d)
    {
        if (d.Length < 16 || d[0] != (byte)'t' || d[1] != (byte)'t' || d[2] != (byte)'c' || d[3] != (byte)'f') return d;
        uint U32(int p) => (uint)((d[p] << 24) | (d[p + 1] << 16) | (d[p + 2] << 8) | d[p + 3]);
        int dir = (int)U32(12);                                   // where the first font's table list starts
        int tables = (d[dir + 4] << 8) | d[dir + 5];
        int headerLength = 12 + 16 * tables;
        using var ms = new MemoryStream();
        ms.Write(d, dir, headerLength);
        var offsets = new uint[tables];
        for (int i = 0; i < tables; i++)
        {
            int rec = dir + 12 + 16 * i;
            int offset = (int)U32(rec + 8), length = (int)U32(rec + 12);
            offsets[i] = (uint)ms.Length;
            ms.Write(d, offset, length);
            while (ms.Length % 4 != 0) ms.WriteByte(0);
        }
        byte[] font = ms.ToArray();
        for (int i = 0; i < tables; i++)
        {
            int p = 12 + 16 * i + 8;
            font[p] = (byte)(offsets[i] >> 24); font[p + 1] = (byte)(offsets[i] >> 16); font[p + 2] = (byte)(offsets[i] >> 8); font[p + 3] = (byte)offsets[i];
        }
        return font;
    }
}
