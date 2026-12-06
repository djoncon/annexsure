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
    /// <summary>A word left out of what is read back only while the page holds a table, as if a row of it had run off the foot of a page.</summary>
    public string DropWhereTabled = "";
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

    /// <summary>The fault to end with, after starting to write the PDF, for an email whose title has <see cref="FaultyTitle"/> in it.</summary>
    public Exception? FailWith;
    public string FaultyTitle = "";
    /// <summary>True: for such an email, finish with a PDF that cannot be read, so that the fault is found only once the PDF is in its place.</summary>
    public bool Unreadable;

    /// <summary>Called as each email's page is about to be drawn, with its title: a place for a test to act in the middle of a run.</summary>
    public Action<string>? BeforeDrawing;

    public List<string> Render(IReadOnlyList<MailBlock> blocks, string title, string outPdf)
    {
        BeforeDrawing?.Invoke(title);
        Pages.Add(blocks);
        Titles.Add(title);
        if (FaultyTitle.Length > 0 && title.Contains(FaultyTitle))
        {
            File.WriteAllText(outPdf, Unreadable ? "encrypted" : "half");
            if (FailWith != null) throw FailWith;
            if (Unreadable) return MailLayout.Text(blocks).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
        }
        File.WriteAllText(outPdf, FailPartWay ? "half" : "pages: 595x842");
        if (KeepHold) _held = new FileStream(outPdf, FileMode.Open, FileAccess.Read, FileShare.None);
        if (FailPartWay) throw new ToolException("the email's page could not be drawn (test)");
        return MailLayout.Text(blocks).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Where(w => w != Drop && !(w == DropWhereTabled && blocks.OfType<MailTable>().Any())).ToList();
    }

    /// <summary>Keeps the PDF open after drawing, as another program might, so that its working folder cannot be removed until LetGo.</summary>
    public bool KeepHold;
    FileStream? _held;
    public void LetGo() { _held?.Dispose(); _held = null; }

    /// <summary>The lines of text on a page handed over.</summary>
    public List<string> Lines(int page) => Pages[page].OfType<MailParagraph>().Select(p => string.Concat(p.Runs.Select(r => r.Text))).ToList();
}
