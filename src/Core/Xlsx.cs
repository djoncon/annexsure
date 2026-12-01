using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace AnnexureTools;

/// <summary>
/// Reads the cell values of an .xlsx workbook using only what ships with .NET
/// (an .xlsx file is a zip archive of XML files). Read-only: the file is never modified.
/// </summary>
public static class XlsxReader
{
    static readonly XNamespace S = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    static readonly XNamespace PR = "http://schemas.openxmlformats.org/package/2006/relationships";

    /// <summary>Sheet name -> rows -> cells. A cell is null, string, double, bool or DateTime.</summary>
    public static Dictionary<string, List<List<object?>>> Read(string path)
    {
        var result = new Dictionary<string, List<List<object?>>>(StringComparer.OrdinalIgnoreCase);
        FileStream fs;
        try { fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite); }
        catch (IOException e) { throw new ToolException($"The spreadsheet could not be opened ({e.Message}). Close it in Excel and try again."); }
        using (fs)
        {
            ZipArchive zip;
            try { zip = new ZipArchive(fs, ZipArchiveMode.Read); }
            catch (InvalidDataException) { throw new ToolException("This is not an .xlsx spreadsheet (or it is damaged). Save it from Excel as 'Excel Workbook (.xlsx)'."); }
            using (zip)
            {
                var shared = ReadSharedStrings(zip);
                var dateStyles = ReadDateStyles(zip);
                var wb = Load(zip, "xl/workbook.xml") ?? throw new ToolException("The spreadsheet has no workbook part.");
                var rels = Load(zip, "xl/_rels/workbook.xml.rels");
                var targets = rels?.Root?.Elements(PR + "Relationship")
                    .ToDictionary(e => (string)e.Attribute("Id")!, e => (string)e.Attribute("Target")!) ?? new();
                bool date1904 = (string?)wb.Root?.Element(S + "workbookPr")?.Attribute("date1904") is "1" or "true";
                foreach (var sh in wb.Root!.Element(S + "sheets")?.Elements(S + "sheet") ?? Enumerable.Empty<XElement>())
                {
                    string name = ((string?)sh.Attribute("name") ?? "").Trim();
                    string rid = (string?)sh.Attribute(R + "id") ?? "";
                    if (!targets.TryGetValue(rid, out var target)) continue;
                    string part = target.StartsWith('/') ? target.TrimStart('/') : "xl/" + target;
                    var doc = Load(zip, part);
                    if (doc == null) continue;
                    result[name] = ReadSheet(doc, shared, dateStyles, date1904);
                }
            }
        }
        return result;
    }

    static XDocument? Load(ZipArchive zip, string name)
    {
        var e = zip.GetEntry(name);
        if (e == null) return null;
        using var s = e.Open();
        return XDocument.Load(s);
    }

    static List<string> ReadSharedStrings(ZipArchive zip)
    {
        var doc = Load(zip, "xl/sharedStrings.xml");
        var list = new List<string>();
        if (doc?.Root == null) return list;
        foreach (var si in doc.Root.Elements(S + "si")) list.Add(RichText(si));
        return list;
    }

    // Text of an <si> or <is> element, ignoring phonetic runs.
    static string RichText(XElement e)
    {
        var sb = new StringBuilder();
        foreach (var t in e.Descendants(S + "t"))
            if (t.Parent?.Name != S + "rPh") sb.Append(t.Value);
        return sb.ToString();
    }

    static HashSet<int> ReadDateStyles(ZipArchive zip)
    {
        var set = new HashSet<int>();
        var doc = Load(zip, "xl/styles.xml");
        if (doc?.Root == null) return set;
        var custom = new Dictionary<int, string>();
        foreach (var nf in doc.Root.Element(S + "numFmts")?.Elements(S + "numFmt") ?? Enumerable.Empty<XElement>())
            custom[(int)nf.Attribute("numFmtId")!] = (string?)nf.Attribute("formatCode") ?? "";
        int i = 0;
        foreach (var xf in doc.Root.Element(S + "cellXfs")?.Elements(S + "xf") ?? Enumerable.Empty<XElement>())
        {
            int id = (int?)xf.Attribute("numFmtId") ?? 0;
            bool isDate = (id >= 14 && id <= 22) || (id >= 45 && id <= 47);
            if (!isDate && custom.TryGetValue(id, out var code))
            {
                // strip quoted text and bracketed sections, then look for date letters
                var c = System.Text.RegularExpressions.Regex.Replace(code, "\"[^\"]*\"|\\[[^\\]]*\\]", "");
                isDate = c.IndexOfAny(new[] { 'd', 'y', 'D', 'Y' }) >= 0 || (c.Contains('m') && !c.Contains('#') && !c.Contains('0'));
            }
            if (isDate) set.Add(i);
            i++;
        }
        return set;
    }

    static List<List<object?>> ReadSheet(XDocument doc, List<string> shared, HashSet<int> dateStyles, bool date1904)
    {
        var rows = new List<List<object?>>();
        var data = doc.Root?.Element(S + "sheetData");
        if (data == null) return rows;
        foreach (var row in data.Elements(S + "row"))
        {
            int r = (int?)row.Attribute("r") ?? rows.Count + 1;
            while (rows.Count < r) rows.Add(new List<object?>());
            var cells = rows[r - 1];
            int next = 0;
            foreach (var c in row.Elements(S + "c"))
            {
                int col = ColumnIndex((string?)c.Attribute("r")) ?? next;
                while (cells.Count <= col) cells.Add(null);
                cells[col] = CellValue(c, shared, dateStyles, date1904);
                next = col + 1;
            }
        }
        return rows;
    }

    static int? ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference)) return null;
        int n = 0, i = 0;
        while (i < reference.Length && char.IsLetter(reference[i])) { n = n * 26 + (char.ToUpperInvariant(reference[i]) - 'A' + 1); i++; }
        return n == 0 ? null : n - 1;
    }

    static object? CellValue(XElement c, List<string> shared, HashSet<int> dateStyles, bool date1904)
    {
        string type = (string?)c.Attribute("t") ?? "n";
        string? v = c.Element(S + "v")?.Value;
        switch (type)
        {
            case "s": return v != null && int.TryParse(v, out int i) && i >= 0 && i < shared.Count ? shared[i] : null;
            case "inlineStr": { var isEl = c.Element(S + "is"); return isEl == null ? null : RichText(isEl); }
            case "str": return v;
            case "b": return v == "1";
            case "e": return null;
            default:
                if (string.IsNullOrWhiteSpace(v)) return null;
                if (!double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double d)) return v;
                int style = (int?)c.Attribute("s") ?? 0;
                if (dateStyles.Contains(style))
                {
                    try { return (date1904 ? new DateTime(1904, 1, 1) : new DateTime(1899, 12, 30)).AddDays(d); }
                    catch (ArgumentOutOfRangeException) { return d; }
                }
                return d;
        }
    }
}

