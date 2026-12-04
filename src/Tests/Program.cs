using AnnexureTools;
using AnnexureTools.Tests;

// "make-list <folder>" writes a pre-filled list there (used to check the spreadsheet opens in Excel) and exits.
if (args.Length == 2 && args[0] == "make-list") { Console.WriteLine(ListMaker.FromFolder(args[1])); return 0; }

int failed = 0, passed = 0;
void Ok(bool cond, string what)
{
    Console.WriteLine((cond ? "PASS  " : "FAIL  ") + what);
    if (cond) passed++; else failed++;
}

string root = Path.Combine(Path.GetTempPath(), "annexure_tools_tests_" + Guid.NewGuid().ToString("N")[..8]);
Directory.CreateDirectory(root);
string dataDir = Path.Combine(AppContext.BaseDirectory, "data");

// ------------------------------------------------------------------ helpers
string MakeJob(string name, Action<Dictionary<string, string>>? settings = null, object?[][]? annexures = null,
               object?[][]? front = null, object?[][]? replace = null)
{
    string dir = Path.Combine(root, name);
    Directory.CreateDirectory(dir);
    void Src(string file, string content) => File.WriteAllText(Path.Combine(dir, file), content);
    Src("affidavit.pdf", "pages: 595x842, 595x842, 595x842, 595x842, 595x842, 595x842, 595x842");
    Src("submissions.pdf", "pages: 595x842, 595x842, 595x842");
    Src("a.pdf", "pages: 595x842");
    Src("b.pdf", "pages: 842x595, 842x595");
    Src("c1.jpg", "pages: 900x600");
    Src("c2.png", "pages: 300x200");
    Src("d.pdf", "pages: 612x792, 612x792, 612x792");
    Src("signed.pdf", "pages: 595x842, 595x842");
    Src("locked.pdf", "encrypted");
    Src("form.pdf", "pages: 595x842, 595x842*, 595x842*, 595x842");
    var st = new Dictionary<string, string>
    {
        ["Case title"] = "Sample v Example", ["Document"] = "affidavit", ["Deponent"] = "Alex Sample", ["Sworn or affirmed"] = "affirmed",
        ["Place"] = "Ultimo", ["Date"] = "1 December 2026", ["Heading style"] = "Label", ["Annexure word"] = "Annexure",
        ["First annexure page number"] = "auto", ["Page number format"] = "Page {n}", ["Output name"] = "Test bundle",
    };
    settings?.Invoke(st);
    var sRows = new List<IReadOnlyList<object?>> { new object?[] { "Setting", "Value" } };
    sRows.AddRange(st.Select(kv => (IReadOnlyList<object?>)new object?[] { kv.Key, kv.Value }));
    var aRows = new List<IReadOnlyList<object?>> { new object?[] { "Letter", "Description", "File", "Pages", "Flatten" } };
    aRows.AddRange(annexures ?? new[]
    {
        new object?[] { "A", "Certificate", "a.pdf", "", "" },
        new object?[] { "B", "Quote", "b.pdf", "", "" },
        new object?[] { "C", "Photographs", "c1.jpg", "", "" },
        new object?[] { "", "", "c2.png", "", "" },
        new object?[] { "D", "Emails", "d.pdf", "1-2", "Yes" },
    });
    var fRows = new List<IReadOnlyList<object?>> { new object?[] { "File", "Description" } };
    fRows.AddRange(front ?? new[] { new object?[] { "affidavit.pdf", "Affidavit of Alex Sample" } });
    var rRows = new List<IReadOnlyList<object?>> { new object?[] { "Bundle page", "Annexure", "Page", "Replacement file", "Page in file" } };
    if (replace != null) rRows.AddRange(replace);
    string path = Path.Combine(dir, "Bundle list.xlsx");
    XlsxWriter.Write(path, new[]
    {
        new XlsxWriter.Sheet("Settings", sRows), new XlsxWriter.Sheet("Annexures", aRows),
        new XlsxWriter.Sheet("Front documents", fRows), new XlsxWriter.Sheet("Replace pages", rRows),
    });
    return path;
}
string[] Pages(string pdf) => File.ReadAllLines(pdf).Where(l => l.StartsWith("PAGE ")).ToArray();
string PageText(string pdf, int index)
{
    var lines = File.ReadAllLines(pdf);
    int at = Array.FindIndex(lines, l => l.StartsWith($"PAGE {index} "));
    return string.Join(" | ", lines.Skip(at + 1).TakeWhile(l => l.StartsWith("  ")).Where(l => l.StartsWith("  TEXT")).Select(l => l[7..]));
}
Dictionary<string, string> Hashes(string dir) => Directory.GetFiles(dir).Where(f => !f.EndsWith(".xlsx")).ToDictionary(f => f, Builder.Sha256);

// ------------------------------------------------------------------ small pieces
Console.WriteLine("--- small pieces ---");
Ok(Text.Letter(0) == "A" && Text.Letter(25) == "Z" && Text.Letter(26) == "AA" && Text.Letter(27) == "AB" && Text.Letter(701) == "ZZ", "letters run A to Z, then AA, AB ...");
Ok(Text.ParsePages("1-3, 5", 6, "x").SequenceEqual(new[] { 0, 1, 2, 4 }) && Text.ParsePages("", 2, "x").Count == 2, "page ranges are read (1-3, 5; blank = all)");
bool threw = false; try { Text.ParsePages("4-9", 5, "Row 2"); } catch (ToolException e) { threw = e.Message.Contains("outside the file"); }
Ok(threw, "a page range outside the file is refused with a plain message");
Ok(ListMaker.Describe("03 Repair quote (from eml).pdf") == "Repair quote", "a description is suggested from the file name");
Ok(Text.Ranges(new[] { 5, 1, 2, 3, 9, 8 }) == "1-3, 5, 8-9" && Text.Ranges(new[] { 4 }) == "4", "page numbers are written compactly (1-3, 5, 8-9)");

