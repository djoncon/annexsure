namespace AnnexureTools;

/// <summary>The page layout, in points. A4 portrait, measured from the top-left corner.</summary>
public static class Layout
{
    public const double A4W = 595.28, A4H = 841.89;
    public const double Side = 34.0;        // left and right margin of the annexure page
    public const double TopPlain = 26.0;    // top margin on pages after an annexure's first page
    public const double FootBand = 40.0;    // kept clear at the foot for the page number
    public const double PageNoY = A4H - 20.0;
    public const double HeadX = 40.0;
    public static readonly HashSet<string> Pictures = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".bmp" };
}

/// <summary>First and Last are printed page numbers. FirstIndex is where the annexure starts, counted from 0 within the annexure pages.</summary>
public sealed record IndexRow(string Letter, string Description, int First, int Last, int FirstIndex = 0);

/// <summary>Everything worked out about a bundle before any PDF is written.</summary>
public sealed class BundlePlan
{
    public List<PageOp> Front = new();
    public List<Bookmark> FrontBookmarks = new();      // page index within Front
    public List<PageOp> Annexures = new();
    public List<Bookmark> AnnexBookmarks = new();      // page index within Annexures
    public List<PageOp> Index = new();
    public List<IndexRow> IndexRows = new();
    /// <summary>Clickable areas on the index pages. TargetPage counts from 0 within Annexures; Assemble turns it into a bundle page.</summary>
    public List<(int IndexPage, LinkOp Link)> IndexLinks = new();
    /// <summary>Annexure letter -> index (within Annexures) of each of its pages.</summary>
    public Dictionary<string, List<int>> PagesByLetter = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Indices (within Annexures) of pages that carry a certificate to sign.</summary>
    public List<int> SigningPages = new();
    public int FirstPageNumber;
    public bool FirstPageWasAuto;
    public List<string> Log = new();
}

