namespace AnnexureTools;

/// <summary>Writes a "Bundle list" spreadsheet: blank, or pre-filled from the files in a folder.</summary>
public static class ListMaker
{
    public static readonly string[] HowTo =
    {
        "Annexsure - how to use this list",
        "",
        "1. Keep this spreadsheet in a folder with the documents for one bundle (PDFs or pictures). One folder per bundle.",
        "2. Fill in the Settings sheet. Leave 'First annexure page number' as auto to start after the last front document.",
        "3. List the annexures on the Annexures sheet, one row per file, in order. A row with no Letter continues the annexure above it.",
        "4. Optional: list signed scans (submissions, affidavit) on the Front documents sheet. They go in front, unchanged. Put the affidavit last.",
        "5. Save and close this spreadsheet, then drag it onto Annexsure.exe.",
        "6. A new Output folder appears beside this spreadsheet with the bundle, the annexures alone, an index and a build log.",
        "   To start a list quickly, drag a folder (or several PDFs and pictures at once) onto Annexsure.exe.",
        "",
        "Nothing here leaves this computer. The tool makes no internet connection and never changes your source files.",
        "",
        "Pages column: leave blank for the whole file, or give a range such as 1-3, 5.",
        "Flatten column: Yes turns each page of that file into a picture, so no hidden text or layers remain. Use it for anything redacted.",
        "    A black box drawn over text does NOT remove the text unless the page is flattened.",
        "Pages with form fields, comments or stamps are turned into pictures automatically, because those only show that way. The log says which.",
        "Heading styles: Label, Certificate, Certificate (both sign), Reference (for a letter - nothing to sign), None. See the Settings sheet.",
        "The two Certificate styles also make a 'pages to sign' PDF. Leave Place and Date blank to get lines to write them in by hand.",
        "Replace pages sheet: swap in a scanned page after signing. Give EITHER a Bundle page (position in the finished PDF)",
        "    OR an Annexure letter and Page (1 = that annexure's first page).",
        "Emails (.eml, .msg) have to be turned into PDFs first: drag them onto Annexsure.exe. Each PDF, and the email's attachments, appear in a new",
        "    'Converted to PDF' folder beside the emails, with a log. The PDF is a reading copy: the email itself remains the record.",
        "    Check each PDF against its email, and read what the log says wherever it says CHECK THIS FILE. Then move the PDF into this folder and list it.",
        "    An email the log lists as NOT CONVERTED has no PDF. Open it in a mail program, print it to a PDF from there, and check that PDF.",
        "Word documents have to be saved as PDFs by hand: open each in Word and save it as a PDF. Word fills in an automatic date with today's date",
        "    when it opens a document, so check every date in the PDF against the original.",
        "Always open the finished bundle and check it before it is filed or served.",
    };

    /// <summary>The Settings sheet. Where the service's defaults give a value for a setting, that value replaces the built-in one.</summary>
    public static List<IReadOnlyList<object?>> SettingsRows(ServiceDefaults? defaults = null)
    {
        var rows = BuiltInSettings();
        if (defaults != null)
            for (int i = 1; i < rows.Count; i++)
                if (defaults.Values.TryGetValue(Text.S(rows[i][0]), out var value))
                    rows[i] = new object?[] { rows[i][0], value, rows[i][2] };
        return rows;
    }

    static List<IReadOnlyList<object?>> BuiltInSettings() => new()
    {
        new object?[] { "Setting", "Value", "What it means" },
        new object?[] { "Case title", "", "Shown on the index only. May be left blank." },
        new object?[] { "Document", "affidavit", "The word used in the heading, e.g. affidavit or statement." },
        new object?[] { "Deponent", "", "Full name of the person making the affidavit. For the Reference style: who the letter is from." },
        new object?[] { "Sworn or affirmed", "affirmed", "sworn or affirmed." },
        new object?[] { "Place", "", "Where it was sworn or affirmed. Blank leaves a line to fill in by hand." },
        new object?[] { "Date", "", "Date sworn or affirmed, e.g. 1 December 2026. Blank leaves a line to fill in by hand. For the Reference style: the date of the letter." },
        new object?[] { "Heading style", "Label", "Label = identifying sentence only. Certificate = adds 'before me:' and a line for the witness. Certificate (both sign) = lines for the deponent and the witness. Reference = for a letter or other unsworn document: '...referred to in the letter from X dated D', nothing to sign. None = letter only." },
        new object?[] { "Annexure word", "Annexure", "Annexure, Exhibit, Attachment or Enclosure." },
        new object?[] { "Witness name", "", "Optional, Certificate styles only. Printed under the witness's signature line." },
        new object?[] { "Witness capacity", "", "Optional, e.g. Solicitor, or Justice of the Peace (NSW) no. 123456." },
        new object?[] { "Witness address", "", "Optional. Printed under the name and capacity." },
        new object?[] { "Witness detail lines", "No", "Yes prints 'Name:' and 'Capacity:' with lines to write on, when the three rows above are blank." },
        new object?[] { "First annexure page number", "auto", "auto = the page after the last front document. Or type a number." },
        new object?[] { "Page number format", "Page {n}", "{n} is replaced by the number. Example: Page {n}  or just  {n}" },
        new object?[] { "Footer text", "", "Optional small text at the bottom left of each annexure page." },
        new object?[] { "Output name", "Bundle", "Name of the finished PDF." },
        new object?[] { "Size limit (MB)", "", "Optional. If the bundle is larger, a second, smaller copy is made under this size. Its annexure pages are pictures (text cannot be selected)." },
        new object?[] { "Index at front of bundle", "No", "Yes puts the index page at the very front, with each entry clickable. The index is always saved separately as well." },
    };