// ------------------------------------------------------------------ photographs
Console.WriteLine("--- photographs ---");
{
    static byte[] Seg(byte marker, byte[] body) => new byte[] { 0xFF, marker, (byte)((body.Length + 2) >> 8), (byte)(body.Length + 2) }.Concat(body).ToArray();
    static byte[] A(string s) => s.Select(c => (byte)c).ToArray();
    // A photograph's file, laid out as a camera writes it: header, camera notes (EXIF), a comment, a colour profile, then the picture.
    byte[] Exif(bool little, int orientation)
    {
        byte[] U16(int v) => little ? new[] { (byte)v, (byte)(v >> 8) } : new[] { (byte)(v >> 8), (byte)v };
        byte[] U32(int v) => little ? new[] { (byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24) } : new[] { (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v };
        return A("Exif\0\0").Concat(A(little ? "II" : "MM")).Concat(U16(42)).Concat(U32(8)).Concat(U16(2))
            .Concat(U16(0x010F)).Concat(U16(2)).Concat(U32(12)).Concat(U32(38))
            .Concat(U16(0x0112)).Concat(U16(3)).Concat(U32(1)).Concat(U16(orientation)).Concat(U16(0))
            .Concat(U32(0)).Concat(A("SECRETCAMERA")).ToArray();
    }
    byte[] picture = Seg(0xDB, new byte[] { 1, 2, 3 }).Concat(new byte[] { 0xFF, 0xDA, 0, 2, 9, 8, 7, 0xFF, 0xD9 }).ToArray();
    byte[] Photo(bool little, int orientation) => new byte[] { 0xFF, 0xD8 }.Concat(Seg(0xE0, A("JFIF\0abcdefghi"))).Concat(Seg(0xE1, Exif(little, orientation)))
        .Concat(Seg(0xFE, A("taken at home"))).Concat(Seg(0xE2, A("ICC_PROFILE\0xyz"))).Concat(Seg(0xED, A("Photoshop 3.0\0caption"))).Concat(picture).ToArray();
    string Str(byte[] b) => new string(b.Select(x => (char)x).ToArray());
    byte[] photo = Photo(true, 6), clean = Jpeg.StripMetadata(photo);
    Ok(Jpeg.Orientation(photo) == 6 && Jpeg.Orientation(Photo(false, 8)) == 8 && Jpeg.Orientation(clean) == 1 && Jpeg.Orientation(A("not a picture")) == 1,
       "a photograph's 'which way up' note is read (both byte orders); none means upright");
    Ok(!Str(clean).Contains("SECRETCAMERA") && !Str(clean).Contains("taken at home") && !Str(clean).Contains("caption") && !Str(clean).Contains("Exif"),
       "the camera's notes (EXIF, comments, captions) are removed from a photograph");
    Ok(Str(clean).Contains("JFIF") && Str(clean).Contains("ICC_PROFILE") && clean.Skip(clean.Length - picture.Length).SequenceEqual(picture) && clean.Length < photo.Length,
       "what is needed to draw it is kept, and the picture itself is copied exactly");
    byte[] odd = { 0xFF, 0xD8, 0xFF, 0xE1, 0xFF, 0xFF, 1, 2 };
    Ok(Jpeg.StripMetadata(odd).SequenceEqual(odd) && Jpeg.StripMetadata(A("PNG")).SequenceEqual(A("PNG")) && Jpeg.Orientation(odd) == 1, "a file that is not laid out as expected is left exactly as it is");
}

// ------------------------------------------------------------------ spreadsheet reading
Console.WriteLine("--- reading spreadsheets ---");
{
    var job = JobReader.Read(Path.Combine(dataDir, "python-sample-list.xlsx"));
    Ok(job.ReadErrors.Count == 0 && job.Settings.Deponent == "Alex Sample" && job.Settings.Date == "1 December 2026" && job.Settings.FirstPage == 8,
       "a list made by Excel/openpyxl is read, including a real date cell (1 December 2026)");
    Ok(job.Annexures.Count == 6 && job.Annexures[4].Flatten && job.Annexures[4].Pages == "1-2" && job.Front.Count == 1,
       "its annexure rows, page ranges and Flatten flags are read");
    Ok(job.Replace.Count == 1 && job.Replace[0].BundlePage == 2, "an old-style 'Replace pages' sheet (bundle page only) still works");
    Ok(job.Settings.SizeLimitMb == 1, "numeric settings are read");
}

// ------------------------------------------------------------------ a full build
Console.WriteLine("--- building ---");
{
    var engine = new FakeEngine();
    string list = MakeJob("basic");
    string dir = Path.GetDirectoryName(list)!;
    var before = Hashes(dir);
    var res = Builder.Run(list, engine);
    Ok(res.ExitCode == 0 && res.OutputFolder != null, "the sample job builds without errors");
    string bundle = Path.Combine(res.OutputFolder!, "Test bundle.pdf");
    var pages = Pages(bundle);
    Ok(pages.Length == 7 + 7, $"bundle has 14 pages (7 front + 7 annexure) - got {pages.Length}");
    Ok(pages.Take(7).All(p => p.Contains("src=affidavit.pdf") && p.Contains("copy=True")), "front document pages are copied unchanged");
    Ok(PageText(bundle, 7).Contains("Annexure 'A'") && PageText(bundle, 7).Contains("Page 8"), "page numbering starts automatically at 8, after the 7-page affidavit");
    Ok(string.Join(" ", PageText(bundle, 7)).Contains("This is the annexure marked 'A' referred to in the affidavit of Alex Sample affirmed at Ultimo on 1 December 2026."),
       "the heading sentence carries deponent, place and date");
    Ok(PageText(bundle, 13).Contains("Page 14"), "the last annexure page is numbered Page 14");
    Ok(!PageText(bundle, 9).Contains("Annexure '") && PageText(bundle, 10).Contains("Annexure 'C'") && !PageText(bundle, 11).Contains("Annexure '"),
       "only the first page of each annexure is headed (second page of B, second file of C are not)");
    Ok(pages[12].Contains("raster=200") && pages[13].Contains("raster=200") && pages[7].Contains("raster=0"), "Flatten = Yes turns just those pages into pictures");
    Ok(pages[12].Contains("src=d.pdf#0") && pages[13].Contains("src=d.pdf#1") && !pages.Any(p => p.Contains("d.pdf#2")), "a page range (1-2) takes only those pages");
    var plan = Planner.Plan(JobReader.Read(list), engine, Planner.Check(JobReader.Read(list), engine).Sources);
    Ok(plan.Annexures.All(p => p.X >= Layout.Side - 0.01 && p.X + p.W <= Layout.A4W - Layout.Side + 0.01 && p.Y + p.H <= Layout.A4H - Layout.FootBand + 0.01),
       "every document sits inside the margins and above the page number");
    Ok(plan.Annexures[0].Y > 60 && plan.Annexures[2].Y == Layout.TopPlain, "a headed page starts below its heading; other pages start at the top margin");
    Ok(Math.Abs(plan.Annexures[1].W / plan.Annexures[1].H - 842.0 / 595.0) < 0.001 && plan.Annexures[1].W <= 528, "a landscape page is scaled down in proportion");
    Ok(Math.Abs(plan.Annexures[4].W - 300) < 0.01, "a small picture is not enlarged");
    string log = string.Join("\n", res.Log);
    Ok(log.Contains("C: page 11 to 12 - Photographs") && log.Contains("worked out automatically"), "the log lists each annexure's pages and says the start page was automatic");
    var bm = File.ReadAllLines(bundle).Where(l => l.StartsWith("BOOKMARK")).ToArray();
    Ok(bm.Length == 6 && bm[0].Contains("p0 Affidavit of Alex Sample") && bm[1].Contains("p7 Annexures") && bm[2].Contains("Annexure A - Certificate (page 8)"), "bookmarks are written for the front document and each annexure");
    Ok(Pages(Path.Combine(res.OutputFolder!, "Test bundle - annexures only.pdf")).Length == 7, "the annexures-only file has 7 pages");
    string idx = File.ReadAllText(Path.Combine(res.OutputFolder!, "Test bundle - index.pdf"));
    Ok(idx.Contains("Index of annexures to the affidavit of Alex Sample") && idx.Contains("TEXT 9-10") && idx.Contains("TEXT Photographs"), "the index lists each annexure with its page range");
    Ok(File.Exists(Path.Combine(res.OutputFolder!, "Build log.txt")), "a build log is written");
    Ok(before.SequenceEqual(Hashes(dir)), "no source file was changed");
    var res2 = Builder.Run(list, engine);
    Ok(res2.OutputFolder != res.OutputFolder && Directory.Exists(res.OutputFolder), "a second run makes a new output folder and overwrites nothing");
    Ok(!File.Exists(Path.Combine(res.OutputFolder!, "Test bundle - pages to sign.pdf")), "no signing set is made for the Label style");
}

// ------------------------------------------------------------------ certificate, signing set, replacements
Console.WriteLine("--- certificate, signing set and replacements ---");
{
    var engine = new FakeEngine();
    string list = MakeJob("cert", s => { s["Heading style"] = "Certificate"; s["Place"] = ""; s["Date"] = ""; s["First annexure page number"] = "20"; },
        replace: new[] { new object?[] { "", "C", 1.0, "signed.pdf", 2.0 }, new object?[] { 2.0, "", "", "signed.pdf", 1.0 } });
    var res = Builder.Run(list, engine);
    string bundle = Path.Combine(res.OutputFolder!, "Test bundle.pdf");
    string t = PageText(bundle, 7);
    Ok(t.Contains("before me:") && t.Contains("Signature of witness") && t.Contains("____") && t.Contains("Page 20"), "Certificate style adds 'before me', a signature line and blanks; a typed start page (20) is used");
    string sign = Path.Combine(res.OutputFolder!, "Test bundle - pages to sign.pdf");
    Ok(File.Exists(sign) && Pages(sign).Length == 4 && PageText(sign, 3).Contains("Annexure 'D'"), "a signing set holds the first page of each of the 4 annexures");
    var pages = Pages(bundle);
    Ok(pages[10].Contains("src=signed.pdf#1") && pages[10].Contains("copy=True"), "a page is replaced by annexure and page (C, page 1 -> signed scan page 2)");
    Ok(pages[1].Contains("src=signed.pdf#0"), "a page is replaced by its position in the bundle (page 2)");
    var only = Pages(Path.Combine(res.OutputFolder!, "Test bundle - annexures only.pdf"));
    Ok(only.Length == 7 && only[3].Contains("src=signed.pdf#1") && only[0].Contains("src=a.pdf"), "the annexures-only file carries the replaced (signed) page too");
    Ok(Pages(sign)[2].Contains("src=c1.jpg"), "the signing set stays as the unsigned pages");
    Ok(string.Join("\n", res.Log).Contains("Annexure C, page 1 replaced with page 2 of signed.pdf"), "replacements are recorded in the log");
}

// ------------------------------------------------------------------ other heading styles
Console.WriteLine("--- both-sign certificate; bundle attached to a letter ---");
{
    var engine = new FakeEngine();
    string list = MakeJob("both", s => { s["Heading style"] = "Certificate (both sign)"; s["Place"] = ""; s["Date"] = ""; });
    var res = Builder.Run(list, engine);
    string bundle = Path.Combine(res.OutputFolder!, "Test bundle.pdf");
    string t = PageText(bundle, 7);
    Ok(t.Contains("Signature of deponent") && t.Contains("Signature of witness") && t.Contains("affirmed at ____") && t.Contains("before me:"),
       "'Certificate (both sign)' has lines for the deponent and the witness, with place and date left to write in");
    var plan = Planner.Plan(JobReader.Read(list), engine, Planner.Check(JobReader.Read(list), engine).Sources);
    Ok(plan.Annexures[0].Lines.Count(l => Math.Abs(l.Width - 0.6) < 0.001) == 2 && plan.Annexures[0].Lines.Where(l => Math.Abs(l.Width - 0.6) < 0.001).All(l => l.X2 <= Layout.A4W - Layout.Side),
       "the two signature lines sit side by side inside the margins");
    Ok(File.Exists(Path.Combine(res.OutputFolder!, "Test bundle - pages to sign.pdf")), "it also makes a signing set");

    string wit = MakeJob("witness", s => { s["Heading style"] = "Certificate"; s["Witness name"] = "Maria Example"; s["Witness capacity"] = "Solicitor"; s["Witness address"] = "Level 5, 15 Broadway, Ultimo NSW 2007"; });
    res = Builder.Run(wit, engine);
    t = PageText(Path.Combine(res.OutputFolder!, "Test bundle.pdf"), 7);
    var planW = Planner.Plan(JobReader.Read(wit), engine, Planner.Check(JobReader.Read(wit), engine).Sources);
    var basePlan = Planner.Plan(JobReader.Read(MakeJob("witness0", s => s["Heading style"] = "Certificate")), engine, Planner.Check(JobReader.Read(Path.Combine(root, "witness0", "Bundle list.xlsx")), engine).Sources);
    Ok(t.Contains("Signature of witness | Maria Example | Solicitor | Level 5, 15 Broadway, Ultimo NSW 2007"), "the witness's name, capacity and address can be printed under the signature line");
    Ok(planW.Annexures[0].Y > basePlan.Annexures[0].Y + 20 && planW.Annexures[0].Texts.Where(x => x.Text is "Maria Example" or "Solicitor").All(x => x.Y < planW.Annexures[0].Y),
       "the document starts lower to make room, so the witness details never overlap it");
    string wl = MakeJob("witnesslines", s => { s["Heading style"] = "Certificate (both sign)"; s["Witness detail lines"] = "Yes"; });
    res = Builder.Run(wl, engine);
    t = PageText(Path.Combine(res.OutputFolder!, "Test bundle.pdf"), 7);
    Ok(t.Contains("Name:") && t.Contains("Capacity:"), "or 'Name:' and 'Capacity:' can be printed with lines to write on");
    string wr = MakeJob("witnessref", s => { s["Heading style"] = "Label"; s["Witness name"] = "Maria Example"; });
    res = Builder.Run(wr, engine);
    Ok(!PageText(Path.Combine(res.OutputFolder!, "Test bundle.pdf"), 7).Contains("Maria Example"), "witness details appear only in the Certificate styles");

    string letter = MakeJob("letter", s => { s["Heading style"] = "Reference"; s["Document"] = "letter"; s["Annexure word"] = "Attachment"; s["Deponent"] = "Example Legal Centre"; s["Place"] = ""; s["Sworn or affirmed"] = ""; },
        front: new[] { new object?[] { "submissions.pdf", "Letter" } });
    res = Builder.Run(letter, engine);
    bundle = Path.Combine(res.OutputFolder!, "Test bundle.pdf");
    t = PageText(bundle, 3);
    Ok(res.ExitCode == 0 && t.Contains("Attachment 'A'") && t.Contains("This is the attachment marked 'A' referred to in the letter from Example Legal Centre dated 1 December 2026.")
       && !t.Contains("before me") && !t.Contains("affirmed") && !t.Contains("Signature") && t.Contains("Page 4"),
       "'Reference' suits a bundle attached to a letter: 'referred to in the letter from ... dated ...', nothing sworn or signed");
    Ok(!File.Exists(Path.Combine(res.OutputFolder!, "Test bundle - pages to sign.pdf")) && !string.Join("\n", res.Log).Contains("Things to check"), "no signing set, and no warnings about place or sworn/affirmed");
    Ok(File.ReadAllText(Path.Combine(res.OutputFolder!, "Test bundle - index.pdf")).Contains("Index of attachments to the letter from Example Legal Centre"), "the index is titled for attachments to a letter");
    string bare = MakeJob("letter2", s => { s["Heading style"] = "Reference"; s["Document"] = "letter"; s["Deponent"] = ""; s["Date"] = ""; });
    res = Builder.Run(bare, engine);
    Ok(res.ExitCode == 0 && PageText(Path.Combine(res.OutputFolder!, "Test bundle.pdf"), 7).Contains("referred to in the letter.") && string.Join("\n", res.Log).Contains("will not say which letter"),
       "with no sender or date it still builds, and warns that the heading does not identify the letter");
}

// ------------------------------------------------------------------ exhibits, numbers, index at front, size limit
Console.WriteLine("--- other settings ---");
{
    var engine = new FakeEngine();
    string list = MakeJob("exhibit", s => { s["Annexure word"] = "Exhibit"; s["Index at front of bundle"] = "Yes"; s["Size limit (MB)"] = "1"; s["Page number format"] = "{n}"; },
        annexures: new[] { new object?[] { 1.0, "First", "a.pdf", "", "" }, new object?[] { 2.0, "Second", "b.pdf", "", "" } },
        front: new[] { new object?[] { "submissions.pdf", "Submissions" }, new object?[] { "affidavit.pdf", "Affidavit" } });
    var res = Builder.Run(list, engine);
    string bundle = Path.Combine(res.OutputFolder!, "Test bundle.pdf");
    var pages = Pages(bundle);
    Ok(pages.Length == 1 + 3 + 7 + 3 && pages[0].Contains("src=-"), "the index can be put at the front; two front documents go in order");
    string all = File.ReadAllText(bundle);
    Ok(all.Contains("  LINK p11\n") && all.Contains("  LINK p12\n") && all.Split("  LINK ").Length == 3 && !File.ReadAllText(Path.Combine(res.OutputFolder!, "Test bundle - index.pdf")).Contains("LINK"),
       "in the bundle each index entry is clickable and points at its exhibit's first page; the separate index has no links");
    Ok(PageText(bundle, 11).Contains("Exhibit '1'") && PageText(bundle, 11).Contains("This is the exhibit marked '1'") && PageText(bundle, 11).EndsWith("8"),
       "'Exhibit' and numbers work, and auto numbering follows the LAST front document (the 7-page affidavit -> 8)");
    string small = Path.Combine(res.OutputFolder!, "Test bundle - under 1MB.pdf");
    Ok(File.Exists(small) && new FileInfo(small).Length <= 1024 * 1024 && new FileInfo(bundle).Length > 1024 * 1024 && Pages(small).Skip(11).All(p => !p.Contains("raster=0")),
       "a size limit produces a second copy under the limit, with the exhibit pages as pictures");
    Ok(Pages(small).Take(11).All(p => p.Contains("raster=0")), "front documents are never re-rendered in the smaller copy");
    Ok(!Directory.GetFiles(res.OutputFolder!).Any(f => f.EndsWith(".tmp")), "no temporary file is left behind");
    var noRaster = new FakeEngine { CanRasterise = false };
    var res3 = Builder.Run(list, noRaster);
    Ok(res3.ExitCode == 0 && string.Join("\n", res3.Log).Contains("cannot make a smaller copy"), "without a page renderer the build still succeeds and says no smaller copy could be made");
}

// ------------------------------------------------------------------ refusing bad lists
Console.WriteLine("--- bad lists are refused ---");
{
    var engine = new FakeEngine();
    string list = MakeJob("bad", s => { s["Deponent"] = ""; s["First annexure page number"] = "eight"; },
        annexures: new[]
        {
            new object?[] { "A", "Missing", "nothere.pdf", "", "" }, new object?[] { "B", "Range", "d.pdf", "2-9", "" },
            new object?[] { "A", "Split", "a.pdf", "", "" }, new object?[] { "C", "Locked", "locked.pdf", "", "" },
            new object?[] { "D", "Word file", "letter.docx", "", "" },
        },
        replace: new[] { new object?[] { "", "Z", 1.0, "signed.pdf", 1.0 }, new object?[] { "", "B", 1.0, "signed.pdf", 5.0 } });
    File.WriteAllText(Path.Combine(Path.GetDirectoryName(list)!, "letter.docx"), "x");
    var res = Builder.Run(list, engine);
    string log = string.Join("\n", res.Log);
    Ok(res.ExitCode == 1 && res.OutputFolder == null && !Directory.GetDirectories(Path.GetDirectoryName(list)!).Any(), "a list with problems builds nothing at all");
    Ok(log.Contains("row 2: file not found") && log.Contains("row 3: pages '2-9' are outside the file") && log.Contains("row 4: Annexure A appears in two separate places")
       && log.Contains("password-protected") && log.Contains("'.docx' files are not supported") && log.Contains("'Deponent' is blank")
       && log.Contains("must be a whole number") && log.Contains("there is no Annexure Z") && log.Contains("'Page in file' is 5, but the file has 2"),
       "every problem is listed at once, with its sheet and row");
    string list2 = MakeJob("bad2", replace: new[] { new object?[] { 99.0, "", "", "signed.pdf", 1.0 } });
    var sw = new StringWriter();
    int code = Cli.Run(new[] { "build", list2 }, engine, sw);
    Ok(code == 1 && sw.ToString().Contains("the bundle has only 14 pages") && !Directory.GetDirectories(Path.GetDirectoryName(list2)!).Any(),
       "a replacement beyond the end of the bundle stops the build before anything is written");
    sw = new StringWriter();
    code = Cli.Run(new[] { "check", list2 }, engine, sw);
    Ok(code == 1 && sw.ToString().Contains("the bundle has only 14 pages"), "'check' catches it too, so a list that passes the check will build");
    string list2b = MakeJob("bad2b", s => s["Deponent"] = "", replace: new[] { new object?[] { 99.0, "", "", "signed.pdf", 1.0 }, new object?[] { "", "A", 5.0, "signed.pdf", 1.0 } });
    string log2b = string.Join("\n", Builder.Run(list2b, engine).Log);
    Ok(log2b.Contains("'Deponent' is blank") && !log2b.Contains("only 14 pages"), "replacement positions are only worked out once the rest of the list is right");
    string list2c = MakeJob("bad2c", replace: new[] { new object?[] { 99.0, "", "", "signed.pdf", 1.0 }, new object?[] { "", "A", 5.0, "signed.pdf", 1.0 } });
    string log2c = string.Join("\n", Builder.Run(list2c, engine).Log);
    Ok(log2c.Contains("the bundle has only 14 pages") && log2c.Contains("row 3: 'Page' is 5, but Annexure A has only 1 page(s)"), "every replacement that cannot be made is listed, not just the first");
    string list3 = MakeJob("flat"); var nr = new FakeEngine { CanRasterise = false };
    Ok(Builder.Run(list3, nr).ExitCode == 1, "Flatten is refused (not silently skipped) where pages cannot be turned into pictures");
    sw = new StringWriter();
    File.WriteAllText(Path.Combine(root, "notes.xlsx"), "not a real spreadsheet");
    Ok(Cli.Run(new[] { Path.Combine(root, "notes.xlsx") }, engine, sw) == 1 && sw.ToString().Contains("not an .xlsx spreadsheet"), "a file that is not really a spreadsheet gives a plain message");
}

// ------------------------------------------------------------------ things noticed and looked after
Console.WriteLine("--- warnings; forms and comments; a build that fails part-way ---");
{
    var engine = new FakeEngine();
    string list = MakeJob("typo", s => { s["Deponant"] = "A. Typo"; s["Case title"] = "Sample v \u0645\u062b\u0627\u0644"; });
    File.WriteAllText(Path.Combine(Path.GetDirectoryName(list)!, "~$Bundle list.xlsx"), "lock");
    var res = Builder.Run(list, engine);
    string log = string.Join("\n", res.Log);
    Ok(res.ExitCode == 0 && log.Contains("'Deponant' is not a setting this program knows"), "a misspelt setting name is pointed out instead of being silently ignored");
    Ok(log.Contains("looks to be open in Excel"), "a spreadsheet still open in Excel is pointed out (unsaved changes are not read)");
    Ok(log.Contains("letters join or reorder"), "text in a script this program cannot draw reliably (Arabic here) is pointed out");
    Ok(!string.Join("\n", Builder.Run(MakeJob("clean"), engine).Log).Contains("Things to check"), "an ordinary list raises none of these");

    string form = MakeJob("form", annexures: new[] { new object?[] { "A", "Application form", "form.pdf", "", "" }, new object?[] { "B", "Same, flattened", "form.pdf", "2", "Yes" } });
    res = Builder.Run(form, engine);
    var pages = Pages(Path.Combine(res.OutputFolder!, "Test bundle.pdf"));
    log = string.Join("\n", res.Log);
    Ok(pages[7].Contains("raster=0") && pages[8].Contains("raster=200") && pages[9].Contains("raster=200") && pages[10].Contains("raster=0"),
       "pages with form fields, comments or stamps are turned into pictures so these show; other pages of the file are left alone");
    Ok(log.Contains("row 2: page(s) 2-3 of form.pdf carry form fields, comments or stamps") && !log.Contains("row 3: page(s)") && log.Contains("source page(s) 2-3 turned into pictures"),
       "the log says which pages, and says nothing about a file already set to Flatten");
    res = Builder.Run(MakeJob("form2", annexures: new[] { new object?[] { "A", "Application form", "form.pdf", "", "" } }), new FakeEngine { CanRasterise = false });
    Ok(res.ExitCode == 0 && string.Join("\n", res.Log).Contains("MISSING from the bundle"), "where pages cannot be turned into pictures, the log warns that those items will be missing");

    string broken = MakeJob("broken", s => s["Heading style"] = "Certificate");
    var sw = new StringWriter();
    int code = Cli.Run(new[] { "build", broken }, new FakeEngine { FailOnWrite = 3 }, sw);
    Ok(code == 1 && sw.ToString().Contains("Stopped:") && !Directory.GetDirectories(Path.GetDirectoryName(broken)!).Any(), "a build that fails part-way leaves no half-made output folder behind");
    string keep = Path.Combine(Path.GetDirectoryName(broken)!, "a.pdf");
    Ok(File.Exists(keep) && File.Exists(broken), "and the source files are untouched");
}

// ------------------------------------------------------------------ starting a list from a folder; command line
Console.WriteLine("--- new list from a folder; command line ---");
{
    var engine = new FakeEngine();
    string dir = Path.Combine(root, "fromfolder");
    Directory.CreateDirectory(dir);
    foreach (var f in new[] { "10 Letter.pdf", "2 Quote.pdf", "1 Certificate (from eml).pdf", "3 Photo.JPG", "notes.txt", "draft.docx" })
        File.WriteAllText(Path.Combine(dir, f), "pages: 595x842");
    var sw = new StringWriter();
    int code = Cli.Run(new[] { dir }, engine, sw);
    string made = Path.Combine(dir, "Bundle list.xlsx");
    var job = JobReader.Read(made);
    Ok(code == 0 && job.Annexures.Select(a => a.File).SequenceEqual(new[] { "1 Certificate (from eml).pdf", "2 Quote.pdf", "3 Photo.JPG", "10 Letter.pdf" }),
       "dragging a folder makes a list of its PDFs and pictures in natural order (2 before 10), ignoring other files");
    Ok(job.Annexures.Select(a => a.Letter).SequenceEqual(new[] { "A", "B", "C", "D" }) && job.Annexures[0].Description == "Certificate", "letters and starting descriptions are filled in");
    Ok(job.Settings.FirstPage == null && job.Settings.Heading == HeadingStyle.Label && job.ReadErrors.Count == 0, "the new list's settings read back cleanly (start page auto, Label)");
    Cli.Run(new[] { dir }, engine, new StringWriter());
    Ok(File.Exists(Path.Combine(dir, "Bundle list (2).xlsx")), "an existing list is never overwritten");
    sw = new StringWriter();
    code = Cli.Run(new[] { "check", made }, engine, sw);
    Ok(code == 1 && sw.ToString().Contains("'Deponent' is blank"), "'check' reports problems without building");
    string opened = "";
    string good = MakeJob("cli");
    code = Cli.Run(new[] { good }, engine, new StringWriter(), f => opened = f);
    Ok(code == 0 && Directory.Exists(opened), "dragging a spreadsheet builds it and hands the output folder to be opened");
    Ok(Cli.Run(Array.Empty<string>(), engine, new StringWriter()) == 2, "running with nothing shows the instructions");
    string some = Path.Combine(root, "somefiles"), other = Path.Combine(root, "elsewhere");
    Directory.CreateDirectory(some); Directory.CreateDirectory(other);
    foreach (var f in new[] { "10 Letter.pdf", "2 Quote.pdf", "9 Not wanted.pdf", "draft.docx" }) File.WriteAllText(Path.Combine(some, f), "pages: 595x842");
    File.WriteAllText(Path.Combine(other, "3 Photo.jpg"), "pages: 900x600");
    sw = new StringWriter();
    code = Cli.Run(new[] { Path.Combine(some, "10 Letter.pdf"), Path.Combine(other, "3 Photo.jpg"), Path.Combine(some, "2 Quote.pdf") }, engine, sw);
    job = JobReader.Read(Path.Combine(some, "Bundle list.xlsx"));
    Ok(code == 0 && job.Annexures.Select(a => a.File).SequenceEqual(new[] { "2 Quote.pdf", Path.Combine(other, "3 Photo.jpg"), "10 Letter.pdf" }),
       "dragging several PDFs and pictures makes a list of just those, in natural order (a file from another folder keeps its full path)");
    Ok(Planner.Check(job, engine).Errors.All(e => !e.Contains("not found")), "and every file in that list is found");
    sw = new StringWriter();
    Ok(Cli.Run(new[] { Path.Combine(some, "2 Quote.pdf"), Path.Combine(some, "draft.docx") }, engine, sw) == 2 && sw.ToString().Contains("draft.docx") && !File.Exists(Path.Combine(some, "Bundle list (2).xlsx")),
       "dragging several files that are not all PDFs or pictures makes nothing and says which");
}

// ------------------------------------------------------------------ service defaults and wording
Console.WriteLine("--- a service's defaults and its own wording ---");
{
    var engine = new FakeEngine();
    var blanks = new Dictionary<string, string>
    {
        ["annexure"] = "annexure", ["letter"] = "A", ["document"] = "affidavit", ["deponent"] = "Alex Sample", ["sworn"] = "affirmed", ["place"] = "", ["date"] = "",
    };
    Ok(Wording.Fill("Marked '{letter}'[ at {place}][ for {deponent}].", blanks, blankLines: false) == "Marked 'A' for Alex Sample.",
       "a part of the wording in [square brackets] is left out when what it needs is blank");
    Ok(Wording.Fill("at {place} on {date}", blanks, blankLines: true) == $"at {Wording.BlankLine} on {Wording.BlankLine}",
       "a blank place or date outside brackets becomes a line to write on");
    Ok(Wording.Problem("the {annexure} marked {leter}") != null && Wording.Problem("an [unclosed part") != null && Wording.Parts.All(p => Wording.Problem(p.Default) == null),
       "a misspelt placeholder or an unpaired bracket is caught, and all the built-in wording passes");

    // The first time the program is started with nothing dragged on, it makes the defaults spreadsheet beside itself.
    string prog = Path.Combine(root, "program folder");
    Directory.CreateDirectory(prog);
    string defaultsPath = Path.Combine(prog, ServiceDefaults.FileName);
    var said = new StringWriter();
    int code = Cli.Run(Array.Empty<string>(), engine, said, null, prog);
    Ok(code == 0 && File.Exists(defaultsPath) && said.ToString().Contains(defaultsPath), "the first run with nothing dragged makes the defaults spreadsheet beside the program and says so");
    Ok(Cli.Run(Array.Empty<string>(), engine, new StringWriter(), null, prog) == 2, "after that, running with nothing shows the instructions as before");
    string fingerprint = Builder.Sha256(defaultsPath);
    said = new StringWriter();
    string shown = "";
    code = Cli.Run(new[] { "setup" }, engine, said, f => shown = f, prog);
    Ok(code == 0 && Builder.Sha256(defaultsPath) == fingerprint && said.ToString().Contains(defaultsPath) && shown == prog,
       "'setup' never overwrites existing defaults: it says where they are and opens the folder");
    var asMade = ServiceDefaults.Load(prog)!;
    Ok(asMade.Warnings.Count == 0 && !asMade.Phrases.IsCustom && !asMade.Values.ContainsKey("Deponent") && asMade.Values["Heading style"] == "Label",
       "the defaults spreadsheet as first made reads back cleanly, holds no matter-specific setting and changes nothing");
    string plain = Path.Combine(root, "plain matter");
    Directory.CreateDirectory(plain);
    File.WriteAllText(Path.Combine(plain, "1 Lease.pdf"), "pages: 595x842");
    Cli.Run(new[] { plain }, engine, new StringWriter(), null, prog);
    Ok(!XlsxReader.Read(Path.Combine(plain, "Bundle list.xlsx")).ContainsKey("Wording"), "with the wording left as built in, a new list carries no Wording sheet");
    Ok(ServiceDefaults.Load(Path.Combine(root, "nowhere")) == null && ServiceDefaults.Load(null) == null, "no defaults spreadsheet means no defaults, not an error");

    // A list can be written with its front documents and its settings filled in (the 'sample' command does this).
    string filledDir = Path.Combine(root, "filled in");
    Directory.CreateDirectory(filledDir);
    File.WriteAllText(Path.Combine(filledDir, "0 Affidavit.pdf"), "pages: 595x842, 595x842");
    File.WriteAllText(Path.Combine(filledDir, "1 Lease.pdf"), "pages: 595x842");
    var filledIn = new ServiceDefaults();
    filledIn.Values["Deponent"] = "Alex Sample";
    filledIn.Values["Output name"] = "Filled";
    ListMaker.Write(Path.Combine(filledDir, "Bundle list.xlsx"), new[] { "1 Lease.pdf" }, filledIn, new[] { "0 Affidavit.pdf" });
    var filledRes = Builder.Run(Path.Combine(filledDir, "Bundle list.xlsx"), engine);
    Ok(filledRes.ExitCode == 0 && filledRes.OutputFolder != null && Pages(Path.Combine(filledRes.OutputFolder, "Filled.pdf")).Length == 3
       && string.Join("\n", filledRes.Log).Contains("Page numbers start at 3"),
       "a list written with a front document and filled-in settings builds as it stands, numbering from the page after the front document");

    // A service fills in its defaults. Every new list starts from them and carries the service's wording.
    string svc = Path.Combine(root, "service folder");
    Directory.CreateDirectory(svc);
    XlsxWriter.Write(Path.Combine(svc, ServiceDefaults.FileName), new[]
    {
        new XlsxWriter.Sheet("Defaults", new List<IReadOnlyList<object?>>
        {
            new object?[] { "Setting", "Value" }, new object?[] { "Place", "Parramatta" }, new object?[] { "Heading style", "Certificate" },
            new object?[] { "Witness name", "Maria Example" }, new object?[] { "Witness capacity", "Solicitor" }, new object?[] { "Plaice", "Sydney" },
        }),
        new XlsxWriter.Sheet("Wording", new List<IReadOnlyList<object?>>
        {
            new object?[] { "Part", "Wording" },
            new object?[] { "Witness signature", "Signature of authorised witness" },
            new object?[] { "Label heading", "This has a {mistake} in it" },
        }),
    });
    string matter = Path.Combine(root, "matter");
    Directory.CreateDirectory(matter);
    File.WriteAllText(Path.Combine(matter, "1 Lease.pdf"), "pages: 595x842");
    said = new StringWriter();
    code = Cli.Run(new[] { matter }, engine, said, null, svc);
    var fromDefaults = JobReader.Read(Path.Combine(matter, "Bundle list.xlsx"));
    Ok(code == 0 && fromDefaults.Settings.Place == "Parramatta" && fromDefaults.Settings.Heading == HeadingStyle.Certificate
       && fromDefaults.Settings.WitnessName == "Maria Example" && fromDefaults.Settings.Deponent == "" && fromDefaults.Annexures.Count == 1,
       "a new list starts from the service's defaults, and matter-specific settings stay blank");
    Ok(said.ToString().Contains("'Plaice'") && said.ToString().Contains("{mistake}"), "a misspelt default or faulty wording is reported and left out, and the list is still made");
    Ok(fromDefaults.ReadErrors.Count == 0 && fromDefaults.Settings.Wording["Witness signature"] == "Signature of authorised witness"
       && fromDefaults.Settings.Wording["Label heading"] == Wording.DefaultFor("Label heading"),
       "the list carries the service's wording on its own Wording sheet, so it builds the same on any computer");

    // A list with a Wording sheet prints that wording.
    string wordedDir = Path.Combine(root, "worded");
    Directory.CreateDirectory(wordedDir);
    File.WriteAllText(Path.Combine(wordedDir, "a.pdf"), "pages: 595x842");
    var wordedSettings = new List<IReadOnlyList<object?>>
    {
        new object?[] { "Setting", "Value" }, new object?[] { "Deponent", "Alex Sample" }, new object?[] { "Heading style", "Certificate" },
        new object?[] { "Place", "Parramatta" }, new object?[] { "Output name", "Worded" },
    };
    var oneAnnexure = new List<IReadOnlyList<object?>> { new object?[] { "Letter", "Description", "File", "Pages", "Flatten" }, new object?[] { "A", "Lease", "a.pdf", "", "" } };
    string worded = Path.Combine(wordedDir, "Bundle list.xlsx");
    XlsxWriter.Write(worded, new[]
    {
        new XlsxWriter.Sheet("Settings", wordedSettings), new XlsxWriter.Sheet("Annexures", oneAnnexure),
        new XlsxWriter.Sheet("Wording", new List<IReadOnlyList<object?>>
        {
            new object?[] { "Part", "Wording" },
            new object?[] { "Certificate heading", "This is {annexure} '{letter}' to the {document} of {deponent}[, {sworn} at {place}][ on {date}], before me:" },
            new object?[] { "Witness signature", "Signature of authorised witness" },
            new object?[] { "Index heading", "Schedule of {annexure}s[ to the {document} of {deponent}]" },
        }),
    });
    var res = Builder.Run(worded, engine);
    string first = res.OutputFolder == null ? "" : PageText(Path.Combine(res.OutputFolder, "Worded.pdf"), 0);
    Ok(res.ExitCode == 0 && first.Contains("This is annexure 'A' to the affidavit of Alex Sample, affirmed at Parramatta, before me:") && first.Contains("Signature of authorised witness"),
       "a list with a Wording sheet prints that wording (the date part drops out here, because the date is blank)");
    Ok(res.OutputFolder != null && File.ReadAllText(Path.Combine(res.OutputFolder, "Worded - index.pdf")).Contains("Schedule of annexures to the affidavit of Alex Sample"),
       "and the index takes its title from the Wording sheet too");

    // Wording that cannot be used stops the build with a plain message.
    string faultyDir = Path.Combine(root, "faulty wording");
    Directory.CreateDirectory(faultyDir);
    File.WriteAllText(Path.Combine(faultyDir, "a.pdf"), "pages: 595x842");
    string faulty = Path.Combine(faultyDir, "Bundle list.xlsx");
    XlsxWriter.Write(faulty, new[]
    {
        new XlsxWriter.Sheet("Settings", wordedSettings), new XlsxWriter.Sheet("Annexures", oneAnnexure),
        new XlsxWriter.Sheet("Wording", new List<IReadOnlyList<object?>>
        {
            new object?[] { "Part", "Wording" }, new object?[] { "Certificate heading", "The {anexure} marked '{letter}'" }, new object?[] { "Certificat heading", "Anything" },
        }),
    });
    res = Builder.Run(faulty, engine, checkOnly: true);
    string faultyLog = string.Join("\n", res.Log);
    Ok(res.ExitCode == 1 && faultyLog.Contains("{anexure}") && faultyLog.Contains("'Certificat heading'"),
       "a misspelt placeholder on a list's Wording sheet stops the build, and a misspelt part name is warned about");
}

// ------------------------------------------------------------------ Word documents: checked before Word sees them
Console.WriteLine("--- Word documents: checked before they are opened ---");
// An invented .docx: a zip holding the named parts. 'body' is the inside of the document's body.
string MakeDocx(string path, string body = "<w:p><w:r><w:t>An invented letter.</w:t></w:r></w:p>", params (string Name, string Xml)[] parts)
{
    const string w = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
    using var zip = new System.IO.Compression.ZipArchive(new FileStream(path, FileMode.CreateNew), System.IO.Compression.ZipArchiveMode.Create);
    void Put(string name, string xml) { using var s = new StreamWriter(zip.CreateEntry(name).Open()); s.Write(xml); }
    Put("[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"/>");
    Put("word/document.xml", $"<w:document {w}><w:body>{body}</w:body></w:document>");
    foreach (var part in parts) Put(part.Name, part.Xml);
    return path;
}
string Rels(string kind, string target, bool external = true) =>
    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" "
    + $"Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/{kind}\" Target=\"{target}\"{(external ? " TargetMode=\"External\"" : "")}/></Relationships>";
