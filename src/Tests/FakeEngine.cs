using System.Text;

namespace AnnexureTools.Tests;

/// <summary>
/// A stand-in PDF engine for tests. A "source file" is a small text file such as
///   pages: 595x842, 842x595        or        encrypted
/// A page size followed by * (595x842*) is a page carrying form fields, comments or stamps.
/// Writing produces a text listing of every page, so tests can read back exactly what was planned.
/// </summary>
public sealed class FakeEngine : IPdfEngine
{
    public string Name => "fake engine (tests)";
    public bool CanRasterise { get; set; } = true;
    public List<string> Inspected = new();
    /// <summary>Above 0: the write with this number (1 = the first) fails part-way, leaving its file behind, as a real failure could.</summary>
    public int FailOnWrite;
    int _writes;

    public SourceInfo Inspect(string path)
    {
        Inspected.Add(path);
        string text = File.ReadAllText(path).Trim();
        if (text == "encrypted") throw new ToolException("the PDF is password-protected");
        if (!text.StartsWith("pages:")) throw new ToolException("the file is damaged or is not a PDF");
        var pages = text[6..].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => (Size: p.TrimEnd('*').Split('x'), Markup: p.EndsWith('*'))).Select(p => new PageInfo(double.Parse(p.Size[0]), double.Parse(p.Size[1]), p.Markup)).ToList();
        return new SourceInfo(pages);
    }

    public double MeasureText(string text, FontKind font, double size) => text.Length * size * 0.5;

    public void Write(IReadOnlyList<PageOp> pages, IReadOnlyList<Bookmark> bookmarks, string title, string outPath)
    {
        if (File.Exists(outPath)) throw new IOException("would overwrite " + outPath);
        var sb = new StringBuilder($"TITLE {title}\n");
        foreach (var b in bookmarks) sb.Append($"BOOKMARK {b.Level} p{b.PageIndex} {b.Title}\n");
        int n = 0;
        foreach (var p in pages)
        {
            sb.Append($"PAGE {n++} src={(p.Source == null ? "-" : Path.GetFileName(p.Source))}#{p.SourcePage} copy={p.CopyAsIs} raster={p.RasterDpi} box={p.X:0.#},{p.Y:0.#},{p.W:0.#},{p.H:0.#}\n");
            foreach (var t in p.Texts) sb.Append($"  TEXT {t.Text}\n");
            foreach (var l in p.Links) sb.Append($"  LINK p{l.TargetPage}\n");
            // stand-in for file size: vector pages are "big", pictures shrink with resolution
            sb.Append(new string('#', p.CopyAsIs || p.Source == null ? 1000 : p.RasterDpi == 0 ? 400_000 : p.RasterDpi * p.RasterDpi * 4)).Append('\n');
        }
        File.WriteAllText(outPath, sb.ToString());
        if (++_writes == FailOnWrite) throw new ToolException("page 3 of d.pdf could not be turned into a picture (test)");
    }
}
