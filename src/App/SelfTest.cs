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
    public static int Run(PdfSharpEngine engine, TextWriter output, bool withWord = true)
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

                // PDFsharp's package brings three libraries the program never uses, two of them holding font files. The build leaves them out.
                var present = new[] { "PdfSharp.WPFonts", "PdfSharp.Snippets", "PdfSharp.Quality" }.Where(CanLoad).ToList();
                Ok(present.Count == 0, "the three unused libraries from PDFsharp's package are not in the program" + (present.Count == 0 ? "" : " - found " + string.Join(", ", present)));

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

                    // A whole email through the converter, with a table the rule of thumb lets through as a table: a cell of some 1,700 wide letters,
                    // which the rule counts as 40 lines and the page may draw as many more. Whichever way it is drawn, no word may be lost.
                    {
                        string wideDir = Path.Combine(dir, "wide letters");
                        Directory.CreateDirectory(wideDir);
                        string wide = string.Join(" ", Enumerable.Range(1, 345).Select(i => "W\u2014\u2014W"));
                        File.WriteAllText(Path.Combine(wideDir, "Wide letters.eml"), string.Join("\r\n", "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: Wide letters",
                            "Date: Fri, 4 Dec 2026 09:15:00 +1100", "MIME-Version: 1.0", "Content-Type: text/html; charset=utf-8", "",
                            $"<p>The schedule follows.</p><table><tr><td>Item</td><td>Detail</td></tr><tr><td>Schedule</td><td>{wide}</td></tr></table><p>That is all.</p>", ""));
                        var wideRun = Converter.Run(new[] { wideDir }, engine, null, new ConvertOptions(TimeZone: "UTC"), null, new MailRenderer());
                        string wideLog = string.Join("\n", wideRun.Log);
                        string widePdf = wideRun.OutputFolder == null ? "" : Path.Combine(wideRun.OutputFolder, "Wide letters (from eml).pdf");
                        bool again = wideLog.Contains("drawn again");
                        Ok(wideRun.ExitCode == 0 && File.Exists(widePdf) && wideLog.Contains("Text check: all") && string.Concat(MailRenderer.ReadBack(widePdf)).Replace(" ", "").Contains(wide.Replace(" ", "")),
                           "an email with a table cell of 1,700 wide letters is converted with every letter read back from a place on a page ("
                           + (again ? "its table failed the check as a table, and the page was drawn again with the table set out as paragraphs" : "its table was drawn as a table and passed the check") + ")"
                           + (wideRun.ExitCode == 0 ? "" : " - " + wideLog.Split('\n').FirstOrDefault(l => l.Contains("NOT CONVERTED"))));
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

                    string mailDir = Path.Combine(dir, "email");
                    Directory.CreateDirectory(mailDir);
                    File.WriteAllText(Path.Combine(mailDir, "Schedule.eml"), string.Join("\r\n",
                        "From: Alex Sample <alex.sample@example.org>", "To: office@example.net", "Subject: The schedule", "Date: Fri, 4 Dec 2026 09:15:00 +0800", "MIME-Version: 1.0",
                        "Content-Type: text/html; charset=utf-8", "",
                        "<p>The schedule follows.</p><table><tr><td>Item</td><td>Detail</td></tr><tr><td>Schedule</td><td>" + many.Replace("\n", "<br>") + "</td></tr></table><p>That is all.</p>", ""));
                    var converted = Converter.Run(new[] { mailDir }, engine, null, new ConvertOptions(TimeZone: "UTC"), null, new MailRenderer());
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

                // A Word document, converted by the Word on this computer if it has one. Word's own saved settings are read before and after.
                {
                    var word = new WordConverter();
                    if (!withWord) output.WriteLine("SKIP  The conversion of a Word document was left out, as asked with '--no-word'. Word was not started and its settings were not read.");
                    else if (!word.Installed) output.WriteLine("SKIP  Word is not installed on this computer, so the conversion of a Word document was not tried.");
                    else
                    {
                        output.WriteLine();
                        output.WriteLine("The next part starts Microsoft Word, hidden, to convert an invented letter, and closes it again.");
                        output.WriteLine("It reads the values Word keeps in the registry under its Options and Security keys, before and after, to see");
                        output.WriteLine("that none has changed. It changes none of them. It does not look at Word's other settings.");
                        output.WriteLine("To leave this part out, run: Annexsure selftest --no-word");
                        string wordDir = Path.Combine(dir, "word");
                        Directory.CreateDirectory(wordDir);
                        string letter = Path.Combine(wordDir, "Invented letter.docx");
                        using (var zip = new System.IO.Compression.ZipArchive(new FileStream(letter, FileMode.CreateNew), System.IO.Compression.ZipArchiveMode.Create))
                        {
                            void Put(string name, string xml) { using var s = new StreamWriter(zip.CreateEntry(name).Open()); s.Write(xml); }
                            const string w = "xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
                            Put("[Content_Types].xml", "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"
                                + "<Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/></Types>");
                            Put("_rels/.rels", "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" "
                                + "Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
                            Put("word/document.xml", $"<w:document {w}><w:body><w:p><w:r><w:t>An invented letter about a fence.</w:t></w:r></w:p><w:p><w:r><w:t xml:space=\"preserve\">Dated: </w:t></w:r>"
                                + "<w:r><w:fldChar w:fldCharType=\"begin\"/></w:r><w:r><w:instrText xml:space=\"preserve\"> DATE \\@ \"d MMMM yyyy\" </w:instrText></w:r><w:r><w:fldChar w:fldCharType=\"separate\"/></w:r>"
                                + "<w:r><w:t>1 January 2020</w:t></w:r><w:r><w:fldChar w:fldCharType=\"end\"/></w:r></w:p></w:body></w:document>");
                        }
                        string printBefore = Builder.Sha256(letter);
                        int wordsBefore = System.Diagnostics.Process.GetProcessesByName("WINWORD").Length;
                        var settingsBefore = WordSettings();
                        var dataBefore = WordSettings("Data");
                        string normal = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Templates", "Normal.dotm");
                        DateTime? normalBefore = File.Exists(normal) ? File.GetLastWriteTimeUtc(normal) : null;
                        var wordRun = Converter.Run(new[] { wordDir }, engine, word, new ConvertOptions(), null, null);
                        var settingsAfter = WordSettings();
                        string wordLog = string.Join("\n", wordRun.Log);
                        string letterPdf = wordRun.OutputFolder == null ? "" : Path.Combine(wordRun.OutputFolder, "Invented letter (from docx).pdf");
                        Ok(wordRun.ExitCode == 0 && File.Exists(letterPdf) && engine.Inspect(letterPdf).Pages.Count == 1 && Builder.Sha256(letter) == printBefore,
                           "the Word on this computer converts an invented letter to a PDF of one page, and the letter itself is unchanged" + (wordRun.ExitCode == 0 ? "" : " - " + wordLog.Split('\n').FirstOrDefault(l => l.Contains("NOT CONVERTED"))));
                        string letterText = File.Exists(letterPdf) ? string.Concat(MailRenderer.ReadBack(letterPdf)).Replace(" ", "") : "";
                        Ok(letterText.Contains("1January2020") && !letterText.Contains(DateTime.Now.ToString("yyyy")) || letterText.Length == 0 && File.Exists(letterPdf),
                           letterText.Length == 0 ? "the letter's PDF was made (its text is stored in a way this check does not read, so the date in it was not checked)"
                               : "the date field shows the date last saved (1 January 2020), not today's: the field was locked before Word opened the copy");
                        var differing = settingsBefore.Keys.Union(settingsAfter.Keys).Where(k => settingsBefore.GetValueOrDefault(k) != settingsAfter.GetValueOrDefault(k)).OrderBy(k => k, StringComparer.Ordinal).ToList();
                        // The message says what was compared and no more. Word keeps settings in other places too, and those are not part of this check.
                        Ok(differing.Count == 0, $"the {settingsBefore.Count} values Word keeps for this user in the registry under its Options and Security keys "
                            + @"(HKEY_CURRENT_USER\Software\Microsoft\Office\<version>\Word\Options and ...\Word\Security) are each the same after the conversion as before it. "
                            + "Nothing else was compared: not Word's other keys, not settings shared by all of Office, not settings made by policy, and not the Normal template"
                            + (differing.Count == 0 ? "" : " - changed: " + string.Join(", ", differing.Take(8))));
                        // Two more places, looked at and reported but not made a condition: Word writes to both of its own accord on closing.
                        var dataAfter = WordSettings("Data");
                        int dataChanged = dataBefore.Keys.Union(dataAfter.Keys).Count(k => dataBefore.GetValueOrDefault(k) != dataAfter.GetValueOrDefault(k));
                        output.WriteLine(dataBefore.Count + dataAfter.Count == 0 ? "NOTE  Word keeps nothing under its Data key for this user, so there was nothing there to look at."
                            : dataChanged == 0 ? $"NOTE  For information, not part of the check: the {dataBefore.Count} value(s) under Word's Data key, where Word keeps many options as one value, are also the same as before."
                            : $"NOTE  For information, not part of the check: {dataChanged} value(s) under Word's Data key differ from before. Word writes there of its own accord when it closes (the size and place of its window, among other things), so this alone does not show that a setting was changed.");
                        DateTime? normalAfter = File.Exists(normal) ? File.GetLastWriteTimeUtc(normal) : null;
                        output.WriteLine(normalBefore == null && normalAfter == null ? "NOTE  For information, not part of the check: there is no Normal template where Word ordinarily keeps it, before or after."
                            : normalBefore == normalAfter ? "NOTE  For information, not part of the check: the Normal template was not written to during the conversion."
                            : "NOTE  For information, not part of the check: the Normal template was written to, or made, during the conversion. Compare it with a copy if that matters.");
                        Ok(System.Diagnostics.Process.GetProcessesByName("WINWORD").Length == wordsBefore, "the copy of Word that was started for the conversion is closed again");
                    }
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
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{result.OutputFolder}\"") { UseShellExecute = true }); }
                catch { /* opening the folder is a convenience only */ }
            }
        }
        catch (Exception e) { output.WriteLine(e.ToString()); failed++; }
        output.WriteLine();
        output.WriteLine(failed == 0 ? "SELF-TEST PASSED (now check the pages by eye)" : $"{failed} SELF-TEST CHECK(S) FAILED");
        output.WriteLine($"Test folder (safe to delete): {dir}");
        return failed == 0 ? 0 : 1;
    }

    /// <summary>
    /// Every value Word keeps in the registry for this user under the keys named (its Options and Security keys where none is named),
    /// for every version of Office the user has, each reduced to a fingerprint. Read only: nothing is written.
    /// </summary>
    static Dictionary<string, string> WordSettings(params string[] keys)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        void Walk(Microsoft.Win32.RegistryKey key, string path)
        {
            foreach (string name in key.GetValueNames())
            {
                object? value = key.GetValue(name, null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames);
                byte[] bytes = value switch { byte[] b => b, string[] many => System.Text.Encoding.UTF8.GetBytes(string.Join("\n", many)), null => Array.Empty<byte>(), _ => System.Text.Encoding.UTF8.GetBytes(value.ToString() ?? "") };
                found[path + "\\" + name] = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes));
            }
            foreach (string sub in key.GetSubKeyNames())
            {
                using var child = key.OpenSubKey(sub, false);
                if (child != null) Walk(child, path + "\\" + sub);
            }
        }
        try
        {
            using var office = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Office", false);
            if (office == null) return found;
            foreach (string version in office.GetSubKeyNames())
                foreach (string part in keys.Length > 0 ? keys : new[] { "Options", "Security" })
                {
                    using var key = office.OpenSubKey(version + @"\Word\" + part, false);
                    if (key != null) Walk(key, version + @"\Word\" + part);
                }
        }
        catch (Exception e) when (e is System.Security.SecurityException || e is UnauthorizedAccessException || e is IOException) { }
        return found;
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
        using var doc = new PdfDocument();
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
        doc.Save(path);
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