public static class Planner
{
    // ------------------------------------------------------------------ checking
    /// <summary>Checks the whole list. Opens every file once (read-only). Returns errors and warnings; builds nothing.</summary>
    public static (List<string> Errors, List<string> Warnings, Dictionary<string, SourceInfo> Sources) Check(Job job, IPdfEngine engine)
    {
        var errors = new List<string>(job.ReadErrors);
        var warnings = new List<string>(job.ReadWarnings);
        var sources = new Dictionary<string, SourceInfo>(StringComparer.OrdinalIgnoreCase);
        var s = job.Settings;

        SourceInfo? Open(string file, string where)
        {
            if (file.Length == 0) { errors.Add($"{where}: the File is blank."); return null; }
            string path = job.Resolve(file);
            if (sources.TryGetValue(path, out var known)) return known;
            if (!File.Exists(path)) { errors.Add($"{where}: file not found - {path}"); return null; }
            string ext = Path.GetExtension(path);
            if (!ext.Equals(".pdf", StringComparison.OrdinalIgnoreCase) && !Layout.Pictures.Contains(ext))
            {
                errors.Add($"{where}: '{ext}' files are not supported here. Convert the document to PDF first - {Path.GetFileName(path)}");
                return null;
            }
            try
            {
                var info = engine.Inspect(path);
                if (info.Pages.Count == 0) { errors.Add($"{where}: the file has no pages - {Path.GetFileName(path)}"); return null; }
                sources[path] = info;
                return info;
            }
            catch (ToolException e) { errors.Add($"{where}: {e.Message} - {Path.GetFileName(path)}"); return null; }
            catch (Exception e) { errors.Add($"{where}: could not open {Path.GetFileName(path)} ({e.Message})"); return null; }
        }

        if (job.Annexures.Count == 0) errors.Add("The 'Annexures' sheet has no rows.");
        if (s.Heading is HeadingStyle.Label or HeadingStyle.Certificate or HeadingStyle.CertificateBoth && s.Deponent.Length == 0)
            errors.Add("Settings: 'Deponent' is blank. It is needed for the annexure heading.");
        if (s.Heading == HeadingStyle.Reference && s.Deponent.Length == 0 && s.Date.Length == 0)
            warnings.Add($"Settings: 'Deponent' (who the {s.DocumentWord} is from) and 'Date' are both blank, so the heading will not say which {s.DocumentWord} it belongs to.");
        if (s.Heading == HeadingStyle.Label && (s.Place.Length == 0 || s.Date.Length == 0))
            warnings.Add("Settings: 'Place' or 'Date' is blank, so the heading will show a blank line to fill in by hand.");
        if (s.Heading != HeadingStyle.Reference && s.Heading != HeadingStyle.None && s.Verb is not ("sworn" or "affirmed"))
            warnings.Add($"Settings: 'Sworn or affirmed' is '{s.Verb}'. It is normally sworn or affirmed.");
        if (s.SizeLimitMb != null && !engine.CanRasterise)
            warnings.Add("A size limit is set, but this computer cannot turn pages into pictures, so no smaller copy can be made.");

        var letters = new List<string>();
        bool first = true;
        foreach (var a in job.Annexures)
        {
            string where = $"Annexures sheet, row {a.Row}";
            if (first && a.Letter.Length == 0) errors.Add($"{where}: the first annexure needs a Letter.");
            first = false;
            if (a.Letter.Length > 0)
            {
                if (letters.Count > 0 && letters[^1] == a.Letter) { /* same annexure continues */ }
                else if (letters.Contains(a.Letter)) errors.Add($"{where}: {s.AnnexureWord} {a.Letter} appears in two separate places. Keep its rows together.");
                else letters.Add(a.Letter);
            }
            var info = Open(a.File, where);
            if (info != null)
            {
                try
                {
                    var marked = Text.ParsePages(a.Pages, info.Pages.Count, where).Where(p => info.Pages[p].Markup).Select(p => p + 1).ToList();
                    if (marked.Count > 0 && !a.Flatten)
                        warnings.Add(engine.CanRasterise
                            ? $"{where}: page(s) {Text.Ranges(marked)} of {Path.GetFileName(a.File)} carry form fields, comments or stamps. Those pages are turned into pictures so that these show (text on them cannot then be selected). Check them in the bundle."
                            : $"{where}: page(s) {Text.Ranges(marked)} of {Path.GetFileName(a.File)} carry form fields, comments or stamps, which this computer cannot draw. They will be MISSING from the bundle. Print the document to PDF first and list that instead.");
                }
                catch (ToolException e) { errors.Add(e.Message); }
            }
            if (a.Flatten && !engine.CanRasterise)
                errors.Add($"{where}: Flatten is set, but this computer cannot turn pages into pictures.");
        }
        if (letters.Count > 0)
        {
            var expectedLetters = Enumerable.Range(0, letters.Count).Select(Text.Letter).ToList();
            var expectedNumbers = Enumerable.Range(1, letters.Count).Select(i => i.ToString()).ToList();
            if (!letters.SequenceEqual(expectedLetters) && !letters.SequenceEqual(expectedNumbers))
                warnings.Add($"The {s.AnnexureWord.ToLowerInvariant()} letters run {string.Join(", ", letters)} - not in the usual order. Check this is intended.");
        }
        var printed = new[] { s.CaseTitle, s.Deponent, s.Place, s.Date, s.FooterText, s.WitnessName, s.WitnessCapacity, s.WitnessAddress }
            .Concat(job.Annexures.Select(a => a.Description)).FirstOrDefault(Text.HasJoiningScript);
        if (printed != null)
            warnings.Add($"'{printed}' uses a script whose letters join or reorder (such as Arabic, Hebrew, Hindi or Thai). This program cannot be relied on to print it correctly. Check the headings and the index, or type it in Latin letters.");
        foreach (var f in job.Front) Open(f.File, $"Front documents sheet, row {f.Row}");
        foreach (var r in job.Replace)
        {
            string where = $"Replace pages sheet, row {r.Row}";
            var info = Open(r.File, where);
            if (info != null && r.PageInFile > info.Pages.Count)
                errors.Add($"{where}: 'Page in file' is {r.PageInFile}, but the file has {info.Pages.Count} page(s).");
            if (r.BundlePage == null && !letters.Contains(r.Annexure))
                errors.Add($"{where}: there is no {s.AnnexureWord} {r.Annexure} in the list.");
        }
        return (errors, warnings, sources);
    }

