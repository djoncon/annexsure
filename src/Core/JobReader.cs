namespace AnnexureTools;

/// <summary>Turns the "Bundle list" spreadsheet into a Job. Sheet and column names match the list made by the earlier Python version.</summary>
public static class JobReader
{
    public static Job Read(string xlsxPath)
    {
        var sheets = XlsxReader.Read(xlsxPath);
        var job = new Job { Folder = Path.GetDirectoryName(Path.GetFullPath(xlsxPath)) ?? "." };

        if (!sheets.TryGetValue("Settings", out var st)) throw new ToolException("The spreadsheet has no 'Settings' sheet.");
        var map = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in st)
            if (row.Count > 0 && Text.S(row[0]).Length > 0) map[Text.S(row[0])] = row.Count > 1 ? row[1] : null;
        var known = new HashSet<string>(ListMaker.SettingNames, StringComparer.OrdinalIgnoreCase);
        var unknown = map.Where(kv => !known.Contains(kv.Key) && Text.S(kv.Value).Length > 0).Select(kv => $"'{kv.Key}'").ToList();
        if (unknown.Count > 0)
            job.ReadWarnings.Add($"Settings: {string.Join(", ", unknown)} {(unknown.Count == 1 ? "is not a setting this program knows, so it was" : "are not settings this program knows, so they were")} ignored. Check the spelling in the first column.");
        string lockFile = Path.Combine(job.Folder, "~$" + Path.GetFileName(xlsxPath));
        if (File.Exists(lockFile))
            job.ReadWarnings.Add("The spreadsheet looks to be open in Excel. Only what was last SAVED has been read; any changes not yet saved are not included.");
        string Get(string key, string fallback = "") => map.TryGetValue(key, out var v) && Text.S(v).Length > 0 ? Text.S(v) : fallback;

        var s = job.Settings;
        s.CaseTitle = Get("Case title");
        s.DocumentWord = Get("Document", "affidavit");
        s.Deponent = Get("Deponent");
        s.Verb = Get("Sworn or affirmed", "affirmed").ToLowerInvariant();
        s.Place = Get("Place");
        s.Date = Get("Date");
        s.AnnexureWord = Get("Annexure word", "Annexure");
        s.WitnessName = Get("Witness name");
        s.WitnessCapacity = Get("Witness capacity");
        s.WitnessAddress = Get("Witness address");
        s.WitnessDetailLines = Text.Yes(Get("Witness detail lines", "No"));
        s.PageNumberFormat = Get("Page number format", "Page {n}");
        s.FooterText = Get("Footer text");
        s.OutputName = Text.SafeFileName(Get("Output name", "Bundle"));
        s.IndexAtFront = Text.Yes(Get("Index at front of bundle", "No"));
        switch (new string(Get("Heading style", "Label").ToLowerInvariant().Where(char.IsLetter).ToArray()))
        {
            case "label": s.Heading = HeadingStyle.Label; break;
            case "certificate": case "certificatewitness": s.Heading = HeadingStyle.Certificate; break;
            case "certificateboth": case "certificatebothsign": s.Heading = HeadingStyle.CertificateBoth; break;
            case "reference": case "letter": s.Heading = HeadingStyle.Reference; break;
            case "none": s.Heading = HeadingStyle.None; break;
            default: job.ReadErrors.Add("Settings: 'Heading style' must be Label, Certificate, Certificate (both sign), Reference or None."); break;
        }
        string first = Get("First annexure page number", "auto");
        if (first.Equals("auto", StringComparison.OrdinalIgnoreCase)) s.FirstPage = null;
        else if (int.TryParse(first, out int fp) && fp >= 1) s.FirstPage = fp;
        else job.ReadErrors.Add("Settings: 'First annexure page number' must be a whole number (1 or more), or auto.");
        string limit = Get("Size limit (MB)");
        if (limit.Length > 0)
        {
            if (double.TryParse(limit, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double mb) && mb > 0) s.SizeLimitMb = mb;
            else job.ReadErrors.Add("Settings: 'Size limit (MB)' must be a number, or blank for no limit.");
        }
        if (!s.PageNumberFormat.Contains("{n}")) job.ReadErrors.Add("Settings: 'Page number format' must contain {n}, for example Page {n}.");