string FieldRuns(params string[] pieces) =>
    "<w:p><w:r><w:fldChar w:fldCharType=\"begin\"/></w:r>" + string.Concat(pieces.Select(p => $"<w:r><w:instrText>{p}</w:instrText></w:r>"))
    + "<w:r><w:fldChar w:fldCharType=\"separate\"/></w:r><w:r><w:t>shown</w:t></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r></w:p>";
{
    string dir = Path.Combine(root, "wordcheck");
    Directory.CreateDirectory(dir);
    string D(string name) => Path.Combine(dir, name);
    WordFindings Check(string name, string? body = null, params (string, string)[] parts) =>
        WordCheck.Inspect(body == null ? MakeDocx(D(name), parts: parts) : MakeDocx(D(name), body, parts));
    string Refused(string path) { try { WordCheck.Inspect(path); return ""; } catch (ToolException e) { return e.Message; } }

    var plain = Check("plain.docx", FieldRuns(" PAGE ") + "<w:p><w:fldSimple w:instr=\" DATE \\@ &quot;d MMMM yyyy&quot; \"><w:r><w:t>1 December 2026</w:t></w:r></w:fldSimple></w:p>",
        ("word/_rels/document.xml.rels", Rels("hyperlink", "https://example.org/page")), ("word/_rels/header1.xml.rels", Rels("image", "media/image1.png", external: false)));
    Ok(plain.Refusals.Count == 0 && plain.Notes.Count == 0, "an ordinary document passes: a link to click, a picture inside the file, and page and date fields are all fine");
    var template = Check("template.docx", null, ("word/_rels/settings.xml.rels", Rels("attachedTemplate", "https://example.org/letterhead.dotx")));
    Ok(template.Refusals.Count == 1 && template.Refusals[0].Contains("a template") && template.Refusals[0].Contains("example.org"), "a template kept on the internet is refused, and the address is given");
    Ok(Check("unc.docx", null, ("word/_rels/document.xml.rels", Rels("image", "\\\\fileserver\\share\\logo.png"))).Refusals.Count == 1
       && Check("unc2.docx", null, ("word/_rels/document.xml.rels", Rels("oleObject", "file://fileserver/share/book.xlsx"))).Refusals.Count == 1,
       "so is a picture or a linked object on a network share, however the address is written");
    var local = Check("local.docx", null, ("word/_rels/settings.xml.rels", Rels("attachedTemplate", "file:///C:\\Templates\\Letter.dotx")));
    Ok(local.Refusals.Count == 0 && local.Notes.Count == 1 && local.Notes[0].Contains("on this computer") && !local.Notes[0].Contains("CHECK"), "a template on the computer itself is allowed, and noted for the log");
    var localPicture = Check("localpicture.docx", null, ("word/_rels/document.xml.rels", Rels("image", "file:///C:\\Pictures\\seal.png")));
    var localField = Check("localfield.docx", FieldRuns(" INCLUDEPICTURE &quot;C:\\\\Pictures\\\\seal.png&quot; "));
    Ok(localPicture.Refusals.Count == 0 && localPicture.Notes.Single().StartsWith("CHECK THIS FILE") && localField.Refusals.Count == 0 && localField.Notes.Single().StartsWith("CHECK THIS FILE"),
       "a linked picture on the computer itself is allowed but marked 'CHECK THIS FILE', since the PDF then depends on what is at that place");
    Func<char, bool> mapped = letter => char.ToUpperInvariant(letter) == 'S';
    var onMapped = WordCheck.Inspect(MakeDocx(D("mapped.docx"), parts: ("word/_rels/settings.xml.rels", Rels("attachedTemplate", "file:///S:\\Templates\\Letter.dotx"))), mapped);
    Ok(onMapped.Refusals.Count == 1 && onMapped.Refusals[0].Contains("network share") && WordCheck.IsRemote("s:\\Templates\\Letter.dotx", mapped) && WordCheck.IsRemote("file://localhost/S:/a.dotx", mapped)
       && !WordCheck.IsRemote("T:\\Templates\\Letter.dotx", mapped) && WordCheck.Inspect(MakeDocx(D("mapped2.docx"), FieldRuns(" INCLUDETEXT &quot;S:\\\\Shared\\\\terms.docx&quot; ")), mapped).Refusals.Count == 1,
       "a drive letter that is a mapped network drive counts as a network location and is refused, template included");
    Ok(Check("field.docx", FieldRuns(" INCLUDE", "PICTURE  &quot;https://exam", "ple.org/pixel.png&quot; \\d ")).Refusals.Count == 1,
       "a field that brings in a picture from the internet is refused, even with its instruction split into pieces");
    Ok(Check("field2.docx", "<w:p><w:fldSimple w:instr=\"INCLUDETEXT &quot;\\\\\\\\fileserver\\\\share\\\\terms.docx&quot;\"/></w:p>").Refusals.Count == 1
       && Check("field3.docx", FieldRuns(" INCLUDEPICTURE &quot;C:\\\\Pictures\\\\seal.png&quot; ")).Refusals.Count == 0,
       "a field naming a network share is refused; one naming a file on the computer is not");
    Ok(Check("dde.docx", FieldRuns(" DDEAUTO c:\\\\windows\\\\system32\\\\cmd.exe &quot;/k&quot; ")).Refusals.Single().Contains("DDEAUTO")
       && Check("nested.docx", "<w:p><w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText> INCLUDEPICTURE </w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"begin\"/></w:r>"
           + "<w:r><w:instrText> QUOTE &quot;x&quot; </w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r></w:p>").Refusals.Count == 1,
       "a field that starts another program is refused, and so is one whose source is hidden inside another field");
    Ok(WordCheck.IsRemote("HTTPS://example.org/a") && WordCheck.IsRemote("ftp://example.org/a") && WordCheck.IsRemote("//server/share") && WordCheck.IsRemote("file:////server/share/a.dotx")
       && WordCheck.IsRemote("file:%5C%5Cserver%5Cshare") && !WordCheck.IsRemote("C:\\a\\b.dotx") && !WordCheck.IsRemote("file:///C:/a/b.dotx") && !WordCheck.IsRemote("file://localhost/C:/a.dotx") && !WordCheck.IsRemote("media/image1.png"),
       "an address counts as on this computer only when it plainly is: a drive letter, file:///, or a path beside the document");
    File.WriteAllText(D("text.docx"), "not a real document");
    File.WriteAllBytes(D("old.docx"), new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, 0, 0 });
    Ok(Refused(D("text.docx")).Contains("not a Word document") && Refused(D("old.docx")).Contains("password-protected")
       && Refused(MakeDocx(D("broken.docx"), "<w:p><w:r>")).Contains("could not be checked"),
       "a file that is not a .docx, one locked with a password, and a damaged one each get a plain message and are not opened");
}