    // ------------------------------------------------------------------ headings
    public static List<string> Wrap(IPdfEngine engine, string text, FontKind font, double size, double width)
    {
        var lines = new List<string>();
        string cur = "";
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string trial = cur.Length == 0 ? word : cur + " " + word;
            if (cur.Length == 0 || engine.MeasureText(trial, font, size) <= width) cur = trial;
            else { lines.Add(cur); cur = word; }
        }
        if (cur.Length > 0) lines.Add(cur);
        return lines;
    }

    /// <summary>What the wording's placeholders stand for in this list.</summary>
    static Dictionary<string, string> Values(Settings s, string letter) => new()
    {
        ["annexure"] = s.AnnexureWord.ToLowerInvariant(), ["letter"] = letter, ["document"] = s.DocumentWord,
        ["deponent"] = s.Deponent, ["sworn"] = s.Verb, ["place"] = s.Place, ["date"] = s.Date,
    };

    public static string HeadingSentence(Settings s, string letter)
    {
        string part = s.Heading switch
        {
            HeadingStyle.Reference => "Reference heading",       // a letter or other unsworn document: nothing is sworn and nothing is signed
            HeadingStyle.Certificate or HeadingStyle.CertificateBoth => "Certificate heading",
            _ => "Label heading",
        };
        // In a sworn document a blank place or date leaves a line to write on. A letter has nothing to write in, so the words drop out.
        return Wording.Fill(s.Wording[part], Values(s, letter), blankLines: s.Heading != HeadingStyle.Reference);
    }

    /// <summary>Adds the heading block to the page and returns the y coordinate where the document may start.</summary>
    static double DrawHeading(IPdfEngine engine, Settings s, string letter, PageOp page)
    {
        page.Texts.Add(new TextOp(Layout.HeadX, 34, $"{s.AnnexureWord} '{letter}'", FontKind.Bold, 12));
        if (s.Heading == HeadingStyle.None) return 44.0;
        double y = 48.0;
        foreach (var line in Wrap(engine, HeadingSentence(s, letter), FontKind.Regular, 8.5, Layout.A4W - 2 * Layout.HeadX))
        {
            page.Texts.Add(new TextOp(Layout.HeadX, y, line, FontKind.Regular, 8.5));
            y += 11.0;
        }
        if (s.Heading is HeadingStyle.Certificate or HeadingStyle.CertificateBoth)
        {
            y += 20.0;
            double witnessX = Layout.HeadX;
            if (s.Heading == HeadingStyle.CertificateBoth)
            {
                page.Lines.Add(new LineOp(Layout.HeadX, y, Layout.HeadX + 210, y, 0.6));
                page.Texts.Add(new TextOp(Layout.HeadX, y + 10, s.Wording["Deponent signature"], FontKind.Regular, 7.5));
                witnessX = Layout.HeadX + 260;
            }
            page.Lines.Add(new LineOp(witnessX, y, witnessX + 210, y, 0.6));
            page.Texts.Add(new TextOp(witnessX, y + 10, s.Wording["Witness signature"], FontKind.Regular, 7.5));
            y += 16.0;
            // Optional: the witness's name, capacity and address under the signature line.
            var details = new List<string>();
            if (s.WitnessName.Length > 0) details.Add(s.WitnessName);
            if (s.WitnessCapacity.Length > 0) details.Add(s.WitnessCapacity);
            if (s.WitnessAddress.Length > 0) details.AddRange(Wrap(engine, s.WitnessAddress, FontKind.Regular, 7.5, 210));
            if (details.Count > 0)
            {
                y += 3.0;
                foreach (var d in details) { page.Texts.Add(new TextOp(witnessX, y, d, FontKind.Regular, 7.5)); y += 9.0; }
                y -= 3.0;
            }
            else if (s.WitnessDetailLines)
            {
                foreach (var label in new[] { s.Wording["Name label"], s.Wording["Capacity label"] })
                {
                    y += 12.0;
                    page.Texts.Add(new TextOp(witnessX, y, label, FontKind.Regular, 7.5));
                    page.Lines.Add(new LineOp(witnessX + 42, y + 1, witnessX + 210, y + 1, 0.4));
                }
                y += 6.0;
            }
        }
        y += 2.0;
        page.Lines.Add(new LineOp(Layout.Side, y, Layout.A4W - Layout.Side, y, 0.5, 0.5));
        return y + 6.0;
    }

    static void DrawFooter(IPdfEngine engine, Settings s, int pageNumber, PageOp page)
    {
        string text = s.PageNumberFormat.Replace("{n}", pageNumber.ToString());
        double w = engine.MeasureText(text, FontKind.Regular, 9);
        page.Texts.Add(new TextOp((Layout.A4W - w) / 2, Layout.PageNoY, text, FontKind.Regular, 9));
        if (s.FooterText.Length > 0) page.Texts.Add(new TextOp(Layout.Side, Layout.PageNoY, s.FooterText, FontKind.Regular, 7, 0.35));
    }

    // ------------------------------------------------------------------ planning
    /// <summary>Works out every page of the bundle. Call Check first and only plan a list with no errors.</summary>
    public static BundlePlan Plan(Job job, IPdfEngine engine, Dictionary<string, SourceInfo> sources)
    {
        var s = job.Settings;
        var plan = new BundlePlan();

        foreach (var f in job.Front)
        {
            string path = job.Resolve(f.File);
            var info = sources[path];
            plan.FrontBookmarks.Add(new Bookmark(1, f.Description.Length > 0 ? f.Description : Path.GetFileNameWithoutExtension(path), plan.Front.Count));
            for (int i = 0; i < info.Pages.Count; i++) plan.Front.Add(new PageOp { Source = path, SourcePage = i, CopyAsIs = true });
            plan.Log.Add($"  Front document: {Path.GetFileName(path)} ({info.Pages.Count} page(s)), unchanged");
        }

        if (s.FirstPage != null) plan.FirstPageNumber = s.FirstPage.Value;
        else
        {
            plan.FirstPageWasAuto = true;
            plan.FirstPageNumber = job.Front.Count == 0 ? 1 : sources[job.Resolve(job.Front[^1].File)].Pages.Count + 1;
        }

        int pageNo = plan.FirstPageNumber;
        string current = "";
        var descriptions = new List<string>();
        int firstOfLetter = 0, firstIndexOfLetter = 0;

        void CloseLetter()
        {
            if (current.Length == 0) return;
            plan.IndexRows.Add(new IndexRow(current, string.Join("; ", descriptions), firstOfLetter, pageNo - 1, firstIndexOfLetter));
        }

        foreach (var a in job.Annexures)
        {
            string path = job.Resolve(a.File);
            var info = sources[path];
            var pages = Text.ParsePages(a.Pages, info.Pages.Count, $"Annexures sheet, row {a.Row}");
            bool newLetter = a.Letter.Length > 0 && a.Letter != current;
            if (newLetter)
            {
                CloseLetter();
                current = a.Letter;
                descriptions = new List<string>();
                firstOfLetter = pageNo;
                firstIndexOfLetter = plan.Annexures.Count;
                plan.PagesByLetter[current] = new List<int>();
                plan.AnnexBookmarks.Add(new Bookmark(2, $"{s.AnnexureWord} {current}" + (a.Description.Length > 0 ? $" - {a.Description}" : "") + $" (page {pageNo})", plan.Annexures.Count));
            }
            if (a.Description.Length > 0 && !descriptions.Contains(a.Description)) descriptions.Add(a.Description);

            bool firstOfFile = true;
            int minScale = 100, maxScale = 0;
            var pictured = new List<int>();      // pages turned into pictures only because they carry form fields, comments or stamps
            foreach (int p in pages)
            {
                var size = info.Pages[p];
                bool markup = size.Markup && !a.Flatten && engine.CanRasterise;
                if (markup) pictured.Add(p + 1);
                var op0Texts = new List<TextOp>();
                var op0Lines = new List<LineOp>();
                var shell = new PageOp { Texts = op0Texts, Lines = op0Lines };
                double top = Layout.TopPlain;
                bool headed = newLetter && firstOfFile;
                if (headed) top = DrawHeading(engine, s, current, shell);
                DrawFooter(engine, s, pageNo, shell);

                double boxW = Layout.A4W - 2 * Layout.Side, boxH = Layout.A4H - Layout.FootBand - top;
                double scale = Math.Min(1.0, Math.Min(boxW / size.Width, boxH / size.Height));
                double w = size.Width * scale, h = size.Height * scale;
                var op = new PageOp
                {
                    Source = path, SourcePage = p, X = Layout.Side + (boxW - w) / 2, Y = top, W = w, H = h,
                    RasterDpi = a.Flatten || markup ? 200 : 0, JpegQuality = 88, Texts = op0Texts, Lines = op0Lines
                };
                plan.PagesByLetter[current].Add(plan.Annexures.Count);
                if (headed && s.Heading is HeadingStyle.Certificate or HeadingStyle.CertificateBoth) plan.SigningPages.Add(plan.Annexures.Count);
                plan.Annexures.Add(op);
                int pct = (int)Math.Round(scale * 100);
                minScale = Math.Min(minScale, pct); maxScale = Math.Max(maxScale, pct);
                pageNo++;
                firstOfFile = false;
            }
            string shown = minScale == maxScale ? $"{minScale}%" : $"{minScale}-{maxScale}%";
            plan.Log.Add($"  {s.AnnexureWord} {current}: {Path.GetFileName(path)}, source page(s) {(a.Pages.Length > 0 ? a.Pages : "all")} ({pages.Count}), shown at {shown} of original size"
                         + (a.Flatten ? ", flattened to a picture" : "")
                         + (pictured.Count > 0 ? $", source page(s) {Text.Ranges(pictured)} turned into pictures to keep their form fields, comments or stamps" : ""));
        }
        CloseLetter();
        plan.Index = BuildIndex(engine, s, plan.IndexRows, plan.IndexLinks);
        return plan;
    }

    /// <param name="links">If given, receives one clickable area per row (see BundlePlan.IndexLinks).</param>
    public static List<PageOp> BuildIndex(IPdfEngine engine, Settings s, List<IndexRow> rows, List<(int IndexPage, LinkOp Link)>? links = null)
    {
        var pages = new List<PageOp>();
        PageOp page = null!;
        double y = 0;

        void NewPage()
        {
            page = new PageOp();
            pages.Add(page);
            y = 60;
            if (s.CaseTitle.Length > 0) { page.Texts.Add(new TextOp(50, y, s.CaseTitle, FontKind.Bold, 12)); y += 18; }
            string head = Wording.Fill(s.Wording[s.Heading == HeadingStyle.Reference ? "Index heading (Reference)" : "Index heading"], Values(s, ""), blankLines: false);
            page.Texts.Add(new TextOp(50, y, head, FontKind.Bold, 11)); y += 24;
            page.Texts.Add(new TextOp(50, y, s.AnnexureWord, FontKind.Bold, 9.5));
            page.Texts.Add(new TextOp(115, y, "Document", FontKind.Bold, 9.5));
            page.Texts.Add(new TextOp(490, y, "Pages", FontKind.Bold, 9.5));
            y += 5;
            page.Lines.Add(new LineOp(50, y, Layout.A4W - 50, y, 0.6));
            y += 15;
        }

        NewPage();
        foreach (var r in rows)
        {
            var lines = Wrap(engine, r.Description.Length > 0 ? r.Description : "-", FontKind.Regular, 9.5, 360);
            if (y + 13 * lines.Count > Layout.A4H - 60) NewPage();
            links?.Add((pages.Count - 1, new LinkOp(50, y - 10, Layout.A4W - 100, 13 * lines.Count + 2, r.FirstIndex)));
            page.Texts.Add(new TextOp(50, y, r.Letter, FontKind.Regular, 9.5));
            page.Texts.Add(new TextOp(490, y, r.First == r.Last ? r.First.ToString() : $"{r.First}-{r.Last}", FontKind.Regular, 9.5));
            foreach (var line in lines) { page.Texts.Add(new TextOp(115, y, line, FontKind.Regular, 9.5)); y += 13; }
            y += 5;
        }
        return pages;
    }

    // ------------------------------------------------------------------ assembling
    /// <summary>
    /// Puts the parts in order and applies the page replacements. annexures may be a re-rendered copy of plan.Annexures.
    /// AnnexOffset is where the annexure pages start in the result. A replacement that cannot be made is added to
    /// errors if that list is given; otherwise it stops the build.
    /// </summary>
    public static (List<PageOp> Pages, List<Bookmark> Bookmarks, int AnnexOffset) Assemble(Job job, BundlePlan plan, IReadOnlyList<PageOp> annexures,
        List<string>? log = null, List<string>? errors = null)
    {
        var s = job.Settings;
        var pages = new List<PageOp>();
        var marks = new List<Bookmark>();
        int annexOffset = (s.IndexAtFront ? plan.Index.Count : 0) + plan.Front.Count;
        void Fail(string message) { if (errors == null) throw new ToolException(message); errors.Add(message); }
        if (s.IndexAtFront)
        {
            marks.Add(new Bookmark(1, $"Index of {s.AnnexureWord.ToLowerInvariant()}s", 0));
            // In the bundle each index entry is clickable and jumps to its annexure.
            pages.AddRange(plan.Index.Select((p, i) => p.WithLinks(plan.IndexLinks.Where(l => l.IndexPage == i)
                .Select(l => l.Link with { TargetPage = l.Link.TargetPage + annexOffset }).ToList())));
        }
        int frontOffset = pages.Count;
        marks.AddRange(plan.FrontBookmarks.Select(b => b with { PageIndex = b.PageIndex + frontOffset }));
        pages.AddRange(plan.Front);
        if (annexures.Count > 0)
        {
            marks.Add(new Bookmark(1, s.AnnexureWord + "s", annexOffset));
            marks.AddRange(plan.AnnexBookmarks.Select(b => b with { PageIndex = b.PageIndex + annexOffset }));
            pages.AddRange(annexures);
        }
        foreach (var r in job.Replace)
        {
            string where = $"Replace pages sheet, row {r.Row}";
            int index;
            string what;
            if (r.BundlePage != null)
            {
                index = r.BundlePage.Value - 1;
                what = $"Bundle page {r.BundlePage}";
                if (index >= pages.Count) { Fail($"{where}: 'Bundle page' is {r.BundlePage}, but the bundle has only {pages.Count} pages."); continue; }
            }
            else
            {
                var list = plan.PagesByLetter[r.Annexure];
                if (r.AnnexurePage!.Value > list.Count) { Fail($"{where}: 'Page' is {r.AnnexurePage}, but {s.AnnexureWord} {r.Annexure} has only {list.Count} page(s)."); continue; }
                index = annexOffset + list[r.AnnexurePage.Value - 1];
                what = $"{s.AnnexureWord} {r.Annexure}, page {r.AnnexurePage}";
            }
            pages[index] = new PageOp { Source = job.Resolve(r.File), SourcePage = r.PageInFile - 1, CopyAsIs = true };
            log?.Add($"  {what} replaced with page {r.PageInFile} of {Path.GetFileName(r.File)}");
        }
        return (pages, marks, annexOffset);
    }
}
