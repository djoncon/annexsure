using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace AnnexureTools.App;

/// <summary>
/// Run "Annexsure selftest" on the Windows machine. It makes invented documents in a temporary folder,
/// builds a bundle with the real PDF engine and checks the result. The tests in src/Tests cover every layout
/// decision with a stand-in engine; this covers what only the real one can show.
/// </summary>
public static class SelfTest
{
    public static int Run(PdfSharpEngine engine, TextWriter output)
    {
        int failed = 0;
        void Ok(bool cond, string what) { output.WriteLine((cond ? "PASS  " : "FAIL  ") + what); if (!cond) failed++; }
        string dir = SelfTestFolder.Path(Path.GetTempPath(), DateTime.Now);
        Directory.CreateDirectory(dir);
        // This folder is left for the pages to be looked at. Those that earlier self-tests left are taken away now.
        int earlier = SelfTestFolder.RemoveEarlier(Path.GetTempPath(), dir);
        if (earlier > 0) output.WriteLine($"Removed {earlier} folder(s) that earlier self-tests left in the temporary folder.");
        try
        {
            MakePdf(Path.Combine(dir, "affidavit.pdf"), 7, 595, 842, 0, "Stand-in affidavit");
            MakePdf(Path.Combine(dir, "a portrait.pdf"), 1, 595, 842, 0, "Portrait A4");
            MakePdf(Path.Combine(dir, "b landscape.pdf"), 2, 842, 595, 0, "Landscape");
            MakePdf(Path.Combine(dir, "c sideways.pdf"), 1, 595, 842, 90, "Stored with a 90 degree rotation flag");
            MakePdf(Path.Combine(dir, "d letter.pdf"), 3, 612, 792, 0, "US Letter");
            MakePdf(Path.Combine(dir, "e cropped.pdf"), 1, 595, 842, 0, "Cropped: only the part inside the frame should show", crop: true);
            MakePdf(Path.Combine(dir, "f with comment.pdf"), 1, 595, 842, 0, "Carries a comment (a sticky note)", comment: true);
            MakePdf(Path.Combine(dir, "signed scan.pdf"), 1, 500, 700, 0, "Stand-in for a signed, scanned page");
            MakePdf(Path.Combine(dir, "locked.pdf"), 1, 595, 842, 0, "Password-protected", password: "secret");
            string picture = engine.CanRasterise ? "g photo.jpg" : "g picture.bmp";
            if (engine.CanRasterise) MakePhoto(Path.Combine(dir, picture)); else MakeBmp(Path.Combine(dir, picture));
            string listPath = Path.Combine(dir, "Bundle list.xlsx");
            var settings = new List<IReadOnlyList<object?>>
            {
                new object?[] { "Setting", "Value" }, new object?[] { "Deponent", "Alex Sample" }, new object?[] { "Place", "Ultimo" },
                new object?[] { "Date", "1 December 2026" }, new object?[] { "Heading style", "Certificate" }, new object?[] { "Output name", "Self-test bundle" },
                new object?[] { "Case title", "Sample v Example \u4F60\u597D \uAE40\uBBFC\uC900" }, new object?[] { "Size limit (MB)", 0.05 }, new object?[] { "Index at front of bundle", "Yes" },
            };
            XlsxWriter.Write(listPath, new[]
            {
                new XlsxWriter.Sheet("Settings", settings),
                new XlsxWriter.Sheet("Annexures", new List<IReadOnlyList<object?>>
                {
                    new object?[] { "Letter", "Description", "File", "Pages", "Flatten" },
                    new object?[] { "A", "Portrait page", "a portrait.pdf", "", "" }, new object?[] { "B", "Landscape pages", "b landscape.pdf", "", "" },
                    new object?[] { "C", "Sideways scan", "c sideways.pdf", "", "" }, new object?[] { "D", "Letter-size pages, flattened", "d letter.pdf", "1-2", engine.CanRasterise ? "Yes" : "" },
                    new object?[] { "E", "Cropped page", "e cropped.pdf", "", "" }, new object?[] { "F", "Page with a comment", "f with comment.pdf", "", "" },
                    new object?[] { "G", "Photograph taken with the camera on its side", picture, "", "" },
                }),
                new XlsxWriter.Sheet("Front documents", new List<IReadOnlyList<object?>> { new object?[] { "File", "Description" }, new object?[] { "affidavit.pdf", "Affidavit" } }),
                new XlsxWriter.Sheet("Replace pages", new List<IReadOnlyList<object?>> { new object?[] { "Bundle page", "Annexure", "Page", "Replacement file", "Page in file" }, new object?[] { "", "A", 1, "signed scan.pdf", 1 } }),
            });
            output.WriteLine($"Engine: {engine.Name}");
            var result = Builder.Run(listPath, engine);
            foreach (var line in result.Log.Where(l => l.Contains("WARNING") || l.StartsWith("  - "))) output.WriteLine("   " + line.Trim());
            Ok(result.ExitCode == 0 && result.OutputFolder != null, "the invented job builds with the real PDF engine");
            if (result.OutputFolder != null)
            {
                const int front = 1 + 7;        // the index page, then the affidavit
                string bundle = Path.Combine(result.OutputFolder, "Self-test bundle.pdf");
                string log = string.Join("\n", result.Log);
                using var doc = PdfReader.Open(bundle, PdfDocumentOpenMode.Import);
                Ok(doc.PageCount == front + 9, $"the bundle has 17 pages (index, 7 front, 9 annexure) - got {doc.PageCount}");
                bool a4 = true;
                for (int i = front + 1; i < doc.PageCount; i++) a4 &= Math.Abs(doc.Pages[i].MediaBox.Width - 595.28) < 1 && Math.Abs(doc.Pages[i].MediaBox.Height - 841.89) < 1 && doc.Pages[i].Rotate == 0;
                Ok(a4, "every annexure page is upright A4");
                Ok(doc.PageCount > front && Math.Abs(doc.Pages[front].MediaBox.Width - 500) < 1 && Math.Abs(doc.Pages[front].MediaBox.Height - 700) < 1,
                   "the first page of Annexure A was replaced by the 'signed scan' page, copied exactly");
                Ok((doc.Pages[0].Elements.GetArray("/Annots")?.Elements.Count ?? 0) == 7, "the index at the front has a clickable entry for each of the 7 annexures");
                Ok(doc.Outlines.Count >= 2, "bookmarks were written");
                Ok(string.IsNullOrEmpty(doc.Info.Author), "the author property is empty");
                Ok(File.Exists(Path.Combine(result.OutputFolder, "Self-test bundle - pages to sign.pdf")), "the signing set was written");
                Ok(File.Exists(Path.Combine(result.OutputFolder, "Self-test bundle - index.pdf")), "the index was written");
                Ok(log.Contains("of f with comment.pdf carry form fields, comments or stamps"), "the page carrying a comment was noticed");
                if (engine.CanRasterise)
                {
                    Ok(Directory.GetFiles(result.OutputFolder, "*under*MB.pdf").Length == 1, "a size-limited copy was written (pages rendered by Windows)");
                    bool leaked = Directory.GetFiles(result.OutputFolder, "*.pdf").Any(f => Contains(File.ReadAllBytes(f), CameraNote));
                    Ok(Contains(File.ReadAllBytes(Path.Combine(dir, picture)), CameraNote) && !leaked, "the photograph's camera notes are in none of the PDFs");
                }
                else
                    output.WriteLine("NOTE  this computer has no page renderer, so Flatten, the size-limited copy and photographs were not tested");

                string lockedList = Path.Combine(dir, "Locked list.xlsx");
                XlsxWriter.Write(lockedList, new[]
                {
                    new XlsxWriter.Sheet("Settings", settings),
                    new XlsxWriter.Sheet("Annexures", new List<IReadOnlyList<object?>> { new object?[] { "Letter", "Description", "File", "Pages", "Flatten" }, new object?[] { "A", "Locked", "locked.pdf", "", "" } }),
                });
                var refused = Builder.Run(lockedList, engine);
                Ok(refused.ExitCode == 1 && string.Join("\n", refused.Log).Contains("password-protected"), "a password-protected PDF is refused with a plain message");

                // PDFsharp's package brings three libraries the program never uses, two of them holding font files, and MigraDoc's package brings one,
                // which writes documents in another format. The build leaves all four out.
                var present = new[] { "PdfSharp.WPFonts", "PdfSharp.Snippets", "PdfSharp.Quality", "MigraDoc.RtfRendering" }.Where(CanLoad).ToList();
                Ok(present.Count == 0, "the four unused libraries from the packages of PDFsharp and MigraDoc are not in the program" + (present.Count == 0 ? "" : " - found " + string.Join(", ", present)));

                // What the program's own code reaches for, read from the program as it was built: the code of this Windows program, and of Core inside it.
                // The tests read Core in the same way before the program is built. Only here can the Windows program's code be read as it is released.
                var ownCode = Reach.Of(typeof(SelfTest).Assembly);
                var coreCode = Reach.Of(typeof(Converter).Assembly);
                var reaches = Reach.Offences(ownCode, Reach.AllowedInTheWindowsProgram).Concat(Reach.Offences(coreCode)).ToList();
                Ok(ownCode.Count > 3000 && coreCode.Count > 5000 && reaches.Count == 0,
                   $"the program's own code, read as built ({ownCode.Count + coreCode.Count:N0} names of types and members), names nothing of the network or the registry, no code outside .NET, and no way of finding or loading code by its name "
                   + "but the self-test's own look for four libraries; the one thing in it that starts a program is the one place that starts File Explorer" + (reaches.Count == 0 ? "" : " - " + string.Join(" | ", reaches.Take(8))));
                var refersTo = typeof(SelfTest).Assembly.GetReferencedAssemblies().Select(a => a.Name ?? "").OrderBy(n => n, StringComparer.Ordinal).ToList();
                var notListed = Reach.NotOnTheList(typeof(SelfTest).Assembly, Reach.TheWindowsProgramRefersTo);
                Ok(notListed.Count == 0 && refersTo.SequenceEqual(Reach.TheWindowsProgramRefersTo.OrderBy(n => n, StringComparer.Ordinal)),
                   $"the Windows program's own code refers to the {Reach.TheWindowsProgramRefersTo.Count} libraries on its list and to nothing else" + (notListed.Count == 0 ? "" : " - not on the list: " + string.Join(", ", notListed))
                   + (refersTo.Count == Reach.TheWindowsProgramRefersTo.Count ? "" : " - it now refers to: " + string.Join(", ", refersTo)));

                // An email's page, drawn with the real PDF library. A table cell taller than a page, drawn as a table, runs off the foot of the page.
                {
                    static List<MailRun> Cell(string text) => new() { new MailRun(text) };
                    string many = string.Join("\n", Enumerable.Range(1, 400).Select(i => $"Line {i} of the schedule sets out an invented item."));
                    MailBlock Table(string detail) => new MailTable(new() { new() { Cell("Item"), Cell("Detail") }, new() { Cell("Schedule"), Cell(detail) } });
                    var tall = new List<MailBlock> { new MailParagraph(Cell("The schedule follows.")), Table(many), new MailParagraph(Cell("That is all.")) };
                    var small = new List<MailBlock> { new MailParagraph(Cell("The schedule follows.")), Table("Rent, $400"), new MailParagraph(Cell("That is all.")) };
                    var tallCheck = MailLayout.Check(tall, new MailRenderer().Render(tall, "Tall cell", Path.Combine(dir, "tall cell drawn as a table.pdf")));
                    var smallCheck = MailLayout.Check(small, new MailRenderer().Render(small, "Small table", Path.Combine(dir, "small table.pdf")));
                    Ok(!tallCheck.Passed, "text that a PDF places outside its page is not counted as read back: a table cell taller than a page, drawn as a table, fails the text check"
                        + (tallCheck.Passed ? $" - the check passed, with all {tallCheck.Words:N0} words counted" : ""));
                    Ok(smallCheck.Passed, "the text of an ordinary table, all of it on the page, is read back in full");

                    // A whole email through the converter, with a table that the rule of thumb lets through as a table and that does not fit a page as one: a cell of
                    // 102 long words of wide letters. The rule counts its letters and makes it 40 lines. On the page only one such word fits on a line, so it is 102 lines,
                    // which is more than a page. The PDF so drawn must fail the text check, and the page must be drawn again with the table set out as paragraphs.
                    // This is the one place where that second drawing is done by the real page drawer: the tests in src/Tests decide it with a stand-in.
                    {
                        string wideDir = Path.Combine(dir, "wide letters");
                        Directory.CreateDirectory(wideDir);
                        string wide = string.Join(" ", Enumerable.Range(1, 102).Select(i => $"WWWWWWWWWWWWW{i:D3}"));
                        File.WriteAllText(Path.Combine(wideDir, "Wide letters.eml"), string.Join("\r\n", "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: Wide letters",
                            "Date: Fri, 4 Dec 2026 09:15:00 +1100", "MIME-Version: 1.0", "Content-Type: text/html; charset=utf-8", "",
                            $"<p>The schedule follows.</p><table><tr><td>Item</td><td>Detail</td></tr><tr><td>Schedule</td><td>{wide}</td></tr></table><p>That is all.</p>", ""));
                        var wideRun = Converter.Run(new[] { wideDir }, engine, new ConvertOptions(TimeZone: "UTC"), null, new MailRenderer());
                        string wideLog = string.Join("\n", wideRun.Log);
                        string widePdf = wideRun.OutputFolder == null ? "" : Path.Combine(wideRun.OutputFolder, "Wide letters (from eml).pdf");
                        bool again = wideLog.Split('\n').Any(l => l.Contains("CHECK THIS FILE") && l.Contains("with its tables drawn as tables, the PDF failed the text check") && l.Contains("drawn again with every table (1 table(s)) set out as ordinary paragraphs"));
                        string wideBack = File.Exists(widePdf) ? string.Concat(MailRenderer.ReadBack(widePdf)).Replace(" ", "") : "";
                        Ok(wideRun.ExitCode == 0 && again && wideLog.Contains("Text check: all") && wideBack.Contains(wide.Replace(" ", "")) && wideBack.Contains("Thatisall."),
                           "an email whose table passes the rule of thumb and still does not fit a page (102 long words of wide letters in one cell) fails the text check as first drawn; the real page drawer "
                           + "draws it again with the table set out as paragraphs, that PDF passes the check with every word in order, and the log marks the file and says so"
                           + (again ? "" : " - the page was not drawn again") + (wideRun.ExitCode == 0 ? "" : " - " + wideLog.Split('\n').FirstOrDefault(l => l.Contains("NOT CONVERTED"))));
                    }

                    // A picture that says it is ten dots square and unpacks to five hundred megabytes: it is turned away before any picture reader is given it.
                    {
                        using var packed = new MemoryStream();
                        using (var z = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Optimal, leaveOpen: true))
                        {
                            var zeros = new byte[1 << 20];
                            for (int i = 0; i < 500; i++) z.Write(zeros);
                        }
                        var png = new MemoryStream();
                        void Chunk(string kind, byte[] data)
                        {
                            png.Write(new[] { (byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length });
                            png.Write(System.Text.Encoding.ASCII.GetBytes(kind)); png.Write(data); png.Write(new byte[4]);
                        }
                        png.Write(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 });
                        Chunk("IHDR", new byte[] { 0, 0, 0, 10, 0, 0, 0, 10, 8, 2, 0, 0, 0 });
                        Chunk("IDAT", packed.ToArray());
                        Chunk("IEND", Array.Empty<byte>());
                        long before = GC.GetTotalAllocatedBytes(true);
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        bool drawn = new MailRenderer().CanDraw(png.ToArray());
                        long taken = (GC.GetTotalAllocatedBytes(true) - before) / (1024 * 1024);
                        Ok(!drawn && taken < 50 && watch.Elapsed.TotalSeconds < 5,
                           $"a picture of {png.Length / 1024} KB that unpacks to 500 MB is not drawn, and is turned away without the memory being taken ({taken} MB, {watch.Elapsed.TotalSeconds:0.0} s)");
                    }

                    // The third review: a picture of 20,000 dots by 3,000, in a file of under two megabytes, took two thousand megabytes to unpack and draw.
                    {
                        byte[] wide = MakePng(20_000, 3_000, plain: true);
                        long before = GC.GetTotalAllocatedBytes(true);
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        bool drawn = new MailRenderer().CanDraw(wide);
                        long taken = (GC.GetTotalAllocatedBytes(true) - before) / (1024 * 1024);
                        Ok(!drawn && taken < 50 && watch.Elapsed.TotalSeconds < 5,
                           $"a picture of 20,000 dots by 3,000 (a file of {wide.Length / 1024:N0} KB) is turned away before it is unpacked: it is more than this program draws ({taken:N0} MB taken, {watch.Elapsed.TotalSeconds:0.0} s)");
                        byte[] within = MakePng(4_000, 2_000, plain: true);
                        Ok(new MailRenderer().CanDraw(within), "a picture of 4,000 dots by 2,000 is within the limit, and is drawn");
                    }

                    // The third review: one picture shown many times was unpacked afresh for every place, which took two thousand megabytes.
                    {
                        byte[] photo = MakePng(1_000, 800, plain: false);
                        var shown = new List<MailBlock>();
                        for (int i = 1; i <= 300; i++) { shown.Add(new MailParagraph(new() { new MailRun($"Photograph {i} of the fence.") })); shown.Add(new MailPicture(photo, "fence.png")); }
                        string manyPdf = Path.Combine(dir, "one picture in 300 places.pdf");
                        var one = new MailRenderer();
                        GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                        long before = GC.GetTotalAllocatedBytes(true);
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        var manyBack = one.Render(shown, "One picture in 300 places", manyPdf);
                        long taken = (GC.GetTotalAllocatedBytes(true) - before) / (1024 * 1024);
                        var (pictures, places) = MailRenderer.PicturesIn(manyPdf);
                        Ok(MailLayout.Check(shown, manyBack).Passed && pictures == 1 && places == 300 && taken < 400,
                           $"a picture shown in 300 places is unpacked once and kept in the PDF once: {pictures} picture(s) in the file, drawn in {places} place(s), {taken:N0} MB taken in all, {watch.Elapsed.TotalSeconds:0.0} s");
                        // Two pictures that differ stay two, and each place gets its own.
                        byte[] other = MakePng(600, 900, plain: false);
                        var two = new List<MailBlock> { new MailPicture(photo, "fence.png"), new MailParagraph(new() { new MailRun("Between the two.") }), new MailPicture(other, "gate.png"), new MailPicture(photo, "fence.png") };
                        string twoPdf = Path.Combine(dir, "two pictures in three places.pdf");
                        var twoBack = one.Render(two, "Two pictures", twoPdf);
                        var (twoPictures, twoPlaces) = MailRenderer.PicturesIn(twoPdf);
                        Ok(MailLayout.Check(two, twoBack).Passed && twoPictures == 2 && twoPlaces == 3, $"two different pictures in three places are two pictures in the PDF, each drawn where it belongs ({twoPictures} picture(s), {twoPlaces} place(s))");
                    }

                    string mailDir = Path.Combine(dir, "email");
                    Directory.CreateDirectory(mailDir);
                    File.WriteAllText(Path.Combine(mailDir, "Schedule.eml"), string.Join("\r\n",
                        "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: The schedule", "Date: Fri, 4 Dec 2026 09:15:00 +0800", "MIME-Version: 1.0",
                        "Content-Type: text/html; charset=utf-8", "",
                        "<p>The schedule follows.</p><table><tr><td>Item</td><td>Detail</td></tr><tr><td>Schedule</td><td>" + many.Replace("\n", "<br>") + "</td></tr></table><p>That is all.</p>", ""));
                    var converted = Converter.Run(new[] { mailDir }, engine, new ConvertOptions(TimeZone: "UTC"), null, new MailRenderer());
                    string convertLog = string.Join("\n", converted.Log);
                    string schedule = converted.OutputFolder == null ? "" : Path.Combine(converted.OutputFolder, "Schedule (from eml).pdf");
                    Ok(converted.ExitCode == 0 && convertLog.Contains("Text check: all") && convertLog.Contains("ordinary paragraphs") && File.Exists(schedule) && engine.Inspect(schedule).Pages.Count >= 5,
                       "an email whose table has a cell taller than a page is converted with every line on a page: the cell is set out as paragraphs over several pages, and the text check passes");
                }

                // Drawing an email's page and reading its words back from the finished file, with the real PDF library and this computer's fonts.
                {
                    static List<MailRun> One(string text) => new() { new MailRun(text) };
                    var renderer = new MailRenderer();
                    byte[] pictureBytes = File.ReadAllBytes(Path.Combine(dir, picture));
                    Ok(renderer.CanDraw(pictureBytes) && !renderer.OnlyFirstFrame(pictureBytes) && !renderer.CanDraw(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }) && !renderer.CanDraw(Array.Empty<byte>())
                       && renderer.CanWrite('A') && renderer.CanWrite(0x4F60),
                       "the page drawer says truly what it can draw: an invented picture yes, and not a moving one; bytes that are no picture, no; letters of two alphabets, yes");
                    var blocks = new List<MailBlock>
                    {
                        new MailParagraph(One("An invented heading"), Heading: 1),
                        new MailParagraph(new() { new MailRun("Plain, "), new MailRun("bold, ", Bold: true), new MailRun("italic, ", Italic: true), new MailRun("underlined, ", Underline: true), new MailRun("and typed  with  two  spaces.", Mono: true) }),
                        new MailParagraph(One("Caf\u00E9 \u20AC5 \u2014 \u4F60\u597D \uAE40\uBBFC\uC900 \u0417\u0434\u0440\u0430\u0432\u0441\u0442\u0432\u0443\u0439\u0442\u0435")),
                        new MailParagraph(One("A thumbs-up \U0001F44D and a web address with no spaces: https://example.org/" + new string('a', 300))),
                        new MailRule(),
                        new MailPicture(pictureBytes, picture),
                        new MailTable(new() { new() { One("Rent"), One("$400") }, new() { One("Bond"), One("$1,600") } }),
                        new MailParagraph(One("A quoted line, set in."), Indent: 2),
                        new MailParagraph(One("First line\nSecond line")),
                    };
                    string drawn = Path.Combine(dir, "email page.pdf");
                    var back = renderer.Render(blocks, "An invented email", drawn);
                    var whole = MailLayout.Check(blocks, back);
                    Ok(whole.Passed && File.Exists(drawn) && engine.Inspect(drawn).Pages.Count >= 1,
                       "a page with headings, styles, four alphabets, an emoji, a long address, a picture, a table and a rule is drawn, and every word is read back from the PDF in order" + (whole.Passed ? "" : " - " + whole.Problem));
                    Ok(MailRenderer.ReadBack(drawn).SequenceEqual(back) && back.Count > 20, "what is read back comes from the file itself: reading the file a second time gives the same pieces");
                    var changed = blocks.ToList();
                    changed[7] = new MailParagraph(One("A quoted line, set out."), Indent: 2);
                    Ok(!MailLayout.Check(changed, back).Passed && !MailLayout.Check(blocks, MailRenderer.ReadBack(Path.Combine(dir, "small table.pdf"))).Passed && !MailLayout.Check(blocks, back.Take(back.Count - 1)).Passed,
                       "the check is not passed by a page that differs in one word, by another PDF's words, or by a PDF with its last piece missing");
                    byte[] asDrawn = File.ReadAllBytes(drawn);
                    bool refusedToReplace = false;
                    try { renderer.Render(blocks, "An invented email", drawn); } catch (IOException) { refusedToReplace = true; }
                    Ok(refusedToReplace && File.ReadAllBytes(drawn).SequenceEqual(asDrawn), "the page drawer never writes over a file that is already there");
                    // What the drawer remembers of a picture is kept only while the email's own copy of the picture is.
                    var forgetful = new MailRenderer();
                    AskAbout(forgetful, pictureBytes, 20);
                    int remembered = forgetful.Remembered;
                    GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                    Ok(remembered == 20 && forgetful.Remembered == 0 && forgetful.CanDraw(pictureBytes) && forgetful.Remembered == 1,
                       $"the page drawer remembers a picture only as long as the email holds it: 20 remembered while 20 emails' pictures were in hand, {forgetful.Remembered - 1} once they were let go");
                    var many = Enumerable.Range(1, 400).Select(i => (MailBlock)new MailParagraph(One($"Paragraph {i} of an invented email that runs to several pages."))).ToList();
                    string longPdf = Path.Combine(dir, "email of several pages.pdf");
                    var manyCheck = MailLayout.Check(many, renderer.Render(many, "A long invented email", longPdf));
                    Ok(manyCheck.Passed && engine.Inspect(longPdf).Pages.Count >= 5, "an email of 400 paragraphs runs on over several pages, and every word of it is read back from a place on a page");
                }

                // A Word document is declined by name alone. It is held open here so that no other hand can open it: if the program tried to read it, the run would say so.
                {
                    string wordDir = Path.Combine(dir, "word");
                    Directory.CreateDirectory(wordDir);
                    string letter = Path.Combine(wordDir, "Invented letter.docx");
                    File.WriteAllText(letter, "An invented letter. This is not a real Word document, and nothing reads it.");
                    ConvertResult declined;
                    using (new FileStream(letter, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                        declined = Converter.Run(new[] { letter }, engine, new ConvertOptions(TimeZone: "UTC"), null, new MailRenderer());
                    string declinedLog = string.Join("\n", declined.Log);
                    Ok(declined.ExitCode == 1 && declined.OutputFolder == null && declinedLog.Contains("NOT CONVERTED: " + Converter.WordAdvice) && !declinedLog.Contains("could not be read")
                       && Directory.GetFiles(wordDir).Length == 2 && Directory.GetDirectories(wordDir).Length == 0,
                       "a Word document is not opened or converted: the log says to save it as a PDF in Word and to check every date, and nothing is made but that log");
                }

                // An invented email with an attachment, taken the whole way: turned into a PDF by the real page drawer, its attachment saved beside it,
                // and the PDF then put into a bundle of its own. It is the email that 'Annexsure sample' converts.
                string emailPdf = "";
                {
                    string withDir = Path.Combine(dir, "email with an attachment");
                    Directory.CreateDirectory(withDir);
                    string eml = Path.Combine(withDir, SampleEmail.FileName);
                    byte[] receipt = PdfBytes(1, 595, 842, "Stand-in for a receipt, attached to an invented email");
                    SampleEmail.Write(eml, receipt);
                    string emlBefore = Builder.Sha256(eml);
                    var run = Converter.Run(new[] { eml }, engine, new ConvertOptions(TimeZone: "Australia/Sydney"), null, new MailRenderer());
                    string runLog = string.Join("\n", run.Log);
                    emailPdf = run.OutputFolder == null ? "" : Path.Combine(run.OutputFolder, SampleEmail.PdfName);
                    string saved = run.OutputFolder == null ? "" : Path.Combine(run.OutputFolder, SampleEmail.AttachmentsFolder, SampleEmail.AttachmentName);
                    bool made = File.Exists(emailPdf), kept = File.Exists(saved);
                    string words = made ? string.Concat(MailRenderer.ReadBack(emailPdf)).Replace(" ", "") : "";
                    bool Reads(string text) => words.Contains(text.Replace(" ", ""));
                    // On a drive that keeps no mark of where a file came from, the log marks the file for that and for nothing else.
                    bool marked = kept && AttachmentFiles.IsMarked(saved);
                    int toCheck = runLog.Split('\n').Count(l => l.Contains("CHECK THIS FILE"));
                    Ok(run.ExitCode == 0 && made && runLog.Contains("Text check: all") && toCheck == (marked ? 0 : 1) && engine.Inspect(emailPdf).Pages.Count == 1
                       && Reads(SampleEmail.Subject) && Reads("From: " + SampleEmail.From) && Reads("To: " + SampleEmail.To) && Reads("Sent: 2 November 2026, 10:05 am (UTC+11:00)")
                       && Reads("As recorded in the email: Mon, 2 Nov 2026 10:05:00 +1100") && Reads($"Attachments (1): 1. {SampleEmail.AttachmentName}") && Reads("The receipt is attached.") && Reads("Item Sum Bond $1,600 Rent in advance $800"),
                       "an invented email with an attachment is turned into a PDF of one page by the real page drawer: read back from the PDF are its subject, who it is from and to, when it was sent in the zone chosen, "
                       + "the time as the email records it, its attachment by name, and its body with the table; the text check passes and nothing in the email is marked for checking"
                       + (run.ExitCode == 0 ? "" : " - " + runLog.Split('\n').FirstOrDefault(l => l.Contains("NOT CONVERTED"))));
                    Ok(kept && File.ReadAllBytes(saved).SequenceEqual(receipt) && engine.Inspect(saved).Pages.Count == 1 && runLog.Contains(Builder.Sha256(saved))
                       && runLog.Contains(marked ? "Each saved attachment is marked as having come from the internet" : "could not be marked as having come from the internet"),
                       "its attachment, a PDF of one page, is saved in a folder beside the email's PDF, byte for byte as the email holds it, with its fingerprint in the log; "
                       + (marked ? "it carries the mark of a file that came from the internet, and the log says so" : "this drive keeps no mark of where a file came from, and the log marks the file and says so"));
                    Ok(Builder.Sha256(eml) == emlBefore && Directory.GetFileSystemEntries(withDir).Length == 2 && run.OutputFolder != null
                       && Directory.GetFileSystemEntries(run.OutputFolder).Select(f => Path.GetFileName(f)).OrderBy(n => n, StringComparer.Ordinal)
                           .SequenceEqual(new[] { SampleEmail.AttachmentsFolder, SampleEmail.PdfName, Converter.LogName }.OrderBy(n => n, StringComparer.Ordinal)),
                       "the email itself is unchanged, and the run made one new folder beside it, holding the PDF, the folder of attachments, and the log, and nothing else");

                    // Into a bundle: the PDF is put in a folder with a list, as a person does once it has been checked against the email, and the bundle is built.
                    bool inBundle = false;
                    if (made)
                    {
                        string bundleDir = Path.Combine(withDir, "bundle");
                        Directory.CreateDirectory(bundleDir);
                        File.Copy(emailPdf, Path.Combine(bundleDir, SampleEmail.PdfName));
                        var filled = new ServiceDefaults();
                        filled.Values["Deponent"] = "Alex Sample";
                        filled.Values["Place"] = "Sydney";
                        filled.Values["Date"] = "1 December 2026";
                        filled.Values["Output name"] = "Email bundle";
                        string emailList = Path.Combine(bundleDir, "Bundle list.xlsx");
                        ListMaker.Write(emailList, new[] { SampleEmail.PdfName }, filled);
                        var built = Builder.Run(emailList, engine);
                        string builtPdf = built.OutputFolder == null ? "" : Path.Combine(built.OutputFolder, "Email bundle.pdf");
                        inBundle = built.ExitCode == 0 && File.Exists(builtPdf) && engine.Inspect(builtPdf).Pages.Count == 1
                            && string.Join("\n", built.Log).Contains($"{SampleEmail.PdfName} was converted from an email (its name says so). Check it against the original, which remains the record.");
                    }
                    Ok(inBundle, "that PDF, put in a folder with a list, goes into a bundle as an annexure of one page, and the build log points it out as converted from an email, to be checked against the original");
                }

                output.WriteLine();
                output.WriteLine("Now open the bundle and look at it: " + bundle);
                output.WriteLine("  - Page 1 is the index. Its title should show Chinese and Korean characters, and clicking an entry should jump to it.");
                output.WriteLine("  - Annexure A's first page should be the smaller 'signed scan' page.");
                output.WriteLine("  - Annexure C should look the same way round as 'c sideways.pdf' does when you open that file");
                output.WriteLine("    (in the test folder below): not turned, not stretched, nothing cut off.");
                output.WriteLine("  - Annexure E should show only what is inside the frame, as 'e cropped.pdf' does when opened: no 'HIDDEN' text.");
                output.WriteLine("  - Annexure F should show its sticky-note comment as a small icon near the top left.");
                if (engine.CanRasterise) output.WriteLine("  - Annexure G's photograph should be tall, with the word TOP readable along its top edge.");
                output.WriteLine("  - Each annexure's first page should have its heading above the document, not over it.");
                output.WriteLine("  - Page numbers should run 8 to 16 at the foot (the replaced page shows whatever the scan shows).");
                if (emailPdf.Length > 0)
                {
                    output.WriteLine();
                    output.WriteLine("Then open the invented email's page and look at it: " + emailPdf);
                    output.WriteLine("  - At the top: the subject, 'Receipt for your bond', then who it is from and to, when it was sent, the time as the email records it,");
                    output.WriteLine("    the subject again, and one attachment, 'Receipt for the bond.pdf'. Then a line across the page.");
                    output.WriteLine("  - Beneath the line: the letter, with the word 'attached' in bold, and a table of two columns and three rows. Nothing runs off the page.");
                }
                FolderWindow.Show(result.OutputFolder);
            }
        }
        catch (Exception e) { output.WriteLine(e.ToString()); failed++; }
        output.WriteLine();
        output.WriteLine(failed == 0 ? "SELF-TEST PASSED (now check the pages by eye)" : $"{failed} SELF-TEST CHECK(S) FAILED");
        output.WriteLine($"Test folder (safe to delete): {dir}");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>Asks the page drawer about so many separate copies of a picture, as so many emails would, and lets every copy go. Kept apart so that none is still held on return.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static void AskAbout(MailRenderer renderer, byte[] picture, int copies)
    {
        for (int i = 0; i < copies; i++) renderer.CanDraw((byte[])picture.Clone());
    }

    /// <summary>True if the program holds a library of this name.</summary>
    static bool CanLoad(string library)
    {
        try { System.Reflection.Assembly.Load(new System.Reflection.AssemblyName(library)); return true; }
        catch (Exception e) when (e is FileNotFoundException || e is FileLoadException || e is BadImageFormatException) { return false; }
    }

    const string CameraNote = "SELFTESTCAMERANOTE";

    static bool Contains(byte[] data, string ascii)
    {
        for (int i = 0; i + ascii.Length <= data.Length; i++)
        {
            int k = 0;
            while (k < ascii.Length && data[i + k] == (byte)ascii[k]) k++;
            if (k == ascii.Length) return true;
        }
        return false;
    }

    internal static void MakePdf(string path, int pages, double w, double h, int rotate, string label, bool crop = false, bool comment = false, string? password = null)
    {
        using var doc = Drawn(pages, w, h, rotate, label, crop, comment, password);
        doc.Save(path);
    }

    /// <summary>The same invented document as bytes and not as a file: what an invented email carries as its attachment.</summary>
    internal static byte[] PdfBytes(int pages, double w, double h, string label)
    {
        using var doc = Drawn(pages, w, h, 0, label, false, false, null);
        using var made = new MemoryStream();
        doc.Save(made, false);
        return made.ToArray();
    }

    static PdfDocument Drawn(int pages, double w, double h, int rotate, string label, bool crop, bool comment, string? password)
    {
        var doc = new PdfDocument();
        for (int i = 0; i < pages; i++)
        {
            var page = doc.AddPage();
            page.Width = XUnit.FromPoint(w);
            page.Height = XUnit.FromPoint(h);
            using (var gfx = XGraphics.FromPdfPage(page))
            {
                var bold = new XFont(WindowsFonts.Family, 14, XFontStyleEx.Bold);
                var font = new XFont(WindowsFonts.Family, 10, XFontStyleEx.Regular);
                gfx.DrawRectangle(new XPen(XColors.Gray, 1), 20, 20, w - 40, h - 40);
                gfx.DrawString(crop ? "HIDDEN - this line is outside the crop and must not show" : "SAMPLE DOCUMENT - INVENTED CONTENT", bold, XBrushes.Black, new XPoint(60, 80));
                gfx.DrawString($"{label} (source page {i + 1} of {pages})", font, XBrushes.Black, new XPoint(60, crop ? 175 : 105));
                for (int k = 0; k < 14; k++)
                    gfx.DrawString($"Line {k + 1}: the quick brown fox jumps over the lazy dog. 0123456789", font, XBrushes.Black, new XPoint(60, (crop ? 200 : 150) + k * 20));
                if (crop)
                {
                    gfx.DrawRectangle(new XPen(XColors.Red, 2), 41, 141, 478, 398);
                    page.CropBox = new PdfRectangle(gfx.Transformer.WorldToDefaultPage(new XRect(40, 140, 480, 400)));
                }
                if (comment)
                    page.Annotations.Add(new PdfSharp.Pdf.Annotations.PdfTextAnnotation
                    {
                        Title = "Self-test", Contents = "A comment added to the page.", Icon = PdfSharp.Pdf.Annotations.PdfTextAnnotationIcon.Note,
                        Rectangle = new PdfRectangle(gfx.Transformer.WorldToDefaultPage(new XRect(30, 40, 24, 24))),
                    });
            }
            if (rotate != 0) page.Rotate = rotate;
        }
        if (password != null) doc.SecuritySettings.UserPassword = password;
        return doc;
    }

    /// <summary>A photograph as a phone saves it when held upright: stored on its side, with a note saying so, and camera notes.</summary>
    internal static void MakePhoto(string path)
    {
        const int w = 600, h = 400;                     // stored landscape; the note says "turn a quarter-turn clockwise to view"
        var px = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                bool band = x < 70;                     // the stored LEFT edge is the TOP once the picture is turned
                px[i] = (byte)(band ? 60 : 200 - y / 4); px[i + 1] = (byte)(band ? 60 : 215); px[i + 2] = (byte)(band ? 200 : 225 - x / 6); px[i + 3] = 255;
            }
        // "TOP" in blocky letters, written so that it reads correctly after the quarter-turn.
        string[] glyphs = { "#####..###..####.", "..#...#...#.#...#", "..#...#...#.####.", "..#...#...#.#....", "..#....###..#...." };
        for (int gy = 0; gy < 5; gy++)
            for (int gx = 0; gx < 17; gx++)
                if (glyphs[gy][gx] == '#')
                    for (int dy = 0; dy < 8; dy++)
                        for (int dx = 0; dx < 8; dx++)
                        {
                            int vx = 130 + gx * 8 + dx, vy = 15 + gy * 8 + dy;      // position as viewed (400 wide, 600 tall)
                            int sx = vy, sy = h - 1 - vx;                          // the same spot in the stored picture
                            int i = (sy * w + sx) * 4;
                            px[i] = px[i + 1] = px[i + 2] = 255;
                        }
        byte[] jpeg = PageRenderer.EncodeJpegAsync(px, w, h, 90).GetAwaiter().GetResult();
        byte[] note = System.Text.Encoding.ASCII.GetBytes(CameraNote);
        var exif = new List<byte>(System.Text.Encoding.ASCII.GetBytes("Exif\0\0II"));
        void U16(int v) { exif.Add((byte)v); exif.Add((byte)(v >> 8)); }
        void U32(int v) { U16(v & 0xFFFF); U16(v >> 16); }
        U16(42); U32(8); U16(2);
        U16(0x010F); U16(2); U32(note.Length); U32(38);       // camera make: the note
        U16(0x0112); U16(3); U32(1); U16(6); U16(0);           // orientation 6: turn a quarter-turn clockwise
        U32(0); exif.AddRange(note);
        using var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        fs.Write(jpeg, 0, 2);
        fs.Write(new byte[] { 0xFF, 0xE1, (byte)((exif.Count + 2) >> 8), (byte)(exif.Count + 2) });
        fs.Write(exif.ToArray());
        fs.Write(jpeg, 2, jpeg.Length - 2);
    }

