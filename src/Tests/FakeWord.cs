namespace AnnexureTools.Tests;

/// <summary>
/// A stand-in for Word. "Converting" writes a two-page source of the kind the stand-in PDF engine reads,
/// so tests can follow a conversion through without Word.
/// </summary>
public sealed class FakeWord : IWordConverter
{
    public int Revisions, Comments;
    /// <summary>True: fail after starting to write the PDF, as a real failure could.</summary>
    public bool FailPartWay;
    /// <summary>Every document handed over to be opened, by the name of the source it is a working copy of.</summary>
    public List<string> Opened = new();
    /// <summary>The body of the last document handed over, as it stood in the file given to Word.</summary>
    public string LastBody = "";

    public WordOutcome Convert(string source, string outPdf, bool markupAsFinal)
    {
        string name = Path.GetFileName(source);
        Opened.Add(name.StartsWith(Converter.WorkingCopyPrefix) ? name[Converter.WorkingCopyPrefix.Length..] : "NOT A WORKING COPY: " + name);
        using (var zip = System.IO.Compression.ZipFile.OpenRead(source))
        using (var body = new StreamReader(zip.GetEntry("word/document.xml")!.Open()))
            LastBody = body.ReadToEnd();
        if ((Revisions > 0 || Comments > 0) && !markupAsFinal) return new WordOutcome(false, Revisions, Comments);
        File.WriteAllText(outPdf, FailPartWay ? "half" : "pages: 595x842, 595x842");
        if (FailPartWay) throw new ToolException("Word reported: the document could not be read (test)");
        return new WordOutcome(true, Revisions, Comments);
    }
}
