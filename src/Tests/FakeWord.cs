namespace AnnexureTools.Tests;

/// <summary>
/// A stand-in for Word. "Converting" writes a two-page source of the kind the stand-in PDF engine reads,
/// so tests can follow a conversion through without Word.
/// </summary>
public sealed class FakeWord : IWordConverter
{
    /// <summary>False: a computer without Word.</summary>
    public bool Installed { get; set; } = true;
    public int Revisions, Comments;
    /// <summary>True: fail after starting to write the PDF, as a real failure could.</summary>
    public bool FailPartWay;
    /// <summary>True: start writing the PDF and then never finish, as a Word waiting on a question would, until it is abandoned.</summary>
    public bool Hang;
    /// <summary>True: keep the working copy open after failing, as a Word that has not let go of it would, until <see cref="LetGo"/>.</summary>
    public bool KeepHold;
    FileStream? _held;
    public void LetGo() { _held?.Dispose(); _held = null; }
    /// <summary>How many times Word was given up on and closed.</summary>
    public int Abandoned;
    /// <summary>Every document handed over to be opened.</summary>
    public List<string> Opened = new();
    /// <summary>The full path of the last document handed over, and its body as it stood in that file.</summary>
    public string LastPath = "", LastBody = "";
    readonly ManualResetEventSlim _closed = new(false);

    public WordOutcome Convert(string document, string outPdf, bool markupAsFinal)
    {
        Opened.Add(Path.GetFileName(document));
        LastPath = document;
        using (var zip = System.IO.Compression.ZipFile.OpenRead(document))
        using (var body = new StreamReader(zip.GetEntry("word/document.xml")!.Open()))
            LastBody = body.ReadToEnd();
        if ((Revisions > 0 || Comments > 0) && !markupAsFinal) return new WordOutcome(false, Revisions, Comments);
        if (Hang)
        {
            // Holds the working copy open, as Word does, and stops only when closed from outside.
            using var held = new FileStream(document, FileMode.Open, FileAccess.Read, FileShare.Read);
            File.WriteAllText(outPdf, "half");
            _closed.Wait();
            throw new ToolException("Word was closed (test)");
        }
        if (KeepHold) _held = new FileStream(document, FileMode.Open, FileAccess.Read, FileShare.Read);
        File.WriteAllText(outPdf, FailPartWay ? "half" : "pages: 595x842, 595x842");
        if (FailPartWay) throw new ToolException("Word reported: the document could not be read (test)");
        return new WordOutcome(true, Revisions, Comments);
    }

    public void Abandon()
    {
        Abandoned++;
        _closed.Set();
    }
}