// ------------------------------------------------------------------ converting Word documents
Console.WriteLine("--- converting Word documents to PDF ---");
{
    var engine = new FakeEngine();
    string dir = Path.Combine(root, "convert");
    Directory.CreateDirectory(dir);
    Directory.CreateDirectory(Path.Combine(dir, "older"));
    MakeDocx(Path.Combine(dir, "2 Letter to the agent.docx"));
    MakeDocx(Path.Combine(dir, "1 Statement draft.docm"));
    MakeDocx(Path.Combine(dir, "older", "3 Notice.docx"));
    File.WriteAllText(Path.Combine(dir, "~$Letter to the agent.docx"), "lock");
    File.WriteAllText(Path.Combine(dir, "4 Receipt.pdf"), "pages: 595x842");
    var before = Hashes(dir);
    var word = new FakeWord();
    var when = new DateTime(2026, 12, 4, 9, 30, 0);
    var res = Converter.Run(new[] { dir }, engine, word, now: when);
    string outDir = Path.Combine(dir, "Converted to PDF 2026-12-04 0930");
    string log = string.Join("\n", res.Log);
    Ok(res.ExitCode == 0 && res.OutputFolder == outDir && File.Exists(Path.Combine(outDir, "2 Letter to the agent (from docx).pdf")) && File.Exists(Path.Combine(outDir, "1 Statement draft (from docm).pdf")),
       "the Word documents in a folder are converted into a new 'Converted to PDF' folder, each PDF named for where it came from");
    Ok(word.Opened.SequenceEqual(new[] { "1 Statement draft.docm", "2 Letter to the agent.docx" }), "other files, Word's lock files and folders inside are left alone");
    Ok(File.ReadAllLines(Path.Combine(outDir, "Conversion log.txt")).SequenceEqual(res.Log) && log.Contains("source fingerprint (SHA-256): " + before[Path.Combine(dir, "2 Letter to the agent.docx")])
       && log.Contains("-> 2 Letter to the agent (from docx).pdf (2 page(s))  " + Builder.Sha256(Path.Combine(outDir, "2 Letter to the agent (from docx).pdf"))) && log.Contains("macros off and link updates off"),
       "a conversion log records each source's fingerprint, the PDF's page count and fingerprint, and how Word was used");
    Ok(before.SequenceEqual(Hashes(dir)) && log.Contains("Converted: 2.  Not converted: 0."), "no source file was changed");
    var again = Converter.Run(new[] { dir }, engine, word, now: when);
    Ok(again.OutputFolder == outDir + " (2)" && Directory.GetFiles(outDir).Length == 3, "a second run makes a new folder and overwrites nothing");
    word.Opened.Clear();
    Ok(Converter.Run(new[] { dir }, engine, word, new ConvertOptions(Recursive: true), when).ExitCode == 0 && word.Opened.SequenceEqual(new[] { "1 Statement draft.docm", "2 Letter to the agent.docx", "3 Notice.docx" }),
       "folders inside are included when asked, but never an earlier 'Converted to PDF' folder");

    string odd = Path.Combine(root, "convert odd");
    Directory.CreateDirectory(odd);
    File.WriteAllText(Path.Combine(odd, "Old letter.doc"), "x");
    File.WriteAllText(Path.Combine(odd, "Old note.rtf"), "x");
    res = Converter.Run(new[] { odd }, engine, word, now: when);
    log = string.Join("\n", res.Log);
    Ok(res.ExitCode == 1 && res.OutputFolder == null && !Directory.GetDirectories(odd).Any() && log.Contains("'.doc' files are not converted") && log.Contains("'.rtf' files are not converted") && log.Contains("save it as a Word Document (.docx)"),
       "a .doc or .rtf file is not converted: the message says to save it as .docx first, and no empty folder is left");
    MakeDocx(Path.Combine(odd, "Linked.docx"), parts: ("word/_rels/settings.xml.rels", Rels("attachedTemplate", "https://example.org/letterhead.dotx")));
    MakeDocx(Path.Combine(odd, "Plain.docx"));
    word.Opened.Clear();
    res = Converter.Run(new[] { odd }, engine, word, now: when);
    log = string.Join("\n", res.Log);
    Ok(res.ExitCode == 1 && res.OutputFolder != null && word.Opened.SequenceEqual(new[] { "Plain.docx" }) && log.Contains("NOT CONVERTED: the document links to a template kept on the internet")
       && Directory.GetFiles(res.OutputFolder).Select(Path.GetFileName).OrderBy(f => f).SequenceEqual(new[] { "Conversion log.txt", "Plain (from docx).pdf" }),
       "a document that would make Word fetch something is never handed to Word; the others are still converted, and the log says which was not");

    // Word is never given the source itself, but a copy in which every field is locked, so that a date stays as it was saved.
    string dated = Path.Combine(root, "convert dated");
    Directory.CreateDirectory(dated);
    string datedDoc = MakeDocx(Path.Combine(dated, "Dated letter.docx"), "<w:p><w:r><w:t xml:space=\"preserve\">Written  on </w:t></w:r></w:p>" + FieldRuns(" DATE \\@ &quot;d MMMM yyyy&quot; ")
        + "<w:p><w:fldSimple w:instr=\" TIME \" w:fldLock=\"false\"><w:r><w:t>9:30 &amp; later</w:t></w:r></w:fldSimple></w:p>");
    string datedPrint = Builder.Sha256(datedDoc);
    var datedWord = new FakeWord();
    string workRoot = Path.Combine(root, "working copies");
    res = Converter.Run(new[] { datedDoc }, engine, datedWord, new ConvertOptions(WorkRoot: workRoot), when);
    Ok(res.ExitCode == 0 && datedWord.Opened.SequenceEqual(new[] { "Dated letter.docx" }) && datedWord.LastBody.Contains("<w:fldChar w:fldCharType=\"begin\" w:fldLock=\"true\" />")
       && datedWord.LastBody.Contains("<w:fldSimple w:instr=\" TIME \" w:fldLock=\"true\">"),
       "Word is handed a working copy in which every field is locked, so a date shows what was last saved, not the day of conversion");
    Ok(datedWord.LastBody.Contains("<w:t xml:space=\"preserve\">Written  on </w:t>") && datedWord.LastBody.Contains("9:30 &amp; later") && datedWord.LastBody.Contains(" DATE \\@ \"d MMMM yyyy\" "),
       "the rest of the copy is the document exactly, spaces included");
    Ok(Builder.Sha256(datedDoc) == datedPrint && Directory.GetFiles(dated).Length == 1 && Directory.GetFiles(res.OutputFolder!).Length == 2
       && datedWord.LastPath.StartsWith(workRoot) && !Directory.Exists(workRoot),
       "the source is untouched; the working copy is kept apart from the documents and is gone, folder and all, once Word has finished");
    string datedLog = string.Join("\n", res.Log);
    Ok(datedLog.Contains("made from a working copy of the document, not from the document itself") && datedLog.Contains("Every field in the copy was locked first, because Word otherwise fills in a date field with today's date")
       && datedLog.Contains("was deleted afterwards") && !datedLog.Contains("CHECK"),
       "the conversion log says the PDF was made from a copy with its fields locked, why, and that the copy was deleted");

    // A computer without Word, and a Word that never finishes.
    var noWord = new FakeWord { Installed = false };
    res = Converter.Run(new[] { datedDoc }, engine, noWord, new ConvertOptions(WorkRoot: workRoot), when);
    Ok(res.ExitCode == 1 && res.OutputFolder == null && noWord.Opened.Count == 0 && !Directory.Exists(workRoot) && Directory.GetDirectories(dated).Length == 1
       && string.Join("\n", res.Log).Contains("NOT CONVERTED: Microsoft Word is not installed on this computer, so Word documents cannot be converted"),
       "on a computer without Word the message says so plainly, and nothing is made, not even a working copy");
    var stuck = new FakeWord { Hang = true };
    res = Converter.Run(new[] { datedDoc }, engine, stuck, new ConvertOptions(WordTimeLimit: TimeSpan.FromMilliseconds(300), WorkRoot: workRoot), when);
    Ok(res.ExitCode == 1 && stuck.Abandoned == 1 && string.Join("\n", res.Log).Contains("NOT CONVERTED: Word did not finish within 0.3 second(s), so it was closed"),
       "a Word that does not finish within the time limit is closed, and the message says so");
    Ok(res.OutputFolder == null && Directory.GetDirectories(dated).Length == 1 && !Directory.Exists(workRoot) && Builder.Sha256(datedDoc) == datedPrint,
       "and it leaves nothing behind: no half-made PDF, no working copy, and the source as it was");

    // A run that was stopped before it could tidy up: the next run removes what it left, but never touches a run still going.
    string leftBehind = Path.Combine(workRoot, "stopped run"), stillGoing = Path.Combine(workRoot, "live run");
    Directory.CreateDirectory(leftBehind); Directory.CreateDirectory(stillGoing);
    File.WriteAllText(Path.Combine(leftBehind, "in use"), ""); File.WriteAllText(Path.Combine(leftBehind, "Client letter.docx"), "left behind");
    File.WriteAllText(Path.Combine(stillGoing, "Other letter.docx"), "in use");
    using (new FileStream(Path.Combine(stillGoing, "in use"), FileMode.CreateNew, FileAccess.Write, FileShare.None))
    {
        Converter.Run(new[] { datedDoc }, engine, new FakeWord(), new ConvertOptions(WorkRoot: workRoot), when);
        Ok(!Directory.Exists(leftBehind) && File.Exists(Path.Combine(stillGoing, "Other letter.docx")), "a working copy left by a run that was stopped part-way is removed by the next run; one belonging to a run still going is left alone");
    }
    WorkFolder.Sweep(workRoot);
    Ok(!Directory.Exists(workRoot), "once nothing is in use, the folder for working copies is gone altogether");

    string marked = Path.Combine(root, "convert marked");
    Directory.CreateDirectory(marked);
    MakeDocx(Path.Combine(marked, "Draft.docx"));
    var tracked = new FakeWord { Revisions = 3, Comments = 1 };
    res = Converter.Run(new[] { marked }, engine, tracked, now: when);
    Ok(res.ExitCode == 1 && res.OutputFolder == null && string.Join("\n", res.Log).Contains("still has 3 tracked change(s) and 1 comment(s)"), "a document with tracked changes or comments is refused, with the numbers");
    res = Converter.Run(new[] { marked }, engine, tracked, new ConvertOptions(WordMarkupAsFinal: true), when);
    Ok(res.ExitCode == 0 && string.Join("\n", res.Log).Contains("CHECK THIS FILE: 3 tracked change(s) and 1 comment(s) were present"), "unless that is asked for, when the log says to check the file");
    res = Converter.Run(new[] { marked }, engine, new FakeWord { FailPartWay = true }, now: when.AddMinutes(1));
    Ok(res.ExitCode == 1 && res.OutputFolder == null && !Directory.Exists(Path.Combine(marked, "Converted to PDF 2026-12-04 0931")) && string.Join("\n", res.Log).Contains("NOT CONVERTED: Word reported"),
       "a conversion that fails part-way leaves no half-made PDF behind");
    Ok(string.Join("\n", Converter.Run(new[] { marked }, engine, null, now: when.AddMinutes(2)).Log).Contains("only by the Windows program"), "without Word to drive, the message says so plainly");

    // The command line: a dragged document is converted; a dragged folder still only makes a list, and names what needs converting.
    string drag = Path.Combine(root, "convert drag");
    Directory.CreateDirectory(drag);
    MakeDocx(Path.Combine(drag, "Letter.docx"));
    File.WriteAllText(Path.Combine(drag, "Old letter.doc"), "x");
    File.WriteAllText(Path.Combine(drag, "1 Lease.pdf"), "pages: 595x842");
    var sw = new StringWriter();
    string opened = "";
    int code = Cli.Run(new[] { Path.Combine(drag, "Letter.docx") }, engine, sw, f => opened = f, null, new FakeWord());
    Ok(code == 0 && Directory.Exists(opened) && Directory.GetFiles(opened, "Letter (from docx).pdf").Length == 1 && sw.ToString().Contains("Check each PDF against its original"),
       "dragging a Word document converts it and hands the new folder to be opened");
    sw = new StringWriter();
    code = Cli.Run(new[] { drag }, engine, sw, null, null, new FakeWord());
    var listed = JobReader.Read(Path.Combine(drag, "Bundle list.xlsx"));
    Ok(code == 0 && listed.Annexures.Select(a => a.File).SequenceEqual(new[] { "1 Lease.pdf" }) && Directory.GetDirectories(drag).Length == 1
       && sw.ToString().Contains("  Letter.docx") && sw.ToString().Contains("  Old letter.doc") && sw.ToString().Contains("saved as a Word Document (.docx)"),
       "dragging a folder converts nothing: it makes the list and names the files that need converting first");
    sw = new StringWriter();
    code = Cli.Run(new[] { "convert", drag, "--word-markup-as-final" }, engine, sw, null, null, new FakeWord { Revisions = 1 });
    Ok(code == 1 && sw.ToString().Contains("CHECK THIS FILE: 1 tracked change(s)") && sw.ToString().Contains("Converted: 1.  Not converted: 1."), "'convert' takes a folder, and the option for tracked changes");
    Ok(Cli.Run(new[] { "convert", drag, "--no-such-option" }, engine, new StringWriter()) == 2 && Cli.Run(new[] { "convert" }, engine, new StringWriter()) == 2, "'convert' with nothing to convert, or an option it does not know, shows the instructions");

    // A converted PDF that goes into a bundle is pointed out in the build log.
    string used = MakeJob("converted", annexures: new[] { new object?[] { "A", "Letter", "Letter (from docx).pdf", "", "" }, new object?[] { "B", "Email", "Email to the agent (from eml) (2).pdf", "", "" }, new object?[] { "C", "Quote", "b.pdf", "", "" } });
    foreach (var f in new[] { "Letter (from docx).pdf", "Email to the agent (from eml) (2).pdf" }) File.WriteAllText(Path.Combine(Path.GetDirectoryName(used)!, f), "pages: 595x842");
    var built = Builder.Run(used, engine);
    string builtLog = string.Join("\n", built.Log);
    Ok(built.ExitCode == 0 && builtLog.Contains("Letter (from docx).pdf was converted from a Word document") && builtLog.Contains("Email to the agent (from eml) (2).pdf was converted from an email")
       && !builtLog.Contains("b.pdf was converted") && File.ReadAllText(Path.Combine(built.OutputFolder!, "Build log.txt")).Contains("Check it against the original"),
       "the build log points out each PDF whose name says it was converted, so that it is checked against its original");
}

try { Directory.Delete(root, true); } catch { }
Console.WriteLine();
Console.WriteLine(failed == 0 ? $"ALL {passed} TESTS PASSED" : $"{failed} TEST(S) FAILED, {passed} passed");
return failed == 0 ? 0 : 1;
