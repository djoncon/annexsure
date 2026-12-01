namespace AnnexureTools;

// Everything in this file describes what the PDF engine must do. The planning code in Core
// decides WHAT goes on every page; the engine only carries those instructions out.
// Coordinates are in points (72 per inch), measured from the TOP-LEFT corner of the page.

/// <summary>Markup: the page carries form fields, comments or stamps, which only survive when the page is drawn as a picture.</summary>
public sealed record PageInfo(double Width, double Height, bool Markup = false);

/// <summary>What the engine found in a source file: one entry per page, sized as the page is displayed.</summary>
public sealed record SourceInfo(IReadOnlyList<PageInfo> Pages);

public enum FontKind { Regular, Bold }

/// <summary>Text drawn on a page. Y is the baseline.</summary>
public sealed record TextOp(double X, double Y, string Text, FontKind Font, double Size, double Gray = 0);

public sealed record LineOp(double X1, double Y1, double X2, double Y2, double Width, double Gray = 0);

/// <summary>A clickable area that jumps to another page of the same PDF. TargetPage counts from 0.</summary>
public sealed record LinkOp(double X, double Y, double W, double H, int TargetPage);

/// <summary>One page of an output PDF.</summary>
public sealed class PageOp
{
    /// <summary>Source file (PDF or picture). Null means a blank A4 page carrying only text and lines.</summary>
    public string? Source { get; init; }
    /// <summary>Page of the source, counted from 0.</summary>
    public int SourcePage { get; init; }
    /// <summary>True: copy the source page exactly as it is (front documents, replacement pages).</summary>
    public bool CopyAsIs { get; init; }
    /// <summary>Where the source page is drawn on the A4 page, when it is not copied as is.</summary>
    public double X { get; init; }
    public double Y { get; init; }
    public double W { get; init; }
    public double H { get; init; }
    /// <summary>Above 0: draw the source page as a picture at this resolution (no text or layers survive).</summary>
    public int RasterDpi { get; init; }
    public int JpegQuality { get; init; } = 88;
    public List<TextOp> Texts { get; init; } = new();
    public List<LineOp> Lines { get; init; } = new();
    public List<LinkOp> Links { get; init; } = new();

    public PageOp WithRaster(int dpi, int quality) => new()
    {
        Source = Source, SourcePage = SourcePage, CopyAsIs = CopyAsIs, X = X, Y = Y, W = W, H = H,
        RasterDpi = dpi, JpegQuality = quality, Texts = Texts, Lines = Lines, Links = Links
    };

    public PageOp WithLinks(List<LinkOp> links) => new()
    {
        Source = Source, SourcePage = SourcePage, CopyAsIs = CopyAsIs, X = X, Y = Y, W = W, H = H,
        RasterDpi = RasterDpi, JpegQuality = JpegQuality, Texts = Texts, Lines = Lines, Links = links
    };
}

/// <summary>A bookmark. Level 1 is the top level. PageIndex counts from 0.</summary>
public sealed record Bookmark(int Level, string Title, int PageIndex);

public interface IPdfEngine
{
    string Name { get; }
    /// <summary>Whether the engine can turn a page into a picture (needed for Flatten and for the size-limited copy).</summary>
    bool CanRasterise { get; }
    /// <summary>Opens a PDF or picture read-only and reports its pages. Throws ToolException with a plain message
    /// if the file is password-protected, damaged or of an unsupported kind.</summary>
    SourceInfo Inspect(string path);
    /// <summary>Width of the text in points.</summary>
    double MeasureText(string text, FontKind font, double size);
    /// <summary>Writes a new PDF. Must never write to, or change, any source file.</summary>
    void Write(IReadOnlyList<PageOp> pages, IReadOnlyList<Bookmark> bookmarks, string title, string outPath);
}