    /// <summary>A PNG of the size given, whole and well formed: blank, or with a pattern so that it does not pack down to nothing.</summary>
    internal static byte[] MakePng(int width, int height, bool plain)
    {
        using var packed = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(packed, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
        {
            var row = new byte[1 + width * 3];
            for (int y = 0; y < height; y++)
            {
                if (!plain) for (int x = 1; x < row.Length; x++) row[x] = (byte)((x * 7 + y * 13) ^ (x * y >> 6));
                z.Write(row);
            }
        }
        var png = new MemoryStream();
        void Chunk(string kind, byte[] data)
        {
            byte[] body = System.Text.Encoding.ASCII.GetBytes(kind).Concat(data).ToArray();
            uint check = 0xFFFFFFFF;
            foreach (byte b in body)
            {
                check ^= b;
                for (int k = 0; k < 8; k++) check = (check & 1) != 0 ? 0xEDB88320 ^ (check >> 1) : check >> 1;
            }
            check = ~check;
            png.Write(new[] { (byte)(data.Length >> 24), (byte)(data.Length >> 16), (byte)(data.Length >> 8), (byte)data.Length });
            png.Write(body);
            png.Write(new[] { (byte)(check >> 24), (byte)(check >> 16), (byte)(check >> 8), (byte)check });
        }
        png.Write(new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 });
        Chunk("IHDR", new byte[] { (byte)(width >> 24), (byte)(width >> 16), (byte)(width >> 8), (byte)width, (byte)(height >> 24), (byte)(height >> 16), (byte)(height >> 8), (byte)height, 8, 2, 0, 0, 0 });
        Chunk("IDAT", packed.ToArray());
        Chunk("IEND", Array.Empty<byte>());
        return png.ToArray();
    }

    /// <summary>A plain picture, for a computer that cannot make a JPEG.</summary>
    internal static void MakeBmp(string path)
    {
        const int w = 300, h = 200, row = w * 3;        // 300 x 3 is already a multiple of 4, so rows need no padding
        using var bw = new BinaryWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write));
        bw.Write((byte)'B'); bw.Write((byte)'M'); bw.Write(54 + row * h); bw.Write(0); bw.Write(54);
        bw.Write(40); bw.Write(w); bw.Write(h); bw.Write((short)1); bw.Write((short)24); bw.Write(0); bw.Write(row * h); bw.Write(2835); bw.Write(2835); bw.Write(0); bw.Write(0);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++) { bw.Write((byte)(200 - y / 2)); bw.Write((byte)210); bw.Write((byte)(x * 255 / w)); }
    }
}
