using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace AnnexureTools;

/// <summary>What was found in a Word document before Word was asked to open it.</summary>
/// <param name="Refusals">Reasons the document must not be opened. Any one of them stops the conversion.</param>
/// <param name="Notes">Things for the log that do not stop the conversion.</param>
public sealed record WordFindings(List<string> Refusals, List<string> Notes);

/// <summary>
/// Reads a .docx or .docm file, without Word, to see whether opening it would make Word fetch something from
/// the internet or a network share: a template, a linked picture, a linked object, or a field that brings one in.
/// Such a document is refused, so that it is never handed to Word. The file is only read.
/// </summary>
public static class WordCheck
{
    static readonly HashSet<string> BringsIn = new(StringComparer.OrdinalIgnoreCase) { "INCLUDEPICTURE", "INCLUDETEXT", "IMPORT", "LINK", "RD" };
    static readonly HashSet<string> RunsAProgram = new(StringComparer.OrdinalIgnoreCase) { "DDE", "DDEAUTO" };

    /// <param name="isNetworkDrive">Says whether a drive letter is a mapped network drive. Null: ask the computer.</param>
    public static WordFindings Inspect(string path, Func<char, bool>? isNetworkDrive = null)
    {
        var findings = new WordFindings(new List<string>(), new List<string>());
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var head = new byte[4];
        int got = fs.Read(head, 0, 4);
        fs.Position = 0;
        if (got == 4 && head[0] == 0xD0 && head[1] == 0xCF && head[2] == 0x11 && head[3] == 0xE0)
            throw new ToolException("the document is password-protected, or is an older Word file given a newer name. Open it in Word, save it as a Word Document (.docx) with no password, and convert that");
        ZipArchive zip;
        try { zip = new ZipArchive(fs, ZipArchiveMode.Read); }
        catch (InvalidDataException) { throw new ToolException("this is not a Word document (or it is damaged)"); }
        using (zip)
        {
            if (zip.GetEntry("[Content_Types].xml") == null || !zip.Entries.Any(e => e.FullName.StartsWith("word/", StringComparison.OrdinalIgnoreCase)))
                throw new ToolException("this is not a Word document (or it is damaged)");
            try
            {
                // The parts are read first, to learn which linked pictures the document also holds a copy of.
                var pictures = new Dictionary<string, LinkedPictures>(StringComparer.OrdinalIgnoreCase);
                foreach (var entry in zip.Entries)
                    if (IsWordPart(entry)) Fields(entry, findings, isNetworkDrive, pictures[entry.FullName] = new LinkedPictures(new(), new()));
                foreach (var entry in zip.Entries)
                {
                    if (!entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase)) continue;
                    // word/_rels/document.xml.rels speaks for word/document.xml
                    int at = entry.FullName.LastIndexOf("_rels/", StringComparison.OrdinalIgnoreCase);
                    string part = at < 0 ? "" : entry.FullName[..at] + entry.FullName[(at + 6)..^5];
                    Relationships(entry, findings, isNetworkDrive, pictures.GetValueOrDefault(part));
                }
            }
            catch (Exception e) when (e is XmlException || e is InvalidDataException)
            {
                // A part that cannot be read cannot be checked, and a document that cannot be checked is not opened.
                throw new ToolException("the document is damaged, so it could not be checked before opening");
            }
        }
        return new WordFindings(findings.Refusals.Distinct().ToList(), findings.Notes.Distinct().ToList());
    }

    /// <summary>The links to pictures found in one part, by relationship id: those the document also holds a copy of, and those it does not.</summary>
    sealed record LinkedPictures(HashSet<string> WithCopy, HashSet<string> WithoutCopy);

    /// <summary>
    /// Writes a working copy of the document that shows what was last saved, whatever Word's own settings are:
    /// - every field is marked as locked. Word fills in a date field afresh the moment it opens a document, before
    ///   anything can be done about it, unless the file itself says the field is locked. Page numbers in headers
    ///   and footers still count;
    /// - every object linked to another file is marked as locked, so Word does not bring it up to date;
    /// - where a picture is linked to a file and the document also holds its own copy, the link is left out, so
    ///   the copy is what is shown.
    /// The source is only read, and the copy must be a new file.
    /// </summary>
    public static void LockedCopy(string source, string copy)
    {
        using var input = new ZipArchive(new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read), ZipArchiveMode.Read);
        using var output = new ZipArchive(new FileStream(copy, FileMode.CreateNew, FileAccess.Write), ZipArchiveMode.Create);
        foreach (var entry in input.Entries)
        {
            if (entry.FullName.EndsWith('/')) continue;
            using var from = entry.Open();
            using var to = output.CreateEntry(entry.FullName).Open();
            if (IsWordPart(entry)) LockFields(from, to); else from.CopyTo(to);
        }
    }

    static bool IsWordPart(ZipArchiveEntry entry) =>
        entry.FullName.StartsWith("word/", StringComparison.OrdinalIgnoreCase) && entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);

    const string RelationshipsSpace = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    /// <summary>Copies one part exactly, but for the three changes LockedCopy describes.</summary>
    static void LockFields(Stream from, Stream to)
    {
        using var xml = XmlReader.Create(from, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        using var w = XmlWriter.Create(to, new XmlWriterSettings { Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize });
        // Inside a linked object: how deep it began, the prefix and namespace it uses, and whether its 'locked' mark has been written.
        int depth = 0, objectAt = -1;
        string objectPrefix = "", objectSpace = "";
        bool lockWritten = false, inLock = false;
        void WriteLock()
        {
            w.WriteStartElement(objectPrefix, "LockedField", objectSpace);
            w.WriteString("true");
            w.WriteEndElement();
            lockWritten = true;
        }
        while (xml.Read())
            switch (xml.NodeType)
            {
                case XmlNodeType.Element:
                    string prefix = xml.Prefix, local = xml.LocalName, space = xml.NamespaceURI;
                    bool empty = xml.IsEmptyElement;
                    var attributes = new List<(string Prefix, string Local, string Space, string Value)>();
                    if (xml.MoveToFirstAttribute())
                    {
                        do attributes.Add((xml.Prefix, xml.LocalName, xml.NamespaceURI, xml.Value)); while (xml.MoveToNextAttribute());
                        xml.MoveToElement();
                    }
                    string Value(string name, string? inSpace = null) => attributes.FirstOrDefault(a => a.Local == name && (inSpace == null || a.Space == inSpace)).Value ?? "";

                    bool field = local == "fldSimple" || (local == "fldChar" && Value("fldCharType") == "begin");
                    if (field) attributes.RemoveAll(a => a.Local == "fldLock");
                    // A picture that is both kept in the document and linked to a file: the link is left out.
                    if (local == "blip" && Value("embed", RelationshipsSpace).Length > 0) attributes.RemoveAll(a => a.Local == "link" && a.Space == RelationshipsSpace);
                    if (local == "imagedata" && Value("id", RelationshipsSpace).Length > 0) attributes.RemoveAll(a => a.Local == "href" && a.Space == RelationshipsSpace);
                    bool linkedObject = local == "OLEObject" && Value("Type").Equals("Link", StringComparison.OrdinalIgnoreCase);
                    if (linkedObject) attributes.RemoveAll(a => a.Local == "UpdateMode");
                    bool lockMark = objectAt >= 0 && local == "LockedField" && depth == objectAt + 1;
                    // The mark belongs before the object's field codes, if it has not come by then.
                    if (objectAt >= 0 && depth == objectAt + 1 && local == "FieldCodes" && !lockWritten) WriteLock();

                    w.WriteStartElement(prefix, local, space);
                    foreach (var a in attributes) w.WriteAttributeString(a.Prefix, a.Local, a.Space, a.Value);
                    if (field) w.WriteAttributeString(prefix.Length > 0 ? prefix : null, "fldLock", space, "true");
                    if (linkedObject)
                    {
                        w.WriteAttributeString("UpdateMode", "OnCall");                 // brought up to date only when asked, which this program never does
                        objectAt = depth; objectPrefix = prefix; objectSpace = space; lockWritten = false;
                        if (empty) { WriteLock(); objectAt = -1; }
                    }
                    if (lockMark) { w.WriteString("true"); lockWritten = true; inLock = !empty; }
                    if (empty) w.WriteEndElement(); else depth++;
                    break;
                case XmlNodeType.EndElement:
                    depth--;
                    if (depth == objectAt) { if (!lockWritten) WriteLock(); objectAt = -1; }
                    inLock = false;
                    w.WriteFullEndElement();
                    break;
                case XmlNodeType.Text: if (!inLock) w.WriteString(xml.Value); break;
                case XmlNodeType.Whitespace:
                case XmlNodeType.SignificantWhitespace: if (!inLock) w.WriteWhitespace(xml.Value); break;
                case XmlNodeType.CDATA: w.WriteCData(xml.Value); break;
                case XmlNodeType.Comment: w.WriteComment(xml.Value); break;
                case XmlNodeType.ProcessingInstruction: w.WriteProcessingInstruction(xml.Name, xml.Value); break;
            }
    }

    static XmlReader Open(ZipArchiveEntry entry) =>
        XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CloseInput = true });

    /// <summary>A document says in its relationship parts what it uses from outside itself. A link the reader clicks is harmless; anything else is loaded.</summary>
    static void Relationships(ZipArchiveEntry entry, WordFindings findings, Func<char, bool>? isNetworkDrive, LinkedPictures? pictures)
    {
        using var xml = Open(entry);
        while (xml.Read())
        {
            if (xml.NodeType != XmlNodeType.Element || xml.LocalName != "Relationship") continue;
            if (!string.Equals(xml.GetAttribute("TargetMode"), "External", StringComparison.OrdinalIgnoreCase)) continue;
            string type = xml.GetAttribute("Type") ?? "", target = xml.GetAttribute("Target") ?? "", id = xml.GetAttribute("Id") ?? "";
            string kind = type[(type.LastIndexOf('/') + 1)..];
            if (kind.Equals("hyperlink", StringComparison.OrdinalIgnoreCase)) continue;
            string what = kind.ToLowerInvariant() switch
            {
                "attachedtemplate" => "a template",
                "image" => "a picture",
                "oleobject" => "a linked object",
                "subdocument" => "another document",
                "frame" => "a web page",
                _ => "other content",
            };
            if (IsRemote(target, isNetworkDrive))
                findings.Refusals.Add($"the document links to {what} kept on the internet or a network share ({Shorten(target)}). Word would fetch it on opening the document, so the document was not opened");
            else if (what == "a template")
                findings.Notes.Add($"The document is attached to a template on this computer ({Shorten(target)}).");
            else if (what == "a picture" && pictures != null && pictures.WithCopy.Contains(id) && !pictures.WithoutCopy.Contains(id))
                findings.Notes.Add($"The document links to a picture kept outside it, on this computer ({Shorten(target)}), and also holds its own copy of that picture. The link was left out of the working copy, so the PDF shows the picture as it was saved in the document.");
            else if (what == "a linked object")
                findings.Notes.Add($"CHECK THIS FILE: the document holds an object linked to another file on this computer ({Shorten(target)}). The object was locked in the working copy so that Word would not bring it up to date, and the PDF should show it as last saved. Check that part against the original.");
            else
                // The picture or other content is not in the document, so what the PDF shows depends on what is at that place on this computer.
                findings.Notes.Add($"CHECK THIS FILE: the document links to {what} kept outside it, on this computer ({Shorten(target)}). What the PDF shows there depends on that file, so check that part against the original.");
        }
    }

    /// <summary>A field can bring in a picture or text when the document opens. Its instruction may be split across several runs, so the pieces are joined first.</summary>
    static void Fields(ZipArchiveEntry entry, WordFindings findings, Func<char, bool>? isNetworkDrive, LinkedPictures pictures)
    {
        var open = new Stack<(StringBuilder Text, bool Nested)>();
        using var xml = Open(entry);
        while (xml.Read())
        {
            if (xml.NodeType != XmlNodeType.Element) continue;
            switch (xml.LocalName)
            {
                case "fldSimple":
                    Field(Attribute(xml, "instr"), false, findings, isNetworkDrive);
                    break;
                case "blip":
                case "imagedata":
                    string link = xml.GetAttribute(xml.LocalName == "blip" ? "link" : "href", RelationshipsSpace) ?? "";
                    string kept = xml.GetAttribute(xml.LocalName == "blip" ? "embed" : "id", RelationshipsSpace) ?? "";
                    if (link.Length > 0) (kept.Length > 0 ? pictures.WithCopy : pictures.WithoutCopy).Add(link);
                    break;
                case "fldChar":
                    string state = Attribute(xml, "fldCharType");
                    if (state == "begin")
                    {
                        if (open.Count > 0) { var outer = open.Pop(); open.Push((outer.Text, true)); }
                        open.Push((new StringBuilder(), false));
                    }
                    else if (state == "end" && open.Count > 0)
                    {
                        var done = open.Pop();
                        Field(done.Text.ToString(), done.Nested, findings, isNetworkDrive);
                    }
                    break;
                case "instrText":
                    string piece = xml.ReadElementContentAsString();
                    if (open.Count > 0) open.Peek().Text.Append(piece);
                    break;
            }
        }
        while (open.Count > 0) { var left = open.Pop(); Field(left.Text.ToString(), left.Nested, findings, isNetworkDrive); }
    }

    static string Attribute(XmlReader xml, string localName)
    {
        string value = "";
        if (xml.MoveToFirstAttribute())
        {
            do { if (xml.LocalName == localName) value = xml.Value; } while (xml.MoveToNextAttribute());
            xml.MoveToElement();
        }
        return value;
    }

    static void Field(string instruction, bool nested, WordFindings findings, Func<char, bool>? isNetworkDrive)
    {
        var words = Regex.Matches(instruction, "\"([^\"]*)\"|(\\S+)").Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).ToList();
        if (words.Count == 0) return;
        string name = words[0];
        if (RunsAProgram.Contains(name))
        {
            findings.Refusals.Add($"the document holds a {name.ToUpperInvariant()} field, which asks Word to start another program. The document was not opened");
            return;
        }
        if (!BringsIn.Contains(name)) return;
        if (nested)
        {
            findings.Refusals.Add($"the document holds an {name.ToUpperInvariant()} field whose source is worked out by another field, so where it leads could not be checked. The document was not opened");
            return;
        }
        // A switch is a backslash and a letter (\d). A path has its backslashes doubled (C:\\folder, \\\\server\\share).
        // A LINK field gives the kind of object first (Excel.Sheet.12, say), and only then the file.
        var sources = words.Skip(name.Equals("LINK", StringComparison.OrdinalIgnoreCase) ? 2 : 1).Where(w => !(w.Length >= 2 && w[0] == '\\' && w[1] != '\\')).Select(w => w.Replace("\\\\", "\\")).ToList();
        foreach (var source in sources)
        {
            if (IsRemote(source, isNetworkDrive))
                findings.Refusals.Add($"the document holds a field that brings in content from the internet or a network share ({Shorten(source)}). Word would fetch it, so the document was not opened");
            else if (source.Contains('\\') || source.Contains('/') || source.Contains('.'))
                findings.Notes.Add($"CHECK THIS FILE: the document holds a field that brings in a file from this computer ({Shorten(source)}). What the PDF shows there depends on that file, so check that part against the original.");
        }
    }

    /// <summary>
    /// True unless the address is plainly a file on this computer: a drive letter, a path beside the document, or file:///.
    /// Anything with another scheme (http, https, ftp and the rest), or naming a server (\\server\share, file://server/), counts as remote.
    /// So does a drive letter that is a mapped network drive.
    /// </summary>
    public static bool IsRemote(string target, Func<char, bool>? isNetworkDrive = null)
    {
        if (ElsewhereByAddress(target)) return true;
        var drive = Regex.Match(target.Trim().Trim('"').Trim().Replace('\\', '/'), @"^(?:file:/*(?:localhost/)?)?([A-Za-z]):", RegexOptions.IgnoreCase);
        return drive.Success && (isNetworkDrive ?? IsNetworkDrive)(drive.Groups[1].Value[0]);
    }

    static bool IsNetworkDrive(char letter)
    {
        try { return new DriveInfo(letter + ":\\").DriveType == DriveType.Network; }
        catch (Exception e) when (e is ArgumentException || e is IOException || e is UnauthorizedAccessException) { return false; }
    }

    static bool ElsewhereByAddress(string target)
    {
        string t = target.Trim().Trim('"').Trim();
        try { t = Uri.UnescapeDataString(t); } catch (UriFormatException) { }
        t = t.Replace('\\', '/');
        if (t.StartsWith("//")) return true;
        var scheme = Regex.Match(t, @"^([A-Za-z][A-Za-z0-9+.\-]*):");
        if (!scheme.Success) return false;                               // a path beside the document
        if (scheme.Groups[1].Length == 1) return false;                  // a drive letter
        if (!scheme.Groups[1].Value.Equals("file", StringComparison.OrdinalIgnoreCase)) return true;
        string rest = t[5..];
        if (!rest.StartsWith("//")) return false;                        // file:/C:/... or file:C:/...
        string afterSlashes = rest[2..];
        if (afterSlashes.StartsWith("//")) return true;                  // file:////server/share
        if (afterSlashes.StartsWith("/")) return false;                  // file:///C:/...
        string host = afterSlashes.Split('/')[0];
        if (Regex.IsMatch(host, "^[A-Za-z]:$")) return false;            // file://C:/...
        return !host.Equals("localhost", StringComparison.OrdinalIgnoreCase);
    }

    static string Shorten(string s) => s.Length <= 80 ? s : s[..77] + "...";
}