        // Optional. A list made where a service has set its own wording carries it on this sheet; a list without one uses the built-in wording.
        if (sheets.TryGetValue("Wording", out var wd)) s.Wording.ReadSheet(wd, "Wording sheet", job.ReadErrors, job.ReadWarnings);

        if (!sheets.TryGetValue("Annexures", out var an)) throw new ToolException("The spreadsheet has no 'Annexures' sheet.");
        foreach (var (row, r) in Rows(an, "Annexures", "Letter", "Description", "File", "Pages", "Flatten"))
            job.Annexures.Add(new AnnexRow(row, Text.S(r["Letter"]).ToUpperInvariant(), Text.S(r["Description"]), Text.S(r["File"]), Text.S(r["Pages"]), Text.Yes(r["Flatten"])));

        if (sheets.TryGetValue("Front documents", out var fr))
            foreach (var (row, r) in Rows(fr, "Front documents", "File", "Description"))
                job.Front.Add(new FrontRow(row, Text.S(r["File"]), Text.S(r["Description"])));

        if (sheets.TryGetValue("Replace pages", out var rp))
            foreach (var (row, r) in Rows(rp, "Replace pages", "Bundle page", "Annexure", "Page", "Replacement file", "Page in file"))
            {
                string where = $"Replace pages sheet, row {row}";
                string bp = Text.S(r["Bundle page"]), ann = Text.S(r["Annexure"]).ToUpperInvariant(), pg = Text.S(r["Page"]), pif = Text.S(r["Page in file"]);
                string file = Text.S(r["Replacement file"]);
                int pageInFile = 1;
                if (pif.Length > 0 && (!int.TryParse(pif, out pageInFile) || pageInFile < 1)) { job.ReadErrors.Add($"{where}: 'Page in file' must be a page number."); continue; }
                if (file.Length == 0) { job.ReadErrors.Add($"{where}: the Replacement file is blank."); continue; }
                if (bp.Length > 0 && ann.Length > 0) { job.ReadErrors.Add($"{where}: give either a Bundle page, or an Annexure and Page - not both."); continue; }
                if (bp.Length > 0)
                {
                    if (!int.TryParse(bp, out int n) || n < 1) { job.ReadErrors.Add($"{where}: 'Bundle page' must be a page number of the finished bundle."); continue; }
                    job.Replace.Add(new ReplaceRow(row, n, "", null, file, pageInFile));
                }
                else if (ann.Length > 0)
                {
                    int ap = 1;
                    if (pg.Length > 0 && (!int.TryParse(pg, out ap) || ap < 1)) { job.ReadErrors.Add($"{where}: 'Page' must be a page number within the annexure (1 is its first page)."); continue; }
                    job.Replace.Add(new ReplaceRow(row, null, ann, ap, file, pageInFile));
                }
                else job.ReadErrors.Add($"{where}: say which page to replace - a Bundle page, or an Annexure and Page.");
            }
        return job;
    }

    /// <summary>Finds the header row (the first of the top 15 rows containing the first wanted heading) and yields the rows under it.</summary>
    static IEnumerable<(int Row, Dictionary<string, object?> Cells)> Rows(List<List<object?>> sheet, string sheetName, params string[] wanted)
    {
        int header = -1;
        var cols = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int r = 0; r < Math.Min(sheet.Count, 15) && header < 0; r++)
        {
            var names = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int c = 0; c < sheet[r].Count; c++) { var n = Text.S(sheet[r][c]); if (n.Length > 0 && !names.ContainsKey(n)) names[n] = c; }
            if (names.ContainsKey(wanted[0]) || (wanted.Length > 1 && sheetName == "Replace pages" && names.ContainsKey("Replacement file"))) { header = r; cols = names; }
        }
        if (header < 0) throw new ToolException($"Sheet '{sheetName}': could not find a header row containing '{wanted[0]}'.");
        for (int r = header + 1; r < sheet.Count; r++)
        {
            var rec = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            bool any = false;
            foreach (var w in wanted)
            {
                object? v = cols.TryGetValue(w, out int c) && c < sheet[r].Count ? sheet[r][c] : null;
                rec[w] = v;
                if (Text.S(v).Length > 0) any = true;
            }
            if (any) yield return (r + 1, rec);
        }
    }
}
