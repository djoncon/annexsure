using System.Globalization;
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
/// the internet or a network share, or start another program. Such a document is refused, so that it is never
/// handed to Word. The file is only read.
///
/// The check allows what it knows to be harmless and refuses the rest. The parts of the document are found the
/// way Word finds them, through the file's own list of parts and the relationships between them, wherever in
/// the file they are kept. A kind of part, a kind of field, or a use of an outside address that is not on the
/// lists below is refused, not passed.
/// </summary>
public static class WordCheck
{
    const string RelationshipsSpace = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    const string RelationshipsSpaceStrict = "http://purl.oclc.org/ooxml/officeDocument/relationships";
    const string ContentTypesName = "[Content_Types].xml";

    static bool IsRelationshipsSpace(string space) => space == RelationshipsSpace || space == RelationshipsSpaceStrict;

    /// <summary>What the document part of a .docx or a .docm calls itself.</summary>
    static readonly HashSet<string> DocumentKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml",
        "application/vnd.ms-word.document.macroEnabled.main+xml",
    };

    /// <summary>The kinds of part a document may be made of, by the last word of the relationship that leads to each.</summary>
    static readonly HashSet<string> KnownParts = new(StringComparer.OrdinalIgnoreCase)
    {
        "officeDocument", "styles", "stylesWithEffects", "settings", "webSettings", "fontTable", "theme", "themeOverride", "numbering",
        "header", "footer", "footnotes", "endnotes", "comments", "commentsExtended", "commentsIds", "commentsExtensible", "people", "glossaryDocument",
        "customXml", "customXmlProps", "image", "hdphoto", "font",
        "chart", "chartEx", "chartStyle", "chartColorStyle", "chartUserShapes", "diagramData", "diagramLayout", "diagramQuickStyle", "diagramColors", "diagramDrawing",
        "oleObject", "package", "vbaProject", "wordVbaData", "keyMapCustomizations", "printerSettings",
        "core-properties", "extended-properties", "custom-properties", "thumbnail", "classificationlabels", "origin", "signature", "certificate",
    };

    /// <summary>Fields that show something worked out from the document itself.</summary>
    static readonly HashSet<string> HarmlessFields = new(StringComparer.OrdinalIgnoreCase)
    {
        "PAGE", "NUMPAGES", "SECTIONPAGES", "SECTION", "DATE", "TIME", "CREATEDATE", "SAVEDATE", "PRINTDATE", "EDITTIME",
        "AUTHOR", "TITLE", "SUBJECT", "KEYWORDS", "COMMENTS", "FILENAME", "FILESIZE", "LASTSAVEDBY", "NUMCHARS", "NUMWORDS", "REVNUM", "TEMPLATE",
        "USERNAME", "USERINITIALS", "USERADDRESS", "DOCPROPERTY", "DOCVARIABLE", "INFO",
        "REF", "PAGEREF", "NOTEREF", "STYLEREF", "SEQ", "TOC", "TOA", "TC", "TA", "XE", "INDEX", "HYPERLINK", "SET", "ASK", "FILLIN", "IF", "COMPARE", "QUOTE", "EQ",
        "SYMBOL", "ADVANCE", "FORMTEXT", "FORMCHECKBOX", "FORMDROPDOWN", "MERGEFIELD", "MERGEREC", "MERGESEQ", "NEXT", "NEXTIF", "SKIPIF", "ADDRESSBLOCK", "GREETINGLINE",
        "LISTNUM", "AUTONUM", "AUTONUMLGL", "AUTONUMOUT", "BARCODE", "DISPLAYBARCODE", "MERGEBARCODE", "CITATION", "BIBLIOGRAPHY", "PRINT", "PRIVATE", "SHAPE",
        "GOTOBUTTON", "MACROBUTTON", "AUTOTEXT", "AUTOTEXTLIST", "GLOSSARY", "BIDIOUTLINE", "ADDIN", "EMBED", "FTNREF",
    };
    /// <summary>
    /// Kinds of field that Word knows and this program refuses whatever else is so: a control is a program component that Word
    /// loads, and the others name a file outside the document. A bookmark of the same name does not make one of these a reference to it.
    /// </summary>
    static readonly HashSet<string> NeverABookmark = new(StringComparer.OrdinalIgnoreCase) { "CONTROL", "HTMLCONTROL", "HTMLACTIVEX", "DATA", "SUBSCRIBER", "PUBLISH" };
    static readonly HashSet<string> BringsIn = new(StringComparer.OrdinalIgnoreCase) { "INCLUDEPICTURE", "INCLUDETEXT", "INCLUDE", "IMPORT", "LINK", "RD" };
    static readonly HashSet<string> RunsAProgram = new(StringComparer.OrdinalIgnoreCase) { "DDE", "DDEAUTO" };

    // How an address outside the document can be used, by the element that names it.
    static readonly HashSet<string> ClickedOnly = new(StringComparer.Ordinal) { "hyperlink", "hlinkClick", "hlinkHover", "hlinkMouseOver" };
    static readonly HashSet<string> ShowsAPicture = new(StringComparer.Ordinal) { "blip", "svgBlip", "imagedata", "fill", "stroke" };
    static readonly HashSet<string> HoldsAnObject = new(StringComparer.Ordinal) { "OLEObject", "objectLink" };

    static ToolException NotWord() => new("this is not a Word document (or it is damaged)");
    static ToolException Damaged() => new("the document is damaged, so it could not be checked before opening");

    /// <summary>The file as Word sees it: its parts by name, what each calls itself, and which one is the document.</summary>
    sealed class Package
    {
        public readonly Dictionary<string, ZipArchiveEntry> Parts = new(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> _byExtension = new(StringComparer.OrdinalIgnoreCase), _byName = new(StringComparer.OrdinalIgnoreCase);
        public string Document = "";

        public string KindOf(string part) =>
            _byName.TryGetValue(part, out var kind) ? kind : _byExtension.TryGetValue(Path.GetExtension(part).TrimStart('.'), out kind) ? kind : "";

        public static Package Read(ZipArchive zip)
        {
            var package = new Package();
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith('/')) continue;
                // Two parts of one name: which of them Word would read cannot be known.
                if (!package.Parts.TryAdd(entry.FullName.Replace('\\', '/').TrimStart('/'), entry)) throw Damaged();
            }
            if (!package.Parts.TryGetValue(ContentTypesName, out var types) || !package.Parts.TryGetValue("_rels/.rels", out var top)) throw NotWord();
            using (var xml = Open(types))
                while (xml.Read())
                {
                    if (xml.NodeType != XmlNodeType.Element) continue;
                    if (xml.LocalName == "Default") package._byExtension[(xml.GetAttribute("Extension") ?? "").TrimStart('.')] = xml.GetAttribute("ContentType") ?? "";
                    else if (xml.LocalName == "Override") package._byName[(xml.GetAttribute("PartName") ?? "").TrimStart('/')] = xml.GetAttribute("ContentType") ?? "";
                }
            var documents = new List<string>();
            using (var xml = Open(top))
                while (xml.Read())
                    if (xml.NodeType == XmlNodeType.Element && xml.LocalName == "Relationship" && Kind(xml.GetAttribute("Type")) == "officeDocument")
                    {
                        if (IsExternal(xml.GetAttribute("TargetMode"))) throw NotWord();
                        documents.Add(Resolve("", xml.GetAttribute("Target") ?? "") ?? "");
                    }
            if (documents.Count != 1 || !package.Parts.ContainsKey(documents[0]) || !DocumentKinds.Contains(package.KindOf(documents[0]))) throw NotWord();
            package.Document = documents[0];
            return package;
        }
    }

    static string Kind(string? type) => type == null ? "" : type[(type.LastIndexOf('/') + 1)..];
    static bool IsExternal(string? mode) => string.Equals(mode?.Trim(), "External", StringComparison.OrdinalIgnoreCase);

    /// <summary>The part a relationship inside the file leads to, from the part that holds it. Null if it leads nowhere a part can be.</summary>
    static string? Resolve(string from, string target)
    {
        int cut = target.IndexOfAny(new[] { '#', '?' });
        if (cut >= 0) target = target[..cut];
        try { target = Uri.UnescapeDataString(target); } catch (UriFormatException) { return null; }
        target = target.Replace('\\', '/');
        var steps = new List<string>();
        if (!target.StartsWith('/') && from.Contains('/')) steps.AddRange(from[..from.LastIndexOf('/')].Split('/'));
        foreach (var step in target.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (step == ".") continue;
            if (step == "..") { if (steps.Count == 0) return null; steps.RemoveAt(steps.Count - 1); }
            else steps.Add(step);
        }
        return steps.Count == 0 ? null : string.Join('/', steps);
    }

    static bool IsRelationships(string part) => part.EndsWith(".rels", StringComparison.OrdinalIgnoreCase) && part.Contains("_rels/", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a part is to be read as XML: it calls itself XML, or it begins as XML does whatever it calls itself.
    /// A part is judged by what is in it, so that one kept under a misleading name or kind is still read.
    /// </summary>
    static bool LooksLikeXml(byte[] data, string kind)
    {
        if (SaysXml(kind)) return true;
        int i = 0;
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF) i = 3;
        else if (data.Length >= 2 && ((data[0] == 0xFF && data[1] == 0xFE) || (data[0] == 0xFE && data[1] == 0xFF))) i = 2;
        while (i < data.Length && data[i] is 0 or 0x20 or 0x09 or 0x0A or 0x0D) i++;
        return i < data.Length && data[i] == (byte)'<';
    }

    static bool SaysXml(string kind) =>
        kind.EndsWith("+xml", StringComparison.OrdinalIgnoreCase) || kind.Equals("application/xml", StringComparison.OrdinalIgnoreCase) || kind.Equals("text/xml", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A part that does not call itself XML, or that is a picture (an SVG, say, which may carry a document type declaration), is read
    /// leniently: if it turns out not to be XML after all, it is passed over. A part that calls itself XML and cannot be read stops the check.
    /// </summary>
    static bool IsLenient(string kind) => !SaysXml(kind) || kind.StartsWith("image/", StringComparison.OrdinalIgnoreCase);

    static byte[] Bytes(ZipArchiveEntry entry)
    {
        using var from = entry.Open();
        using var into = new MemoryStream();
        from.CopyTo(into);
        return into.ToArray();
    }

    static XmlReader Open(ZipArchiveEntry entry) =>
        XmlReader.Create(entry.Open(), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, CloseInput = true });

    static XmlReader Open(byte[] data, bool lenient) =>
        XmlReader.Create(new MemoryStream(data), new XmlReaderSettings { DtdProcessing = lenient ? DtdProcessing.Ignore : DtdProcessing.Prohibit, XmlResolver = null });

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
        catch (InvalidDataException) { throw NotWord(); }
        using (zip)
        {
            try
            {
                var package = Package.Read(zip);
                // Every part is read first, to learn how each address outside the document is used.
                var uses = new Dictionary<string, PartUses>(StringComparer.OrdinalIgnoreCase);
                foreach (var (name, entry) in package.Parts)
                {
                    if (name.Equals(ContentTypesName, StringComparison.OrdinalIgnoreCase) || IsRelationships(name)) continue;
                    byte[] data = Bytes(entry);
                    string kind = package.KindOf(name);
                    if (!LooksLikeXml(data, kind)) continue;
                    // What a part that is passed over had seemed to hold is not counted against the document.
                    var found = new WordFindings(new List<string>(), new List<string>());
                    try { uses[name] = Scan(data, IsLenient(kind), found, isNetworkDrive); }
                    catch (XmlException) when (IsLenient(kind)) { continue; }
                    findings.Refusals.AddRange(found.Refusals);
                    findings.Notes.AddRange(found.Notes);
                }
                // A field that is only a name shows what the bookmark of that name holds, which is in the document itself. Where the
                // document has no such bookmark, in any of its parts, the name is not known to be that, and the field is refused.
                var bookmarks = new HashSet<string>(uses.Values.SelectMany(u => u.Bookmarks), StringComparer.OrdinalIgnoreCase);
                foreach (var (name, refusal) in uses.Values.SelectMany(u => u.Names))
                    if (!bookmarks.Contains(name)) findings.Refusals.Add(refusal);
                foreach (var (name, entry) in package.Parts)
                {
                    if (!IsRelationships(name)) continue;
                    // word/_rels/document.xml.rels speaks for word/document.xml
                    int at = name.LastIndexOf("_rels/", StringComparison.OrdinalIgnoreCase);
                    string part = name[..at] + name[(at + 6)..^5];
                    Relationships(entry, part, package, findings, isNetworkDrive, uses.GetValueOrDefault(part));
                }
            }
            catch (Exception e) when (e is XmlException || e is InvalidDataException)
            {
                // A part that cannot be read cannot be checked, and a document that cannot be checked is not opened.
                throw Damaged();
            }
        }
        return new WordFindings(findings.Refusals.Distinct().ToList(), findings.Notes.Distinct().ToList());
    }

    /// <summary>
    /// What one part does with the relationships it names: every use of each, the links to pictures the document
    /// also holds a copy of and those it does not, and the linked objects that the working copy locks.
    /// </summary>
    sealed class PartUses
    {
        public readonly Dictionary<string, HashSet<string>> By = new(StringComparer.Ordinal);
        public readonly HashSet<string> WithCopy = new(StringComparer.Ordinal), WithoutCopy = new(StringComparer.Ordinal), Locked = new(StringComparer.Ordinal);
        /// <summary>The names of the bookmarks the part holds.</summary>
        public readonly HashSet<string> Bookmarks = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>Fields that are a single name and nothing this program knows, each with the refusal it earns unless the document holds a bookmark of that name.</summary>
        public readonly List<(string Name, string Refusal)> Names = new();
        public void Add(string id, string element)
        {
            if (!By.TryGetValue(id, out var elements)) By[id] = elements = new HashSet<string>(StringComparer.Ordinal);
            elements.Add(element);
        }
    }

    /// <summary>
    /// Writes a working copy of the document that shows what was last saved, whatever Word's own settings are:
    /// - every field, in every part, is marked as locked. Word fills in a date field afresh the moment it opens a
    ///   document, before anything can be done about it, unless the file itself says the field is locked. Page
    ///   numbers in headers and footers still count;
    /// - a request the document carries to bring its fields up to date is left out: the setting that asks for all
    ///   of them on opening, and the mark on a single field;
    /// - every object linked to another file is marked as locked, so Word does not bring it up to date;
    /// - where a picture is linked to a file and the document also holds its own copy, the link is left out, so
    ///   the copy is what is shown.
    /// The source is only read, and the copy must be a new file.
    /// </summary>
    public static void LockedCopy(string source, string copy)
    {
        using var input = new ZipArchive(new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read), ZipArchiveMode.Read);
        Package package;
        try { package = Package.Read(input); }
        catch (XmlException) { throw Damaged(); }
        using var output = new ZipArchive(new FileStream(copy, FileMode.CreateNew, FileAccess.Write), ZipArchiveMode.Create);
        foreach (var entry in input.Entries)
        {
            if (entry.FullName.EndsWith('/')) continue;
            string name = entry.FullName.Replace('\\', '/').TrimStart('/');
            byte[] data = Bytes(entry);
            string kind = package.KindOf(name);
            if (!name.Equals(ContentTypesName, StringComparison.OrdinalIgnoreCase) && !IsRelationships(name) && LooksLikeXml(data, kind))
            {
                try
                {
                    using var locked = new MemoryStream();
                    LockFields(data, IsLenient(kind), locked);
                    data = locked.ToArray();
                }
                catch (XmlException) when (IsLenient(kind)) { }
                catch (XmlException) { throw Damaged(); }
            }
            using var to = output.CreateEntry(entry.FullName).Open();
            to.Write(data, 0, data.Length);
        }
    }

    /// <summary>Copies one part exactly, but for the changes LockedCopy describes.</summary>
    static void LockFields(byte[] from, bool lenient, Stream to)
    {
        using var xml = Open(from, lenient);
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
                    if (local == "updateFields")
                    {
                        // The request to bring every field up to date on opening is left out, with anything inside it.
                        // Reading the element to its end leaves the reader on that end, and the loop then moves past it.
                        if (!empty) using (var inside = xml.ReadSubtree()) while (inside.Read()) { }
                        break;
                    }
                    var attributes = new List<(string Prefix, string Local, string Space, string Value)>();
                    if (xml.MoveToFirstAttribute())
                    {
                        do attributes.Add((xml.Prefix, xml.LocalName, xml.NamespaceURI, xml.Value)); while (xml.MoveToNextAttribute());
                        xml.MoveToElement();
                    }
                    string Value(string name, Func<string, bool>? inSpace = null) => attributes.FirstOrDefault(a => a.Local == name && (inSpace == null || inSpace(a.Space))).Value ?? "";

                    bool field = local == "fldSimple" || (local == "fldChar" && Value("fldCharType") == "begin");
                    if (field) attributes.RemoveAll(a => a.Local == "fldLock");
                    if (local is "fldSimple" or "fldChar") attributes.RemoveAll(a => a.Local == "dirty");
                    // A picture that is both kept in the document and linked to a file: the link is left out.
                    if (local == "blip" && Value("embed", IsRelationshipsSpace).Length > 0) attributes.RemoveAll(a => a.Local == "link" && IsRelationshipsSpace(a.Space));
                    if (local == "imagedata" && Value("id", IsRelationshipsSpace).Length > 0) attributes.RemoveAll(a => a.Local == "href" && IsRelationshipsSpace(a.Space));
                    bool linkedObject = local == "OLEObject" && Value("Type").Equals("Link", StringComparison.OrdinalIgnoreCase);
                    if (linkedObject) attributes.RemoveAll(a => a.Local == "UpdateMode");
                    // The same object written the newer way keeps its settings as attributes.
                    bool objectLink = local == "objectLink";
                    if (objectLink) attributes.RemoveAll(a => a.Local is "updateMode" or "lockedField");
                    bool lockMark = objectAt >= 0 && local == "LockedField" && depth == objectAt + 1;
                    // The mark belongs before the object's field codes, if it has not come by then.
                    if (objectAt >= 0 && depth == objectAt + 1 && local == "FieldCodes" && !lockWritten) WriteLock();

                    w.WriteStartElement(prefix, local, space);
                    foreach (var a in attributes) w.WriteAttributeString(a.Prefix, a.Local, a.Space, a.Value);
                    if (field) w.WriteAttributeString(prefix.Length > 0 ? prefix : null, "fldLock", space, "true");
                    if (objectLink)
                    {
                        w.WriteAttributeString(prefix.Length > 0 ? prefix : null, "updateMode", space, "onCall");
                        w.WriteAttributeString(prefix.Length > 0 ? prefix : null, "lockedField", space, "true");
                    }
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

    /// <summary>
    /// A document says in its relationship parts what it is made of and what it uses from outside itself. A part
    /// inside the file must be of a known kind. An address outside it is judged by how the document uses it, not
    /// by what the relationship calls itself: a link the reader clicks is harmless, and anything else is loaded.
    /// </summary>
    static void Relationships(ZipArchiveEntry entry, string part, Package package, WordFindings findings, Func<char, bool>? isNetworkDrive, PartUses? uses)
    {
        using var xml = Open(entry);
        while (xml.Read())
        {
            if (xml.NodeType != XmlNodeType.Element || xml.LocalName != "Relationship") continue;
            string kind = Kind(xml.GetAttribute("Type")), target = xml.GetAttribute("Target") ?? "", id = xml.GetAttribute("Id") ?? "", mode = (xml.GetAttribute("TargetMode") ?? "Internal").Trim();
            if (!IsExternal(mode))
            {
                if (!mode.Equals("Internal", StringComparison.OrdinalIgnoreCase))
                    findings.Refusals.Add($"the document says where one of its parts is in a way this program does not know ('{Shorten(mode)}'), so it could not be checked. The document was not opened");
                else if (kind.Equals("aFChunk", StringComparison.OrdinalIgnoreCase))
                    findings.Refusals.Add("the document sets in a piece of another document (an 'altChunk'), which Word would read in on opening and which could not be checked. The document was not opened");
                else if (!KnownParts.Contains(kind))
                    findings.Refusals.Add($"the document has a part of a kind this program does not know ('{Shorten(kind)}'), so it could not be checked. The document was not opened");
                else if (Resolve(part, target) is not string inside || !package.Parts.ContainsKey(inside))
                    findings.Refusals.Add($"the document names a part that is not in the file ({Shorten(target)}), so it could not be checked. The document was not opened");
                continue;
            }

            // How the document uses the address. Used nowhere, it is taken for what the relationship calls itself.
            var elements = uses != null && uses.By.TryGetValue(id, out var found) ? found : new HashSet<string>();
            var ways = new HashSet<string>();
            foreach (var element in elements)
                ways.Add(ClickedOnly.Contains(element) ? "click" : element == "attachedTemplate" ? "template" : ShowsAPicture.Contains(element) ? "picture" : HoldsAnObject.Contains(element) ? "object" : "other");
            if (ways.Count == 0)
                ways.Add(kind.ToLowerInvariant() switch { "hyperlink" => "click", "attachedtemplate" => "template", "image" => "picture", "oleobject" => "object", _ => "other" });
            bool remote = IsRemote(target, isNetworkDrive);
            foreach (var way in ways)
            {
                if (way == "click") continue;
                string what = way switch
                {
                    "template" => "a template",
                    "picture" => "a picture",
                    "object" => "a linked object",
                    _ => kind.ToLowerInvariant() switch { "subdocument" => "another document", "frame" => "a web page", _ => "other content" },
                };
                if (remote)
                    findings.Refusals.Add($"the document links to {what} kept on the internet or a network share ({Shorten(target)}). Word would fetch it on opening the document, so the document was not opened");
                else if (way == "other")
                    findings.Refusals.Add($"the document uses {what} kept outside it ({Shorten(target)}) in a way this program does not know, so what Word would do with it could not be checked. The document was not opened");
                else if (way == "template")
                    findings.Notes.Add($"The document is attached to a template on this computer ({Shorten(target)}).");
                else if (way == "picture" && uses != null && uses.WithCopy.Contains(id) && !uses.WithoutCopy.Contains(id))
                    findings.Notes.Add($"The document links to a picture kept outside it, on this computer ({Shorten(target)}), and also holds its own copy of that picture. The link was left out of the working copy, so the PDF shows the picture as it was saved in the document.");
                else if (way == "object" && uses != null && uses.Locked.Contains(id))
                    findings.Notes.Add($"CHECK THIS FILE: the document holds an object linked to another file on this computer ({Shorten(target)}). The object was locked in the working copy so that Word would not bring it up to date, and the PDF should show it as last saved. Check that part against the original.");
                else if (way == "object" && elements.Count > 0)
                    findings.Refusals.Add($"the document holds an object that takes its content from another file ({Shorten(target)}) and is not marked as a linked object, so it could not be locked. The document was not opened");
                else if (way == "object")
                    findings.Notes.Add($"CHECK THIS FILE: the document names another file on this computer as the source of a linked object ({Shorten(target)}), though nothing in the document was found to use it. Check the PDF against the original.");
                else
                    // The picture is not in the document, so what the PDF shows depends on what is at that place on this computer.
                    findings.Notes.Add($"CHECK THIS FILE: the document links to {what} kept outside it, on this computer ({Shorten(target)}). What the PDF shows there depends on that file, so check that part against the original.");
            }
        }
    }

    /// <summary>
    /// Reads one part for what could make Word fetch something: its fields, and its uses of relationships. A field's
    /// instruction may be cut into any number of pieces, in one run or many, so every piece is gathered before the
    /// field is judged.
    /// </summary>
    static PartUses Scan(byte[] data, bool lenient, WordFindings findings, Func<char, bool>? isNetworkDrive)
    {
        var uses = new PartUses();
        // Each field still open: its own instruction so far, whether another field lies inside it, and whether that one came before any word of its own.
        var open = new Stack<(StringBuilder Text, bool Nested, bool NameWorkedOut)>();
        void Inner()
        {
            if (open.Count == 0) return;
            var outer = open.Pop();
            open.Push((outer.Text, true, outer.NameWorkedOut || outer.Text.ToString().Trim().Length == 0));
        }
        bool inInstruction = false;
        using var xml = Open(data, lenient);
        while (xml.Read())
        {
            switch (xml.NodeType)
            {
                case XmlNodeType.Text:
                case XmlNodeType.CDATA:
                case XmlNodeType.Whitespace:
                case XmlNodeType.SignificantWhitespace:
                    if (inInstruction && open.Count > 0) open.Peek().Text.Append(xml.Value);
                    continue;
                case XmlNodeType.EndElement:
                    if (xml.LocalName is "instrText" or "delInstrText") inInstruction = false;
                    continue;
                case XmlNodeType.Element: break;
                default: continue;
            }
            string local = xml.LocalName;
            bool empty = xml.IsEmptyElement;
            string state = "", instruction = "", type = "", link = "", kept = "", objectId = "", named = "";
            if (xml.MoveToFirstAttribute())
            {
                do
                {
                    if (IsRelationshipsSpace(xml.NamespaceURI))
                    {
                        uses.Add(xml.Value, local);
                        if (local is "blip" or "svgBlip" && xml.LocalName == "link" || local == "imagedata" && xml.LocalName == "href") link = xml.Value;
                        else if (local is "blip" or "svgBlip" && xml.LocalName == "embed" || local == "imagedata" && xml.LocalName == "id") kept = xml.Value;
                        if (local is "OLEObject" or "objectLink" && xml.LocalName == "id") objectId = xml.Value;
                    }
                    else if (xml.LocalName == "fldCharType") state = xml.Value;
                    else if (xml.LocalName == "instr") instruction = xml.Value;
                    else if (xml.LocalName == "Type") type = xml.Value;
                    else if (xml.LocalName == "name") named = xml.Value;
                } while (xml.MoveToNextAttribute());
                xml.MoveToElement();
            }
            switch (local)
            {
                case "bookmarkStart":
                    if (named.Length > 0) uses.Bookmarks.Add(named);
                    break;
                case "altChunk":
                    findings.Refusals.Add("the document sets in a piece of another document (an 'altChunk'), which Word would read in on opening and which could not be checked. The document was not opened");
                    break;
                case "fldSimple":
                    Inner();
                    Field(instruction, false, false, findings, isNetworkDrive, uses);
                    break;
                case "blip":
                case "svgBlip":
                case "imagedata":
                    if (link.Length > 0) (kept.Length > 0 ? uses.WithCopy : uses.WithoutCopy).Add(link);
                    // A picture 'kept' at an address outside the document is not kept at all.
                    if (kept.Length > 0) uses.WithoutCopy.Add(kept);
                    break;
                case "OLEObject":
                    if (objectId.Length > 0 && type.Equals("Link", StringComparison.OrdinalIgnoreCase)) uses.Locked.Add(objectId);
                    break;
                case "objectLink":
                    if (objectId.Length > 0) uses.Locked.Add(objectId);
                    break;
                case "fldChar":
                    if (state == "begin")
                    {
                        Inner();
                        open.Push((new StringBuilder(), false, false));
                    }
                    else if (state == "end" && open.Count > 0)
                    {
                        var done = open.Pop();
                        Field(done.Text.ToString(), done.Nested, done.NameWorkedOut, findings, isNetworkDrive, uses);
                    }
                    break;
                case "instrText":
                case "delInstrText":
                    inInstruction = !empty;
                    break;
            }
        }
        while (open.Count > 0) { var left = open.Pop(); Field(left.Text.ToString(), left.Nested, left.NameWorkedOut, findings, isNetworkDrive, uses); }
        return uses;
    }

    /// <summary>Judges one field by its instruction: what kind it is, and where anything it brings in comes from.</summary>
    static void Field(string instruction, bool nested, bool nameWorkedOut, WordFindings findings, Func<char, bool>? isNetworkDrive, PartUses uses)
    {
        string text = instruction.Trim();
        // A field of no kind this program knows is refused, unless it is a single name (letters, figures and underscores, with
        // nothing written hard against it) and the document turns out to hold a bookmark of that name: that is decided once every part is read.
        void Unknown(string refusal)
        {
            var name = Regex.Match(text, @"^\w+(?=$|[\s\\])");
            if (name.Success && !NeverABookmark.Contains(name.Value)) uses.Names.Add((name.Value, refusal));
            else findings.Refusals.Add(refusal);
        }
        if (nameWorkedOut)
        {
            findings.Refusals.Add("the document holds a field whose kind is worked out by another field, so what it does could not be checked. The document was not opened");
            return;
        }
        if (text.Length == 0 || text[0] == '=') return;                  // an empty field, or a sum
        // The field's kind is the run of letters it begins with. Whatever is written hard against them (a switch, a quotation mark) is not part of it.
        var kind = Regex.Match(text, "^[A-Za-z]+");
        if (!kind.Success)
        {
            Unknown($"the document holds a field this program could not read ('{Shorten(Printable(text))}'), so it could not be checked. The document was not opened");
            return;
        }
        string name = kind.Value.ToUpperInvariant();
        if (RunsAProgram.Contains(name))
        {
            findings.Refusals.Add($"the document holds a {name} field, which asks Word to start another program. The document was not opened");
            return;
        }
        if (name == "DATABASE")
        {
            findings.Refusals.Add("the document holds a DATABASE field, which asks Word to fetch records from a database. The document was not opened");
            return;
        }
        if (!BringsIn.Contains(name))
        {
            if (!HarmlessFields.Contains(name))
                Unknown($"the document holds a field of a kind this program does not know ('{Shorten(name)}'), so what it does could not be checked. The document was not opened");
            return;
        }
        if (nested)
        {
            findings.Refusals.Add($"the document holds an {name} field whose source is worked out by another field, so where it leads could not be checked. The document was not opened");
            return;
        }
        // What follows the kind: words in quotation marks, and words without. A switch is a backslash and a letter (\d).
        // A path has its backslashes doubled (C:\\folder, \\\\server\\share).
        var words = Regex.Matches(text[kind.Length..], "\"([^\"]*)\"?|[^\\s\"]+").Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Value).ToList();
        var sources = words.Where(w => !(w.Length >= 2 && w[0] == '\\' && w[1] != '\\')).Select(w => w.Replace("\\\\", "\\")).ToList();
        // A LINK field gives the kind of object first (Excel.Sheet.12, say), and only then the file.
        if (name == "LINK" && sources.Count > 0) sources.RemoveAt(0);
        foreach (var source in sources)
        {
            if (IsRemote(source, isNetworkDrive))
                findings.Refusals.Add($"the document holds a field that brings in content from the internet or a network share ({Shorten(Printable(source))}). Word would fetch it, so the document was not opened");
            else if (source.Contains('\\') || source.Contains('/') || source.Contains('.'))
                findings.Notes.Add($"CHECK THIS FILE: the document holds a field that brings in a file from this computer ({Shorten(source)}). What the PDF shows there depends on that file, so check that part against the original.");
        }
    }

    /// <summary>
    /// True unless the address is plainly a file on this computer. Only three forms are taken as that: a path that begins
    /// with a drive letter (C:\folder\file), the same after file:/// or file://localhost/, and a path beside the document
    /// with no drive, no leading slash and no colon. Anything else counts as remote, whatever it turns out to be: another
    /// scheme, a server's name, a device path, an address with odd characters in it. So does a drive letter that is a
    /// mapped network drive.
    /// </summary>
    public static bool IsRemote(string target, Func<char, bool>? isNetworkDrive = null)
    {
        string t = target.Trim(' ');
        if (t.Length >= 2 && t[0] == '"' && t[^1] == '"') t = t[1..^1].Trim(' ');
        if (!PlainLocal(t, out char? drive)) return true;
        // The address may be written with %-codes, which Word reads back into characters. It has to be plain both ways.
        string decoded;
        try { decoded = Uri.UnescapeDataString(t); } catch (UriFormatException) { return true; }
        if (decoded != t && (!PlainLocal(decoded, out drive) || Regex.IsMatch(decoded, "%[0-9A-Fa-f]{2}"))) return true;
        return drive is char letter && (isNetworkDrive ?? IsNetworkDrive)(letter);
    }

    static bool PlainLocal(string t, out char? drive)
    {
        drive = null;
        foreach (char c in t)
        {
            if (c is '<' or '>' or '"' or '|' or '?' or '*') return false;
            if (c != ' ' && (char.IsControl(c) || char.IsWhiteSpace(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned)) return false;
        }
        var file = Regex.Match(t, @"^file://(localhost)?/(?=[A-Za-z]:)", RegexOptions.IgnoreCase);
        string path = file.Success ? t[file.Length..] : t;
        var lettered = Regex.Match(path, @"^([A-Za-z]):[\\/]");
        if (lettered.Success)
        {
            string rest = path[3..];
            if (rest.Contains(':') || rest.StartsWith('\\') || rest.StartsWith('/')) return false;
            drive = lettered.Groups[1].Value[0];
            return true;
        }
        // Beside the document: nothing that could be a scheme, a drive, a server or a device.
        return !path.Contains(':') && !path.StartsWith('\\') && !path.StartsWith('/');
    }

    static bool IsNetworkDrive(char letter)
    {
        try { return new DriveInfo(letter + ":\\").DriveType == DriveType.Network; }
        catch (Exception e) when (e is ArgumentException || e is IOException || e is UnauthorizedAccessException) { return false; }
    }

    /// <summary>Text from a document, made safe to show in a message: anything that is not an ordinary character is shown as a dot.</summary>
    static string Printable(string s) => string.Concat(s.Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.Surrogate ? '.' : c));

    static string Shorten(string s) => (s = Printable(s)).Length <= 80 ? s : s[..77] + "...";
}