    /// <summary>Every name the Settings sheet may carry in its first column (including the heading row).</summary>
    public static IEnumerable<string> SettingNames => BuiltInSettings().Select(r => (string)r[0]!);

    /// <summary>
    /// Creates the list. If files is non-empty, the Annexures sheet is pre-filled, lettered A, B, C in the order given.
    /// With a service's defaults, the Settings sheet starts from them, and the list carries a Wording sheet if the service has its own wording.
    /// Any front files are listed on the Front documents sheet.
    /// </summary>
    public static void Write(string path, IReadOnlyList<string> files, ServiceDefaults? defaults = null, IReadOnlyList<string>? front = null)
    {
        var frontRows = new List<IReadOnlyList<object?>> { new object?[] { "File", "Description" } };
        foreach (var file in front ?? Array.Empty<string>()) frontRows.Add(new object?[] { file, Describe(file) });
        var annex = new List<IReadOnlyList<object?>> { new object?[] { "Letter", "Description", "File", "Pages", "Flatten" } };
        for (int i = 0; i < files.Count; i++)
            annex.Add(new object?[] { Text.Letter(i), Describe(files[i]), files[i], "", "" });
        bool ownWording = defaults != null && defaults.Phrases.IsCustom;
        var howTo = HowTo.ToList();
        if (ownWording) howTo.Add("The Wording sheet holds your service's own heading wording. Leave it as it is unless the wording is wrong for this matter.");
        var sheets = new List<XlsxWriter.Sheet>
        {
            new XlsxWriter.Sheet("How to use", howTo.Select(l => (IReadOnlyList<object?>)new object?[] { l }).ToList(), new double[] { 120 }),
            new XlsxWriter.Sheet("Settings", SettingsRows(defaults), new double[] { 30, 46, 95 }, BoldFirstRow: true, BoldFirstColumn: true),
            new XlsxWriter.Sheet("Annexures", annex, new double[] { 9, 58, 52, 12, 10 }),
            new XlsxWriter.Sheet("Front documents", frontRows, new double[] { 52, 58 }),
            new XlsxWriter.Sheet("Replace pages", new List<IReadOnlyList<object?>> { new object?[] { "Bundle page", "Annexure", "Page", "Replacement file", "Page in file" } }, new double[] { 14, 12, 8, 52, 14 }),
        };
        if (ownWording) sheets.Add(new XlsxWriter.Sheet("Wording", defaults!.Phrases.SheetRows(), new double[] { 28, 95, 70 }, BoldFirstRow: true, BoldFirstColumn: true));
        XlsxWriter.Write(path, sheets);
    }

    /// <summary>A starting description from the file name: extension, leading numbering and "(from eml)" removed.</summary>
    public static string Describe(string file)
    {
        string s = Path.GetFileNameWithoutExtension(file);
        s = System.Text.RegularExpressions.Regex.Replace(s, @"\s*\(from \w+\)$", "");
        s = System.Text.RegularExpressions.Regex.Replace(s, @"^\s*\d{1,3}\s*[-_.)]?\s+", "");
        return s.Trim();
    }

    /// <summary>Makes "Bundle list.xlsx" in the folder, listing its PDFs and pictures in name order. Returns the path.</summary>
    public static string FromFolder(string folder, ServiceDefaults? defaults = null)
    {
        if (!Directory.Exists(folder)) throw new ToolException($"Folder not found: {folder}");
        var files = Directory.GetFiles(folder)
            .Where(IsDocument)
            .Select(f => Path.GetFileName(f)!)
            .OrderBy(f => f, new NaturalOrder())
            .ToList();
        string path = Builder.Unique(Path.Combine(folder, "Bundle list.xlsx"));
        Write(path, files, defaults);
        return path;
    }

    /// <summary>Makes "Bundle list.xlsx" beside the first of several dragged PDFs and pictures, listing them in name order. Returns the path.</summary>
    public static string FromFiles(IReadOnlyList<string> paths, ServiceDefaults? defaults = null)
    {
        var full = paths.Select(Path.GetFullPath).ToList();
        string folder = Path.GetDirectoryName(full[0]) ?? ".";
        var files = full.OrderBy(f => Path.GetFileName(f), new NaturalOrder())
            .Select(f => string.Equals(Path.GetDirectoryName(f), folder, StringComparison.OrdinalIgnoreCase) ? Path.GetFileName(f) : f)
            .ToList();
        string path = Builder.Unique(Path.Combine(folder, "Bundle list.xlsx"));
        Write(path, files, defaults);
        return path;
    }

    public static bool IsDocument(string path) =>
        Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase) || Layout.Pictures.Contains(Path.GetExtension(path));

    /// <summary>Sorts "2 x" before "10 x", as people expect.</summary>
    sealed class NaturalOrder : IComparer<string>
    {
        public int Compare(string? a, string? b)
        {
            a ??= ""; b ??= "";
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int si = i, sj = j;
                    while (i < a.Length && char.IsDigit(a[i])) i++;
                    while (j < b.Length && char.IsDigit(b[j])) j++;
                    string na = a[si..i].TrimStart('0'), nb = b[sj..j].TrimStart('0');
                    if (na.Length != nb.Length) return na.Length.CompareTo(nb.Length);
                    int c = string.CompareOrdinal(na, nb);
                    if (c != 0) return c;
                }
                else
                {
                    int c = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                    if (c != 0) return c;
                    i++; j++;
                }
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }
    }
}
