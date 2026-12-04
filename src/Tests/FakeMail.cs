namespace AnnexureTools.Tests;

/// <summary>
/// A stand-in for the part of the Windows program that draws an email's page. "Drawing" writes a one-page
/// source of the kind the stand-in PDF engine reads, and hands back the words it was given, so tests can
/// follow an email through without a PDF library.
/// </summary>
public sealed class FakeMail : IMailRenderer
{
    /// <summary>False: no picture can be drawn.</summary>
    public bool Draws = true;
    /// <summary>A word left out of what is read back, as if the PDF had lost it.</summary>
    public string Drop = "";
    /// <summary>True: fail after starting to write the PDF, as a real failure could.</summary>
    public bool FailPartWay;
    /// <summary>The bytes of every picture offered for drawing, and every page handed over.</summary>
    public List<byte[]> Offered = new();
    public List<IReadOnlyList<MailBlock>> Pages = new();
    public List<string> Titles = new();

    public bool CanDraw(byte[] picture) { Offered.Add(picture); return Draws; }

    /// <summary>True: every picture is a moving one.</summary>
    public bool Moving;
    public bool OnlyFirstFrame(byte[] picture) => Moving;

    /// <summary>Characters no font has, as if this computer lacked them.</summary>
    public HashSet<int> NoShapeFor = new();
    public bool CanWrite(int character) => !NoShapeFor.Contains(character);

    public List<string> Render(IReadOnlyList<MailBlock> blocks, string title, string outPdf)
    {
        Pages.Add(blocks);
        Titles.Add(title);
        File.WriteAllText(outPdf, FailPartWay ? "half" : "pages: 595x842");
        if (FailPartWay) throw new ToolException("the email's page could not be drawn (test)");
        return MailLayout.Text(blocks).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(w => w != Drop).ToList();
    }

    /// <summary>The lines of text on a page handed over.</summary>
    public List<string> Lines(int page) => Pages[page].OfType<MailParagraph>().Select(p => string.Concat(p.Runs.Select(r => r.Text))).ToList();
}