/// <summary>Writes a simple .xlsx workbook (text and number cells, bold header row, column widths).</summary>
public static class XlsxWriter
{
    public sealed record Sheet(string Name, IReadOnlyList<IReadOnlyList<object?>> Rows, IReadOnlyList<double>? Widths = null,
                               bool BoldFirstRow = true, bool BoldFirstColumn = false);

    public static void Write(string path, IReadOnlyList<Sheet> sheets)
    {
        if (File.Exists(path)) throw new ToolException($"'{Path.GetFileName(path)}' already exists. It was not overwritten.");
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        using var zip = new ZipArchive(fs, ZipArchiveMode.Create);
        Put(zip, "[Content_Types].xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
            "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
            string.Concat(sheets.Select((_, i) => $"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>")) +
            "</Types>");
        Put(zip, "_rels/.rels",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
        Put(zip, "xl/workbook.xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>" +
            string.Concat(sheets.Select((s, i) => $"<sheet name=\"{Esc(s.Name)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>")) + "</sheets></workbook>");
        Put(zip, "xl/_rels/workbook.xml.rels",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            string.Concat(sheets.Select((_, i) => $"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>")) +
            $"<Relationship Id=\"rId{sheets.Count + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
        // style 0 = normal, 1 = bold, 2 = wrapped text
        Put(zip, "xl/styles.xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
            "<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>" +
            "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills>" +
            "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
            "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
            "<cellXfs count=\"3\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +
            "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +
            "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyAlignment=\"1\"><alignment wrapText=\"1\" vertical=\"top\"/></xf></cellXfs>" +
            "<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>");
        for (int i = 0; i < sheets.Count; i++) Put(zip, $"xl/worksheets/sheet{i + 1}.xml", SheetXml(sheets[i]));
    }

    static string SheetXml(Sheet s)
    {
        var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
        if (s.BoldFirstRow) sb.Append("<sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews>");
        if (s.Widths is { Count: > 0 })
        {
            sb.Append("<cols>");
            for (int i = 0; i < s.Widths.Count; i++)
                sb.Append(CultureInfo.InvariantCulture, $"<col min=\"{i + 1}\" max=\"{i + 1}\" width=\"{s.Widths[i]}\" customWidth=\"1\"/>");
            sb.Append("</cols>");
        }
        sb.Append("<sheetData>");
        for (int r = 0; r < s.Rows.Count; r++)
        {
            sb.Append($"<row r=\"{r + 1}\">");
            for (int c = 0; c < s.Rows[r].Count; c++)
            {
                var v = s.Rows[r][c];
                if (v == null || (v is string str && str.Length == 0)) continue;
                string reference = ColumnName(c) + (r + 1);
                int style = (s.BoldFirstRow && r == 0) || (s.BoldFirstColumn && c == 0) ? 1 : 0;
                if (v is double or int or long)
                    sb.Append(CultureInfo.InvariantCulture, $"<c r=\"{reference}\" s=\"{style}\"><v>{Convert.ToDouble(v, CultureInfo.InvariantCulture)}</v></c>");
                else
                    sb.Append($"<c r=\"{reference}\" s=\"{style}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Esc(v.ToString() ?? "")}</t></is></c>");
            }
            sb.Append("</row>");
        }
        sb.Append("</sheetData></worksheet>");
        return sb.ToString();
    }

    static string ColumnName(int index)
    {
        string name = "";
        for (index++; index > 0; index = (index - 1) / 26) name = (char)('A' + (index - 1) % 26) + name;
        return name;
    }

    static string Esc(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (char ch in s)
        {
            switch (ch)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                default: if (ch >= ' ' || ch == '\t' || ch == '\n') sb.Append(ch); break;
            }
        }
        return sb.ToString();
    }

    static void Put(ZipArchive zip, string name, string content)
    {
        var e = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var w = new StreamWriter(e.Open(), new UTF8Encoding(false));
        w.Write(content);
    }
}

/// <summary>An error whose message is meant to be read by the person using the tool.</summary>
public sealed class ToolException : Exception
{
    public ToolException(string message) : base(message) { }
}
