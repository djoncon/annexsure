using AnnexureTools;
using AnnexureTools.Tests;

// "make-list <folder>" writes a pre-filled list there (used to check the spreadsheet opens in Excel) and exits.
if (args.Length == 2 && args[0] == "make-list") { Console.WriteLine(ListMaker.FromFolder(args[1])); return 0; }

// "deep-container <folder>" converts a folder holding an Outlook message made of 8,000 storages, each inside the last. It is run as a
// program of its own by the test of that name, because a reader that goes too deep ends the whole program, tests and all.
if (args.Length == 2 && args[0] == "deep-container")
{
    string deepDir = args[1];
    var flat = CfbEntry.Storage("Root Entry", Enumerable.Range(1, 8000).Select(i => CfbEntry.Storage($"S{i:D5}")).ToArray());
    byte[] deep = CompoundFileWriter.Write(flat);
    int deepAt = (int)(BitConverter.ToUInt32(deep, 48) + 1) * 512;
    for (int i = 0; i <= 8000; i++)
    {
        int e = deepAt + i * 128;
        BitConverter.TryWriteBytes(deep.AsSpan(e + 68, 4), 0xFFFFFFFFu);
        BitConverter.TryWriteBytes(deep.AsSpan(e + 72, 4), 0xFFFFFFFFu);
        BitConverter.TryWriteBytes(deep.AsSpan(e + 76, 4), i == 8000 ? 0xFFFFFFFFu : (uint)(i + 1));
    }
    File.WriteAllBytes(Path.Combine(deepDir, "2 Deep.msg"), deep);
    try { CompoundFile.Read(deep); } catch (ToolException) { }
    Converter.Run(new[] { deepDir }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 4, 17, 0, 0), new FakeMail());
    return 0;
}

// "built-program <path to the built Annexsure.dll>" reads the Windows program's own code as it was built, and does nothing else. The tests are run before the
// program is built, and cannot read what is not yet there; the workflows run this once it is. The program's self-test makes the same check from inside the program.
if (args.Length == 2 && args[0] == "built-program")
{
    int wrong = 0;
    void Say(bool cond, string what) { Console.WriteLine((cond ? "PASS  " : "FAIL  ") + what); if (!cond) wrong++; }
    if (!File.Exists(args[1])) { Console.WriteLine($"FAIL  the built program's own code was not found at {args[1]}"); return 1; }
    var built = System.Reflection.Assembly.LoadFrom(Path.GetFullPath(args[1]));
    var names = Reach.Of(built);
    var offences = Reach.Offences(names, Reach.AllowedInTheWindowsProgram);
    var notListed = Reach.NotOnTheList(built, Reach.TheWindowsProgramRefersTo);
    Say(built.GetName().Name == "Annexsure" && names.Count > 3000 && names.Any(u => u.In == "AnnexureTools.App.FolderWindow"), $"the Windows program's own code was read as built: {names.Count:N0} names of types and members");
    Say(offences.Count == 0, "it names nothing of the network or the registry, no code outside .NET, and no way of finding or loading code by its name but the self-test's own look for four libraries; "
        + "the one thing in it that starts a program is the one place that starts File Explorer" + (offences.Count == 0 ? "" : " - " + string.Join(" | ", offences.Take(8))));
    Say(notListed.Count == 0, $"it refers to no library but the {Reach.TheWindowsProgramRefersTo.Count} on its list" + (notListed.Count == 0 ? "" : " - not on the list: " + string.Join(", ", notListed)));
    return wrong == 0 ? 0 : 1;
}

// "program-file <path to the built Annexsure.exe> <path to THIRD-PARTY-NOTICES.md>" holds the built program file against the notices, and does nothing else: every
// package in the file must be in the notices' table at the version it is there at, and the table must name none that is not there. The workflows run this once the
// program is built, so that a build with a later .NET SDK cannot put a later library into a release than the notices sent with it name.
if (args.Length == 3 && args[0] == "program-file")
{
    if (!File.Exists(args[1])) { Console.WriteLine($"FAIL  the program file was not found at {args[1]}"); return 1; }
    if (!File.Exists(args[2])) { Console.WriteLine($"FAIL  the notices were not found at {args[2]}"); return 1; }
    string notices = File.ReadAllText(args[2]);
    IReadOnlyList<string> disagree;
    try
    {
        var contents = ProgramFile.Read(File.ReadAllBytes(args[1]));
        Console.WriteLine($"PASS  the program file was read: {contents.Files.Count} files are packed into it, {contents.Files.Count(f => f.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))} of them libraries");
        disagree = ProgramFile.NotAsNoticed(contents, notices);
    }
    catch (ToolException e) { disagree = new[] { e.Message }; }
    foreach (string line in disagree) Console.WriteLine("FAIL  " + line);
    if (disagree.Count > 0) return 1;
    Console.WriteLine("PASS  every package in it is in the table in the notices at the version it is there at, and the table names none that is not there: " + ProgramFile.Summary(notices));
    Console.WriteLine("PASS  every library in it is one that its own record of the build lists, and gives the file version of itself that the record gives");
    string dotNet = ProgramFile.HostVersions(ProgramFile.Read(File.ReadAllBytes(args[1])).Host).FirstOrDefault() ?? "";
    Console.WriteLine($"PASS  .NET in the program file is {dotNet}: the notices name .NET without a patch number, and the part that starts the program is of one version with .NET's libraries beside it");
    return 0;
}

// For the tests that time a small input written to be slow. A generous limit in seconds shows little by itself: work that grows with the square of the input can pass
// it at one size. So each such input is tried at twice the size as well, and this asks that twice the input took about twice as long, not four times. The second
// added to it is for the smallest times, where the clock's own unsteadiness is larger than the work.
bool Steady(double once, double twice) => twice <= once * 3 + 1;

// The timing given for work that did not finish in the time it was waited for.
const double NotFinished = 999;

// How a timed input is judged where a number of seconds would not be steady. On a build machine shared with other work, anything may run several times slower for a
// while, and a limit in seconds that leaves room for that shows nothing. So the input is timed at one size and at twice that size, and only the growth is judged:
// twice the input must take about twice as long, not four times (Steady, above).
// Other work on the machine can still make one of the two timings long by itself. So where the two do not pass, both are taken again, up to three times in all, and
// the shortest of each is kept: other work only ever adds to a timing, so the shortest is the nearest to the work's own. Work that has really come to grow with the
// square of its input fails every time it is tried, and work that does not finish while it is waited for is never passed.
(bool Even, double Once, double Twice, int Tries) Grows(Func<double> once, Func<double> twice)
{
    double least = double.MaxValue, leastTwice = double.MaxValue;
    for (int tries = 1; ; tries++)
    {
        least = Math.Min(least, once());
        leastTwice = Math.Min(leastTwice, twice());
        bool even = least < NotFinished && leastTwice < NotFinished && Steady(least, leastTwice);
        if (even || tries == 3) return (even, least, leastTwice, tries);
    }
}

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
Console.WriteLine("--- how a timed test is judged: by how the time grows with the input, not by a number of seconds ---");
{
    // Invented timings, given in turn, so that the judging can be tried without waiting for a computer to be busy.
    int asked = 0;
    Func<double> Timings(params double[] seconds) { int next = 0; return () => { asked++; return seconds[Math.Min(next++, seconds.Length - 1)]; }; }
    var usual = Grows(Timings(0.5), Timings(0.7));
    Ok(usual.Even && usual.Tries == 1 && asked == 2, "twice the input in about twice the time passes at the first try, and nothing is timed again");
    var busy = Grows(Timings(3.2), Timings(5.8));
    Ok(busy.Even && busy.Tries == 1 && !(3.2 < 3 && 5.8 < 5),
       "timings like those of a busy computer (3.2 s and 5.8 s, where 0.5 s and 0.7 s are usual) pass, because the time still only doubled; a limit of 3 and 5 seconds failed them");
    asked = 0;
    var burst = Grows(Timings(1.0, 1.1, 1.0), Timings(6.0, 2.1, 2.0));
    Ok(burst.Even && burst.Tries == 2 && burst.Once == 1.0 && burst.Twice == 2.1 && asked == 4,
       "one timing made long by other work is taken again, and the shortest of each is kept: the second try passes");
    asked = 0;
    var squared = Grows(Timings(2.0, 2.1, 1.9), Timings(8.0, 8.4, 7.9));
    Ok(!squared.Even && squared.Tries == 3 && asked == 6 && squared.Once == 1.9 && squared.Twice == 7.9,
       "work that takes four times as long for twice the input fails, after three tries and no more");
    Ok(!Grows(Timings(1.0), Timings(NotFinished)).Even && !Grows(Timings(NotFinished), Timings(5.0)).Even && !Grows(Timings(NotFinished), Timings(NotFinished)).Even,
       "work that does not finish while it is waited for, at either size, is never passed");
}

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
    var firstBuild = Directory.GetFiles(res.OutputFolder!).ToDictionary(f => f, Builder.Sha256);
    var res2 = Builder.Run(list, engine);
    Ok(res2.OutputFolder != res.OutputFolder && Directory.Exists(res2.OutputFolder) && firstBuild.Count > 0 && Directory.GetFiles(res.OutputFolder!).Length == firstBuild.Count
       && firstBuild.All(f => File.Exists(f.Key) && Builder.Sha256(f.Key) == f.Value),
       "a second run makes a new output folder, and every file of the first run is byte for byte as it was");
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
    string shown = "";
    int code = Cli.Run(Array.Empty<string>(), engine, said, f => shown = f, prog);
    Ok(code == 0 && File.Exists(defaultsPath) && said.ToString().Contains(defaultsPath), "the first run with nothing dragged makes the defaults spreadsheet beside the program and says so");
    Ok(shown == "", "that first run shows no folder: the spreadsheet is made and named, and no window is opened");
    Ok(Cli.Run(Array.Empty<string>(), engine, new StringWriter(), null, prog) == 2, "after that, running with nothing shows the instructions as before");
    {
        // 'setup' where there is no spreadsheet yet: it makes one, and shows the folder it is kept in.
        string byHand = Path.Combine(root, "program folder set up by hand");
        Directory.CreateDirectory(byHand);
        string shownByHand = "";
        var saidByHand = new StringWriter();
        int made = Cli.Run(new[] { "setup" }, engine, saidByHand, f => shownByHand = f, byHand);
        Ok(made == 0 && File.Exists(Path.Combine(byHand, ServiceDefaults.FileName)) && saidByHand.ToString().Contains("Made: ") && shownByHand == byHand,
           "'setup' makes the defaults spreadsheet where there is none, and shows the program's own folder, where it is kept");
    }
    string fingerprint = Builder.Sha256(defaultsPath);
    said = new StringWriter();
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

// ------------------------------------------------------------------ Word documents are left alone; the convert command's own work
Console.WriteLine("--- Word documents are not converted, opened or read ---");
// A run that converts nothing leaves one thing: its log, as a single file beside the sources. These say that it is there and is the whole log,
// and count what else lies in the folder.
bool LoneLog(ConvertResult r, string folder) => r.OutputFolder == null && r.LogFile != null && Path.GetDirectoryName(r.LogFile) == folder
    && Path.GetFileName(r.LogFile).StartsWith("Conversion log 2026-12-04 ") && Path.GetFileName(r.LogFile).Contains(" (nothing converted)") && r.LogFile.EndsWith(".txt")
    && File.ReadAllLines(r.LogFile).SequenceEqual(r.Log);
int Besides(string folder) => Directory.GetFiles(folder).Count(f => !f.Contains(" (nothing converted)"));
// A file with a Word document's name. Nothing reads it, so it need not be one.
string MakeLetter(string path) { File.WriteAllText(path, "An invented letter. Nothing reads this file, so it is not a real Word document."); return path; }
string MakeEmail(string path, string subject)
{
    File.WriteAllText(path, string.Join("\r\n", "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: " + subject, "Date: Fri, 4 Dec 2026 09:15:00 +0800",
        "MIME-Version: 1.0", "Content-Type: text/plain; charset=utf-8", "", "An invented email: " + subject + ".", ""));
    return path;
}
{
    var engine = new FakeEngine();
    var when = new DateTime(2026, 12, 4, 9, 30, 0);
    string Entry(IEnumerable<string> lines, string name) => string.Join("\n", lines.SkipWhile(l => l != name).TakeWhile(l => l.Length > 0));
    const string advice = "This version does not convert Word documents. Open it in Word and save it as a PDF. "
        + "Word fills in an automatic date with today's date when it opens a document, so check every date in the PDF against the original.";

    // Only Word documents. Each is held open so that no other hand can open it: were the program to read one, the log would say it could not.
    string dir = Path.Combine(root, "word only");
    Directory.CreateDirectory(dir);
    string[] kinds = { "1 Statement draft.docm", "2 Letter to the agent.docx", "3 Old letter.doc", "4 Old note.rtf", "5 SHOUTED.DOCX" };
    foreach (var k in kinds) MakeLetter(Path.Combine(dir, k));
    File.WriteAllText(Path.Combine(dir, "~$Letter to the agent.docx"), "lock");
    File.WriteAllText(Path.Combine(dir, "6 Receipt.pdf"), "pages: 595x842");
    var before = Hashes(dir);
    string workRoot = Path.Combine(root, "word only work");
    var mail = new FakeMail();
    ConvertResult res;
    var held = kinds.Select(k => new FileStream(Path.Combine(dir, k), FileMode.Open, FileAccess.ReadWrite, FileShare.None)).ToList();
    try { res = Converter.Run(new[] { dir }, engine, new ConvertOptions(TimeZone: "UTC", WorkRoot: workRoot), when, mail); }
    finally { foreach (var h in held) h.Dispose(); }
    string log = string.Join("\n", res.Log);
    Ok(Converter.WordAdvice == advice && res.ExitCode == 1 && kinds.All(k => Entry(res.Log, k) == k + "\n  NOT CONVERTED: " + advice) && log.Contains("Converted: 0.  Not converted: 5."),
       "a Word document (.docx, .docm, .doc, .rtf) is not converted: the log says this version does not convert them, to open it in Word and save it as a PDF, and to check every date in the PDF, since Word fills in an automatic date with today's");
    Ok(!log.Contains("fingerprint") && !log.Contains("could not be read") && !log.Contains("open in another program") && mail.Titles.Count == 0 && engine.Inspected.Count == 0,
       "none of them was opened, though each was held so that it could not be: nothing was read, fingerprinted or drawn");
    Ok(LoneLog(res, dir) && Besides(dir) == 7 && Directory.GetDirectories(dir).Length == 0 && !Directory.Exists(workRoot) && before.All(b => Builder.Sha256(b.Key) == b.Value) && !log.Contains("~$"),
       "a run of only Word documents writes the 'nothing converted' log beside the sources and makes nothing else: no folder, no working folder, no change to any file; Word's own lock file is passed over");

    // Among emails, the emails are converted and the Word document is named.
    string mixed = Path.Combine(root, "word mixed");
    Directory.CreateDirectory(mixed);
    MakeEmail(Path.Combine(mixed, "1 The gate.eml"), "The gate");
    MakeLetter(Path.Combine(mixed, "2 Letter.docx"));
    res = Converter.Run(new[] { mixed }, engine, new ConvertOptions(TimeZone: "UTC"), when, new FakeMail());
    Ok(res.ExitCode == 1 && res.OutputFolder != null && Directory.GetFiles(res.OutputFolder).Select(Path.GetFileName).OrderBy(f => f).SequenceEqual(new[] { "1 The gate (from eml).pdf", "Conversion log.txt" })
       && Entry(res.Log, "2 Letter.docx").EndsWith("NOT CONVERTED: " + advice) && res.Log.Contains("Converted: 1.  Not converted: 1."),
       "among emails, the emails are converted and the Word document is named in the log with the same advice; the program ends with code 1");

    // The command line.
    string drag = Path.Combine(root, "word drag");
    Directory.CreateDirectory(drag);
    MakeLetter(Path.Combine(drag, "Letter.docx"));
    MakeLetter(Path.Combine(drag, "Old letter.doc"));
    var sw = new StringWriter();
    string opened = "";
    int code = Cli.Run(new[] { Path.Combine(drag, "Letter.docx") }, engine, sw, f => opened = f, null, new FakeMail());
    Ok(code == 1 && opened == "" && sw.ToString().Contains("  NOT CONVERTED: " + advice) && Directory.GetDirectories(drag).Length == 0 && Directory.GetFiles(drag, "Conversion log*(nothing converted).txt").Length == 1,
       "dragging a Word document onto the program converts nothing: it gives the advice, writes the log beside the document, opens no folder, and ends with code 1");
    foreach (var f in Directory.GetFiles(drag, "Conversion log*")) File.Delete(f);
    File.WriteAllText(Path.Combine(drag, "1 Lease.pdf"), "pages: 595x842");
    sw = new StringWriter();
    code = Cli.Run(new[] { drag }, engine, sw, null, null, new FakeMail());
    var listed = JobReader.Read(Path.Combine(drag, "Bundle list.xlsx"));
    string said = sw.ToString();
    Ok(code == 0 && listed.Annexures.Select(a => a.File).SequenceEqual(new[] { "1 Lease.pdf" }) && Directory.GetDirectories(drag).Length == 0
       && said.Contains("Not on the list, because they have to be turned into PDFs first:") && said.Contains("  Letter.docx") && said.Contains("  Old letter.doc")
       && said.Contains("This version does not convert Word documents. Open each in Word and save it as a PDF.") && said.Contains("so check every date in the PDF against the original.")
       && said.Contains("Then move the PDF into this folder and add it to the list.") && !said.Contains("onto the program to convert them"),
       "dragging a folder makes the list and names its Word documents as not on it, with the same advice; it does not say to drag them onto the program");
    MakeEmail(Path.Combine(drag, "A reply.eml"), "A reply");
    sw = new StringWriter();
    code = Cli.Run(new[] { "new-list", drag }, engine, sw, null, null, new FakeMail());
    said = sw.ToString();
    Ok(code == 0 && said.Contains("  A reply.eml") && said.Contains("Emails (.eml, .msg): drag them onto the program to convert them.") && said.Contains("Word documents (.docx, .docm, .doc, .rtf): This version does not convert Word documents."),
       "where the folder holds emails as well, each kind is given its own advice: emails are dragged onto the program, Word documents are saved as PDFs by hand");
    sw = new StringWriter();
    code = Cli.Run(new[] { "convert", drag, "--word-markup-as-final" }, engine, sw, null, null, new FakeMail());
    Ok(code == 2 && sw.ToString().Contains("Annexsure convert") && Directory.GetDirectories(drag).Length == 0 && !Cli.Usage.Contains("Word") && !Cli.Usage.Contains("docx"),
       "the option for a Word document's tracked changes is gone: 'convert' given it shows the instructions and converts nothing, and the instructions make no mention of Word");
    sw = new StringWriter();
    code = Cli.Run(new[] { "convert", drag }, engine, sw, null, null, new FakeMail());
    Ok(code == 1 && sw.ToString().Contains("Converted: 1.  Not converted: 2.") && Directory.GetDirectories(drag).Length == 1, "'convert' takes a folder: its emails are converted and its Word documents named");
    Ok(Cli.Run(new[] { "convert", drag, "--no-such-option" }, engine, new StringWriter()) == 2 && Cli.Run(new[] { "convert" }, engine, new StringWriter()) == 2, "'convert' with nothing to convert, or an option it does not know, shows the instructions");
}

Console.WriteLine("--- a tripwire: telltale words in the program's source (starting a program, Word, the registry, the network) ---");
{
    // The program's own source is read, line by line, for words that would give such code away. The one thing allowed is asking Windows to show the output folder, which the
    // released program has always done. This is a tripwire, and no more: it shows that certain words are absent from certain files. Code written to get past it does get past
    // it, as the last test of this section shows. What the program in fact reaches for is read from the built code, in the next section and in the program's self-test.
    var forbidden = new (string What, System.Text.RegularExpressions.Regex Looks)[]
    {
        ("starts a program", new(@"\bProcess(StartInfo)?\b|\bShellExecute|CreateProcess|Windows\.System\b|\bLauncher\b")),
        ("reaches the network", new(@"\bSystem\.Net\b|\b(Http|Web|Tcp|Udp|Smtp|Ftp)(Client|Listener)\b|\bWeb(Request|Socket)|\bSockets?\b|\bDns\b|Windows\.(Web|Networking)\b")),
        ("reaches a program through COM", new(@"GetTypeFromProgID|GetTypeFromCLSID|Activator\s*\.\s*CreateInstance|\bMarshal\s*\.|InteropServices|DllImport|LibraryImport|COMReference|\bdynamic\b|BindToMoniker|GetActiveObject")),
        ("names Word's own machinery", new(@"Word\.Application|WINWORD|Microsoft\.Office|Office\.Interop", System.Text.RegularExpressions.RegexOptions.IgnoreCase)),
        ("reads the registry", new(@"Microsoft\.Win32|\bRegistry(Key|Hive|View)?\b|HKEY_|\bHKCU\b|\bHKLM\b")),
    };
    const string showFolder = "using var started = Process.Start(new ProcessStartInfo(explorer, argument) { UseShellExecute = false });";
    List<string> Offences(IEnumerable<(string File, string Line)> lines) => lines
        .Where(l => l.Line.Trim() != showFolder)
        .SelectMany(l => forbidden.Where(f => f.Looks.IsMatch(l.Line)).Select(f => $"{l.File}: {f.What}: {l.Line.Trim()}")).ToList();

    string? top = AppContext.BaseDirectory;
    while (top != null && !Directory.Exists(Path.Combine(top, "src", "Core"))) top = Path.GetDirectoryName(top.TrimEnd('\\', '/'));
    var source = new List<(string File, string Line)>();
    int files = 0, shows = 0;
    // One file is passed over: the one that lists the names the built code is searched for. It holds them in order to look for them, and its own built code is read like the rest.
    const string listsTheNames = "Reach.cs";
    if (top != null)
        foreach (var part in new[] { "Core", "App" })
            foreach (var file in Directory.EnumerateFiles(Path.Combine(top, "src", part), "*", SearchOption.AllDirectories)
                .Where(f => (f.EndsWith(".cs") || f.EndsWith(".csproj")) && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)
                    && Path.GetFileName(f) != listsTheNames))
            {
                files++;
                foreach (var line in File.ReadLines(file))
                {
                    source.Add((Path.GetFileName(file), line));
                    if (line.Trim() == showFolder) shows++;
                }
            }
    var found = Offences(source);
    Ok(top != null && files >= 20 && source.Count > 5000, $"the program's own source was found and read ({files} files, {source.Count:N0} lines)");
    Ok(found.Count == 0, "a tripwire: no line of the program's source holds a word that starts another program, reaches one through COM, names Word's own machinery, reads the registry, or reaches the network"
        + (found.Count == 0 ? "" : " - " + string.Join(" | ", found.Take(6))));
    var explorerLines = source.Where(l => l.Line.Contains("explorer.exe", StringComparison.OrdinalIgnoreCase)).ToList();
    Ok(shows == 1 && explorerLines.Count == 1 && explorerLines[0].File == "FolderWindow.cs" && explorerLines[0].Line.Trim() == "string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), \"explorer.exe\");"
       && source.Count(l => l.Line.Contains("ShownFolder.Argument(")) == 1,
       "the one exception is File Explorer, started in one place only, from the Windows folder by its full path, with the one argument that Core has passed as safe");
    Ok(!Directory.Exists(Path.Combine(top ?? "", "src", "Core")) || new[] { "WordCheck.cs", "WordConverter.cs" }.All(n => !File.Exists(Path.Combine(top!, "src", "Core", n)) && !File.Exists(Path.Combine(top!, "src", "App", n))),
       "the files that checked a Word document and drove Word are gone");
    // The check itself is checked: each of these, were it written into the program, would be found.
    string[] wouldBeCaught =
    {
        "Type type = Type.GetTypeFromProgID(\"Word.Application\");", "foreach (var p in Process.GetProcessesByName(\"WINWORD\")) p.Kill();", "Process.Start(\"winword.exe\", path);",
        "Process.Start(new ProcessStartInfo(\"soffice.exe\", path));", "System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });",
        "using var office = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key);", "dynamic doc = app.Documents.Open(path);", "[DllImport(\"kernel32.dll\")]", "<COMReference Include=\"Microsoft.Office.Interop.Word\" />",
        "var word = Activator.CreateInstance(type);", "using System.Runtime.InteropServices;",
        "await Windows.System.Launcher.LaunchUriAsync(new Uri(address));", "using var client = new HttpClient();", "using System.Net.Http;", "var listener = new TcpListener(address, 80);",
        "var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);", "var answer = await Dns.GetHostAddressesAsync(name);", "var client = new Windows.Web.Http.HttpClient();",
    };
    var missed = wouldBeCaught.Where(l => Offences(new[] { ("invented.cs", l) }).Count == 0).ToList();
    Ok(missed.Count == 0 && wouldBeCaught.Length == 18, "the tripwire would catch each of eighteen invented lines written in the plain way: ones that start a program, drive Word, read the registry, or reach the network"
        + (missed.Count == 0 ? "" : " - missed: " + string.Join(" | ", missed)));
    // And what it does not catch. A review wrote lines of these kinds, and each gets past the scan, as it must: the scan knows words, not what code does.
    // Each is caught another way, named beside it, and those ways are tested in the next section and in the program's self-test.
    (string Line, string CaughtBy)[] getsPast =
    {
        ("var type = Type.GetType(\"System.Diagnostics.Pro\" + \"cess, System.Diagnostics.Pro\" + \"cess\");", "the built code names a way of finding code by its name"),
        ("System.Diagnostics.Proc\\u0065ss.Start(path);", "the built code names the type by its true name"),
        ("explorer = path;", "the one file that starts File Explorer is held to its reviewed text, to the letter"),
        ("argument = \"/select,\" + path;", "the one file that starts File Explorer is held to its reviewed text, to the letter"),
        ("<PackageReference Include=\"Invented.Starts.Programs\" Version=\"1.0.0\" />", "the list of packages is held to the three that are known"),
        ("var code = System.Reflection.Assembly.Load(bytes);", "the built code names a way of loading code"),
    };
    var caughtAfterAll = getsPast.Where(l => Offences(new[] { ("invented.cs", l.Line) }).Count > 0).Select(l => l.Line).ToList();
    Ok(caughtAfterAll.Count == 0, "the scan is a tripwire, not a proof: each of six invented lines of the kinds a review found gets past it (a name put together from pieces, a letter written as its number, "
        + "a later line that changes what is handed to File Explorer, a package that starts programs itself, code loaded from bytes); so does any file that is not source, or lies outside the two folders read"
        + (caughtAfterAll.Count == 0 ? "" : " - caught after all, so this account is out of date: " + string.Join(" | ", caughtAfterAll)));

    // The one file that starts File Explorer is held to the text that was reviewed, to the letter. A line added after the two that are allowed changes this fingerprint.
    string folderWindow = top == null ? "" : File.ReadAllText(Path.Combine(top, "src", "App", "FolderWindow.cs")).Replace("\r\n", "\n");
    string itsPrint = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(folderWindow))).ToLowerInvariant();
    Ok(itsPrint == "5554528fa50203e3d8f4c584b933c7e45c24e577abd5a683bd15077bfbfab269",
       "the one file that starts File Explorer is, to the letter, the text that was reviewed; a change to it fails here until this test is changed with it" + $" - its fingerprint is {itsPrint}");

    // The packages the program is built from, and the other ways a project file can bring code in or run a program while it is built.
    List<string> Packages(string project) => top == null ? new() { "(the source was not found)" }
        : System.Xml.Linq.XDocument.Load(Path.Combine(top, "src", project)).Descendants("PackageReference").Select(e => $"{e.Attribute("Include")?.Value} {e.Attribute("Version")?.Value}").ToList();
    List<string> OtherWaysIn(string project) => top == null ? new() { "(the source was not found)" }
        : System.Xml.Linq.XDocument.Load(Path.Combine(top, "src", project)).Descendants().Select(e => e.Name.LocalName)
            .Where(n => n is "Reference" or "COMReference" or "COMFileReference" or "NativeReference" or "FrameworkReference" or "Import" or "UsingTask" or "Exec" or "Analyzer" or "PackageDownload" or "Sdk").Distinct().ToList();
    Ok(Packages(Path.Combine("App", "App.csproj")).SequenceEqual(new[] { "PDFsharp 6.2.4", "PDFsharp-MigraDoc 6.2.4", "System.Security.Cryptography.Pkcs 10.0.15" }) && Packages(Path.Combine("Core", "Core.csproj")).Count == 0,
       "the program is built from three packages and no more, each at its known version (PDFsharp 6.2.4, PDFsharp-MigraDoc 6.2.4, System.Security.Cryptography.Pkcs 10.0.15); Core is built from none"
       + " - found: " + string.Join(", ", Packages(Path.Combine("App", "App.csproj")).Concat(Packages(Path.Combine("Core", "Core.csproj")))));
    var waysIn = OtherWaysIn(Path.Combine("App", "App.csproj")).Concat(OtherWaysIn(Path.Combine("Core", "Core.csproj"))).ToList();
    var besideThem = top == null ? new List<string> { "(the source was not found)" }
        : new[] { top, Path.Combine(top, "src"), Path.Combine(top, "src", "Core"), Path.Combine(top, "src", "App") }
            .SelectMany(d => new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "nuget.config", "NuGet.Config", "global.json" }.Select(n => Path.Combine(d, n))).Where(File.Exists).Select(Path.GetFileName).ToList()!;
    Ok(waysIn.Count == 0 && besideThem.Count == 0,
       "neither project file brings code in any other way (a library by its path, a COM library, a build step that runs a program), and no file beside them changes how they are built"
       + (waysIn.Count + besideThem.Count == 0 ? "" : " - found: " + string.Join(", ", waysIn.Concat(besideThem!))));
}

Console.WriteLine("--- what the built code reaches for: no network, no registry, no other program ---");
{
    var nothingAllowed = Array.Empty<(string In, string Type, string Member, int Times)>();
    // Core, as it was built for these tests. The Windows program's own code is read in the same way by its self-test, inside the program as it is released.
    var core = Reach.Of(typeof(Converter).Assembly);
    int coreTypes = core.Select(u => u.In).Distinct().Count();
    Ok(core.Count > 5000 && coreTypes >= 30 && core.Any(u => u.In == "AnnexureTools.Converter" && u.Type == "System.IO.File" && u.Member.StartsWith("Move(")) && core.Any(u => u.In == "AnnexureTools.Reach"),
       $"the built Core library was read, method by method: {core.Count:N0} names of types and members, in the code of {coreTypes} of its types");
    var coreOffences = Reach.Offences(core, nothingAllowed);
    Ok(coreOffences.Count == 0, "nothing in the built Core library names the network, the registry, a type that starts a program, code outside .NET, or a way of finding or loading code by its name"
        + (coreOffences.Count == 0 ? "" : " - " + string.Join(" | ", coreOffences.Take(6))));
    // Nor does it so much as refer to a library in which such things live. The list is of parts of .NET itself, and a new one is added here on purpose or not at all.
    string[] coreRefersTo =
    {
        "System.Collections", "System.IO.Compression", "System.Linq", "System.Memory", "System.Reflection.Primitives", "System.Runtime", "System.Security.Cryptography", "System.Text.Encoding.CodePages",
        "System.Text.Encoding.Extensions", "System.Text.RegularExpressions", "System.Threading", "System.Threading.Thread", "System.Xml.XDocument",
    };
    var coreOthers = Reach.NotOnTheList(typeof(Converter).Assembly, coreRefersTo);
    var coreNow = typeof(Converter).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? "").OrderBy(n => n, StringComparer.Ordinal).ToList();
    Ok(coreOthers.Count == 0 && coreNow.SequenceEqual(coreRefersTo.OrderBy(n => n, StringComparer.Ordinal)),
       $"the built Core library refers to the {coreRefersTo.Length} parts of .NET on a list kept here, and to nothing else; none is a library of the network, the registry, or of starting programs"
        + (coreOthers.Count == 0 ? "" : " - not on the list: " + string.Join(", ", coreOthers)) + (coreNow.Count == coreRefersTo.Length ? "" : " - it now refers to: " + string.Join(", ", coreNow)));

    // The check itself is checked, on code built with these tests and never run: each class names one forbidden thing in a way the scan of the source does not see.
    var written = new (Type Class, string Kind, string Named)[]
    {
        (typeof(AnnexureTools.Tests.WouldSlipPast.NameInPieces), "finding or loading code by its name", "System.Type.GetType(String)"),
        (typeof(AnnexureTools.Tests.WouldSlipPast.NameWithAnEscape), "starting a program", "System.Diagnostics.Process.Start(String)"),
        (typeof(AnnexureTools.Tests.WouldSlipPast.LoadedFromBytes), "finding or loading code by its name", "System.Reflection.Assembly.Load(Byte[])"),
        (typeof(AnnexureTools.Tests.WouldSlipPast.OverTheNetwork), "the network", "System.Net.Invented.StandIn"),
        (typeof(AnnexureTools.Tests.WouldSlipPast.ThroughWindows), "starting a program", "Windows.System.Launcher.LaunchUriAsync(String)"),
        (typeof(AnnexureTools.Tests.WouldSlipPast.FromTheRegistry), "the registry", "Microsoft.Win32.RegistryKey"),
        (typeof(AnnexureTools.Tests.WouldSlipPast.OutsideDotNet), "code outside .NET", "GetTickCount"),
        (typeof(AnnexureTools.Tests.WouldSlipPast.LateBound), "finding or loading code by its name", "Microsoft.CSharp.RuntimeBinder"),
        (typeof(AnnexureTools.Tests.WouldSlipPast.ByRegisteredName), "finding or loading code by its name", "System.Type.GetTypeFromProgID(String)"),
    };
    var notFound = written.Where(w => !Reach.Offences(Reach.Of(w.Class), nothingAllowed).Any(o => o.Contains($"({w.Kind})") && o.Contains(w.Named))).Select(w => w.Class.Name).ToList();
    Ok(notFound.Count == 0, "read from built code, each of nine invented classes is found out, and for what it names: a name put together from pieces, a letter written as its number, code loaded from bytes, "
        + "the network, the part of Windows that starts programs, the registry, a function outside .NET, a member looked up by name as the program runs, and a program found by its registered name"
        + (notFound.Count == 0 ? "" : " - not found out: " + string.Join(", ", notFound)));
    var ordinary = Reach.Of(typeof(AnnexureTools.Tests.WouldSlipPast.Ordinary));
    Ok(ordinary.Count >= 8 && Reach.Offences(ordinary, nothingAllowed).Count == 0 && ordinary.Any(u => u.Type == "System.IO.Directory" && u.Member == "GetFiles(String)"),
       "ordinary code, which lists a folder and joins some names, is read and passed");
    // What is allowed is allowed in one place, by its exact name, the exact number of times.
    const string escape = "AnnexureTools.Tests.WouldSlipPast.NameWithAnEscape";
    var withEscape = Reach.Of(typeof(AnnexureTools.Tests.WouldSlipPast.NameWithAnEscape));
    var asListed = Reach.Offences(withEscape, new[] { (escape, "System.Diagnostics.Process", "Start(String)", 1) });
    var otherCount = Reach.Offences(withEscape, new[] { (escape, "System.Diagnostics.Process", "Start(String)", 2) });
    var otherArguments = Reach.Offences(withEscape, new[] { (escape, "System.Diagnostics.Process", "Start(ProcessStartInfo)", 1) });
    var otherType = Reach.Offences(withEscape, new[] { ("AnnexureTools.Tests.WouldSlipPast.Ordinary", "System.Diagnostics.Process", "Start(String)", 1) });
    Ok(asListed.Count == 0
       && otherCount.Count == 1 && otherCount[0].Contains("Start(String) (starting a program) 1 time(s), where 2 is allowed")
       && otherArguments.Count == 2 && otherArguments.Any(o => o.Contains("names System.Diagnostics.Process.Start(String) (starting a program), 1 time(s)")) && otherArguments.Any(o => o.Contains("Start(ProcessStartInfo), and does not"))
       && otherType.Count == 3 && otherType.Any(o => o.StartsWith(escape + " names System.Diagnostics.Process.Start(String)")) && otherType.Any(o => o.StartsWith(escape + " names System.Diagnostics.Process (starting a program)"))
       && otherType.Any(o => o.Contains("Ordinary is listed as naming") && o.Contains("out of date")),
       "a thing is allowed only as it is listed: in the one type, by its exact name, the exact number of times. Listed for another type, with other arguments, or for another count, it is an offence, "
       + "and so is a listing that the code no longer bears out");
}

Console.WriteLine("--- the convert command's own work: folders, logs, and what a stopped run leaves ---");
{
    var engine = new FakeEngine();
    string dir = Path.Combine(root, "convert");
    Directory.CreateDirectory(dir);
    Directory.CreateDirectory(Path.Combine(dir, "older"));
    MakeEmail(Path.Combine(dir, "2 Letter to the agent.eml"), "Letter to the agent");
    MakeEmail(Path.Combine(dir, "1 Statement draft.eml"), "Statement draft");
    MakeEmail(Path.Combine(dir, "older", "3 Notice.eml"), "Notice");
    File.WriteAllText(Path.Combine(dir, "~$Letter to the agent.docx"), "lock");
    File.WriteAllText(Path.Combine(dir, "4 Receipt.pdf"), "pages: 595x842");
    var before = Hashes(dir);
    var mail = new FakeMail();
    var when = new DateTime(2026, 12, 4, 9, 30, 0);
    var options = new ConvertOptions(TimeZone: "UTC");
    var res = Converter.Run(new[] { dir }, engine, options, when, mail);
    string outDir = Path.Combine(dir, "Converted to PDF 2026-12-04 0930");
    string log = string.Join("\n", res.Log);
    Ok(res.ExitCode == 0 && res.OutputFolder == outDir && File.Exists(Path.Combine(outDir, "2 Letter to the agent (from eml).pdf")) && File.Exists(Path.Combine(outDir, "1 Statement draft (from eml).pdf")),
       "the emails in a folder are converted into a new 'Converted to PDF' folder, each PDF named for where it came from");
    Ok(mail.Titles.SequenceEqual(new[] { "Statement draft", "Letter to the agent" }), "other files, Word's lock files and folders inside are left alone");
    Ok(File.ReadAllLines(Path.Combine(outDir, "Conversion log.txt")).SequenceEqual(res.Log) && log.Contains("source fingerprint (SHA-256): " + before[Path.Combine(dir, "2 Letter to the agent.eml")])
       && log.Contains("-> 2 Letter to the agent (from eml).pdf (1 page(s))  " + Builder.Sha256(Path.Combine(outDir, "2 Letter to the agent (from eml).pdf"))),
       "a conversion log records each source's fingerprint, and the PDF's page count and fingerprint");
    Ok(before.SequenceEqual(Hashes(dir)) && log.Contains("Converted: 2.  Not converted: 0."), "no source file was changed");
    var firstConversion = Directory.GetFiles(outDir).ToDictionary(f => f, Builder.Sha256);
    var again = Converter.Run(new[] { dir }, engine, options, when, mail);
    Ok(again.OutputFolder == outDir + " (2)" && firstConversion.Count == 3 && Directory.GetFiles(outDir).Length == 3 && firstConversion.All(f => File.Exists(f.Key) && Builder.Sha256(f.Key) == f.Value)
       && Directory.GetFiles(again.OutputFolder!).Length == 3,
       "a second run makes a new folder, and every file of the first run is byte for byte as it was");
    MakeEmail(Path.Combine(outDir, "9 Left in an earlier output folder.eml"), "Left in an earlier output folder");
    mail.Titles.Clear();
    Ok(Converter.Run(new[] { dir }, engine, options with { Recursive = true }, when, mail).ExitCode == 0 && mail.Titles.SequenceEqual(new[] { "Statement draft", "Letter to the agent", "Notice" }),
       "folders inside are included when asked, but never an earlier 'Converted to PDF' folder, even one that holds an email");

    // A run that was stopped before it could tidy up: the next run removes what it left, but never touches a run still going.
    string workRoot = Path.Combine(root, "working folders");
    string one = Path.Combine(dir, "1 Statement draft.eml");
    res = Converter.Run(new[] { one }, engine, options with { WorkRoot = workRoot }, when, new FakeMail());
    Ok(res.ExitCode == 0 && !Directory.Exists(workRoot), "the working folder an email's PDF is made in is kept apart from the documents and is gone, folder and all, once the email is done");
    string leftBehind = Path.Combine(workRoot, "stopped run"), stillGoing = Path.Combine(workRoot, "live run");
    Directory.CreateDirectory(leftBehind); Directory.CreateDirectory(stillGoing);
    File.WriteAllText(Path.Combine(leftBehind, "in use"), ""); File.WriteAllText(Path.Combine(leftBehind, "Client email (from eml).pdf"), "left behind");
    File.WriteAllText(Path.Combine(stillGoing, "Other email (from eml).pdf"), "in use");
    using (new FileStream(Path.Combine(stillGoing, "in use"), FileMode.CreateNew, FileAccess.Write, FileShare.None))
    {
        Converter.Run(new[] { one }, engine, options with { WorkRoot = workRoot }, when, new FakeMail());
        Ok(!Directory.Exists(leftBehind) && File.Exists(Path.Combine(stillGoing, "Other email (from eml).pdf")), "a working folder left by a run that was stopped part-way is removed by the next run; one belonging to a run still going is left alone");
    }
    WorkFolder.Sweep(workRoot);
    Ok(!Directory.Exists(workRoot), "once nothing is in use, the place for working folders is gone altogether");

    string failing = Path.Combine(root, "convert failing");
    Directory.CreateDirectory(failing);
    MakeEmail(Path.Combine(failing, "Draft.eml"), "Draft");
    res = Converter.Run(new[] { failing }, engine, options, when.AddMinutes(1), new FakeMail { FailPartWay = true });
    Ok(res.ExitCode == 1 && LoneLog(res, failing) && Besides(failing) == 1 && !Directory.Exists(Path.Combine(failing, "Converted to PDF 2026-12-04 0931")) && string.Join("\n", res.Log).Contains("NOT CONVERTED: the email's page could not be drawn (test)"),
       "a conversion that fails part-way leaves no half-made PDF and no folder behind: only the log, as one file beside the source");

    // The command line: a dragged email is converted and its folder handed to be opened.
    var sw = new StringWriter();
    string opened = "";
    int code = Cli.Run(new[] { Path.Combine(failing, "Draft.eml") }, engine, sw, f => opened = f, null, new FakeMail());
    Ok(code == 0 && Directory.Exists(opened) && Directory.GetFiles(opened, "Draft (from eml).pdf").Length == 1 && sw.ToString().Contains("Check each PDF against its original"),
       "dragging an email converts it and hands the new folder to be opened");

    // A converted PDF that goes into a bundle is pointed out in the build log. One made from a Word document by an earlier converter is named the same way.
    string used = MakeJob("converted", annexures: new[] { new object?[] { "A", "Letter", "Letter (from docx).pdf", "", "" }, new object?[] { "B", "Email", "Email to the agent (from eml) (2).pdf", "", "" }, new object?[] { "C", "Quote", "b.pdf", "", "" } });
    foreach (var f in new[] { "Letter (from docx).pdf", "Email to the agent (from eml) (2).pdf" }) File.WriteAllText(Path.Combine(Path.GetDirectoryName(used)!, f), "pages: 595x842");
    var built = Builder.Run(used, engine);
    string builtLog = string.Join("\n", built.Log);
    Ok(built.ExitCode == 0 && builtLog.Contains("Letter (from docx).pdf was converted from a Word document") && builtLog.Contains("Email to the agent (from eml) (2).pdf was converted from an email")
       && !builtLog.Contains("b.pdf was converted") && File.ReadAllText(Path.Combine(built.OutputFolder!, "Build log.txt")).Contains("Check it against the original"),
       "the build log points out each PDF whose name says it was converted, so that it is checked against its original");
}

// ------------------------------------------------------------------ reading emails (.eml)
Console.WriteLine("--- reading emails (.eml) ---");
{
    // Every message here is invented. A message is written as text, one character to a byte, with the line endings mail uses.
    byte[] Eml(string text) => System.Text.Encoding.Latin1.GetBytes(text.Replace("\r\n", "\n").Replace("\n", "\r\n"));
    string B64(string text, string charset = "utf-8") => Convert.ToBase64String(Charsets.Find(charset)!.GetBytes(text));
    string Raw(string text, string charset) => System.Text.Encoding.Latin1.GetString(Charsets.Find(charset)!.GetBytes(text));
    Mail Read(string text) => EmlReader.Parse(Eml(text));
    string Refused(byte[] data) { try { EmlReader.Parse(data); return ""; } catch (ToolException e) { return e.Message; } }

    var plain = Read("""
        Received: from mail.example.org by mx.example.net; Fri, 4 Dec 2026 09:15:02 +1100
        From: Alex Sample <alex.sample@example.org>
        To: Example Property Agents <office@example.net>,
         Maria Example <maria@example.net>
        Cc: records@example.org
        Subject: Repair to the front door
         at 1 Example Street
        Date: Fri, 4 Dec 2026 09:15:00 +1100
        Message-ID: <invented-1@example.org>

        Dear agent,

        The front door still does not lock.

        Alex
        """.Replace("        ", ""));
    Ok(plain.From == "Alex Sample <alex.sample@example.org>" && plain.To == "Example Property Agents <office@example.net>, Maria Example <maria@example.net>" && plain.Cc == "records@example.org" && plain.Bcc == ""
       && plain.Subject == "Repair to the front door at 1 Example Street",
       "the sender, the people it went to and the subject are read, including a header carried over two lines");
    Ok(plain.Sent == new DateTimeOffset(2026, 12, 4, 9, 15, 0, TimeSpan.FromHours(11)) && plain.Sent!.Value.Offset == TimeSpan.FromHours(11) && plain.SentHasZone
       && plain.SentRaw == "Fri, 4 Dec 2026 09:15:00 +1100" && plain.Notes.Count == 0,
       "the sent time keeps the time-zone offset the email records (+11:00), and the date as written is kept beside it");
    Ok(plain.TextBody == "Dear agent,\n\nThe front door still does not lock.\n\nAlex" && plain.HtmlBody == "" && plain.Attachments.Count == 0, "a plain-text body is read as it stands");

    // Headers written in other alphabets.
    string japanese = "\u8CC3\u8CB8\u5951\u7D04\u306B\u3064\u3044\u3066";
    byte[] jp = System.Text.Encoding.UTF8.GetBytes(japanese);
    var coded = Read($"""
        From: =?iso-8859-1?Q?Ren=E9e_D=FCrer?= <renee@example.org>
        To: "=?UTF-8?B?{B64("Zo\u00EB Example")}?=" <zoe@example.net>, plain@example.net
        Subject: =?UTF-8?B?{Convert.ToBase64String(jp[..10])}?=
         =?UTF-8?B?{Convert.ToBase64String(jp[10..])}?= re: =?windows-1252?Q?the_=80500_bond?= =?US-ASCII*EN?Q?_and_keys?=
        Date: 4 Dec 26 09:15 GMT

        x
        """.Replace("        ", ""));
    Ok(coded.From == "Ren\u00E9e D\u00FCrer <renee@example.org>" && coded.To == "\"Zo\u00EB Example\" <zoe@example.net>, plain@example.net",
       "names written in an encoded form (=?charset?Q?...?= and =?charset?B?...?=) are decoded");
    Ok(coded.Subject == japanese + " re: the \u20AC500 bond and keys",
       "an encoded subject is decoded even when a letter is split between two encoded words, and the space between such words is dropped");
    Ok(EmlReader.Words("=?utf-8?Q?broken") == "=?utf-8?Q?broken" && EmlReader.Words("=?x-no-such-set?Q?Caf=C3=A9?=") == "Caf\u00E9" && EmlReader.Words("a =?utf-8?B?!!!?= b") == "a  b",
       "an encoded word that is cut short, names a character set nobody knows, or holds rubbish does not stop the reading");

    // Bodies in different encodings and character sets.
    string Body(string headers, string body) => Read($"From: a@example.org\nDate: Fri, 4 Dec 2026 09:15:00 +1100\n{headers}\n\n{body}").TextBody;
    Ok(Body("Content-Type: text/plain; charset=iso-8859-1\nContent-Transfer-Encoding: quoted-printable", "Caf=E9 on the cor=\nner costs =A35 =  \nand 1=1, 50=% off\n\nNext paragraph=") == "Caf\u00E9 on the corner costs \u00A35 and 1=1, 50=% off\n\nNext paragraph",
       "a quoted-printable body is decoded, lines joined by '=' are put back together, and a stray '=' is left as written");
    Ok(Body("Content-Type: text/plain; charset=\"UTF-8\"\nContent-Transfer-Encoding: BASE64", B64("Na\u00EFve \u2018quotes\u2019 \u2013 and \u4F60\u597D")[..20] + "\n" + B64("Na\u00EFve \u2018quotes\u2019 \u2013 and \u4F60\u597D")[20..]) == "Na\u00EFve \u2018quotes\u2019 \u2013 and \u4F60\u597D",
       "a base64 body in UTF-8 is decoded across its line breaks");
    Ok(Body("Content-Type: text/plain; charset=windows-1252\nContent-Transfer-Encoding: 8bit", Raw("It\u2019s \u20AC20 \u2013 paid", "windows-1252")) == "It\u2019s \u20AC20 \u2013 paid"
       && Body("Content-Type: text/plain; charset=iso-8859-1", Raw("It\u2019s paid", "windows-1252")) == "It\u2019s paid",
       "Windows punctuation is read correctly, including in mail that calls itself Latin-1");
    Ok(Body("Content-Type: text/plain; charset=Shift_JIS\nContent-Transfer-Encoding: base64", B64(japanese, "shift_jis")) == japanese
       && Body("Content-Type: text/plain; charset=gb2312\nContent-Transfer-Encoding: base64", B64("\u4F60\u597D", "gb2312")) == "\u4F60\u597D"
       && Body("Content-Type: text/plain; charset=koi8-r\nContent-Transfer-Encoding: base64", B64("\u041F\u0440\u0438\u0432\u0435\u0442", "koi8-r")) == "\u041F\u0440\u0438\u0432\u0435\u0442",
       "bodies in Japanese, Chinese and Russian character sets are read");
    Ok(Body("Content-Type: text/plain", Raw("na\u00EFve", "utf-8")) == "na\u00EFve" && Body("Content-Type: text/plain; charset=us-ascii", Raw("na\u00EFve", "windows-1252")) == "na\u00EFve",
       "a body that does not say what character set it is in is read as UTF-8 if it is, and as Western European if not");
    var unknownSet = Read("From: a@example.org\nDate: Fri, 4 Dec 2026 09:15:00 +1100\nContent-Type: text/plain; charset=x-invented-set\n\nplain words");
    Ok(unknownSet.TextBody == "plain words" && unknownSet.Notes.Single().Contains("'x-invented-set'") && unknownSet.Notes.Single().StartsWith("CHECK THIS FILE"), "a character set nobody knows is read as best it can be, and the email is marked to be checked");

    // Bodies made of parts.
    var htmlAndText = Read("From: a@example.org\nDate: Fri, 4 Dec 2026 09:15:00 +1100\nContent-Type: multipart/mixed; boundary=m\n\n--m\nContent-Type: multipart/alternative; boundary=a\n\n--a\nContent-Type: text/plain\n\nPlain version.\n--a\nContent-Type: text/html\n\n<p>HTML version.</p>\n--a--\n--m\nContent-Type: application/pdf\nContent-Disposition: attachment; filename=Quote.pdf\n\n%PDF\n--m--");
    byte[] png = { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4, 5 }, pdf = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 invented");
    var parts = Read($"""
        From: Alex Sample <alex.sample@example.org>
        Date: Fri, 4 Dec 2026 09:15:00 +1100
        Subject: Photos and the quote
        MIME-Version: 1.0
        Content-Type: multipart/mixed; boundary="=_outer"

        This line is for mail programs that cannot read parts, and is not shown.
        --=_outer
        Content-Type: multipart/alternative; boundary=inner

        --inner
        Content-Type: text/plain; charset=utf-8

        The quote is attached.
        --inner
        Content-Type: multipart/related; boundary="rel"

        --rel
        Content-Type: text/html; charset=utf-8
        Content-Transfer-Encoding: quoted-printable

        <html><body><p>The <b>quote</b> is attached.</p><img src=3D"cid:logo@example.org"><img src=3D"https://example.org/track.gif"></body></html>
        --rel
        Content-Type: image/png
        Content-Transfer-Encoding: base64
        Content-ID: <logo@example.org>

        {Convert.ToBase64String(png)}
        --rel--
        --inner--
        --=_outer
        Content-Type: application/pdf; name="ignored.pdf"
        Content-Disposition: attachment; filename*=UTF-8''Devis%20r%C3%A9vis%C3%A9.pdf
        Content-Transfer-Encoding: base64

        {Convert.ToBase64String(pdf)}
        --=_outer
        Content-Type: text/plain; charset=utf-8
        Content-Disposition: attachment;
         filename*0="A very long name for the notes that the sender's mail program ";
         filename*1="split in two.txt"

        Notes kept as a file.
        --=_outer
        Content-Type: message/rfc822

        From: someone@example.net
        Subject: An earlier message

        Earlier words.
        --=_outer
        Content-Type: text/calendar; charset=utf-8

        BEGIN:VCALENDAR
        --=_outer
        Content-Type: text/plain; charset=utf-8

        Sent from the list. Footer added by the server.
        --=_outer--
        Anything after the last part is not shown either.
        """.Replace("        ", ""));
    Ok(parts.TextBody.StartsWith("The quote is attached.\n\n") && parts.TextBody.EndsWith("\n\nSent from the list. Footer added by the server.") && parts.HtmlBody.StartsWith("<html><body><p>The <b>quote</b> is attached.</p><img src=\"cid:logo@example.org\">")
       && parts.HtmlBody.EndsWith("<pre>Sent from the list. Footer added by the server.</pre>"),
       "the plain and HTML versions of a body are both read from nested parts, and text added after them (a list's footer) is kept in both");
    Ok(parts.TextBody == $"The quote is attached.\n\n{Mail.FurtherPartMarker}\n\nSent from the list. Footer added by the server."
       && parts.HtmlBody.Contains($"</html><hr><p><i>{Mail.FurtherPartMarker}</i></p><pre>Sent from the list.") && parts.Notes.Single().Contains("more than one text part"),
       "where that added text begins is marked in both versions, so it is not read as the sender's own words, and the log is told");
    Ok(!plain.TextBody.Contains(Mail.FurtherPartMarker) && !htmlAndText.TextBody.Contains(Mail.FurtherPartMarker) && !htmlAndText.HtmlBody.Contains(Mail.FurtherPartMarker)
       && htmlAndText.Notes.Count == 1 && !htmlAndText.Notes[0].StartsWith("CHECK") && htmlAndText.Notes[0].Contains("'plain'") && htmlAndText.Notes[0].Contains("'html'") && !htmlAndText.Notes[0].Contains("more than one text part")
       && htmlAndText.TextBody == "Plain version." && htmlAndText.HtmlBody == "<p>HTML version.</p>" && htmlAndText.Attachments.Single().Name == "Quote.pdf",
       "an ordinary email, with two versions of one body and an attachment, has no such mark: the two versions are one text, not two (its one note is of the word in which the two versions differ)");
    Ok(parts.HtmlBody.Contains("https://example.org/track.gif"), "the HTML is handed on exactly as written, remote picture and all: making it safe is the next step's job, and nothing is fetched here");
    Ok(parts.Attachments.Select(a => a.Name).SequenceEqual(new[] { "inline-logo@example.org.png", "Devis r\u00E9vis\u00E9.pdf", "A very long name for the notes that the sender's mail program split in two.txt", "An earlier message.eml", "unnamed attachment" }),
       "every attachment is listed, with a name in another alphabet or split over several pieces put back together; a picture with no name is given one that says what kind it is");
    Ok(parts.Attachments[0].Data.SequenceEqual(png) && parts.Attachments[0].Inline && parts.Attachments[0].ContentId == "logo@example.org" && parts.Attachments[0].ContentType == "image/png"
       && parts.Attachments[1].Data.SequenceEqual(pdf) && !parts.Attachments[1].Inline && System.Text.Encoding.ASCII.GetString(parts.Attachments[2].Data) == "Notes kept as a file.",
       "an attachment's bytes come out exactly, and a picture that belongs in the body is marked as such, with the name the body uses for it");
    Ok(System.Text.Encoding.ASCII.GetString(parts.Attachments[3].Data).Contains("Subject: An earlier message") && parts.Attachments[4].ContentType == "text/calendar" && !parts.TextBody.Contains("Earlier words") && !parts.TextBody.Contains("VCALENDAR"),
       "an email attached inside the email, and a calendar entry, are kept as attachments and not mixed into the body");
    var htmlOnly = Read("From: a@example.org\nDate: Fri, 4 Dec 2026 09:15:00 +1100\nContent-Type: text/html\nContent-Transfer-Encoding: base64\n\n" + B64("<html><head><meta charset=\"windows-1252\"></head><body>\u20AC5</body></html>", "windows-1252"));
    Ok(htmlOnly.TextBody == "" && htmlOnly.HtmlBody.Contains("<body>\u20AC5</body>"), "an email with only an HTML body is read, taking its character set from the HTML itself when the email does not say");

    // Dates.
    (DateTimeOffset? When, bool Zone) D(string raw) => EmlReader.ParseDate(raw);
    Ok(D("Fri, 4 Dec 2026 09:15:00 +1100") == (new DateTimeOffset(2026, 12, 4, 9, 15, 0, TimeSpan.FromHours(11)), true) && D("4 Dec 2026 09:15 -0330").When!.Value.Offset == new TimeSpan(-3, -30, 0)
       && D("Thu,  3 Dec 2026 22:15:00 +0000 (UTC)") == (new DateTimeOffset(2026, 12, 3, 22, 15, 0, TimeSpan.Zero), true) && D("Fri, 04 Dec 26 09:15:00 EST").When!.Value.Offset == TimeSpan.FromHours(-5)
       && D("Friday, 4 December 2026 09:15:00 GMT") == (new DateTimeOffset(2026, 12, 4, 9, 15, 0, TimeSpan.Zero), true),
       "dates are read in the forms mail uses: with or without the day, seconds or a remark, with a numbered or a named zone, and a two-digit year");
    Ok(D("Fri, 4 Dec 2026 09:15:00 -0000") == (new DateTimeOffset(2026, 12, 4, 9, 15, 0, TimeSpan.Zero), false) && D("Fri, 4 Dec 2026 09:15:00") .Zone == false && D("Fri, 4 Dec 2026 09:15:00 AEDT").Zone == false
       && D("yesterday afternoon").When == null && D("Fri, 31 Feb 2026 09:15:00 +1100").When == null && D("Fri, 4 Dec 2026 29:15:00 +1100").When == null && D("").When == null,
       "a date with no zone, or a zone this program cannot be sure of, is kept as written and not given one; a date that is not a date is not guessed at");
    var noZone = Read("From: a@example.org\nDate: Fri, 4 Dec 2026 09:15:00\n\nx");
    var badDate = Read("From: a@example.org\nDate: some time last week\n\nx");
    var noDate = Read("From: a@example.org\nSubject: Undated\n\nx");
    Ok(noZone.Sent != null && !noZone.SentHasZone && noZone.Notes.Single() == "The Date header has no time zone; it is shown as written."
       && badDate.Sent == null && badDate.SentRaw == "some time last week" && badDate.Notes.Single() == "The Date header could not be read; it is shown as written."
       && noDate.Sent == null && noDate.SentRaw == "" && noDate.Notes.Single() == "The email has no Date header.",
       "an email whose date has no zone, cannot be read, or is missing says so in a note for the log");

    // Mail that is not quite as it should be.
    var unclosed = Read("From: a@example.org\nDate: Fri, 4 Dec 2026 09:15:00 +1100\nContent-Type: multipart/mixed; boundary=xyz\n\n--xyz\nContent-Type: text/plain\n\nFirst part.\n--xyz\nContent-Type: application/octet-stream\nContent-Disposition: attachment; filename=data.bin\nContent-Transfer-Encoding: base64\n\nAAEC!!\nAw");
    Ok(unclosed.TextBody == "First part." && unclosed.Attachments.Single().Name == "data.bin" && unclosed.Attachments.Single().Data.SequenceEqual(new byte[] { 0, 1, 2, 3 }) && unclosed.Notes.Count == 0,
       "an email cut off before its closing line still gives up its last part, and base64 with stray characters and no padding is still decoded");
    var lost = Read("From: a@example.org\nDate: Fri, 4 Dec 2026 09:15:00 +1100\nContent-Type: multipart/alternative; boundary=\"never-used\"\n\nThe words are here all the same.");
    var none = Read("From: a@example.org\nDate: Fri, 4 Dec 2026 09:15:00 +1100\nContent-Type: multipart/mixed\n\nNo dividing line was named.");
    Ok(lost.TextBody == "The words are here all the same." && lost.Notes.Single().StartsWith("CHECK THIS FILE: the email says it is made of several parts") && none.TextBody == "No dividing line was named." && none.Notes.Count == 1,
       "an email that says it has parts but has none shows what it holds as plain text, and is marked to be checked");
    var bare = EmlReader.Parse(System.Text.Encoding.Latin1.GetBytes("From: a@example.org\nSubject: Unix line endings\nDate: Fri, 4 Dec 2026 09:15:00 +1100\n\nline one\nline two\n"));
    var headersOnly = Read("From: a@example.org\nSubject: Nothing more\nDate: Fri, 4 Dec 2026 09:15:00 +1100");
    var mailbox = Read("From alex@example.org Fri Dec  4 09:15:00 2026\nFrom: a@example.org\nSubject: Out of a mailbox file\nDate: Fri, 4 Dec 2026 09:15:00 +1100\n\nbody");
    var noGap = Read("From: a@example.org\nSubject: No blank line\nDate: Fri, 4 Dec 2026 09:15:00 +1100\nthis is already the body\nsecond line");
    Ok(bare.Subject == "Unix line endings" && bare.TextBody == "line one\nline two\n" && headersOnly.Subject == "Nothing more" && headersOnly.TextBody == ""
       && mailbox.Subject == "Out of a mailbox file" && mailbox.From == "a@example.org" && mailbox.TextBody == "body" && noGap.Subject == "No blank line" && noGap.TextBody == "this is already the body\nsecond line",
       "Unix line endings, an email with no body, one saved out of a mailbox file, and one with no blank line before its body are all read");
    string nested = "From: a@example.org\nDate: Fri, 4 Dec 2026 09:15:00 +1100\n";
    for (int i = 0; i < 40; i++) nested += $"Content-Type: multipart/mixed; boundary=b{i}\n\n--b{i}\n";
    nested += "Content-Type: text/plain\n\ndeep words\n";
    var deep = Read(nested);
    Ok(deep.TextBody.Contains("deep words") && deep.Notes.Single().Contains("nested too deeply"), "parts nested absurdly deep do not exhaust the program: the innermost are shown as plain text and the email is marked to be checked");
    var twice = Read("From: first@example.org\nFrom: second@example.org\nTo: one@example.org\nTo: two@example.org\nSubject: First\nSubject: Second\nX-Odd\nDate: Fri, 4 Dec 2026 09:15:00 +1100\n\nx");
    Ok(twice.From == "first@example.org" && twice.Subject == "First" && twice.To == "one@example.org, two@example.org" && twice.TextBody.StartsWith("X-Odd"),
       "a repeated header takes the first (or, for people it went to, all of them), and a line that is not a header ends the headers");
    Ok(Refused(Array.Empty<byte>()).Contains("empty") && Refused(Eml("\n\n  \n")).Contains("empty") && Refused(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0, 1, 2, 3, 10, 0, 0 }).Contains("does not look like an email")
       && Refused(Eml("Just some words\nthat someone saved with the wrong name.")).Contains("does not look like an email"),
       "an empty file, and a file that is not an email at all, are refused with a plain message");
    var details = EmlReader.Details("Attachment; filename=\"a;b \\\"c\\\".txt\"; size=12; x*=iso-8859-1'en'caf%E9; odd; empty=");
    Ok(details.Value == "Attachment" && details.Details["filename"] == "a;b \"c\".txt" && details.Details["size"] == "12" && details.Details["x"] == "caf\u00E9" && details.Details["empty"] == "" && !details.Details.ContainsKey("odd"),
       "the details on a header are read: quoted, with a semicolon or a quote mark inside, and in another character set");

    // Saving attachments: a name from an email is whatever the sender wrote, and must never decide where a file goes.
    Ok(AttachmentFiles.SafeName("..\\..\\..\\Windows\\System32\\evil.dll") == "Windows-System32-evil.dll.attachment" && AttachmentFiles.SafeName("../../etc/passwd") == "etc-passwd" && AttachmentFiles.SafeName("C:\\Users\\Public\\x.pdf") == "C--Users-Public-x.pdf"
       && AttachmentFiles.SafeName("\\\\server\\share\\x.pdf") == "server-share-x.pdf" && AttachmentFiles.SafeName("..") == "unnamed attachment" && AttachmentFiles.SafeName("./.\\..") == "unnamed attachment" && AttachmentFiles.SafeName("a/../b.txt") == "a-b.txt",
       "folder separators and '..' in an attachment's name cannot survive: what is left is a plain file name");
    Ok(AttachmentFiles.SafeName("CON") == "_CON" && AttachmentFiles.SafeName("nul.txt") == "_nul.txt" && AttachmentFiles.SafeName("Com1.tar.gz") == "_Com1.tar.gz" && AttachmentFiles.SafeName("LPT9 .pdf") == "_LPT9 .pdf"
       && AttachmentFiles.SafeName("aux") == "_aux" && AttachmentFiles.SafeName("console.txt") == "console.txt" && AttachmentFiles.SafeName("Contract.pdf") == "Contract.pdf",
       "a name Windows keeps for a device (CON, NUL, COM1 ...) is changed, whatever its ending; names that merely begin the same way are left alone");
    Ok(AttachmentFiles.SafeName("Quote\r\n\t\0\u0007.pdf") == "Quote.pdf" && AttachmentFiles.SafeName("invoice\u202Efdp.exe") == "invoicefdp.exe.attachment" && AttachmentFiles.SafeName("a\u200Bb\uFEFF.txt") == "ab.txt"
       && AttachmentFiles.SafeName("what? \"this\" <is> a|b*c:d.txt") == "what- -this- -is- a-b-c-d.txt" && AttachmentFiles.SafeName("  report.pdf. . ") == "report.pdf" && AttachmentFiles.SafeName("...") == "unnamed attachment"
       && AttachmentFiles.SafeName("") == "unnamed attachment" && AttachmentFiles.SafeName(null) == "unnamed attachment" && AttachmentFiles.SafeName("\u8CC3\u8CB8\u5951\u7D04.pdf") == "\u8CC3\u8CB8\u5951\u7D04.pdf",
       "control characters and invisible characters (including the one that makes a name read backwards) are removed, characters Windows forbids are replaced, and names in other alphabets are kept");
    string longName = AttachmentFiles.SafeName(new string('x', 400) + ".pdf"), longNoEnd = AttachmentFiles.SafeName(new string('y', 400)), longEmoji = AttachmentFiles.SafeName(string.Concat(Enumerable.Repeat("\U0001F600", 100)) + ".png");
    Ok(longName.Length == 120 && longName.EndsWith("x.pdf") && longNoEnd.Length == 120 && longEmoji.Length <= 120 && longEmoji.EndsWith(".png") && !char.IsHighSurrogate(longEmoji[^5]),
       "an over-long name is cut to 120 characters, keeping its ending and never splitting a character in two");
    string saveDir = Path.Combine(root, "attachments", "Email - attachments");
    Directory.CreateDirectory(Path.Combine(root, "attachments"));
    byte[] Bytes(string s) => System.Text.Encoding.ASCII.GetBytes(s);
    var savedAs = AttachmentFiles.Save(new[]
    {
        new MailAttachment("Quote.pdf", Bytes("first")), new MailAttachment("quote.PDF", Bytes("second")), new MailAttachment("Quote.pdf", Bytes("third")),
        new MailAttachment("..\\..\\escaped.txt", Bytes("up")), new MailAttachment("/absolute/path.txt", Bytes("root")), new MailAttachment("NUL", Bytes("device")), new MailAttachment("", Bytes("nameless")), new MailAttachment("", Bytes("nameless too")),
    }, saveDir);
    Ok(savedAs.SequenceEqual(new[] { "Quote.pdf", "quote (2).PDF", "Quote (3).pdf", "escaped.txt", "absolute-path.txt", "_NUL", "unnamed attachment", "unnamed attachment (2)" })
       && File.ReadAllText(Path.Combine(saveDir, "Quote.pdf")) == "first" && File.ReadAllText(Path.Combine(saveDir, "quote (2).PDF")) == "second" && File.ReadAllText(Path.Combine(saveDir, "Quote (3).pdf")) == "third",
       "attachments with the same name are each saved, the later ones numbered, and none replaces another");
    Ok(Directory.GetFiles(saveDir).Length == 8 && Directory.GetFileSystemEntries(Path.Combine(root, "attachments")).Length == 1 && !File.Exists(Path.Combine(root, "escaped.txt")) && !File.Exists(Path.Combine(root, "attachments", "escaped.txt"))
       && Directory.GetFiles(root, "*", SearchOption.AllDirectories).Count(f => Path.GetFileName(f) is "escaped.txt" or "absolute-path.txt" or "path.txt") == 2,
       "every file lands inside the attachments folder and nowhere else, whatever its name asked for");
    string noneDir = Path.Combine(root, "attachments", "nothing to save");
    Ok(AttachmentFiles.Save(Array.Empty<MailAttachment>(), noneDir).Count == 0 && !Directory.Exists(noneDir), "an email with no attachments leaves no empty folder");

    // From a file: the file is only read.
    string emlDir = Path.Combine(root, "eml");
    Directory.CreateDirectory(emlDir);
    string emlPath = Path.Combine(emlDir, "Repair to the front door.eml");
    File.WriteAllBytes(emlPath, Eml("From: Alex Sample <alex.sample@example.org>\nSubject: Repair\nDate: Fri, 4 Dec 2026 09:15:00 +1100\n\nThe front door still does not lock."));
    string emlPrint = Builder.Sha256(emlPath);
    var fromFile = EmlReader.Read(emlPath);
    Ok(fromFile.Subject == "Repair" && fromFile.TextBody == "The front door still does not lock." && Builder.Sha256(emlPath) == emlPrint && Directory.GetFiles(emlDir).Length == 1,
       "an email is read from its file, which is left exactly as it was");
}
// ------------------------------------------------------------------ reading Outlook messages (.msg)
Console.WriteLine("--- reading Outlook messages (.msg) ---");
{
    // Every message here is invented, and made by the test's own writer (MsgMaker).
    string Refused(Func<object> read) { try { read(); return ""; } catch (ToolException e) { return e.Message; } }
    byte[] Fill(int length, int seed) { var b = new byte[length]; new Random(seed).NextBytes(b); return b; }
    string japanese = "\u8CC3\u8CB8\u5951\u7D04\u306B\u3064\u3044\u3066";

    // The file a message is kept in: a small file system inside one file.
    var tree = CfbEntry.Storage("Root Entry",
        CfbEntry.Stream("small", Fill(100, 1)), CfbEntry.Stream("exactly one piece", Fill(64, 2)), CfbEntry.Stream("just under the line", Fill(4095, 3)), CfbEntry.Stream("on the line", Fill(4096, 4)),
        CfbEntry.Stream("large", Fill(70_000, 5)), CfbEntry.Stream("empty", Array.Empty<byte>()), CfbEntry.Stream("\u8CC3\u8CB8", Fill(9, 6)),
        CfbEntry.Storage("folder", CfbEntry.Stream("a", Fill(5, 7)), CfbEntry.Stream("B", Fill(5000, 8)), CfbEntry.Storage("inner", CfbEntry.Stream("deep", Fill(700, 9))), CfbEntry.Storage("nothing in it")));
    string Flat(CfbEntry e, string path = "") => e.IsStorage
        ? $"[{path}/{e.Name}]" + string.Concat(e.Children.OrderBy(c => c.Name, StringComparer.Ordinal).Select(c => Flat(c, path + "/" + e.Name)))
        : $"{path}/{e.Name}={Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(e.Data))[..12]}:{e.Data.Length};";
    byte[] container = CompoundFileWriter.Write(tree);
    Ok(Flat(CompoundFile.Read(container)) == Flat(tree) && container.Length % 512 == 0 && CompoundFile.LooksLikeOne(container) && !CompoundFile.LooksLikeOne(new byte[] { 1, 2, 3 }),
       "a file of the kind Outlook keeps a message in is read back whole: small and large streams, an empty one, folders within folders, a name in another alphabet");
    var bigTree = CfbEntry.Storage("Root Entry", CfbEntry.Stream("big", Fill(8_000_000, 10)), CfbEntry.Stream("little", Fill(10, 11)));
    byte[] bigContainer = CompoundFileWriter.Write(bigTree);
    Ok(BitConverter.ToUInt32(bigContainer, 72) >= 1 && BitConverter.ToUInt32(bigContainer, 44) > 109 && Flat(CompoundFile.Read(bigContainer)) == Flat(bigTree),
       "a file over about 7 MB, which needs the extra layer of the storage format, is read back whole");
    // A damaged file is dealt with if reading it ends soon, in a plain refusal or in a reading that holds no more than the file does. Any other fault, a long wait, or more data than the file has, is not.
    long Held(CfbEntry e) => e.Data.Length + e.Children.Sum(Held);
    string slowest = "";
    bool Harmless(byte[] bytes, string what = "")
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        bool sound;
        try { sound = Held(CompoundFile.Read(bytes)) <= bytes.Length; } catch (ToolException) { sound = true; } catch { sound = false; }
        if (watch.Elapsed.TotalSeconds >= 2) { sound = false; slowest = $"{what} took {watch.Elapsed.TotalSeconds:0.0} s"; }
        return sound;
    }
    var loop = (byte[])container.Clone();
    for (int i = 0; i < 128; i++) BitConverter.TryWriteBytes(loop.AsSpan(512 + 4 * i, 4), (uint)i);        // every piece says the next piece is itself
    var wild = (byte[])container.Clone();
    new Random(12).NextBytes(wild.AsSpan(512, 1024));
    var noRoot = (byte[])container.Clone();
    int dirAt = (int)(BitConverter.ToUInt32(container, 48) + 1) * 512;
    noRoot[dirAt + 66] = 2;
    var tangled = (byte[])container.Clone();
    BitConverter.TryWriteBytes(tangled.AsSpan(dirAt + 128 + 68, 4), 1u);                                      // an entry whose left-hand neighbour is itself
    Ok(Refused(() => CompoundFile.Read(container[..300])).Contains("cut short") && Refused(() => CompoundFile.Read(loop)).Contains("damaged") && Refused(() => CompoundFile.Read(noRoot)).Contains("no root")
       && Refused(() => CompoundFile.Read(tangled)).Contains("damaged"),
       "a damaged file is refused with a plain message that says what is wrong: cut short, chained to itself, without a root, or tangled");
    // Round in circles, in each of the lists a reader follows: the pieces of a small stream, the entries of a storage to the right, and the list of where the lists are kept.
    var smallLoop = (byte[])container.Clone();
    int smallAt = (int)(BitConverter.ToUInt32(container, 60) + 1) * 512;
    for (int i = 0; i < 128; i++) BitConverter.TryWriteBytes(smallLoop.AsSpan(smallAt + 4 * i, 4), (uint)i);
    var rightLoop = (byte[])container.Clone();
    BitConverter.TryWriteBytes(rightLoop.AsSpan(dirAt + 128 + 72, 4), 1u);
    var childLoop = (byte[])container.Clone();
    for (int i = 1; i < 12; i++) if (childLoop[dirAt + i * 128 + 66] == 1) BitConverter.TryWriteBytes(childLoop.AsSpan(dirAt + i * 128 + 76, 4), (uint)i);      // a storage that holds itself
    var listLoop = (byte[])bigContainer.Clone();
    BitConverter.TryWriteBytes(listLoop.AsSpan((int)(BitConverter.ToUInt32(bigContainer, 68) + 1) * 512 + 508, 4), BitConverter.ToUInt32(bigContainer, 68));                   // the extra layer's next sector is itself
    // One large stream whose second piece says the next piece is itself: the list of contents is sound, and only that stream goes round.
    var dataLoop = (byte[])container.Clone();
    int largeEntry = Enumerable.Range(0, 16).First(i => container[dirAt + i * 128 + 66] == 2 && BitConverter.ToUInt32(container, dirAt + i * 128 + 120) == 70_000);
    uint second = BitConverter.ToUInt32(container, 512 + 4 * (int)BitConverter.ToUInt32(container, dirAt + largeEntry * 128 + 116));
    BitConverter.TryWriteBytes(dataLoop.AsSpan(512 + 4 * (int)second, 4), second);
    var circles = new (string What, byte[] File)[] { ("pieces chained to themselves", loop), ("one stream whose pieces lead back to one of them", dataLoop), ("small pieces chained to themselves", smallLoop), ("an entry that is its own right-hand neighbour", rightLoop),
        ("a storage that holds itself", childLoop), ("a list of lists that leads back to itself", listLoop) };
    var notRefused = circles.Where(c => !Refused(() => CompoundFile.Read(c.File)).Contains("damaged") || !Harmless(c.File, c.What)).Select(c => c.What).ToList();
    Ok(notRefused.Count == 0 && slowest == "", "a file that leads its reader round in circles is refused as damaged, within two seconds, whichever of its lists does the leading"
        + (notRefused.Count == 0 ? "" : " - not so: " + string.Join("; ", notRefused)) + (slowest == "" ? "" : " - " + slowest));
    // Depth: storages each inside the last, as far down as is allowed and one further.
    byte[] Nested(int deep)
    {
        byte[] file = CompoundFileWriter.Write(CfbEntry.Storage("Root Entry", Enumerable.Range(1, deep).Select(i => CfbEntry.Storage($"S{i:D5}")).ToArray()));
        int at = (int)(BitConverter.ToUInt32(file, 48) + 1) * 512;
        for (int i = 0; i <= deep; i++)
        {
            BitConverter.TryWriteBytes(file.AsSpan(at + i * 128 + 68, 4), 0xFFFFFFFFu);
            BitConverter.TryWriteBytes(file.AsSpan(at + i * 128 + 72, 4), 0xFFFFFFFFu);
            BitConverter.TryWriteBytes(file.AsSpan(at + i * 128 + 76, 4), i == deep ? 0xFFFFFFFFu : (uint)(i + 1));
        }
        return file;
    }
    int Depth(CfbEntry e) => e.Children.Count == 0 ? 0 : 1 + e.Children.Max(Depth);
    Ok(Depth(CompoundFile.Read(Nested(CompoundFile.MostNesting))) == CompoundFile.MostNesting && Refused(() => CompoundFile.Read(Nested(CompoundFile.MostNesting + 1))).Contains("deep")
       && Refused(() => CompoundFile.Read(Nested(8000))).Contains("deep") && Harmless(Nested(8000), "8,000 storages each inside the last"),
       $"storages {CompoundFile.MostNesting} deep are read; one deeper, or 8,000 deep, is refused in plain words, within two seconds, and the program goes on");
    // Scrambled: whatever the damage, reading ends soon, in a refusal or in a reading no larger than the file.
    Ok(Harmless(wild, "a scrambled table") && Harmless(container[..5000], "a file cut at 5,000 bytes") && Harmless(container[..(container.Length - 700)], "a file missing its last 700 bytes")
       && Enumerable.Range(0, 300).All(seed => { var b = (byte[])container.Clone(); var r = new Random(seed); for (int k = 0; k < 40; k++) b[r.Next(b.Length < 3000 ? b.Length : 3000)] = (byte)r.Next(256); return Harmless(b, $"scrambling number {seed}"); })
       && slowest == "",
       "a file scrambled in 300 different ways, or cut short, is always dealt with within two seconds: refused in plain words, or read as holding no more than the file does" + (slowest == "" ? "" : " - " + slowest));

    // Outlook's packed rich text.
    byte[] FromHex(string hex) => Convert.FromHexString(hex.Replace(" ", ""));
    string Ascii(byte[] b) => System.Text.Encoding.ASCII.GetString(b);
    Ok(Ascii(Rtf.Decompress(FromHex("2d000000 2b000000 4c5a4675 f1c5c7a7 03000a00 72637067 31323542 320af320 68656c09 00206277 05b06c64 7d0a800f a0"))) == "{\\rtf1\\ansi\\ansicpg1252\\pard hello world}\r\n"
       && Ascii(Rtf.Decompress(FromHex("1a000000 1c000000 4c5a4675 e2d44b51 41000420 5758595a 0d6e7d01 0eb0"))) == "{\\rtf1 WXYZWXYZWXYZWXYZWXYZ}",
       "packed rich text is unpacked: the two worked examples in the published description of the format come out as it says they should");
    byte[] longRtf = System.Text.Encoding.ASCII.GetBytes("{\\rtf1\\ansi\\ansicpg1252\\deff0{\\fonttbl{\\f0\\fswiss Arial;}}" + string.Concat(Enumerable.Range(0, 300).Select(i => $"\\par Line {i} of an invented letter about the bond. ")) + "}");
    byte[] packedLong = MsgMaker.CompressRtf(longRtf);
    byte[] plainPacked = BitConverter.GetBytes((uint)(longRtf.Length + 12)).Concat(BitConverter.GetBytes((uint)longRtf.Length)).Concat(BitConverter.GetBytes(0x414C454Du)).Concat(new byte[4]).Concat(longRtf).ToArray();
    Ok(Rtf.Decompress(packedLong).SequenceEqual(longRtf) && packedLong.Length < longRtf.Length / 3 && Rtf.Decompress(plainPacked).SequenceEqual(longRtf),
       "a longer body, packed with many references back to earlier text, and one stored unpacked, both come out exactly");
    Ok(Refused(() => Rtf.Decompress(new byte[5])).Contains("cut short") && Refused(() => Rtf.Decompress(new byte[40])).Contains("not packed in a way")
       && Enumerable.Range(0, 40).All(seed => { var b = (byte[])packedLong.Clone(); var r = new Random(seed); for (int k = 0; k < 20; k++) b[16 + r.Next(b.Length - 16)] = (byte)r.Next(256); try { Rtf.Decompress(b); return true; } catch (ToolException) { return true; } catch { return false; } }),
       "packed rich text that is cut short, of an unknown kind, or scrambled does no harm");

    // The HTML that Outlook wraps inside rich text.
    string Hex(byte[] b) => string.Concat(b.Select(x => $"\\'{x:x2}"));
    string wrappedRtf = "{\\rtf1\\ansi\\ansicpg1252\\fromhtml1 \\fbidi \\deff0{\\fonttbl{\\f0\\fswiss\\fcharset0 Arial;}{\\f1\\fnil\\fcharset128 MS Gothic;}}\n{\\colortbl\\red0\\green0\\blue0;}\n{\\*\\generator Invented;}\n"
        + "{\\*\\htmltag19 <html>}{\\*\\htmltag34 <head>}{\\*\\htmltag241 <style>p \\{margin:0;\\}</style>}{\\*\\htmltag41 </head>}\n{\\*\\htmltag50 <body>\\par }{\\*\\htmltag64 <p>}\\htmlrtf {\\htmlrtf0 "
        + "Caf\\'e9 costs \\u8364\\'80 5 & {\\*\\htmltag84 <b>}\\htmlrtf {\\b \\htmlrtf0 bold{\\*\\htmltag92 </b>}\\htmlrtf }\\htmlrtf0 {\\*\\htmltag84 &nbsp;}\\htmlrtf \\'a0\\htmlrtf0 \\htmlrtf\\par}\\htmlrtf0\n"
        + "{\\*\\htmltag72 </p>}{\\*\\htmltag64 <p>}\\htmlrtf {\\htmlrtf0 {\\f1 " + Hex(Charsets.Find("shift_jis")!.GetBytes(japanese[..2])) + $"}} \\u{(short)japanese[0]} ? end\\htmlrtf }}\\htmlrtf0 "
        + "{\\*\\htmltag72 </p>}{\\*\\htmltag58 </body>}{\\*\\htmltag27 </html>}}";
    byte[] wrappedBytes = System.Text.Encoding.ASCII.GetBytes(wrappedRtf);
    Ok(Rtf.ToHtml(wrappedBytes) == $"<html><head><style>p {{margin:0;}}</style></head><body>\r\n<p>Caf\u00E9 costs \u20AC 5 & <b>bold</b>&nbsp;</p><p>{japanese[..2]} {japanese[0]} end</p></body></html>",
       "HTML wrapped inside rich text is recovered exactly: its tags, its words in more than one alphabet, and none of the rich text Outlook put around them");
    byte[] plainRtf = System.Text.Encoding.ASCII.GetBytes("{\\rtf1\\ansi\\ansicpg1252\\deff0{\\fonttbl{\\f0\\fswiss Arial;}}{\\*\\generator Invented;}\\pard\\f0\\fs20 Dear agent,\\par The \\b door\\b0  still does not lock \\emdash  it costs \\'a35.\\par}");
    Ok(Rtf.ToHtml(plainRtf) == null && Rtf.ToText(plainRtf) == "Dear agent,\r\nThe door still does not lock \u2014 it costs \u00A35.\r\n" && Rtf.ToText(wrappedBytes).Contains("Caf\u00E9 costs") && !Rtf.ToText(wrappedBytes).Contains("<p>")
       && (Rtf.ToHtml(System.Text.Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat("{", 5000)) + "\\fromhtml1 x")) ?? "x").Contains('x') && Rtf.ToText(new byte[] { (byte)'\\' }) == "",
       "rich text with no HTML inside says so, and gives up its words without the formatting; nesting 5,000 deep and a cut-off ending do no harm, and what lies that deep is still read");

    // A whole message.
    byte[] png = { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4, 5 }, pdf = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 invented");
    string htmlBody = $"<html><body><p>Ch\u00E8re Zo\u00EB, {japanese}</p><img src=\"cid:seal@invented.example\"></body></html>";
    string serverLines = "Received: from mail.example.org by mx.example.net; Fri, 4 Dec 2026 09:15:02 +1100\r\nFrom: =?utf-8?Q?Ren=C3=A9e_D=C3=BCrer?= <renee@example.org>\r\nTo: zoe@example.net\r\nSubject: ignored here\r\nDate: Fri, 4 Dec 2026 09:15:00 +1100\r\n";
    MsgMaker Whole() => new MsgMaker()
        .Text(0x0037, $"Bail \u2013 {japanese}").Text(0x0C1A, "Ren\u00E9e D\u00FCrer").Text(0x0C1E, "SMTP").Text(0x0C1F, "renee@example.org").Text(0x5D01, "renee@example.org")
        .Text(0x1000, $"Ch\u00E8re Zo\u00EB, {japanese}\r\n\r\nRen\u00E9e").Bytes(0x1013, System.Text.Encoding.UTF8.GetBytes(htmlBody)).Number(0x3FDE, 65001).Number(0x3FFD, 1252)
        .Text(0x007D, serverLines).Time(0x0039, new DateTimeOffset(2026, 12, 3, 22, 15, 0, TimeSpan.Zero))
        .Recipient(1, "Zo\u00EB Example", "zoe@example.net").Recipient(1, "\u0410\u043D\u043D\u0430 \u041F\u0440\u0438\u043C\u0435\u0440", "anna@example.net").Recipient(2, "records@example.org", "records@example.org")
        .Recipient(3, "Example Archive", "archive@example.org").Recipient(1, "Internal Person", null)
        .Attachment("seal.png", png, "image/png", "seal@invented.example", hidden: true)
        .Attachment("Devis r\u00E9vis\u00E9.pdf", pdf, "application/pdf", "f_invented@example", hidden: false);
    var whole = MsgReader.Parse(Whole().Build());
    Ok(whole.Subject == $"Bail \u2013 {japanese}" && whole.From == "Ren\u00E9e D\u00FCrer <renee@example.org>"
       && whole.To == "Zo\u00EB Example <zoe@example.net>, \u0410\u043D\u043D\u0430 \u041F\u0440\u0438\u043C\u0435\u0440 <anna@example.net>, Internal Person" && whole.Cc == "records@example.org" && whole.Bcc == "Example Archive <archive@example.org>",
       "a message's subject, sender and recipients are read, in several alphabets: To, Cc and Bcc apart, a person with no email address in the file shown by name");
    Ok(whole.TextBody == $"Ch\u00E8re Zo\u00EB, {japanese}\n\nRen\u00E9e" && whole.HtmlBody == htmlBody, "the plain and HTML bodies are read, in several alphabets");
    Ok(whole.Sent == new DateTimeOffset(2026, 12, 4, 9, 15, 0, TimeSpan.FromHours(11)) && whole.Sent!.Value.Offset == TimeSpan.FromHours(11) && whole.SentHasZone && whole.SentRaw == "Fri, 4 Dec 2026 09:15:00 +1100" && whole.Notes.Count == 1 && whole.Notes[0].Contains("1 word(s) of the plain text are not in the HTML, or not in the same order: 'ren\u00E9e'"),
       "the sent time is taken from the email's own Date line, keeping the sender's time-zone offset, with the line as written beside it; the time Outlook stored agrees, so nothing is noted of it (the one note is of a name that only the plain-text body holds)");
    Ok(whole.Attachments.Count == 2 && whole.Attachments[0].Name == "seal.png" && whole.Attachments[0].Inline && whole.Attachments[0].Data.SequenceEqual(png) && whole.Attachments[0].ContentId == "seal@invented.example"
       && whole.Attachments[1].Name == "Devis r\u00E9vis\u00E9.pdf" && !whole.Attachments[1].Inline && whole.Attachments[1].Data.SequenceEqual(pdf) && whole.Attachments[1].ContentType == "application/pdf" && whole.Attachments[1].ContentId.Length > 0,
       "a picture the body uses is marked as part of the body; a real attachment that Outlook has also given a content ID is still an attachment; both come out byte for byte");

    // Sent times when the Date line cannot settle it.
    var sentItem = MsgReader.Parse(new MsgMaker().Text(0x0037, "Sent from this mailbox").Text(0x0C1A, "Alex Sample").Text(0x0C1E, "EX").Text(0x0C1F, "/o=Example/cn=alex").Text(0x1000, "x")
        .Time(0x0039, new DateTimeOffset(2026, 12, 3, 22, 15, 0, TimeSpan.Zero)).Text(0x0E04, "Zo\u00EB Example; Maria Example").Build());
    Ok(sentItem.Sent == new DateTimeOffset(2026, 12, 3, 22, 15, 0, TimeSpan.Zero) && sentItem.Sent!.Value.Offset == TimeSpan.Zero && sentItem.SentHasZone && sentItem.SentRaw == "" && sentItem.Notes.Single().Contains("holds no Date line")
       && sentItem.Notes.Single().Contains("UTC") && sentItem.From == "Alex Sample" && sentItem.To == "Zo\u00EB Example; Maria Example",
       "a message with no Date line (one sent from the mailbox) takes the time Outlook stored, in UTC, and says so; an address inside an organisation's mail system is not shown as an email address");
    var disagree = MsgReader.Parse(new MsgMaker().Text(0x0037, "x").Text(0x007D, serverLines).Time(0x0039, new DateTimeOffset(2026, 12, 4, 3, 0, 0, TimeSpan.Zero)).Build());
    var zoneless = MsgReader.Parse(new MsgMaker().Text(0x0037, "x").Text(0x007D, "From: a@example.org\r\nDate: Fri, 4 Dec 2026 09:15:00\r\n").Time(0x0039, new DateTimeOffset(2026, 12, 3, 22, 15, 0, TimeSpan.Zero)).Build());
    var timeless = MsgReader.Parse(new MsgMaker().Text(0x0037, "A draft").Text(0x1000, "x").Build());
    Ok(disagree.Sent!.Value.Offset == TimeSpan.FromHours(11) && disagree.Notes.Single().StartsWith("CHECK THIS FILE: the Date line of the email and the sent time Outlook stored in the file differ") && disagree.Notes.Single().Contains("4 December 2026 03:00:00 UTC")
       && disagree.From == "Ren\u00E9e D\u00FCrer <renee@example.org>"
       && zoneless.Sent == new DateTimeOffset(2026, 12, 3, 22, 15, 0, TimeSpan.Zero) && zoneless.SentRaw == "Fri, 4 Dec 2026 09:15:00" && zoneless.Notes.Single().Contains("has no time zone, or could not be read")
       && timeless.Sent == null && timeless.Notes.Single() == "The file does not say when the email was sent.",
       "a Date line that disagrees with the stored time marks the email to be checked; one with no zone gives way to the stored time; a message with neither says so");

    // Bodies kept only as rich text.
    var fromRtf = MsgReader.Parse(new MsgMaker().Text(0x0037, "x").Text(0x1000, "Caf\u00E9").Bytes(0x1009, MsgMaker.CompressRtf(wrappedBytes)).Build());
    var richOnly = MsgReader.Parse(new MsgMaker().Text(0x0037, "x").Bytes(0x1009, MsgMaker.CompressRtf(plainRtf)).Build());
    var badRtf = MsgReader.Parse(new MsgMaker().Text(0x0037, "x").Text(0x1000, "Plain words survive.").Bytes(0x1009, new byte[30]).Build());
    Ok(fromRtf.HtmlBody.StartsWith("<html><head>") && fromRtf.HtmlBody.Contains($"<p>{japanese[..2]} {japanese[0]} end</p>") && fromRtf.TextBody == "Caf\u00E9" && fromRtf.Notes.Count == 2 && fromRtf.Notes.Any(n => n.Contains("of the HTML are not in the plain text")),
       "a message with no HTML body of its own, as Outlook often saves them, has its HTML recovered from inside the packed rich text; its plain-text body, which says less, is noted as differing");
    Ok(richOnly.HtmlBody == "" && richOnly.TextBody == "Dear agent,\nThe door still does not lock \u2014 it costs \u00A35." && richOnly.Notes.Any(n => n.StartsWith("CHECK THIS FILE: the email's formatted body is rich text"))
       && badRtf.TextBody == "Plain words survive." && badRtf.Notes.Any(n => n.StartsWith("CHECK THIS FILE") && n.Contains("only the plain-text body is shown")),
       "a body that is rich text and nothing else is shown as its words, and marked to be checked; a formatted body too damaged to unpack leaves the plain text, and is marked too");

    // An older message, with text kept one byte to a letter.
    var older = MsgReader.Parse(new MsgMaker { Unicode = false, CodePage = 1251 }.Number(0x3FFD, 1251).Text(0x0037, "\u041F\u0440\u0438\u0432\u0435\u0442").Text(0x0C1A, "\u0410\u043D\u043D\u0430").Text(0x1000, "\u0414\u043E\u0433\u043E\u0432\u043E\u0440")
        .Recipient(1, "\u041F\u0451\u0442\u0440", "petr@example.net").Attachment("\u0441\u0447\u0451\u0442.pdf", pdf).Build());
    Ok(older.Subject == "\u041F\u0440\u0438\u0432\u0435\u0442" && older.From == "\u0410\u043D\u043D\u0430" && older.TextBody == "\u0414\u043E\u0433\u043E\u0432\u043E\u0440" && older.To == "\u041F\u0451\u0442\u0440 <petr@example.net>" && older.Attachments.Single().Name == "\u0441\u0447\u0451\u0442.pdf",
       "an older message, whose text is not Unicode, is read in the character set the message names");

    // An email attached to an email, and a file large enough to need the extra layer of the storage format.
    var innerMsg = new MsgMaker().Text(0x0037, "Earlier: the bond").Text(0x0C1A, "Maria Example").Text(0x5D01, "maria@example.net").Text(0x1000, "Earlier words.")
        .Time(0x0039, new DateTimeOffset(2026, 11, 30, 1, 0, 0, TimeSpan.Zero)).Recipient(1, "Alex Sample", "alex.sample@example.org").Attachment("Receipt.pdf", pdf, "application/pdf");
    byte[] bigFile = Fill(8_000_000, 13);
    byte[] outerBytes = Whole().AttachedMessage("Earlier: the bond", innerMsg).Attachment("Scan of the lease.bin", bigFile).LinkedAttachment("On the shared drive.docx", "S:\\Shared\\On the shared drive.docx")
        .Add(CfbEntry.Storage("__nameid_version1.0", CfbEntry.Stream("__substg1.0_00020102", Fill(16, 14)))).Build();
    var outer = MsgReader.Parse(outerBytes);
    var carried = outer.Attachments[2];
    var unnamedInner = MsgReader.Parse(new MsgMaker().Text(0x0037, "x").AttachedMessage("", innerMsg).Build()).Attachments.Single();
    Ok(outer.Attachments.Count == 5 && carried.Name == "Earlier: the bond" && carried.AttachedEmail && carried.Data.Length == 0 && !carried.Inline && carried.Note == MsgReader.AttachedEmailNote
       && carried.Note.StartsWith("CHECK THIS FILE: an email attached to this email") && carried.Note.Contains("It was not extracted or saved. To get it, open the original email in Outlook.")
       && outer.Attachments.Count(a => a.AttachedEmail) == 1 && unnamedInner.Name == "Earlier: the bond" && unnamedInner.AttachedEmail,
       "an email attached to an email is listed by name (its subject, if it has no other) as an attached email that was not extracted, with a note to open the original in Outlook; nothing of it is saved");
    Ok(outerBytes.Length > 8_000_000 && BitConverter.ToUInt32(outerBytes, 72) >= 1 && outer.Attachments[3].Name == "Scan of the lease.bin" && outer.Attachments[3].Data.SequenceEqual(bigFile) && outer.Subject == whole.Subject && outer.HtmlBody == htmlBody,
       "an 8 MB attachment, in a message large enough to need the extra layer of the storage format, comes out byte for byte");
    Ok(outer.Attachments[4].Name == "On the shared drive.docx" && outer.Attachments[4].Data.Length == 0 && outer.Attachments[4].Note.StartsWith("CHECK THIS FILE: the email holds only a link to this attachment ('S:\\Shared\\On the shared drive.docx')"),
       "an attachment the email only points to is listed, with a note that there was nothing to save");

    // Files that are not messages, and saving.
    Ok(Refused(() => MsgReader.Parse(Array.Empty<byte>())).Contains("empty") && Refused(() => MsgReader.Parse(System.Text.Encoding.ASCII.GetBytes("From: a@example.org\r\n\r\nx"))).Contains("not an Outlook message (.msg) file")
       && Refused(() => MsgReader.Parse(container)).Contains("some other file of the same general kind") && Refused(() => MsgReader.Parse(Whole().Build()[..2000])).Contains("damaged"),
       "an empty file, an email of the other kind given the wrong name, an older Word or Excel file, and a message cut short are each refused with a plain message");
    string msgDir = Path.Combine(root, "msg");
    Directory.CreateDirectory(msgDir);
    string msgPath = Path.Combine(msgDir, "Bail.msg");
    File.WriteAllBytes(msgPath, new MsgMaker().Text(0x0037, "Bail").Text(0x1000, "x").Attachment("..\\..\\CON.pdf", pdf).Attachment("a/b:c.pdf", pdf).Build());
    string msgPrint = Builder.Sha256(msgPath);
    var msgFromFile = MsgReader.Read(msgPath);
    var msgSaved = AttachmentFiles.Save(msgFromFile.Attachments, Path.Combine(msgDir, "Bail - attachments"));
    Ok(msgFromFile.Subject == "Bail" && Builder.Sha256(msgPath) == msgPrint && Directory.GetFiles(msgDir).Length == 1 && msgSaved.SequenceEqual(new[] { "_CON.pdf", "a-b-c.pdf" })
       && Directory.GetFiles(msgDir, "*", SearchOption.AllDirectories).Length == 3 && Directory.GetFiles(root, "*CON.pdf", SearchOption.AllDirectories).Length == 1,
       "a message is read from its file, which is left exactly as it was, and its attachments' names are made safe before anything is saved");
}
// ------------------------------------------------------------------ an email's page
Console.WriteLine("--- an email's page: what is kept, what is left out ---");
{
    byte[] inside = { 0x89, 0x50, 0x4E, 0x47, 9, 8, 7, 6 }, written = { 0x89, 0x50, 0x4E, 0x47, 1, 1, 1 }, onDisk = { 0x89, 0x50, 0x4E, 0x47, 66, 66, 66, 66, 66 };
    var held = new List<MailAttachment> { new("logo.png", inside, "image/png", "logo@invented.example", true), new("Quote.pdf", System.Text.Encoding.ASCII.GetBytes("%PDF invented"), "application/pdf", "f_1@invented.example") };
    string Words(MailBody b) => MailLayout.Text(b.Blocks);
    List<MailParagraph> Paragraphs(MailBody b) => b.Blocks.OfType<MailParagraph>().ToList();
    string Shown(MailParagraph p) => string.Concat(p.Runs.Select(r => r.Text));

    // Pictures: only bytes inside the email are ever drawn.
    string picDir = Path.Combine(root, "pictures on disk");
    Directory.CreateDirectory(picDir);
    string diskPicture = Path.Combine(picDir, "real.png");
    File.WriteAllBytes(diskPicture, onDisk);
    var asked = new List<byte[]>();
    var pictures = MailHtml.FromHtml($"""
        <p>One <img src="cid:logo@invented.example" alt="Our logo"> two
        <img src="data:image/png;base64,{Convert.ToBase64String(written)}">
        <img src="https://example.org/a.png" alt="Tracker"> <img src=http://example.org/b.gif> <IMG SRC='//example.org/c.png'> <img src="ftp://example.org/d.png">
        <img src="{diskPicture}"> <img src="file:///{diskPicture.Replace('\\', '/')}"> <img src="images/relative.png"> <img src="file://localhost/{diskPicture.Replace('\\', '/')}">
        <img src="\\fileserver\share\e.png"> <img src="file://fileserver/share/f.png"> <img src="file:////fileserver/share/g.png">
        <img src="cid:nothing-by-this-name"> <img src="data:image/png;base64,@@@not base64@@@"> <img src="blob:https://example.org/1234"> <img alt="no source at all">
        <img srcset="https://example.org/h.png 2x"> <input type="image" src="https://example.org/i.png"> <video poster="https://example.org/j.png"></video></p>
        <table background="https://example.org/k.png"><tr><td background="https://example.org/l.png" style="background-image:url('https://example.org/m.png')">cell</td></tr></table>
        """, held, bytes => { asked.Add(bytes); return true; });
    var drawn = pictures.Blocks.OfType<MailPicture>().ToList();
    Ok(drawn.Count == 2 && drawn[0].Data.SequenceEqual(inside) && drawn[1].Data.SequenceEqual(written) && pictures.PicturesShown == 2 && pictures.Drawn.Select(d => d.ContentId).SequenceEqual(new[] { "logo@invented.example" }),
       "a picture is drawn only from bytes inside the email: one that came with it, and one written out in the body itself");
    int Count(PictureSource kind) => pictures.PicturesNotShown.Count(k => k == kind);
    Ok(Count(PictureSource.WebAddress) == 4 && Words(pictures).Split("the email keeps it at a web address, and this program fetches nothing").Length == 5 && Words(pictures).Contains("The email describes it as 'Tracker'."),
       "a picture pointing at a web address (https, http, ftp, or an address with no scheme) is not loaded: each is counted, and a line on the page marks its place");
    Ok(Count(PictureSource.FileOnAComputer) == 4 && Words(pictures).Split("the email keeps it in a file on a computer, and this program fetches nothing").Length == 5,
       "a picture pointing at a file on a computer (a path, file:///, a path beside the email, file://localhost/) is not loaded, and each is counted");
    Ok(Count(PictureSource.NetworkShare) == 3 && Words(pictures).Split("the email keeps it on a network share, and this program fetches nothing").Length == 4,
       "a picture pointing at a network share (\\\\server\\share or file://server/) is not loaded, and each is counted");
    Ok(Count(PictureSource.InsideTheEmail) == 1 && Count(PictureSource.WrittenIntoTheBody) == 1 && Count(PictureSource.Other) == 1 && Count(PictureSource.NoSource) == 1 && pictures.PicturesNotShown.Count == 15,
       "a picture the email names but does not hold, one written out unreadably, one of an unknown kind, and one with words to describe it and no source are each counted too; a picture given in any other way (srcset, a background, a form button, a video) is simply not there");
    Ok(asked.Count == 2 && asked.All(a => a.SequenceEqual(inside) || a.SequenceEqual(written)) && !pictures.Blocks.OfType<MailPicture>().Any(p => p.Data.SequenceEqual(onDisk))
       && !Words(pictures).Contains("example.org/k.png") && !Words(pictures).Contains("url("),
       "the picture that really is on this computer's disk, named by its path and by file://, was never opened: the only bytes offered for drawing came from the email");
    Ok(MailHtml.Classify(" HTTPS://example.org/x ") == PictureSource.WebAddress && MailHtml.Classify("C:/x.png") == PictureSource.FileOnAComputer && MailHtml.Classify("/x.png") == PictureSource.FileOnAComputer
       && MailHtml.Classify("file:C:/x.png") == PictureSource.FileOnAComputer && MailHtml.Classify("\\\\?\\UNC\\server\\share\\x.png") == PictureSource.NetworkShare && MailHtml.Classify("CID:x") == PictureSource.InsideTheEmail
       && MailHtml.Classify("javascript:alert(1)") == PictureSource.Other && MailHtml.Classify("x-apple-data-detectors://1") == PictureSource.Other,
       "where a picture is kept is told from its address alone, whatever case it is written in");
    var undrawable = MailHtml.FromHtml("<p>Before</p><img src=\"cid:logo@invented.example\"><p>After</p>", held, _ => false);
    Ok(!undrawable.Blocks.OfType<MailPicture>().Any() && undrawable.PicturesNotDrawn == 1 && undrawable.Drawn.Count == 0 && Words(undrawable).Contains("of a kind this program cannot draw. It is saved with the attachments."),
       "a picture inside the email that cannot be drawn is marked on the page, counted, and left among the attachments to be saved");

    // What does not survive.
    var hostile = MailHtml.FromHtml("""
        <html><head><title>TITLE-TEXT</title><meta http-equiv="refresh" content="0;url=https://example.org/META"><link rel="stylesheet" href="https://example.org/LINK.css">
        <style>@import url(https://example.org/IMPORT.css); p { background: url(https://example.org/STYLE.png) } STYLE-TEXT</style><base href="https://example.org/BASE/"></head>
        <body onload="ONLOAD()" background="https://example.org/BODY.png">
        <script>SCRIPT-TEXT; fetch('https://example.org/SCRIPT')</script><SCRIPT src="https://example.org/EXTERNAL.js"></SCRIPT>
        <p onclick="ONCLICK()" style="color:red;background-image:url(https://example.org/INLINE.png)">Kept one.</p>
        <iframe src="https://example.org/IFRAME">IFRAME-TEXT</iframe><frame src="https://example.org/FRAME"><object data="https://example.org/OBJECT">OBJECT-TEXT</object>
        <embed src="https://example.org/EMBED"><applet code="APPLET">APPLET-TEXT</applet><svg><text>SVG-TEXT</text><image href="https://example.org/SVG.png"/></svg>
        <form action="https://example.org/FORM"><input type="text" value="INPUT-VALUE"><textarea>TEXTAREA-TEXT</textarea><select><option>OPTION-TEXT</option></select><button>BUTTON-TEXT</button>Kept two.</form>
        <!-- COMMENT-TEXT <img src="https://example.org/COMMENT.png"> --><!--[if gte mso 9]><xml>CONDITIONAL-TEXT</xml><v:imagedata src="https://example.org/VML.png"/><![endif]-->
        <audio src="https://example.org/AUDIO">AUDIO-TEXT</audio><video src="https://example.org/VIDEO">VIDEO-TEXT</video>
        <noscript>NOSCRIPT-TEXT</noscript><template>TEMPLATE-TEXT</template><math>MATH-TEXT</math><p>Kept three.</p>
        <style>LATE-STYLE { }</style><p>Kept four.</p><script>UNCLOSED-SCRIPT <p>Never shown, because the script does not end.</p>
        """, held);
    string hostileWords = Words(hostile);
    Ok(Paragraphs(hostile).Select(Shown).SequenceEqual(new[] { "Kept one.", "TEXTAREA-TEXT", "OPTION-TEXT", "BUTTON-TEXT", "Kept two.", "NOSCRIPT-TEXT", "Kept three.", "Kept four." }),
       "of a page full of scripts, style sheets, frames, objects, forms, comments and media, the words meant to be read are kept, those of a form's boxes and buttons among them, each on a line of its own");
    Ok(hostile.LeftOutElements.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => $"{e.Key} {e.Value}").SequenceEqual(new[] { "applet 1", "audio 1", "iframe 1", "math 1", "object 1", "svg 1", "template 1", "video 1" }) && hostile.ForOneProgramOnly == 0,
       "the elements that are not drawn but held words are counted by name, so that the log can say so; a conditional comment holding only settings is not counted");
    Ok(!System.Text.RegularExpressions.Regex.IsMatch(System.Text.RegularExpressions.Regex.Replace(hostileWords, "(TEXTAREA|OPTION|BUTTON|NOSCRIPT)-TEXT", ""), "[A-Z]{4,}-[A-Z]+|example\\.org|ONLOAD|ONCLICK|url\\(|<|Never shown") && hostile.PicturesNotShown.Count == 0 && !hostile.Blocks.OfType<MailPicture>().Any() && hostile.CutShortBy.StartsWith("opens a 'script' element and never closes it") && MailHtml.FromHtml("<p>x</p><script>y</script><p>z</p>", held).CutShortBy == "",
       "no script, no style that fetches, no embedded frame, and no address from any of them survives the cleaner; what follows a script that never ends is not trusted as text, and the email is marked as cut short there");
    Ok(hostile.Blocks.All(b => b is MailParagraph or MailPicture or MailTable or MailRule) && typeof(MailBlock).Assembly.GetTypes().Count(t => t.IsSubclassOf(typeof(MailBlock))) == 4,
       "what is handed on for drawing is only ever text, a simple table, a line, or the bytes of a picture: there is nothing in it that could carry an address to fetch");

    // What is kept, and how.
    var styled = MailHtml.FromHtml("""
        <h2>Notice   to
        vacate</h2><p>Plain <b>bold <i>both</i></b> <em>slanted</em> <u>under</u> <span style="font-weight:700">heavy</span> <code>typed</code> caf&eacute; &amp; &#8364;5 &#x2013; &#147;quoted&#148; a &lt; b &nosuchthing; AT&T</p>
        <p>Line one<br>Line two<br/>
        Line three</p><p>&nbsp;</p><p>   </p><div><div><div>Deep</div></div></div>
        <ul><li>First</li><li><p>Second</p></li><li>Third<ol><li>Inner one<li>Inner two</ol></li></ul>
        <blockquote>Quoted <blockquote>twice</blockquote></blockquote><hr><pre>  kept   as
          typed</pre>
        <p>See <a href="https://example.org/photos?id=1&amp;x=2">the photos</a>, <a href="https://example.org/">https://example.org/</a>, <a href="mailto:alex.sample@example.org?subject=x">alex.sample@example.org</a>, <a href="#top">top</a> and <a href="mailto:office@example.net">write to us</a>.</p>
        <p>3 < 4 and a tag-like <notatag> word</p>
        """, held);
    var sp = Paragraphs(styled);
    Ok(sp[0].Heading == 2 && Shown(sp[0]) == "Notice to vacate" && Shown(sp[1]) == "Plain bold both slanted under heavy typed caf\u00E9 & \u20AC5 \u2013 \u201Cquoted\u201D a < b &nosuchthing; AT&T"
       && sp[1].Runs.Single(r => r.Text == "both").Bold && sp[1].Runs.Single(r => r.Text == "both").Italic && sp[1].Runs.Single(r => r.Text == "bold ").Bold && !sp[1].Runs.Single(r => r.Text == "bold ").Italic
       && sp[1].Runs.Single(r => r.Text == "slanted").Italic && sp[1].Runs.Single(r => r.Text == "under").Underline && sp[1].Runs.Single(r => r.Text == "heavy").Bold && sp[1].Runs.Single(r => r.Text == "typed").Mono,
       "headings, bold, slanted and underlined words are kept as such; spaces and line ends in the HTML are closed up; the HTML's spellings of characters are turned into the characters");
    Ok(Shown(sp[2]) == "Line one\nLine two\nLine three" && Shown(sp[3]) == "Deep" && sp.Count(p => Shown(p).Trim().Length == 0) == 0,
       "a line break stays a line break inside its paragraph, and paragraphs with nothing in them are dropped");
    Ok(Shown(sp[4]) == "\u2022 First" && Shown(sp[5]) == "\u2022 Second" && Shown(sp[6]) == "\u2022 Third" && Shown(sp[7]) == "1. Inner one" && Shown(sp[8]) == "2. Inner two" && sp[4].Indent == 1 && sp[7].Indent == 2
       && Shown(sp[9]) == "Quoted" && sp[9].Indent == 1 && Shown(sp[10]) == "twice" && sp[10].Indent == 2 && styled.Blocks.OfType<MailRule>().Count() == 1,
       "lists keep their bullets and numbers, a quotation is set in (twice for a quotation inside a quotation), and a ruled line stays a line");
    Ok(Shown(sp[11]) == "  kept   as\n  typed" && sp[11].Runs.All(r => r.Mono), "text set as typed keeps its spaces and line ends");
    Ok(Shown(sp[12]) == "See the photos <https://example.org/photos?id=1&x=2>, https://example.org/, alex.sample@example.org, top and write to us <mailto:office@example.net>."
       && Shown(sp[13]) == "3 < 4 and a tag-like word",
       "where a link leads is written out after its words, unless the words already say it; nothing on the page is a link that can be followed");
    var tables = MailHtml.FromHtml("""
        <table><tr><th>Date</th><th>What</th></tr><tr><td>27 Nov</td><td>Lock <b>broke</b><br>again</td></tr><tr><td>1 Dec</td></tr></table>
        <table><tr><td><table><tr><td>Layout A</td><td>Layout B</td></tr><tr><td>Layout C</td><td>Layout D</td></tr></table></td></tr></table>
        <table><tr><td><p>Only one cell</p></td></tr></table><table><tr><td>Picture cell <img src="cid:logo@invented.example"></td><td>x</td></tr><tr><td>y</td><td>z</td></tr></table>
        <table><tr><td>Never closed<td>anywhere
        """, held);
    var grid = tables.Blocks.OfType<MailTable>().ToList();
    Ok(grid.Count == 1 && grid[0].Rows.Count == 3 && grid[0].Rows[0].Count == 2 && grid[0].Rows[2].Count == 1 && grid[0].Rows[0][0].Single().Bold
       && string.Concat(grid[0].Rows[1][1].Select(r => r.Text)) == "Lock broke\nagain" && grid[0].Rows[1][1].Single(r => r.Text.StartsWith("broke")).Bold,
       "a simple table of text stays a table, with its rows, cells and bold headings");
    Ok(Paragraphs(tables).Select(Shown).SequenceEqual(new[] { "Layout A", "Layout B", "Layout C", "Layout D", "Only one cell", "Picture cell", "x", "y", "z", "Never closed", "anywhere" }) && tables.PicturesShown == 1,
       "a table used only to arrange the page (inside another, with one cell, or holding a picture) is read out cell by cell, in order, and a table that is never closed loses nothing");
    var hidden = MailHtml.FromHtml("<p>Seen</p><div style=\"display: none; max-height:0\">Preheader <b>words</b><img src=\"https://example.org/open.gif\"></div><span style='mso-hide:all'>x</span><p hidden>y</p><p style=\"visibility:hidden\">z</p><p>Seen too</p>", held);
    Ok(Paragraphs(hidden).Select(Shown).SequenceEqual(new[] { "Seen", "Seen too" }) && hidden.HiddenPassages == 4 && hidden.PicturesNotShown.Count == 0,
       "a passage the email marks as not to be displayed is left out, as a mail program leaves it out, and counted for the log");
    var broken = MailHtml.FromHtml("Loose words <b>bold never closed <p title=\"a > b\" class=x>Second</i></span></p> &amp <i\n>slanted</I> <p>end<", held);
    Ok(Paragraphs(broken).Select(Shown).SequenceEqual(new[] { "Loose words bold never closed", "Second", "&amp slanted", "end<" }) && Paragraphs(broken)[1].Runs[0].Bold,
       "HTML that is not as it should be (tags never closed, closed twice, a '>' inside a quoted value, a stray '<') is still read through to the end");
    var deepHtml = MailHtml.FromHtml(string.Concat(Enumerable.Repeat("<div><table><tr><td>", 3000)) + "bottom" + string.Concat(Enumerable.Repeat("<b>", 3000)) + "words", held);
    Ok(Words(deepHtml).Contains("bottom") && Words(deepHtml).Contains("words") && MailHtml.FromHtml("", held).Blocks.Count == 0 && MailHtml.FromHtml("<<<>>><!-- <!", held).Blocks.Count <= 1,
       "absurdly deep nesting, an empty body, and a body of stray marks do no harm");
    var fromText = MailHtml.FromText("Dear agent,\r\n\r\nThe door <b>still</b> does not lock.\r\nIt has been a week.\r\n\r\n\r\n  \r\nAlex\u0007\u200B\u00AD Sample\r\n");
    Ok(Paragraphs(fromText).Select(Shown).SequenceEqual(new[] { "Dear agent,", "The door <b>still</b> does not lock.\nIt has been a week.", "Alex Sample" }),
       "a plain-text body becomes a paragraph for each run of lines, with its line breaks kept, its marks left exactly as typed, and characters that cannot be drawn removed");

    // Times.
    var sydney = MailTime.Resolve("Australia/Sydney", "given with --timezone");
    var summer = new DateTimeOffset(2026, 12, 4, 5, 39, 30, TimeSpan.Zero);
    var winter = new DateTimeOffset(2026, 6, 4, 14, 5, 0, TimeSpan.Zero);
    Ok(MailTime.InZone(summer, sydney.Zone) == "4 December 2026, 4:39 pm (UTC+11:00)" && MailTime.InZone(winter, sydney.Zone) == "5 June 2026, 12:05 am (UTC+10:00)" && sydney.Name == "Australia/Sydney" && sydney.ChosenBy == "given with --timezone",
       "a sent time is shown in the chosen zone with its offset, daylight saving included: 05:39 UTC on 4 December is 4:39 pm in Sydney, and a June time falls on the next day at UTC+10:00");
    Ok(MailTime.InZone(summer, MailTime.Resolve("+08:00").Zone) == "4 December 2026, 1:39 pm (UTC+08:00)" && MailTime.InZone(summer, MailTime.Resolve("UTC-3:30").Zone) == "4 December 2026, 2:09 am (UTC-03:30)"
       && MailTime.InZone(summer, MailTime.Resolve("utc").Zone) == "4 December 2026, 5:39 am (UTC+00:00)" && MailTime.InZone(summer, MailTime.Resolve("+1030").Zone) == "4 December 2026, 4:09 pm (UTC+10:30)"
       && MailTime.InZone(summer, MailTime.Resolve("Australia/Perth").Zone) == "4 December 2026, 1:39 pm (UTC+08:00)" && MailTime.Resolve("+08:00").Name.Contains("fixed offset"),
       "a zone can be given as an offset, as UTC, or as a place; a fixed offset is named as one in the log");
    Ok(MailTime.Resolve("").Zone.Equals(TimeZoneInfo.Local) && MailTime.Resolve(null).ChosenBy == "this computer's time zone" && MailTime.Resolve(" computer ").Zone.Equals(TimeZoneInfo.Local)
       && MailTime.Clock(new DateTimeOffset(2026, 1, 9, 0, 5, 0, TimeSpan.Zero)) == "9 January 2026, 12:05 am" && MailTime.Clock(new DateTimeOffset(2026, 1, 9, 12, 0, 0, TimeSpan.Zero)) == "9 January 2026, 12:00 pm",
       "with no zone given the computer's own is used and named as such; midnight and midday are written as 12 am and 12 pm");
    string BadZone(string z) { try { MailTime.Resolve(z); return ""; } catch (ToolException e) { return e.Message; } }
    Ok(BadZone("Sydney time").Contains("is not one this program knows") && BadZone("+25:00").Contains("not one this program knows") && BadZone("+10:75").Length > 0, "a zone the program does not know is refused with a message saying what it accepts");

    // The page.
    var letter = new Mail { Subject = "Repair to the\r\n front door", From = "Alex Sample <alex.sample@example.org>", To = "Example Property Agents <office@example.net>", Cc = "records@example.org",
        Sent = new DateTimeOffset(2026, 12, 4, 5, 39, 30, TimeSpan.Zero), SentHasZone = true, SentRaw = "Fri, 4 Dec 2026 05:39:30 +0000" };
    var bodyOf = MailHtml.FromText("The door still does not lock.");
    var page = MailLayout.Build(letter, sydney, new[] { held[1] }, new[] { "Quote.pdf" }, bodyOf, false);
    var lines = page.Blocks.OfType<MailParagraph>().Select(Shown).ToList();
    int sentAt = lines.IndexOf("Sent: 4 December 2026, 4:39 pm (UTC+11:00)");
    Ok(lines[0] == "Repair to the front door" && page.Blocks.OfType<MailParagraph>().First().Heading == 1 && lines[1] == "From: Alex Sample <alex.sample@example.org>" && lines[2] == "To: Example Property Agents <office@example.net>"
       && lines[3] == "Cc: records@example.org" && !lines.Any(l => l.StartsWith("Bcc:")) && lines.Contains("Subject: Repair to the front door") && lines.Contains("Attachments (1):\n1. Quote.pdf (13 bytes)")
       && lines[^1] == "The door still does not lock." && page.Blocks.OfType<MailRule>().Count() == 1 && page.Title == "Repair to the front door",
       "an email's page opens with its subject, who it is from and to, and what was attached, then a line, then the body");
    Ok(sentAt > 0 && lines[sentAt + 1] == "As recorded in the email: Fri, 4 Dec 2026 05:39:30 +0000",
       "the Sent line shows the time in the chosen zone, with its offset, and the Date header exactly as recorded is on the line beneath");
    var unzoned = MailLayout.Build(new Mail { Subject = "", Sent = new DateTimeOffset(2026, 12, 4, 9, 15, 0, TimeSpan.Zero), SentHasZone = false, SentRaw = "Fri, 4 Dec 2026 09:15:00" }, sydney, Array.Empty<MailAttachment>(), Array.Empty<string>(), new MailBody(), true)
        .Blocks.OfType<MailParagraph>().Select(Shown).ToList();
    var stored = MailLayout.Build(new Mail { Subject = "x", Sent = summer, SentHasZone = true, SentRaw = "" }, sydney, Array.Empty<MailAttachment>(), Array.Empty<string>(), bodyOf, false).Blocks.OfType<MailParagraph>().Select(Shown).ToList();
    var undated = MailLayout.Build(new Mail { Subject = "x", SentRaw = "some time last week" }, sydney, Array.Empty<MailAttachment>(), Array.Empty<string>(), bodyOf, false).Blocks.OfType<MailParagraph>().Select(Shown).ToList();
    Ok(unzoned[0] == "(no subject)" && unzoned.Contains("Sent: 4 December 2026, 9:15 am (the email does not record a time zone, so the time is shown as written)") && unzoned.Contains("As recorded in the email: Fri, 4 Dec 2026 09:15:00")
       && unzoned.Contains("Attachments: none") && unzoned[^1] == "[The email has no body.]"
       && stored.Contains("Sent: 4 December 2026, 4:39 pm (UTC+11:00)") && stored.Contains("As recorded in the file: 4 December 2026, 5:39 am (UTC+00:00)")
       && undated.Contains("Sent: not recorded in a form this program can read") && undated.Contains("As recorded in the email: some time last week"),
       "a time with no zone is shown as written and not moved; a time taken from Outlook's own record shows that record beneath; a date that cannot be read is shown as recorded and not guessed");
    var scripts = MailLayout.Build(new Mail { Subject = "\u05E9\u05DC\u05D5\u05DD" }, sydney, Array.Empty<MailAttachment>(), Array.Empty<string>(), MailHtml.FromText("\u0E2A\u0E27\u0E31\u0E2A\u0E14\u0E35 \U0001F600"), false);
    Ok(scripts.Notes.Count(n => n.StartsWith("CHECK THIS FILE")) == 2 && scripts.Notes.Any(n => n.Contains("right to left")) && scripts.Notes.Any(n => n.Contains("combine")) && page.Notes.Count == 0,
       "an email in a script this program cannot set out properly (right to left, or with combining letters) is marked to be checked");
    Ok(scripts.Notes.Count == 3 && scripts.Notes.Single(n => !n.StartsWith("CHECK THIS FILE")).StartsWith("The email has emoji. Each is drawn in one colour"),
       "an emoji that can be drawn is not marked to be checked: the log says only that emoji are drawn in one colour");

    // The check that nothing was dropped.
    var given = page.Blocks;
    var asDrawn = MailLayout.Text(given).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
    var good = MailLayout.Check(given, asDrawn);
    var split = MailLayout.Check(given, asDrawn.SelectMany(w => w.Length > 3 ? new[] { w[..2] + "\u200B", w[2..] + " \n" } : new[] { w }));
    var dropped = MailLayout.Check(given, asDrawn.Where(w => w != "lock."));
    var changed = MailLayout.Check(given, asDrawn.Select(w => w == "Alex" ? "A\uFFFDex" : w));
    var extra = MailLayout.Check(given, asDrawn.Append("Page 1"));
    var cut = MailLayout.Check(given, asDrawn.Take(10));
    Ok(good.Passed && good.Words == asDrawn.Count && good.Characters == string.Concat(asDrawn).Length && split.Passed,
       "the text check passes when every letter given to the page is read back in order, however the PDF divides the words into pieces or lines");
    Ok(!dropped.Passed && dropped.Problem.Contains("stops early") && !changed.Passed && changed.Problem.Contains("differs after") && changed.Problem.Contains("A\uFFFDex") && !extra.Passed && extra.Problem.Contains("more text") && !cut.Passed,
       "the text check fails, saying where, when a word is dropped, a letter cannot be accounted for, text is added, or the page is cut short");
}
// ------------------------------------------------------------------ converting emails
Console.WriteLine("--- converting emails ---");
{
    var engine = new FakeEngine();
    string dir = Path.Combine(root, "convert emails");
    Directory.CreateDirectory(dir);
    byte[] logo = { 0x89, 0x50, 0x4E, 0x47, 4, 5, 6 }, quote = System.Text.Encoding.ASCII.GetBytes("%PDF invented quote"), onDisk = { 0x89, 0x50, 0x4E, 0x47, 77, 77, 77, 77 };
    string diskPicture = Path.Combine(dir, "on disk.png");
    File.WriteAllBytes(diskPicture, onDisk);
    string B64(byte[] b) => Convert.ToBase64String(b);
    string html = $"""
        <html><head><style>@import url(https://example.org/STYLE.css);</style><script src="https://example.org/EXTERNAL.js"></script></head><body>
        <p>The front door still does not lock.</p><script>SCRIPT-TEXT</script><iframe src="https://example.org/FRAME">FRAME-TEXT</iframe>
        <p><img src="cid:logo@invented.example"><img src="https://example.org/track.gif"><img src="{diskPicture}"><img src="file:///{diskPicture.Replace('\\', '/')}"><img src="\\fileserver\share\x.png"></p>
        <p>Alex Sample</p></body></html>
        """;
    string Part(string headers, string body) => "--mix\r\n" + headers + "\r\n\r\n" + body + "\r\n";
    File.WriteAllText(Path.Combine(dir, "1 Door repair.eml"), string.Join("\r\n",
        "From: Alex Sample <alex.sample@example.org>", "To: Example Property Agents <office@example.net>", "Subject: Repair to the front door", "Date: Fri, 4 Dec 2026 09:15:00 +0800",
        "MIME-Version: 1.0", "Content-Type: multipart/mixed; boundary=\"mix\"", "", "")
        + Part("Content-Type: text/html; charset=utf-8\r\nContent-Transfer-Encoding: base64", B64(System.Text.Encoding.UTF8.GetBytes(html)))
        + Part("Content-Type: image/png\r\nContent-ID: <logo@invented.example>\r\nContent-Disposition: inline; filename=logo.png\r\nContent-Transfer-Encoding: base64", B64(logo))
        + Part("Content-Type: application/pdf\r\nContent-Disposition: attachment; filename=\"..\\\\..\\\\Quote: locksmith.pdf\"\r\nContent-Transfer-Encoding: base64", B64(quote))
        + Part("Content-Type: text/plain\r\nContent-Disposition: attachment; filename=\"notes.txt\"", "First notes.")
        + Part("Content-Type: text/plain\r\nContent-Disposition: attachment; filename=\"notes.txt\"", "Second notes.")
        + "--mix--\r\n");
    File.WriteAllBytes(Path.Combine(dir, "2 Reply from the agent.msg"), new MsgMaker().Text(0x0037, "Re: Repair to the front door").Text(0x0C1A, "Maria Example").Text(0x0C1E, "SMTP").Text(0x0C1F, "maria@example.net")
        .Text(0x1000, "Dear Alex,\r\n\r\nWe will send a locksmith on Monday.\r\n\r\nMaria").Text(0x007D, "Date: Thu, 3 Dec 2026 17:05:00 +1100\r\nSubject: Re: Repair to the front door\r\n")
        .Recipient(1, "Alex Sample", "alex.sample@example.org").Build());
    MakeLetter(Path.Combine(dir, "3 Letter.docx"));
    var before = Hashes(dir);
    var when = new DateTime(2026, 12, 4, 9, 30, 0);
    var mail = new FakeMail();
    var res = Converter.Run(new[] { dir }, engine, new ConvertOptions(TimeZone: "Australia/Sydney"), when, mail);
    string outDir = Path.Combine(dir, "Converted to PDF 2026-12-04 0930"), log = string.Join("\n", res.Log);
    string attDir = Path.Combine(outDir, "1 Door repair (from eml) - attachments");
    Ok(res.ExitCode == 1 && File.Exists(Path.Combine(outDir, "1 Door repair (from eml).pdf")) && File.Exists(Path.Combine(outDir, "2 Reply from the agent (from msg).pdf")) && !Directory.GetFiles(outDir).Any(f => f.Contains("3 Letter"))
       && log.Contains("Converted: 2.  Not converted: 1.") && log.Contains("3 Letter.docx\n  NOT CONVERTED: " + Converter.WordAdvice) && mail.Titles.SequenceEqual(new[] { "Repair to the front door", "Re: Repair to the front door" }),
       "emails (.eml and .msg) in a folder are converted, each PDF named for where it came from; a Word document among them is named as not converted, and nothing is made of it");
    Ok(before.SequenceEqual(Hashes(dir)) && log.Contains("source fingerprint (SHA-256): " + before[Path.Combine(dir, "1 Door repair.eml")])
       && log.Contains("-> 1 Door repair (from eml).pdf (1 page(s))  " + Builder.Sha256(Path.Combine(outDir, "1 Door repair (from eml).pdf"))),
       "no email was changed, and the log records each one's fingerprint and its PDF's");
    Ok(log.Contains("Pictures drawn: 1, each from bytes inside the email.")
       && log.Contains("Pictures not shown: 4 (1 at a web address, 1 on a network share, 2 in a file on a computer). Nothing was fetched or opened."),
       "the log counts the pictures left out, by where the email keeps them: at a web address, in a file on a computer (by path and by file://), and on a network share");
    Ok(mail.Offered.Count == 1 && mail.Offered[0].SequenceEqual(logo) && mail.Pages[0].OfType<MailPicture>().Single().Data.SequenceEqual(logo) && File.Exists(diskPicture),
       "the only picture offered for drawing was the one inside the email: the picture really on this disk, which the email points to twice, was not read");
    string pageText = MailLayout.Text(mail.Pages[0]);
    Ok(!pageText.Contains("SCRIPT-TEXT") && !pageText.Contains("FRAME-TEXT") && !pageText.Contains("example.org/") && pageText.Contains("The front door still does not lock."),
       "nothing of the email's script, style sheet or frame reaches the page");
    int sentLine = mail.Lines(0).IndexOf("Sent: 4 December 2026, 12:15 pm (UTC+11:00)");
    Ok(sentLine > 0 && mail.Lines(0)[sentLine + 1] == "As recorded in the email: Fri, 4 Dec 2026 09:15:00 +0800" && mail.Lines(1).Contains("Sent: 3 December 2026, 5:05 pm (UTC+11:00)")
       && log.Contains("Where an email records a time zone, its sent time is shown in the time zone 'Australia/Sydney' (given with --timezone; UTC+10:00, and UTC+11:00 during daylight saving), with the time as the email records it beneath."),
       "the Sent line shows the time in the chosen zone with the Date header as recorded beneath it, and the log names the zone and who chose it");
    Ok(Directory.GetFiles(attDir).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(new[] { "Quote- locksmith.pdf", "notes (2).txt", "notes.txt" })
       && File.ReadAllBytes(Path.Combine(attDir, "Quote- locksmith.pdf")).SequenceEqual(quote) && File.ReadAllText(Path.Combine(attDir, "notes (2).txt")).Trim() == "Second notes."
       && Directory.GetDirectories(outDir).Length == 1 && Directory.GetFiles(outDir).Length == 3 && Directory.GetFileSystemEntries(dir).Length == before.Count + 1,
       "attachments are saved as they are in a folder beside the PDF, under names made safe, with nothing written anywhere else; the picture drawn in the body is not among them");
    Ok(log.Contains("Attachments, saved as they are (not converted) in '1 Door repair (from eml) - attachments':")
       && log.Contains($"1. Quote- locksmith.pdf  (19 bytes)  {Builder.Sha256(Path.Combine(attDir, "Quote- locksmith.pdf"))}  [named '..\\..\\Quote: locksmith.pdf' in the email]")
       && log.Contains("3. notes (2).txt") && log.Contains("[named 'notes.txt' in the email]") && log.Contains("Attachments: none.")
       && mail.Lines(0).Any(l => l.StartsWith("Attachments (3):\n1. Quote- locksmith.pdf (19 bytes)\n2. notes.txt")),
       "the log lists each attachment with its size, its fingerprint, and its name in the email where that differs; the page lists them too");
    Ok(System.Text.RegularExpressions.Regex.Matches(log, "Text check: all [0-9,]+ words given to the page \\([0-9,]+ characters\\) were read back from the finished PDF, in order\\.").Count == 2
       && log.Contains("The page was drawn from the email's HTML body.") && log.Contains("The page was drawn from the email's plain-text body."),
       "the log records, for each email, which body the page was drawn from and that every word given to the page was read back from the PDF");

    // An email kept inside an Outlook message is named, on the page and in the log, and not taken out.
    string nested = Path.Combine(root, "email inside an email");
    Directory.CreateDirectory(nested);
    var kept = new MsgMaker().Text(0x0037, "Earlier: the bond").Text(0x1000, "Earlier words.").Attachment("Receipt.pdf", quote, "application/pdf");
    File.WriteAllBytes(Path.Combine(nested, "Forwarded.msg"), new MsgMaker().Text(0x0037, "Forwarding the earlier email").Text(0x1000, "See attached.").AttachedMessage("Earlier: the bond", kept).Attachment("Lease.pdf", quote, "application/pdf").Build());
    File.WriteAllBytes(Path.Combine(nested, "Only an email inside.msg"), new MsgMaker().Text(0x0037, "Nothing else attached").Text(0x1000, "See attached.").AttachedMessage("Earlier: the bond", kept).Build());
    var nestedMail = new FakeMail();
    var nestedRes = Converter.Run(new[] { nested }, engine, new ConvertOptions(TimeZone: "UTC"), when, nestedMail);
    string nestedLog = string.Join("\n", nestedRes.Log), nestedOut = nestedRes.OutputFolder!;
    Ok(nestedRes.ExitCode == 0 && nestedMail.Lines(0).Contains("Attachments (2):\n1. Lease.pdf (19 bytes)\n2. Earlier: the bond (an attached email, not extracted: it is in the original email only)")
       && nestedMail.Lines(1).Contains("Attachments (1):\n1. Earlier: the bond (an attached email, not extracted: it is in the original email only)"),
       "the page lists an email attached to the email by name, as an attached email that was not extracted");
    Ok(System.Text.RegularExpressions.Regex.Matches(nestedLog, "Attachment 'Earlier: the bond': CHECK THIS FILE: an email attached to this email\\..* It was not extracted or saved\\. To get it, open the original email in Outlook\\.").Count == 2
       && nestedLog.Contains("Attachments: none was saved. The notes below say why.") && !nestedLog.Contains("Receipt.pdf"),
       "the log names the attached email as not extracted and says to open the original in Outlook to get it");
    Ok(Directory.GetFiles(nestedOut, "*", SearchOption.AllDirectories).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)
           .SequenceEqual(new[] { "Conversion log.txt", "Forwarded (from msg).pdf", "Lease.pdf", "Only an email inside (from msg).pdf" })
       && Directory.GetDirectories(nestedOut).Select(Path.GetFileName).SequenceEqual(new[] { "Forwarded (from msg) - attachments" })
       && Directory.GetFiles(root, "*.msg", SearchOption.AllDirectories).All(f => !f.StartsWith(nestedOut)),
       "nothing of the attached email is written out: no .msg file is made, and an email with only an attached email gets no attachments folder");

    var lossy = Converter.Run(new[] { Path.Combine(dir, "1 Door repair.eml") }, engine, new ConvertOptions(TimeZone: "+08:00"), when.AddMinutes(1), new FakeMail { Drop = "lock." });
    string lossyLog = string.Join("\n", lossy.Log);
    Ok(lossyLog.Contains("  NOT CONVERTED: the text check failed") && lossy.ExitCode == 1 && lossy.OutputFolder == null && !lossyLog.Contains("Text check: all")
       && lossyLog.Contains("the email has 'rontdoorstilldoesnotlock.") && lossyLog.Contains("time zone 'UTC+08:00 (a fixed offset, with no daylight saving)'"),
       "a PDF that does not give back every word is not handed over: the file is listed as not converted, and the log says where the text differs");
    var none = Converter.Run(new[] { Path.Combine(dir, "1 Door repair.eml") }, engine, new ConvertOptions(TimeZone: "UTC"), when.AddMinutes(2), new FakeMail { Draws = false });
    string noneLog = string.Join("\n", none.Log);
    Ok(noneLog.Contains("CHECK THIS FILE: 1 picture(s) inside the email are of a kind this program cannot draw") && Directory.GetFiles(Path.Combine(none.OutputFolder!, "1 Door repair (from eml) - attachments")).Length == 4,
       "a picture inside the email that cannot be drawn is saved with the attachments, and the log says to check");
    int mailFolders = Directory.GetDirectories(dir).Length, mailFiles = Besides(dir);
    var partWay = Converter.Run(new[] { Path.Combine(dir, "1 Door repair.eml") }, engine, new ConvertOptions(WorkRoot: Path.Combine(root, "mail work")), when.AddMinutes(3), new FakeMail { FailPartWay = true });
    Ok(partWay.ExitCode == 1 && string.Join("\n", partWay.Log).Contains("NOT CONVERTED: the email's page could not be drawn (test).") && !Directory.Exists(Path.Combine(root, "mail work"))
       && LoneLog(partWay, dir) && Directory.GetDirectories(dir).Length == mailFolders && Besides(dir) == mailFiles,
       "an email that fails part-way leaves no half-made PDF, no attachments, no folder, and no working files behind: only the log, as one file beside the sources");
    Ok(string.Join("\n", Converter.Run(new[] { Path.Combine(dir, "1 Door repair.eml") }, engine, now: when.AddMinutes(4)).Log).Contains("emails can be turned into PDFs only by the Windows program")
       && string.Join("\n", Converter.Run(new[] { Path.Combine(dir, "2 Reply from the agent.msg") }, engine, now: when.AddMinutes(5), mail: new FakeMail()).Log).Contains("(this computer's time zone; UTC"),
       "without the Windows program to draw the page the message says so plainly; with no zone chosen, the log says the computer's own was used");
    string notMail = Path.Combine(root, "not an email");
    Directory.CreateDirectory(notMail);
    File.WriteAllText(Path.Combine(notMail, "Empty.eml"), "");
    File.WriteAllBytes(Path.Combine(notMail, "Not a message.msg"), new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 });
    var bad = Converter.Run(new[] { notMail }, engine, now: when, mail: new FakeMail());
    Ok(bad.ExitCode == 1 && string.Join("\n", bad.Log).Contains("Converted: 0.  Not converted: 2.") && !string.Join("\n", bad.Log).Contains("unexpected"), "a file that is an email in name only is refused with a plain message");

    // The command line, dragging, and the service's defaults.
    string prog = Path.Combine(root, "program folder for emails");
    Directory.CreateDirectory(prog);
    Cli.Run(new[] { "setup" }, engine, new StringWriter(), null, prog);
    var made = XlsxReader.Read(Path.Combine(prog, ServiceDefaults.FileName))["Defaults"];
    Ok(made.Any(r => Text.S(r[0]) == "Time zone" && Text.S(r[1]) == "") && !ServiceDefaults.Load(prog)!.Values.ContainsKey("Time zone") && ServiceDefaults.Load(prog)!.Warnings.Count == 0,
       "the defaults spreadsheet has a 'Time zone' row, left empty so that each computer's own zone is used");
    File.Delete(Path.Combine(prog, ServiceDefaults.FileName));
    XlsxWriter.Write(Path.Combine(prog, ServiceDefaults.FileName), new[] { new XlsxWriter.Sheet("Defaults", new List<IReadOnlyList<object?>> { new object?[] { "Setting", "Value" }, new object?[] { "Time zone", "Australia/Perth" } }) });
    string one = Path.Combine(dir, "2 Reply from the agent.msg");
    var sw = new StringWriter();
    string opened = "";
    var dragged = new FakeMail();
    int code = Cli.Run(new[] { one }, engine, sw, f => opened = f, prog, dragged);
    Ok(code == 0 && Directory.GetFiles(opened, "2 Reply from the agent (from msg).pdf").Length == 1 && sw.ToString().Contains("time zone 'Australia/Perth' (set in your service's defaults spreadsheet; UTC+08:00)")
       && dragged.Lines(0).Contains("Sent: 3 December 2026, 2:05 pm (UTC+08:00)") && dragged.Lines(0).Contains("As recorded in the email: Thu, 3 Dec 2026 17:05:00 +1100"),
       "dragging an email converts it, with its sent time in the zone set in the service's defaults spreadsheet");
    sw = new StringWriter();
    var typed = new FakeMail();
    code = Cli.Run(new[] { "convert", one, "--timezone", "+10:30" }, engine, sw, null, prog, typed);
    var typed2 = new FakeMail();
    int code2 = Cli.Run(new[] { "convert", "--TimeZone=utc", one }, engine, new StringWriter(), null, prog, typed2);
    Ok(code == 0 && sw.ToString().Contains("(given with --timezone; UTC") && typed.Lines(0).Contains("Sent: 3 December 2026, 4:35 pm (UTC+10:30)") && code2 == 0 && typed2.Lines(0).Contains("Sent: 3 December 2026, 6:05 am (UTC+00:00)"),
       "'convert --timezone' takes the place of the zone in the defaults spreadsheet");
    sw = new StringWriter();
    Cli.Run(new[] { "convert" }, engine, sw, null, prog, new FakeMail());
    Ok(sw.ToString().Contains("--timezone \"+10:00\"") && sw.ToString().Contains("a place such as \"Australia/Perth\"") && MailTime.Resolve("+10:00").Name.StartsWith("UTC+10:00"),
       "the usage text shown when 'convert' is given nothing to convert names '--timezone' and the forms it takes");
    sw = new StringWriter();
    code = Cli.Run(new[] { "convert", one, "--timezone", "Sydney time" }, engine, sw, null, prog, new FakeMail());
    Ok(code != 0 && sw.ToString().Contains("'Sydney time'") && sw.ToString().Contains("is not one this program knows") && !sw.ToString().Contains("Converted:"),
       "a time zone the program does not know stops the run before anything is converted, with a message saying what it accepts");
    string mixed = Path.Combine(root, "folder with an email");
    Directory.CreateDirectory(mixed);
    File.Copy(one, Path.Combine(mixed, "Reply.msg"));
    File.WriteAllText(Path.Combine(mixed, "1 Lease.pdf"), "pages: 595x842");
    sw = new StringWriter();
    code = Cli.Run(new[] { mixed }, engine, sw, null, null, new FakeMail());
    Ok(code == 0 && File.Exists(Path.Combine(mixed, "Bundle list.xlsx")) && sw.ToString().Contains("  Reply.msg") && Directory.GetFiles(mixed).Length == 3 && Directory.GetDirectories(mixed).Length <= 1,
       "dragging a folder converts no email: it makes the list and names the email as needing to be converted first");
}
Console.WriteLine("--- an email whose HTML is cut short ---");
{
    string dir = Path.Combine(root, "emails cut short");
    Directory.CreateDirectory(dir);
    byte[] logo = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
    string cutHtml = "<html><body><p>First paragraph.</p><img src=\"cid:logo@invented.example\"><script>var x = 1; <p>Second paragraph.</p><p>Third paragraph.</p></body></html>";
    string plain = "First paragraph.\r\n\r\nSecond paragraph.\r\n\r\nThird paragraph.";
    string Eml(string name, bool withPlain)
    {
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, string.Join("\r\n",
            "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: Three paragraphs", "Date: Fri, 4 Dec 2026 09:15:00 +0800", "MIME-Version: 1.0",
            "Content-Type: multipart/related; boundary=\"rel\"", "", "--rel", "Content-Type: multipart/alternative; boundary=\"alt\"", "")
            + (withPlain ? "\r\n--alt\r\nContent-Type: text/plain; charset=utf-8\r\n\r\n" + plain + "\r\n" : "\r\n")
            + "--alt\r\nContent-Type: text/html; charset=utf-8\r\n\r\n" + cutHtml + "\r\n--alt--\r\n"
            + "--rel\r\nContent-Type: image/png\r\nContent-ID: <logo@invented.example>\r\nContent-Disposition: inline; filename=logo.png\r\nContent-Transfer-Encoding: base64\r\n\r\n" + Convert.ToBase64String(logo) + "\r\n--rel--\r\n");
        return path;
    }
    var engine = new FakeEngine();
    var when = new DateTime(2026, 12, 4, 11, 0, 0);
    var both = new FakeMail();
    var bothRes = Converter.Run(new[] { Eml("Both versions.eml", true) }, engine, new ConvertOptions(TimeZone: "UTC"), when, both);
    string bothLog = string.Join("\n", bothRes.Log);
    Ok(both.Lines(0).TakeLast(3).SequenceEqual(new[] { "First paragraph.", "Second paragraph.", "Third paragraph." }) && !MailLayout.Text(both.Pages[0]).Contains("var x") && !both.Pages[0].OfType<MailPicture>().Any(),
       "an email whose HTML is cut short by a script that never ends, and which has a plain-text version, is drawn from the plain text in full");
    Ok(bothLog.Contains("The page was drawn from the email's plain-text body.") && bothLog.Contains("CHECK THIS FILE: the email's HTML opens a 'script' element and never closes it")
       && bothLog.Contains("The page was drawn from the email's plain-text version instead, in full.") && !bothLog.Contains("was left out of the page") && bothLog.Contains("Text check: all")
       && File.ReadAllBytes(Path.Combine(bothRes.OutputFolder!, "Both versions (from eml) - attachments", "logo.png")).SequenceEqual(logo),
       "the log says the plain-text version was used and why, and the picture the HTML would have shown is saved with the attachments");
    var only = new FakeMail();
    string onlyLog = string.Join("\n", Converter.Run(new[] { Eml("HTML only.eml", false) }, engine, new ConvertOptions(TimeZone: "UTC"), when.AddMinutes(1), only).Log);
    Ok(only.Lines(0)[^1] == "First paragraph." && only.Pages[0].OfType<MailPicture>().Count() == 1 && onlyLog.Contains("The page was drawn from the email's HTML body.")
       && onlyLog.Contains("CHECK THIS FILE: the email's HTML opens a 'script' element and never closes it, so what follows it could not be told apart from it. What follows was left out of the page."),
       "with no plain-text version there is nothing to fall back to: the page shows what came before the script, and the log says the rest was left out");
}
Console.WriteLine("--- a moving picture in an email ---");
{
    string dir = Path.Combine(root, "emails with a moving picture");
    Directory.CreateDirectory(dir);
    byte[] moving = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
    string written = "data:image/png;base64," + Convert.ToBase64String(moving);
    string path = Path.Combine(dir, "Moving.eml");
    File.WriteAllText(path, string.Join("\r\n",
        "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: The door, opening and closing", "Date: Fri, 4 Dec 2026 09:15:00 +0800", "MIME-Version: 1.0",
        "Content-Type: multipart/related; boundary=\"rel\"", "", "--rel", "Content-Type: text/html; charset=utf-8", "",
        "<p>Watch the door.</p><img src=\"cid:door@invented.example\"><img src=\"" + written + "\">", "--rel",
        "Content-Type: image/gif", "Content-ID: <door@invented.example>", "Content-Disposition: inline; filename=door.gif", "Content-Transfer-Encoding: base64", "", Convert.ToBase64String(moving), "--rel--", ""));
    var engine = new FakeEngine();
    var when = new DateTime(2026, 12, 4, 12, 0, 0);
    var still = new FakeMail();
    var stillRes = Converter.Run(new[] { path }, engine, new ConvertOptions(TimeZone: "UTC"), when, still);
    var moves = new FakeMail { Moving = true };
    var movesRes = Converter.Run(new[] { path }, engine, new ConvertOptions(TimeZone: "UTC"), when.AddMinutes(1), moves);
    string stillLog = string.Join("\n", stillRes.Log), movesLog = string.Join("\n", movesRes.Log);
    Ok(moves.Pages[0].OfType<MailPicture>().Count() == 2 && movesLog.Contains("Pictures drawn: 2, each from bytes inside the email.")
       && movesLog.Contains("Pictures of which only the first frame is drawn: 2 ('door.gif', a picture written into the body). Each holds more than one frame (a moving picture, say), and a page cannot move."),
       "a moving picture is drawn, and the log says that only its first frame is on the page, naming it");
    Ok(File.ReadAllBytes(Path.Combine(movesRes.OutputFolder!, "Moving (from eml) - attachments", "door.gif")).SequenceEqual(moving) && moves.Lines(0).Contains("Attachments (1):\n1. door.gif (70 bytes)"),
       "a moving picture that came as a part of the email is also saved whole with the attachments, and listed on the page");
    Ok(still.Pages[0].OfType<MailPicture>().Count() == 2 && !stillLog.Contains("only the first frame") && stillLog.Contains("Attachments: none.") && Directory.GetDirectories(stillRes.OutputFolder!).Length == 0,
       "a picture that does not move is drawn as before: no note, and it is not saved a second time as an attachment");
}
Console.WriteLine("--- an email's words: on the page, or named in the log ---");
{
    string dir = Path.Combine(root, "emails nothing dropped");
    Directory.CreateDirectory(dir);
    var engine = new FakeEngine();
    var when = new DateTime(2026, 12, 4, 15, 0, 0);
    int run = 0;
    const string promise = "I agree to pay $5,000.";
    // Converts an email whose only body is the HTML given, and gives back the words on its page and its log.
    (string Page, string Log, MailBody Body) Draw(string html)
    {
        string path = Path.Combine(dir, $"Email {++run}.eml");
        File.WriteAllText(path, string.Join("\r\n",
            "From: Alex Sample <alex.sample@example.org>", "To: sam.example@example.net", "Subject: The fence", "Date: Fri, 4 Dec 2026 09:15:00 +0800", "MIME-Version: 1.0",
            "Content-Type: text/html; charset=utf-8", "", html, ""));
        var mail = new FakeMail();
        var res = Converter.Run(new[] { path }, engine, new ConvertOptions(TimeZone: "UTC"), when.AddMinutes(run), mail);
        return (mail.Pages.Count == 0 ? "" : MailLayout.Text(mail.Pages[0]), string.Join("\n", res.Log), MailHtml.FromHtml(html, Array.Empty<MailAttachment>()));
    }
    string Letter(string middle) => "<html><body><p>Dear Sam,</p>" + middle + "<p>Regards, Alex</p></body></html>";
    // The rule: a sentence in the email is on the page, or the log marks the file and says something was left out.
    bool Kept((string Page, string Log, MailBody Body) d) => d.Page.Contains(promise);
    bool Marked((string Page, string Log, MailBody Body) d) => d.Log.Split('\n').Any(l => l.Contains("CHECK THIS FILE") && (l.Contains("left out") || l.Contains("not shown") || l.Contains("could not be")));

    var unnamed = Draw(Letter($"<p =\"\">{promise}</p>"));
    var unnamed2 = Draw(Letter($"<p = class=x>{promise}</p>"));
    Ok(Kept(unnamed) && Kept(unnamed2) && unnamed.Page.Contains("Regards, Alex"), "a sentence in an element with a nameless attribute is on the page");

    var manyTags = Draw(Letter(string.Concat(Enumerable.Repeat("<i></i>", 1_000_000)) + $"<p>{promise}</p>"));
    Ok(Kept(manyTags) && !Marked(manyTags) && manyTags.Body.CutShortBy == "", "an email with two million tags before its last sentence is read to its end: the sentence is on the page and nothing is marked");
    var tooManyTags = Draw(Letter(string.Concat(Enumerable.Repeat("<i></i>", 2_600_000)) + $"<p>{promise}</p>"));
    Ok(!Kept(tooManyTags) && Marked(tooManyTags) && tooManyTags.Body.CutShortBy.StartsWith("holds more elements than this program reads") && tooManyTags.Log.Contains("holds more elements than this program reads"),
       "one with more than that is cut short there: the sentence is not on the page, the body records why, and the log marks the file and says the rest was left out");

    var comment = Draw(Letter($"<!-- a note that never ends <p>{promise}</p>"));
    Ok(!Kept(comment) && Marked(comment) && comment.Log.Contains("opens a comment and never closes it"), "what follows a comment that never ends is not shown, as a mail program does not show it, and the log marks the file and says why");

    var openQuote = Draw(Letter($"<p title=\"a quotation mark left open>{promise}</p>"));
    Ok(!Kept(openQuote) && Marked(openQuote) && openQuote.Log.Contains("a quotation mark is left open"), "what follows an element whose opening is never finished (a quotation mark left open) is not shown, and the log marks the file and says why");
    var drawing = Draw(Letter($"<svg><text>{promise}</text></svg><object data=\"x\"><p>{promise}</p></object>"));
    Ok(Marked(drawing) && drawing.Log.Contains("'object': 1, 'svg': 1") && !Draw(Letter("<svg><circle r=\"4\"/></svg>")).Log.Contains("CHECK THIS FILE"),
       "words inside an element this program does not draw (a drawing, an embedded object) are named in the log, marked 'CHECK THIS FILE'; such an element without words raises nothing");
    foreach (var element in new[] { "button", "noscript", "textarea", "select", "option", "label", "legend", "summary" })
    {
        var d = Draw(Letter($"<{element}>{promise}</{element}>"));
        Ok(Kept(d) && !d.Log.Contains("CHECK THIS FILE"), $"words inside a '{element}' element are on the page, and nothing is marked");
    }
    var forOutlook = Draw(Letter($"<!--[if mso]><p>{promise}</p><![endif]-->"));
    Ok(!Kept(forOutlook) && Marked(forOutlook) && forOutlook.Body.ForOneProgramOnly == 1 && forOutlook.Log.Contains("for one mail program only"), "words meant for one mail program only (a conditional comment) are not on the page, and the log marks the file and says they were left out");
    var onlyAComment = Draw(Letter("<!-- an ordinary comment --><!--[if mso]><style>p { color: black }</style><![endif]-->"));
    Ok(!onlyAComment.Log.Contains("CHECK THIS FILE") && onlyAComment.Page.Contains("Regards, Alex"), "an ordinary comment, or a conditional one holding no words, raises nothing");

    var fontName = Draw(Letter($"<p style=\"font-family:'display:none'\">{promise}</p>"));
    var lastWins = Draw(Letter($"<p style=\"display:none; display:block\">{promise}</p>"));
    var otherName = Draw(Letter($"<p style=\"x-display:none; visibility:visible\">{promise}</p>"));
    Ok(Kept(fontName) && fontName.Body.HiddenPassages == 0, "a style that only mentions 'display:none' inside another value (a font's name) does not hide the words");
    Ok(Kept(lastWins) && lastWins.Body.HiddenPassages == 0 && Kept(otherName), "where a style sets 'display' twice the last setting counts, as in a mail program, and a property that merely ends in 'display' is not it");
    var hidden = Draw(Letter($"<p style=\"color:red; DISPLAY : none\">{promise}</p>"));
    var hidden2 = Draw(Letter($"<p style=\"display:block;display:none !important\">{promise}</p>"));
    Ok(!Kept(hidden) && hidden.Body.HiddenPassages == 1 && hidden.Body.HiddenWithWords == 1 && !Kept(hidden2) && hidden2.Body.HiddenWithWords == 1,
       "words the email really does mark as not to be displayed are still left out of the page, whichever way the style is written");
    Ok(hidden.Log.Split('\n').Count(l => l.StartsWith("  note: 1 passage(s) holding words are marked in the email as not to be displayed, and were left out of the page") && l.Contains("5 word(s): 'I', 'agree', 'to', 'pay', '5,000'.")) == 1
       && !hidden.Log.Contains("CHECK THIS FILE") && hidden2.Log.Contains("5 word(s): 'I', 'agree', 'to', 'pay', '5,000'.") && !hidden2.Log.Contains("CHECK THIS FILE"),
       "and the log says so in a plain note, once: how many passages, how many words, and the words themselves. A single hidden line of words does not mark the file for checking");

    // ---- The second review, finding F: six more ways a sentence was dropped with no note. Each has the reviewer's trigger and others beside it.
    // What a browser shows is the measure: where it shows the sentence, the page must hold it, and the words either side of it.
    bool Whole((string Page, string Log, MailBody Body) d) => Kept(d) && d.Page.Contains("Dear Sam,") && d.Page.Contains("Regards, Alex");
    void Each(string what, params (string Name, string Html)[] cases)
    {
        var lost = cases.Where(c => !Whole(Draw(c.Html))).Select(c => c.Name).ToList();
        Ok(lost.Count == 0, what + (lost.Count == 0 ? "" : " - lost in: " + string.Join("; ", lost)));
    }
    Each("a 'head' tag in the middle of the body does not take the words after it off the page: a browser ignores the stray tag and shows them",
        ("the reviewer's", Letter($"<head>{promise}</head>")),
        ("in capitals, with an attribute", Letter($"<HEAD class=\"x\"><p>{promise}</p></HEAD >")),
        ("never closed", Letter($"<head><p>{promise}</p>")),
        ("words in the head before the body begins", $"<html><head><title>The fence</title>{promise}</head><body><p>Dear Sam,</p><p>Regards, Alex</p></body></html>"),
        ("a second head with a style sheet in it", Letter($"<head><style>p {{ color: red }}</style></head><p>{promise}</p>")));
    var realHead = Draw("<html><head><meta charset=\"utf-8\"><title>A title no reader sees</title><style>p { margin: 0 }</style><script>var x = 'SCRIPT-WORDS';</script></head><body><p>Dear Sam,</p></body></html>");
    Ok(realHead.Page.Contains("Dear Sam,") && !realHead.Page.Contains("A title no reader sees") && !realHead.Page.Contains("margin") && !realHead.Page.Contains("SCRIPT-WORDS") && !realHead.Log.Contains("CHECK THIS FILE"),
       "an ordinary head is still kept off the page: its title, style sheet and script are not words for a reader, and nothing is raised");
    Each("words inside an 'xml' element are on the page, as a browser shows them",
        ("the reviewer's", Letter($"<xml>{promise}</xml>")),
        ("in capitals, with elements of its own inside", Letter($"<XML id=\"island\"><note><line>{promise}</line></note></XML>")),
        ("never closed", Letter($"<xml><p>{promise}</p>")),
        ("before the body begins", $"<html><xml>{promise}</xml><body><p>Dear Sam,</p><p>Regards, Alex</p></body></html>"));
    var officeSettings = Draw(Letter("<!--[if gte mso 9]><xml><o:OfficeDocumentSettings><o:PixelsPerInch>96</o:PixelsPerInch></o:OfficeDocumentSettings></xml><![endif]-->"));
    Ok(!officeSettings.Page.Contains("96") && !officeSettings.Log.Contains("CHECK THIS FILE"), "the settings a Word-written email keeps in 'xml' inside a comment for Word alone are still neither drawn nor remarked on");
    Each("a comment that ends at once ('<!-->') hides nothing after it",
        ("the reviewer's", Letter($"<!-->{promise}<!-- x -->")),
        ("with no later comment at all", Letter($"<!--><p>{promise}</p>")),
        ("with a later comment that holds a '>'", Letter($"<!--><p>{promise}</p><!-- a > b -->")),
        ("twice", Letter($"<!--><!--><p>{promise}</p><!-- x -->")));
    Each("nor does the other form of it ('<!--->')",
        ("the reviewer's", Letter($"<!--->{promise}<!-- x -->")),
        ("at the very start of the email", $"<!---><html><body><p>Dear Sam,</p><p>{promise}</p><p>Regards, Alex</p><!-- x --></body></html>"),
        ("twice running", Letter($"<!---><!---><p>{promise}</p><!-- x -->")),
        ("with no later comment", Letter($"<!---><p>{promise}</p>")));
    Each("a comment ended with '--!>' is ended there, as a browser ends it",
        ("the reviewer's", Letter($"<!-- a --!>{promise}<!-- b -->")),
        ("an empty one", Letter($"<!----!><p>{promise}</p><!-- b -->")),
        ("with no later comment", Letter($"<!-- a --!><p>{promise}</p>")),
        ("three in a row, the last an ordinary one", Letter($"<!-- a --!><p>{promise}</p><!-- b --!><!-- c -->")));
    var ordinaryComments = Draw(Letter($"<!----><!-- a - b -- c ---><!-- <p>NOT-SHOWN</p> --><p>{promise}</p>"));
    Ok(Whole(ordinaryComments) && !ordinaryComments.Page.Contains("NOT-SHOWN") && !ordinaryComments.Page.Contains("--"), "ordinary comments, an empty one and one with dashes inside among them, are still left off the page, whole");
    Each("an element marked 'hidden' whose own style says to display it is displayed, and a visible child of an invisible parent is seen",
        ("the reviewer's first", Letter($"<p hidden style=\"display:block\">{promise}</p>")),
        ("the reviewer's second", Letter($"<div style=\"visibility:hidden\"><span style=\"visibility:visible\">{promise}</span></div>")),
        ("hidden, displayed as a flexible box, in capitals", Letter($"<DIV HIDDEN STYLE=\"DISPLAY: flex\">{promise}</DIV>")),
        ("hidden with a value, displayed in line", Letter($"<p><span hidden=\"hidden\" style=\"color:red; display:inline !important\">{promise}</span></p>")),
        ("a visible grandchild, two elements down", Letter($"<div style=\"visibility:hidden\"><b><i><span style=\"visibility: visible\">{promise}</span></i></b></div>")),
        ("a collapsed parent, and a child made visible again", Letter($"<div style=\"visibility:collapse\"><p style=\"visibility:visible !important\">{promise}</p></div>")));
    var stillHidden = new[]
    {
        Letter($"<p hidden>{promise}</p>"), Letter($"<p hidden style=\"display:none\">{promise}</p>"), Letter($"<p hidden style=\"color:red\">{promise}</p>"),
        Letter($"<div style=\"display:none\"><span style=\"visibility:visible; display:block\">{promise}</span></div>"),
        Letter($"<div hidden><span style=\"display:block\">{promise}</span></div>"),
        Letter($"<div style=\"visibility:hidden\"><span style=\"visibility:inherit\">{promise}</span></div>"),
        Letter($"<div style=\"visibility:hidden\"><span style=\"visibility:visible\"><i style=\"visibility:hidden\">{promise}</i></span></div>"),
    }.Select(Draw).ToList();
    Ok(stillHidden.All(d => !Kept(d) && d.Page.Contains("Regards, Alex")),
       "what a browser does not show is still left out: 'hidden' alone, a child of an element that is not displayed whatever the child's own style says, and visibility that is only inherited");
    Ok(stillHidden.All(d => !d.Log.Contains("CHECK THIS FILE") && d.Log.Split('\n').Any(l => l.Contains("1 passage(s) holding words") && l.Contains("not to be displayed") && l.Contains("left out") && l.Contains("'agree'") && l.Contains("'5,000'"))),
       "and because it held words, the log says in a plain note that a passage holding words was left out, and gives the words; the file is not marked for it");
    var manyHidden = Draw(Letter("<div style=\"display:none\">" + string.Join(" ", Enumerable.Range(1, 15).Select(i => $"word{i}")) + "</div><p hidden>and <b>five</b> more words, here.</p>"));
    Ok(manyHidden.Body.HiddenWithWords == 2 && manyHidden.Log.Split('\n').Any(l => l.Contains("2 passage(s) holding words") && l.Contains("20 word(s): 'word1', 'word2',") && l.Contains("'word12' (the first 12).") && !l.Contains("word13") && !l.Contains("five"))
       && !manyHidden.Log.Contains("CHECK THIS FILE"),
       "the note counts every hidden word and gives the first 12 of them, in order");
    var hiddenEmpty = Draw(Letter("<div style=\"display:none\"><img src=\"cid:nothing\"> &nbsp; </div><p hidden></p>"));
    Ok(hiddenEmpty.Body.HiddenPassages == 2 && hiddenEmpty.Body.HiddenWithWords == 0 && !hiddenEmpty.Log.Contains("CHECK THIS FILE") && hiddenEmpty.Log.Contains("2 passage(s) that the email marks as not to be displayed, and that hold no words, were left out"),
       "a hidden passage with no words in it is counted in the log as before, and the file is not marked");
}

Console.WriteLine("--- attachments that must not vanish ---");
{
    string dir = Path.Combine(root, "emails attachments kept");
    Directory.CreateDirectory(dir);
    var engine = new FakeEngine();
    var when = new DateTime(2026, 12, 4, 16, 0, 0);
    byte[] logo = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");
    byte[] contract = System.Text.Encoding.ASCII.GetBytes("An invented contract, signed.");
    string shared = Path.Combine(dir, "Shared id.eml");
    File.WriteAllText(shared, string.Join("\r\n",
        "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: The signed contract", "Date: Fri, 4 Dec 2026 09:15:00 +0800", "MIME-Version: 1.0",
        "Content-Type: multipart/mixed; boundary=\"mix\"", "", "--mix", "Content-Type: text/html; charset=utf-8", "", "<p>The contract is attached.</p><img src=\"cid:x\">",
        "--mix", "Content-Type: image/png", "Content-ID: <x>", "Content-Disposition: inline; filename=logo.png", "Content-Transfer-Encoding: base64", "", Convert.ToBase64String(logo),
        "--mix", "Content-Type: application/pdf", "Content-ID: <x>", "Content-Disposition: attachment; filename=\"Signed contract.pdf\"", "Content-Transfer-Encoding: base64", "", Convert.ToBase64String(contract),
        "--mix--", ""));
    var mail = new FakeMail();
    var res = Converter.Run(new[] { shared }, engine, new ConvertOptions(TimeZone: "UTC"), when, mail);
    string log = string.Join("\n", res.Log);
    string saved = Path.Combine(res.OutputFolder ?? dir, "Shared id (from eml) - attachments", "Signed contract.pdf");
    Ok(File.Exists(saved) && File.ReadAllBytes(saved).SequenceEqual(contract) && log.Contains("1. Signed contract.pdf") && !log.Contains("Attachments: none.") && mail.Lines(0).Any(l => l.Contains("Signed contract.pdf")),
       "an attachment that shares its Content-ID with a picture drawn in the body is still saved, listed on the page, and listed in the log");
    Ok(mail.Pages[0].OfType<MailPicture>().Count() == 1 && !Directory.Exists(saved) && !File.Exists(Path.Combine(Path.GetDirectoryName(saved)!, "logo.png")),
       "and the picture that was drawn is still not saved a second time");

    // Base64 in which each line was encoded by itself, so each ends with its own padding.
    string padded = Path.Combine(dir, "Padded.eml");
    File.WriteAllText(padded, string.Join("\r\n",
        "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: Twelve letters", "Date: Fri, 4 Dec 2026 09:15:00 +0800", "MIME-Version: 1.0",
        "Content-Type: multipart/mixed; boundary=\"mix\"", "", "--mix", "Content-Type: text/plain; charset=utf-8", "", "Twelve letters are attached.",
        "--mix", "Content-Type: text/plain; name=letters.txt", "Content-Disposition: attachment; filename=letters.txt", "Content-Transfer-Encoding: base64", "",
        "QUJDRA==", "RUZHSA==", "SUpLTA==", "--mix--", ""));
    var paddedRes = Converter.Run(new[] { padded }, engine, new ConvertOptions(TimeZone: "UTC"), when.AddMinutes(1), new FakeMail());
    string paddedLog = string.Join("\n", paddedRes.Log);
    string letters = Path.Combine(paddedRes.OutputFolder ?? dir, "Padded (from eml) - attachments", "letters.txt");
    string got = File.Exists(letters) ? File.ReadAllText(letters) : "";
    Ok(got == "ABCDEFGHIJKL" || (paddedLog.Contains("CHECK THIS FILE") && paddedLog.Contains("letters.txt") && paddedLog.Contains("base64")),
       "an attachment whose base64 has padding part-way through is decoded in full (or, if it cannot be, the log marks the file and names the attachment) - got '" + got + "'");
    var body = EmlReader.Read(padded);
    Ok(body.Attachments.Count == 1 && body.Attachments[0].Data.Length == 12, "all twelve bytes are read, not the first four");
}

Console.WriteLine("--- a table cell too long for a page ---");
{
    string dir = Path.Combine(root, "emails long cell");
    Directory.CreateDirectory(dir);
    var engine = new FakeEngine();
    string Eml(string name, string html)
    {
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, string.Join("\r\n",
            "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: The schedule", "Date: Fri, 4 Dec 2026 09:15:00 +0800", "MIME-Version: 1.0",
            "Content-Type: text/html; charset=utf-8", "", html, ""));
        return path;
    }
    string lines = string.Concat(Enumerable.Range(1, 400).Select(i => $"Line {i} of the schedule sets out an invented item.<br>"));
    var longCell = new FakeMail();
    var longRes = Converter.Run(new[] { Eml("Long cell.eml", $"<p>The schedule follows.</p><table><tr><td>Item</td><td>Detail</td></tr><tr><td>Schedule</td><td>{lines}</td></tr></table><p>That is all.</p>") }, engine, new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 4, 18, 0, 0), longCell);
    string longLog = string.Join("\n", longRes.Log);
    string CellText(List<MailRun> cell) => string.Concat(cell.Select(r => r.Text));
    Ok(longCell.Pages.Count == 1 && !longCell.Pages[0].OfType<MailTable>().Any(t => t.Rows.Any(r => r.Any(c => CellText(c).Contains("Line 400 of the schedule"))))
       && longCell.Lines(0).Any(l => l.Contains("Line 1 of the schedule")) && longCell.Lines(0).Any(l => l.Contains("Line 400 of the schedule")),
       "a table with a cell too long to fit on a page is not handed over as a table: its words are set out as ordinary paragraphs, which can run on to the next page");
    Ok(MailLayout.Text(longCell.Pages[0]).Split("of the schedule").Length - 1 == 400 && longCell.Lines(0).Any(l => l == "That is all.") && longLog.Contains("Text check: all"),
       "every line of the cell is still there, once each, with what follows it");
    Ok(longLog.Contains("too long to fit on a page as a table") && longLog.Contains("ordinary paragraphs"), "and the log says the table was set out as paragraphs, and why");
    var small = new FakeMail();
    string smallLog = string.Join("\n", Converter.Run(new[] { Eml("Small table.eml", "<table><tr><td>Rent</td><td>$400</td></tr><tr><td>Bond</td><td>$1,600</td></tr></table>") }, engine,
        new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 4, 18, 1, 0), small).Log);
    Ok(small.Pages[0].OfType<MailTable>().Single().Rows.Count == 2 && !smallLog.Contains("ordinary paragraphs"), "an ordinary table is still drawn as a table, with no such note");
    MailBlock Grid(int linesInACell, string line) => new MailTable(new() { new() { new() { new MailRun("Item") }, new() { new MailRun("Detail") } },
        new() { new() { new MailRun("Schedule") }, new() { new MailRun(string.Join("\n", Enumerable.Repeat(line, linesInACell))) } } });
    bool SetOut(MailBlock table) { var made = MailLayout.WithoutOversizeTables(new[] { table }, out int count); return count == 1 && !made.OfType<MailTable>().Any() && MailLayout.Text(made).Replace("\n", "") == MailLayout.Text(new[] { table }).Replace("\n", ""); }
    Ok(!SetOut(Grid(MailLayout.MostLinesInACell, "Short.")) && SetOut(Grid(MailLayout.MostLinesInACell + 1, "Short.")) && SetOut(Grid(1, string.Concat(Enumerable.Repeat("word ", 400)))) && SetOut(Grid(1, new string('你', 900))),
       "a table is set out as paragraphs once a cell is reckoned at more lines than are sure to fit a page, whether those are many short lines, one long passage that wraps, or writing without spaces; the words are the same either way");
}

Console.WriteLine("--- a crafted message, and two runs at once ---");
{
    string Sound(string dir, string name, string subject)
    {
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, string.Join("\r\n",
            "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: " + subject, "Date: Fri, 4 Dec 2026 09:15:00 +0800", "MIME-Version: 1.0",
            "Content-Type: text/plain; charset=utf-8", "", "The gate now closes.", ""));
        return path;
    }
    var engine = new FakeEngine();
    var when = new DateTime(2026, 12, 4, 17, 0, 0);

    // An Outlook message of 8,000 storages, each inside the last, converted by a copy of this program started for the purpose.
    string deepDir = Path.Combine(root, "deep container");
    Directory.CreateDirectory(deepDir);
    Sound(deepDir, "1 Sound.eml", "The gate is fixed");
    Sound(deepDir, "3 Sound too.eml", "The gate, again");
    int exit;
    using (var child = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!, new[] { "deep-container", deepDir })
           { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true })!)
    {
        child.ErrorDataReceived += (_, _) => { }; child.OutputDataReceived += (_, _) => { };
        child.BeginErrorReadLine(); child.BeginOutputReadLine();
        if (!child.WaitForExit(120_000)) { try { child.Kill(true); } catch { } }
        child.WaitForExit();
        exit = child.ExitCode;
    }
    string deepOut = Path.Combine(deepDir, "Converted to PDF 2026-12-04 1700");
    string deepLog = File.Exists(Path.Combine(deepOut, "Conversion log.txt")) ? File.ReadAllText(Path.Combine(deepOut, "Conversion log.txt")) : "";
    Ok(exit == 0, $"an Outlook message made of 8,000 storages, each inside the last, does not end the program (it ended with code {exit})");
    Ok(deepLog.Contains("2 Deep.msg") && deepLog.Contains("NOT CONVERTED") && deepLog.Contains("-> 1 Sound (from eml).pdf") && deepLog.Contains("-> 3 Sound too (from eml).pdf") && deepLog.Contains("Converted: 2.  Not converted: 1."),
       "it is refused with a plain message, and the files before and after it are converted and logged");

    // The log is on disk as each file finishes, so that a run that is cut off still leaves a record of what it had done.
    string stepDir = Path.Combine(root, "log as it goes");
    Directory.CreateDirectory(stepDir);
    Sound(stepDir, "1 First.eml", "The first message");
    Sound(stepDir, "2 Second.eml", "The second message");
    string stepLogFile = Path.Combine(stepDir, "Converted to PDF 2026-12-04 1700", "Conversion log.txt");
    string seenAtSecond = "", seenAtFirst = "";
    var stepMail = new FakeMail();
    stepMail.BeforeDrawing = title =>
    {
        string onDisk = File.Exists(stepLogFile) ? File.ReadAllText(stepLogFile) : "(no log yet)";
        if (title.Contains("second")) seenAtSecond = onDisk; else seenAtFirst = onDisk;
    };
    var stepRes = Converter.Run(new[] { stepDir }, engine, new ConvertOptions(TimeZone: "UTC"), when, stepMail);
    Ok(seenAtSecond.Contains("1 First.eml") && seenAtSecond.Contains("-> 1 First (from eml).pdf") && !seenAtSecond.Contains("2 Second (from eml).pdf"),
       "while the second file is being converted, the log on disk already records the first - found: " + seenAtSecond.Split('\n')[0].Trim());
    // If the program is ended in the middle of a file, the log on disk must say which file was in hand.
    string[] LastLines(string text) => text.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
    Ok(LastLines(seenAtFirst)[^1] == "1 First.eml" && !seenAtFirst.Contains("2 Second.eml") && LastLines(seenAtSecond)[^1] == "2 Second.eml",
       "and it already names the file in hand, as its last line, before that file's conversion has begun - last line at the first: '" + LastLines(seenAtFirst)[^1] + "', at the second: '" + LastLines(seenAtSecond)[^1] + "'");
    Ok(File.ReadAllLines(stepLogFile).SequenceEqual(stepRes.Log) && stepRes.Log.Contains("Converted: 2.  Not converted: 0.") && stepRes.Log.Count(l => l == "2 Second.eml") == 1,
       "and at the end the log on disk is the whole log, with each file named once");

    // Two runs in the same folder in the same minute. The second is started in the middle of the first, before the first has put anything in place.
    string twoDir = Path.Combine(root, "two runs, same file");
    Directory.CreateDirectory(twoDir);
    string same = Sound(twoDir, "Gate.eml", "The gate is fixed");
    ConvertResult? inner = null;
    string innerPdfPrint = "";
    var outer = new FakeMail();
    outer.BeforeDrawing = _ =>
    {
        if (inner != null) return;
        inner = Converter.Run(new[] { same }, engine, new ConvertOptions(TimeZone: "UTC"), when, new FakeMail());
        innerPdfPrint = Builder.Sha256(Path.Combine(inner.OutputFolder!, "Gate (from eml).pdf"));
    };
    var outerRes = Converter.Run(new[] { same }, engine, new ConvertOptions(TimeZone: "UTC"), when, outer);
    string innerPdf = Path.Combine(inner!.OutputFolder!, "Gate (from eml).pdf"), innerLog = Path.Combine(inner.OutputFolder!, "Conversion log.txt");
    Ok(inner.ExitCode == 0 && File.Exists(innerPdf) && Builder.Sha256(innerPdf) == innerPdfPrint && File.ReadAllLines(innerLog).SequenceEqual(inner.Log),
       "a run that finished while another was going in the same folder and minute keeps its PDF and its log: the other does not delete or replace them");
    Ok(outerRes.ExitCode == 0 && outerRes.OutputFolder != null && outerRes.OutputFolder != inner.OutputFolder && File.Exists(Path.Combine(outerRes.OutputFolder, "Gate (from eml).pdf"))
       && File.ReadAllLines(Path.Combine(outerRes.OutputFolder, "Conversion log.txt")).SequenceEqual(outerRes.Log),
       "and the other run finishes too, in an output folder of its own, with its own log");

    string otherDir = Path.Combine(root, "two runs, two files");
    Directory.CreateDirectory(otherDir);
    string one = Sound(otherDir, "One.eml", "The first message"), two = Sound(otherDir, "Two.eml", "The second message");
    ConvertResult? within = null;
    var around = new FakeMail();
    around.BeforeDrawing = _ => within ??= Converter.Run(new[] { two }, engine, new ConvertOptions(TimeZone: "UTC"), when, new FakeMail());
    var aroundRes = Converter.Run(new[] { one }, engine, new ConvertOptions(TimeZone: "UTC"), when, around);
    string withinLog = File.ReadAllText(Path.Combine(within!.OutputFolder!, "Conversion log.txt")), aroundLog = File.ReadAllText(Path.Combine(aroundRes.OutputFolder!, "Conversion log.txt"));
    Ok(withinLog.Contains("-> Two (from eml).pdf") && !withinLog.Contains("One (from eml).pdf") && aroundLog.Contains("-> One (from eml).pdf") && !aroundLog.Contains("Two (from eml).pdf") && within.OutputFolder != aroundRes.OutputFolder,
       "two runs converting different files in the same folder and minute each keep their own log: neither replaces the other's");
    Ok(Directory.GetFiles(within.OutputFolder!, "*.pdf").Select(Path.GetFileName).SequenceEqual(new[] { "Two (from eml).pdf" }) && Directory.GetFiles(aroundRes.OutputFolder!, "*.pdf").Select(Path.GetFileName).SequenceEqual(new[] { "One (from eml).pdf" }),
       "and each output folder holds only what its own run made");

    // A source folder in which nothing may be made: Windows is told to refuse new files and folders there, and told to allow them again afterwards.
    string lockedDir = Path.Combine(root, "read-only folder");
    Directory.CreateDirectory(lockedDir);
    Sound(lockedDir, "Gate.eml", "The gate is fixed");
    string lockedWork = Path.Combine(root, "read-only folder work");
    string icaclsSaid = "";
    int Icacls(string arguments)
    {
        using var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("icacls", $"\"{lockedDir}\" {arguments}") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        icaclsSaid = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd(); p.WaitForExit();
        return p.ExitCode;
    }
    bool refusedByWindows = Icacls("/deny *S-1-1-0:(OI)(CI)(AD,WD)") == 0;
    try
    {
        bool cannotMake = false;
        // The rule is handed down to anything made inside the folder, and the probe is a file: a program run with a backup operator's privilege can
        // still make a folder there, though no file in it. Then the output folder is made and its log refused, and that must end the same way.
        try { File.WriteAllText(Path.Combine(lockedDir, "probe.txt"), "x"); } catch (UnauthorizedAccessException) { cannotMake = true; }
        var lockedMail = new FakeMail();
        ConvertResult? lockedRes = null;
        string lockedThrew = "";
        try { lockedRes = Converter.Run(new[] { lockedDir }, engine, new ConvertOptions(TimeZone: "UTC", WorkRoot: lockedWork), when, lockedMail); } catch (Exception e) { lockedThrew = e.GetType().Name; }
        string lockedLog = lockedRes == null ? "" : string.Join("\n", lockedRes.Log);
        Ok(refusedByWindows && cannotMake, "the test's folder really does refuse new files" + (refusedByWindows && cannotMake ? "" : $" - rule set: {refusedByWindows}, file refused: {cannotMake}: {icaclsSaid.Trim()}"));
        Ok(lockedThrew == "" && lockedRes != null && lockedRes.ExitCode == 1 && lockedRes.OutputFolder == null && lockedLog.Contains("Converted: 0.  Not converted: 1."),
           "a source folder in which the output folder cannot be made does not stop the program: the run ends in the ordinary way, with nothing converted" + (lockedThrew == "" ? "" : " - it lockedThrew " + lockedThrew));
        Ok(lockedLog.Contains("the output folder could not be made") && lockedLog.Contains("Gate.eml") && !lockedLog.Contains("open in another program") && lockedMail.Pages.Count == 0,
           "the log says that the output folder could not be made, names the file, does not blame the file, and no conversion is begun" + (lockedLog.Contains("the output folder could not be made") ? "" : " - log: " + string.Join(" / ", lockedRes?.Log ?? new List<string>())));
        Ok(lockedLog.Contains("This log could not be saved as a file beside the sources") && Directory.GetFileSystemEntries(lockedDir).Select(Path.GetFileName).SequenceEqual(new[] { "Gate.eml" })
           && (!Directory.Exists(lockedWork) || Directory.GetFileSystemEntries(lockedWork).Length == 0),
           "the log says it could not be saved and is shown on the screen only; nothing is left in the folder or among the working copies");
    }
    finally { Icacls("/remove:d *S-1-1-0"); }

    // A second run after the first: nothing of the first is changed (the earlier test counted files only).
    string againDir = Path.Combine(root, "second run after first");
    Directory.CreateDirectory(againDir);
    Sound(againDir, "Gate.eml", "The gate is fixed");
    var firstRun = Converter.Run(new[] { againDir }, engine, new ConvertOptions(TimeZone: "UTC"), when, new FakeMail());
    var prints = Directory.GetFiles(firstRun.OutputFolder!).ToDictionary(f => f, Builder.Sha256);
    var secondRun = Converter.Run(new[] { againDir }, engine, new ConvertOptions(TimeZone: "UTC"), when, new FakeMail());
    Ok(secondRun.OutputFolder == firstRun.OutputFolder + " (2)" && prints.Count == 2 && prints.All(p => File.Exists(p.Key) && Builder.Sha256(p.Key) == p.Value)
       && Directory.GetFiles(firstRun.OutputFolder!).Length == 2 && Directory.GetFiles(secondRun.OutputFolder!).Length == 2,
       "a second run in the same minute makes a new folder, and every file of the first run is byte for byte as it was");
}

Console.WriteLine("--- saved attachments are marked, and Windows is kept from acting on them ---");
{
    string dir = Path.Combine(root, "emails attachments marked");
    Directory.CreateDirectory(dir);
    var engine = new FakeEngine();
    string Mark(string file) { try { return File.ReadAllText(file + ":Zone.Identifier"); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is NotSupportedException || e is ArgumentException) { return ""; } }

    // Kinds of file that Windows acts on when one is opened, or merely when the folder holding it is looked at.
    string[] actedOn =
    {
        "x.lnk", "x.url", "x.scf", "x.library-ms", "x.searchConnector-ms", "x.search-ms", "x.website", "x.pif", "x.theme", "desktop.ini", "Desktop.INI", "autorun.inf",
        "x.exe", "x.com", "x.scr", "x.bat", "x.cmd", "x.ps1", "x.vbs", "x.vbe", "x.js", "x.jse", "x.wsf", "x.wsh", "x.hta", "x.msi", "x.msc", "x.cpl", "x.jar", "x.reg", "x.dll",
        "x.appref-ms", "x.application", "x.settingcontent-ms", "x.chm", "x.iso", "x.img", "x.vhd", "x.LNK", "x.lnk.", "x.lnk ", "report.pdf.lnk",
    };
    var left = actedOn.Where(n => !AttachmentFiles.SafeName(n).EndsWith(AttachmentFiles.HarmlessEnding, StringComparison.Ordinal)).ToList();
    Ok(left.Count == 0, "an attachment of a kind Windows acts on (a shortcut, a script, a program, a folder's settings) is saved under a name with a harmless ending added" + (left.Count == 0 ? "" : " - not changed: " + string.Join(", ", left)));
    Ok(AttachmentFiles.SafeName("x.lnk") == "x.lnk.attachment" && AttachmentFiles.SafeName("desktop.ini") == "desktop.ini.attachment" && AttachmentFiles.SafeName("x.lnk.attachment") == "x.lnk.attachment",
       "the ending is '.attachment', written after the whole of the name it was given, and is not added twice");
    Ok(AttachmentFiles.SafeName("x.lnk::$DATA") == "x.lnk--$DATA" && AttachmentFiles.SafeName("x.lnk:Zone.Identifier") == "x.lnk-Zone.Identifier",
       "a name written to reach a hidden part of a file has its colons taken out, so it is an ordinary name and no longer a shortcut's");
    // Kinds a second review found were not on the list.
    string[] added = { "x.rdp", "x.wsb", "x.pyz", "x.pyzw", "x.vsto", "x.appcontent-ms", "x.accdb", "x.msrcincident", "x.cdxml", "Remote desktop.RDP", "report.pdf.wsb" };
    var notAdded = added.Where(n => !AttachmentFiles.SafeName(n).EndsWith(AttachmentFiles.HarmlessEnding, StringComparison.Ordinal)).ToList();
    Ok(notAdded.Count == 0, "so is a remote-desktop file, a sandbox's settings, a packed Python program, an Office add-in, an Access database, and the others found since" + (notAdded.Count == 0 ? "" : " - not changed: " + string.Join(", ", notAdded)));
    string[] ordinary = { "Signed contract.pdf", "ledger.xlsx", "letter.docx", "photo.jpg", "notes.txt", "settings.ini", "inner.eml", "page.html", "archive.zip", "lnk", "My lnk file.pdf", "unnamed" };
    Ok(ordinary.All(n => AttachmentFiles.SafeName(n) == n), "an ordinary attachment keeps its name");
    string longName = new string('a', 200) + ".lnk";
    Ok(AttachmentFiles.SafeName(longName).Length <= AttachmentFiles.MaxLength && AttachmentFiles.SafeName(longName).EndsWith(".lnk.attachment"), "a long name is still kept within the longest length written, ending and all");

    // Saved by itself, each file carries the mark Windows puts on a file that came from the internet.
    string folder = Path.Combine(dir, "saved");
    var saved = AttachmentFiles.Save(new[]
    {
        new MailAttachment("Signed contract.pdf", System.Text.Encoding.ASCII.GetBytes("An invented contract.")),
        new MailAttachment("open me.lnk", System.Text.Encoding.ASCII.GetBytes("An invented shortcut.")),
        new MailAttachment("", System.Text.Encoding.ASCII.GetBytes("No name.")),
    }, folder);
    Ok(saved.SequenceEqual(new[] { "Signed contract.pdf", "open me.lnk.attachment", "unnamed attachment" }) && saved.All(n => Mark(Path.Combine(folder, n)).Contains("[ZoneTransfer]") && Mark(Path.Combine(folder, n)).Contains("ZoneId=3")),
       "every attachment saved carries the mark of a file that came from the internet (zone 3), whatever its kind");
    Ok(File.ReadAllText(Path.Combine(folder, "Signed contract.pdf")) == "An invented contract." && AttachmentFiles.IsMarked(Path.Combine(folder, "Signed contract.pdf")) && !AttachmentFiles.IsMarked(Path.Combine(folder, "no such file.pdf"))
       && !AttachmentFiles.Mark(Path.Combine(folder, "no such folder", "x.pdf")),
       "the mark is kept beside the file's contents and does not change them; a file that cannot be marked is reported as such and does not stop the program");

    // Through a whole conversion: the mark is still there once the attachments are in their place, and the log records each name as the email gave it.
    string eml = Path.Combine(dir, "Shortcut.eml");
    File.WriteAllText(eml, string.Join("\r\n",
        "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: Two files", "Date: Fri, 4 Dec 2026 09:15:00 +0800", "MIME-Version: 1.0",
        "Content-Type: multipart/mixed; boundary=\"mix\"", "", "--mix", "Content-Type: text/plain; charset=utf-8", "", "Two files are attached.",
        "--mix", "Content-Type: application/octet-stream", "Content-Disposition: attachment; filename=\"Invoice.pdf.lnk\"", "Content-Transfer-Encoding: base64", "", Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes("An invented shortcut.")),
        "--mix", "Content-Type: application/pdf", "Content-Disposition: attachment; filename=\"Signed contract.pdf\"", "Content-Transfer-Encoding: base64", "", Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes("An invented contract.")),
        "--mix--", ""));
    var mail = new FakeMail();
    var res = Converter.Run(new[] { eml }, engine, new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 4, 19, 0, 0), mail);
    string log = string.Join("\n", res.Log);
    string kept = Path.Combine(res.OutputFolder ?? dir, "Shortcut (from eml) - attachments");
    Ok(Directory.Exists(kept) && Directory.GetFiles(kept).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(new[] { "Invoice.pdf.lnk.attachment", "Signed contract.pdf" })
       && Directory.GetFiles(kept).All(f => Mark(f).Contains("ZoneId=3")),
       "after a conversion, the shortcut sits beside the PDF under its harmless name, and both attachments still carry the mark in their final place");
    Ok(log.Contains("1. Invoice.pdf.lnk.attachment") && log.Contains("[named 'Invoice.pdf.lnk' in the email]") && log.Contains("2. Signed contract.pdf") && !log.Contains("[named 'Signed contract.pdf'"),
       "the log gives each attachment's name as saved, and beside it the name the email gave wherever the two differ");
    Ok(log.Split('\n').Count(l => l.Contains("CHECK THIS FILE: 1 attachment(s) are of a kind that Windows acts on") && l.Contains("'.attachment'") && l.Contains(": 'Invoice.pdf.lnk.attachment'. The file's contents are unchanged.")) == 1
       && log.Contains("marked as having come from the internet") && !log.Contains("could not be marked") && mail.Lines(0).Any(l => l.Contains("Invoice.pdf.lnk.attachment")),
       "the log marks the file, says how many attachments were given the ending (one, of the two), names it and no other, and says why; it says that the attachments were marked; the page lists the name as saved");
    var plain = Converter.Run(new[] { Path.Combine(dir, "Plain.eml") }.Select(p => { File.WriteAllText(p, File.ReadAllText(eml).Replace("Invoice.pdf.lnk", "Invoice.pdf")); return p; }).ToArray(), engine,
        new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 4, 19, 1, 0), new FakeMail());
    Ok(!string.Join("\n", plain.Log).Contains("'.attachment'") && string.Join("\n", plain.Log).Contains("marked as having come from the internet"), "an email with only ordinary attachments gets no such warning, and the mark all the same");
}

Console.WriteLine("--- small inputs that must not take long, or much memory ---");
{
    string dir = Path.Combine(root, "emails limits");
    Directory.CreateDirectory(dir);
    var engine = new FakeEngine();
    // The work is done apart and waited for no longer than 30 seconds, so that a reader gone slow again fails its test and does not hold up all the others.
    double Took(Action work)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var apart = new Thread(() => { try { work(); } catch (ToolException) { } }, 64 * 1024 * 1024) { IsBackground = true };
        apart.Start();
        return apart.Join(TimeSpan.FromSeconds(30)) ? watch.Elapsed.TotalSeconds : 999;
    }
    string Head(string date, string rest) => string.Join("\r\n", "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: The gate", "Date: " + date, "MIME-Version: 1.0", rest);

    // A time zone given as a name of five letters, which is as long as an offset such as +1100.
    string fiveLetters = "";
    (DateTimeOffset? When, bool HasZone) five = (null, false);
    try { five = EmlReader.ParseDate("Fri, 4 Dec 2026 09:15:00 AEDST"); } catch (Exception e) { fiveLetters = e.GetType().Name; }
    Ok(fiveLetters == "" && five.When == new DateTimeOffset(2026, 12, 4, 9, 15, 0, TimeSpan.Zero) && !five.HasZone,
       "a date whose time zone is a name of five letters ('AEDST') is read: the time is taken as written, with no zone known" + (fiveLetters == "" ? "" : " - it threw " + fiveLetters));
    Ok(EmlReader.ParseDate("Fri, 4 Dec 2026 09:15:00 +1100") is { HasZone: true } plus && plus.When!.Value.Offset == TimeSpan.FromHours(11)
       && EmlReader.ParseDate("Fri, 4 Dec 2026 09:15:00 -0330").When!.Value.Offset == new TimeSpan(-3, -30, 0) && EmlReader.ParseDate("Fri, 4 Dec 2026 09:15:00 GMT").HasZone
       && !EmlReader.ParseDate("Fri, 4 Dec 2026 09:15:00 -0000").HasZone && !EmlReader.ParseDate("Fri, 4 Dec 2026 09:15:00 ABCDEFG").HasZone && !EmlReader.ParseDate("Fri, 4 Dec 2026 09:15:00").HasZone,
       "offsets and the zone names this program knows are read as before, and any other name leaves the zone unknown");
    string aedst = Path.Combine(dir, "Five letters.eml");
    File.WriteAllText(aedst, Head("Fri, 4 Dec 2026 09:15:00 AEDST", "Content-Type: text/plain; charset=utf-8\r\n\r\nThe gate now closes.\r\n"));
    var aedstMail = new FakeMail();
    string aedstLog = string.Join("\n", Converter.Run(new[] { aedst }, engine, new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 4, 20, 0, 0), aedstMail).Log);
    Ok(aedstLog.Contains("-> Five letters (from eml).pdf") && !aedstLog.Contains("unexpected error") && aedstMail.Lines(0).Any(l => l.Contains("09:15:00 AEDST")),
       "an email dated that way is converted, and the page shows the date as the email records it");

    // Dates written to take a long time to read.
    (DateTimeOffset? When, bool HasZone) nestedDate = (DateTimeOffset.MinValue, true), spacedDate = (DateTimeOffset.MinValue, true);
    double nested = Took(() => nestedDate = EmlReader.ParseDate(new string('(', 16_000) + new string(')', 16_000) + " Fri, 4 Dec 2026 09:15:00 +1100"));
    double spaces = Took(() => spacedDate = EmlReader.ParseDate("Fri" + new string(' ', 80_000)));
    Ok(nested < 3 && spaces < 3 && nestedDate.When == null && spacedDate.When == null,
       $"a date with 16,000 remarks one inside another, or a day followed by 80,000 spaces, is turned away as no date, each in under 3 seconds (they took {nested:0.0} s and {spaces:0.0} s)");
    Ok(EmlReader.ParseDate("Fri, 4 Dec 2026 (in the (late) morning) 09:15:00 +1100 (Sydney)").When == new DateTimeOffset(2026, 12, 4, 9, 15, 0, TimeSpan.FromHours(11))
       && EmlReader.ParseDate("Fri,   4   Dec   2026   09:15:00   +1100").HasZone && EmlReader.ParseDate(new string(' ', 5000) + "Fri, 4 Dec 2026 09:15:00 +1100").When == null,
       "remarks in brackets and extra spaces in a date are still passed over; a date header far longer than any real one is not read as a date");

    // HTML written to take a long time to read.
    MailBody? styles = null, comments = null;
    // Each timed input in these tests is judged by how its time grows from one size to twice that size, not by a number of seconds (see Grows, at the top).
    var manyStyles = Grows(
        () => Took(() => styles = MailHtml.FromHtml("<p>Dear Sam,</p>" + string.Concat(Enumerable.Repeat("<style></style>", 80_000)) + "<p>Regards, Alex</p>", Array.Empty<MailAttachment>())),
        () => Took(() => MailHtml.FromHtml("<p>Dear Sam,</p>" + string.Concat(Enumerable.Repeat("<style></style>", 160_000)) + "<p>Regards, Alex</p>", Array.Empty<MailAttachment>())));
    var manyComments = Grows(
        () => Took(() => comments = MailHtml.FromHtml(string.Concat(Enumerable.Repeat("x<!---->", 200_000)), Array.Empty<MailAttachment>())),
        () => Took(() => MailHtml.FromHtml(string.Concat(Enumerable.Repeat("x<!---->", 400_000)), Array.Empty<MailAttachment>())));
    Ok(manyStyles.Even && manyComments.Even,
       $"80,000 empty style sheets, or 200,000 letters each followed by a comment, are each read, and twice as many take about twice as long, not four times "
       + $"(they took {manyStyles.Once:0.0} s and {manyComments.Once:0.0} s; twice as many, {manyStyles.Twice:0.0} s and {manyComments.Twice:0.0} s)");
    Ok(styles != null && MailLayout.Text(styles.Blocks).Contains("Regards, Alex") && comments != null && MailLayout.Text(comments.Blocks).Replace("\n", "") == new string('x', 200_000),
       "and nothing is lost in either: the words after the style sheets are there, and so is every one of the letters");

    // ---- The second review, finding G: three more inputs of about a megabyte that took from 39 seconds to more than 8 minutes.
    MailBody? links = null, moreLinks = null, breaks = null, decorated = null;
    // Judged by how the time grows, not by a number of seconds: on a busy computer this once took 3.2 s and 5.8 s against limits of 3 and 5, with nothing wrong.
    var manyLinks = Grows(
        () => Took(() => links = MailHtml.FromHtml(string.Concat(Enumerable.Repeat("<b>x</b><a href=q>z</a>", 45_000)), Array.Empty<MailAttachment>())),
        () => Took(() => moreLinks = MailHtml.FromHtml(string.Concat(Enumerable.Repeat("<b>x</b><a href=q>z</a>", 90_000)), Array.Empty<MailAttachment>())));
    Ok(manyLinks.Even,
       $"45,000 links in one paragraph, each after a word in bold, are read, and 90,000 in about twice as long, not four times (they took {manyLinks.Once:0.0} s and {manyLinks.Twice:0.0} s)");
    string linkWords = links == null ? "" : MailLayout.Text(links.Blocks).TrimEnd('\n');
    Ok(linkWords == string.Concat(Enumerable.Repeat("xz <q>", 45_000)) && links!.Blocks.Count == 1 && ((MailParagraph)links.Blocks[0]).Runs.Count(r => r.Bold) == 45_000,
       "and nothing is lost or moved: each word, each link's words, and where each link leads, in order, with the bold still on the words it was on");
    var manyBreaks = Grows(
        () => Took(() => breaks = MailHtml.FromHtml(string.Concat(Enumerable.Repeat("a<br>", 100_000)) + string.Concat(Enumerable.Repeat("<a href=\"https://example.org/p\">here</a> ", 20_000)), Array.Empty<MailAttachment>())),
        () => Took(() => MailHtml.FromHtml(string.Concat(Enumerable.Repeat("a<br>", 200_000)) + string.Concat(Enumerable.Repeat("<a href=\"https://example.org/p\">here</a> ", 40_000)), Array.Empty<MailAttachment>())));
    string breakWords = breaks == null ? "" : MailLayout.Text(breaks.Blocks).TrimEnd('\n');
    Ok(manyBreaks.Even && breakWords.StartsWith("a\na\na\n") && breakWords.Split('\n').Length == 100_001
       && System.Text.RegularExpressions.Regex.Matches(breakWords, @"here <https://example\.org/p>").Count == 20_000,
       $"100,000 lines ended by a line break, then 20,000 links, are read with every line and every link's address there; twice as many take about twice as long, not four times "
       + $"(they took {manyBreaks.Once:0.0} s and {manyBreaks.Twice:0.0} s)");
    var longStyle = Grows(
        () => Took(() => decorated = MailHtml.FromHtml("<p style=\"" + string.Concat(Enumerable.Repeat("text-decoration:", 65_000)) + "\">Dear Sam,</p>", Array.Empty<MailAttachment>())),
        () => Took(() => MailHtml.FromHtml("<p style=\"" + string.Concat(Enumerable.Repeat("text-decoration:", 130_000)) + "\">Dear Sam,</p>", Array.Empty<MailAttachment>())));
    Ok(longStyle.Even && decorated != null && MailLayout.Text(decorated.Blocks).TrimEnd('\n') == "Dear Sam,",
       $"a style of a megabyte that says 'text-decoration:' over and over is read, and one of two megabytes in about twice as long, not four times (they took {longStyle.Once:0.0} s and {longStyle.Twice:0.0} s)");
    bool Underlined(string style) => ((MailParagraph)MailHtml.FromHtml($"<p style=\"{style}\">Dear Sam,</p>", Array.Empty<MailAttachment>()).Blocks[0]).Runs.All(r => r.Underline);
    Ok(Underlined("text-decoration:underline") && Underlined("color:red; TEXT-DECORATION : underline dotted") && Underlined("text-decoration-line: underline overline") && Underlined("text-decoration:none;text-decoration:underline")
       && !Underlined("text-decoration:none") && !Underlined("text-decoration:underline;text-decoration:none") && !Underlined("font-family:'text-decoration:underline'") && !Underlined("text-decoration-color: red"),
       "underlining is still read from a style, in either of the properties that set it, the last setting counting; a font merely named like it underlines nothing");
    // A link that holds paragraphs of its own: where it leads is written after its last words.
    string across = MailLayout.Text(MailHtml.FromHtml("<p>See <a href=\"https://example.org/lease\">the <b>lease</b></a> and <a href=\"https://example.org/q\"><div>the first</div><div>the second</div></a></p>", Array.Empty<MailAttachment>()).Blocks);
    Ok(across.Contains("See the lease <https://example.org/lease> and") && across.Contains("the second <https://example.org/q>") && !across.Contains("the first <"),
       "a link's address is written once, after the last of its words, whether the link is part of a line or holds paragraphs of its own - got: " + across.Replace("\n", " | "));

    // Many attachments of one name.
    MailAttachment[] Many(Func<int, string> name) => Enumerable.Range(0, 500).Select(i => new MailAttachment(name(i), new byte[] { 1 })).ToArray();
    List<string> sameNames = new();
    // The work is counted, not timed: how many names were tried against the disk. Trying every number from 2 for each would be 125,000.
    long triedBefore = AttachmentFiles.NamesTried;
    AttachmentFiles.Save(Many(i => $"note {i}.txt"), Path.Combine(dir, "distinct"));
    long triedDistinct = AttachmentFiles.NamesTried - triedBefore;
    sameNames = AttachmentFiles.Save(Many(_ => "note.txt"), Path.Combine(dir, "same"));
    long triedSame = AttachmentFiles.NamesTried - triedBefore - triedDistinct;
    Ok(triedDistinct == 500 && triedSame == 500, $"500 attachments that share one name take no more work to save than 500 with names of their own: one name tried for each ({triedSame:N0} against {triedDistinct:N0})");
    Ok(sameNames.Count == 500 && sameNames[0] == "note.txt" && sameNames[1] == "note (2).txt" && sameNames[499] == "note (500).txt" && sameNames.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 500
       && Directory.GetFiles(Path.Combine(dir, "same")).Length == 500,
       "each is still saved under a name of its own, numbered in order, and none replaces another");
    string takenDir = Path.Combine(dir, "taken");
    Directory.CreateDirectory(takenDir);
    File.WriteAllText(Path.Combine(takenDir, "note.txt"), "already here");
    File.WriteAllText(Path.Combine(takenDir, "note (2).txt"), "already here too");
    var beside = AttachmentFiles.Save(new[] { new MailAttachment("note.txt", new byte[] { 1 }), new MailAttachment("NOTE.TXT", new byte[] { 2 }) }, takenDir);
    Ok(beside.SequenceEqual(new[] { "note (3).txt", "NOTE (4).TXT" }) && File.ReadAllText(Path.Combine(takenDir, "note.txt")) == "already here" && File.ReadAllText(Path.Combine(takenDir, "note (2).txt")) == "already here too",
       "a file already in the folder is never replaced, and names that differ only in capitals count as one name");

    // More attachments than any real email holds.
    string crowd = Path.Combine(dir, "Crowd.eml");
    var parts = new System.Text.StringBuilder();
    for (int i = 0; i <= Converter.MostAttachments; i++) parts.Append("--mix\r\nContent-Disposition: attachment; filename=a.txt\r\n\r\nx\r\n");
    File.WriteAllText(crowd, Head("Fri, 4 Dec 2026 09:15:00 +0800", "Content-Type: multipart/mixed; boundary=\"mix\"\r\n\r\n--mix\r\nContent-Type: text/plain\r\n\r\nMany files are attached.\r\n" + parts + "--mix--\r\n"));
    var crowdMail = new FakeMail();
    var crowdRes = Converter.Run(new[] { crowd }, engine, new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 4, 20, 1, 0), crowdMail);
    string crowdLog = string.Join("\n", crowdRes.Log);
    Ok(crowdLog.Contains("NOT CONVERTED: the email holds") && crowdLog.Contains($"{Converter.MostAttachments + 1:N0} attachments") && crowdMail.Pages.Count == 0 && crowdRes.OutputFolder == null
       && !Directory.EnumerateDirectories(dir, "*attachments*").Any(),
       "an email with more attachments than this program saves is refused with a plain message that gives the number, and none of them is saved");

    // An Outlook message in which a hundred parts all claim the same megabyte of the file.
    byte[] big = new byte[1 << 20];
    var claims = CfbEntry.Storage("Root Entry", new[] { CfbEntry.Stream("Big", big) }.Concat(Enumerable.Range(1, 99).Select(i => CfbEntry.Stream($"S{i:D3}", new byte[5000]))).ToArray());
    byte[] crafted = CompoundFileWriter.Write(claims);
    int directoryAt = (int)(BitConverter.ToUInt32(crafted, 48) + 1) * 512;
    int bigEntry = Enumerable.Range(0, 101).First(i => crafted[directoryAt + i * 128 + 66] == 2 && BitConverter.ToUInt32(crafted, directoryAt + i * 128 + 120) == big.Length);
    for (int i = 0; i <= 100; i++)
    {
        int e = directoryAt + i * 128;
        if (crafted[e + 66] != 2) continue;
        Array.Copy(crafted, directoryAt + bigEntry * 128 + 116, crafted, e + 116, 4);
        Array.Copy(crafted, directoryAt + bigEntry * 128 + 120, crafted, e + 120, 8);
    }
    string claimed = "";
    long held = 0;
    try { held = CompoundFile.Read(crafted).Children.Sum(c => (long)c.Data.Length); } catch (ToolException e) { claimed = e.Message; }
    Ok(claimed.Contains("damaged") && claimed.Contains("more than the file holds"),
       $"an Outlook message whose parts together claim far more than the file holds is refused as damaged, before the memory is taken (a file of {crafted.Length / 1024:N0} KB was read as {held / (1024 * 1024):N0} MB)");
    Ok(CompoundFile.Read(CompoundFileWriter.Write(claims)).Children.Count == 100, "the same message without the false claims is read in full");

    // A picture that says it is ten dots square and unpacks to fifty megabytes.
    byte[] Png(int width, int height, byte[] unpacked)
    {
        using var packed = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true)) z.Write(unpacked);
        var png = new MemoryStream();
        void Chunk(string kind, byte[] data)
        {
            png.Write(new[] { (byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length });
            png.Write(System.Text.Encoding.ASCII.GetBytes(kind)); png.Write(data); png.Write(new byte[4]);
        }
        png.Write(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 });
        Chunk("IHDR", new byte[] { (byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width, (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height, 8, 2, 0, 0, 0 });
        byte[] all = packed.ToArray();
        Chunk("IDAT", all[..(all.Length / 2)]); Chunk("IDAT", all[(all.Length / 2)..]);
        Chunk("IEND", Array.Empty<byte>());
        return png.ToArray();
    }
    byte[] honest = Png(10, 10, new byte[10 * (1 + 10 * 3)]), bomb = Png(10, 10, new byte[50_000_000]);
    Ok(PictureLimits.WithinItsSize(honest) && !PictureLimits.WithinItsSize(bomb) && bomb.Length < 100_000,
       $"a PNG that says it is ten dots square and unpacks to fifty megabytes (from a file of {bomb.Length / 1024} KB) is told apart from an honest one, without unpacking the whole of it");
    Ok(PictureLimits.WithinItsSize(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }) && PictureLimits.WithinItsSize(Array.Empty<byte>()) && !PictureLimits.WithinItsSize(honest[..40])
       && PictureLimits.WithinItsSize(Png(200, 100, new byte[100 * (1 + 200 * 3)])),
       "a picture of another kind is not this check's business; a PNG cut short is not passed; a larger honest PNG is");
}

Console.WriteLine("--- smaller points: an unexpected stop, leftovers, and bodies in rich text ---");
{
    string dir = Path.Combine(root, "smaller points");
    Directory.CreateDirectory(dir);
    var engine = new FakeEngine();

    // Whatever goes wrong outside a command, the program says so plainly and gives a code, so that the window can stay open on the message.
    var said = new StringWriter();
    int stopped = Cli.Guarded(() => throw new InvalidOperationException("an invented fault (test)"), said);
    string stopText = said.ToString();
    Ok(stopped == 3 && stopText.Contains("Stopped by an unexpected error. Your source files have not been changed.") && stopText.Contains("InvalidOperationException: an invented fault (test)"),
       "an unexpected error outside any command is reported in plain words, with what went wrong, and the program ends with code 3");
    Ok(!stopText.Contains("   at ") && !stopText.Contains(".cs:line") && stopText.Split('\n').Length <= 6, "it is a few lines, not a list of the program's inner workings");
    // The same inside a command: here the fault comes as the command reports the list it has just made.
    string faultDir = Path.Combine(dir, "fault in a command");
    Directory.CreateDirectory(faultDir);
    File.WriteAllText(Path.Combine(faultDir, "1 Lease.pdf"), "pages: 595x842");
    var inCommand = new FaultyWriter("Made:");
    int inCode = Cli.Run(new[] { faultDir }, engine, inCommand, null, null, new FakeMail());
    string inText = inCommand.ToString();
    Ok(inCode == 3 && inText.Contains("Stopped by an unexpected error.") && inText.Contains("InvalidOperationException: an invented fault (test)") && !inText.Contains("   at ") && !inText.Contains(".cs:line"),
       "an unexpected error inside a command is reported the same way, without the program's inner workings - code " + inCode);
    var calm = new StringWriter();
    Ok(Cli.Guarded(() => 0, calm) == 0 && Cli.Guarded(() => 2, calm) == 2 && calm.ToString() == "", "a command that ends in the ordinary way is passed through untouched, whatever its code");

    // A working folder that cannot be deleted after an email fails is named in the log.
    string heldDir = Path.Combine(dir, "held");
    Directory.CreateDirectory(heldDir);
    MakeEmail(Path.Combine(heldDir, "Letter.eml"), "Letter");
    string workRoot = Path.Combine(dir, "work");
    var holding = new FakeMail { FailPartWay = true, KeepHold = true };
    var heldRes = Converter.Run(new[] { heldDir }, engine, new ConvertOptions(TimeZone: "UTC", WorkRoot: workRoot), new DateTime(2026, 12, 4, 21, 0, 0), holding);
    string heldLog = string.Join("\n", heldRes.Log);
    string leftover = Directory.Exists(workRoot) ? Directory.GetDirectories(workRoot).FirstOrDefault() ?? "" : "";
    Ok(leftover != "" && heldLog.Contains("NOT CONVERTED: the email's page could not be drawn (test)") && heldLog.Split('\n').Any(l => l.Contains("CHECK") && l.Contains("the working folder could not be deleted") && l.Contains(leftover)),
       "when an email fails and something still holds a file in its working folder, the log says the folder could not be deleted and where it is");
    holding.LetGo();
    var after = Converter.Run(new[] { heldDir }, engine, new ConvertOptions(TimeZone: "UTC", WorkRoot: workRoot), new DateTime(2026, 12, 4, 21, 1, 0), new FakeMail());
    Ok(!Directory.Exists(leftover) && !string.Join("\n", after.Log).Contains("could not be deleted"), "the next run removes it, and says nothing of the kind when nothing is left");

    // A container in the newer layout whose one part claims a size no file can have.
    byte[] v4 = new byte[3 * 4096];
    new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(v4, 0);
    void Put16(int at, int value) { v4[at] = (byte)value; v4[at + 1] = (byte)(value >> 8); }
    void Put32(int at, uint value) => BitConverter.TryWriteBytes(v4.AsSpan(at, 4), value);
    Put16(24, 0x3E); Put16(26, 4); Put16(28, 0xFFFE); Put16(30, 12); Put16(32, 6);
    Put32(40, 1); Put32(44, 1); Put32(48, 1); Put32(56, 4096); Put32(60, 0xFFFFFFFE); Put32(64, 0); Put32(68, 0xFFFFFFFE); Put32(72, 0); Put32(76, 0);
    for (int i = 1; i < 109; i++) Put32(76 + i * 4, 0xFFFFFFFF);
    for (int i = 0; i < 1024; i++) Put32(4096 + i * 4, i == 0 ? 0xFFFFFFFD : i == 1 ? 0xFFFFFFFE : 0xFFFFFFFF);
    int entries = 2 * 4096;
    for (int i = 0; i < 32; i++) { Put32(entries + i * 128 + 68, 0xFFFFFFFF); Put32(entries + i * 128 + 72, 0xFFFFFFFF); Put32(entries + i * 128 + 76, 0xFFFFFFFF); }
    System.Text.Encoding.Unicode.GetBytes("Root Entry").CopyTo(v4, entries); Put16(entries + 64, 22); v4[entries + 66] = 5; v4[entries + 67] = 1; Put32(entries + 76, 1); Put32(entries + 116, 0xFFFFFFFE);
    System.Text.Encoding.Unicode.GetBytes("S").CopyTo(v4, entries + 128); Put16(entries + 128 + 64, 4); v4[entries + 128 + 66] = 2; v4[entries + 128 + 67] = 1;
    BitConverter.TryWriteBytes(v4.AsSpan(entries + 128 + 120, 8), 0x8000000000000000UL);
    string impossible = "";
    try { CompoundFile.Read(v4); } catch (Exception e) { impossible = e.GetType().Name + ": " + e.Message; }
    Ok(impossible.StartsWith("ToolException") && impossible.Contains("damaged"), "a container whose part claims a size no file can have is refused as damaged, in plain words - got: " + impossible);
    BitConverter.TryWriteBytes(v4.AsSpan(entries + 128 + 120, 8), 0UL);
    Ok(CompoundFile.Read(v4).Children.Single().Name == "S", "the same container with a true size is read");

    // Rich text nested more deeply than was once allowed for.
    byte[] RtfOf(int deep) => System.Text.Encoding.ASCII.GetBytes(@"{\rtf1\ansi Before " + new string('{', deep) + "the middle" + new string('}', deep) + " and after.}");
    string nestedWords = Rtf.ToText(RtfOf(2100));
    Ok(nestedWords.Contains("Before") && nestedWords.Contains("the middle") && nestedWords.Contains("and after."), "a rich-text body nested 2,100 deep is read to its end, not cut off part-way - got: " + nestedWords.Trim());
    string tooDeep = "";
    try { Rtf.ToText(RtfOf(Rtf.MostNesting + 10)); } catch (ToolException e) { tooDeep = e.Message; }
    Ok(tooDeep.Contains("nested"), "one nested beyond what this program reads is refused in plain words, and is not cut short without a word");
    var deepMsg = new MsgMaker().Text(0x0037, "The gate").Text(0x1000, "The plain words.").Bytes(0x1009, MsgMaker.CompressRtf(RtfOf(Rtf.MostNesting + 10))).Build();
    string deepMsgPath = Path.Combine(dir, "Deep rich text.msg");
    File.WriteAllBytes(deepMsgPath, deepMsg);
    var deepRead = MsgReader.Read(deepMsgPath);
    Ok(deepRead.TextBody.Contains("The plain words.") && deepRead.Notes.Any(n => n.StartsWith("CHECK THIS FILE") && n.Contains("nested") && n.Contains("only the plain-text body is shown")),
       "an Outlook message with such a body is still read: its plain-text body is shown and the log marks the file and says why");

    // An Outlook message that holds its body twice, as HTML and as rich text, where the two do not say the same.
    Mail Both(string html, string rtf)
    {
        string path = Path.Combine(dir, $"Both {Guid.NewGuid():N}.msg");
        File.WriteAllBytes(path, new MsgMaker().Text(0x0037, "The fence").Text(0x1000, "plain").Bytes(0x1013, System.Text.Encoding.UTF8.GetBytes(html)).Number(0x3FDE, 65001)
            .Bytes(0x1009, MsgMaker.CompressRtf(System.Text.Encoding.ASCII.GetBytes(rtf))).Build());
        return MsgReader.Read(path);
    }
    var differ = Both("<p>Dear Sam,</p><p>Regards, Alex</p>", @"{\rtf1\ansi Dear Sam,\par I agree to pay $5,000.\par Regards, Alex}");
    Ok(differ.HtmlBody.Contains("Dear Sam") && differ.Notes.Any(n => n.StartsWith("CHECK THIS FILE") && n.Contains("rich text") && n.Contains("agree") && n.Contains("5,000")),
       "where the rich-text body holds words that the HTML body does not, the page is still drawn from the HTML, and the log marks the file and gives the words");
    var agree = Both("<p>Dear Sam,</p><p>I agree to pay <b>$5,000</b>.</p><p>Regards, Alex</p>", @"{\rtf1\ansi Dear Sam,\par I agree to pay {\b $5,000}.\par Regards, Alex}");
    var htmlHasMore = Both("<p>Dear Sam,</p><p>I agree to pay $5,000.</p><p>Regards, Alex</p>", @"{\rtf1\ansi Dear Sam,\par Regards, Alex}");
    Ok(!agree.Notes.Any(n => n.Contains("rich text")) && htmlHasMore.Notes.Any(n => n.StartsWith("CHECK THIS FILE") && n.Contains("word(s) of the HTML are not in the rich text") && n.Contains("'agree'")),
       "where the two say the same there is no such note; where the HTML says more than the rich text, that is a difference too, and the file is marked");

    // The folders the self-test leaves in the temporary folder.
    string temp = Path.Combine(dir, "temp");
    foreach (var name in new[] { "Annexsure selftest 20261201 090000", "Annexsure selftest 20261202 090000", "Annexsure selftest 20261203 090000", "Annexsure selftest notes", "Annexsure selftest 20261201 090000 copy", "Other folder" })
    {
        Directory.CreateDirectory(Path.Combine(temp, name));
        File.WriteAllText(Path.Combine(temp, name, "a.pdf"), "x");
    }
    File.WriteAllText(Path.Combine(temp, "Annexsure selftest 20261204 090000"), "a file, not a folder");
    string current = SelfTestFolder.Path(temp, new DateTime(2026, 12, 3, 9, 0, 0));
    int removed = SelfTestFolder.RemoveEarlier(temp, current);
    Ok(current == Path.Combine(temp, "Annexsure selftest 20261203 090000") && removed == 2
       && Directory.GetFileSystemEntries(temp).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)
           .SequenceEqual(new[] { "Annexsure selftest 20261201 090000 copy", "Annexsure selftest 20261203 090000", "Annexsure selftest 20261204 090000", "Annexsure selftest notes", "Other folder" }),
       "the self-test removes the folders earlier self-tests left, and nothing else: not its own, not a folder merely named alike, not a file");
    Ok(SelfTestFolder.RemoveEarlier(Path.Combine(temp, "no such folder"), current) == 0, "and a temporary folder that is not there is no trouble");
}

Console.WriteLine("--- from the trial: the zone's offset, a date with no zone, an attached email's name, a folder with nothing to list ---");
{
    string dir = Path.Combine(root, "trial findings");
    Directory.CreateDirectory(dir);
    var engine = new FakeEngine();
    string Email(string name, string date, params string[] rest)
    {
        string path = Path.Combine(dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join("\r\n", new[] { "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: The fence" }.Concat(date == "" ? Array.Empty<string>() : new[] { "Date: " + date })
            .Concat(rest.Length > 0 ? rest : new[] { "Content-Type: text/plain; charset=utf-8", "", "An invented email about a fence." })) + "\r\n");
        return path;
    }
    string LogOf(string path, string zone) => string.Join("\n", Converter.Run(new[] { path }, engine, new ConvertOptions(TimeZone: zone), new DateTime(2026, 12, 4, 19, 0, 0), new FakeMail()).Log);

    // 1. The zone's name as Windows gives it says 'Standard Time' the year round, so the offset is given beside it.
    string summer = LogOf(Email("zone/Summer.eml", "Fri, 4 Dec 2026 09:15:00 +0800"), "AUS Eastern Standard Time");
    Ok(summer.Split('\n').Any(l => l.Contains("in the time zone 'AUS Eastern Standard Time'") && l.Contains("UTC+10:00") && l.Contains("UTC+11:00") && l.Contains("daylight saving")),
       "the log's opening line gives the zone's offset beside its name, and its offset during daylight saving where it has one");
    Ok(summer.Split('\n').Any(l => l.Contains("The sent time is shown in the time zone 'AUS Eastern Standard Time'") && l.Contains("UTC+11:00 on that date")),
       "the note for an email sent in December says the zone was at UTC+11:00 on that date, whatever the zone's name suggests");
    string winter = LogOf(Email("zone/Winter.eml", "Sat, 4 Jul 2026 09:15:00 +0800"), "AUS Eastern Standard Time");
    string perth = LogOf(Email("zone/Perth.eml", "Fri, 4 Dec 2026 09:15:00 +1100"), "Australia/Perth");
    Ok(winter.Split('\n').Any(l => l.Contains("The sent time is shown in the time zone") && l.Contains("UTC+10:00 on that date"))
       && perth.Split('\n').Any(l => l.Contains("in the time zone 'Australia/Perth'") && l.Contains("UTC+08:00") && !l.Contains("daylight saving") && !l.Contains("UTC+09:00")),
       "one sent in July is at UTC+10:00, and a zone without daylight saving is given its one offset");
    Ok(MailTime.Offsets(MailTime.Resolve("+05:30").Zone, 2026) == "UTC+05:30" && MailTime.Offsets(MailTime.Resolve("UTC").Zone, 2026) == "UTC+00:00"
       && MailTime.Offsets(MailTime.Resolve("Europe/London").Zone, 2026) == "UTC+00:00, and UTC+01:00 during daylight saving",
       "the offsets are given the same way for a fixed offset, for UTC, and for a zone north of the equator");

    // 2. An email whose date has no zone is shown as written, so the log does not also say its time is shown in a zone.
    string unzoned = LogOf(Email("no zone/No zone.eml", "Fri, 4 Dec 2026 09:15:00"), "");
    Ok(!unzoned.Contains("The sent time is shown in the time zone") && unzoned.Split('\n').Count(l => l.Contains("The Date header has no time zone; it is shown as written.")) == 1,
       "for an email whose date has no time zone, the log says once that the time is shown as written, and does not also say it is shown in a zone");
    Ok(unzoned.Split('\n').Any(l => l.StartsWith("Where an email records a time zone, its sent time is shown in the time zone '")) && !unzoned.Contains("Sent times of emails are shown"),
       "and the opening line speaks only of emails that record a zone");
    string undated = LogOf(Email("no zone/No date.eml", ""), "UTC");
    Ok(!undated.Contains("The sent time is shown in the time zone") && undated.Contains("The email has no Date header"), "nor is it said of an email with no date at all");

    // 3. An email attached to an email, with no file name of its own, is named from its subject.
    string[] Carrying(string innerSubject) => new[]
    {
        "MIME-Version: 1.0", "Content-Type: multipart/mixed; boundary=\"mix\"", "", "--mix", "Content-Type: text/plain; charset=utf-8", "", "An email is attached.",
        "--mix", "Content-Type: message/rfc822", "", "From: Sam Example <sam@example.net>", innerSubject, "Date: Thu, 3 Dec 2026 10:00:00 +1100", "", "The words of the attached email.",
        "--mix--",
    };
    var carried = Converter.Run(new[] { Email("attached/Carrier.eml", "Fri, 4 Dec 2026 09:15:00 +1100", Carrying("Subject: =?utf-8?Q?Re:_The_fence_/_gate=3F?=")) }, engine, new ConvertOptions(TimeZone: "UTC"),
        new DateTime(2026, 12, 4, 19, 0, 0), new FakeMail());
    string carriedLog = string.Join("\n", carried.Log);
    string carriedFolder = Path.Combine(carried.OutputFolder ?? dir, "Carrier (from eml) - attachments");
    var carriedFiles = Directory.Exists(carriedFolder) ? Directory.GetFiles(carriedFolder).Select(f => Path.GetFileName(f)!).ToList() : new List<string>();
    Ok(carriedFiles.Count == 1 && carriedFiles[0] == AttachmentFiles.SafeName("Re: The fence / gate?.eml") && carriedFiles[0].StartsWith("Re") && carriedFiles[0].Contains("The fence") && carriedFiles[0].EndsWith(".eml")
       && !carriedFiles[0].Contains('/') && !carriedFiles[0].Contains('?') && !carriedFiles[0].Contains("attached message"),
       "an email attached to an email is saved under its own subject, cleaned as any attachment's name is - saved as: " + string.Join(", ", carriedFiles));
    Ok(carriedLog.Split('\n').Any(l => l.Contains(carriedFiles.FirstOrDefault() ?? "(none)") && l.Contains("is itself an email") && l.Contains("drag it onto the program")),
       "the log says that the attachment is itself an email, and that it can be converted in its turn");
    var bare = Converter.Run(new[] { Email("attached bare/Carrier.eml", "Fri, 4 Dec 2026 09:15:00 +1100", Carrying("X-Invented: nothing")) }, engine, new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 4, 19, 0, 0), new FakeMail());
    Ok(File.Exists(Path.Combine(bare.OutputFolder ?? dir, "Carrier (from eml) - attachments", "attached message.eml")), "one with no subject keeps the name 'attached message.eml'");
    // One that the sender gave a name of another kind is still known for an email by what the email says it is.
    var misnamed = Converter.Run(new[] { Email("attached misnamed/Carrier.eml", "Fri, 4 Dec 2026 09:15:00 +1100", Carrying("Subject: The gate").Select(l => l == "Content-Type: message/rfc822" ? "Content-Type: message/rfc822; name=\"forwarded.txt\"" : l).ToArray()) },
        engine, new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 4, 19, 0, 0), new FakeMail());
    Ok(string.Join("\n", misnamed.Log).Contains("Attachment 'forwarded.txt' is itself an email."), "an attached email that was given a name of another kind is still said to be an email");
    string plainLog = LogOf(Email("attached none/Plain.eml", "Fri, 4 Dec 2026 09:15:00 +1100"), "UTC");
    Ok(!plainLog.Contains("is itself an email"), "an email with no email attached gets no such note");

    // 4. A folder with nothing to list makes no list.
    string Drag(string folder, out int code, params string[] verb)
    {
        var said = new StringWriter();
        code = Cli.Run(verb.Append(folder).ToArray(), engine, said, null, null, new FakeMail());
        return said.ToString();
    }
    string empty = Path.Combine(dir, "empty folder");
    Directory.CreateDirectory(empty);
    File.WriteAllText(Path.Combine(empty, "notes.txt"), "not a document");
    string emptySaid = Drag(empty, out int emptyCode);
    Ok(Directory.GetFiles(empty).Length == 1 && emptySaid.Contains("There is nothing to list") && !emptySaid.Contains("Made:") && !emptySaid.Contains("drag them onto the program") && emptyCode == 0,
       "a folder with no PDFs or pictures makes no list, and the program says there is nothing to list");
    string only = Path.Combine(dir, "only to convert");
    Directory.CreateDirectory(only);
    MakeLetter(Path.Combine(only, "Letter.docx"));
    File.Copy(Email("zone/Summer.eml", "Fri, 4 Dec 2026 09:15:00 +0800"), Path.Combine(only, "A reply.eml"));
    string onlySaid = Drag(only, out int onlyCode);
    Ok(Directory.GetFiles(only).Length == 2 && onlySaid.Contains("There is nothing to list") && !onlySaid.Contains("Made:") && onlySaid.Contains("  A reply.eml") && onlySaid.Contains("  Letter.docx")
       && onlySaid.Contains("Emails (.eml, .msg): drag them onto the program to convert them.") && onlySaid.Contains("Open each in Word and save it as a PDF.") && onlySaid.Contains("drag the folder onto the program again") && onlyCode == 0,
       "a folder with only Word documents and emails makes no list either: it says so, names them, and says to drag the emails onto the program and to save the Word documents as PDFs in Word");
    string blankSaid = Drag(empty, out int blankCode, "template");
    Ok(blankCode == 0 && blankSaid.Contains("Made:") && File.Exists(Path.Combine(empty, "Bundle list (blank).xlsx")), "the 'template' command still makes a blank list in a folder with nothing to list");
    File.WriteAllText(Path.Combine(only, "1 Lease.pdf"), "pages: 595x842");
    string someSaid = Drag(only, out int someCode);
    Ok(someCode == 0 && File.Exists(Path.Combine(only, "Bundle list.xlsx")) && someSaid.Contains("Made:") && !someSaid.Contains("There is nothing to list") && someSaid.Contains("  Letter.docx") && someSaid.Contains("check every date in the PDF against the original"),
       "and a folder with one PDF among them gets its list as before, with the others named as still to be turned into PDFs");
}

Console.WriteLine("--- the second review: figures that are not the plain ten ---");
{
    string dir = Path.Combine(root, "other figures");
    Directory.CreateDirectory(dir);
    var engine = new FakeEngine();
    // A date written with figures of another script. The pattern for a figure took any script's, and the reading of the number took only the plain ten.
    string[] dates =
    {
        "Fri, \u0664 Dec 2026 09:15:00 +1100",              // the day in Arabic-Indic figures (the reviewer's)
        "Fri, \uFF14 Dec 2026 09:15:00 +1100",              // the day in full-width figures (the reviewer's)
        "Fri, 4 Dec 2026 09:15:00 +\u0661\u0661\u0660\u0660",   // the offset (the reviewer's)
        "Fri, 4 Dec \u0662\u0660\u0662\u0666 09:15:00 +1100",   // the year
        "Fri, 4 Dec 2026 \u0660\u0669:\u0661\u0665:\u0660\u0660 +1100",   // the time
        "Fri, 4 Dec 2026 09:15:\u0967\u0966 +1100",          // the seconds, in Devanagari figures
        "Fri, \u0664 Dec \u0662\u0660\u0662\u0666 \u0660\u0669:\u0661\u0665 +\u0661\u0661\u0660\u0660",   // all of it
    };
    var faults = new List<string>();
    foreach (string date in dates)
    {
        try { var read = EmlReader.ParseDate(date); if (read.When != null && read.HasZone && date.Contains('\u0664')) faults.Add($"'{date}' was read as {read.When}"); }
        catch (Exception e) { faults.Add($"'{date}' gave {e.GetType().Name}"); }
    }
    Ok(faults.Count == 0, "a date with a figure that is not one of the plain ten is not read as a date, and gives no error" + (faults.Count == 0 ? "" : " - " + string.Join("; ", faults)));
    var offsetOnly = EmlReader.ParseDate(dates[2]);
    Ok(EmlReader.ParseDate("Fri, 4 Dec 2026 09:15:00 +1100").When == new DateTimeOffset(2026, 12, 4, 9, 15, 0, TimeSpan.FromHours(11)) && !offsetOnly.HasZone,
       "a date in plain figures is read as before; one whose offset alone is in other figures is not given a zone it does not plainly state");
    int n = 0;
    foreach (string date in new[] { dates[0], dates[1], dates[2] })
    {
        string path = Path.Combine(dir, $"Figures {++n}.eml");
        File.WriteAllText(path, string.Join("\r\n", "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: The fence", "Date: " + date, "Content-Type: text/plain; charset=utf-8", "", "An invented email.", ""));
        var mail = new FakeMail();
        var res = Converter.Run(new[] { path }, engine, new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 4, 19, n, 0), mail);
        string log = string.Join("\n", res.Log);
        Ok(res.ExitCode == 0 && log.Contains("Converted: 1.") && !log.Contains("unexpected error") && mail.Pages.Count == 1 && mail.Lines(0).Any(l => l.Contains("As recorded in the email: " + date)),
           $"an email dated that way is converted, with its date shown as written ({n} of 3)");
    }
    // The same fault in the time zone given to the program.
    string zoneFault = "";
    try { MailTime.Resolve("+\u0661\u0660:\u0660\u0660"); zoneFault = "accepted"; } catch (ToolException e) { zoneFault = e.Message; } catch (Exception e) { zoneFault = e.GetType().Name; }
    Ok(zoneFault.Contains("is not one this program knows") && MailTime.Resolve("+10:00").Zone.BaseUtcOffset == TimeSpan.FromHours(10),
       "a time zone given as an offset in other figures is refused in plain words, as any zone the program does not know is - got: " + zoneFault);
    // And in the mark on a saved attachment.
    string marked = Path.Combine(dir, "marked.txt");
    File.WriteAllText(marked, "x");
    bool markRead = true; string markFault = "";
    try { File.WriteAllText(marked + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=\u0663\r\n"); markRead = AttachmentFiles.IsMarked(marked); } catch (Exception e) { markFault = e.GetType().Name; }
    Ok(markFault == "" && !markRead, "a mark whose zone is written in other figures is not taken for the mark, and gives no error " + markFault);
}

Console.WriteLine("--- the second review: a PDF that fails its text check is not handed over (what Core decides, with a stand-in for the page drawer) ---");
{
    // These tests give Core a stand-in for the page drawer, one that can be told to lose words. They show what Core decides when a PDF fails its check: to have the page
    // drawn again, to keep the second PDF or none, and what the log says. They do not show the real page drawer failing a check or drawing a page again. That is shown
    // by the program's self-test, with a table that does not fit a page ('102 long words of wide letters in one cell'), which the tests here cannot do.
    string dir = Path.Combine(root, "failed text check");
    var engine = new FakeEngine();
    var when = new DateTime(2026, 12, 5, 9, 0, 0);
    int run = 0;
    const string table = "<table><tr><td>Rent</td><td>$400</td></tr><tr><td>Bond</td><td>$1,600</td></tr></table>";
    string Email(string folder, string name, string html, bool attachment = false)
    {
        string path = Path.Combine(dir, folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string[] head = { "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: " + Path.GetFileNameWithoutExtension(name), "Date: Fri, 4 Dec 2026 09:15:00 +1100", "MIME-Version: 1.0" };
        File.WriteAllText(path, string.Join("\r\n", attachment
            ? head.Concat(new[] { "Content-Type: multipart/mixed; boundary=\"mix\"", "", "--mix", "Content-Type: text/html; charset=utf-8", "", html,
                "--mix", "Content-Type: text/plain", "Content-Disposition: attachment; filename=\"notes.txt\"", "", "Invented notes.", "--mix--", "" })
            : head.Concat(new[] { "Content-Type: text/html; charset=utf-8", "", html, "" })));
        return path;
    }
    (ConvertResult Result, string Log, FakeMail Mail) Convert(FakeMail mail, params string[] paths)
    {
        var result = Converter.Run(paths, engine, new ConvertOptions(TimeZone: "UTC"), when.AddMinutes(++run), mail);
        return (result, string.Join("\n", result.Log), mail);
    }

    // The words go missing only while the table is drawn as a table, as they would if a row ran off the foot of a page.
    var redrawn = Convert(new FakeMail { DropWhereTabled = "$1,600" }, Email("redrawn", "Rent.eml", $"<p>Dear Sam,</p>{table}<p>Regards, Alex</p>"));
    string redrawnPdf = Path.Combine(redrawn.Result.OutputFolder ?? dir, "Rent (from eml).pdf");
    Ok(redrawn.Result.ExitCode == 0 && File.Exists(redrawnPdf) && redrawn.Mail.Pages.Count == 2 && redrawn.Mail.Pages[0].OfType<MailTable>().Count() == 1 && !redrawn.Mail.Pages[1].OfType<MailTable>().Any()
       && MailLayout.Text(redrawn.Mail.Pages[1]).Contains("$1,600") && File.ReadAllText(redrawnPdf) == "pages: 595x842",
       "where the PDF fails its text check and the page has a table, the page is drawn again with every table set out as paragraphs, and that PDF is the one handed over");
    Ok(redrawn.Log.Contains("Text check: all") && !redrawn.Log.Contains("NOT CONVERTED") && redrawn.Log.Split('\n').Any(l => l.Contains("CHECK THIS FILE") && l.Contains("drawn again") && l.Contains("1 table(s)") && l.Contains("set out as ordinary paragraphs")),
       "the log says the page was drawn again and why, marks the file, and gives the text check of the PDF that was kept");

    // The words go missing however the page is drawn.
    var lost = Convert(new FakeMail { Drop = "$1,600" }, Email("lost", "Rent.eml", $"<p>Dear Sam,</p>{table}<p>Regards, Alex</p>", attachment: true));
    Ok(lost.Result.ExitCode == 1 && lost.Result.OutputFolder == null && lost.Mail.Pages.Count == 2 && !Directory.GetFiles(Path.Combine(dir, "lost"), "*.pdf", SearchOption.AllDirectories).Any()
       && !Directory.GetDirectories(Path.Combine(dir, "lost")).Any() && !Directory.GetFiles(Path.Combine(dir, "lost"), "notes.txt", SearchOption.AllDirectories).Any(),
       "where the second drawing fails the check too, no PDF is handed over and no attachment is saved: the run leaves only its log");
    Ok(lost.Log.Contains("  NOT CONVERTED: the text check failed") && lost.Log.Contains("drawn again with every table set out as paragraphs") && lost.Log.Contains("so no PDF was made of it") && lost.Log.Contains("the email has '")
       && lost.Log.Contains("Converted: 0.  Not converted: 1.") && !lost.Log.Contains("-> Rent (from eml).pdf"),
       "the file is listed as not converted, and the log says why: the check failed, on both drawings, and where the text differs");
    var noTable = Convert(new FakeMail { Drop = "Regards," }, Email("no table", "Plain.eml", "<p>Dear Sam,</p><p>Regards, Alex</p>"));
    Ok(noTable.Result.ExitCode == 1 && noTable.Mail.Pages.Count == 1 && noTable.Log.Contains("  NOT CONVERTED: the text check failed") && !noTable.Log.Contains("drawn again") && noTable.Log.Contains("so no PDF was made of it"),
       "a page with no table is not drawn a second time: there is nothing to set out differently, and the file is listed as not converted");

    // Among others: the files either side convert, and the run's code says that not all did.
    var faulty = new FakeMail { Drop = "MISSING-WORD" };
    var among = Convert(faulty, Email("among", "1 First.eml", "<p>Dear Sam,</p>"), Email("among", "2 Second.eml", "<p>Dear Sam, MISSING-WORD here.</p>"), Email("among", "3 Third.eml", "<p>Regards, Alex</p>", attachment: true));
    string amongOut = among.Result.OutputFolder ?? dir;
    Ok(among.Result.ExitCode == 1 && Directory.GetFiles(amongOut, "*.pdf").Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(new[] { "1 First (from eml).pdf", "3 Third (from eml).pdf" })
       && File.Exists(Path.Combine(amongOut, "3 Third (from eml) - attachments", "notes.txt")) && among.Log.Contains("Converted: 2.  Not converted: 1."),
       "one such file among three does not stop the others: they are converted, the count says one was not, and the program ends with code 1, as for any file that is not converted");
    var sound = Convert(new FakeMail(), Email("sound", "Rent.eml", $"<p>Dear Sam,</p>{table}<p>Regards, Alex</p>"));
    Ok(sound.Result.ExitCode == 0 && sound.Mail.Pages.Count == 1 && sound.Mail.Pages[0].OfType<MailTable>().Count() == 1 && !sound.Log.Contains("drawn again") && !sound.Log.Contains("CHECK THIS FILE"),
       "an email whose PDF passes its check is drawn once, its table as a table, and nothing is marked");
    Ok(MailLayout.WithoutOversizeTables(sound.Mail.Pages[0], out int some).OfType<MailTable>().Count() == 1 && some == 0
       && !MailLayout.WithoutOversizeTables(sound.Mail.Pages[0], out int all, every: true).OfType<MailTable>().Any() && all == 1,
       "setting out every table leaves none as a table and counts each, where the ordinary rule leaves a small table alone");
}

Console.WriteLine("--- the second review: the bodies of an Outlook message are compared in order, the plain text among them ---");
{
    string dir = Path.Combine(root, "bodies in order");
    Directory.CreateDirectory(dir);
    double reading = 0;
    Mail Message(string? html, string? rtf, string plain)
    {
        string path = Path.Combine(dir, $"Bodies {Guid.NewGuid():N}.msg");
        var maker = new MsgMaker().Text(0x0037, "The fence").Text(0x1000, plain);
        if (html != null) maker = maker.Bytes(0x1013, System.Text.Encoding.UTF8.GetBytes(html)).Number(0x3FDE, 65001);
        if (rtf != null) maker = maker.Bytes(0x1009, MsgMaker.CompressRtf(System.Text.Encoding.ASCII.GetBytes(rtf)));
        File.WriteAllBytes(path, maker.Build());
        // Only the reading is timed: the test's own packing of rich text is slow, and is no part of the program.
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var read = MsgReader.Read(path);
        reading = watch.Elapsed.TotalSeconds;
        return read;
    }
    // A difference in the rich text marks the file. One in the plain text is a plain note.
    bool Says(Mail mail, string which, params string[] words) => mail.Notes.Any(n => n.StartsWith("CHECK THIS FILE") == which.Contains("rich text") && n.Contains(which) && n.Contains("not in the same order") && words.All(n.Contains));
    bool Silent(Mail mail) => !mail.Notes.Any(n => n.Contains("not in the same order"));

    // The same words in another order say another thing.
    var swapped = Message("<p>Sam owes Alex $5,000.</p>", @"{\rtf1\ansi Alex owes Sam $5,000.}", "Sam owes Alex $5,000.");
    Ok(swapped.HtmlBody.Contains("Sam owes Alex") && Says(swapped, "of the rich text"), "rich text that holds the HTML's words in another order ('Alex owes Sam' for 'Sam owes Alex') is noted, and the file marked");
    var sums = Message("<p>Pay $5,000 on 1 March and $500 on 1 April.</p>", @"{\rtf1\ansi Pay $500 on 1 March and $5,000 on 1 April.}", "Pay $5,000 on 1 March and $500 on 1 April.");
    var moved = Message("<p>I do not agree. I will pay.</p>", @"{\rtf1\ansi I do agree. I will not pay.}", "I do not agree. I will pay.");
    Ok(Says(sums, "of the rich text") && Says(moved, "of the rich text", "'not'"), "so are two sums that have changed places, and a 'not' that has moved from one sentence to the next");

    // The plain-text body is a third telling of the email, which a mail program set to plain text shows.
    var plainDiffers = Message("<p>Sam owes Alex $5,000.</p>", @"{\rtf1\ansi Sam owes Alex $5,000.}", "Sam owes Alex nothing at all.");
    Ok(Says(plainDiffers, "of the plain text", "'nothing'") && !plainDiffers.Notes.Any(n => n.Contains("of the rich text")),
       "a plain-text body that says something the HTML does not is noted, in a plain note that does not mark the file, where the rich text agrees with the HTML and is not remarked on");
    Ok(!plainDiffers.Notes.Any(n => n.StartsWith("CHECK THIS FILE")) && swapped.Notes.Count(n => n.StartsWith("CHECK THIS FILE")) == 1, "the file is marked for rich text in another order, and not for the plain text");
    var plainOnly = Message("<p>Sam owes Alex $5,000.</p>", null, "Alex owes Sam $5,000.");
    var plainExtra = Message("<p>Dear Sam,</p><p>Regards, Alex</p>", null, "Dear Sam,\r\nI agree to pay $5,000.\r\nRegards, Alex");
    Ok(Says(plainOnly, "of the plain text") && Says(plainExtra, "of the plain text", "'agree'", "'$5,000'"), "that holds where the message has no rich text at all, for words in another order and for words the HTML lacks");
    var wrappedDiffers = Message(null, @"{\rtf1\ansi\fromhtml1 {\*\htmltag64 <p>}\htmlrtf {\htmlrtf0 Sam owes Alex $5,000.{\*\htmltag72 </p>}\htmlrtf \par}\htmlrtf0 }", "Alex owes Sam $5,000.");
    Ok(wrappedDiffers.HtmlBody.Contains("Sam owes Alex") && Says(wrappedDiffers, "of the plain text"), "and where the HTML drawn is the one wrapped inside the rich text");

    // A message drawn from its plain text, whose rich text says something else.
    var richOnly = Message(null, @"{\rtf1\ansi Alex owes Sam $5,000.}", "Sam owes Alex $5,000.");
    Ok(richOnly.HtmlBody == "" && richOnly.TextBody.Contains("Sam owes Alex") && richOnly.Notes.Any(n => n.StartsWith("CHECK THIS FILE") && n.Contains("of the rich text") && n.Contains("not in the plain text, or not in the same order")),
       "a message with no HTML is drawn from its plain text, and rich text that tells it differently is noted against that");

    // What must raise nothing: the differences a mail program itself makes between the bodies it writes.
    var same = Message("<p>Dear Sam,</p><p>I agree to pay <b>$5,000</b> on 1&nbsp;March.</p><p>Regards,<br>Alex</p>", @"{\rtf1\ansi Dear Sam,\par I agree to pay {\b $5,000} on 1 March.\par Regards,\line Alex}", "Dear Sam,\r\n\r\nI agree to pay $5,000 on 1 March.\r\n\r\nRegards,\r\nAlex");
    var htmlMore = Message("<p>Dear Sam,</p><p>I agree to pay $5,000.</p><p>Regards, Alex</p>", @"{\rtf1\ansi Dear Sam,\par Regards, Alex}", "Dear Sam,\r\nRegards, Alex");
    var asOutlookWritesIt = Message("<p>Dear Sam, see <a href=\"https://example.org/lease\">the lease</a> or write to <a href=\"mailto:alex.sample@example.org\">Alex</a>.</p><p><img src=\"cid:image001.png@01DB0000.00000000\"></p><p>Regards, Alex</p>",
        null, "Dear Sam, see the lease<https://example.org/lease> or write to Alex<mailto:alex.sample@example.org>.\r\n\r\n[cid:image001.png@01DB0000.00000000]\r\n\r\nRegards, Alex");
    Ok(Silent(same) && Silent(asOutlookWritesIt) && Says(htmlMore, "of the HTML are not in the rich text", "'agree'") && Says(htmlMore, "of the HTML are not in the plain text", "'agree'"),
       "bodies that say the same raise nothing: not for formatting or spacing, and not for the way Outlook writes a link, an address and a picture's place into plain text; where the HTML says more than the others, that is noted as a difference"
       + (Silent(asOutlookWritesIt) ? "" : " - " + asOutlookWritesIt.Notes.FirstOrDefault(n => n.Contains("not in the same order"))));
    string longBody = string.Concat(Enumerable.Range(0, 60_000).Select(i => $"word{i} "));
    // Timed at half that size as well, and judged by how the time grows, not by a number of seconds.
    string Numbered(string stem, int n) => string.Concat(Enumerable.Range(0, n).Select(i => $"{stem}{i} "));
    Mail big = null!;
    var threeBodies = Grows(
        () => { Message($"<p>{Numbered("word", 30_000)}</p>", @"{\rtf1\ansi " + Numbered("other", 30_000) + "}", Backwards(30_000)); return reading; },
        () => { big = Message($"<p>{longBody}</p>", @"{\rtf1\ansi " + Numbered("other", 60_000) + "}", Backwards(60_000)); return reading; });
    Ok(threeBodies.Even && Says(big, "of the rich text", "60,000 word(s)") && Says(big, "of the plain text"),
       $"three bodies of 60,000 words each, none like another, are read and compared in about twice the time that three of 30,000 take, not four times ({threeBodies.Once:0.0} s and {threeBodies.Twice:0.0} s)");
    // Two bodies, the one holding the other's words in the opposite order, at that size and at twice that size. Without rich text, which the test's own packing of it would make slow.
    string Backwards(int n) => string.Concat(Enumerable.Range(0, n).Select(i => $"word{n - 1 - i} "));
    Mail twoBodies = null!, twoLonger = null!;
    var backwards = Grows(
        () => { twoBodies = Message($"<p>{longBody}</p>", null, Backwards(60_000)); return reading; },
        () => { twoLonger = Message("<p>" + Numbered("word", 120_000) + "</p>", null, Backwards(120_000)); return reading; });
    Ok(backwards.Even && Says(twoBodies, "of the plain text", "59,999 word(s)") && Says(twoLonger, "of the plain text", "119,999 word(s)"),
       $"two bodies of 60,000 words, one holding the other's words backwards, are compared, and two of 120,000 in about twice as long, not four times ({backwards.Once:0.0} s and {backwards.Twice:0.0} s)");
}

Console.WriteLine("--- the second review: a saved attachment that is gone before it is put in its place ---");
{
    string dir = Path.Combine(root, "attachment gone");
    Directory.CreateDirectory(dir);
    var engine = new FakeEngine();
    string Email(string name, params string[] attached)
    {
        string path = Path.Combine(dir, name);
        var lines = new List<string> { "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: " + Path.GetFileNameWithoutExtension(name), "Date: Fri, 4 Dec 2026 09:15:00 +1100",
            "MIME-Version: 1.0", "Content-Type: multipart/mixed; boundary=\"mix\"", "", "--mix", "Content-Type: text/plain; charset=utf-8", "", "Files are attached." };
        foreach (string file in attached) lines.AddRange(new[] { "--mix", "Content-Type: text/plain", $"Content-Disposition: attachment; filename=\"{file}\"", "", "Invented words in " + file });
        lines.AddRange(new[] { "--mix--", "" });
        File.WriteAllText(path, string.Join("\r\n", lines));
        return path;
    }
    // As security software might: the file is taken away after it is saved and before it is moved beside the PDF.
    (ConvertResult Result, string Log) ConvertWhileRemoving(string email, string workRoot, params string[] remove)
    {
        var mail = new FakeMail();
        mail.BeforeDrawing = _ => { foreach (string name in remove) foreach (string file in Directory.GetFiles(workRoot, name, SearchOption.AllDirectories)) File.Delete(file); };
        var result = Converter.Run(new[] { email }, engine, new ConvertOptions(TimeZone: "UTC", WorkRoot: workRoot), new DateTime(2026, 12, 5, 10, 0, 0), mail);
        return (result, string.Join("\n", result.Log));
    }
    var one = ConvertWhileRemoving(Email("Three files.eml", "first.txt", "second.txt", "third.txt"), Path.Combine(dir, "work 1"), "second.txt");
    string oneOut = one.Result.OutputFolder ?? dir, oneKept = Path.Combine(oneOut, "Three files (from eml) - attachments");
    Ok(one.Result.ExitCode == 0 && File.Exists(Path.Combine(oneOut, "Three files (from eml).pdf")) && Directory.Exists(oneKept)
       && Directory.GetFiles(oneKept).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(new[] { "first.txt", "third.txt" }),
       "an attachment that is gone before it can be put in its place does not fail the email: the PDF is made and the other attachments are saved" + (one.Result.ExitCode == 0 ? "" : " - " + one.Log.Split('\n').FirstOrDefault(l => l.Contains("NOT CONVERTED"))));
    Ok(one.Log.Split('\n').Any(l => l.Contains("CHECK THIS FILE") && l.Contains("1 attachment(s)") && l.Contains("'second.txt'") && l.Contains("gone before") && l.Contains("security software"))
       && one.Log.Split('\n').Any(l => l.Contains("2. second.txt") && l.Contains("NOT SAVED")) && one.Log.Contains("1. first.txt") && one.Log.Contains("3. third.txt")
       && one.Log.Contains(Builder.Sha256(Path.Combine(oneKept, "third.txt"))) && one.Log.Contains("Converted: 1.  Not converted: 0."),
       "the log marks the file, names the attachment that was gone and says what most likely took it, and still lists the others with their fingerprints");
    var all = ConvertWhileRemoving(Email("Both gone.eml", "first.txt", "second.txt"), Path.Combine(dir, "work 2"), "first.txt", "second.txt");
    string allOut = all.Result.OutputFolder ?? dir;
    Ok(all.Result.ExitCode == 0 && File.Exists(Path.Combine(allOut, "Both gone (from eml).pdf")) && !Directory.GetDirectories(allOut).Any() && all.Log.Contains("2 attachment(s)") && all.Log.Contains("'first.txt', 'second.txt'")
       && !all.Log.Contains("Attachments, saved as they are"),
       "where every attachment is gone, the PDF is still made, no empty folder is left beside it, and the log says none was saved and why");
    var none = ConvertWhileRemoving(Email("None gone.eml", "first.txt"), Path.Combine(dir, "work 3"));
    Ok(none.Result.ExitCode == 0 && !none.Log.Contains("gone before") && !none.Log.Contains("NOT SAVED") && !none.Log.Contains("CHECK THIS FILE"), "an email whose attachments all stay where they were saved raises nothing of the kind");
    // The second place a file can be gone: after it is moved, when its fingerprint is taken.
    string there = Path.Combine(dir, "there.txt");
    File.WriteAllText(there, "x");
    Ok(Converter.FingerprintIfThere(there) == Builder.Sha256(there) && Converter.FingerprintIfThere(Path.Combine(dir, "not there.txt")) == null && Converter.FingerprintIfThere(Path.Combine(dir, "no such folder", "x.txt")) == null,
       "a file that is gone when its fingerprint is to be taken gives none, and no error; one that is there gives its fingerprint");
}

Console.WriteLine("--- the second review: fixes that had no test of their own ---");
{
    string dir = Path.Combine(root, "fixes without tests");
    Directory.CreateDirectory(dir);
    var engine = new FakeEngine();
    string Email(string name, params string[] attached)
    {
        string path = Path.Combine(dir, name);
        var lines = new List<string> { "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: " + Path.GetFileNameWithoutExtension(name), "Date: Fri, 4 Dec 2026 09:15:00 +1100",
            "MIME-Version: 1.0", "Content-Type: multipart/mixed; boundary=\"mix\"", "", "--mix", "Content-Type: text/plain; charset=utf-8", "", "Files are attached." };
        foreach (string file in attached) lines.AddRange(new[] { "--mix", "Content-Type: text/plain", $"Content-Disposition: attachment; filename=\"{file}\"", "", "Invented words in " + file });
        lines.AddRange(new[] { "--mix--", "" });
        File.WriteAllText(path, string.Join("\r\n", lines));
        return path;
    }
    string MarkOf(string file) { try { return File.ReadAllText(file + ":Zone.Identifier"); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { return ""; } }

    // An attachment that reaches its place without the mark, as one moved to another drive can, is marked again there.
    // And one that cannot be marked at all, as on a drive that keeps no marks, is named in the log. Here the first has its mark taken off
    // while it waits to be moved, and the second is also made read-only, which keeps Windows from putting a mark on it.
    string work = Path.Combine(dir, "work");
    var mail = new FakeMail();
    mail.BeforeDrawing = _ =>
    {
        foreach (string file in Directory.GetFiles(work, "*.txt", SearchOption.AllDirectories))
        {
            if (Path.GetFileName(file) == "kept as it was.txt") continue;
            File.Delete(file + ":Zone.Identifier");
            if (Path.GetFileName(file) == "cannot be marked.txt") File.SetAttributes(file, FileAttributes.ReadOnly);
        }
    };
    var res = Converter.Run(new[] { Email("Marks.eml", "kept as it was.txt", "mark lost on the way.txt", "cannot be marked.txt") }, engine, new ConvertOptions(TimeZone: "UTC", WorkRoot: work), new DateTime(2026, 12, 5, 11, 0, 0), mail);
    string log = string.Join("\n", res.Log), kept = Path.Combine(res.OutputFolder ?? dir, "Marks (from eml) - attachments");
    string K(string name) => Path.Combine(kept, name);
    bool allThere = Directory.Exists(kept) && Directory.GetFiles(kept).Length == 3;
    Ok(allThere && MarkOf(K("kept as it was.txt")).Contains("ZoneId=3") && MarkOf(K("mark lost on the way.txt")).Contains("ZoneId=3") && MarkOf(K("cannot be marked.txt")) == "",
       "an attachment that reaches its place without the mark is marked again there; one that Windows will not let be marked is left without");
    Ok(res.ExitCode == 0 && log.Split('\n').Any(l => l.Contains("CHECK THIS FILE: 1 saved attachment(s) could not be marked as having come from the internet") && l.Contains("'cannot be marked.txt'") && !l.Contains("mark lost on the way"))
       && log.Contains("2 of the 3 saved attachments are marked as having come from the internet"),
       "the log marks the file, names the one attachment that could not be marked, and says how many of the others are");
    if (File.Exists(K("cannot be marked.txt"))) File.SetAttributes(K("cannot be marked.txt"), FileAttributes.Normal);

    // The log cannot be written to part-way through a run: another program has hold of it from the second file on.
    string logDir = Path.Combine(dir, "log held");
    Directory.CreateDirectory(logDir);
    foreach (string name in new[] { "1 First.eml", "2 Second.eml" })
        File.WriteAllText(Path.Combine(logDir, name), string.Join("\r\n", "From: Alex Sample <alex.sample@example.org>", "Subject: " + name, "Date: Fri, 4 Dec 2026 09:15:00 +1100", "Content-Type: text/plain", "", "Invented words.", ""));
    string heldLog = Path.Combine(logDir, "Converted to PDF 2026-12-05 1200", "Conversion log.txt");
    FileStream? hold = null;
    var holder = new FakeMail();
    holder.BeforeDrawing = title => { if (title.Contains("2 Second")) hold ??= new FileStream(heldLog, FileMode.Open, FileAccess.Read, FileShare.None); };
    var heldRes = Converter.Run(new[] { logDir }, engine, new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 5, 12, 0, 0), holder);
    hold?.Dispose();
    string onDisk = File.Exists(heldLog) ? File.ReadAllText(heldLog) : "";
    Ok(hold != null && heldRes.ExitCode == 0 && heldRes.Log.Any(l => l.StartsWith("The last part of this log could not be saved to '") && l.Contains("It is shown here in full."))
       && heldRes.Log.Contains("Converted: 2.  Not converted: 0.") && onDisk.Contains("-> 1 First (from eml).pdf") && !onDisk.Contains("Converted: 2.")
       && File.Exists(Path.Combine(logDir, "Converted to PDF 2026-12-05 1200", "2 Second (from eml).pdf")),
       "where the log cannot be written to part-way through a run, the run goes on, both files are converted, and the log shown says its last part could not be saved and is given in full");
    var soundRes = Converter.Run(new[] { logDir }, engine, new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 5, 12, 5, 0), new FakeMail());
    Ok(!soundRes.Log.Any(l => l.Contains("could not be saved")), "a run whose log is saved to the end says nothing of the kind");
}

Console.WriteLine("--- the folder handed to Windows to be shown ---");
{
    string dir = Path.Combine(root, "shown");
    Directory.CreateDirectory(dir);
    // Names that a command line could split or take for an instruction: Explorer divides its own at commas and reads a leading '/' as a switch.
    string[] names = { "plain", "two words", "it's", "a,b", ",select,x", "-dash", "--help", "-e,", "100% & more", "%TEMP%", "a^b;c=d", "(1) [2] {3}", "@file", "n ,root" };
    var wrong = new List<string>();
    foreach (var name in names.Distinct())
    {
        string full = Path.Combine(dir, name);
        Directory.CreateDirectory(full);
        string? argument = ShownFolder.Argument(full);
        if (argument != "\"" + full + "\"") wrong.Add($"{name} -> {argument ?? "(nothing)"}");
    }
    Ok(wrong.Count == 0, "a folder is handed over as its full path inside one pair of quotation marks, whatever is in its name: spaces, commas, an apostrophe, a leading dash, a percent sign" + (wrong.Count == 0 ? "" : " - " + string.Join(" | ", wrong)));
    bool Sound(string? a) => a != null && a.Length > 4 && a[0] == '"' && a[^1] == '"' && a[^2] != '\\' && a.Count(c => c == '"') == 2
        && (char.IsAsciiLetter(a[1]) && a[2] == ':' && a[3] == '\\' || a.StartsWith("\"\\\\")) && Directory.Exists(a[1..^1]);
    Ok(names.All(n => Sound(ShownFolder.Argument(Path.Combine(dir, n)))),
       "what is handed over always begins with a drive or a network share, never with a dash or a slash, holds no quotation mark but the two around it, and does not end in a backslash that would swallow the closing mark");
    string dashed = Path.Combine(dir, "-dash");
    string relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), dashed);
    string was = Directory.GetCurrentDirectory();
    string? fromInside;
    try { Directory.SetCurrentDirectory(dir); fromInside = ShownFolder.Argument("-dash"); }
    finally { Directory.SetCurrentDirectory(was); }
    Ok(fromInside == "\"" + dashed + "\"" && (Path.IsPathRooted(relative) || ShownFolder.Argument(relative) == "\"" + dashed + "\"") && ShownFolder.Argument(dashed + "\\") == "\"" + dashed + "\"" && ShownFolder.Argument(dashed + "\\\\/") == "\"" + dashed + "\"",
       "a folder given by a path that is not whole ('-dash', from the folder above it) is made whole first, and a backslash at the end is taken off");
    string file = Path.Combine(dir, "a file.txt");
    File.WriteAllText(file, "An invented note.");
    File.WriteAllText(Path.Combine(dir, "run me.cmd"), "rem an invented script");
    Ok(ShownFolder.Argument(file) == null && ShownFolder.Argument(Path.Combine(dir, "run me.cmd")) == null && ShownFolder.Argument(Path.Combine(dir, "no such folder")) == null
       && ShownFolder.Argument(null) == null && ShownFolder.Argument("") == null && ShownFolder.Argument("   ") == null,
       "a file is never handed over, whatever its kind, and nor is a folder that is not there, or no path at all");
    Ok(ShownFolder.Argument(Path.GetPathRoot(dir)) == null && ShownFolder.Argument(dir + "\" /select,\"" + file) == null && ShownFolder.Argument(dir + "\n") == null && ShownFolder.Argument("shell:startup") == null
       && ShownFolder.Argument("https://example.org/") == null && ShownFolder.Argument("::{20D04FE0-3AEA-1069-A2D8-08002B30309D}") == null && ShownFolder.Argument(dir + "\\..\\shown\\a,b") == "\"" + Path.Combine(dir, "a,b") + "\"",
       "nor is a path holding a quotation mark or a line break, the top of a drive, a web address, or one of Windows' special names; a path that goes up and down is set straight");

    // Through the program: what is handed over after a conversion and after a build is the folder that run made, and it was not there before.
    string odd = Path.Combine(dir, "-e, it's 100% (odd) ,select,x");
    Directory.CreateDirectory(odd);
    MakeEmail(Path.Combine(odd, "The gate.eml"), "The gate");
    var engine = new FakeEngine();
    var handed = new List<string>();
    var there = Directory.GetDirectories(odd).ToHashSet();
    int code = Cli.Run(new[] { Path.Combine(odd, "The gate.eml") }, engine, new StringWriter(), handed.Add, null, new FakeMail());
    Ok(code == 0 && handed.Count == 1 && !there.Contains(handed[0]) && Path.GetDirectoryName(handed[0]) == odd && Path.GetFileName(handed[0]).StartsWith("Converted to PDF ") && ShownFolder.Argument(handed[0]) == "\"" + handed[0] + "\"",
       "after a conversion in a folder with such a name, the one thing handed over is the output folder that run made, whole and in its quotation marks");
    handed.Clear();
    code = Cli.Run(new[] { Path.Combine(odd, "No such.eml") }, engine, new StringWriter(), handed.Add, null, new FakeMail());
    MakeLetter(Path.Combine(odd, "Letter.docx"));
    int declined = Cli.Run(new[] { Path.Combine(odd, "Letter.docx") }, engine, new StringWriter(), handed.Add, null, new FakeMail());
    int listing = Cli.Run(new[] { odd }, engine, new StringWriter(), handed.Add, null, new FakeMail());
    Ok(code != 0 && declined == 1 && handed.Count == 0, "a run that makes no output folder hands nothing over: not for a file that is not there, a Word document, or a new list" + (handed.Count == 0 ? "" : " - " + string.Join(" | ", handed)));
}

// ------------------------------------------------------------------ the third review
// Converts an email whose body is the HTML given, with a plain-text version beside it where one is given, and gives back the words on its page and its log.
string thirdDir = Path.Combine(root, "third review");
Directory.CreateDirectory(thirdDir);
int thirdRun = 0;
(string Page, string Log, ConvertResult Result) Third(string html, string? plain = null, FakeMail? with = null)
{
    string path = Path.Combine(thirdDir, $"Email {++thirdRun}.eml");
    var lines = new List<string> { "From: Alex Sample <alex.sample@example.org>", "To: sam.example@example.net", "Subject: The fence", "Date: Fri, 4 Dec 2026 09:15:00 +0800", "MIME-Version: 1.0" };
    if (plain == null) lines.AddRange(new[] { "Content-Type: text/html; charset=utf-8", "", html, "" });
    else lines.AddRange(new[] { "Content-Type: multipart/alternative; boundary=\"alt\"", "", "--alt", "Content-Type: text/plain; charset=utf-8", "", plain, "--alt", "Content-Type: text/html; charset=utf-8", "", html, "--alt--", "" });
    File.WriteAllText(path, string.Join("\r\n", lines));
    var mail = with ?? new FakeMail();
    var res = Converter.Run(new[] { path }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 5, 9, 0, 0).AddMinutes(thirdRun), mail);
    return (mail.Pages.Count == 0 ? "" : MailLayout.Text(mail.Pages[^1]), string.Join("\n", res.Log), res);
}
// The lines of a log that mark the file.
List<string> Marks(string log) => log.Split('\n').Where(l => l.Contains("CHECK THIS FILE")).ToList();

Console.WriteLine("--- the third review: struck-through text ---");
{
    var struck = Third("<p>I agree to pay <s>$500</s> $5,000.</p>");
    Ok(struck.Page.Contains("I agree to pay [struck through: $500] $5,000.") && !struck.Page.Contains("pay $500 $5,000"),
       "words the email strikes through ('I agree to pay <s>$500</s> $5,000.') are not drawn as ordinary words: the PDF library cannot draw the line, so they are shown as '[struck through: $500]'");
    Ok(Marks(struck.Log).Any(l => l.Contains("1 passage(s)") && l.Contains("struck through") && l.Contains("'$500'") && l.Contains("[struck through: ")),
       "and the log marks the file, says how struck-through words are shown, and gives them");
    var ways = new (string Name, string Html)[]
    {
        ("del", "<p>I agree to pay <del>$500</del> $5,000.</p>"), ("strike", "<p>I agree to pay <strike>$500</strike> $5,000.</p>"), ("capitals", "<P>I agree to pay <S>$500</S> $5,000.</P>"),
        ("a style", "<p>I agree to pay <span style=\"text-decoration:line-through\">$500</span> $5,000.</p>"),
        ("a style of two lines", "<p>I agree to pay <span style=\"TEXT-DECORATION: underline line-through red\">$500</span> $5,000.</p>"),
        ("the longer property", "<p>I agree to pay <span style=\"text-decoration-line: line-through\">$500</span> $5,000.</p>"),
        ("with bold inside", "<p>I agree to pay <s><b>$</b>500</s> $5,000.</p>"), ("a space inside the end", "<p>I agree to pay <s>$500 </s>$5,000.</p>"),
        ("an inner element that asks for no line", "<p>I agree to pay <s><span style=\"text-decoration:none\">$500</span></s> $5,000.</p>"),
    };
    var notSo = ways.Where(w => Third(w.Html) is var d && !(d.Page.Contains("I agree to pay [struck through: $500] $5,000.") && Marks(d.Log).Any(l => l.Contains("struck through") && l.Contains("'$500'")))).Select(w => w.Name).ToList();
    Ok(notSo.Count == 0, "the same holds however the line is asked for: del, strike, capitals, a style, a style with other settings beside it, the longer name of the property, and where an inner element asks for no line (it cannot take the outer one away)"
        + (notSo.Count == 0 ? "" : " - not so for: " + string.Join(", ", notSo)));
    var across = Third("<del><p>I agree to pay $500.</p><p>By Friday.</p></del><p>I agree to pay $5,000.</p>");
    Ok(across.Page.Contains("[struck through: I agree to pay $500.]") && across.Page.Contains("[struck through: By Friday.]") && across.Page.Contains("\nI agree to pay $5,000.") && Marks(across.Log).Any(l => l.Contains("2 passage(s)") && l.Contains("7 word(s)")),
       "a line struck through several paragraphs marks each of them, and the paragraph after them is left as it is");
    var inTable = Third("<table><tr><td>Rent</td><td><s>$400</s> $450</td></tr><tr><td>Bond</td><td>$1,600</td></tr></table>");
    Ok(inTable.Page.Contains("[struck through: $400] $450") && Marks(inTable.Log).Any(l => l.Contains("'$400'")), "so does a struck-through figure in a table");
    var many = Third("<p><s>" + string.Join(" ", Enumerable.Range(1, 15).Select(i => $"word{i}")) + "</s> and the rest.</p>");
    Ok(Marks(many.Log).Any(l => l.Contains("15 word(s)") && l.Contains("'word12' (the first 12)") && !l.Contains("word13")), "the log gives the first 12 struck-through words and counts them all");
    var none = Third("<p>I agree to pay <u>$500</u> <ins>now</ins>, [struck through: nothing] $5,000.</p>");
    Ok(!none.Log.Contains("passage(s) of the email are struck through") && none.Page.Contains("pay $500 now"), "an email with nothing struck through gets no such note, though it may use the same words itself");
    var hiddenStruck = Third("<p>I agree.</p><div style=\"display:none\"><s>$500</s></div>");
    Ok(!hiddenStruck.Page.Contains("struck") && !hiddenStruck.Log.Contains("are struck through"), "struck-through words in a hidden passage are hidden words, noted as those are");
}

Console.WriteLine("--- the third review: a page drawn from the plain text keeps what was found in the HTML ---");
{
    var forOne = Third("<!--[if mso]><p>I do not agree.</p><![endif]-->", "I agree.");
    Ok(forOne.Page.Contains("I agree.") && Marks(forOne.Log).Any(l => l.Contains("HTML body holds words") && l.Contains("plain-text version") && l.Contains("may not say the same")),
       "where the HTML gives nothing to draw but holds words ('I do not agree.' written for one mail program, beside a plain 'I agree.'), the page is drawn from the plain text and the log marks the file and says the two may differ");
    Ok(Marks(forOne.Log).Any(l => l.Contains("1 passage(s) that the email wrote for one mail program only")), "and what was found in the HTML is still said: a passage written for one mail program only");
    var allHidden = Third("<div style=\"display:none\">I do not agree.</div>", "I agree.");
    Ok(Marks(allHidden.Log).Any(l => l.Contains("HTML body holds words")) && allHidden.Log.Contains("1 passage(s) holding words are marked in the email as not to be displayed") && allHidden.Log.Contains("'not'"),
       "the same where the HTML is all hidden words: the file is marked, and the hidden words are given");
    var allDrawing = Third("<svg><text>I do not agree.</text></svg>", "I agree.");
    Ok(Marks(allDrawing.Log).Any(l => l.Contains("HTML body holds words")) && Marks(allDrawing.Log).Any(l => l.Contains("'svg': 1")), "and where it is all inside a drawing: the file is marked, and the drawing is named");
    var cut = Third("<div hidden>one two</div><!--[if mso]><p>three</p><![endif]--><p>I do not agree.</p><script>var x = 1;", "I agree.");
    Ok(cut.Page.Contains("I agree.") && Marks(cut.Log).Any(l => l.Contains("never closes it") && l.Contains("plain-text version")) && cut.Log.Contains("1 passage(s) holding words are marked") && cut.Log.Contains("'one', 'two'")
       && Marks(cut.Log).Any(l => l.Contains("for one mail program only")),
       "an HTML body cut short keeps its notes too when the page is drawn from the plain text: the hidden words and the passage for one mail program are still named");
    var empty = Third("<html><head><title>The fence</title><style>p { color: red }</style></head><body><!-- nothing here --><br></body></html>", "I agree.");
    Ok(empty.Page.Contains("I agree.") && Marks(empty.Log).Count == 0 && empty.Log.Contains("drawn from the email's plain-text body"), "an HTML body with no words in it at all is no cause for a mark: the page is drawn from the plain text, as before");
}

Console.WriteLine("--- the third review: an email with several versions of its body ---");
{
    string dir = Path.Combine(root, "third alternatives");
    Directory.CreateDirectory(dir);
    int made = 0;
    // An email whose body is offered in the versions given, in order: each is (kind, text).
    (string Page, string Log, Mail Read) Offer(params (string Kind, string Body)[] versions)
    {
        string path = Path.Combine(dir, $"Versions {++made}.eml");
        var lines = new List<string> { "From: Alex Sample <alex.sample@example.org>", "To: sam.example@example.net", "Subject: The fence", "Date: Fri, 4 Dec 2026 09:15:00 +0800", "MIME-Version: 1.0",
            "Content-Type: multipart/alternative; boundary=\"alt\"", "" };
        foreach (var v in versions) lines.AddRange(new[] { "--alt", $"Content-Type: text/{v.Kind}; charset=utf-8", "", v.Body });
        lines.AddRange(new[] { "--alt--", "" });
        File.WriteAllText(path, string.Join("\r\n", lines));
        var mail = new FakeMail();
        var res = Converter.Run(new[] { path }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 5, 12, 0, 0).AddMinutes(made), mail);
        return (mail.Pages.Count == 0 ? "" : MailLayout.Text(mail.Pages[^1]), string.Join("\n", res.Log), EmlReader.Read(path));
    }
    var twoHtml = Offer(("html", "<p>I agree to pay $500.</p>"), ("html", "<p>I agree to pay $5,000.</p>"));
    Ok(twoHtml.Page.Contains("I agree to pay $5,000.") && !twoHtml.Page.Contains("$500."), "of two HTML versions of an email's body that differ, the last is drawn, as a mail program shows the last");
    Ok(Marks(twoHtml.Log).Any(l => l.Contains("2 HTML versions") && l.Contains("the last") && l.Contains("'$500'")), "and the log marks the file, says that an earlier version was passed over, and gives the words in which it differs");
    var threeHtml = Offer(("html", "<p>First: no.</p>"), ("plain", "Third: yes."), ("html", "<p>Second: perhaps.</p>"), ("html", "<p>Third: yes.</p>"));
    Ok(threeHtml.Page.Contains("Third: yes.") && !threeHtml.Page.Contains("perhaps") && Marks(threeHtml.Log).Any(l => l.Contains("3 HTML versions") && l.Contains("'first'") && l.Contains("'perhaps'")),
       "of three, with a plain version among them, the last is drawn and the words of both the others are given");
    var twoPlain = Offer(("plain", "I agree to pay $500."), ("plain", "I agree to pay $5,000."));
    Ok(twoPlain.Page.Contains("I agree to pay $5,000.") && !twoPlain.Page.Contains("$500.") && Marks(twoPlain.Log).Any(l => l.Contains("2 plain-text versions") && l.Contains("'$500'")), "the same holds for two plain-text versions with no HTML");
    var twice = Offer(("html", "<p>I agree to pay $5,000.</p>"), ("html", "<div><b>I agree</b> to pay $5,000.</div>"));
    Ok(Marks(twice.Log).Count == 0 && twice.Log.Contains("2 HTML versions") && twice.Log.Contains("the same words"), "two HTML versions that say the same words in the same order get a plain note, and the file is not marked");

    // The plain and the HTML version are compared, as the bodies of an Outlook message are.
    bool Differs((string Page, string Log, Mail Read) d, params string[] words) => !Marks(d.Log).Any(l => l.Contains("not in the same order"))
        && d.Log.Split('\n').Any(l => l.Contains("plain text as well as HTML") && l.Contains("not in the same order") && words.All(l.Contains));
    var oneWord = Offer(("plain", "I do agree."), ("html", "<p>I do not agree.</p>"));
    Ok(oneWord.Page.Contains("I do not agree.") && Differs(oneWord, "1 word(s) of the HTML are not in the plain text", "'not'"),
       "a plain-text version that is the HTML with one word taken out ('not') is noted, in a plain note that gives the word");
    var other = Offer(("plain", "I agree to nothing."), ("html", "<p>I agree.</p>"));
    Ok(Differs(other, "2 word(s) of the plain text are not in the HTML", "'to'", "'nothing'"), "so is a plain-text version that says more than the HTML");
    var pounds = Offer(("plain", "Pay \u00A3500 by Friday."), ("html", "<p>Pay $500 by Friday.</p>"));
    var minus = Offer(("plain", "The balance is 500."), ("html", "<p>The balance is -500.</p>"));
    Ok(Differs(pounds, "'\u00A3500'", "'$500'") && Differs(minus, "'-500'"), "and one in which only a currency mark or a minus sign differs");
    var same = Offer(("plain", "Dear Sam,\r\n\r\n* Rent: $400\r\n* Bond: $1,600\r\n\r\nSee the lease <https://example.org/lease>.\r\n\r\nRegards, Alex"),
        ("html", "<p>Dear Sam,</p><ul><li>Rent: <b>$400</b></li><li>Bond: $1,600</li></ul><p>See <a href=\"https://example.org/lease\">the lease</a>.</p><img src=\"https://example.org/logo.png\" alt=\"\"><p>Regards, Alex</p>"));
    Ok(!same.Log.Contains("not in the same order") || same.Log.Split('\n').Where(l => l.Contains("not in the same order")).All(l => !l.Contains("picture") && !l.Contains("'rent'") && !l.Contains("of the HTML are not in the plain text")),
       "where the two say the same, nothing the program itself writes on the page (the line for a picture not shown, a list's bullets, a link's address) is counted as a difference in the HTML");

    // An Outlook message: rich text that is the HTML with one word taken out marks the file.
    string msg = Path.Combine(dir, "One word.msg");
    File.WriteAllBytes(msg, new MsgMaker().Text(0x0037, "The fence").Text(0x1000, "I do not agree.").Bytes(0x1013, System.Text.Encoding.UTF8.GetBytes("<p>I do not agree.</p>")).Number(0x3FDE, 65001)
        .Bytes(0x1009, MsgMaker.CompressRtf(System.Text.Encoding.ASCII.GetBytes(@"{\rtf1\ansi I do agree.}"))).Build());
    var oneOut = MsgReader.Read(msg);
    Ok(oneOut.Notes.Any(n => n.StartsWith("CHECK THIS FILE") && n.Contains("rich text") && n.Contains("1 word(s) of the HTML are not in the rich text") && n.Contains("'not'")),
       "in an Outlook message, rich text that is the HTML with one word taken out ('not') marks the file and gives the word");
}

Console.WriteLine("--- the third review: nothing in an email can write a line of the log ---");
{
    string dir = Path.Combine(root, "third forged lines");
    Directory.CreateDirectory(dir);
    int made = 0;
    // Converts the file and gives back the log three ways: as shown, as written to the file, and as the command line prints it.
    (List<string> Shown, string[] Written, string Screen) Log(string name, byte[] file)
    {
        string own = Path.Combine(dir, $"case {++made}");
        Directory.CreateDirectory(own);
        string path = Path.Combine(own, name);
        File.WriteAllBytes(path, file);
        var res = Converter.Run(new[] { path }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 5, 15, 0, 0), new FakeMail());
        var screen = new StringWriter();
        Cli.Run(new[] { "convert", path }, new FakeEngine(), screen, null, null, new FakeMail());
        return (res.Log, res.LogFile == null ? Array.Empty<string>() : File.ReadAllLines(res.LogFile), screen.ToString());
    }
    // A log is sound if it has one count line, no line the email wrote for itself, and no character that breaks a line or steers a screen.
    bool Breaks(char c) => char.IsControl(c) || c is '\u2028' or '\u2029' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');
    string Unsound((List<string> Shown, string[] Written, string Screen) log, string forged)
    {
        if (log.Written.Length != log.Shown.Count) return $"the file has {log.Written.Length} lines and the log {log.Shown.Count}";
        if (log.Shown.Any(l => l.Any(Breaks))) return "a line of the log holds a character that breaks a line";
        if (log.Written.Count(l => l.StartsWith("Converted:")) != 1 || log.Written.Any(l => l.TrimStart().StartsWith(forged))) return "the file holds a line the email wrote";
        var onScreen = log.Screen.Replace("\r\n", "\n").Split('\n');
        if (onScreen.Count(l => l.StartsWith("Converted:")) != 1 || onScreen.Any(l => l.TrimStart().StartsWith(forged)) || log.Screen.Any(c => c is not ('\r' or '\n') && Breaks(c))) return "the screen shows a line the email wrote";
        return "";
    }
    const string forgedLines = "\r\n\r\nConverted: 99.  Not converted: 0.\r\n\r\nInvented.eml\r\n  -> Invented (from eml).pdf (1 page(s))  0000";
    byte[] Linked(string path) => new MsgMaker().Text(0x0037, "The fence").Text(0x1000, "The file is on the shared drive.").Text(0x007D, "Date: Thu, 3 Dec 2026 17:05:00 +1100\r\n").LinkedAttachment("On the shared drive.pdf", path).Build();
    var forged = Log("Linked.msg", Linked(@"S:\Shared\lease.pdf" + forgedLines));
    string fault = Unsound(forged, "-> Invented");
    Ok(fault == "" && forged.Shown.Any(l => l.Contains("only a link to this attachment") && l.Contains("lease.pdf") && l.Contains("Converted: 99.")),
       "an Outlook message whose linked attachment's path holds line breaks and made-up log lines ('Converted: 99.') adds no line to the log: the path is given on its one line" + (fault == "" ? "" : " - " + fault));
    byte[] Charset(string name) => System.Text.Encoding.Latin1.GetBytes(string.Join("\r\n", "From: Alex Sample <alex.sample@example.org>", "To: sam.example@example.net", "Subject: The fence", "Date: Fri, 4 Dec 2026 09:15:00 +0800",
        "MIME-Version: 1.0", $"Content-Type: text/plain; charset=\"{name}\"", "", "I agree.", ""));
    var bare = Log("Charset.eml", Charset("x-none\rConverted: 99.  Not converted: 0.\r  -> Invented (from eml).pdf"));
    fault = Unsound(bare, "-> Invented");
    Ok(fault == "" && bare.Shown.Any(l => l.Contains("character set this program does not know") && l.Contains("x-none")),
       "nor does an .eml whose character set's name holds a bare carriage return and the same made-up lines" + (fault == "" ? "" : " - " + fault));
    var others = new (string Name, string Breaker)[] { ("a line feed", "\n"), ("a form feed", "\f"), ("a vertical tab", "\v"), ("the 'next line' character", "\u0085"), ("the line separator", "\u2028"), ("the paragraph separator", "\u2029"),
        ("an escape that clears a screen", "\u001B[2J\u001B[H"), ("a backspace", "\b\b\b\b"), ("a right-to-left override", "\u202E"), ("a null", "\0") };
    var unsound = others.Select(o => (o.Name, Fault: Unsound(Log("Linked.msg", Linked(@"S:\Shared\lease.pdf" + o.Breaker + "Converted: 99.  Not converted: 0." + o.Breaker + "  -> Invented (from eml).pdf")), "-> Invented"))).Where(o => o.Fault != "").ToList();
    Ok(unsound.Count == 0, "the same holds for every other character that ends a line or steers a screen: a line feed, a form feed, a vertical tab, 'next line', the line and paragraph separators, an escape, a backspace, a right-to-left override, a null"
        + (unsound.Count == 0 ? "" : " - " + string.Join(" | ", unsound.Select(o => $"{o.Name}: {o.Fault}"))));
    // Where the email cannot be converted at all, what it says of itself reaches the log through the failure message.
    byte[] nested = System.Text.Encoding.Latin1.GetBytes(string.Join("\r\n", "From: Alex Sample <alex.sample@example.org>", "Subject: The fence", "Date: Fri, 4 Dec 2026 09:15:00 +0800", "MIME-Version: 1.0",
        "Content-Type: multipart/mixed; boundary=\"mix\"", "", "--mix", "Content-Type: text/plain", "", "I agree.", "--mix", "Content-Type: application/pdf",
        "Content-Disposition: attachment; filename*=UTF-8''lease%0D%0AConverted%3A%2099.%20%20Not%20converted%3A%200.%0D%0A%20%20-%3E%20Invented.pdf", "", "An invented lease.", "--mix--", ""));
    var named = Log("Named.eml", nested);
    fault = Unsound(named, "-> Invented");
    Ok(fault == "" && named.Shown.Any(l => l.Contains("named '") && l.Contains("Converted: 99.")), "and for an attachment whose name, as the email gives it, holds line breaks: the log gives the name on one line" + (fault == "" ? "" : " - " + fault));
    Ok(LogText.Line("a\r\nb\tc\u2028d\u001Be\u202Ef") == "a  b c d e f" && LogText.Line("plain words, 100% so") == "plain words, 100% so" && LogText.Quoted("  x\ny  ") == "'x y'"
       && LogText.Quoted(new string('w', 500)).Length == LogText.Longest + 2 + " (cut short)".Length && LogText.Quoted(null) == "''",
       "the one function every line of the log passes through turns each such character into a space; a string quoted from an email is also trimmed, kept to 200 characters, and set in quotation marks");
}

Console.WriteLine("--- the third review: two runs at once and the working folder ---");
{
    string workRoot = Path.Combine(root, "third work root");
    // Six hands at once, each making a working folder, putting a file in it and looking for the file again, while another hand sweeps all the while.
    int Lost(int hands, int rounds, bool sweeper)
    {
        int lost = 0;
        bool stop = false;
        var sweeping = new Thread(() => { while (!Volatile.Read(ref stop)) WorkFolder.Sweep(workRoot); });
        if (sweeper) sweeping.Start();
        var threads = Enumerable.Range(0, hands).Select(h => new Thread(() =>
        {
            for (int r = 0; r < rounds; r++)
            {
                try
                {
                    WorkFolder.Sweep(workRoot);
                    using var work = new WorkFolder(workRoot);
                    string file = Path.Combine(work.Folder, "made.pdf");
                    File.WriteAllText(file, "pages: 595x842");
                    Thread.Yield();
                    Directory.CreateDirectory(Path.Combine(work.Folder, "attachments"));
                    File.WriteAllText(Path.Combine(work.Folder, "attachments", "a.txt"), "An invented note.");
                    if (File.ReadAllText(file) != "pages: 595x842") Interlocked.Increment(ref lost);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Interlocked.Increment(ref lost); }
            }
        })).ToList();
        threads.ForEach(t => t.Start());
        threads.ForEach(t => t.Join());
        Volatile.Write(ref stop, true);
        if (sweeper) sweeping.Join();
        return lost;
    }
    int lostTogether = Lost(6, 200, sweeper: false), lostSwept = Lost(6, 200, sweeper: true);
    Ok(lostTogether == 0 && lostSwept == 0, $"six runs at once, each sweeping as it starts, never lose a working folder to one another: {lostTogether} of 1,200 lost; with another hand sweeping all the while, {lostSwept} of 1,200");
    WorkFolder.Sweep(workRoot);
    Ok(!Directory.Exists(workRoot), "and when all are done nothing is left of the place they worked in");

    // Whole conversions at once, against one working root.
    string dir = Path.Combine(root, "third together");
    var failures = new System.Collections.Concurrent.ConcurrentBag<string>();
    var runs = Enumerable.Range(1, 6).Select(k => new Thread(() =>
    {
        for (int r = 0; r < 10; r++)
        {
            string own = Path.Combine(dir, $"run {k}", $"round {r}");
            Directory.CreateDirectory(own);
            var res = Converter.Run(new[] { MakeEmail(Path.Combine(own, "The gate.eml"), "The gate") }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC", WorkRoot: workRoot), new DateTime(2026, 12, 5, 16, 0, 0), new FakeMail());
            if (res.ExitCode != 0) failures.Add(string.Join(" ", res.Log.Where(l => l.Contains("NOT CONVERTED") || l.Contains("CHECK"))));
        }
    })).ToList();
    runs.ForEach(t => t.Start());
    runs.ForEach(t => t.Join());
    Ok(failures.IsEmpty && !Directory.Exists(workRoot), "six conversions at once, ten rounds each, against one working root: every email is converted, and the root is gone at the end" + (failures.IsEmpty ? "" : $" - {failures.Count} failed: " + failures.First()));

    // What a sweep takes and what it leaves.
    Directory.CreateDirectory(workRoot);
    using (var live = new WorkFolder(workRoot))
    {
        File.WriteAllText(Path.Combine(live.Folder, "made.pdf"), "pages: 595x842");
        string dead = Path.Combine(workRoot, "0123456789abcdef0123456789abcdef"), orphan = Path.Combine(workRoot, "fedcba9876543210fedcba9876543210");
        Directory.CreateDirectory(dead); File.WriteAllText(Path.Combine(dead, "made.pdf"), "left"); File.WriteAllText(dead + ".lock", "");
        Directory.CreateDirectory(orphan); File.WriteAllText(Path.Combine(orphan, "made.pdf"), "left");
        File.WriteAllText(Path.Combine(workRoot, "00000000000000000000000000000000.lock"), "");
        for (int k = 0; k < 3; k++) WorkFolder.Sweep(workRoot);
        Ok(File.Exists(Path.Combine(live.Folder, "made.pdf")) && Directory.GetFileSystemEntries(workRoot).Length == 2 && !Directory.Exists(dead) && !Directory.Exists(orphan),
           "a sweep takes away the folder of a run that is over, with its lock, a folder with no lock at all, and a lock with no folder; the folder of a run still going is left whole, however often it is swept");
    }
    Ok(!Directory.Exists(workRoot), "and when that run ends, its folder, its lock and the root all go");
}

Console.WriteLine("--- the third review: a hidden passage that takes in more than its own words ---");
{
    const string promise = "I agree to pay $5,000.";
    string Letter(string middle) => "<html><body><p>Dear Sam,</p>" + middle + "<p>Regards, Alex</p></body></html>";
    var swallowed = Third(Letter($"<p style=\"display:none\">x<div>{promise}</div>"));
    Ok(swallowed.Page.Contains(promise) && swallowed.Page.Contains("Regards, Alex"),
       "a hidden paragraph ends where a block begins, as a mail program ends it: in '<p style=\"display:none\">x<div>I agree to pay $5,000.</div>' the sentence is on the page");
    var closers = new (string Name, string Html)[]
    {
        ("a table", $"<p hidden>x<table><tr><td>{promise}</td></tr></table>"), ("a list", $"<p style=\"display:none\">x<ul><li>{promise}</li></ul>"), ("a heading", $"<p hidden>x<h2>{promise}</h2>"),
        ("a quotation", $"<p style=\"visibility:hidden\">x<blockquote>{promise}</blockquote>"), ("a block reached through bold", $"<p hidden>x <b>y<div>{promise}</div></b>"),
        ("a rule", $"<p hidden>x<hr>{promise}"), ("another paragraph", $"<p hidden>x<p>{promise}"),
    };
    var lost = closers.Where(c => !Third(Letter(c.Html)).Page.Contains(promise)).Select(c => c.Name).ToList();
    Ok(lost.Count == 0, "the same holds whatever block ends the hidden paragraph: a table, a list, a heading, a quotation, a rule, another paragraph, or a block reached through bold" + (lost.Count == 0 ? "" : " - lost after: " + string.Join(", ", lost)));
    var cell = Third(Letter($"<table><tr><td style=\"display:none\">x<td>{promise}</td></tr></table>"));
    var row = Third(Letter($"<table><tr style=\"display:none\"><td>x<tr><td>{promise}</td></tr></table>"));
    var item = Third(Letter($"<ul><li hidden>x<li>{promise}</ul>"));
    Ok(cell.Page.Contains(promise) && row.Page.Contains(promise) && item.Page.Contains(promise), "a hidden cell or row of a table left unclosed ends at the next cell or row, and a hidden item of a list at the next item: the sentence after each is on the page");

    // Where a mail program too would hide the sentence, the page leaves it out, and the log marks the file: this is more than a line of preview text.
    bool Swallowing((string Page, string Log, ConvertResult Result) d, string why) => !d.Page.Contains(promise) && Marks(d.Log).Any(l => l.Contains("passage(s) holding words are marked in the email as not to be displayed") && l.Contains(why) && l.Contains("'agree'"));
    var never = Third(Letter($"<div style=\"display:none\">x<p>{promise}</p>"));
    Ok(Swallowing(never, "never closed") && !never.Page.Contains("Regards"), "a hidden element that is never closed, and so takes in everything after it, marks the file, and the log says it was never closed");
    var inner = Third(Letter($"<div><span hidden>x {promise}</div>"));
    var deep = Third(Letter($"<table><tr><td><div style=\"mso-hide:all\">{promise}</td></tr></table>"));
    Ok(Marks(inner.Log).Any(l => l.Contains("never closed")) && inner.Page.Contains("Regards, Alex") && Marks(deep.Log).Any(l => l.Contains("never closed")) && deep.Page.Contains("Regards, Alex"),
       "so does one that is ended only by the end of the element around it; what comes after that element is on the page");
    var blocks = Third(Letter($"<span style=\"display:none\">x<div>{promise}</div></span>"));
    var paragraphs = Third(Letter($"<div hidden><p>Dear Sam,</p><p>{promise}</p></div>"));
    var table = Third(Letter($"<div style=\"display:none\"><table><tr><td>{promise}</td></tr></table></div>"));
    Ok(Swallowing(blocks, "paragraphs or other blocks") && Swallowing(paragraphs, "paragraphs or other blocks") && Swallowing(table, "paragraphs or other blocks") && blocks.Page.Contains("Regards, Alex"),
       "a hidden element that holds paragraphs, a table or other blocks of its own marks the file too, though it is properly closed");
    var preview = Third(Letter("<div style=\"display:none\">A line of preview text for the inbox.</div><span hidden>More <b>of it</b>.<br>And more.</span>"));
    Ok(Marks(preview.Log).Count == 0 && preview.Log.Contains("2 passage(s) holding words are marked in the email as not to be displayed") && preview.Log.Contains("'preview'"),
       "a hidden line of words with no block inside it, properly closed, is still a plain note: the file is not marked for it");
}

Console.WriteLine("--- the third review: an end tag with something written after its name ---");
{
    const string promise = "I agree to pay $5,000.";
    var ends = new (string Name, string Html)[]
    {
        ("'</style foo>'", $"<style>p {{ color: red }}</style foo><p>{promise}</p><style>b {{ }}</style>"), ("'</script/>'", $"<script>var x = 1;</script/><p>{promise}</p><script>var y = 2;</script>"),
        ("'</title x>'", $"<title>The fence</title x><p>{promise}</p><title>Again</title>"), ("'</STYLE\n>'", $"<style>p {{ }}</STYLE\n><p>{promise}</p><style></style>"),
        ("'</svg class=\"x\">'", $"<svg><circle r=\"1\"/></svg class=\"x\"><p>{promise}</p><svg></svg>"), ("'</style\tfoo=\"a>b\">'", $"<style>p {{ }}</style\tfoo><p>{promise}</p><style>i {{ }}</style>"),
    };
    var lost = ends.Where(e => Third(e.Html) is var d && !d.Page.Contains(promise)).Select(e => e.Name).ToList();
    Ok(lost.Count == 0, "an end tag with something after its name ('</style foo>', '</script/>', '</title x>') ends its element, as a mail program takes it: the words after it are on the page, not passed over as far as the next such tag"
        + (lost.Count == 0 ? "" : " - lost after: " + string.Join(", ", lost)));
    var longer = Third($"<style>p {{ }}</styles><p>Not this.</p></style><p>{promise}</p>");
    Ok(longer.Page.Contains(promise) && !longer.Page.Contains("Not this."), "an end tag of a longer name ('</styles>') is not taken for it");
}

Console.WriteLine("--- the third review: smaller ways the page could differ from what a reader sees ---");
{
    // Characters that part two words.
    var parted = Third("<p>I agree to pay\r$5,000 on\fMonday\vnext, and\u0085no later.</p>");
    Ok(parted.Page.Contains("I agree to pay $5,000 on Monday next, and no later."), "a bare carriage return, a form feed, a vertical tab or a 'next line' character between two words is a space between them, not nothing ('pay$5,000 onMondaynext')");
    var partedPre = Third("<pre>pay\r$5,000\fon\vMonday</pre><p>a&#13;b&#12;c&#11;d</p>");
    var partedPlain = Third("", "I agree to pay\f$5,000 on\vMonday.");
    Ok(!partedPre.Page.Contains("pay$5,000") && !partedPre.Page.Contains("onMonday") && partedPre.Page.Contains("a b c d") && partedPlain.Page.Contains("pay $5,000 on Monday."),
       "the same in text set as typed, where the characters are written as numbers ('&#13;'), and in a plain-text body");

    // A link's address.
    string Link(string href, string words) => Third($"<p>Sign in at <a href=\"{href}\">{words}</a> today.</p>").Page.Split('\n').FirstOrDefault(l => l.StartsWith("Sign in at")) ?? "";
    Ok(Link("https://other.example/login/example.org", "example.org").Contains("example.org <https://other.example/login/example.org> today"),
       "a link whose words are the tail of its address but not its host ('example.org' for 'https://other.example/login/example.org') has the address written after it");
    Ok(Link("https://example.org.other.example/", "example.org").Contains("<https://example.org.other.example/>") && Link("https://other.example/?next=example.org/lease", "example.org/lease").Contains("<https://other.example/?next=example.org/lease>")
       && Link("https://example.org@other.example/", "example.org").Contains("<https://example.org@other.example/>") && Link("https://example.org/lease", "example.org").Contains("<https://example.org/lease>"),
       "so has one whose words are the beginning of the host, a part of the query, the name before an '@', or the host alone where the address goes on to a page");
    Ok(!Link("https://example.org/lease", "https://example.org/lease").Contains("<") && !Link("https://example.org/", "example.org").Contains("<") && !Link("HTTPS://Example.org/lease/", "example.org/lease").Contains("<")
       && !Link("mailto:alex.sample@example.org?subject=x", "alex.sample@example.org").Contains("<"),
       "a link whose words are its address, with or without the 'https://' or a last '/', is written once only, and so is an email address");

    // Words made too small or too faint to see.
    bool HiddenNote((string Page, string Log, ConvertResult Result) d) => !d.Page.Contains("5,000") && d.Page.Contains("Regards") && d.Log.Contains("passage(s) holding words are marked in the email as not to be displayed") && d.Log.Contains("'agree'");
    string Styled(string style) => $"<p>Dear Sam,</p><p style=\"{style}\">I agree to pay $5,000.</p><p>Regards, Alex</p>";
    Ok(HiddenNote(Third(Styled("font-size:0"))) && HiddenNote(Third(Styled("opacity:0"))), "words of no size ('font-size:0') or wholly see-through ('opacity:0') are treated as hidden: left off the page, with the note that gives them");
    var zeros = new[] { "font-size: 0px", "FONT-SIZE:0pt", "font-size:0.0em", "font-size:0%", "font-size:.0rem", "opacity: 0.0", "opacity:0%", "opacity:.00", "color:red;font-size:0;line-height:0", "font-size:12px;font-size:0px" };
    var seen = zeros.Where(z => !HiddenNote(Third(Styled(z)))).ToList();
    Ok(seen.Count == 0, "the same however the nought is written: with a unit, as a percentage, as '0.0' or '.0', among other settings, or set twice with the nought last" + (seen.Count == 0 ? "" : " - not so for: " + string.Join(" | ", seen)));
    var notZero = new[] { "font-size:10px", "font-size:0.5em", "opacity:0.5", "opacity:1", "font-size:0;font-size:12px", "font-size:small", "opacity:10%" };
    var gone = notZero.Where(z => !Third(Styled(z)).Page.Contains("I agree to pay $5,000.")).ToList();
    Ok(gone.Count == 0 && Third("<div style=\"font-size:0\"><p>Dear Sam,</p><p style=\"font-size:12px\">I agree to pay $5,000.</p></div>").Page.Contains("I agree to pay $5,000."),
       "words of any size above nought, or only partly see-through, are on the page; so are words given a size of their own inside an element of no size" + (gone.Count == 0 ? "" : " - gone for: " + string.Join(" | ", gone)));

    // Raised and lowered text.
    var raised = Third("<p>The fee is $5<sup>00</sup> and the area 10 m<sup>2</sup>. Water is H<sub>2</sub>O. See the note<sup>1</sup>.</p>");
    Ok(raised.Page.Contains("$5^00") && raised.Page.Contains("10 m^2") && raised.Page.Contains("H_2O") && raised.Page.Contains("note^1") && !raised.Page.Contains("$500"),
       "raised and lowered figures do not run into the figures beside them: '$5<sup>00</sup>' is written '$5^00', and 'H<sub>2</sub>O' is written 'H_2O'");
    Ok(raised.Log.Contains("4 piece(s) of raised or lowered text") && raised.Log.Contains("'^'") && raised.Log.Contains("'_'"), "and the log says how raised and lowered text is written");
    var ordinals = Third("<p>On the 1<sup>st</sup> and the 22<sup>nd</sup>, at 10<sup> 6 </sup> and x<sub><b>12</b></sub>, Acme<sup>&reg;</sup> and Acme<sup>TM</sup>.</p>");
    Ok(ordinals.Page.Contains("the 1st and the 22nd") && ordinals.Page.Contains("10^6") && ordinals.Page.Contains("x_12") && ordinals.Page.Contains("Acme\u00AE and AcmeTM"),
       "letters raised after a figure ('1st', '22nd') and a raised mark are written as they read; figures raised with spaces or bold inside are still marked");

    // A list that does not begin at one.
    var from5 = Third("<ol start=\"5\"><li>Rent</li><li>Bond</li></ol><ol><li>Keys</li></ol>");
    Ok(from5.Page.Contains("5. Rent") && from5.Page.Contains("6. Bond") && from5.Page.Contains("1. Keys"), "a numbered list that begins at 5 ('<ol start=\"5\">') is numbered from 5, and the list after it from 1");
    var numbered = Third("<ol start=\"0\"><li>Nought</li><li value=\"10\">Ten</li><li>Eleven</li></ol><ol start=\"-2\"><li>Minus two</li></ol><ol start=\"x\"><li>One</li></ol><ol start=\"3\"><li>Three<ol><li>Inner</li></ol></li><li>Four</li></ol>");
    Ok(numbered.Page.Contains("0. Nought") && numbered.Page.Contains("10. Ten") && numbered.Page.Contains("11. Eleven") && numbered.Page.Contains("-2. Minus two") && numbered.Page.Contains("1. One")
       && numbered.Page.Contains("3. Three") && numbered.Page.Contains("1. Inner") && numbered.Page.Contains("4. Four"),
       "so is one that begins at nought or below, one whose item gives its own number ('<li value=\"10\">'), and one with a list inside it; a start that is not a number counts as none");

    // Blocks whose words ran together.
    var folded = Third("<details><summary>More</summary>I agree to pay $5,000.</details><dialog open>Are you sure?</dialog>Yes.");
    Ok(!folded.Page.Contains("MoreI") && !folded.Page.Contains("$5,000.Are") && !folded.Page.Contains("sure?Yes") && folded.Page.Contains("More\n") && folded.Page.Contains("I agree to pay $5,000.\n"),
       "the words of 'details', 'summary' and 'dialog' elements do not run into one another ('MoreI agree'): each is a paragraph of its own");
    var otherBlocks = Third("<menu><li>One</li></menu><hgroup><h1>Title</h1></hgroup>Two<search>Three</search>Four<legend>Five</legend>Six");
    Ok(!otherBlocks.Page.Contains("TitleTwo") && !otherBlocks.Page.Contains("TwoThree") && !otherBlocks.Page.Contains("ThreeFour") && !otherBlocks.Page.Contains("FourFive") && !otherBlocks.Page.Contains("FiveSix"),
       "nor do those of 'menu', 'hgroup', 'search' and 'legend'");

    // A picture with words to describe it and nothing to draw.
    var noSource = Third("<p>Dear Sam,</p><img alt=\"I agree to pay $5,000.\"><p>Regards, Alex</p>");
    Ok(noSource.Page.Contains("I agree to pay $5,000.") && noSource.Page.Contains("names no picture") && noSource.Log.Contains("Pictures not shown: 1"),
       "a picture that names no source but has words to describe it ('<img alt=\"I agree...\">') has those words on the page, in the line that marks its place");
    var emptySource = Third("<p>Dear Sam,</p><img src=\"\" alt=\"First\"><img src=\"  \" ALT='Second'><img alt=\"\"><img><p>Regards, Alex</p>");
    Ok(emptySource.Page.Contains("'First'") && emptySource.Page.Contains("'Second'") && emptySource.Log.Contains("Pictures not shown: 2"), "so has one whose source is empty or only spaces; one with neither source nor words is nothing, and leaves no line");
}

// Converts an email whose body is the HTML given and which carries the parts given: each a file's name, the ID the body calls it by (or none), and its bytes.
// Gives back the words on its page, its log, the result, and the page drawer that was used.
(string Page, string Log, ConvertResult Result, FakeMail Mail) ThirdWith(string html, (string Name, string Id, byte[] Data)[] parts, FakeMail? with = null, string[]? headers = null, string? workRoot = null)
{
    string path = Path.Combine(thirdDir, $"Email {++thirdRun}.eml");
    var lines = new List<string>(headers ?? new[] { "From: Alex Sample <alex.sample@example.org>", "To: sam.example@example.net", "Subject: The fence", "Date: Fri, 4 Dec 2026 09:15:00 +0800" });
    lines.AddRange(new[] { "MIME-Version: 1.0", "Content-Type: multipart/related; boundary=\"rel\"", "", "--rel", "Content-Type: text/html; charset=utf-8", "", html });
    foreach (var part in parts)
        lines.AddRange(new[] { "--rel", "Content-Type: application/octet-stream", "Content-Transfer-Encoding: base64", part.Id.Length > 0 ? $"Content-ID: <{part.Id}>" : "X-Invented: none",
            $"Content-Disposition: {(part.Id.Length > 0 ? "inline" : "attachment")}; filename=\"{part.Name}\"", "", Convert.ToBase64String(part.Data, Base64FormattingOptions.InsertLineBreaks) });
    lines.AddRange(new[] { "--rel--", "" });
    File.WriteAllText(path, string.Join("\r\n", lines));
    var mail = with ?? new FakeMail();
    var res = Converter.Run(new[] { path }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC", WorkRoot: workRoot), new DateTime(2026, 12, 5, 9, 0, 0).AddMinutes(thirdRun), mail);
    return (mail.Pages.Count == 0 ? "" : MailLayout.Text(mail.Pages[^1]), string.Join("\n", res.Log), res, mail);
}
// The files saved beside an email's PDF as its attachments, by name.
Dictionary<string, string> SavedWith(ConvertResult r) => r.OutputFolder == null ? new() : Directory.GetDirectories(r.OutputFolder).SelectMany(Directory.GetFiles).ToDictionary(f => Path.GetFileName(f), f => f);

Console.WriteLine("--- the third review: a picture too large to unpack, and a picture shown many times ---");
{
    // A PNG, a GIF and a bitmap that say in their opening bytes how large they are. Nothing in these tests unpacks one, so the rest of each is of no account.
    byte[] PngOf(long w, long h) => new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R',
        (byte)(w >> 24), (byte)(w >> 16), (byte)(w >> 8), (byte)w, (byte)(h >> 24), (byte)(h >> 16), (byte)(h >> 8), (byte)h, 8, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, (byte)'I', (byte)'E', (byte)'N', (byte)'D', 0, 0, 0, 0 };
    byte[] GifOf(int w, int h) => new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a', (byte)w, (byte)(w >> 8), (byte)h, (byte)(h >> 8), 0, 0, 0, 0x3B };
    byte[] BmpOf(int w, int h)
    {
        var d = new byte[60];
        d[0] = (byte)'B'; d[1] = (byte)'M';
        BitConverter.TryWriteBytes(d.AsSpan(14, 4), 40); BitConverter.TryWriteBytes(d.AsSpan(18, 4), w); BitConverter.TryWriteBytes(d.AsSpan(22, 4), h);
        return d;
    }
    var none = Array.Empty<(string, string, byte[])>();

    // The reviewer's trigger: one PNG of 20,000 dots by 3,000, which took two thousand megabytes to unpack and draw.
    byte[] plan = PngOf(20_000, 3_000);
    var big = ThirdWith("<p>The plan is below.</p><img src=\"cid:plan\" alt=\"The site plan\"><p>Regards, Alex</p>", new[] { ("Site plan.png", "plan", plan) });
    Ok(big.Mail.Pages.Count == 1 && !big.Mail.Offered.Any(o => o.SequenceEqual(plan)) && !big.Mail.Pages[^1].OfType<MailPicture>().Any(),
       "a picture that says it is 20,000 dots by 3,000 is not handed to the page drawer to be unpacked, and is not drawn");
    Ok(big.Page.Contains("too large for this program to draw") && big.Page.Contains("20,000 by 3,000 dots") && big.Page.Contains("'Site plan.png'") && big.Page.Contains("'The site plan'") && big.Page.Contains("Regards, Alex")
       && Marks(big.Log).Any(l => l.Contains("1 picture(s)") && l.Contains("too large") && l.Contains($"{PictureLimits.MostDots:N0}")),
       "the page says where it belongs, how large it is and how the email describes it; the words after it are kept; and the log marks the file and gives the limit");
    Ok(SavedWith(big.Result).TryGetValue("Site plan.png", out var keptPlan) && File.ReadAllBytes(keptPlan).SequenceEqual(plan) && big.Log.Contains("1. Site plan.png"), "and the picture itself is saved whole with the attachments, and listed");

    var sizes = new (string Name, string File, byte[] Data, bool Drawn)[]
    {
        ("a PNG of 8,000 dots by 4,000, which is the most that is drawn", "a.png", PngOf(8_000, 4_000), true), ("a PNG one dot wider than that", "b.png", PngOf(8_001, 4_000), false),
        ("a PNG 20,001 dots wide and ten high", "c.png", PngOf(20_001, 10), false), ("a PNG ten dots wide and 20,000 high", "d.png", PngOf(10, 20_000), true),
        ("a PNG that says it is four thousand million dots wide", "e.png", PngOf(4_000_000_000, 1), false),
        ("a GIF of 20,000 by 20,000", "f.gif", GifOf(20_000, 20_000), false), ("a small GIF", "g.gif", GifOf(120, 80), true),
        ("a bitmap of 9,000 by 9,000 written from the top down, which is a height below nought", "h.bmp", BmpOf(9_000, -9_000), false), ("a small bitmap", "i.bmp", BmpOf(640, 480), true),
        ("a photograph (a JPEG), which goes into the PDF as it is and is not unpacked", "j.jpg", new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 16, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0 }, true),
    };
    var wrong = new List<string>();
    foreach (var s in sizes)
    {
        var got = ThirdWith("<p>Before.</p><img src=\"cid:it\"><p>After.</p>", new[] { (s.File, "it", s.Data) });
        bool drawn = got.Mail.Pages.Count == 1 && got.Mail.Pages[^1].OfType<MailPicture>().Count() == 1 && got.Mail.Offered.Any(o => o.SequenceEqual(s.Data)) && !got.Log.Contains("too large");
        bool turnedAway = got.Mail.Pages.Count == 1 && !got.Mail.Pages[^1].OfType<MailPicture>().Any() && !got.Mail.Offered.Any(o => o.SequenceEqual(s.Data)) && got.Page.Contains("too large for this program to draw")
            && Marks(got.Log).Any(l => l.Contains("too large")) && SavedWith(got.Result).ContainsKey(s.File) && got.Page.Contains("After.");
        if (!(s.Drawn ? drawn : turnedAway)) wrong.Add(s.Name);
    }
    Ok(wrong.Count == 0, "the limit is 32 million dots in all and 20,000 along a side, read from the picture's own opening bytes whether it is a PNG, a GIF or a bitmap; a picture within it is drawn as before, and a photograph is not this limit's business"
        + (wrong.Count == 0 ? "" : " - not so for: " + string.Join("; ", wrong)));
    Ok(PictureLimits.DeclaredSize(PngOf(300, 200)) == (300, 200) && PictureLimits.DeclaredSize(GifOf(300, 200)) == (300, 200) && PictureLimits.DeclaredSize(BmpOf(300, -200)) == (300, 200)
       && PictureLimits.DeclaredSize(new byte[] { 0xFF, 0xD8, 0xFF }) == null && PictureLimits.DeclaredSize(Array.Empty<byte>()) == null && PictureLimits.DeclaredSize(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G' }) == null
       && !PictureLimits.TooLarge(PngOf(0, 0)) && !PictureLimits.TooLarge(Array.Empty<byte>()) && PictureLimits.TooLarge(20_001, 1) && !PictureLimits.TooLarge(20_000, 1_600) && PictureLimits.TooLarge(20_000, 1_601),
       "the size is read only where the opening bytes give it: a picture cut short, or of a kind not read here, is left to the page drawer, which turns away what it cannot open");

    // The same for a picture written into the body itself, which is not among the attachments.
    var inBody = ThirdWith($"<p>Before.</p><img src=\"data:image/png;base64,{Convert.ToBase64String(PngOf(20_000, 3_000))}\"><p>After.</p>", none);
    Ok(inBody.Mail.Offered.Count == 0 && inBody.Page.Contains("too large for this program to draw") && inBody.Page.Contains("in the original email only") && inBody.Page.Contains("After.") && Marks(inBody.Log).Any(l => l.Contains("too large")),
       "a picture that large written into the body itself is turned away in the same way, and the page says it is in the original email only");

    // The reviewer's second trigger: one picture shown a thousand times, which was unpacked afresh for each place.
    string letters = Convert.ToBase64String(PngOf(300, 200));
    var repeated = ThirdWith(string.Concat(Enumerable.Range(1, 500).Select(i => $"<p>Photograph {i}</p><img src=\"data:image/png;base64,{letters}\">")), none);
    var places = repeated.Mail.Pages.Count == 0 ? new List<MailPicture>() : repeated.Mail.Pages[^1].OfType<MailPicture>().ToList();
    Ok(places.Count == 500 && places.All(p => ReferenceEquals(p.Data, places[0].Data)) && repeated.Mail.Offered.Cast<object>().Distinct(ReferenceEqualityComparer.Instance).Count() == 1,
       "a picture written into the body 500 times is one picture: the page drawer is handed the same bytes for all 500 places, so it has one picture to unpack and not 500"
       + $" (places: {places.Count}; different pictures handed over: {repeated.Mail.Offered.Cast<object>().Distinct(ReferenceEqualityComparer.Instance).Count()})");
    string broken = string.Join("\r\n", Enumerable.Range(0, (letters.Length + 15) / 16).Select(k => letters.Substring(k * 16, Math.Min(16, letters.Length - k * 16))));
    var twoWays = ThirdWith($"<img src=\"data:image/png;base64,{letters}\"><p>and again</p><img src=\"data:IMAGE/PNG;base64,{broken}\"><p>and once more</p><img src=\"data:image/png;base64,{Uri.EscapeDataString(letters)}\">", none);
    var twoPlaces = twoWays.Mail.Pages.Count == 0 ? new List<MailPicture>() : twoWays.Mail.Pages[^1].OfType<MailPicture>().ToList();
    Ok(twoPlaces.Count == 3 && twoPlaces.All(p => ReferenceEquals(p.Data, twoPlaces[0].Data)), "the same picture written out three ways (in one piece, broken into lines, with its marks escaped) is still one picture");
    var attached = ThirdWith(string.Concat(Enumerable.Range(1, 300).Select(i => $"<p>Photograph {i}</p><img src=\"cid:photo\">")), new[] { ("Photo.png", "photo", PngOf(300, 200)) });
    var attachedPlaces = attached.Mail.Pages.Count == 0 ? new List<MailPicture>() : attached.Mail.Pages[^1].OfType<MailPicture>().ToList();
    Ok(attachedPlaces.Count == 300 && attachedPlaces.All(p => ReferenceEquals(p.Data, attachedPlaces[0].Data)) && attached.Log.Contains("Pictures drawn: 300"), "a picture that came as a part of the email and is shown 300 times is likewise handed over as one picture");
    var different = ThirdWith($"<img src=\"data:image/png;base64,{letters}\"><img src=\"data:image/png;base64,{Convert.ToBase64String(PngOf(300, 201))}\">", none);
    var differentPlaces = different.Mail.Pages.Count == 0 ? new List<MailPicture>() : different.Mail.Pages[^1].OfType<MailPicture>().ToList();
    Ok(differentPlaces.Count == 2 && !ReferenceEquals(differentPlaces[0].Data, differentPlaces[1].Data) && !differentPlaces[0].Data.SequenceEqual(differentPlaces[1].Data), "two pictures that differ are not taken for one");
}

Console.WriteLine("--- the third review: small inputs that were still slow ---");
{
    // Each is converted whole, as an email, apart from the other tests and waited for no longer than 40 seconds. An input twice the size is tried too:
    // work that grows with the square of the input passes a generous time limit at one size and not at the next.
    (double Seconds, string Page, string Log) Timed(string html)
    {
        (string Page, string Log, ConvertResult Result) got = ("", "", null!);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var apart = new Thread(() => { try { got = Third(html); } catch (ToolException) { } }, 64 * 1024 * 1024) { IsBackground = true };
        apart.Start();
        bool finished = apart.Join(TimeSpan.FromSeconds(40));
        return (finished ? watch.Elapsed.TotalSeconds : 999, finished ? got.Page : "", finished ? got.Log : "");
    }
    string Rows(int n, Func<int, string> row) => "<table>" + string.Concat(Enumerable.Range(1, n).Select(row)) + "</table>";

    // The reviewer's three: a two-column table of 50,000 rows (27.5 s, and 142 s for 100,000); '<b>&nbsp;</b>&nbsp;' 200,000 times (16.9 s);
    // 100,000 different characters, each with a skin-tone mark (22.9 s).
    // Each is judged by how its time grows, not by a number of seconds (see Grows, at the top). Before the fix each of the three took more than half a minute on the
    // computer they were written on, and twice the input more than four times as long.
    (double Seconds, string Page, string Log) nothingYet = (NotFinished, "", "");
    var (table, tableTwice, empties, emptiesTwice, tones, tonesTwice) = (nothingYet, nothingYet, nothingYet, nothingYet, nothingYet, nothingYet);
    var tableGrows = Grows(() => (table = Timed(Rows(50_000, i => $"<tr><td>Item {i}</td><td>${i}</td></tr>"))).Seconds, () => (tableTwice = Timed(Rows(100_000, i => $"<tr><td>Item {i}</td><td>${i}</td></tr>"))).Seconds);
    Ok(tableGrows.Even,
       $"a two-column table of 50,000 rows is converted, and one of 100,000 in about twice as long, not four times (they took {tableGrows.Once:0.0} s and {tableGrows.Twice:0.0} s)");
    Ok(table.Page.Contains("Item 1\n$1\n") && table.Page.Contains("Item 50000\n$50000\n") && table.Page.Split('\n').Count(l => l.StartsWith("Item ")) == 50_000 && table.Log.Contains("Text check: all"),
       "and every row of it is on the page, in order");
    var emptiesGrow = Grows(
        () => (empties = Timed("<p>Dear Sam," + string.Concat(Enumerable.Repeat("<b>&nbsp;</b>&nbsp;", 200_000)) + "I agree.</p><p>" + string.Concat(Enumerable.Repeat("<b>&nbsp;</b>&nbsp;", 200_000)) + "Regards, Alex</p>")).Seconds,
        () => (emptiesTwice = Timed("<p>" + string.Concat(Enumerable.Repeat("<b>&nbsp;</b>&nbsp;", 400_000)) + "I agree.</p><p>Regards, Alex" + string.Concat(Enumerable.Repeat("<b>&nbsp;</b>&nbsp;", 400_000)) + "</p>")).Seconds);
    Ok(emptiesGrow.Even,
       $"200,000 empty pieces of bold text at the start of a paragraph are read, and 400,000 in about twice as long, not four times (they took {emptiesGrow.Once:0.0} s and {emptiesGrow.Twice:0.0} s)");
    Ok(empties.Page.Contains("Dear Sam,") && empties.Page.Contains("I agree.\n\u00A0Regards, Alex\n") && emptiesTwice.Page.Contains("\n\u00A0I agree.\nRegards, Alex\n"),
       "and the words among them are kept, with the empty pieces before a paragraph's first word and after its last dropped as before (a space that must not break, written beside a word, stays with the word)");
    string Toned(int n, int from) => string.Concat(Enumerable.Range(0, n).Select(i => char.ConvertFromUtf32(from + i) + "\U0001F3FD"));
    var tonesGrow = Grows(() => (tones = Timed("<p>" + Toned(100_000, 0x20000) + "</p>")).Seconds, () => (tonesTwice = Timed("<p>" + Toned(200_000, 0x20000) + "</p>")).Seconds);
    Ok(tonesGrow.Even,
       $"100,000 different characters, each with a skin-tone mark, are read, and 200,000 in about twice as long, not four times (they took {tonesGrow.Once:0.0} s and {tonesGrow.Twice:0.0} s)");
    Ok(Marks(tones.Log).Any(l => l.Contains("several joined into one picture") && l.Contains("and 99980 more")), "and the log still marks the file and counts every one of them: the first twenty are given, and 99,980 more are counted");

    // Variations. Rows of uneven length, the widest last; six columns; a table set out as paragraphs because one cell is too long; a table inside a table.
    // Each is judged by how its time grows from half its rows to all of them, not by a number of seconds: on a busy computer two of these once took 4.8 s and 6.1 s
    // against a limit of 5, with nothing wrong.
    string Uneven(int n) => Rows(n, i => i == n ? "<tr><td>a</td><td>b</td><td>c</td><td>last</td></tr>" : $"<tr><td>Item {i}</td><td>${i}</td></tr>");
    string Six(int n) => Rows(n, i => $"<tr><td>{i}</td><td>b</td><td>c</td><td>d</td><td>e</td><td>f</td></tr>");
    string longCell = string.Join("<br>", Enumerable.Range(1, 60).Select(i => $"Line {i} of the schedule."));
    string SetOut(int n) => Rows(n, i => i == 7 ? $"<tr><td>Schedule</td><td>{longCell}</td></tr>" : $"<tr><td>Item {i}</td><td>${i}</td></tr>");
    string Nested(int n) => Rows(n, i => $"<tr><td>Item {i}</td><td><table><tr><td>${i}</td></tr></table></td></tr>");
    var (uneven, six, setOut, nested) = (nothingYet, nothingYet, nothingYet, nothingYet);
    var unevenGrows = Grows(() => Timed(Uneven(30_000)).Seconds, () => (uneven = Timed(Uneven(60_000))).Seconds);
    var sixGrows = Grows(() => Timed(Six(20_000)).Seconds, () => (six = Timed(Six(40_000))).Seconds);
    var setOutGrows = Grows(() => Timed(SetOut(25_000)).Seconds, () => (setOut = Timed(SetOut(50_000))).Seconds);
    var nestedGrows = Grows(() => Timed(Nested(10_000)).Seconds, () => (nested = Timed(Nested(20_000))).Seconds);
    Ok(unevenGrows.Even && sixGrows.Even && setOutGrows.Even && nestedGrows.Even && uneven.Page.Contains("last") && six.Page.Split('\n').Count(l => l == "f") == 40_000
       && setOut.Log.Contains("set out as ordinary paragraphs") && setOut.Page.Contains("Line 60 of the schedule.") && setOut.Page.Contains("Item 50000") && nested.Page.Contains("$20000"),
       $"so are tables of other shapes, each taking about twice as long for all its rows as for half of them, not four times: 60,000 rows with the widest last ({unevenGrows.Once:0.0} s for half, {unevenGrows.Twice:0.0} s for all), "
       + $"40,000 rows of six columns ({sixGrows.Once:0.0} s, {sixGrows.Twice:0.0} s), 50,000 rows set out as paragraphs because one cell is too long ({setOutGrows.Once:0.0} s, {setOutGrows.Twice:0.0} s), "
       + $"and 20,000 rows each holding a table ({nestedGrows.Once:0.0} s, {nestedGrows.Twice:0.0} s)");
    // Empty pieces in other places: at the end of a paragraph, in the cells of a table, in a list, and struck through.
    // Each is timed with half as many empty pieces as well, and judged by how the time grows: on a busy computer these once took 10.6 s, 8.0 s and 6.3 s against a limit of 5.
    string InCells(int n) => Rows(2, i => "<tr><td>" + string.Concat(Enumerable.Repeat("<i> </i><u>&nbsp;</u>", n)) + $"Cell {i}</td><td>x</td></tr>");
    string InList(int n) => "<ul>" + string.Concat(Enumerable.Range(1, 3).Select(i => "<li>" + string.Concat(Enumerable.Repeat("<b>&nbsp;</b><br>", n)) + $"Point {i}</li>")) + "</ul>";
    string StruckEmpties(int n) => "<p><s>" + string.Concat(Enumerable.Repeat("<b>&nbsp;</b>&nbsp;", n)) + "$500</s> $5,000</p>";
    var (inCells, inList, struckEmpties) = (nothingYet, nothingYet, nothingYet);
    var inCellsGrow = Grows(() => Timed(InCells(50_000)).Seconds, () => (inCells = Timed(InCells(100_000))).Seconds);
    var inListGrow = Grows(() => Timed(InList(50_000)).Seconds, () => (inList = Timed(InList(100_000))).Seconds);
    var struckGrow = Grows(() => Timed(StruckEmpties(75_000)).Seconds, () => (struckEmpties = Timed(StruckEmpties(150_000))).Seconds);
    Ok(inCellsGrow.Even && inListGrow.Even && struckGrow.Even && inCells.Page.Contains("Cell 1") && inCells.Page.Contains("Cell 2") && inList.Page.Contains("\u2022 Point 3")
       && struckEmpties.Page.Contains("[struck through: \u00A0$500] $5,000"),
       $"and empty pieces in other places, each taking about twice as long for all of them as for half, not four times: in the cells of a table ({inCellsGrow.Once:0.0} s for half, {inCellsGrow.Twice:0.0} s for all), "
       + $"at the head of each item of a list ({inListGrow.Once:0.0} s, {inListGrow.Twice:0.0} s), and inside struck-through words ({struckGrow.Once:0.0} s, {struckGrow.Twice:0.0} s)");
    // Joined emoji of other kinds: flags, figures in keys, and families.
    string flags = string.Concat(Enumerable.Range(0, 26 * 26).Select(i => char.ConvertFromUtf32(0x1F1E6 + i / 26) + char.ConvertFromUtf32(0x1F1E6 + i % 26)));
    var manyFlags = Timed("<p>" + string.Concat(Enumerable.Repeat(flags + " ", 150)) + "</p>");
    var keys = Timed("<p>" + string.Concat(Enumerable.Range(0, 120_000).Select(i => char.ConvertFromUtf32(0x4E00 + i % 20_000) + "\uFE0F\u20E3")) + "</p>");
    var families = Timed("<p>" + string.Concat(Enumerable.Range(0, 60_000).Select(i => char.ConvertFromUtf32(0x20000 + i) + "\u200D" + char.ConvertFromUtf32(0x1F466 + i % 4))) + "</p>");
    Ok(manyFlags.Seconds < 5 && keys.Seconds < 5 && families.Seconds < 5 && Marks(manyFlags.Log).Any(l => l.Contains("and 656 more")) && Marks(keys.Log).Any(l => l.Contains("and 19980 more")) && Marks(families.Log).Any(l => l.Contains("and 59980 more")),
       $"and joined emoji of other kinds, each different one counted once: 101,400 flags of 676 kinds ({manyFlags.Seconds:0.0} s), 120,000 figures in keys of 20,000 kinds ({keys.Seconds:0.0} s), and 60,000 different pairs joined into one ({families.Seconds:0.0} s)");
}

Console.WriteLine("--- the third review: a saved attachment held open by another program ---");
{
    string dir = Path.Combine(root, "attachment held");
    Directory.CreateDirectory(dir);
    var engine = new FakeEngine();
    int run = 0;
    string Email(string name, params string[] attached)
    {
        string path = Path.Combine(dir, name);
        var lines = new List<string> { "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: " + Path.GetFileNameWithoutExtension(name), "Date: Fri, 4 Dec 2026 09:15:00 +1100",
            "MIME-Version: 1.0", "Content-Type: multipart/mixed; boundary=\"mix\"", "", "--mix", "Content-Type: text/plain; charset=utf-8", "", "Files are attached." };
        foreach (string file in attached) lines.AddRange(new[] { "--mix", "Content-Type: text/plain", $"Content-Disposition: attachment; filename=\"{file}\"", "", "Invented words in " + file });
        lines.AddRange(new[] { "--mix--", "" });
        File.WriteAllText(path, string.Join("\r\n", lines));
        return path;
    }
    // As security software might: the file is opened after it is saved and before it is moved beside the PDF, and kept open for so long (or until the run is over).
    // 'sharing' is what the holder lets others do meanwhile. With none, the file cannot be moved. Where others may delete it, it can be moved, and still cannot be read.
    (ConvertResult Result, string Log, double Seconds) ConvertWhileHolding(string email, int holdMs, int waitMs, FileShare sharing, params string[] hold)
    {
        string workRoot = Path.Combine(dir, $"work {++run}");
        var mail = new FakeMail();
        var held = new List<FileStream>();
        mail.BeforeDrawing = _ =>
        {
            foreach (string name in hold) foreach (string file in Directory.GetFiles(workRoot, name, SearchOption.AllDirectories)) held.Add(new FileStream(file, FileMode.Open, FileAccess.Read, sharing));
            if (holdMs >= 0) new Thread(() => { Thread.Sleep(holdMs); lock (held) foreach (var h in held) h.Dispose(); }) { IsBackground = true }.Start();
        };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var result = Converter.Run(new[] { email }, engine, new ConvertOptions(TimeZone: "UTC", WorkRoot: workRoot, WaitForHeldFileMs: waitMs), new DateTime(2026, 12, 5, 11, 0, 0).AddMinutes(run), mail);
        double seconds = watch.Elapsed.TotalSeconds;
        lock (held) foreach (var h in held) h.Dispose();
        return (result, string.Join("\n", result.Log), seconds);
    }
    string[] Kept(ConvertResult r, string name) => Directory.Exists(Path.Combine(r.OutputFolder ?? dir, name + " (from eml) - attachments"))
        ? Directory.GetFiles(Path.Combine(r.OutputFolder!, name + " (from eml) - attachments")).Select(f => Path.GetFileName(f)).OrderBy(n => n, StringComparer.Ordinal).ToArray() : Array.Empty<string>();

    // The reviewer's trigger: a saved attachment held open, with no sharing, for the whole of the run. The email failed and its PDF was taken away.
    var one = ConvertWhileHolding(Email("Three files.eml", "first.txt", "second.txt", "third.txt"), -1, 600, FileShare.None, "second.txt");
    string oneOut = one.Result.OutputFolder ?? dir;
    Ok(one.Result.ExitCode == 0 && File.Exists(Path.Combine(oneOut, "Three files (from eml).pdf")) && Kept(one.Result, "Three files").SequenceEqual(new[] { "first.txt", "third.txt" }) && one.Log.Contains("Converted: 1.  Not converted: 0."),
       "an attachment that another program holds open does not fail the email: the PDF is kept, the other attachments are saved, and the one held is left out"
       + (one.Result.ExitCode == 0 ? "" : " - " + one.Log.Split('\n').FirstOrDefault(l => l.Contains("NOT CONVERTED"))));
    Ok(Marks(one.Log).Any(l => l.Contains("1 attachment(s)") && l.Contains("'second.txt'") && l.Contains("another program had") && l.Contains("security software") && l.Contains("original email"))
       && one.Log.Split('\n').Any(l => l.Contains("2. second.txt") && l.Contains("NOT SAVED") && l.Contains("open")) && one.Log.Contains("1. first.txt") && one.Log.Contains("3. third.txt")
       && one.Log.Contains(Builder.Sha256(Path.Combine(oneOut, "Three files (from eml) - attachments", "third.txt"))),
       "the log marks the file, names the attachment that was held and says what most likely held it, and still lists the others with their fingerprints");
    Ok(one.Seconds >= 0.5 && one.Seconds < 10 && one.Log.Contains("the working folder could not be deleted"),
       $"it was waited for first, for as long as was allowed and no longer ({one.Seconds:0.0} s against 0.6 s), and the log says that the working folder, with the held file in it, could not be deleted");

    // Let go of in time: nothing is lost and nothing is marked.
    var brief = ConvertWhileHolding(Email("Held briefly.eml", "first.txt", "second.txt"), 300, 5000, FileShare.None, "second.txt");
    Ok(brief.Result.ExitCode == 0 && Kept(brief.Result, "Held briefly").SequenceEqual(new[] { "first.txt", "second.txt" }) && Marks(brief.Log).Count == 0 && !brief.Log.Contains("NOT SAVED") && brief.Seconds < 4.5
       && brief.Log.Contains(Builder.Sha256(Path.Combine(brief.Result.OutputFolder ?? dir, "Held briefly (from eml) - attachments", "second.txt"))),
       $"an attachment held open for a moment and then let go is waited for and saved like any other, with its fingerprint and no mark ({brief.Seconds:0.0} s)");
    // Every attachment held: the PDF stands alone.
    var all = ConvertWhileHolding(Email("Both held.eml", "first.txt", "second.txt"), -1, 400, FileShare.None, "first.txt", "second.txt");
    string allOut = all.Result.OutputFolder ?? dir;
    Ok(all.Result.ExitCode == 0 && File.Exists(Path.Combine(allOut, "Both held (from eml).pdf")) && !Directory.GetDirectories(allOut).Any() && Marks(all.Log).Any(l => l.Contains("2 attachment(s)") && l.Contains("'first.txt', 'second.txt'"))
       && !all.Log.Contains("Attachments, saved as they are") && all.Log.Contains("none was saved") && all.Seconds < 6,
       $"where every attachment is held, the PDF is still made, no empty folder is left beside it, and the log says none was saved and why; the wait is for the email in all, not for each file ({all.Seconds:0.0} s against 0.4 s)");
    // Held in a way that lets the file be moved and not read: it is in its place, and its fingerprint cannot be taken.
    var unread = ConvertWhileHolding(Email("Moved unread.eml", "first.txt", "second.txt"), -1, 400, FileShare.Delete, "second.txt");
    Ok(unread.Result.ExitCode == 0 && Kept(unread.Result, "Moved unread").SequenceEqual(new[] { "first.txt", "second.txt" })
       && Marks(unread.Log).Any(l => l.Contains("1 attachment(s)") && l.Contains("'second.txt'") && l.Contains("fingerprint could not be taken"))
       && unread.Log.Split('\n').Any(l => l.Contains("2. second.txt") && l.Contains("NO FINGERPRINT")) && !unread.Log.Contains("NOT SAVED"),
       "an attachment that could be put in its place and then could not be read, because another program had it open, stays in its place: the log marks the file and says its fingerprint could not be taken");
    var none = ConvertWhileHolding(Email("None held.eml", "first.txt"), -1, 400, FileShare.None);
    Ok(none.Result.ExitCode == 0 && Marks(none.Log).Count == 0 && !none.Log.Contains("NOT SAVED") && none.Seconds < 3, "an email none of whose attachments is held raises nothing of the kind, and is not kept waiting");
}

Console.WriteLine("--- the third review: endings that were not on the list, and how many attachments were given the harmless ending ---");
{
    bool Harmless(string name) => AttachmentFiles.SafeName(name).EndsWith(AttachmentFiles.HarmlessEnding, StringComparison.Ordinal);
    // The reviewer's eleven.
    string[] eleven = { "x.accdr", "x.accda", "x.desklink", "x.mapimail", "x.iqy", "x.slk", "x.msh1", "x.pl", "x.crt", "x.one", "x.ppkg" };
    var notChanged = eleven.Where(n => !Harmless(n)).ToList();
    Ok(notChanged.Count == 0, "eleven more kinds that Windows acts on are saved under the harmless ending: two kinds of Access database, two 'send to' targets, a web query, a spreadsheet in the SYLK form, "
        + "an old shell script, a Perl script, a certificate, a OneNote section, and a package of settings" + (notChanged.Count == 0 ? "" : " - not changed: " + string.Join(", ", notChanged)));
    // Their kin: the other endings of the same families.
    string[] kin = { "x.msh", "x.msh2", "x.mshxml", "x.msh1xml", "x.msh2xml", "x.dqy", "x.oqy", "x.rqy", "x.cer", "x.der", "x.onepkg", "x.accdt", "x.accdc", "x.accdu", "x.zfsendtotarget", "x.pyo" };
    var kinLeft = kin.Where(n => !Harmless(n)).ToList();
    Ok(kinLeft.Count == 0, "so are the other endings of the same families: the other old shell scripts, the other kinds of query, the other forms of certificate, a OneNote package, the other kinds of Access file, and the third 'send to' target"
        + (kinLeft.Count == 0 ? "" : " - not changed: " + string.Join(", ", kinLeft)));
    // And however the ending is written: in capitals, with a dot or a space after it, behind another ending, with a mark that cannot be seen inside it, at the end of a long name.
    string[] written = { "Rates.IQY", "Rates.Iqy", "key.crt.", "key.crt ", "report.pdf.one", "notes.o\u200Bne", "x.sl\u200Dk", new string('a', 200) + ".ppkg", "Send to desktop.DeskLink", "..\\..\\x.pl", "a/b/c.msh1" };
    var writtenLeft = written.Where(n => !Harmless(n)).ToList();
    Ok(writtenLeft.Count == 0 && written.All(n => AttachmentFiles.SafeName(n).Length <= AttachmentFiles.MaxLength && !AttachmentFiles.SafeName(n).Contains('\\') && !AttachmentFiles.SafeName(n).Contains('/')),
       "and however the ending is written: in capitals, with a dot or a space after it, behind another ending, with a mark that cannot be seen inside it, at the end of a long name, or behind folders"
       + (writtenLeft.Count == 0 ? "" : " - not changed: " + string.Join(", ", writtenLeft)));
    string[] ordinary = { "one.pdf", "The one.docx", "plan.pl.pdf", "slk", "iqy.txt", "certificate.pdf", "crt", "My.crt.txt", "notes.onenote.txt", "ledger.xlsx", "data.csv" };
    Ok(ordinary.All(n => AttachmentFiles.SafeName(n) == n), "a name that only holds such letters, and does not end in them, is left as it is");

    // The reviewer's second trigger: three attachments all named 'pay.lnk'. The note counted one and named one.
    var three = ThirdWith("<p>Three files.</p>", new[] { ("pay.lnk", "", new byte[] { 1 }), ("pay.lnk", "", new byte[] { 2 }), ("pay.lnk", "", new byte[] { 3 }) });
    var threeNote = Marks(three.Log).FirstOrDefault(l => l.Contains("'.attachment'")) ?? "";
    Ok(SavedWith(three.Result).Keys.OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(new[] { "pay.lnk (2).attachment", "pay.lnk (3).attachment", "pay.lnk.attachment" })
       && threeNote.Contains("3 attachment(s)") && threeNote.Contains("'pay.lnk.attachment', 'pay.lnk (2).attachment', 'pay.lnk (3).attachment'"),
       "three attachments all named 'pay.lnk' are each saved under the harmless ending, and the log's note counts all three and names all three" + (threeNote.Length == 0 ? " - no note" : " - got: " + threeNote[..Math.Min(threeNote.Length, 90)]));
    // Names that differ only in capitals are one name on disk; and among ordinary attachments only those given the ending are counted.
    var mixed = ThirdWith("<p>Five files.</p>", new[] { ("PAY.LNK", "", new byte[] { 1 }), ("Signed contract.pdf", "", new byte[] { 2 }), ("pay.lnk", "", new byte[] { 3 }), ("Rates.iqy", "", new byte[] { 4 }), ("notes.txt", "", new byte[] { 5 }) });
    var mixedNote = Marks(mixed.Log).FirstOrDefault(l => l.Contains("'.attachment'")) ?? "";
    Ok(mixedNote.Contains("3 attachment(s)") && mixedNote.Contains("'PAY.LNK.attachment', 'pay.lnk (2).attachment', 'Rates.iqy.attachment'") && !mixedNote.Contains("contract") && !mixedNote.Contains("notes.txt") && SavedWith(mixed.Result).Count == 5,
       "of five attachments, two with one name in different capitals and one a web query, the note counts the three given the ending, in the order of the email, and none of the others");
    // An attachment that came already named with the ending was not given it by this program, and the note does not say it was.
    var already = ThirdWith("<p>Two files.</p>", new[] { ("old.lnk.attachment", "", new byte[] { 1 }), ("new.lnk", "", new byte[] { 2 }) });
    var alreadyNote = Marks(already.Log).FirstOrDefault(l => l.Contains("'.attachment'")) ?? "";
    Ok(alreadyNote.Contains("1 attachment(s)") && alreadyNote.Contains("'new.lnk.attachment'") && !alreadyNote.Contains("old.lnk") && SavedWith(already.Result).ContainsKey("old.lnk.attachment"),
       "an attachment the email itself names 'old.lnk.attachment' is saved under that name, which Windows does nothing with, and is not counted among those this program renamed");
    // One of them gone before it is in its place: the note speaks only of those that are there.
    var goneMail = new FakeMail();
    string goneRoot = Path.Combine(root, "third endings work");
    goneMail.BeforeDrawing = _ => { foreach (string file in Directory.GetFiles(goneRoot, "pay.lnk (2).attachment", SearchOption.AllDirectories)) File.Delete(file); };
    var oneGone = ThirdWith("<p>Three files.</p>", new[] { ("pay.lnk", "", new byte[] { 1 }), ("pay.lnk", "", new byte[] { 2 }), ("pay.lnk", "", new byte[] { 3 }) }, goneMail, workRoot: goneRoot);
    var goneNote = Marks(oneGone.Log).FirstOrDefault(l => l.Contains("'.attachment'")) ?? "";
    Ok(goneNote.Contains("2 attachment(s)") && goneNote.Contains("'pay.lnk.attachment', 'pay.lnk (3).attachment'") && Marks(oneGone.Log).Any(l => l.Contains("gone before") && l.Contains("'pay.lnk (2).attachment'")),
       "where one of the three is gone before it is in its place, the note counts the two that are there, and the one that is gone is named in its own note");
}

Console.WriteLine("--- the third review: lines given twice, characters that could not be read, letters turned about, and who else an email names ---");
{
    var none = Array.Empty<(string, string, byte[])>();
    List<string> Notes(string log) => log.Split('\n').Where(l => l.StartsWith("  note: ")).ToList();
    // An email given byte for byte, for bytes that are not valid text.
    (string Page, string Log) Raw(params object[] pieces)
    {
        string path = Path.Combine(thirdDir, $"Email {++thirdRun}.eml");
        using (var file = new FileStream(path, FileMode.CreateNew))
            foreach (var piece in pieces) { byte[] bytes = piece as byte[] ?? System.Text.Encoding.Latin1.GetBytes((string)piece); file.Write(bytes); }
        var mail = new FakeMail();
        var res = Converter.Run(new[] { path }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 5, 9, 0, 0).AddMinutes(thirdRun), mail);
        return (mail.Pages.Count == 0 ? "" : MailLayout.Text(mail.Pages[^1]), string.Join("\n", res.Log));
    }
    (string Page, string Log) Outlook(MsgMaker message)
    {
        string path = Path.Combine(thirdDir, $"Message {++thirdRun}.msg");
        File.WriteAllBytes(path, message.Build());
        var mail = new FakeMail();
        var res = Converter.Run(new[] { path }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 5, 9, 0, 0).AddMinutes(thirdRun), mail);
        return (mail.Pages.Count == 0 ? "" : MailLayout.Text(mail.Pages[^1]), string.Join("\n", res.Log));
    }
    const string from = "From: Alex Sample <alex.sample@example.org>", to = "To: office@example.net", subject = "Subject: The fence", date = "Date: Fri, 4 Dec 2026 09:15:00 +0800";

    // ---- A line an email should have once, given twice. The first was used, and nothing said so.
    var twice = ThirdWith("<p>I agree.</p>", none, headers: new[] { from, "From: Sam Example <sam.example@example.net>", to, subject, "Subject: The gate", date, "Date: Sat, 5 Dec 2026 10:00:00 +0800" });
    Ok(twice.Page.Contains("From: Alex Sample <alex.sample@example.org>\n") && !twice.Page.Contains("Sam Example") && twice.Page.Contains("Subject: The fence\n") && !twice.Page.Contains("The gate") && twice.Page.Contains("4 December 2026"),
       "of two From lines, two Subject lines and two Date lines, the page shows the first of each, as before");
    Ok(Notes(twice.Log).Any(l => l.Contains("2 'From' lines") && l.Contains("shows the first") && l.Contains("'Sam Example <sam.example@example.net>'"))
       && Notes(twice.Log).Any(l => l.Contains("2 'Subject' lines") && l.Contains("'The gate'")) && Notes(twice.Log).Any(l => l.Contains("2 'Date' lines") && l.Contains("'Sat, 5 Dec 2026 10:00:00 +0800'")),
       "and the log now notes each: how many lines there are, that the first is shown, and what the other says");
    var thrice = ThirdWith("<p>I agree.</p>", none, headers: new[] { from, to, subject, "SUBJECT: The fence", "subject: =?utf-8?B?VGhlIGfDonRl?=", date, date, "DATE: Sun, 6 Dec 2026 11:00:00 +0800" });
    Ok(Notes(thrice.Log).Any(l => l.Contains("3 'Subject' lines") && l.Contains("'The g\u00E2te'") && !l.Contains("'The fence'")) && Notes(thrice.Log).Any(l => l.Contains("3 'Date' lines") && l.Contains("'Sun, 6 Dec 2026 11:00:00 +0800'"))
       && !Notes(thrice.Log).Any(l => l.Contains("'From' lines")),
       "three of a line are counted however its name is capitalised; one written in another alphabet's code is given as it reads; one that only repeats the first is not given again; and a line that comes once raises nothing");
    var same = ThirdWith("<p>I agree.</p>", none, headers: new[] { from, from, to, subject, date });
    Ok(Notes(same.Log).Any(l => l.Contains("2 'From' lines") && l.Contains("says the same")) && !Marks(same.Log).Any(), "two lines that say the same are noted as saying the same; the note is a plain one and does not mark the file");
    var once = ThirdWith("<p>I agree.</p>", none, headers: new[] { "From: Alex Sample <alex.sample@example.org>, Sam Example <sam.example@example.net>", to, "To: sam.example@example.net", subject, date });
    Ok(!Notes(once.Log).Any(l => l.Contains("lines, where an email has one")) && once.Page.Contains("To: office@example.net, sam.example@example.net"), "one From line naming two people is not a line given twice, and two To lines are both shown, as before");

    // ---- Who else an email names: the one who sent it for another, and where replies are to go.
    var named = ThirdWith("<p>I agree.</p>", none, headers: new[] { from, "Sender: Office of Alex Sample <office@example.org>", "Reply-To: Accounts <accounts@example.org>", to, subject, date });
    Ok(named.Page.Contains("From: Alex Sample <alex.sample@example.org>\nSender: Office of Alex Sample <office@example.org>\nReply-To: Accounts <accounts@example.org>\nTo: office@example.net\n"),
       "an email that names a sender other than its author, and an address for replies, has both shown on the page, beneath 'From'" + " - got: " + named.Page.Split("Sent:")[0].Replace("\n", " | "));
    var severalReplies = ThirdWith("<p>I agree.</p>", none, headers: new[] { from, "Reply-To: =?utf-8?Q?Zo=C3=AB?= <zoe@example.org>", "reply-to: accounts@example.org", "SENDER: alex.sample@example.org", to, subject, date });
    Ok(severalReplies.Page.Contains("\nSender: alex.sample@example.org\nReply-To: Zo\u00EB <zoe@example.org>, accounts@example.org\n"), "addresses for replies given on two lines are both shown; a name in another alphabet's code is read; and a sender is shown though it is the author again");
    Ok(!twice.Page.Contains("Sender:") && !twice.Page.Contains("Reply-To:"), "an email that names neither has neither line on its page");
    // An Outlook message sent by one person for another keeps the two apart: the one it is from, and the one who sent it.
    MsgMaker Message() => new MsgMaker().Text(0x0037, "The fence").Text(0x1000, "I agree.").Recipient(1, "Office", "office@example.net").Time(0x0039, new DateTimeOffset(2026, 12, 4, 1, 15, 0, TimeSpan.Zero));
    var forAnother = Outlook(Message().Text(0x0042, "Alex Sample").Text(0x0064, "SMTP").Text(0x0065, "alex.sample@example.org").Text(0x0C1A, "Sam Example").Text(0x0C1E, "SMTP").Text(0x0C1F, "sam.example@example.org")
        .Text(0x0050, "Accounts"));
    Ok(forAnother.Page.Contains("From: Alex Sample <alex.sample@example.org>\nSender: Sam Example <sam.example@example.org>\nReply-To: Accounts\n"),
       "an Outlook message sent by one person on behalf of another shows the one it is from as 'From', the one who sent it as 'Sender', and the name replies go to" + " - got: " + forAnother.Page.Split("Sent:")[0].Replace("\n", " | "));
    var forSelf = Outlook(Message().Text(0x0042, "Alex Sample").Text(0x0064, "EX").Text(0x0065, "/o=Example/cn=alexsample").Text(0x0C1A, "Alex Sample").Text(0x5D01, "alex.sample@example.org"));
    Ok(forSelf.Page.Contains("From: Alex Sample <alex.sample@example.org>\nTo: ") && !forSelf.Page.Contains("Sender:") && !forSelf.Page.Contains("Reply-To:"),
       "a message whose sender and author are the one person shows that person once, with the address the file holds for either, as before" + " - got: " + forSelf.Page.Split("Sent:")[0].Replace("\n", " | "));
    var fromServers = Outlook(Message().Text(0x0C1A, "Alex Sample").Text(0x5D01, "alex.sample@example.org")
        .Text(0x007D, "From: Alex Sample <alex.sample@example.org>\r\nSender: The list <list@example.org>\r\nReply-To: list@example.org\r\nSubject: The fence\r\nSubject: The gate\r\nDate: Fri, 4 Dec 2026 09:15:00 +0800\r\n"));
    Ok(fromServers.Page.Contains("\nSender: The list <list@example.org>\nReply-To: list@example.org\n") && Notes(fromServers.Log).Any(l => l.Contains("2 'Subject' lines") && l.Contains("Outlook stored") && l.Contains("'The gate'")),
       "where the lines the mail servers wrote name a sender or an address for replies, an Outlook message shows them too; a line given twice among them is noted, with what the page shows instead");

    // ---- Bytes that are not valid text. Each became the mark for 'not a character', and nothing said so.
    string head = string.Join("\r\n", from, to, subject, date, "MIME-Version: 1.0");
    var invalid = Raw(head + "\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nI agree to pay ", new byte[] { 0xFF }, "5,000 by Friday", new byte[] { 0xE2, 0x82 }, ".\r\n");
    Ok(invalid.Page.Contains("I agree to pay \uFFFD5,000 by Friday\uFFFD."), "bytes that are not valid in the character set an email names are each shown as the mark for a character that cannot be read, as before");
    Ok(Notes(invalid.Log).Any(l => l.Contains("2 place(s)") && l.Contains("plain-text body") && l.Contains("not valid") && l.Contains("'utf-8'") && l.Contains("original email")),
       "and the log now notes it: how many places, in which body, in which character set, and that they are to be compared with the original");
    var otherSet = Raw(head + "\r\nContent-Type: text/html; charset=shift_jis\r\n\r\n<p>I agree ", new byte[] { 0x82 }, " to pay.</p>\r\n");
    var inSubject = Raw(string.Join("\r\n", from, to, "Subject: =?utf-8?Q?The_=FF_fence?=", date, "MIME-Version: 1.0") + "\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nI agree.\r\n");
    Ok(Notes(otherSet.Log).Any(l => l.Contains("place(s)") && l.Contains("HTML body") && l.Contains("'shift_jis'")) && Notes(inSubject.Log).Any(l => l.Contains("1 place(s)") && l.Contains("subject") && l.Contains("not valid")) && inSubject.Page.Contains("The \uFFFD fence"),
       "the same is noted for another character set, and for the subject and the addresses of an email");
    var genuine = Raw(head + "\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nThe letter showed a ", new byte[] { 0xEF, 0xBF, 0xBD }, " where the name should be.\r\n");
    var clean = Raw(head + "\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nCaf", new byte[] { 0xC3, 0xA9 }, " at noon.\r\n");
    Ok(!Notes(genuine.Log).Any(l => l.Contains("not valid")) && genuine.Page.Contains("showed a \uFFFD where") && !Notes(clean.Log).Any(l => l.Contains("not valid")) && clean.Page.Contains("Caf\u00E9 at noon."),
       "an email that itself holds that mark, properly written, raises no such note: nothing was replaced; nor does an email of valid letters");
    var inMessage = Outlook(Message().Text(0x0C1A, "Alex Sample").Number(0x3FDE, 65001).Bytes(0x1013, System.Text.Encoding.Latin1.GetBytes("<p>I agree to pay \u00FF5,000.</p>")));
    Ok(inMessage.Page.Contains("I agree to pay \uFFFD5,000.") && Notes(inMessage.Log).Any(l => l.Contains("1 place(s)") && l.Contains("HTML body") && l.Contains("not valid")), "and so is an Outlook message whose HTML holds such a byte");

    // ---- A mark that turns the order of the letters about. It was dropped, and nothing said so.
    var turned = ThirdWith("<p>Pay \u202E000,5$\u202C by Friday.</p>", none);
    Ok(turned.Page.Contains("Pay 000,5$ by Friday."), "a mark that makes a mail program show the letters after it from right to left is dropped, and the letters are written in the order the email stores them, as before");
    Ok(Notes(turned.Log).Any(l => l.Contains("1 place(s)") && l.Contains("in the body") && l.Contains("order") && l.Contains("'000,5$'") && l.Contains("original email")),
       "and the log now notes it: how many places, where, the letters that follow the first of them, and that a mail program shows them in another order");
    var turnedElsewhere = ThirdWith("<p>I agree.</p>", new[] { ("invoice\u202Efdp.exe", "", new byte[] { 1 }) }, headers: new[] { from, to, "Subject: The \u202Eecnef", date });
    Ok(Notes(turnedElsewhere.Log).Any(l => l.Contains("2 place(s)") && l.Contains("in the subject or the addresses: 1") && l.Contains("in the name of an attachment: 1")) && SavedWith(turnedElsewhere.Result).ContainsKey("invoicefdp.exe.attachment"),
       "one in the subject and one in the name of an attachment are counted and placed, and the attachment is saved under the name as its letters are stored");
    var asElement = ThirdWith("<p>Pay <bdo dir=\"rtl\">000,5$</bdo> by <span style=\"unicode-bidi: bidi-override; direction: rtl\">yadirF</span>.</p><p>&#x202E;won</p>", none);
    Ok(Notes(asElement.Log).Any(l => l.Contains("3 place(s)") && l.Contains("in the body")) && asElement.Page.Contains("Pay 000,5$ by yadirF."), "the same asked for by an element, by a style, or by the mark written as a number, is counted in the same way");
    var notOverrides = ThirdWith("<p>Left\u200E to\u200F right, <bdo dir=\"ltr\">as written</bdo>, <span dir=\"rtl\">and set to the right</span>.</p><div style=\"display:none\">\u202Eneddih</div>", none);
    Ok(!Notes(notOverrides.Log).Any(l => l.Contains("turns the order")) && !Notes(twice.Log).Any(l => l.Contains("turns the order")),
       "a mark that only says which way a word leans, an element that asks for left to right, a paragraph set to the right, and an override inside a hidden passage are none of them counted");
    var inPlain = Raw(head + "\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nPay ", System.Text.Encoding.UTF8.GetBytes("\u202E000,5$\u202C"), " by Friday.\r\n");
    Ok(inPlain.Page.Contains("Pay 000,5$ by Friday.") && Notes(inPlain.Log).Any(l => l.Contains("1 place(s)") && l.Contains("in the body")), "one in a plain-text body is counted too");
}

Console.WriteLine("--- the invented email that the 'sample' command and the self-test turn into a PDF ---");
{
    string dir = Path.Combine(root, "sample email");
    Directory.CreateDirectory(dir);
    // Here the attachment is any bytes: the tests have no PDF library. The Windows program attaches a real PDF of one page.
    byte[] receipt = System.Text.Encoding.ASCII.GetBytes("%PDF-1.4 an invented receipt, standing in for a PDF " + new string('x', 5000));
    string path = Path.Combine(dir, SampleEmail.FileName);
    SampleEmail.Write(path, receipt);
    var read = EmlReader.Read(path);
    Ok(read.Subject == SampleEmail.Subject && read.From == SampleEmail.From && read.To == SampleEmail.To && read.Sent == new DateTimeOffset(2026, 11, 2, 10, 5, 0, TimeSpan.FromHours(11)) && read.SentHasZone
       && read.HtmlBody.Contains("<table>") && read.TextBody.Contains("Thank you for the bond.") && read.Attachments.Count == 1 && read.Attachments[0].Name == SampleEmail.AttachmentName && read.Attachments[0].Data.SequenceEqual(receipt),
       "the invented email is read as it is meant: its subject, who it is from and to, its sent time with the zone it records, its body as plain text and as HTML, and its one attachment byte for byte");
    bool refused = false;
    try { SampleEmail.Write(path, receipt); } catch (IOException) { refused = true; }
    Ok(refused && File.ReadAllBytes(path).SequenceEqual(SampleEmail.Bytes(receipt)), "it is written as a new file only, and never takes the place of one already there");
    string all = System.Text.Encoding.UTF8.GetString(SampleEmail.Bytes(Array.Empty<byte>()));
    var domains = System.Text.RegularExpressions.Regex.Matches(all, @"@([A-Za-z0-9.\-]+)").Select(m => m.Groups[1].Value.TrimEnd('.')).Distinct().ToList();
    Ok(domains.Count > 0 && domains.All(d => d is "example.org" or "example.net"), "every address in it is at example.org or example.net, which belong to nobody - found: " + string.Join(", ", domains));

    var mail = new FakeMail();
    var run = Converter.Run(new[] { path }, new FakeEngine(), new ConvertOptions(TimeZone: "Australia/Sydney"), new DateTime(2026, 12, 15, 9, 0, 0), mail);
    string log = string.Join("\n", run.Log);
    string pdf = run.OutputFolder == null ? "" : Path.Combine(run.OutputFolder, SampleEmail.PdfName);
    string saved = run.OutputFolder == null ? "" : Path.Combine(run.OutputFolder, SampleEmail.AttachmentsFolder, SampleEmail.AttachmentName);
    string page = mail.Pages.Count == 0 ? "" : MailLayout.Text(mail.Pages[^1]);
    Ok(run.ExitCode == 0 && File.Exists(pdf) && File.Exists(saved) && File.ReadAllBytes(saved).SequenceEqual(receipt),
       "converted, it gives the PDF and the attachments folder under the names the sample and the self-test look for, and the attachment is saved byte for byte");
    Ok(page.Contains("Receipt for your bond") && page.Contains("From: " + SampleEmail.From) && page.Contains("To: " + SampleEmail.To) && page.Contains("Sent: 2 November 2026, 10:05 am (UTC+11:00)")
       && page.Contains("As recorded in the email: Mon, 2 Nov 2026 10:05:00 +1100") && page.Contains("Attachments (1):") && page.Contains($"1. {SampleEmail.AttachmentName}") && page.Contains("Thank you for the bond. The receipt is attached.")
       && mail.Pages.Count == 1 && mail.Pages[0].OfType<MailTable>().Count() == 1,
       "its page gives the subject, who it is from and to, the sent time in the zone chosen with the time as recorded beneath, the attachment by name, and the body with its table");
    Ok(log.Contains("The page was drawn from the email's HTML body.") && log.Contains("Text check: all") && !log.Contains("CHECK THIS FILE") && !log.Contains("not in the same order") && !log.Contains("NOT CONVERTED")
       && log.Contains("marked as having come from the internet"),
       "its log marks nothing for checking and notes no difference between the plain text and the HTML, which say the same; it says the page was drawn from the HTML, that the text check passed, and that the attachment was marked");
    Ok(Converter.MadeFrom(SampleEmail.PdfName) == "an email" && ListMaker.Describe(SampleEmail.PdfName) == "Email from the agent",
       "the PDF's name says it was converted from an email, so that a build log points it out; on a list it is described as 'Email from the agent'");
}
Console.WriteLine("--- what the program tells a person about emails: the 'How to use' sheet and the instructions ---");
{
    string dir = Path.Combine(root, "how to use");
    Directory.CreateDirectory(Path.Combine(dir, "inner"));
    File.WriteAllText(Path.Combine(dir, "a.pdf"), "1");
    string sheet = string.Join("\n", XlsxReader.Read(ListMaker.FromFolder(dir))["How to use"].Select(r => r.Count > 0 ? r[0]?.ToString() ?? "" : ""));
    Ok(sheet.Contains("Emails (.eml, .msg) have to be turned into PDFs first: drag them onto Annexsure.exe.") && sheet.Contains("'Converted to PDF' folder beside the emails")
       && sheet.Contains("The PDF is a reading copy: the email itself remains the record.") && sheet.Contains("Check each PDF against its email") && sheet.Contains("CHECK THIS FILE")
       && sheet.Contains("move the PDF into this folder and list it") && sheet.Contains("NOT CONVERTED") && sheet.Contains("print it to a PDF from there"),
       "the 'How to use' sheet of a new list says how an email becomes a PDF and where the PDF appears, that the PDF is a reading copy and the email remains the record, to check each against its email and to read "
       + "what the log marks, how the PDF gets onto the list, and what to do with an email that was not converted");
    Ok(sheet.Contains("Word documents have to be saved as PDFs by hand: open each in Word and save it as a PDF.") && sheet.Contains("Word fills in an automatic date with today's date")
       && sheet.Contains("check every date in the PDF against the original") && !sheet.Contains("must be converted to PDF first"),
       "it says that a Word document is saved as a PDF by hand in Word, and to check every date, since Word fills in an automatic date with today's; it no longer says only that emails must be converted first");
    // What the sheet says is what the program does: the folder's name, the two marks in the log, and the advice for an email that is not converted.
    string struckLog = Third("<p>I agree to pay <s>$500</s> $5,000.</p>").Log;
    string lostLog = ThirdWith("<p>Dear Sam, the fence is down.</p>", Array.Empty<(string Name, string Id, byte[] Data)>(), new FakeMail { Drop = "fence" }).Log;
    Ok(Converter.FolderPrefix == "Converted to PDF" && struckLog.Contains("  note: CHECK THIS FILE: ") && lostLog.Contains("  NOT CONVERTED: the text check failed") && lostLog.Contains("print it to a PDF from there")
       && Converter.WordAdvice.Contains("Word fills in an automatic date with today's date"),
       "the words the sheet uses are the program's own: the name of the folder, the two marks as a log writes them, the advice a log gives for an email that is not converted, and the caution about Word's dates");

    // The instructions name every option 'convert' takes, and the option for the folders inside a folder does what they say.
    Ok(Cli.Usage.Contains("--recursive") && Cli.Usage.Contains("--timezone") && Cli.Usage.Contains("in a new folder beside them") && Cli.Usage.Contains("turn an invented email into a PDF and build a sample bundle"),
       "the instructions name both options of 'convert' (the folders inside a folder, and the time zone), say that the PDFs go in a new folder beside the emails, and say that the sample converts an invented email");
    string[] email = { "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: The fence", "Date: Fri, 4 Dec 2026 09:15:00 +1100", "", "The fence is down.", "" };
    File.WriteAllText(Path.Combine(dir, "Outer.eml"), string.Join("\r\n", email));
    File.WriteAllText(Path.Combine(dir, "inner", "Inner.eml"), string.Join("\r\n", email));
    var said = new StringWriter();
    int without = Cli.Run(new[] { "convert", dir, "--timezone", "UTC" }, new FakeEngine(), said, null, null, new FakeMail());
    var first = Directory.GetDirectories(dir, Converter.FolderPrefix + "*").Single();
    bool outerOnly = File.Exists(Path.Combine(first, "Outer (from eml).pdf")) && !File.Exists(Path.Combine(first, "Inner (from eml).pdf"));
    Directory.Delete(first, true);
    said = new StringWriter();
    int with = Cli.Run(new[] { "convert", dir, "--recursive", "--timezone", "UTC" }, new FakeEngine(), said, null, null, new FakeMail());
    var second = Directory.GetDirectories(dir, Converter.FolderPrefix + "*").Single();
    Ok(without == 0 && outerOnly && with == 0 && File.Exists(Path.Combine(second, "Outer (from eml).pdf")) && File.Exists(Path.Combine(second, "Inner (from eml).pdf"))
       && said.ToString().Contains("To use a PDF in a bundle, move it into the folder with the bundle's other documents."),
       "'convert' given a folder converts the emails in it and leaves those in the folders inside it alone; given '--recursive' it converts those too, into the one new folder; and it ends by saying how a PDF is used in a bundle");
}
Console.WriteLine("--- the program file is held against the notices: every package in it, at the version the notices name ---");
{
    // An invented program file, packed the way .NET packs one: the part that starts the program, then the files, then the list of them. The libraries in it are
    // this project's own, from beside these tests, under invented names: each has a file version written into it (1.0.0.0) that can be read back.
    byte[] library = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "AnnexureTools.Core.dll"));
    byte[] Pack(string? hostVersion, bool squeeze, IEnumerable<(string Name, byte[] Bytes)> files)
    {
        using var all = new MemoryStream();
        using var w = new BinaryWriter(all, System.Text.Encoding.UTF8);
        w.Write(new byte[64]);
        long placeAt = all.Position;
        w.Write(0L);
        w.Write(ProgramFile.Mark);
        w.Write(System.Text.Encoding.Unicode.GetBytes("Host:\0  Version: \0" + (hostVersion == null ? "not given here" : $"{hostVersion} @Commit: {new string('a', 40)}") + "\0"));
        w.Write(new byte[33]);
        var placed = new List<(string Name, long At, long Size, long Squeezed)>();
        foreach (var (name, bytes) in files)
        {
            byte[] held = bytes;
            if (squeeze)
            {
                using var small = new MemoryStream();
                using (var deflate = new System.IO.Compression.DeflateStream(small, System.IO.Compression.CompressionLevel.Optimal)) deflate.Write(bytes);
                held = small.ToArray();
            }
            placed.Add((name, all.Position, bytes.Length, squeeze ? held.Length : 0));
            w.Write(held);
        }
        long listAt = all.Position;
        w.Write(6u); w.Write(0u); w.Write(placed.Count); w.Write("invented");
        w.Write(new byte[40]);
        foreach (var p in placed) { w.Write(p.At); w.Write(p.Size); w.Write(p.Squeezed); w.Write((byte)1); w.Write(p.Name); }
        w.Flush();
        byte[] data = all.ToArray();
        BitConverter.TryWriteBytes(data.AsSpan((int)placeAt, 8), listAt);
        return data;
    }
    // The build's own record of what it packed: each package with its version, and the libraries that came from each.
    byte[] Record(IEnumerable<(string From, string Kind, string File, string? FileVersion)> entries) => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
    {
        ["targets"] = new Dictionary<string, object>
        {
            [".NETCoreApp,Version=v10.0/win-x64"] = entries.ToDictionary(e => e.From, e => new Dictionary<string, object>
            {
                ["runtime"] = new Dictionary<string, object> { [e.File] = e.FileVersion == null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["fileVersion"] = e.FileVersion } },
            }),
        },
        ["libraries"] = entries.ToDictionary(e => e.From, e => new Dictionary<string, string> { ["type"] = e.Kind }),
    });
    List<(string From, string Kind, string File, string? FileVersion)> Usual(string dotnet = "10.0.16", string pdf = "6.2.4", string pdfFileVersion = "1.0.0.0") => new()
    {
        ("Invented/2.3.0", "project", "Invented.dll", null),
        ($"runtimepack.Microsoft.NETCore.App.Runtime.win-x64/{dotnet}", "runtimepack", "System.Invented.dll", "1.0.0.0"),
        ($"Invented.Pdf/{pdf}", "package", "lib/net10.0/Invented.Pdf.dll", pdfFileVersion),
    };
    byte[] Built(string? host, List<(string From, string Kind, string File, string? FileVersion)> entries, bool squeeze = false, string? alsoPacked = null, string? notPacked = null) => Pack(host, squeeze,
        entries.Select(e => e.File[(e.File.LastIndexOf('/') + 1)..]).Where(f => f != notPacked).Concat(alsoPacked == null ? Array.Empty<string>() : new[] { alsoPacked }).Select(f => (f, library))
            .Append(("Invented.deps.json", Record(entries))).Append(("Invented.runtimeconfig.json", System.Text.Encoding.UTF8.GetBytes("{}"))));
    string Notices(params (string Package, string Version)[] rows) => "# Third-party notices\n\nWords.\n\n" + ProgramFile.Heading + "\n\nWords before the table.\n\n| Package | Version | What it is |\n|---|---|---|\n"
        + string.Concat(rows.Select(r => $"| `{r.Package}` | {r.Version} | invented |\n")) + "\nWords after the table.\n\n## Another heading\n\n| `Under.Another.Heading` | 9.9.9 | not in the table |\n";
    // The notices name .NET itself without a patch number, as the real ones do: each build takes in the fixes to .NET 10 that are current when it is made.
    string usualNotices = Notices(("Invented.Pdf", "6.2.4"), ("Microsoft.NETCore.App.Runtime.win-x64", "10.0"), (ProgramFile.HostPackage, "10.0"));
    string exactNotices = Notices(("Invented.Pdf", "6.2.4"), ("Microsoft.NETCore.App.Runtime.win-x64", "10.0.16"), (ProgramFile.HostPackage, "10.0.16"));
    IReadOnlyList<string> Held(byte[] program, string notices) => ProgramFile.NotAsNoticed(ProgramFile.Read(program), notices);

    var sound = ProgramFile.Read(Built("10.0.16", Usual()));
    Ok(sound.Files.Count == 5 && sound.Files.Where(f => f.Name.EndsWith(".dll")).All(f => f.Bytes.AsSpan().SequenceEqual(library)) && sound.Files.Count(f => f.Name.EndsWith(".dll")) == 3
       && ProgramFile.HostVersions(sound.Host).SequenceEqual(new[] { "10.0.16" }),
       "an invented program file, packed as .NET packs one, is taken apart again: each packed file byte for byte, and the version that the part which starts it gives of itself");
    var squeezed = ProgramFile.Read(Built("10.0.16", Usual(), squeeze: true));
    Ok(squeezed.Files.Count == 5 && squeezed.Files.Where(f => f.Name.EndsWith(".dll")).All(f => f.Bytes.AsSpan().SequenceEqual(library)) && ProgramFile.NotAsNoticed(squeezed, usualNotices).Count == 0,
       "one whose files were squeezed as they were packed is taken apart the same");
    Ok(ProgramFile.Says(library) == (true, "1.0.0.0") && ProgramFile.Says(System.Text.Encoding.ASCII.GetBytes("not a library at all")) == (false, null),
       "the file version written into a library is read from the library itself, and a file that is not .NET code is told apart");
    var rows = ProgramFile.Named(usualNotices);
    Ok(rows.Count == 3 && rows[0] == ("Invented.Pdf", "6.2.4") && rows[2] == (ProgramFile.HostPackage, "10.0") && ProgramFile.Named("# Notices\n\n| `A` | 1.0 |\n").Count == 0,
       "the packages the notices name are the rows of the one table under its heading: not its headings, its ruled line, or a table under another heading");
    Ok(ProgramFile.NotAsNoticed(sound, usualNotices).Count == 0, "a program file that holds what the notices name, each at the version they name, passes");

    // .NET itself: the notices give no patch number for it, so a build that takes in later fixes to .NET 10 passes. Another .NET than 10.0 does not.
    Ok(Held(Built("10.0.17", Usual(dotnet: "10.0.17")), usualNotices).Count == 0 && Held(Built("10.0.0", Usual(dotnet: "10.0.0")), usualNotices).Count == 0,
       "a program file built with later fixes to .NET 10 than the last passes: the notices name .NET 10.0 without a patch number");
    var other = Held(Built("10.1.0", Usual(dotnet: "10.1.0")), usualNotices);
    var next = Held(Built("11.0.2", Usual(dotnet: "11.0.2")), usualNotices);
    var early = Held(Built("10.0.17", Usual(dotnet: "10.0.17-preview.1")), usualNotices);
    Ok(other.Count == 2 && other.Contains("The program file holds Microsoft.NETCore.App.Runtime.win-x64 10.1.0, and the notices name Microsoft.NETCore.App.Runtime.win-x64 10.0.")
       && other.Contains("The part of .NET that starts the program is 10.1.0, and the notices name Microsoft.NETCore.App.Host.win-x64 10.0.")
       && next.Count == 2 && next.Any(l => l.Contains("win-x64 11.0.2, and the notices name")) && early.Any(l => l.Contains("10.0.17-preview.1, and the notices name")),
       "one built with another .NET than 10.0, or with a .NET 10 that is not a finished release, fails: for .NET's libraries, and for the part of .NET that starts the program");
    var later = Held(Built("10.0.17", Usual(dotnet: "10.0.17")), exactNotices);
    Ok(later.Count == 2 && later.Contains("The program file holds Microsoft.NETCore.App.Runtime.win-x64 10.0.17, and the notices name Microsoft.NETCore.App.Runtime.win-x64 10.0.16.")
       && later.Contains("The part of .NET that starts the program is 10.0.17, and the notices name Microsoft.NETCore.App.Host.win-x64 10.0.16.") && Held(Built("10.0.16", Usual()), exactNotices).Count == 0,
       "were the notices to give a patch number for .NET, the program file would be held to it");
    var loose = Held(Built("10.0.16", Usual()), Notices(("Invented.Pdf", "6.2"), ("Microsoft.NETCore.App.Runtime.win-x64", "10.0"), (ProgramFile.HostPackage, "10.0")));
    Ok(loose.Count == 1 && loose[0] == "The program file holds Invented.Pdf 6.2.4, and the notices name Invented.Pdf 6.2.",
       "only .NET itself may be named without a patch number: any other package must be named at its whole version");
    var moved = Held(Built("10.0.16", Usual(pdf: "6.5.0")), usualNotices);
    Ok(moved.Count == 1 && moved[0] == "The program file holds Invented.Pdf 6.5.0, and the notices name Invented.Pdf 6.2.4.", "a package at another version than the notices name fails, and the line gives both versions");
    var unnamed = Usual();
    unnamed.Add(("Invented.Other/8.0.3", "package", "lib/net8.0/Invented.Other.dll", "1.0.0.0"));
    var notNamed = Held(Built("10.0.16", unnamed), usualNotices);
    Ok(notNamed.Count == 1 && notNamed[0] == "The program file holds Invented.Other 8.0.3, and the notices do not name Invented.Other.", "a package the notices do not name at all fails");
    var gone = Held(Built("10.0.16", Usual()), Notices(("Invented.Pdf", "6.2.4"), ("Microsoft.NETCore.App.Runtime.win-x64", "10.0"), (ProgramFile.HostPackage, "10.0"), ("Gone.Away", "1.2.3")));
    Ok(gone.Count == 1 && gone[0] == "The notices name Gone.Away 1.2.3, and the program file does not hold Gone.Away.", "a package the notices name that is not in the program file fails: the notices may not say more than is there");

    // The record inside the program file is not simply believed: the libraries themselves are counted and read.
    var slipped = Held(Built("10.0.16", Usual(), alsoPacked: "Slipped.In.dll"), usualNotices);
    Ok(slipped.Count == 1 && slipped[0] == "The program file holds Slipped.In.dll, and its record of what was built into it does not list that file.", "a library in the program file that its record does not list fails");
    var swapped = Held(Built("10.0.16", Usual(pdfFileVersion: "6.2.4.7675")), usualNotices);
    Ok(swapped.Count == 1 && swapped[0].StartsWith("The program file holds Invented.Pdf.dll with the file version 1.0.0.0 written into it, and its record (from Invented.Pdf/6.2.4) gives 6.2.4.7675."),
       "a library that gives another file version of itself than the record gives for it fails");
    var missing = Held(Built("10.0.16", Usual(), notPacked: "Invented.Pdf.dll"), usualNotices);
    Ok(missing.Count == 1 && missing[0] == "The program file's record lists Invented.Pdf.dll (from Invented.Pdf/6.2.4), and the file is not in the program file.", "a library the record lists that is not in the program file fails");

    // The part of .NET that starts the program is in no record, so it is read for itself.
    var apart = Held(Built("10.0.17", Usual()), usualNotices);
    Ok(apart.Count == 1 && apart[0] == "The part of .NET that starts the program is 10.0.17, and .NET's libraries in the program file are 10.0.16.",
       "the part of .NET that starts the program, with other fixes than .NET's libraries beside it, fails: the two must be of one version, whichever it is");
    var silent = Held(Built(null, Usual()), usualNotices);
    Ok(silent.Count == 1 && silent[0] == "The part of .NET that starts the program does not give its version where this check looks for it.", "a part that starts the program and gives no version fails: what cannot be read is not passed");
    var noHostRow = Held(Built("10.0.16", Usual()), Notices(("Invented.Pdf", "6.2.4"), ("Microsoft.NETCore.App.Runtime.win-x64", "10.0")));
    Ok(noHostRow.Count == 1 && noHostRow[0] == "The part of .NET that starts the program is 10.0.16, and the notices do not name Microsoft.NETCore.App.Host.win-x64.", "notices that leave out the package it comes from fail");

    // Files that are not what the check expects.
    Ok(Held(Built("10.0.16", Usual()), "# Third-party notices\n\nNo table here.\n").Single() == $"The notices have no table of packages under the heading '{ProgramFile.Heading}'.", "notices with no table of packages fail");
    string? refusal = null;
    try { ProgramFile.Read(System.Text.Encoding.ASCII.GetBytes("MZ: a program, but nothing is packed into it")); } catch (ToolException e) { refusal = e.Message; }
    byte[] cut = Built("10.0.16", Usual());
    string? cutRefusal = null;
    try { ProgramFile.Read(cut.AsSpan(0, cut.Length - 60).ToArray()); } catch (ToolException e) { cutRefusal = e.Message; }
    Ok(refusal != null && refusal.StartsWith("This is not a .NET program with its files packed into it") && cutRefusal != null,
       "a file that is not a packed .NET program, and one cut short, are refused in plain words and not half-read");

    // The real notices and the real project file. Before the program is built there is no program file to read, so this holds the two files against each other:
    // the table names each package the project file asks for, and the Windows package, each at the version the project file holds it at, and .NET itself by the
    // .NET the project is written for, without a patch number.
    string? top = AppContext.BaseDirectory;
    while (top != null && !File.Exists(Path.Combine(top, "THIRD-PARTY-NOTICES.md"))) top = Path.GetDirectoryName(top.TrimEnd('\\', '/'));
    string realNotices = top == null ? "" : File.ReadAllText(Path.Combine(top, "THIRD-PARTY-NOTICES.md"));
    string project = top == null ? "" : File.ReadAllText(Path.Combine(top, "src", "App", "App.csproj"));
    var named = ProgramFile.Named(realNotices).ToDictionary(r => r.Package, r => r.Version);
    var asked = System.Text.RegularExpressions.Regex.Matches(project, "<PackageReference Include=\"([^\"]+)\" Version=\"([^\"]+)\"").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
    string forDotNet = System.Text.RegularExpressions.Regex.Match(project, "<TargetFramework>net([0-9]+\\.[0-9]+)-windows").Groups[1].Value;
    string heldWindows = System.Text.RegularExpressions.Regex.Match(project, "<WindowsSdkPackageVersion>([0-9.]+)</WindowsSdkPackageVersion>").Groups[1].Value;
    Ok(asked.Count == 3 && asked.All(p => named.GetValueOrDefault(p.Key) == p.Value),
       $"THIRD-PARTY-NOTICES.md names each package the project file asks for, at the version it asks for: {string.Join(", ", asked.Select(p => p.Key + " " + p.Value))}");
    Ok(forDotNet == "10.0" && named.GetValueOrDefault("Microsoft.NETCore.App.Runtime.win-x64") == forDotNet && named.GetValueOrDefault(ProgramFile.HostPackage) == forDotNet,
       $"it names .NET itself (its libraries, and the part that starts the program) as the .NET the project is written for ({forDotNet}), without a patch number");
    Ok(heldWindows != "" && named.GetValueOrDefault("Microsoft.Windows.SDK.NET.Ref") == heldWindows, $"it names the Windows package at the version the project file holds it at ({heldWindows})");
    Ok(!new[] { "KnownFrameworkReference", "KnownRuntimePack", "KnownAppHostPack", "RuntimeFrameworkVersion", "HeldDotNetVersion" }.Any(project.Contains),
       "the project file does not hold .NET itself at a version, so that each build takes in the fixes to .NET 10 that are current when it is made");
}

Console.WriteLine("--- an email that is encrypted, and one that carries a digital signature ---");
{
    string securedDir = Path.Combine(root, "encrypted and signed");
    Directory.CreateDirectory(securedDir);
    int securedRun = 0;
    // Invented bytes that begin as an encrypted part and as a signed one begin (each says which it is in its first few bytes), and carry on as nothing at all.
    byte[] Wrapper(byte kind) => new byte[] { 0x30, 0x80, 0x06, 0x09, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x07, kind, 0xA0, 0x80, 0x30, 0x80, 0x02, 0x01, 0x00 }
        .Concat(Enumerable.Range(0, 60).Select(i => (byte)(i * 7 + 3))).ToArray();
    byte[] encryptedBytes = Wrapper(0x03), signedBytes = Wrapper(0x02);
    string[] top = { "From: Alex Sample <alex.sample@example.org>", "To: Example Property Agents <office@example.net>", "Subject: The bond", "Date: Fri, 4 Dec 2026 09:15:00 +1100", "MIME-Version: 1.0" };
    (string Page, string Log, string Folder) Run(string path)
    {
        var mail = new FakeMail();
        var res = Converter.Run(new[] { path }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 6, 9, 0, 0).AddMinutes(securedRun), mail);
        string folder = Directory.GetDirectories(res.OutputFolder ?? securedDir, "* - attachments").FirstOrDefault() ?? "";
        return (mail.Pages.Count == 0 ? "" : MailLayout.Text(mail.Pages[^1]), string.Join("\n", res.Log), folder);
    }
    (string Page, string Log, string Folder) Eml(params string[] lines)
    {
        string path = Path.Combine(securedDir, $"Email {++securedRun}.eml");
        File.WriteAllText(path, string.Join("\r\n", top.Concat(lines)) + "\r\n");
        return Run(path);
    }
    (string Page, string Log, string Folder) Msg(MsgMaker maker)
    {
        string path = Path.Combine(securedDir, $"Message {++securedRun}.msg");
        File.WriteAllBytes(path, maker.Text(0x0037, "The bond").Text(0x0C1A, "Alex Sample").Text(0x5D01, "alex.sample@example.org").Recipient(1, "Example Property Agents", "office@example.net")
            .Time(0x0039, new DateTimeOffset(2026, 12, 3, 22, 15, 0, TimeSpan.Zero)).Build());
        return Run(path);
    }
    List<string> Notes(string log) => log.Split('\n').Where(l => l.StartsWith("  note: ")).ToList();
    bool Saved(string folder, string name, byte[] bytes) => folder.Length > 0 && File.Exists(Path.Combine(folder, name)) && File.ReadAllBytes(Path.Combine(folder, name)).SequenceEqual(bytes);
    const string encryptedOnPage = "[This email is encrypted. Its contents could not be read, and are not on this page.]";
    const string insideSignatureOnPage = "[This email's contents are held inside its digital signature, in a form this program does not read. They are not on this page.]";
    const string noBody = "[The email has no body.]";

    // An encrypted email, as a mail program sends one: the whole of its contents is one encrypted part.
    var encrypted = Eml("Content-Type: application/pkcs7-mime; smime-type=enveloped-data; name=\"smime.p7m\"", "Content-Disposition: attachment; filename=\"smime.p7m\"", "Content-Transfer-Encoding: base64", "",
        Convert.ToBase64String(encryptedBytes));
    Ok(encrypted.Page.Contains(encryptedOnPage) && !encrypted.Page.Contains(noBody),
       "the page of an encrypted email says plainly that the email is encrypted and that its contents could not be read; it does not say that the email has no body");
    Ok(Marks(encrypted.Log).Count(l => l.Contains("the email is encrypted (S/MIME), and its contents could not be read")) == 1 && Marks(encrypted.Log).Single(l => l.Contains("is encrypted")).Contains("saved with the attachments, still encrypted"),
       "the log marks the file, once, and says that what is encrypted is saved with the attachments, still encrypted");
    Ok(Saved(encrypted.Folder, "smime.p7m", encryptedBytes) && encrypted.Page.Contains("From: Alex Sample <alex.sample@example.org>") && encrypted.Page.Contains("Subject: The bond") && encrypted.Page.Contains("1. smime.p7m"),
       "the encrypted part is saved byte for byte and listed on the page, and what is outside the encryption (who, when, the subject) is shown as before");
    Ok(!encrypted.Log.Contains("was drawn from the email's") && Notes(encrypted.Log).Count(l => l.Contains("No body could be read, so the page was drawn without one.")) == 1,
       "the log of an encrypted email does not say that the page was drawn from a body: it says that no body could be read");

    // Told by how the part begins, where the email does not say which kind it is; and under the older name for the kind of part, with no file name.
    var unsaid = Eml("Content-Type: application/pkcs7-mime; name=\"smime.p7m\"", "Content-Transfer-Encoding: base64", "", Convert.ToBase64String(encryptedBytes));
    var older = Eml("Content-Type: application/x-pkcs7-mime", "Content-Transfer-Encoding: base64", "", Convert.ToBase64String(encryptedBytes));
    Ok(unsaid.Page.Contains(encryptedOnPage) && Marks(unsaid.Log).Any(l => l.Contains("is encrypted (S/MIME)")) && older.Page.Contains(encryptedOnPage) && Marks(older.Log).Any(l => l.Contains("is encrypted (S/MIME)")) && !older.Page.Contains(noBody),
       "an encrypted part is known by how it begins where the email does not say which kind it is, and under the older name for such a part with no file name");

    // The other way of encrypting an email (OpenPGP): two parts, the first saying only which way it is, the second holding everything.
    var pgp = Eml("Content-Type: multipart/encrypted; protocol=\"application/pgp-encrypted\"; boundary=\"enc\"", "", "--enc", "Content-Type: application/pgp-encrypted", "", "Version: 1", "",
        "--enc", "Content-Type: application/octet-stream; name=\"encrypted.asc\"", "", "-----BEGIN PGP MESSAGE-----", "", "aW52ZW50ZWQ=", "-----END PGP MESSAGE-----", "--enc--");
    Ok(pgp.Page.Contains(encryptedOnPage) && !pgp.Page.Contains(noBody) && Marks(pgp.Log).Count(l => l.Contains("the email is encrypted (OpenPGP), and its contents could not be read")) == 1 && File.Exists(Path.Combine(pgp.Folder, "encrypted.asc")),
       "an email encrypted the other way (OpenPGP) is said to be encrypted on its page and marked in the log, and its encrypted part is saved");

    // An Outlook message that Outlook marks as encrypted: no body of its own, and the encrypted part kept as an attachment.
    var outlook = Msg(new MsgMaker().Text(0x001A, "IPM.Note.SMIME").Attachment("smime.p7m", encryptedBytes, "application/pkcs7-mime"));
    Ok(outlook.Page.Contains(encryptedOnPage) && !outlook.Page.Contains(noBody) && Marks(outlook.Log).Count(l => l.Contains("the email is encrypted (S/MIME), and its contents could not be read")) == 1 && Saved(outlook.Folder, "smime.p7m", encryptedBytes),
       "an Outlook message marked as encrypted, holding no body of its own, is said to be encrypted on its page and marked in the log");

    // An encrypted part with something readable beside it (a line a mailing list added, say): the page says that part of the email is encrypted, and shows the rest.
    var partly = Eml("Content-Type: multipart/mixed; boundary=\"mix\"", "", "--mix", "Content-Type: application/pkcs7-mime; smime-type=enveloped-data; name=\"smime.p7m\"", "Content-Transfer-Encoding: base64", "",
        Convert.ToBase64String(encryptedBytes), "--mix", "Content-Type: text/plain; charset=utf-8", "", "Sent through the invented tenants' list.", "--mix--");
    Ok(partly.Page.Contains("[Part of this email is encrypted. That part could not be read, and is not on this page.]") && partly.Page.Contains("Sent through the invented tenants' list.") && !partly.Page.Contains(encryptedOnPage)
       && Marks(partly.Log).Count(l => l.Contains("part of the email is encrypted (S/MIME), and that part could not be read")) == 1,
       "where an encrypted part has readable words beside it, the page says that part of the email is encrypted and shows the words, and the log marks the file");

    // A signed email, as most are sent: the contents in the clear, and the signature as a part of its own.
    var signed = Eml("Content-Type: multipart/signed; protocol=\"application/pkcs7-signature\"; micalg=sha-256; boundary=\"sig\"", "", "--sig", "Content-Type: text/plain; charset=utf-8", "", "The bond was lodged on Tuesday.", "",
        "--sig", "Content-Type: application/pkcs7-signature; name=\"smime.p7s\"", "Content-Disposition: attachment; filename=\"smime.p7s\"", "Content-Transfer-Encoding: base64", "", Convert.ToBase64String(signedBytes), "--sig--");
    var signedNote = Notes(signed.Log).Where(l => l.Contains("digital signature")).ToList();
    Ok(signedNote.Count == 1 && signedNote[0].Contains("The email carries a digital signature (S/MIME), which was not checked.") && !signedNote[0].Contains("CHECK THIS FILE") && Marks(signed.Log).Count == 0,
       "the log of a signed email says, in a plain note, that the email carries a digital signature and that it was not checked; the file is not marked");
    Ok(signed.Page.Contains("The bond was lodged on Tuesday.") && !signed.Page.Contains("encrypted") && !signed.Page.Contains("not on this page") && Saved(signed.Folder, "smime.p7s", signedBytes),
       "its words are on the page as any email's are, and the signature is saved with the attachments");
    Ok(signed.Log.Contains("The page was drawn from the email's plain-text body.") && !signed.Log.Contains("No body could be read"),
       "and its log says which body the page was drawn from, as any email's does");
    var pgpSigned = Eml("Content-Type: multipart/signed; protocol=\"application/pgp-signature\"; micalg=pgp-sha256; boundary=\"sig\"", "", "--sig", "Content-Type: text/plain; charset=utf-8", "", "The bond was lodged on Tuesday.", "",
        "--sig", "Content-Type: application/pgp-signature; name=\"signature.asc\"", "", "-----BEGIN PGP SIGNATURE-----", "", "aW52ZW50ZWQ=", "-----END PGP SIGNATURE-----", "--sig--");
    Ok(Notes(pgpSigned.Log).Count(l => l.Contains("The email carries a digital signature (OpenPGP), which was not checked.")) == 1 && Marks(pgpSigned.Log).Count == 0 && pgpSigned.Page.Contains("The bond was lodged on Tuesday."),
       "a signature of the other kind (OpenPGP) is noted in the same way");

    // Signed the other way: the contents are inside the signature, which this program does not open. That is not 'encrypted', and the page does not say so.
    var inside = Eml("Content-Type: application/pkcs7-mime; smime-type=signed-data; name=\"smime.p7m\"", "Content-Disposition: attachment; filename=\"smime.p7m\"", "Content-Transfer-Encoding: base64", "", Convert.ToBase64String(signedBytes));
    Ok(inside.Page.Contains(insideSignatureOnPage) && !inside.Page.Contains("encrypted") && !inside.Page.Contains(noBody)
       && Marks(inside.Log).Count(l => l.Contains("the email's contents are held inside its digital signature (S/MIME), in a form this program does not read")) == 1 && Saved(inside.Folder, "smime.p7m", signedBytes),
       "an email whose contents are held inside its signature is not called encrypted: the page says that its contents are inside the signature and not on the page, and the log marks the file");

    // Outlook's own way with a signed message: marked as signed, with the whole of it kept as one attachment and no body beside it. And one that does hold a body.
    byte[] kept = System.Text.Encoding.ASCII.GetBytes("Content-Type: multipart/signed; protocol=\"application/pkcs7-signature\"; boundary=\"sig\"\r\n\r\n--sig\r\nContent-Type: text/plain\r\n\r\nThe bond was lodged on Tuesday.\r\n--sig--\r\n");
    var outlookSigned = Msg(new MsgMaker().Text(0x001A, "IPM.Note.SMIME.MultipartSigned").Attachment("smime.p7m", kept, "multipart/signed"));
    Ok(outlookSigned.Page.Contains(insideSignatureOnPage) && !outlookSigned.Page.Contains("encrypted") && !outlookSigned.Page.Contains(noBody) && Marks(outlookSigned.Log).Count(l => l.Contains("held inside its digital signature")) == 1
       && Saved(outlookSigned.Folder, "smime.p7m", kept),
       "an Outlook message marked as signed that holds no body of its own says on its page that its contents are inside the signature and not on the page, and the log marks the file");
    var outlookWithBody = Msg(new MsgMaker().Text(0x001A, "IPM.Note.SMIME.MultipartSigned").Text(0x1000, "The bond was lodged on Tuesday.").Attachment("smime.p7m", kept, "multipart/signed"));
    Ok(outlookWithBody.Page.Contains("The bond was lodged on Tuesday.") && !outlookWithBody.Page.Contains("not on this page") && Marks(outlookWithBody.Log).Count == 0
       && Notes(outlookWithBody.Log).Count(l => l.Contains("The email carries a digital signature (S/MIME), which was not checked.")) == 1,
       "one that does hold a body is drawn from it, with the plain note that it carries a signature which was not checked");
    var outlookMarkedWithBody = Msg(new MsgMaker().Text(0x001A, "IPM.Note.SMIME").Text(0x1000, "The bond was lodged on Tuesday.").Attachment("smime.p7m", signedBytes, "application/pkcs7-mime"));
    Ok(outlookMarkedWithBody.Page.Contains("The bond was lodged on Tuesday.") && !outlookMarkedWithBody.Page.Contains("not on this page") && !outlookMarkedWithBody.Page.Contains("encrypted") && Marks(outlookMarkedWithBody.Log).Count == 0
       && Notes(outlookMarkedWithBody.Log).Count(l => l.Contains("Outlook marks this message as one that is signed or encrypted. The file holds a body, and the page was drawn from it. No signature was checked.")) == 1,
       "an Outlook message with the other such mark that holds a body is drawn from it, and is not called encrypted: a plain note says how Outlook marks it, and that no signature was checked");

    // What must not be taken for either: a signed document that someone attached to an ordinary email, and an ordinary email.
    var attached = Eml("Content-Type: multipart/mixed; boundary=\"mix\"", "", "--mix", "Content-Type: text/plain; charset=utf-8", "", "The signed lease is attached.", "--mix",
        "Content-Type: application/pkcs7-mime; name=\"Lease.pdf.p7m\"", "Content-Disposition: attachment; filename=\"Lease.pdf.p7m\"", "Content-Transfer-Encoding: base64", "", Convert.ToBase64String(signedBytes), "--mix--");
    var ordinary = Eml("Content-Type: text/plain; charset=utf-8", "", "The bond was lodged on Tuesday.");
    Ok(attached.Page.Contains("The signed lease is attached.") && !attached.Page.Contains("not on this page") && Marks(attached.Log).Count == 0 && !Notes(attached.Log).Any(l => l.Contains("digital signature") || l.Contains("encrypted"))
       && Saved(attached.Folder, "Lease.pdf.p7m", signedBytes) && !Notes(ordinary.Log).Any(l => l.Contains("digital signature") || l.Contains("encrypted")) && !ordinary.Page.Contains("not on this page"),
       "a signed document attached to an ordinary email is an attachment like any other, and neither it nor an ordinary email is said to be encrypted or signed");

    // A stated limit: OpenPGP's own text written into the body, not sent as a part of its own. It is shown as it is written, and nothing is said of it.
    var written = Eml("Content-Type: text/plain; charset=utf-8", "", "-----BEGIN PGP MESSAGE-----", "", "aW52ZW50ZWQgd29yZHM=", "=AbCd", "-----END PGP MESSAGE-----");
    var writtenSigned = Eml("Content-Type: text/plain; charset=utf-8", "", "-----BEGIN PGP SIGNED MESSAGE-----", "Hash: SHA256", "", "The bond was lodged on Tuesday.", "-----BEGIN PGP SIGNATURE-----", "", "aW52ZW50ZWQ=", "-----END PGP SIGNATURE-----");
    Ok(written.Page.Contains("-----BEGIN PGP MESSAGE-----") && written.Page.Contains("aW52ZW50ZWQgd29yZHM=") && !written.Page.Contains("not on this page") && Marks(written.Log).Count == 0 && !Notes(written.Log).Any(l => l.Contains("encrypted"))
       && writtenSigned.Page.Contains("-----BEGIN PGP SIGNED MESSAGE-----") && writtenSigned.Page.Contains("The bond was lodged on Tuesday.") && !Notes(writtenSigned.Log).Any(l => l.Contains("digital signature")),
       "a stated limit: encrypted or signed text written into the body itself (OpenPGP's lines of letters) is shown on the page as it is written, and the log says nothing of it");
}

Console.WriteLine("--- an email that names no character set and is not UTF-8: the log says which set was assumed, and counts the bytes dropped ---");
{
    string assumedDir = Path.Combine(root, "assumed character set");
    Directory.CreateDirectory(assumedDir);
    int assumedRun = 0;
    (string Page, string Log, string Folder) Run(string path)
    {
        var mail = new FakeMail();
        var res = Converter.Run(new[] { path }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 7, 9, 0, 0).AddMinutes(assumedRun), mail);
        string folder = Directory.GetDirectories(res.OutputFolder ?? assumedDir, "* - attachments").FirstOrDefault() ?? "";
        return (mail.Pages.Count == 0 ? "" : MailLayout.Text(mail.Pages[^1]), string.Join("\n", res.Log), folder);
    }
    // An email given byte for byte: each letter of the text below is written as the one byte of the same number.
    (string Page, string Log, string Folder) Raw(params string[] pieces)
    {
        string path = Path.Combine(assumedDir, $"Email {++assumedRun}.eml");
        File.WriteAllBytes(path, System.Text.Encoding.Latin1.GetBytes(string.Concat(pieces)));
        return Run(path);
    }
    (string Page, string Log, string Folder) Msg(MsgMaker maker)
    {
        string path = Path.Combine(assumedDir, $"Message {++assumedRun}.msg");
        File.WriteAllBytes(path, maker.Text(0x0C1A, "Alex Sample").Text(0x5D01, "alex.sample@example.org").Recipient(1, "Example Property Agents", "office@example.net")
            .Time(0x0039, new DateTimeOffset(2026, 12, 3, 22, 15, 0, TimeSpan.Zero)).Build());
        return Run(path);
    }
    List<string> Notes(string log) => log.Split('\n').Where(l => l.StartsWith("  note: ")).ToList();
    List<string> Assumed(string log) => Notes(log).Where(l => l.Contains("read as Western European")).ToList();
    string Only(string log) => Assumed(log).Count == 1 ? Assumed(log)[0] : "";
    const string head = "From: Alex Sample <alex.sample@example.org>\r\nTo: office@example.net\r\nSubject: The bond\r\nDate: Fri, 4 Dec 2026 09:15:00 +1100\r\nMIME-Version: 1.0\r\n";
    const string said = "Part of the email is not UTF-8 and names no character set to read it by, so it was read as Western European (Windows-1252): ";
    const string none = " No byte was dropped.", one = " 1 byte that is no letter in that set was dropped.";

    // The body, with no character set named.
    var plain = Raw(head, "Content-Type: text/plain\r\n\r\nThe na\u00EFve tenant paid \u00A3500 at the caf\u00E9.\r\n");
    Ok(plain.Page.Contains("The na\u00EFve tenant paid \u00A3500 at the caf\u00E9.") && Only(plain.Log).EndsWith(said + "the plain-text body." + none),
       "a plain-text body that names no character set and is not UTF-8 is read as Western European, and a note in the log says so and that no byte was dropped");
    Ok(Marks(plain.Log).Count == 0 && !Only(plain.Log).Contains("CHECK THIS FILE"), "that note is a plain one: the file is not marked");
    var oneDropped = Raw(head, "Content-Type: text/plain\r\n\r\nPaid\u008F in full at the caf\u00E9.\r\n");
    var fiveDropped = Raw(head, "Content-Type: text/plain\r\n\r\nP\u0081a\u008Di\u008Fd\u0090 in\u009D full at the caf\u00E9.\r\n");
    Ok(oneDropped.Page.Contains("Paid in full at the caf\u00E9.") && Only(oneDropped.Log).EndsWith("the plain-text body." + one)
       && fiveDropped.Page.Contains("Paid in full at the caf\u00E9.") && Only(fiveDropped.Log).EndsWith("the plain-text body. 5 bytes that are no letter in that set were dropped."),
       "a byte that is no letter in Western European is dropped, and the note counts them: one, and all five such values");
    var html = Raw(head, "Content-Type: text/html\r\n\r\n<p>The caf\u00E9\u0090 bill.</p>\r\n");
    Ok(html.Page.Contains("The caf\u00E9 bill.") && Only(html.Log).EndsWith(said + "the HTML body." + one), "the same is said of an HTML body");
    var ascii = Raw(head, "Content-Type: text/plain; charset=us-ascii\r\n\r\nThe caf\u00E9 bill.\r\n");
    Ok(ascii.Page.Contains("The caf\u00E9 bill.") && Only(ascii.Log).EndsWith(said + "the plain-text body (which names plain ASCII, and holds bytes that are not ASCII)." + none),
       "a body that names plain ASCII and holds bytes that are not ASCII is noted in the same way, and the note says what it names");

    // The lines at the head of the email, and of a part.
    var lines = Raw("From: Ren\u00E9e Sample <renee.sample@example.org>\r\nTo: office@example.net\r\nSubject: The caf\u00E9\u009D bill\r\nDate: Fri, 4 Dec 2026 09:15:00 +1100\r\n",
        "Content-Type: text/plain; charset=utf-8\r\n\r\nPlain words.\r\n");
    Ok(lines.Page.Contains("From: Ren\u00E9e Sample <renee.sample@example.org>") && lines.Page.Contains("Subject: The caf\u00E9 bill") && Only(lines.Log).EndsWith(said + "the header lines 'From', 'Subject'." + one),
       "header lines that are not UTF-8 are read as Western European, and the note names the lines");
    var attachment = Raw(head, "Content-Type: multipart/mixed; boundary=m\r\n\r\n--m\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nThe r\u00C3\u00A9sum\u00C3\u00A9 is attached.\r\n",
        "--m\r\nContent-Type: application/pdf\r\nContent-Disposition: attachment; filename=\"r\u00E9sum\u00E9.pdf\"\r\n\r\n%PDF-1.4 invented\r\n--m--\r\n");
    Ok(attachment.Page.Contains("The r\u00E9sum\u00E9 is attached.") && attachment.Page.Contains("1. r\u00E9sum\u00E9.pdf") && File.Exists(Path.Combine(attachment.Folder, "r\u00E9sum\u00E9.pdf"))
       && Only(attachment.Log).EndsWith(said + "the header line 'Content-Disposition' of one of the email's parts." + none),
       "an attachment's name that is not UTF-8 is read as Western European, and the note says that it was a header line of one of the email's parts");
    var word = Raw("From: alex.sample@example.org\r\nSubject: =?us-ascii?Q?The_caf=E9_bill?=\r\nDate: Fri, 4 Dec 2026 09:15:00 +1100\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nPlain words.\r\n");
    Ok(word.Page.Contains("Subject: The caf\u00E9 bill") && Only(word.Log).EndsWith(said + "an encoded word in a header line (which names plain ASCII, and holds bytes that are not ASCII)." + none),
       "an encoded word in the subject that names plain ASCII and holds other bytes is noted too");
    var detail = Raw(head, "Content-Type: multipart/mixed; boundary=m\r\n\r\n--m\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nAttached.\r\n",
        "--m\r\nContent-Type: application/pdf\r\nContent-Disposition: attachment; filename*=''r%E9sum%E9.pdf\r\n\r\n%PDF-1.4 invented\r\n--m--\r\n");
    Ok(detail.Page.Contains("1. r\u00E9sum\u00E9.pdf") && Only(detail.Log).EndsWith(said + "an attachment's name, or another detail of a header line, written in the form that names a character set but naming none." + none),
       "an attachment's name written in the form that names a character set, but naming none, is noted too");
    var undivided = Raw(head, "Content-Type: multipart/mixed\r\n\r\nThe caf\u00E9 bill.\r\n");
    Ok(undivided.Page.Contains("The caf\u00E9 bill.") && Only(undivided.Log).EndsWith(said + "what the email holds, which could not be told apart into its parts." + none),
       "an email whose parts could not be told apart, shown as plain text, is noted too");
    var inner = Raw(head, "Content-Type: multipart/mixed; boundary=m\r\n\r\n--m\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nForwarded.\r\n",
        "--m\r\nContent-Type: message/rfc822\r\n\r\nFrom: sam.sample@example.org\r\nSubject: The caf\u00E9\u0090 bill\r\nDate: Thu, 3 Dec 2026 09:15:00 +1100\r\n\r\nEarlier words.\r\n--m--\r\n");
    Ok(inner.Page.Contains("The caf\u00E9 bill.eml") && Only(inner.Log).EndsWith(said + "the subject line of an email attached to this one, which gives the attachment its name." + one),
       "an attached email that takes its name from a subject line that is not UTF-8 is noted too");

    // Several places in one email: one note, and one count.
    var several = Raw("From: alex.sample@example.org\r\nSubject: The caf\u00E9\u0081 bill\r\nDate: Fri, 4 Dec 2026 09:15:00 +1100\r\nContent-Type: text/plain\r\n\r\nPaid\u0090 at the caf\u00E9.\r\n");
    Ok(Only(several.Log).EndsWith(said + "the header line 'Subject'; the plain-text body. 2 bytes that are no letter in that set were dropped.") && several.Page.Contains("Subject: The caf\u00E9 bill") && several.Page.Contains("Paid at the caf\u00E9."),
       "where it happens in several places of one email, one note names each place and gives one count");

    // Where nothing was assumed, nothing is said.
    var utf8 = Raw(head, "Content-Type: text/plain\r\n\r\nThe caf\u00C3\u00A9 bill.\r\n");
    var plainAscii = Raw(head, "Content-Type: text/plain\r\n\r\nPlain words.\r\n");
    var namedSet = Raw(head, "Content-Type: text/plain; charset=windows-1252\r\n\r\nThe caf\u00E9 bill.\r\n");
    Ok(utf8.Page.Contains("The caf\u00E9 bill.") && Assumed(utf8.Log).Count == 0 && Assumed(plainAscii.Log).Count == 0 && namedSet.Page.Contains("The caf\u00E9 bill.") && Assumed(namedSet.Log).Count == 0
       && !Notes(utf8.Log).Concat(Notes(plainAscii.Log)).Concat(Notes(namedSet.Log)).Any(l => l.Contains("dropped")),
       "nothing is said of an email that names no character set and is UTF-8, of one in plain ASCII, or of one that names its character set and holds only letters of it");

    // The email itself names Western European, or Latin-1, which is read as the same. A byte that is no letter in it is dropped, and a plain note counts them.
    List<string> Dropped(string log) => Notes(log).Where(l => l.Contains("no letter in the character set it names")).ToList();
    string OnlyDropped(string log) => Dropped(log).Count == 1 ? Dropped(log)[0] : "";
    const string named = "Part of the email holds bytes that are no letter in the character set it names for them: ";
    var namedDropped = Raw(head, "Content-Type: text/plain; charset=windows-1252\r\n\r\nPaid\u0081 in full at the caf\u00E9.\r\n");
    Ok(namedDropped.Page.Contains("Paid in full at the caf\u00E9.") && OnlyDropped(namedDropped.Log).EndsWith(named + "the plain-text body ('windows-1252'). 1 byte was dropped."),
       "where the email itself names Western European, a byte that is no letter in that set is dropped, and a note in the log says so and counts it");
    Ok(Marks(namedDropped.Log).Count == 0 && Assumed(namedDropped.Log).Count == 0 && !OnlyDropped(namedDropped.Log).Contains("CHECK THIS FILE"), "that note is a plain one, and the note for an email that names no character set is not given as well");
    var latin = Raw(head, "Content-Type: text/plain; charset=iso-8859-1\r\n\r\nIt\u0092s paid\u0081 in\u009D full at the caf\u00E9.\r\n");
    Ok(latin.Page.Contains("It\u2019s paid in full at the caf\u00E9.") && OnlyDropped(latin.Log).EndsWith(named + "the plain-text body ('iso-8859-1'). 2 bytes were dropped."),
       "the same is done where the email names Latin-1: Windows punctuation is read, and the bytes that are no letter are dropped and counted");
    var namedHtml = Raw(head, "Content-Type: text/html; charset=windows-1252\r\n\r\n<p>The caf\u00E9\u0090 bill.</p>\r\n");
    var namedWord = Raw("From: alex.sample@example.org\r\nSubject: =?iso-8859-1?Q?The_caf=E9=8F_bill?=\r\nDate: Fri, 4 Dec 2026 09:15:00 +1100\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nPlain words.\r\n");
    var namedDetail = Raw(head, "Content-Type: multipart/mixed; boundary=m\r\n\r\n--m\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nAttached.\r\n",
        "--m\r\nContent-Type: application/pdf\r\nContent-Disposition: attachment; filename*=windows-1252''r%E9sum%E9\u0025\u0039\u0030.pdf\r\n\r\n%PDF-1.4 invented\r\n--m--\r\n");
    Ok(namedHtml.Page.Contains("The caf\u00E9 bill.") && OnlyDropped(namedHtml.Log).EndsWith(named + "the HTML body ('windows-1252'). 1 byte was dropped.")
       && namedWord.Page.Contains("Subject: The caf\u00E9 bill") && OnlyDropped(namedWord.Log).EndsWith(named + "an encoded word in a header line ('iso-8859-1'). 1 byte was dropped.")
       && namedDetail.Page.Contains("1. r\u00E9sum\u00E9.pdf") && OnlyDropped(namedDetail.Log).EndsWith(named + "an attachment's name, or another detail of a header line ('windows-1252'). 1 byte was dropped."),
       "the same is said of an HTML body, of an encoded word in the subject, and of an attachment's name");
    var namedSeveral = Raw("From: alex.sample@example.org\r\nSubject: =?windows-1252?Q?The_caf=E9=81_bill?=\r\nDate: Fri, 4 Dec 2026 09:15:00 +1100\r\nContent-Type: text/plain; charset=windows-1252\r\n\r\nPaid\u0090\u009D at the caf\u00E9.\r\n");
    Ok(OnlyDropped(namedSeveral.Log).EndsWith(named + "an encoded word in a header line ('windows-1252'); the plain-text body ('windows-1252'). 3 bytes were dropped."),
       "where it happens in several places of one email, one note names each place and gives one count");
    // Other character sets that keep one byte to a letter are treated the same way. The byte that starts a new line in some of them still parts two words, and is not counted.
    var cyrillic = Raw(head, "Content-Type: text/plain; charset=windows-1251\r\n\r\n\u00CF\u00F0\u00E8\u00E2\u0098\u00E5\u00F2.\r\n");
    var latinNine = Raw(head, "Content-Type: text/plain; charset=iso-8859-15\r\n\r\nPaid\u0085in\u0081 full at the caf\u00E9.\r\n");
    Ok(cyrillic.Page.Contains("\u041F\u0440\u0438\u0432\u0435\u0442.") && OnlyDropped(cyrillic.Log).EndsWith(named + "the plain-text body ('windows-1251'). 1 byte was dropped.")
       && latinNine.Page.Contains("Paid in full at the caf\u00E9.") && OnlyDropped(latinNine.Log).EndsWith(named + "the plain-text body ('iso-8859-15'). 1 byte was dropped."),
       "a byte that is no letter in another such character set is dropped and counted too; the byte that starts a new line in some of them still parts two words, and is not counted");

    // A character set this program does not know has a note of its own, which marks the file. A byte dropped there is counted in that note.
    var notKnown = Raw(head, "Content-Type: text/plain; charset=x-invented-set\r\n\r\nPaid\u0081 in full at the caf\u00E9.\r\n");
    Ok(notKnown.Page.Contains("Paid in full at the caf\u00E9.") && Marks(notKnown.Log).Count(l => l.Contains("'x-invented-set'") && l.EndsWith("It was read as Western European, so some letters may be wrong." + one)) == 1
       && !Notes(notKnown.Log).Any(l => l.Contains("names no character set")),
       "where a body names a character set this program does not know, the note that marks the file also counts a byte dropped, and the plain note is not given as well");

    // The same holds outside the body: a subject, a name, or an attachment's name in a character set this program does not know marks the file.
    List<string> NotKnown(string log) => Marks(log).Where(l => l.Contains("in a character set this program does not know")).ToList();
    var wordNotKnown = Raw("From: =?x-invented-set?Q?Ren=E9e_Sample?= <renee.sample@example.org>\r\nSubject: =?x-invented-set?Q?The_caf=E9_bill?=\r\nDate: Fri, 4 Dec 2026 09:15:00 +1100\r\n",
        "Content-Type: text/plain; charset=utf-8\r\n\r\nPlain words.\r\n");
    Ok(wordNotKnown.Page.Contains("Subject: The caf\u00E9 bill") && NotKnown(wordNotKnown.Log).Count == 1
       && NotKnown(wordNotKnown.Log)[0].Contains("an encoded word in a header line (the subject, a name, or an attachment's name, say) is in a character set this program does not know ('x-invented-set'). It was read as Western European, so some letters may be wrong."),
       "a subject and a name written in a character set this program does not know are read as best they can be, and the email is marked to be checked, once");
    var wordNotKnownUtf8 = Raw("From: alex.sample@example.org\r\nSubject: =?x-invented-set?Q?The_caf=C3=A9_bill?=\r\nDate: Fri, 4 Dec 2026 09:15:00 +1100\r\nContent-Type: text/plain; charset=x-invented-set\r\n\r\nThe caf\u00C3\u00A9 bill.\r\n");
    Ok(wordNotKnownUtf8.Page.Contains("Subject: The caf\u00E9 bill") && wordNotKnownUtf8.Page.Contains("The caf\u00E9 bill.") && NotKnown(wordNotKnownUtf8.Log).Count == 2
       && NotKnown(wordNotKnownUtf8.Log).All(l => l.Contains("It was read as UTF-8, which its bytes are valid as, so some letters may be wrong.") && !l.Contains("Western European")),
       "where what is in such a character set is valid UTF-8, the notes say that it was read as UTF-8, for the subject and for the body");
    var detailNotKnown = Raw(head, "Content-Type: multipart/mixed; boundary=m\r\n\r\n--m\r\nContent-Type: text/plain; charset=utf-8\r\n\r\nAttached.\r\n",
        "--m\r\nContent-Type: application/pdf\r\nContent-Disposition: attachment; filename*=x-invented-set''r%E9sum%E9\u0025\u0039\u0030.pdf\r\n\r\n%PDF-1.4 invented\r\n--m--\r\n");
    Ok(detailNotKnown.Page.Contains("1. r\u00E9sum\u00E9.pdf") && NotKnown(detailNotKnown.Log).Count == 1
       && NotKnown(detailNotKnown.Log)[0].Contains("an attachment's name, or another detail of a header line, is in a character set this program does not know ('x-invented-set'). It was read as Western European, so some letters may be wrong." + one),
       "an attachment's name in a character set this program does not know marks the email to be checked, and a byte dropped from it is counted");
    var messageNotKnown = Msg(new MsgMaker { Unicode = false }.Number(0x3FFD, 4999).Text(0x0037, "The caf\u00E9 bill").Text(0x1000, "Paid in full at the caf\u00E9."));
    Ok(messageNotKnown.Page.Contains("Subject: The caf\u00E9 bill") && NotKnown(messageNotKnown.Log).Count == 1
       && NotKnown(messageNotKnown.Log)[0].Contains("the message's text kept one byte to a letter (the subject, the names and addresses, the plain-text body, or the names of attachments) is in a character set this program does not know (code page 4999). It was read as Western European, so some letters may be wrong."),
       "an Outlook message that names a code page this program does not know for its text marks the email to be checked");
    var messageHtmlNotKnown = Msg(new MsgMaker().Text(0x0037, "The bond").Number(0x3FDE, 4999).Bytes(0x1013, System.Text.Encoding.Latin1.GetBytes("<p>The caf\u00E9 bill.</p>")));
    Ok(messageHtmlNotKnown.Page.Contains("The caf\u00E9 bill.") && NotKnown(messageHtmlNotKnown.Log).Count == 1
       && NotKnown(messageHtmlNotKnown.Log)[0].Contains("the message's HTML body is in a character set this program does not know (code page 4999). It was read as Western European, so some letters may be wrong."),
       "and so does one that names such a code page for its HTML body");
    Ok(NotKnown(plain.Log).Count == 0 && NotKnown(namedSet.Log).Count == 0 && NotKnown(oneDropped.Log).Count == 0, "nothing of the kind is said where no character set is named, or one that is known");
    // Text that is several pieces, each read by itself: one note, which says so where the pieces were read in different ways.
    var pieces = new Charsets.Assumed();
    pieces.AddNotKnown("the message's text", "code page 4999", new byte[] { 0x63, 0x61, 0x66, 0xC3, 0xA9 }, western: false, dropped: 0);
    pieces.AddNotKnown("the message's text", "code page 4999", new byte[] { 0x63, 0x61, 0x66, 0xE9, 0x81 }, western: true, dropped: 1);
    pieces.AddNotKnown("the message's text", "code page 4999", new byte[] { 0x63, 0x61, 0x66 }, western: false, dropped: 0);
    var plainOnly = new Charsets.Assumed();
    plainOnly.AddNotKnown("the message's text", "code page 4999", new byte[] { 0x63, 0x61, 0x66 }, western: false, dropped: 0);
    plainOnly.AddNotKnown("the message's text", "code page 4999", new byte[] { 0x63, 0x61, 0x66, 0xE9 }, western: true, dropped: 0);
    Ok(pieces.NotKnownNotes().ToList() is { Count: 1 } mixed
       && mixed[0] == "CHECK THIS FILE: the message's text is in a character set this program does not know (code page 4999). It was read as UTF-8 where its bytes are valid UTF-8, and as Western European where they are not, so some letters may be wrong. 1 byte that is no letter in that set was dropped."
       && plainOnly.NotKnownNotes().ToList() is { Count: 1 } western && western[0].Contains("It was read as Western European, so some letters may be wrong.") && pieces.Note() == null,
       "where such text is several pieces read in different ways, one note says so; a piece in plain ASCII, which reads the same either way, does not count as read another way");

    // An Outlook message.
    var messageHtml = Msg(new MsgMaker().Text(0x0037, "The bond").Bytes(0x1013, System.Text.Encoding.Latin1.GetBytes("<p>The caf\u00E9\u0081 bill.</p>")));
    Ok(messageHtml.Page.Contains("The caf\u00E9 bill.") && Only(messageHtml.Log).EndsWith(said + "the HTML body." + one),
       "an Outlook message whose HTML body names no code page and is not UTF-8 is noted in the same way");
    var oneByte = Msg(new MsgMaker { Unicode = false }.Text(0x0037, "The caf\u00E9 bill").Text(0x1000, "Paid\u0090 in full at the caf\u00E9."));
    Ok(oneByte.Page.Contains("Subject: The caf\u00E9 bill") && oneByte.Page.Contains("Paid in full at the caf\u00E9.")
       && Only(oneByte.Log).EndsWith(said + "text kept one byte to a letter (the subject, the names and addresses, the plain-text body, or the names of attachments), for which the message names no code page." + one),
       "an Outlook message that keeps its text one byte to a letter and names no code page is noted in the same way");
    var messageNamed = Msg(new MsgMaker { Unicode = false }.Number(0x3FFD, 1252).Text(0x0037, "The caf\u00E9\u0081 bill").Text(0x1000, "Paid\u0090 in full at the caf\u00E9."));
    var messageHtmlNamed = Msg(new MsgMaker().Text(0x0037, "The bond").Number(0x3FDE, 1252).Bytes(0x1013, System.Text.Encoding.Latin1.GetBytes("<p>The caf\u00E9\u008D bill.</p>")));
    Ok(messageNamed.Page.Contains("Subject: The caf\u00E9 bill") && messageNamed.Page.Contains("Paid in full at the caf\u00E9.")
       && OnlyDropped(messageNamed.Log).EndsWith(named + "text kept one byte to a letter (the subject, the names and addresses, the plain-text body, or the names of attachments) (code page 1252). 2 bytes were dropped.")
       && messageHtmlNamed.Page.Contains("The caf\u00E9 bill.") && OnlyDropped(messageHtmlNamed.Log).EndsWith(named + "the HTML body (code page 1252). 1 byte was dropped."),
       "an Outlook message that names Western European as its code page is noted in the same way, for its text and for its HTML body");
    // Latin-1 by its number in an Outlook message, or by another of its names in an email, is read as an email that names 'iso-8859-1' is: with Windows punctuation.
    var messageLatin = Msg(new MsgMaker().Text(0x0037, "The bond").Number(0x3FDE, 28591).Bytes(0x1013, System.Text.Encoding.Latin1.GetBytes("<p>It\u0092s \u008020 at the caf\u00E9.</p>")));
    var messageLatinText = Msg(new MsgMaker { Unicode = false }.Number(0x3FDE, 28591).Text(0x0037, "It\u2019s \u20AC20").Text(0x1000, "It\u2019s \u20AC20 at the caf\u00E9."));
    var otherName = Raw(head, "Content-Type: text/plain; charset=iso_8859-1\r\n\r\nIt\u0092s \u008020 at the caf\u00E9.\r\n");
    Ok(messageLatin.Page.Contains("It\u2019s \u20AC20 at the caf\u00E9.") && Dropped(messageLatin.Log).Count == 0
       && messageLatinText.Page.Contains("Subject: It\u2019s \u20AC20") && messageLatinText.Page.Contains("It\u2019s \u20AC20 at the caf\u00E9.") && Dropped(messageLatinText.Log).Count == 0
       && otherName.Page.Contains("It\u2019s \u20AC20 at the caf\u00E9.") && Dropped(otherName.Log).Count == 0,
       "an Outlook message marked Latin-1, and an email that names Latin-1 by another of its names, keep Windows punctuation (an apostrophe, a euro sign) as an email that names 'iso-8859-1' does");
    var messageLatinDropped = Msg(new MsgMaker().Text(0x0037, "The bond").Number(0x3FDE, 28591).Bytes(0x1013, System.Text.Encoding.Latin1.GetBytes("<p>It\u0092s paid\u0081 at the caf\u00E9.</p>")));
    Ok(messageLatinDropped.Page.Contains("It\u2019s paid at the caf\u00E9.") && OnlyDropped(messageLatinDropped.Log).EndsWith(named + "the HTML body (code page 28591). 1 byte was dropped."),
       "and a byte that is no letter there is dropped and counted, as in an email");
    var oneByteUtf8 = Msg(new MsgMaker { Unicode = false, CodePage = 65001 }.Text(0x0037, "The caf\u00E9 bill").Text(0x1000, "Paid in full at the caf\u00E9."));
    var oneByteNamed = Msg(new MsgMaker { Unicode = false }.Number(0x3FFD, 1252).Text(0x0037, "The caf\u00E9 bill").Text(0x1000, "Paid in full at the caf\u00E9."));
    Ok(oneByteUtf8.Page.Contains("Subject: The caf\u00E9 bill") && oneByteUtf8.Page.Contains("Paid in full at the caf\u00E9.") && Assumed(oneByteUtf8.Log).Count == 0
       && oneByteNamed.Page.Contains("Subject: The caf\u00E9 bill") && Assumed(oneByteNamed.Log).Count == 0,
       "such a message whose text is UTF-8 is read as UTF-8, as an email is, and nothing is said of it or of one that names its code page");
}

Console.WriteLine("--- the fourth review: more than 400 elements open at once, one inside another ---");
{
    // One sentence that the email hides a word of, strikes a figure of, and raises and lowers figures in, set inside more and more elements.
    const string said = "I do <span style=\"display:none\">not</span> agree to pay <s>$500</s> $5,000. The fee is $5<sup>00</sup> and the gas is CO<sub>2</sub>.";
    const string asTheEmailShowsIt = "I do agree to pay [struck through: $500] $5,000. The fee is $5^00 and the gas is CO_2.";
    const string asOrdinaryWords = "I do not agree to pay $500 $5,000. The fee is $500 and the gas is CO2.";
    string Times(string s, int n) => string.Concat(Enumerable.Repeat(s, n));
    string TooDeep((string Page, string Log, ConvertResult Result) d) => Marks(d.Log).FirstOrDefault(l => l.Contains("more than 400 elements open at once")) ?? "";
    // Read as the email has it: the hidden word left out and given in the log, the struck figure marked, the raised and lowered figures written apart, and no word of depth.
    bool ReadRightly((string Page, string Log, ConvertResult Result) d) => d.Page.Contains(asTheEmailShowsIt) && TooDeep(d).Length == 0 && d.Log.Contains("marked in the email as not to be displayed") && d.Log.Contains("'not'")
        && Marks(d.Log).Any(l => l.Contains("struck through")) && d.Log.Contains("2 piece(s) of raised or lowered text");
    // Read as words only, and the log says so.
    bool SaidSo((string Page, string Log, ConvertResult Result) d) => d.Page.Contains(asOrdinaryWords) && TooDeep(d).Contains("hides, strikes through, raises, or lowers") && TooDeep(d).Contains("was not read as such")
        && TooDeep(d).Contains("Compare the PDF with the original email.");

    var divs400 = Third(Times("<div>", 400) + said + Times("</div>", 400));
    var divs401 = Third(Times("<div>", 401) + said + Times("</div>", 401));
    Ok(ReadRightly(divs400), "inside 400 'div' elements, one inside another, a hidden word, a struck-through figure, and raised and lowered figures are read as such, and the log says nothing of depth");
    Ok(SaidSo(divs401), "inside 401, they are on the page as ordinary words ('I do not agree to pay $500'), and the log marks the file: text that the email hides, strikes through, raises, or lowers beyond that depth was not read as such");
    Ok(TooDeep(divs401).Contains("4 element(s)") && TooDeep(divs401).Contains("The words that follow the first such place: 'not', 'agree', 'to', 'pay', '500', '5,000'"),
       "the note counts the elements passed over, and gives the words that follow the first of them, so that the place can be found in the email");

    // Tables one inside another: each is three elements (the table, a row, a cell).
    string tableOpens = "<table><tr><td>", tableCloses = "</td></tr></table>";
    Ok(ReadRightly(Third(Times(tableOpens, 133) + said + Times(tableCloses, 133))) && ReadRightly(Third(Times(tableOpens, 133) + "<div>" + said + "</div>" + Times(tableCloses, 133))),
       "inside 133 tables, one inside another (399 elements), and inside those with one 'div' more (400), the sentence is read rightly and nothing is said of depth");
    Ok(SaidSo(Third(Times(tableOpens, 133) + "<div><div>" + said + "</div></div>" + Times(tableCloses, 133))) && SaidSo(Third(Times(tableOpens, 134) + said + Times(tableCloses, 134))),
       "inside 133 tables and two 'div' elements (401), and inside 134 tables, it is read as ordinary words and the log marks the file");

    // A reply quoted inside a reply: each level is two elements (a block around the quotation, and the quotation), with a line saying who wrote it.
    string quoteOpens = "<div class=\"quote\"><div>On 1 March 2026, Sam Example wrote:</div><blockquote>", quoteCloses = "</blockquote></div>";
    var quoted200 = Third(Times(quoteOpens, 200) + said + Times(quoteCloses, 200));
    Ok(ReadRightly(quoted200) && quoted200.Page.Split('\n').Count(l => l == "On 1 March 2026, Sam Example wrote:") == 200,
       "inside 200 replies, each quoted in the next (400 elements), the sentence is read rightly and nothing is said of depth");
    Ok(SaidSo(Third(Times(quoteOpens, 200) + "<div>" + said + "</div>" + Times(quoteCloses, 200))) && SaidSo(Third(Times(quoteOpens, 201) + said + Times(quoteCloses, 201))),
       "inside 200 quoted replies and one 'div' (401), and inside 201 quoted replies, it is read as ordinary words and the log marks the file");

    // Where a link leads.
    string link = "See <a href=\"https://example.org/lease\">the lease</a> today.";
    var link400 = Third(Times("<div>", 400) + link + Times("</div>", 400));
    var link401 = Third(Times("<div>", 401) + link + Times("</div>", 401));
    Ok(link400.Page.Contains("See the lease <https://example.org/lease> today.") && TooDeep(link400).Length == 0 && link401.Page.Contains("See the lease today.") && TooDeep(link401).Contains("Where a link there leads is not written"),
       "a link inside 400 elements has its address written after its words; one inside 401 has not, and the same note says that where a link there leads is not written");

    // Words in blocks of their own. A block that is passed over still parts its words from the words before it: '$5' and '00' in two paragraphs are not '$500'.
    string blocks = "I agree<div>to pay</div><p>$5<p>00<ul><li>one<li>two</ul><table><tr><td>three<td>four</table>";
    var blocks401 = Third(Times("<div>", 401) + blocks + Times("</div>", 401));
    Ok(blocks401.Page.Contains("I agree\nto pay\n$5\n00\none\ntwo\nthree\nfour\n") && TooDeep(blocks401).Length > 0,
       "inside 401 elements, the words of a paragraph, a list item, or a table's cell are still set apart from the words before them: '$5' and '00' in two paragraphs are not drawn as '$500'");
}

Console.WriteLine("--- the fourth review: figures raised or lowered by a style ---");
{
    var styled = Third("<p>The fee is $5<span style=\"vertical-align:super\">00</span> and the dose is 10<span style=\"vertical-align:sub\">6</span> units.</p>");
    Ok(styled.Page.Contains("The fee is $5^00 and the dose is 10_6 units.") && !styled.Page.Contains("$500") && !styled.Page.Contains("106"),
       "a figure raised by its own style ('vertical-align:super') or lowered by it ('vertical-align:sub') does not run into the figure beside it: '$5' with a raised '00' is written '$5^00', and '10' with a lowered '6' is written '10_6'");
    Ok(styled.Log.Contains("2 piece(s) of raised or lowered text hold figures") && styled.Log.Contains("'^'") && styled.Log.Contains("'_'"), "and the log has the same note as for 'sup' and 'sub' elements, counting both");
    string Raised(string style, string tag = "span") => Third($"<p>The fee is $5<{tag} style=\"{style}\">00</{tag}> today.</p>").Page.Split('\n').FirstOrDefault(l => l.StartsWith("The fee is")) ?? "";
    var written = new[] { "VERTICAL-ALIGN: Super", "vertical-align:super !important", "font-size:8px; vertical-align: super; color:red", "vertical-align:baseline;vertical-align:super" };
    var missed = written.Where(w => Raised(w) != "The fee is $5^00 today.").ToList();
    Ok(missed.Count == 0 && Raised("vertical-align:super", "font") == "The fee is $5^00 today." && Raised("vertical-align:sub", "b") == "The fee is $5_00 today.",
       "the same however the style is written: in capitals, marked important, among other settings, or set twice with the raising last; and on any element" + (missed.Count == 0 ? "" : " - not so for: " + string.Join(" | ", missed)));
    var notRaised = new[] { "vertical-align:baseline", "vertical-align:middle", "vertical-align:top", "vertical-align:super;vertical-align:baseline", "color:red" };
    var marked = notRaised.Where(w => Raised(w) != "The fee is $500 today.").ToList();
    Ok(marked.Count == 0, "a style that neither raises nor lowers leaves the figures as they are written" + (marked.Count == 0 ? "" : " - marked for: " + string.Join(" | ", marked)));
    var mixed = Third("<p>On the 1<span style=\"vertical-align:super\">st</span>, x<sup style=\"vertical-align:sub\">2</sup> and y<sub style=\"vertical-align:super\">3</sub>, at 10<span style=\"vertical-align:super\"> 6</span> and z<span style=\"vertical-align:sub\"><b>12</b></span>.</p>");
    Ok(mixed.Page.Contains("On the 1st, x_2 and y^3, at 10^6 and z_12."),
       "as with 'sup' and 'sub': letters raised after a figure ('1st') are written as they read, and figures raised with a space or bold inside are still marked; where an element and its own style disagree, the style decides");
}

Console.WriteLine("--- the fourth review: text struck through by a style sheet ---");
{
    // Style sheets are not read. One that holds the setting that strikes text through marks the file, because the words it strikes are then on the page as ordinary words.
    string BySheet((string Page, string Log, ConvertResult Result) d) => Marks(d.Log).FirstOrDefault(l => l.Contains("style sheet") && l.Contains("'line-through'")) ?? "";
    string Letter(string sheet, string words = "<p>I agree to pay <span class=\"x\">$500</span> $5,000.</p>") => $"<html><head>{sheet}</head><body>{words}</body></html>";
    var struck = Third(Letter("<style>.x{text-decoration:line-through}</style>"));
    Ok(struck.Page.Contains("I agree to pay $500 $5,000.") && !struck.Page.Contains("[struck through"),
       "a figure struck through by a style sheet ('.x{text-decoration:line-through}') is on the page as an ordinary figure, as before: style sheets are still not read");
    Ok(BySheet(struck).Contains("does not read style sheets") && BySheet(struck).Contains("ordinary words") && BySheet(struck).Contains("Compare the PDF with the original email."),
       "and the log now marks the file: a style sheet in the email holds the setting that strikes text through, and this program does not read style sheets");
    var sheets = new[]
    {
        "<style type=\"text/css\">\r\n<!--\r\n span.gone { color: red; TEXT-DECORATION: LINE-THROUGH; }\r\n-->\r\n</style>",
        "<style>.x{text-decoration-line:line-through}</style>",
        "<style>p{margin:0}</style><style media=\"screen\">.x{text-decoration:underline line-through}</style>",
        "<STYLE>del, .x { text-decoration : line-through !important }</STYLE >",
    };
    var unmarked = sheets.Where(s => BySheet(Third(Letter(s))).Length == 0).ToList();
    Ok(unmarked.Count == 0 && BySheet(Third("<p>I agree to pay <span class=\"x\">$500</span> $5,000.</p><style>.x{text-decoration:line-through}</style>")).Length > 0,
       "the same however the style sheet is written: in capitals, inside a comment of its own, as 'text-decoration-line', beside other settings, the second of two sheets, or after the words it strikes"
       + (unmarked.Count == 0 ? "" : " - not so for: " + string.Join(" | ", unmarked)));
    Ok(BySheet(Third(Letter("<!--[if mso]><style>.x{text-decoration:line-through}</style><![endif]-->"))).Length > 0,
       "so is a style sheet that the email wrote for one mail program only (inside a conditional comment), since that program reads it");
    var quiet = new[]
    {
        Letter("<style>.x{text-decoration:underline} a{text-decoration:none}</style>"),
        Letter(""),
        Letter("", "<p>The setting is called line-through, and a style sheet may hold it.</p>"),
        Letter("<!-- <style>.x{text-decoration:line-through}</style> -->"),
        Letter("<title>line-through</title><script>var s = 'line-through';</script>"),
    };
    var wrongly = quiet.Where(q => BySheet(Third(q)).Length > 0).ToList();
    Ok(wrongly.Count == 0, "nothing of the kind is said of a style sheet that strikes nothing, of an email with no style sheet, of the word 'line-through' in the body, a title or a script, or of a style sheet inside an ordinary comment"
       + (wrongly.Count == 0 ? "" : " - said of: " + string.Join(" | ", wrongly)));
    var own = Third(Letter("", "<p>I agree to pay <span style=\"text-decoration:line-through\">$500</span> $5,000.</p>"));
    Ok(own.Page.Contains("[struck through: $500]") && BySheet(own).Length == 0 && Marks(own.Log).Any(l => l.Contains("1 passage(s) of the email are struck through")),
       "a figure struck through by its own style is marked on the page and in the log as before, and that note is the only one");
    var both = Third(Letter("<style>.x{text-decoration:line-through}</style>", "<p>I agree to pay <s>$400</s> <span class=\"x\">$500</span> $5,000.</p>"));
    Ok(both.Page.Contains("[struck through: $400] $500 $5,000.") && BySheet(both).Length > 0 && Marks(both.Log).Any(l => l.Contains("1 passage(s) of the email are struck through")),
       "where an email strikes text through in both ways, the log has both notes");
}

Console.WriteLine("--- the fourth review: an Outlook message that holds only a link to an attachment ---");
{
    string dir = Path.Combine(root, "linked attachments");
    Directory.CreateDirectory(dir);
    byte[] receipt = System.Text.Encoding.ASCII.GetBytes("An invented receipt.");
    MsgMaker Message(string subject) => new MsgMaker().Text(0x0037, subject).Text(0x1000, "The file is on the shared drive.").Text(0x007D, "Date: Thu, 3 Dec 2026 17:05:00 +1100\r\n");
    const string linked = "(a linked file, not held in the message: the message holds only a link to it)";
    File.WriteAllBytes(Path.Combine(dir, "1 Only a link.msg"), Message("Only a link").LinkedAttachment("Lease.pdf", @"S:\Shared\Lease.pdf").Build());
    File.WriteAllBytes(Path.Combine(dir, "2 A file and two links.msg"),
        Message("A file and two links").LinkedAttachment("Lease.pdf", @"S:\Shared\Lease.pdf").Attachment("Receipt.pdf", receipt, "application/pdf").LinkedAttachment("Plan of the fence.pdf", "https://example.org/files/plan.pdf").Build());
    File.WriteAllBytes(Path.Combine(dir, "3 A link and an email.msg"),
        Message("A link and an email").AttachedMessage("Earlier: the bond", new MsgMaker().Text(0x0037, "Earlier: the bond").Text(0x1000, "Earlier words.")).LinkedAttachment("Lease\r\nReceipt.pdf", @"S:\Shared\Lease.pdf").Build());
    File.WriteAllBytes(Path.Combine(dir, "4 Nothing attached.msg"), Message("Nothing attached").Build());
    var mail = new FakeMail();
    var res = Converter.Run(new[] { dir }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 6, 9, 0, 0), mail);
    string log = string.Join("\n", res.Log);
    bool SaysNone(int page) => mail.Lines(page).Any(l => l.StartsWith("Attachments: none"));
    Ok(res.ExitCode == 0 && mail.Pages.Count == 4 && !SaysNone(0) && mail.Lines(0).Contains($"Attachments (1):\n1. Lease.pdf {linked}"),
       "the page of an Outlook message that holds only a link to an attachment does not say 'Attachments: none': it names the attachment, as a linked file that is not held in the message");
    Ok(mail.Lines(1).Contains($"Attachments (3):\n1. Receipt.pdf (20 bytes)\n2. Lease.pdf {linked}\n3. Plan of the fence.pdf {linked}"),
       "where a message holds a file and two links, the page lists the file that was saved and then each linked one by name, and counts all three");
    Ok(mail.Lines(2).Contains($"Attachments (2):\n1. Earlier: the bond (an attached email, not extracted: it is in the original email only)\n2. Lease Receipt.pdf {linked}"),
       "an attached email and a linked file are each named for what they are, in the order the message holds them; a line break in a linked file's name does not begin a new line of the list");
    Ok(SaysNone(3), "a message with nothing attached still says 'Attachments: none'");
    Ok(Marks(log).Count(l => l.Contains("the email holds only a link to this attachment") && l.Contains("There was nothing to save.")) == 4 && Marks(log).Any(l => l.Contains("Attachment 'Plan of the fence.pdf'") && l.Contains("'https://example.org/files/plan.pdf'"))
       && log.Split('\n').Count(l => l.Contains("Attachments: none was saved. The notes below say why.")) == 2 && log.Split('\n').Count(l => l.TrimEnd().EndsWith("Attachments: none.")) == 1,
       "the log is as it was: each linked attachment has its mark, with where the link leads, and an email of which nothing was saved says so");
    Ok(Directory.GetDirectories(res.OutputFolder!).Select(Path.GetFileName).SequenceEqual(new[] { "2 A file and two links (from msg) - attachments" })
       && Directory.GetFiles(Path.Combine(res.OutputFolder!, "2 A file and two links (from msg) - attachments")).Select(Path.GetFileName).SequenceEqual(new[] { "Receipt.pdf" }),
       "nothing is saved for a linked attachment, and nothing a link points to is opened: only the file the message holds is beside the PDF");
    var read = MsgReader.Parse(Message("Kinds").LinkedAttachment("Lease.pdf", @"S:\Shared\Lease.pdf").Attachment("Receipt.pdf", receipt).Attachment("Empty.pdf", Array.Empty<byte>()).Build());
    Ok(read.Attachments.Select(a => a.LinkedOnly).SequenceEqual(new[] { true, false, false }) && read.Attachments.All(a => !a.AttachedEmail),
       "only an attachment that the message says is a link is read as one: a file it holds, and an attachment with nothing in it, are not");
}

Console.WriteLine("--- the fourth review: two sentences of the log that were untrue of an unusual message ---");
{
    string dir = Path.Combine(root, "two log sentences");
    Directory.CreateDirectory(dir);
    int run = 0;
    (string Page, string Log, string[] Saved) Msg(MsgMaker maker)
    {
        string path = Path.Combine(dir, $"Message {++run}.msg");
        File.WriteAllBytes(path, maker.Text(0x0037, "The bond").Text(0x007D, "Date: Thu, 3 Dec 2026 17:05:00 +1100\r\n").Build());
        var mail = new FakeMail();
        var res = Converter.Run(new[] { path }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 7, 9, 0, 0).AddMinutes(run), mail);
        var saved = res.OutputFolder == null ? Array.Empty<string>() : Directory.GetDirectories(res.OutputFolder).SelectMany(Directory.GetFiles).Select(f => Path.GetFileName(f)!).ToArray();
        return (mail.Pages.Count == 0 ? "" : MailLayout.Text(mail.Pages[^1]), string.Join("\n", res.Log), saved);
    }
    const string savedWith = "is saved with the attachments", nothingSaved = "The file holds no part that could be saved, so nothing was saved with it.";

    // The first sentence: that the part holding a signed or encrypted email's contents is saved with the attachments, said of a file that holds no such part.
    byte[] kept = System.Text.Encoding.ASCII.GetBytes("Content-Type: multipart/signed; protocol=\"application/pkcs7-signature\"; boundary=\"sig\"\r\n\r\n--sig\r\nContent-Type: text/plain\r\n\r\nThe bond was lodged on Tuesday.\r\n--sig--\r\n");
    var bare = Msg(new MsgMaker().Text(0x001A, "IPM.Note.SMIME.MultipartSigned"));
    Ok(bare.Saved.Length == 0 && Marks(bare.Log).Count(l => l.Contains("held inside its digital signature") && l.Contains(nothingSaved) && l.Contains("To read the email, open the original in a mail program.")) == 1 && !bare.Log.Contains(savedWith),
       "an Outlook message marked as signed that holds no body and no attachment is not said to have a part 'saved with the attachments': the log says that the file holds no part that could be saved");
    var whole = Msg(new MsgMaker().Text(0x001A, "IPM.Note.SMIME.MultipartSigned").Attachment("smime.p7m", kept, "multipart/signed"));
    Ok(whole.Saved.SequenceEqual(new[] { "smime.p7m" }) && Marks(whole.Log).Count(l => l.Contains("held inside its digital signature") && l.Contains("The part that holds them is saved with the attachments.")) == 1 && !whole.Log.Contains(nothingSaved),
       "one that does hold the part is said to, as before, and the part is beside the PDF");
    var bareOther = Msg(new MsgMaker().Text(0x001A, "IPM.Note.SMIME"));
    var bareWithBody = Msg(new MsgMaker().Text(0x001A, "IPM.Note.SMIME.MultipartSigned").Text(0x1000, "The bond was lodged on Tuesday."));
    var onlyALink = Msg(new MsgMaker().Text(0x001A, "IPM.Note.SMIME.MultipartSigned").LinkedAttachment("smime.p7m", @"S:\Shared\smime.p7m"));
    Ok(Marks(bareOther.Log).Count(l => l.Contains("held in a form this program does not read") && l.Contains(nothingSaved)) == 1 && !bareOther.Log.Contains(savedWith)
       && bareWithBody.Page.Contains("The bond was lodged on Tuesday.") && bareWithBody.Log.Contains("The email carries a digital signature (S/MIME), which was not checked. " + nothingSaved) && !bareWithBody.Log.Contains(savedWith)
       && onlyALink.Saved.Length == 0 && onlyALink.Log.Contains(nothingSaved) && !onlyALink.Log.Contains(savedWith),
       "the same holds for the other notes of the kind: a message with Outlook's other such mark, a signed message that holds a body and no attachment, and one whose only attachment is a link");

    // The second sentence: that the page was drawn from the email's plain-text body, said of a message that holds none.
    byte[] Rich(string words) => MsgMaker.CompressRtf(System.Text.Encoding.ASCII.GetBytes(@"{\rtf1\ansi " + words + "}"));
    const string fromPlain = "The page was drawn from the email's plain-text body.", fromRich = "The page was drawn from the words of the email's rich-text body, set out as plain text. The file holds no HTML body and no plain-text body.";
    var richOnly = Msg(new MsgMaker().Bytes(0x1009, Rich(@"The bond was lodged on {\b Tuesday}.")));
    Ok(richOnly.Page.Contains("The bond was lodged on Tuesday.") && richOnly.Log.Contains(fromRich) && !richOnly.Log.Contains(fromPlain),
       "an Outlook message whose only body is rich text is not said to have its page 'drawn from the email's plain-text body', which it has not got: the log says that the page was drawn from the words of the rich text");
    Ok(Marks(richOnly.Log).Count(l => l.Contains("the email's formatted body is rich text, which this program does not draw")) == 1, "and the mark beneath it is as it was");
    var richAndPlain = Msg(new MsgMaker().Text(0x1000, "The bond was lodged on Tuesday.").Bytes(0x1009, Rich("The bond was lodged on Tuesday.")));
    var plainOnly = Msg(new MsgMaker().Text(0x1000, "The bond was lodged on Tuesday."));
    Ok(richAndPlain.Log.Contains(fromPlain) && !richAndPlain.Log.Contains(fromRich) && plainOnly.Log.Contains(fromPlain), "a message that holds a plain-text body, with rich text or without, has the sentence it had");
    var noBody = Msg(new MsgMaker().Attachment("Receipt.pdf", System.Text.Encoding.ASCII.GetBytes("An invented receipt."), "application/pdf"));
    var noBodyEml = Third("");
    const string none = "The email holds no body, so the page was drawn without one.";
    Ok(noBody.Page.Contains("[The email has no body.]") && noBody.Log.Contains(none) && !noBody.Log.Contains("was drawn from the email's") && noBodyEml.Page.Contains("[The email has no body.]") && noBodyEml.Log.Contains(none) && !noBodyEml.Log.Contains("was drawn from the email's"),
       "nor is an email with no body at all, an Outlook message or an .eml, said to have its page drawn from a plain-text body: the log says that it holds no body");
}

Console.WriteLine("--- the fourth review: the folders that '--recursive' passes over are named in the log ---");
{
    var engine = new FakeEngine();
    string dir = Path.Combine(root, "Emails of the matter");
    // An email in the folder itself and in each folder inside it. The title of each says where it lies.
    var inside = new[] { "Letters", "Converted to PDF 2026-12-01 0900", "converted to pdf notes", "Output 2026-12-01 0900", "OUTPUT old", "Outputs", "Outputting", Path.Combine("Letters", "Converted to PDF copies"), Path.Combine("Letters", "Kept") };
    Directory.CreateDirectory(dir);
    MakeEmail(Path.Combine(dir, "Email.eml"), "In the folder itself");
    foreach (string folder in inside)
    {
        Directory.CreateDirectory(Path.Combine(dir, folder));
        MakeEmail(Path.Combine(dir, folder, "Email.eml"), "In " + folder.Replace('\\', '/'));
    }
    var when = new DateTime(2026, 12, 8, 9, 0, 0);
    var mail = new FakeMail();
    var res = Converter.Run(new[] { dir }, engine, new ConvertOptions(Recursive: true, TimeZone: "UTC"), when, mail);
    string log = string.Join("\n", res.Log);
    Ok(res.ExitCode == 0 && mail.Titles.SequenceEqual(new[] { "In the folder itself", "In Letters", "In Letters/Kept", "In Outputs", "In Outputting" }),
       "which folders are passed over is as it was: any whose name begins 'Converted to PDF' or 'Output ', in capitals or not, at any depth; a folder named 'Outputs' or 'Outputting' is not one of them");
    string Named(string folder, string begins) => $"  'Emails of the matter\\{folder}': its name begins '{begins}', which is how this program names ";
    Ok(log.Contains("Folders inside that were passed over: 5. No email in them was converted, and nothing in them was looked at.")
       && log.Contains(Named("Converted to PDF 2026-12-01 0900", "Converted to PDF") + "a folder of converted emails.") && log.Contains(Named("converted to pdf notes", "Converted to PDF") + "a folder of converted emails.")
       && log.Contains(Named("Letters\\Converted to PDF copies", "Converted to PDF") + "a folder of converted emails.")
       && log.Contains(Named("Output 2026-12-01 0900", "Output ") + "a bundle's output folder.") && log.Contains(Named("OUTPUT old", "Output ") + "a bundle's output folder."),
       "the log names each folder that was passed over, by where it lies in the folder given, and says why: which of the two names its own begins with");
    Ok(res.Log.Count(l => l.Contains("its name begins")) == 5 && !log.Contains("'Emails of the matter\\Outputs'") && !log.Contains("'Emails of the matter\\Letters\\Kept'"), "a folder that was looked in is not named, and each folder passed over is named once");
    int heading = res.Log.FindIndex(l => l.StartsWith("Folders inside that were passed over"));
    Ok(File.ReadAllLines(Path.Combine(res.OutputFolder!, "Conversion log.txt")).SequenceEqual(res.Log) && heading >= 0 && heading < res.Log.FindIndex(l => l == "Email.eml"),
       "those lines are in the log as it is saved, before the first email's entry");

    // Without '--recursive' no folder inside is looked in, and none is spoken of.
    mail.Titles.Clear();
    var flat = Converter.Run(new[] { dir }, engine, new ConvertOptions(TimeZone: "UTC"), when.AddMinutes(1), mail);
    Ok(flat.ExitCode == 0 && mail.Titles.SequenceEqual(new[] { "In the folder itself" }) && !flat.Log.Any(l => l.Contains("passed over")), "without '--recursive' the folders inside are not looked in at all, and the log says nothing of folders passed over");

    // The fourth review's own case: the only email lies in a folder whose name merely begins 'converted to pdf'.
    string only = Path.Combine(root, "Only in a folder passed over");
    Directory.CreateDirectory(Path.Combine(only, "converted to pdf notes"));
    MakeEmail(Path.Combine(only, "converted to pdf notes", "Email.eml"), "In converted to pdf notes");
    mail.Titles.Clear();
    var nothing = Converter.Run(new[] { only }, engine, new ConvertOptions(Recursive: true, TimeZone: "UTC"), when, mail);
    string nothingLog = string.Join("\n", nothing.Log);
    Ok(nothing.ExitCode == 1 && mail.Titles.Count == 0 && nothingLog.Contains("No emails (.eml, .msg) were found.") && nothingLog.Contains("Folders inside that were passed over: 1.")
       && nothingLog.Contains("  'Only in a folder passed over\\converted to pdf notes': its name begins 'Converted to PDF', which is how this program names a folder of converted emails."),
       "where the only email lies in a folder that is passed over, it is still not converted, and the log that says no email was found now names the folder and says why it was passed over");
}

Console.WriteLine("--- the fourth review: limits that EMAIL-LIMITS.md states ---");
{
    // Style sheets are not read. A figure that a style sheet raises or lowers is an ordinary figure on the page, and runs into the figure beside it. Nothing in the log says so.
    var bySheet = Third("<style>.up { vertical-align: super } .down { vertical-align: sub }</style><p>The bond is $5<span class=\"up\">00</span> and the plan is 10<span class=\"down\">6</span>.</p>");
    Ok(bySheet.Page.Contains("The bond is $500 and the plan is 106.") && Marks(bySheet.Log).Count == 0 && !bySheet.Log.Contains("raised or lowered"),
       "a stated limit: a figure raised or lowered by a style sheet, not by its own tag or style, is drawn as an ordinary figure and runs into the one beside it, and the log says nothing of it");
    var byLength = Third("<p>The bond is $5<span style=\"vertical-align: 0.5em; font-size: 70%\">00</span> and the plan is 10<span style=\"position: relative; top: 0.4em\">6</span>.</p>");
    Ok(byLength.Page.Contains("The bond is $500 and the plan is 106.") && Marks(byLength.Log).Count == 0 && !byLength.Log.Contains("raised or lowered"),
       "a stated limit: so is a figure that an element's own style raises or lowers in another way than by 'super' or 'sub' (by a length, or by moving it)");
    // The mark for a style sheet that strikes text through goes by the style sheet alone. Which words it applies to, if any, is not worked out.
    var strikesNothing = Third("<style>.old { text-decoration: line-through }</style><p>I agree to pay $500.</p>");
    Ok(strikesNothing.Page.Contains("I agree to pay $500.") && Marks(strikesNothing.Log).Count(l => l.Contains("a style sheet in the email holds the setting that strikes text through")) == 1,
       "a stated limit: the mark for a style sheet that strikes text through is given whether or not the style sheet strikes through any words that are shown, since this program cannot tell which it applies to");

    // The comparison of two versions of a body goes by words: letters and figures, with a currency mark or a minus sign only where it stands directly before a figure.
    // Punctuation, and a mark that stands anywhere else, are left out, so two versions that differ only in those are not noted. The page shows what the HTML says.
    (string Html, string Plain)[] unnoticed = { ("I owe 500 \u20AC.", "I owe 500 \u00A3."), ("The sum is 500.", "The sum is (500)."), ("Pay $500 now.", "Pay - $500 now."), ("The rate is 50.", "The rate is 50%."), ("You agree?", "You agree.") };
    var silent = unnoticed.Select(u => Third($"<p>{u.Html}</p>", u.Plain)).ToList();
    Ok(silent.Select((got, i) => got.Page.Contains(unnoticed[i].Html) && !got.Log.Contains("do not say the same") && Marks(got.Log).Count == 0).All(ok => ok),
       "a stated limit: the comparison of an email's plain text with its HTML leaves out punctuation, and any mark that does not stand directly before a figure, so it stays silent where the two differ only in those "
       + "('500 \u20AC' and '500 \u00A3', '500' and '(500)', '$500' and '- $500', '50' and '50%', 'agree?' and 'agree.')");
    var inMessage = MsgReader.Parse(new MsgMaker().Text(0x0037, "The fence").Text(0x1000, "The sum is (500). You agree.").Bytes(0x1013, System.Text.Encoding.UTF8.GetBytes("<p>The sum is 500. You agree?</p>")).Number(0x3FDE, 65001)
        .Bytes(0x1009, MsgMaker.CompressRtf(System.Text.Encoding.ASCII.GetBytes(@"{\rtf1\ansi The sum is 500%. You agree!}"))).Build());
    Ok(inMessage.HtmlBody.Contains("The sum is 500.") && !inMessage.Notes.Any(n => n.Contains("do not say the same")), "the same holds for the bodies of an Outlook message, its rich text among them");
    var spoken = Third("<p>Pay $500 now.</p>", "Pay \u00A3500 now.");
    Ok(spoken.Page.Contains("Pay $500 now.") && Marks(spoken.Log).Count == 0
       && spoken.Log.Split('\n').Count(l => l.Contains("The message holds its body as plain text as well as HTML, and the two do not say the same.") && l.Contains("'\u00A3500'") && l.Contains("'$500'")) == 1,
       "a plain-text version that differs from the HTML in a word (here the mark before a figure) gets a note that gives the words, and the note does not carry the mark");

    // A version of the body that is neither HTML nor plain text: one written for a single mail program, or a calendar entry. It is saved as a file, and is not compared with the version drawn.
    string dir = Path.Combine(root, "another kind of body");
    Directory.CreateDirectory(dir);

    // An object that another program placed in an Outlook message is not a file. Nothing is saved of it, and the page does not list it. The log marks the file.
    File.WriteAllBytes(Path.Combine(dir, "An object.msg"), new MsgMaker().Text(0x0037, "The payments").Text(0x1000, "The payments are in the sheet.").PlacedObject("Sheet of payments").Build());
    var objectMail = new FakeMail();
    var objectRun = Converter.Run(new[] { Path.Combine(dir, "An object.msg") }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 9, 8, 0, 0), objectMail);
    string objectPage = MailLayout.Text(objectMail.Pages[^1]), objectLog = string.Join("\n", objectRun.Log);
    Ok(objectPage.Contains("The payments are in the sheet.") && objectMail.Lines(objectMail.Pages.Count - 1).Contains("Attachments: none") && !objectPage.Contains("Sheet of payments") && Directory.GetDirectories(objectRun.OutputFolder!).Length == 0
       && Marks(objectLog).Count(l => l.Contains("Attachment 'Sheet of payments'") && l.Contains("this attachment is an object placed in the email by another program, not a file. It could not be saved.")) == 1,
       "a stated limit: an object that another program placed in an Outlook message is not saved and is not listed on the page, which says 'Attachments: none'; the log names it and marks the file");

    // What a link in an Outlook message points to is never opened. Here the file linked to is there, and this test holds it so that nothing else can open it.
    string linkedTo = Path.Combine(dir, "Lease kept elsewhere.pdf");
    File.WriteAllText(linkedTo, "An invented lease.");
    File.WriteAllBytes(Path.Combine(dir, "A link.msg"), new MsgMaker().Text(0x0037, "The lease").Text(0x1000, "The lease is on the shared drive.").LinkedAttachment("Lease.pdf", linkedTo).Build());
    using (new FileStream(linkedTo, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
    {
        var linkMail = new FakeMail();
        var linkRun = Converter.Run(new[] { Path.Combine(dir, "A link.msg") }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 9, 8, 30, 0), linkMail);
        string linkLog = string.Join("\n", linkRun.Log);
        Ok(linkRun.ExitCode == 0 && linkMail.Lines(linkMail.Pages.Count - 1).Contains("Attachments (1):\n1. Lease.pdf (a linked file, not held in the message: the message holds only a link to it)")
           && Directory.GetDirectories(linkRun.OutputFolder!).Length == 0 && Marks(linkLog).Count == 1 && Marks(linkLog)[0].Contains("the email holds only a link to this attachment") && !linkLog.Contains("NOT SAVED"),
           "what an Outlook message's link points to is never opened: with the linked file there, and held so that no other program can open it, the email converts as before, names the file as linked, and saves nothing");
    }
    (string Page, string Log, string[] Saved, string Words) Another(string name, string kind, string words)
    {
        string path = Path.Combine(dir, name + ".eml");
        File.WriteAllText(path, string.Join("\r\n", "From: Alex Sample <alex.sample@example.org>", "To: sam.example@example.net", "Subject: The fence", "Date: Fri, 4 Dec 2026 09:15:00 +0800", "MIME-Version: 1.0",
            "Content-Type: multipart/alternative; boundary=\"alt\"", "", "--alt", "Content-Type: text/plain; charset=utf-8", "", "I agree to pay $500.", "--alt", $"Content-Type: {kind}; charset=utf-8", "", words,
            "--alt", "Content-Type: text/html; charset=utf-8", "", "<p>I agree to pay $500.</p>", "--alt--", ""));
        var mail = new FakeMail();
        var res = Converter.Run(new[] { path }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 9, 9, 0, 0), mail);
        var saved = Directory.GetDirectories(res.OutputFolder!, name + "*").SelectMany(Directory.GetFiles).ToArray();
        return (MailLayout.Text(mail.Pages[^1]), string.Join("\n", res.Log), saved.Select(f => Path.GetFileName(f)!).ToArray(), saved.Length == 1 ? File.ReadAllText(saved[0]) : "");
    }
    var forOneProgram = Another("For one mail program", "text/x-amp-html", "<!doctype html><html amp4email><body><p>I do not agree to pay $500.</p></body></html>");
    var calendar = Another("A calendar entry", "text/calendar", "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nSUMMARY:I do not agree to pay $500\r\nEND:VEVENT\r\nEND:VCALENDAR");
    Ok(new[] { forOneProgram, calendar }.All(got => got.Page.Contains("I agree to pay $500.") && !got.Page.Contains("do not agree") && got.Saved.SequenceEqual(new[] { "unnamed attachment" }) && got.Words.Contains("I do not agree to pay $500")
           && got.Page.Contains("Attachments (1):\n1. unnamed attachment (") && !got.Log.Contains("do not say the same") && Marks(got.Log).Count == 0),
       "a stated limit: a version of the body that is neither HTML nor plain text (one written for a single mail program, or a calendar entry) is saved with the attachments as 'unnamed attachment' and listed on the page, "
       + "and is not compared with the version drawn: where it says something else, the log does not say so"
       + $" - {string.Join(", ", forOneProgram.Saved)} / {string.Join(", ", calendar.Saved)} / {Marks(forOneProgram.Log).FirstOrDefault()}");
}

Console.WriteLine("--- the fifth review: a rich-text body that gives no words for the page ---");
{
    string dir = Path.Combine(root, "rich text without words");
    Directory.CreateDirectory(dir);
    int run = 0;
    (string Page, string Log) Msg(MsgMaker maker)
    {
        string path = Path.Combine(dir, $"Message {++run}.msg");
        File.WriteAllBytes(path, maker.Text(0x0037, "The fence").Text(0x007D, "Date: Thu, 3 Dec 2026 17:05:00 +1100\r\n").Build());
        var mail = new FakeMail();
        var res = Converter.Run(new[] { path }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 10, 9, 0, 0).AddMinutes(run), mail);
        return (mail.Pages.Count == 0 ? "" : MailLayout.Text(mail.Pages[^1]), string.Join("\n", res.Log));
    }
    byte[] Rich(string rtf) => MsgMaker.CompressRtf(System.Text.Encoding.ASCII.GetBytes(rtf));
    const string noBodyOnPage = "[The email has no body.]", noBodyInLog = "The email holds no body, so the page was drawn without one.";
    const string noWordsOnPage = "[This email's body is rich text in which this program found no words. What else it holds (a picture, a drawing, or an object) is not on this page.]";
    const string noWordsInLog = "The email's body is rich text in which no words were found, so the page was drawn without one.";
    const string noWordsMark = "CHECK THIS FILE: the email's formatted body is rich text, and this program found no words in it to put on a page. It does hold something that is not words "
        + "(a picture, a drawing, or an object that another program placed there), which this program does not draw.";
    const string pictureOnly = @"{\rtf1\ansi\deff0{\fonttbl{\f0 Arial;}}\pard{\pict\wmetafile8\picw100\pich100 0102030405060708}\par}";

    // The review's first input: the only body is rich text that holds a picture and no words.
    var picture = Msg(new MsgMaker().Bytes(0x1009, Rich(pictureOnly)));
    Ok(picture.Page.Contains(noWordsOnPage) && !picture.Page.Contains(noBodyOnPage),
       "a message whose only body is rich text holding a picture and no words is not said, on its page, to have no body: the page says that the rich text holds no words, and that what else it holds is not on the page");
    Ok(picture.Log.Contains(noWordsInLog) && !picture.Log.Contains(noBodyInLog) && !picture.Log.Contains("was drawn from the email's"), "nor in its log, whose first line says that no words were found in the rich text");
    Ok(Marks(picture.Log).Count == 1 && Marks(picture.Log)[0].Contains(noWordsMark) && Marks(picture.Log)[0].EndsWith("Open the original in Outlook to see what it shows there."),
       "and the log marks the file: the rich text holds something that is not words, which this program does not draw");

    // The second: the rich text holds only the place for an object, and the object is among the attachments.
    var placed = Msg(new MsgMaker().Bytes(0x1009, Rich(@"{\rtf1\ansi\deff0{\fonttbl{\f0 Arial;}}\pard\objattph\par}")).PlacedObject("Picture (Device Independent Bitmap)"));
    var drawing = Msg(new MsgMaker().Bytes(0x1009, Rich(@"{\rtf1\ansi\deff0{\fonttbl{\f0 Arial;}}\pard{\shp{\*\shpinst\shpleft0\shptop0\shpright900\shpbottom900{\sp{\sn shapeType}{\sv 1}}}}\par}")));
    var held = Msg(new MsgMaker().Bytes(0x1009, Rich(@"{\rtf1\ansi\deff0{\fonttbl{\f0 Arial;}}\pard{\object\objemb{\*\objclass Invented.Sheet.1}{\*\objdata 0102030405060708}}\par}")));
    Ok(new[] { placed, drawing, held }.All(got => got.Page.Contains(noWordsOnPage) && !got.Page.Contains(noBodyOnPage) && got.Log.Contains(noWordsInLog) && !got.Log.Contains(noBodyInLog) && Marks(got.Log).Count(l => l.Contains(noWordsMark)) == 1)
       && Marks(placed.Log).Count == 2 && Marks(drawing.Log).Count == 1,
       "the same where the rich text holds only the place of an object that is among the attachments, only a drawing, or only an object of its own");

    // The third: an HTML body of nothing but spaces and a line break, and rich text that holds words. The words were not on the page, which said the email had no body.
    var blankHtml = Msg(new MsgMaker().Bytes(0x1013, System.Text.Encoding.UTF8.GetBytes("  \r\n ")).Number(0x3FDE, 65001).Bytes(0x1009, Rich(@"{\rtf1\ansi The bond was lodged on {\b Tuesday}.}")));
    Ok(blankHtml.Page.Contains("The bond was lodged on Tuesday.") && !blankHtml.Page.Contains(noBodyOnPage) && !blankHtml.Log.Contains(noBodyInLog) && !blankHtml.Log.Contains("do not say the same")
       && blankHtml.Log.Contains("The page was drawn from the words of the email's rich-text body, set out as plain text. The file's HTML body holds no words, and the file holds no plain-text body.")
       && Marks(blankHtml.Log).Count == 1 && Marks(blankHtml.Log)[0].Contains("the email's formatted body is rich text, which this program does not draw"),
       "an HTML body that holds nothing but spaces is no body to draw: the words of the rich text beside it are on the page, the log says where they came from, and the file is marked as any drawn from rich text is");

    // The fourth: rich text that cannot be unpacked, and no other body. The mark said that only the plain-text body was shown, and there is none.
    var damaged = Msg(new MsgMaker().Bytes(0x1009, new byte[30]));
    Ok(damaged.Page.Contains("[This email's body is rich text that this program could not read. It is not on this page.]") && !damaged.Page.Contains(noBodyOnPage)
       && damaged.Log.Contains("No body could be read, so the page was drawn without one.") && !damaged.Log.Contains(noBodyInLog) && !damaged.Log.Contains("only the plain-text body is shown")
       && Marks(damaged.Log).Count == 1 && Marks(damaged.Log)[0].Contains("CHECK THIS FILE: the formatted body is not packed in a way this program knows, and the file holds no plain-text body, so none of the email's body is on the page."),
       "rich text that cannot be unpacked, with no other body beside it, is not called 'no body' either, and its mark no longer speaks of a plain-text body that the file has not got");
    var damagedWithPlain = Msg(new MsgMaker().Text(0x1000, "Plain words survive.").Bytes(0x1009, new byte[30]));
    Ok(damagedWithPlain.Page.Contains("Plain words survive.") && damagedWithPlain.Log.Contains("The page was drawn from the email's plain-text body.")
       && Marks(damagedWithPlain.Log).Count == 1 && Marks(damagedWithPlain.Log)[0].Contains("the formatted body is not packed in a way this program knows, so only the plain-text body is shown."),
       "where there is a plain-text body beside rich text that cannot be unpacked, the page is drawn from it and the mark says so, as before");

    // Rich text with a picture and no words, beside a plain-text body: the page is drawn from the plain text, and the file is marked for what the rich text holds.
    var pictureAndPlain = Msg(new MsgMaker().Text(0x1000, "The plan is in the picture.").Bytes(0x1009, Rich(pictureOnly)));
    Ok(pictureAndPlain.Page.Contains("The plan is in the picture.") && pictureAndPlain.Log.Contains("The page was drawn from the email's plain-text body.")
       && Marks(pictureAndPlain.Log).Count(l => l.Contains(noWordsMark) && l.Contains("The page was drawn from the email's plain-text body.")) == 1,
       "where such rich text has a plain-text body beside it, the page is drawn from the plain text, and the file is marked for what the rich text holds and the page does not show");

    // What must stay as it is, unmarked: a message with truly no body. Rich text that holds no words and nothing else is an empty body, as a blank one is.
    var none = Msg(new MsgMaker());
    var empty = Msg(new MsgMaker().Bytes(0x1009, Rich(@"{\rtf1\ansi\deff0{\fonttbl{\f0 Arial;}}{\colortbl;\red0\green0\blue0;}{\*\generator Invented 1.0;}\pard\plain\f0\fs20\par}")));
    var blankOnly = Msg(new MsgMaker().Bytes(0x1013, System.Text.Encoding.UTF8.GetBytes("  \r\n ")).Number(0x3FDE, 65001));
    Ok(new[] { none, empty, blankOnly }.All(got => got.Page.Contains(noBodyOnPage) && got.Log.Contains(noBodyInLog) && Marks(got.Log).Count == 0),
       "a message with truly no body stays as it was, unmarked: one with no body at all, one whose rich text holds no words and nothing else, and one whose HTML is blank with nothing beside it");

    // And rich text that holds words is as it was.
    var words = Msg(new MsgMaker().Bytes(0x1009, Rich(@"{\rtf1\ansi The bond was lodged on Tuesday.{\pict\wmetafile8\picw100\pich100 0102030405060708}}")));
    Ok(words.Page.Contains("The bond was lodged on Tuesday.") && words.Log.Contains("The page was drawn from the words of the email's rich-text body, set out as plain text. The file holds no HTML body and no plain-text body.")
       && Marks(words.Log).Count == 1 && Marks(words.Log)[0].Contains("the email's formatted body is rich text, which this program does not draw") && !words.Log.Contains("found no words"),
       "rich text that holds words, with a picture or without, is drawn from its words and marked as before");

    // A message marked as signed whose rich text holds only a picture: what the page says in the body's place is what is said of a signed message.
    var signedToo = Msg(new MsgMaker().Text(0x001A, "IPM.Note.SMIME.MultipartSigned").Bytes(0x1009, Rich(pictureOnly)));
    Ok(signedToo.Page.Contains(Secured.InsideSignatureOnPage) && !signedToo.Page.Contains(noBodyOnPage) && signedToo.Log.Contains("No body could be read, so the page was drawn without one.") && !signedToo.Log.Contains(noWordsInLog)
       && Marks(signedToo.Log).Count(l => l.Contains("held inside its digital signature")) == 1,
       "where such a message is also marked as signed, the page and the first line of the log say what is said of a signed message, and neither says that it has no body");
}

Console.WriteLine("--- the fifth review: 'saved with the attachments' is said only of a part that was saved ---");
{
    string dir = Path.Combine(root, "saved or not");
    Directory.CreateDirectory(dir);
    int run = 0;
    string[] top = { "From: Alex Sample <alex.sample@example.org>", "To: Example Property Agents <office@example.net>", "Subject: The bond", "Date: Fri, 4 Dec 2026 09:15:00 +1100", "MIME-Version: 1.0" };
    (string Page, string Log, string[] Saved) Run(string path, string? takeAway = null)
    {
        var mail = new FakeMail();
        string workRoot = Path.Combine(dir, $"work {run}");
        // A file taken away once it has been saved and before it is put beside the PDF, as security software can take one.
        if (takeAway != null) mail.BeforeDrawing = _ => { foreach (string file in Directory.GetFiles(workRoot, takeAway, SearchOption.AllDirectories)) File.Delete(file); };
        var res = Converter.Run(new[] { path }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC", WorkRoot: workRoot), new DateTime(2026, 12, 11, 9, 0, 0).AddMinutes(run), mail);
        var saved = res.OutputFolder == null ? Array.Empty<string>() : Directory.GetDirectories(res.OutputFolder).SelectMany(Directory.GetFiles).Select(f => Path.GetFileName(f)!).OrderBy(f => f, StringComparer.Ordinal).ToArray();
        return (mail.Pages.Count == 0 ? "" : MailLayout.Text(mail.Pages[^1]), string.Join("\n", res.Log), saved);
    }
    (string Page, string Log, string[] Saved) Eml(string[] lines, string? takeAway = null)
    {
        string path = Path.Combine(dir, $"Email {++run}.eml");
        File.WriteAllText(path, string.Join("\r\n", top.Concat(lines)) + "\r\n");
        return Run(path, takeAway);
    }
    (string Page, string Log, string[] Saved) Msg(MsgMaker maker)
    {
        string path = Path.Combine(dir, $"Message {++run}.msg");
        File.WriteAllBytes(path, maker.Text(0x0037, "The bond").Text(0x007D, "Date: Thu, 3 Dec 2026 17:05:00 +1100\r\n").Build());
        return Run(path);
    }
    const string isSaved = "is saved with the attachments", notSaved = "was not saved: a note here says why.", cannotTell = "This program cannot tell which part of the file holds";
    string statement = Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes("An invented statement."));
    string signature = Convert.ToBase64String(Enumerable.Range(0, 40).Select(i => (byte)(i * 5 + 1)).ToArray());
    string[] Signed(string signatureBytes) => new[]
    {
        "Content-Type: multipart/signed; protocol=\"application/pkcs7-signature\"; micalg=sha-256; boundary=\"sig\"", "", "--sig", "Content-Type: multipart/mixed; boundary=\"mix\"", "",
        "--mix", "Content-Type: text/plain; charset=utf-8", "", "The statement is attached.", "--mix", "Content-Type: application/pdf; name=\"Statement.pdf\"", "Content-Disposition: attachment; filename=\"Statement.pdf\"",
        "Content-Transfer-Encoding: base64", "", statement, "--mix--", "--sig", "Content-Type: application/pkcs7-signature; name=\"smime.p7s\"", "Content-Disposition: attachment; filename=\"smime.p7s\"",
        "Content-Transfer-Encoding: base64", "", signatureBytes, "--sig--",
    };
    string[] Encrypted(string encryptedBytes) => new[]
    {
        "Content-Type: multipart/encrypted; protocol=\"application/pgp-encrypted\"; boundary=\"enc\"", "", "--enc", "Content-Type: application/pgp-encrypted", "", "Version: 1", "--enc",
        "Content-Type: application/octet-stream; name=\"encrypted.asc\"", "Content-Disposition: inline; filename=\"encrypted.asc\"", "", encryptedBytes, "--enc--",
    };

    // The review's first input: a signed email whose signature part is empty, with another attachment. What was saved is the other attachment.
    var emptySignature = Eml(Signed(""));
    Ok(emptySignature.Saved.SequenceEqual(new[] { "Statement.pdf" }) && !emptySignature.Log.Contains(isSaved)
       && emptySignature.Log.Contains("The email carries a digital signature (S/MIME), which was not checked. The part that holds it " + notSaved)
       && Marks(emptySignature.Log).Count(l => l.Contains("the attachment 'smime.p7s' is empty, so there was nothing to save")) == 1,
       "a signed email whose signature part is empty, and which has another attachment, is not said to have the signature 'saved with the attachments': the log says that the part was not saved, and a mark says why");

    // The second: an email encrypted by OpenPGP whose encrypted part is empty. What was saved is the short part that says how the rest is encrypted.
    var emptyEncrypted = Eml(Encrypted(""));
    Ok(emptyEncrypted.Saved.SequenceEqual(new[] { "unnamed attachment" }) && !emptyEncrypted.Log.Contains(isSaved)
       && Marks(emptyEncrypted.Log).Count(l => l.Contains("the email is encrypted (OpenPGP), and its contents could not be read") && l.Contains("What is encrypted " + notSaved) && l.Contains("To read it, open the original email in a mail program that holds its key.")) == 1
       && Marks(emptyEncrypted.Log).Count(l => l.Contains("the attachment 'encrypted.asc' is empty")) == 1,
       "an encrypted email whose encrypted part is empty is not said to have what is encrypted 'saved with the attachments, still encrypted', though another part of it was saved");

    // The third: an Outlook message marked as signed, with a body, no part that holds a signature, and one ordinary attachment.
    var noSignaturePart = Msg(new MsgMaker().Text(0x001A, "IPM.Note.SMIME.MultipartSigned").Text(0x1000, "The notes are attached.").Attachment("notes.txt", System.Text.Encoding.ASCII.GetBytes("Invented notes."), "text/plain"));
    Ok(noSignaturePart.Saved.SequenceEqual(new[] { "notes.txt" }) && !noSignaturePart.Log.Contains(isSaved) && Marks(noSignaturePart.Log).Count == 0
       && noSignaturePart.Log.Contains($"The email carries a digital signature (S/MIME), which was not checked. {cannotTell} it, if any does."),
       "an Outlook message marked as signed, whose one attachment is an ordinary file, is not said to have the part that holds its signature saved: the log says that it cannot tell which part holds it, if any does");
    var noContentsPart = Msg(new MsgMaker().Text(0x001A, "IPM.Note.SMIME").Attachment("notes.txt", System.Text.Encoding.ASCII.GetBytes("Invented notes."), "text/plain"));
    Ok(noContentsPart.Saved.SequenceEqual(new[] { "notes.txt" }) && !noContentsPart.Log.Contains(isSaved)
       && Marks(noContentsPart.Log).Count(l => l.Contains("held in a form this program does not read") && l.Contains($"{cannotTell} them, if any does. To read the email, open the original in a mail program.")) == 1,
       "the same for a message with Outlook's other such mark and no body: its ordinary attachment is not called 'the part that holds them'");

    // In fact saved: a signature part that holds bytes and is taken away before it reaches its place was not saved either.
    var takenAway = Eml(Signed(signature), takeAway: "smime.p7s");
    Ok(takenAway.Saved.SequenceEqual(new[] { "Statement.pdf" }) && !takenAway.Log.Contains(isSaved) && takenAway.Log.Contains("which was not checked. The part that holds it " + notSaved)
       && Marks(takenAway.Log).Count(l => l.Contains("were saved and were then gone") && l.Contains("'smime.p7s'")) == 1,
       "a signature part that was saved and then taken away before it could be put beside the PDF is not said to be saved with the attachments: the sentence goes by what was in fact put there");

    // Two encrypted parts, of which one is empty.
    byte[] enveloped = new byte[] { 0x30, 0x80, 0x06, 0x09, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x07, 0x03, 0xA0, 0x80, 0x30, 0x80, 0x02, 0x01, 0x00 }.Concat(Enumerable.Range(0, 60).Select(i => (byte)(i * 7 + 3))).ToArray();
    var oneOfTwo = Eml(new[]
    {
        "Content-Type: multipart/mixed; boundary=\"mix\"", "", "--mix", "Content-Type: text/plain; charset=utf-8", "", "Two parts follow.", "--mix",
        "Content-Type: application/pkcs7-mime; smime-type=enveloped-data; name=\"smime.p7m\"", "Content-Disposition: attachment; filename=\"smime.p7m\"", "Content-Transfer-Encoding: base64", "", Convert.ToBase64String(enveloped), "--mix",
        "Content-Type: application/pkcs7-mime; smime-type=enveloped-data", "Content-Transfer-Encoding: base64", "", "", "--mix--",
    });
    Ok(oneOfTwo.Saved.SequenceEqual(new[] { "smime.p7m" })
       && Marks(oneOfTwo.Log).Count(l => l.Contains("part of the email is encrypted") && l.Contains("Of the 2 parts concerned, 1 was saved with the attachments, still encrypted, and a note here says why the other was not.")) == 1,
       "where one of two encrypted parts was saved and the other is empty, the log says that one of the two was saved");

    // What was true before is said as before.
    var signedWhole = Eml(Signed(signature));
    var encryptedWhole = Eml(Encrypted("-----BEGIN PGP MESSAGE-----\r\n\r\naW52ZW50ZWQ=\r\n-----END PGP MESSAGE-----"));
    var outlookWhole = Msg(new MsgMaker().Text(0x001A, "IPM.Note.SMIME.MultipartSigned").Text(0x1000, "The bond was lodged on Tuesday.")
        .Attachment("smime.p7s", Enumerable.Range(0, 40).Select(i => (byte)(i * 5 + 1)).ToArray(), "application/pkcs7-signature"));
    Ok(signedWhole.Saved.SequenceEqual(new[] { "Statement.pdf", "smime.p7s" }) && signedWhole.Log.Contains("The email carries a digital signature (S/MIME), which was not checked. The part that holds it is saved with the attachments.")
       && encryptedWhole.Saved.Contains("encrypted.asc") && Marks(encryptedWhole.Log).Count(l => l.Contains("What is encrypted is saved with the attachments, still encrypted.")) == 1
       && outlookWhole.Saved.SequenceEqual(new[] { "smime.p7s" }) && outlookWhole.Log.Contains("The email carries a digital signature (S/MIME), which was not checked. The part that holds it is saved with the attachments."),
       "where the part spoken of was saved, the log says so as before: a signed email with its signature, an encrypted one with what is encrypted, and an Outlook message with a part named as its signature");
    var aloneAndEmpty = Eml(new[] { "Content-Type: multipart/signed; protocol=\"application/pkcs7-signature\"; boundary=\"sig\"", "", "--sig", "Content-Type: text/plain; charset=utf-8", "", "The bond was lodged on Tuesday.",
        "--sig", "Content-Type: application/pkcs7-signature; name=\"smime.p7s\"", "Content-Transfer-Encoding: base64", "", "", "--sig--" });
    Ok(aloneAndEmpty.Saved.Length == 0 && aloneAndEmpty.Log.Contains("which was not checked. The file holds no part that could be saved, so nothing was saved with it.") && !aloneAndEmpty.Log.Contains(isSaved),
       "and where the file holds nothing at all that could be saved, the log says that, as before");
}

Console.WriteLine("--- the fifth review: 'vertical-align' is read on an element within a line, and not on a block ---");
{
    // The review's input. On a paragraph, a block, a heading, or a table's cell the setting raises and lowers nothing, and the page had '^' or '_' before the words of each.
    var blocks = Third("<p style=\"vertical-align:super\">2024 report</p><div style=\"vertical-align:sub\">100 items</div>"
        + "<table border=\"1\"><tr><td style=\"vertical-align:super\">300</td><td style=\"vertical-align:sub\">400</td></tr></table><h2 style=\"vertical-align:super\">7 points</h2>");
    Ok(new[] { "2024 report", "100 items", "300", "400", "7 points" }.All(blocks.Page.Contains) && !new[] { "^2024", "_100", "^300", "_400", "^7" }.Any(blocks.Page.Contains),
       "'vertical-align: super' or 'sub' on a paragraph, a block, a heading, or a table's cell puts no '^' or '_' before its words: the setting does nothing there");
    Ok(!blocks.Log.Contains("raised or lowered") && Marks(blocks.Log).Count == 0, "and the log has no note of raised or lowered text for it");
    var more = Third("<ul><li style=\"vertical-align:super\">5 apples</li></ul><ol><li style=\"vertical-align:sub\">12 steps</li></ol><blockquote style=\"vertical-align:super\">I agree to pay $500.</blockquote>"
        + "<pre style=\"vertical-align:sub\">Total 700</pre><table style=\"vertical-align:super\"><tr style=\"vertical-align:sub\"><th style=\"vertical-align:super\">2026</th></tr></table>"
        + "<dl><dt style=\"vertical-align:super\">Clause 4</dt><dd style=\"vertical-align:sub\">Pay $90</dd></dl><center style=\"vertical-align:super\">Notice 8</center>");
    Ok(new[] { "5 apples", "12 steps", "I agree to pay $500.", "Total 700", "2026", "Clause 4", "Pay $90", "Notice 8" }.All(more.Page.Contains) && !more.Page.Contains('^')
       && !new[] { "_12", "_Total", "_Pay", "_2026" }.Any(more.Page.Contains) && !more.Log.Contains("raised or lowered"),
       "the same for a list's item, a quotation, text set as typed, a table and its row and heading cell, a term and its meaning, and a centred block");
    var whole = Third("<html><body style=\"vertical-align:super\"><p>The fee is $5.</p><p>Due on the 1st.</p></body></html>");
    Ok(whole.Page.Contains("The fee is $5.") && whole.Page.Contains("Due on the 1st.") && !whole.Page.Contains('^') && !whole.Log.Contains("raised or lowered"), "and for the body of the email as a whole");

    // What lies inside such a block is not raised by it either: figures in bold after a figure run on as they did.
    var inside = Third("<p style=\"vertical-align:super\">The fee is $5<b>00</b> and 10<i>6</i> units.</p>");
    Ok(inside.Page.Contains("The fee is $500 and 106 units.") && !inside.Log.Contains("raised or lowered"), "words inside such a block are not raised or lowered by it: they are written as they were before the setting was read at all");

    // On an element within a line the setting is read as before, whatever block it lies in.
    var within = Third("<p style=\"vertical-align:sub\">The fee is $5<span style=\"vertical-align:super\">00</span> and the dose is 10<font style=\"vertical-align:sub\">6</font> units.</p>"
        + "<table border=\"1\"><tr><td style=\"vertical-align:super\">Area: 40 m<span style=\"vertical-align:super\">2</span></td></tr></table><ul><li>H<a style=\"vertical-align:sub\">2</a>O</li></ul>");
    Ok(within.Page.Contains("The fee is $5^00 and the dose is 10_6 units.") && within.Page.Contains("Area: 40 m^2") && within.Page.Contains("H_2O") && within.Log.Contains("4 piece(s) of raised or lowered text hold figures"),
       "on an element within a line ('span', 'font', 'a') the setting is read as before, in a paragraph, a table's cell, and a list's item, with the note that counts each");
    var tags = Third("<div><sup>1</sup> First note. Area 40 m<sup>2</sup>, and H<sub>2</sub>O.</div>");
    Ok(tags.Page.Contains("^1 First note. Area 40 m^2, and H_2O."), "and the 'sup' and 'sub' elements are read as they always were");
}

Console.WriteLine("--- the fifth review: four lines of the README and of EMAIL-LIMITS.md, as the program does it ---");
{
    string dir = Path.Combine(root, "four lines of the documents");
    Directory.CreateDirectory(dir);

    // The depth at which the note starts. An element is read where it lies inside no more than 400 others, so 401 are read, one inside another, and the 402nd is the first passed over.
    string Times(string s, int n) => string.Concat(Enumerable.Repeat(s, n));
    const string hides = "I do <span style=\"display:none\">not</span> agree.";
    var the401st = Third(Times("<div>", 400) + hides + Times("</div>", 400));
    var the402nd = Third(Times("<div>", 401) + hides + Times("</div>", 401));
    Ok(the401st.Page.Contains("I do agree.") && !the401st.Log.Contains("elements open at once") && Marks(the401st.Log).Count == 0,
       "HTML is read to a depth of 401 elements, one inside another: an element that hides a word, and lies inside 400 others, is read as hiding it, and the log says nothing of depth");
    Ok(the402nd.Page.Contains("I do not agree.") && Marks(the402nd.Log).Count(l => l.Contains("more than 400 elements open at once") && l.Contains("1 element(s)")) == 1,
       "the first element passed over is the 402nd: the same element inside 401 others is read for its words alone, the hidden word is on the page, and the log marks the file and counts one element");

    // Punctuation inside a word or a figure. A point, a comma, or an apostrophe between two letters or figures is part of the word, so two versions that differ in one are told apart.
    (string Html, string Plain, string Word)[] told = { ("The sum is 5,000 in all.", "The sum is 5000 in all.", "5000"), ("The rate is 1.5 in all.", "The rate is 15 in all.", "15"), ("It is the tenant's fence.", "It is the tenants fence.", "tenants") };
    var noted = told.Select(t => Third($"<p>{t.Html}</p>", t.Plain)).ToList();
    Ok(noted.Select((got, i) => got.Page.Contains(told[i].Html) && Marks(got.Log).Count == 0
           && got.Log.Split('\n').Count(l => l.Contains("The message holds its body as plain text as well as HTML, and the two do not say the same.") && l.Contains($"'{told[i].Word}'")) == 1).All(ok => ok),
       "the comparison of two versions of a body keeps a point, a comma, or an apostrophe that stands between two letters or figures: '5,000' is told from '5000', '1.5' from '15', and 'tenant's' from 'tenants', each with a note that gives the word");
    var atTheEdge = Third("<p>Pay 5,000, then 1.5. It is the tenant's.</p>", "Pay 5,000 then 1.5 - it is the tenant's");
    Ok(atTheEdge.Page.Contains("Pay 5,000, then 1.5. It is the tenant's.") && !atTheEdge.Log.Contains("do not say the same") && Marks(atTheEdge.Log).Count == 0,
       "a point or a comma that stands after a word or a figure, not inside one, is left out as other punctuation is: two versions that differ only in those are not noted");

    // A version of the body that is neither HTML nor plain text, where the email gives it a name: it is saved, and listed on the page, under that name.
    (string Page, string Log, string[] Saved) Calendar(string file, string named)
    {
        string path = Path.Combine(dir, file + ".eml");
        File.WriteAllText(path, string.Join("\r\n", "From: Alex Sample <alex.sample@example.org>", "To: sam.example@example.net", "Subject: The inspection", "Date: Fri, 4 Dec 2026 09:15:00 +0800", "MIME-Version: 1.0",
            "Content-Type: multipart/alternative; boundary=\"alt\"", "", "--alt", "Content-Type: text/plain; charset=utf-8", "", "The inspection is on Monday.", "--alt", "Content-Type: text/html; charset=utf-8", "", "<p>The inspection is on Monday.</p>",
            "--alt", $"Content-Type: text/calendar; charset=utf-8; method=REQUEST{named}", "", "BEGIN:VCALENDAR\r\nBEGIN:VEVENT\r\nSUMMARY:Inspection\r\nEND:VEVENT\r\nEND:VCALENDAR", "--alt--", ""));
        var mail = new FakeMail();
        var res = Converter.Run(new[] { path }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 12, 9, 0, 0), mail);
        return (MailLayout.Text(mail.Pages[^1]), string.Join("\n", res.Log), Directory.GetDirectories(res.OutputFolder!, file + "*").SelectMany(Directory.GetFiles).Select(f => Path.GetFileName(f)!).ToArray());
    }
    var namedPart = Calendar("A named calendar entry", "; name=\"invite.ics\"");
    var unnamedPart = Calendar("A calendar entry without a name", "");
    Ok(namedPart.Page.Contains("The inspection is on Monday.") && namedPart.Saved.SequenceEqual(new[] { "invite.ics" }) && namedPart.Page.Contains("Attachments (1):\n1. invite.ics (") && !namedPart.Page.Contains("unnamed attachment")
       && Marks(namedPart.Log).Count == 0,
       "a calendar entry among the versions of an email's body, where the email gives it a name ('invite.ics'), is saved with the attachments and listed on the page under that name");
    Ok(unnamedPart.Saved.SequenceEqual(new[] { "unnamed attachment" }) && unnamedPart.Page.Contains("Attachments (1):\n1. unnamed attachment ("), "and where the email gives it no name, it is saved and listed as 'unnamed attachment'");

    // '--recursive' where every email lies in a folder that is passed over: no email is found, the folders are named on the screen, and no log file is written.
    string only = Path.Combine(dir, "Letters of the matter");
    foreach (string folder in new[] { "Converted to PDF 2026-12-01 0900", "Output old" })
    {
        Directory.CreateDirectory(Path.Combine(only, folder));
        MakeEmail(Path.Combine(only, folder, "Email.eml"), "In " + folder);
    }
    string[] Everything() => Directory.GetFileSystemEntries(only, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal).ToArray();
    var before = Everything();
    var screen = new StringWriter();
    string? opened = null;
    var drawn = new FakeMail();
    int code = Cli.Run(new[] { "convert", only, "--recursive" }, new FakeEngine(), screen, f => opened = f, null, drawn);
    string shown = screen.ToString();
    Ok(code == 1 && drawn.Pages.Count == 0 && shown.Contains("No emails (.eml, .msg) were found. Nothing was converted.") && shown.Contains("Folders inside that were passed over: 2.")
       && shown.Contains("'Letters of the matter\\Converted to PDF 2026-12-01 0900': its name begins 'Converted to PDF'") && shown.Contains("'Letters of the matter\\Output old': its name begins 'Output '"),
       "where every email lies in a folder that '--recursive' passes over, no email is found and nothing is converted, and the folders are named on the screen, each with why it was passed over");
    Ok(Everything().SequenceEqual(before) && opened == null && !shown.Contains("This log is saved as") && !shown.Contains("Output folder:")
       && Converter.Run(new[] { only }, new FakeEngine(), new ConvertOptions(Recursive: true, TimeZone: "UTC"), new DateTime(2026, 12, 12, 9, 30, 0), new FakeMail()) is { ExitCode: 1, OutputFolder: null, LogFile: null },
       "and no log file is written: nothing at all is made in the folder, and the screen names no saved log");

    // Rich text: its pictures are not drawn. Where it holds words, the page has the words and no picture.
    File.WriteAllBytes(Path.Combine(dir, "Rich text with a picture.msg"), new MsgMaker().Text(0x0037, "The plan").Text(0x007D, "Date: Thu, 3 Dec 2026 17:05:00 +1100\r\n")
        .Bytes(0x1009, MsgMaker.CompressRtf(System.Text.Encoding.ASCII.GetBytes(@"{\rtf1\ansi The plan is below.\par{\pict\pngblip\picw100\pich100 89504E470D0A1A0A}}"))).Build());
    var rich = new FakeMail();
    var richRun = Converter.Run(new[] { Path.Combine(dir, "Rich text with a picture.msg") }, new FakeEngine(), new ConvertOptions(TimeZone: "UTC"), new DateTime(2026, 12, 12, 10, 0, 0), rich);
    Ok(richRun.ExitCode == 0 && MailLayout.Text(rich.Pages[^1]).Contains("The plan is below.") && !rich.Pages[^1].OfType<MailPicture>().Any() && rich.Offered.Count == 0
       && Marks(string.Join("\n", richRun.Log)).Count(l => l.Contains("any pictures or tables in it are not shown")) == 1,
       "a stated limit: a picture in the rich text of an Outlook message is not drawn; the page has the words of the rich text, and the log marks the file and says that pictures in it are not shown");
}

Console.WriteLine("--- emoji ---");
{
    const string smile = "\U0001F600", thumb = "\U0001F44D", tone = "\U0001F3FD", man = "\U0001F468", woman = "\U0001F469", girl = "\U0001F467", melting = "\U0001FAE0", joiner = "\u200D";
    string family = man + joiner + woman + joiner + girl, flag = "\U0001F1E6\U0001F1FA";
    Ok(MailHtml.Clean("a" + joiner + "b " + family + " \u2764\uFE0F" + joiner + "\U0001F525 x" + joiner + smile) == "ab " + family + " \u2764" + joiner + "\U0001F525 x" + smile,
       "the mark that joins emoji is kept only where it joins two, so that they can be named; anywhere else it is removed with the other characters that have no shape");
    var seen = MailSymbols.Joined($"{smile}{smile} {thumb}{tone} then {family}, {flag}, 1\u20E3 and {thumb}{tone} again {thumb} {smile}");
    Ok(seen.SequenceEqual(new[] { thumb + tone, family, flag, "1\u20E3" }) && MailSymbols.Joined($"Plain {smile} {thumb} \u2600 words").Count == 0,
       "emoji made of several joined together (a skin tone, a family, a flag, a figure in a key) are found, each once; an emoji by itself is not among them");
    Ok(MailSymbols.List(new[] { thumb + tone, family }) == $"'{thumb}{tone}' (U+1F44D U+1F3FD), '{family}' (U+1F468 U+200D U+1F469 U+200D U+1F467)"
       && MailSymbols.List(Enumerable.Repeat(smile, 25).ToList(), 20).EndsWith(", and 5 more"),
       "characters are named for the log with their Unicode numbers, and a long list is cut short with a count of the rest");
    Ok(MailSymbols.Whole("Half \uD83D here, whole " + smile + ", other half \uDE00.") == "Half \uFFFD here, whole " + smile + ", other half \uFFFD." && ReferenceEquals(MailSymbols.Whole("plain"), "plain"),
       "half an emoji left by itself is replaced before the log is written, and a whole one is left alone");

    var zone = MailTime.Resolve("UTC");
    MailLayout.Page PageOf(string text, Func<int, bool>? canWrite) => MailLayout.Build(new Mail { Subject = "Thanks " + thumb }, zone, Array.Empty<MailAttachment>(), Array.Empty<string>(), MailHtml.FromText(text), false, null, canWrite);
    var drawn = PageOf($"See you then {smile} \u2600", _ => true);
    var asRead = MailLayout.Text(drawn.Blocks).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).ToList();
    Ok(drawn.Notes.Count == 1 && !drawn.Notes[0].StartsWith("CHECK THIS FILE") && MailLayout.Check(drawn.Blocks, asRead).Passed,
       "where every emoji can be drawn the text check passes and nothing is marked to be checked");
    var joinedPage = PageOf($"Done {thumb}{tone} and {family}", _ => true);
    Ok(joinedPage.Notes.Count(n => n.StartsWith("CHECK THIS FILE")) == 1 && joinedPage.Notes[0].Contains("does not join them") && joinedPage.Notes[0].Contains($"'{thumb}{tone}' (U+1F44D U+1F3FD), '{family}' (U+1F468 U+200D U+1F469 U+200D U+1F467)")
       && MailLayout.Check(joinedPage.Blocks, MailLayout.Text(joinedPage.Blocks).Replace(joiner, "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).Passed,
       "joined emoji are marked 'CHECK THIS FILE' and named; their parts, drawn side by side without the joining mark, still pass the text check");
    var missing = PageOf($"Too hot {melting} today {melting} {smile}", c => c != 0x1FAE0);
    var lost = MailLayout.Check(missing.Blocks, MailLayout.Text(missing.Blocks).Replace(melting, "\uFFFD").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    Ok(missing.Notes.Count(n => n.StartsWith("CHECK THIS FILE")) == 1 && missing.Notes[0].Contains("no font this program uses on this computer has a shape") && missing.Notes[0].EndsWith($"Check them against the original: '{melting}' (U+1FAE0).")
       && !lost.Passed && !lost.Problem.Any(c => char.IsSurrogate(c) && MailSymbols.Whole(lost.Problem) != lost.Problem),
       "a character no font can draw is named in the log, once, and the text check fails without cutting an emoji in half in its message");
    var allGone = PageOf(smile, _ => false);
    Ok(allGone.Notes.Count == 1 && allGone.Notes[0].StartsWith("CHECK THIS FILE: no font") && PageOf("No emoji at all.", _ => true).Notes.Count == 1 && PageOf("No emoji at all.", _ => true).Notes[0].StartsWith("The email has emoji"),
       "the note that emoji are drawn in one colour is given only for emoji that are drawn (here, the one in the subject)");
    var fromHtml = MailHtml.FromHtml($"<p>Family {man}&zwj;{woman}&#x200D;{girl} and a&zwj;b</p>", Array.Empty<MailAttachment>());
    Ok(MailLayout.Text(fromHtml.Blocks).Trim() == $"Family {family} and ab", "the joining mark written in HTML's own spelling is treated the same way");

    string dir = Path.Combine(root, "emails with emoji");
    Directory.CreateDirectory(dir);
    File.WriteAllText(Path.Combine(dir, "Thanks.eml"), string.Join("\r\n", "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: Thanks", "Date: Fri, 4 Dec 2026 09:15:00 +0800",
        "MIME-Version: 1.0", "Content-Type: text/plain; charset=utf-8", "Content-Transfer-Encoding: 8bit", "", $"All fixed {smile} {thumb}{tone} {melting}", ""), new System.Text.UTF8Encoding(false));
    var when = new DateTime(2026, 12, 4, 10, 0, 0);
    var engine = new FakeEngine();
    string okLog = string.Join("\n", Converter.Run(new[] { dir }, engine, new ConvertOptions(TimeZone: "UTC"), when, new FakeMail()).Log);
    string noFontLog = string.Join("\n", Converter.Run(new[] { dir }, engine, new ConvertOptions(TimeZone: "UTC"), when.AddMinutes(1), new FakeMail { NoShapeFor = { 0x1FAE0 } }).Log);
    Ok(okLog.Contains("Text check: all") && okLog.Contains($"Check them against the original: '{thumb}{tone}' (U+1F44D U+1F3FD).") && !okLog.Contains("no font") && okLog.Contains("The email has emoji.")
       && noFontLog.Contains($"so each is drawn as an empty box or not at all. Check them against the original: '{melting}' (U+1FAE0)."),
       "a whole conversion: the log names the joined emoji and, on a computer with no font for one, the character that could not be drawn");
}
Console.WriteLine("--- the log of a run in which a file fails part-way ---");
{
    string dir = Path.Combine(root, "a run with a failure");
    Directory.CreateDirectory(dir);
    File.WriteAllText(Path.Combine(dir, "1 Sound.eml"), string.Join("\r\n",
        "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: The gate is fixed", "Date: Fri, 4 Dec 2026 09:15:00 +0800", "MIME-Version: 1.0",
        "Content-Type: text/plain; charset=utf-8", "", "The gate now closes.", ""));
    File.WriteAllText(Path.Combine(dir, "2 Faulty.eml"), string.Join("\r\n",
        "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: A quote for the fence", "Date: Fri, 4 Dec 2026 10:15:00 +0800", "MIME-Version: 1.0",
        "Content-Type: multipart/mixed; boundary=\"mix\"", "", "--mix", "Content-Type: text/plain; charset=utf-8", "", "The quote is attached.", "--mix",
        "Content-Type: text/plain; name=quote.txt", "Content-Disposition: attachment; filename=quote.txt", "", "An invented quote.", "--mix--", ""));
    MakeLetter(Path.Combine(dir, "3 Letter.docx"));
    File.WriteAllBytes(Path.Combine(dir, "4 Damaged.msg"), new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 });
    Directory.CreateDirectory(Path.Combine(root, "nothing to convert"));
    File.WriteAllText(Path.Combine(root, "nothing to convert", "Notes.txt"), "An invented note.");
    var engine = new FakeEngine();
    var when = new DateTime(2026, 12, 4, 14, 0, 0);
    string workRoot = Path.Combine(root, "failure work");
    FakeMail Faulty(Exception? with = null, bool unreadable = false) => new FakeMail { FaultyTitle = "fence", FailWith = with, Unreadable = unreadable };
    // What a file's entry in the log says: the lines from its name to the next empty line.
    string Entry(IEnumerable<string> lines, string name) => string.Join("\n", lines.SkipWhile(l => l != name).TakeWhile(l => l.Length > 0));

    var causes = new (string What, FakeMail Mail, string File, string Says)[]
    {
        ("a fault the program names", Faulty(new ToolException("the email's page could not be drawn (test)")), "2 Faulty.eml", "  NOT CONVERTED: the email's page could not be drawn (test)."),
        ("a fault nobody expected", Faulty(new InvalidOperationException("an invented fault (test)")), "2 Faulty.eml", "  NOT CONVERTED (unexpected error): InvalidOperationException: an invented fault (test)"),
        ("a fault in reading or writing a file", Faulty(new IOException("the disk is full (test)")), "2 Faulty.eml", "  NOT CONVERTED: the file is open in another program or could not be read (the disk is full (test))."),
        ("a fault whose message holds half an emoji", Faulty(new InvalidOperationException("the name 'fence \uD83D' could not be used (test)")), "2 Faulty.eml", "InvalidOperationException: the name 'fence �' could not be used (test)"),
        ("a fault found only once the PDF is in its place", Faulty(unreadable: true), "2 Faulty.eml", "  NOT CONVERTED: the PDF is password-protected."),
    };
    for (int i = 0; i < causes.Length; i++)
    {
        var c = causes[i];
        var res = Converter.Run(new[] { dir }, engine, new ConvertOptions(TimeZone: "UTC", WorkRoot: workRoot), when.AddMinutes(i), c.Mail);
        string logFile = res.OutputFolder == null ? "" : Path.Combine(res.OutputFolder, "Conversion log.txt");
        var written = File.Exists(logFile) ? File.ReadAllLines(logFile) : Array.Empty<string>();
        string stem = Path.GetFileNameWithoutExtension(c.File);
        Ok(res.ExitCode == 1 && written.Length > 0 && written.SequenceEqual(res.Log)
           && Entry(written, c.File).Contains("  source fingerprint (SHA-256): ") && Entry(written, c.File).EndsWith(c.Says) && !Entry(written, c.File).Contains("->")
           && Entry(written, "4 Damaged.msg").Contains("  NOT CONVERTED") && Entry(written, "1 Sound.eml").Contains("-> 1 Sound (from eml).pdf (1 page(s))")
           && Entry(written, "3 Letter.docx") == "3 Letter.docx\n  NOT CONVERTED: " + Converter.WordAdvice && written.Contains("Converted: 1.  Not converted: 3."),
           $"the log is written when a file fails part-way ({c.What}): it names the file and the failure, and the files before and after it are still dealt with");
        Ok(res.OutputFolder != null && Directory.GetFiles(res.OutputFolder, "*.pdf").Length == 1 && !Directory.GetFileSystemEntries(res.OutputFolder).Any(e => Path.GetFileName(e).StartsWith(stem)) && !Directory.Exists(workRoot),
           $"and nothing of the file that failed is left beside the log ({c.What})");
    }

    // Where no file at all is converted there is no output folder: the log is one file beside the sources, and the only thing the run leaves.
    int before = Directory.GetDirectories(dir).Length;
    var alone = Converter.Run(new[] { Path.Combine(dir, "2 Faulty.eml") }, engine, new ConvertOptions(TimeZone: "UTC", WorkRoot: workRoot), when.AddMinutes(30), Faulty(unreadable: true));
    Ok(alone.ExitCode == 1 && LoneLog(alone, dir) && Besides(dir) == 4 && Path.GetFileName(alone.LogFile) == "Conversion log 2026-12-04 1430 (nothing converted).txt" && Entry(File.ReadAllLines(alone.LogFile!), "2 Faulty.eml").EndsWith("  NOT CONVERTED: the PDF is password-protected.") && alone.Log.Contains("Converted: 0.  Not converted: 1.")
       && Directory.GetDirectories(dir).Length == before && !Directory.Exists(workRoot),
       "where the only file fails, even once its PDF is in place, the log is still written, as one file beside the sources that names the file and the failure, and no folder is left");
    string firstLog = File.ReadAllText(alone.LogFile!);
    var second = Converter.Run(new[] { Path.Combine(dir, "4 Damaged.msg") }, engine, new ConvertOptions(TimeZone: "UTC", WorkRoot: workRoot), when.AddMinutes(30), new FakeMail());
    Ok(LoneLog(second, dir) && Path.GetFileName(second.LogFile) == "Conversion log 2026-12-04 1430 (nothing converted) (2).txt" && File.ReadAllText(alone.LogFile!) == firstLog && Entry(second.Log, "4 Damaged.msg").Contains("  NOT CONVERTED"),
       "a second such run in the same minute writes its own log under a new name, and the first is not replaced");
    var screen = new StringWriter();
    int shown = Cli.Run(new[] { "convert", Path.Combine(dir, "4 Damaged.msg") }, engine, screen, null, null, new FakeMail());
    Ok(shown == 1 && screen.ToString().Contains("NOT CONVERTED") && screen.ToString().Contains("Nothing was converted, so no output folder was made. This log is saved as: " + Path.Combine(dir, "Conversion log "))
       && !screen.ToString().Contains("Output folder:"),
       "the screen shows the same log, and says where it was saved");
    var held = Converter.Run(new[] { Path.Combine(root, "nothing to convert") }, engine, now: when);
    Ok(held.ExitCode == 1 && held.LogFile == null && Directory.GetFileSystemEntries(Path.Combine(root, "nothing to convert")).Length == 1, "a folder with nothing in it to convert gets no log file: there is no file to report on");
}

try { Directory.Delete(root, true); } catch { }
Console.WriteLine();
Console.WriteLine(failed == 0 ? $"ALL {passed} TESTS PASSED" : $"{failed} TEST(S) FAILED, {passed} passed");
return failed == 0 ? 0 : 1;
