namespace AnnexureTools;

/// <param name="Recursive">Look in the folders inside a folder too.</param>
/// <param name="WorkRoot">Where an email's PDF and attachments are made before they are moved into place. Null: the computer's temporary folder.</param>
/// <param name="TimeZone">The zone an email's sent time is shown in. Null or empty: this computer's. See MailTime.Resolve.</param>
/// <param name="TimeZoneChosenBy">Where TimeZone came from, for the log.</param>
/// <param name="WaitForHeldFileMs">
/// How long, in thousandths of a second and for one email in all, a saved attachment that another program has open is waited for.
/// Security software opens a new file to examine it, and as a rule lets go within a moment.
/// </param>
public sealed record ConvertOptions(bool Recursive = false, string? WorkRoot = null,
    string? TimeZone = null, string TimeZoneChosenBy = "given with --timezone", int WaitForHeldFileMs = 3000);

/// <param name="LogFile">The log as a file. Null where it could not be written, or where no file was found to convert.</param>
public sealed record ConvertResult(int ExitCode, string? OutputFolder, List<string> Log, string? LogFile = null);

/// <summary>
/// Runs a whole conversion: finds the files, converts each into a new folder beside the sources, and writes a log.
/// Never overwrites, and never changes a source file.
/// </summary>
public static class Converter
{
    public const string FolderPrefix = "Converted to PDF";
    public const string LogName = "Conversion log.txt";
    /// <summary>The start of the name of the log of a run that converted nothing, which lies beside the sources.</summary>
    public const string NothingLogPrefix = "Conversion log";

    /// <summary>Word documents. This version does not convert them, open them or read them: it knows them by their names alone, so as to say what to do with one.</summary>
    static readonly HashSet<string> WordTypes = new(StringComparer.OrdinalIgnoreCase) { ".docx", ".docm", ".doc", ".rtf" };

    /// <summary>What is said of a Word document, wherever one is met.</summary>
    public const string WordAdvice = "This version does not convert Word documents. Open it in Word and save it as a PDF. "
        + "Word fills in an automatic date with today's date when it opens a document, so check every date in the PDF against the original.";

    /// <summary>The most attachments saved from one email. No real email comes near it; a file of a megabyte can be written to hold forty thousand.</summary>
    public const int MostAttachments = 1000;
    static readonly HashSet<string> MailTypes = new(StringComparer.OrdinalIgnoreCase) { ".eml", ".msg" };

    /// <summary>True for a file that has to become a PDF before it can go on a list: an email, which this command converts, or a Word document, for which it can only say what to do.</summary>
    public static bool NeedsConverting(string path) =>
        !Path.GetFileName(path).StartsWith("~$") && (WordTypes.Contains(Path.GetExtension(path)) || MailTypes.Contains(Path.GetExtension(path)));

    public static bool IsEmail(string path) => MailTypes.Contains(Path.GetExtension(path));

    public static bool IsWordDocument(string path) => !Path.GetFileName(path).StartsWith("~$") && WordTypes.Contains(Path.GetExtension(path));

    /// <summary>
    /// What a PDF was converted from, going by its name ('Reply (from eml).pdf'): "an email" or "a Word document".
    /// Null if the name does not say. This program makes none from a Word document; an earlier converter named its PDFs the same way.
    /// </summary>
    public static string? MadeFrom(string file)
    {
        var m = System.Text.RegularExpressions.Regex.Match(Path.GetFileName(file.Trim().Trim('"')), @"\(from (\w+)\)( \(\d+\))?\.pdf$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        return m.Groups[1].Value.ToLowerInvariant() switch
        {
            "docx" or "docm" or "doc" or "rtf" => "a Word document",
            "eml" or "msg" => "an email",
            _ => null,
        };
    }

    /// <param name="mail">Draws emails. Null: this computer cannot (the tests, or a build without Windows).</param>
    public static ConvertResult Run(IReadOnlyList<string> targets, IPdfEngine engine, ConvertOptions? options = null, DateTime? now = null, IMailRenderer? mail = null)
    {
        options ??= new ConvertOptions();
        var started = now ?? DateTime.Now;
        var log = new List<string> { $"Annexsure {Builder.Version} - converting to PDF", $"Run: {started:d MMMM yyyy HH:mm}", "" };
        WorkFolder.Sweep(options.WorkRoot);
        var passedOver = new List<(string Folder, string Why)>();
        var files = Gather(targets, options.Recursive, passedOver);
        // Said before anything else, and also where no email was found: an email that lies in a folder passed over is not converted, and a person must be able to see why.
        if (passedOver.Count > 0)
        {
            log.Add($"Folders inside that were passed over: {passedOver.Count}. No email in them was converted, and nothing in them was looked at.");
            log.AddRange(passedOver.Select(p => $"  '{p.Folder}': {p.Why}."));
            log.Add("");
        }
        if (files.Count == 0)
        {
            log.Add("No emails (.eml, .msg) were found. Nothing was converted.");
            return Finished(log, 1, null);
        }
        // Decided once, before anything is converted, so that a mistyped zone stops the run and is not found out file by file.
        MailZone? zone = null;
        if (files.Any(IsEmail))
        {
            zone = MailTime.Resolve(options.TimeZone, options.TimeZoneChosenBy);
            log.Add($"Where an email records a time zone, its sent time is shown in the time zone '{zone.Name}' ({zone.ChosenBy}; {MailTime.Offsets(zone.Zone, (now ?? DateTime.Now).Year)}), with the time as the email records it beneath.");
            log.Add("");
        }

        string first = Path.GetFullPath(targets[0].Trim('"'));
        string baseFolder = Directory.Exists(first) ? first : Path.GetDirectoryName(first) ?? ".";
        // The output folder is this run's own from the start. A name is taken by making the folder and then the log inside it, and the
        // log is made only if no file of that name is there: of two runs starting in the same moment, one gets it and the other moves
        // on to the next name. So no run puts a file in, or takes a file out of, a folder that another run is using.
        string outDir = "", logFile = "", folderFault = "";
        bool ownFolder = false;
        for (int n = 1; n < 10_000 && !ownFolder; n++)
        {
            outDir = Path.Combine(baseFolder, $"{FolderPrefix} {started:yyyy-MM-dd HHmm}" + (n == 1 ? "" : $" ({n})"));
            logFile = Path.Combine(outDir, LogName);
            if (Directory.Exists(outDir) || File.Exists(outDir)) continue;
            try
            {
                Directory.CreateDirectory(outDir);
                using (new FileStream(logFile, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { }
                ownFolder = true;
            }
            catch (IOException) when (File.Exists(logFile)) { }                                  // another run took this name in the same moment
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                // Nothing can be made here (the folder may not be written to, say). If the folder itself was made, it is empty, and is taken away again.
                folderFault = e.Message;
                try { Directory.Delete(outDir); } catch { }
                break;
            }
        }
        if (!ownFolder && folderFault.Length == 0) folderFault = "no unused name was found for it";
        // The log is added to on disk as each file finishes, so that a run that is cut off leaves a record of what it had done.
        int saved = 0;
        string logFault = "";
        void Save()
        {
            // Every line passes through the one function that makes it fit to be a line: nothing an email says of itself can end one line and begin another.
            for (int i = saved; i < log.Count; i++) log[i] = LogText.Line(log[i]);
            if (!ownFolder) return;
            try
            {
                File.AppendAllLines(logFile, log.Skip(saved));
                saved = log.Count;
                logFault = "";
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { logFault = e.Message; }
        }
        Save();
        int done = 0, failed = 0;
        if (!ownFolder)
        {
            // With nowhere to put a PDF, no conversion is begun: no email is drawn.
            log.Add($"The output folder could not be made in '{baseFolder}' ({folderFault}). Nothing was converted. Copy the files to a folder that can be written to, and convert them there.");
            log.Add("");
            foreach (var source in files)
            {
                log.Add(Path.GetFileName(source));
                log.Add("  NOT CONVERTED: the output folder could not be made.");
                log.Add("");
                failed++;
            }
            files = new List<string>();
        }
        foreach (var source in files)
        {
            string name = Path.GetFileName(source), ext = Path.GetExtension(source).ToLowerInvariant();
            string outPdf = Builder.Unique(Path.Combine(outDir, $"{Text.SafeFileName(Path.GetFileNameWithoutExtension(name))} (from {ext.TrimStart('.')}).pdf"));
            log.Add(name);
            // Saved at once, before the conversion: if the program is ended part-way, the log on disk says which file was in hand.
            Save();
            // A Word document is known by its name and left entirely alone: it is not opened, read or fingerprinted.
            if (!IsEmail(source))
            {
                failed++;
                log.Add("  NOT CONVERTED: " + WordAdvice);
                log.Add("");
                Save();
                continue;
            }
            // What this file's conversion puts beside the PDF, so that all of it can be taken away again if the conversion fails later.
            var placed = new List<string>();
            // A working folder that could not be deleted when the conversion ended, whichever way it ended.
            var left = new List<string>();
            try
            {
                string before = Builder.Sha256(source);
                log.Add($"  source fingerprint (SHA-256): {before}");
                var notes = ConvertMail(source, outPdf, mail, zone!, options, placed, left);
                int pages = engine.Inspect(outPdf).Pages.Count;
                if (Builder.Sha256(source) != before) notes.Add("CHECK THIS FILE: the source file changed while it was being converted.");
                log.Add($"  -> {Path.GetFileName(outPdf)} ({pages} page(s))  {Builder.Sha256(outPdf)}");
                log.AddRange(notes.Select(n => "  note: " + n));
                done++;
            }
            catch (Exception e)
            {
                failed++;
                log.Add(e switch
                {
                    ToolException => $"  NOT CONVERTED: {e.Message}.",
                    IOException or UnauthorizedAccessException => $"  NOT CONVERTED: the file is open in another program or could not be read ({e.Message}).",
                    _ => $"  NOT CONVERTED (unexpected error): {e.GetType().Name}: {e.Message}",
                });
                // Removes only a PDF that this run put there: the name was unused a moment ago.
                try { if (File.Exists(outPdf)) File.Delete(outPdf); } catch { }
                // The same holds for a folder of attachments: it was made by this run, under a name that was unused.
                foreach (var folder in placed) try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch { }
                // On success the notes say this. After a failure it must be said here, or a copy of the document would lie in the temporary folder unremarked.
                foreach (var folder in left) log.Add("  " + LeftBehind(folder));
            }
            log.Add("");
            Save();
        }
        log.Add($"Converted: {done}.  Not converted: {failed}.");
        if (done > 0)
        {
            log.Add("");
            log.Add("Check each PDF against its original before using it. The original file remains the record.");
        }
        Save();
        if (done == 0)
        {
            // Nothing was made, so the folder is taken away again: the log this run kept in it, and then the folder if that leaves it empty.
            if (ownFolder)
            {
                try { File.Delete(logFile); } catch { }
                try { Directory.Delete(outDir); } catch { }
            }
            // With no output folder to hold it, the log goes beside the sources as one file, so that what failed and why is on record.
            // It is the only thing such a run leaves, and it never takes the place of a file already there.
            string alone = Builder.Unique(Path.Combine(baseFolder, $"{NothingLogPrefix} {started:yyyy-MM-dd HHmm} (nothing converted).txt"));
            try
            {
                using (var file = new StreamWriter(new FileStream(alone, FileMode.CreateNew, FileAccess.Write, FileShare.None)))
                    foreach (var line in log) file.WriteLine(line);
                return Finished(log, 1, null, alone);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                log.Add("");
                log.Add($"This log could not be saved as a file beside the sources ({e.Message}). It is shown here only.");
                return Finished(log, 1, null);
            }
        }
        if (logFault.Length > 0)
        {
            log.Add("");
            log.Add($"The last part of this log could not be saved to '{logFile}' ({logFault}). It is shown here in full.");
        }
        return Finished(log, failed == 0 ? 0 : 1, outDir, logFile);
    }

    /// <summary>The result of a run. Every line of its log, also one added after the log was last saved, has passed through LogText.Line.</summary>
    static ConvertResult Finished(List<string> log, int exitCode, string? outputFolder, string? logFile = null)
    {
        for (int i = 0; i < log.Count; i++) log[i] = LogText.Line(log[i]);
        return new ConvertResult(exitCode, outputFolder, log, logFile);
    }

    /// <summary>
    /// An email: read it, set out its page, have the page drawn, check the finished PDF's text against the email's,
    /// and save its attachments in a folder beside the PDF. The attachments are saved as they are, not converted.
    /// </summary>
    /// <summary>A file's fingerprint, or null if the file is no longer there: a saved attachment can be taken away by security software at any moment.</summary>
    public static string? FingerprintIfThere(string path)
    {
        try { return Builder.Sha256(path); }
        catch (Exception e) when (e is FileNotFoundException || e is DirectoryNotFoundException) { return null; }
    }

    /// <summary>
    /// Does something to a file that another program may have open, and if it has, tries again for a short while: security software
    /// opens a new file to examine it, and as a rule lets go within a moment. True once it is done. False if the file was still held
    /// when the time allowed ran out. 'leftMs' is the time still allowed, and is shared by all the files of one email, so that an email
    /// of many held files is not waited on for each of them. A file that is gone is not a file held: that fault is passed on as it is.
    /// </summary>
    public static bool TryThoughHeld(Action work, ref int leftMs)
    {
        for (int pause = 50; ; pause = Math.Min(pause * 2, 400))
        {
            try { work(); return true; }
            catch (Exception e) when ((e is IOException || e is UnauthorizedAccessException) && e is not FileNotFoundException && e is not DirectoryNotFoundException)
            {
                if (leftMs <= 0) return false;
                int wait = Math.Min(pause, leftMs);
                Thread.Sleep(wait);
                leftMs -= wait;
            }
        }
    }

    static string LeftBehind(string folder) => $"CHECK: the working folder could not be deleted ({folder}). Delete that folder, or run the program again, which removes it.";

    /// <summary>Looks, once a working folder has been disposed of, whether it is still there, and records it if so.</summary>
    sealed class AfterWork : IDisposable
    {
        readonly List<string> _left;
        public WorkFolder? Work;
        public List<string>? Notes;
        public AfterWork(List<string> left) => _left = left;
        public void Dispose()
        {
            if (Work is not { Left: true }) return;
            _left.Add(Work.Folder);
            Notes?.Add(LeftBehind(Work.Folder));
        }
    }

    static List<string> ConvertMail(string source, string outPdf, IMailRenderer? renderer, MailZone zone, ConvertOptions options, List<string> placed, List<string> left)
    {
        var mail = Path.GetExtension(source).Equals(".msg", StringComparison.OrdinalIgnoreCase) ? MsgReader.Read(source) : EmlReader.Read(source);
        if (renderer == null) throw new ToolException("emails can be turned into PDFs only by the Windows program");
        if (mail.Attachments.Count > MostAttachments)
            throw new ToolException($"the email holds {mail.Attachments.Count:N0} attachments, which is more than this program saves from one email ({MostAttachments:N0}), so it was not converted and none was saved");

        bool fromHtml = mail.HtmlBody.Trim().Length > 0;
        var body = fromHtml ? MailHtml.FromHtml(mail.HtmlBody, mail.Attachments, renderer.CanDraw, renderer.OnlyFirstFrame) : MailHtml.FromText(mail.TextBody);
        // An HTML body that came to nothing, or that was cut short by an element it never closes, is not relied on where
        // the email also carries its words as plain text: the page is drawn from the plain text, in full.
        // What was found in the HTML is still said in the log then: 'inHtml' is the reading of the HTML, whichever body the page is drawn from.
        string cutShortBy = "";
        bool htmlWordsUnseen = false;
        var inHtml = body;
        if (fromHtml && (body.Blocks.Count == 0 || body.CutShortBy.Length > 0) && mail.TextBody.Trim().Length > 0)
        {
            cutShortBy = body.CutShortBy;
            htmlWordsUnseen = cutShortBy.Length == 0 && MailHtml.HoldsAnyWords(mail.HtmlBody);
            body = MailHtml.FromText(mail.TextBody);
            fromHtml = false;
        }
        // A picture drawn in the body is part of the page. Everything else that came with the email is an attachment.
        // It is the part that was drawn that is left out, not every part of the same content ID: two parts can share one.
        var attachments = mail.Attachments.Where(a => !body.Drawn.Any(d => ReferenceEquals(d, a))).ToList();
        var toSave = attachments.Where(a => a.Data.Length > 0).ToList();

        var notes = new List<string>();
        // Declared first, so that it looks only after the working folder below has been disposed of.
        using var after = new AfterWork(left) { Notes = notes };
        using var work = new WorkFolder(options.WorkRoot);
        after.Work = work;
        // Everything is made in a folder apart, and moved beside the user's documents only when the PDF is finished.
        string staging = Path.Combine(work.Folder, "attachments");
        var savedAs = AttachmentFiles.Save(toSave, staging);
        var page = MailLayout.Build(mail, zone, toSave, savedAs, body, fromHtml, attachments.Where(a => a.AttachedEmail || a.LinkedOnly).ToList(), renderer.CanWrite);
        string made = Path.Combine(work.Folder, "made.pdf");
        var blocks = MailLayout.WithoutOversizeTables(page.Blocks, out int tablesSetOut);
        var readBack = renderer.Render(blocks, page.Title, made);
        if (!File.Exists(made)) throw new ToolException("the PDF was not written");
        var check = MailLayout.Check(blocks, readBack);
        // A PDF that does not give back every word is not handed over. Where the page has a table, the likeliest cause is a row too
        // tall for a page, which the rule above only estimates: the page is drawn once more with every table set out as paragraphs.
        string firstProblem = "";
        int tablesRedrawn = 0;
        if (!check.Passed && blocks.OfType<MailTable>().Any())
        {
            firstProblem = check.Problem;
            File.Delete(made);
            blocks = MailLayout.WithoutOversizeTables(page.Blocks, out tablesRedrawn, every: true);
            readBack = renderer.Render(blocks, page.Title, made);
            if (!File.Exists(made)) throw new ToolException("the PDF was not written");
            check = MailLayout.Check(blocks, readBack);
        }
        if (!check.Passed)
            throw new ToolException("the text check failed" + (firstProblem.Length > 0 ? ", and failed again when the page was drawn again with every table set out as paragraphs" : "")
                + $": {check.Problem}. Text that the PDF places beyond the edges of a page is not counted as read back. A PDF that does not give back every word of the email, in order, is not handed over, "
                + "so no PDF was made of it and its attachments were not saved. Open the email in a mail program and print it to a PDF from there, and check that PDF against the email");

        Directory.CreateDirectory(Path.GetDirectoryName(outPdf)!);
        File.Move(made, outPdf);
        string folder = "";
        var unmarked = new List<string>();
        // Saved attachments that were gone before they could be put in their place or fingerprinted, most likely taken away by security
        // software that judged them harmful. That is noted, and is no reason to fail the email: the PDF and the others are sound.
        var gone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Saved attachments that another program had open, and kept open for longer than is waited: one that could not be moved into its place, which is
        // left out, and one that was moved and could not then be read, which stays in its place without a fingerprint. Neither is a reason to fail the email.
        var heldBack = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unread = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int leftMs = Math.Max(0, options.WaitForHeldFileMs);
        const string NoFingerprint = "NO FINGERPRINT: the file is in its place, but another program had it open and it could not be read";
        var prints = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (savedAs.Count > 0)
        {
            folder = Builder.Unique(Path.Combine(Path.GetDirectoryName(outPdf)!, Path.GetFileNameWithoutExtension(outPdf) + " - attachments"));
            placed.Add(folder);
            try
            {
                Directory.CreateDirectory(folder);
                foreach (var name in savedAs)
                {
                    string from = Path.Combine(staging, name), to = Path.Combine(folder, name);
                    try { if (!TryThoughHeld(() => File.Move(from, to), ref leftMs)) { heldBack.Add(name); continue; } }
                    catch (Exception e) when (e is FileNotFoundException || e is DirectoryNotFoundException) { gone.Add(name); continue; }
                    // The mark goes with a file that is moved within one drive. Moved to another drive it may not, so it is looked for, and put on again if need be.
                    bool marked = AttachmentFiles.IsMarked(to) || AttachmentFiles.Mark(to);
                    string? print = null;
                    bool read = TryThoughHeld(() => print = FingerprintIfThere(to), ref leftMs);
                    if (print != null) prints[name] = print;
                    else if (!read && File.Exists(to)) { prints[name] = NoFingerprint; unread.Add(name); }
                    else { gone.Add(name); continue; }
                    if (!marked) unmarked.Add(name);
                }
                // With every attachment gone there is nothing to keep a folder for.
                if (prints.Count == 0)
                {
                    Directory.Delete(folder, true);
                    placed.Remove(folder);
                }
            }
            catch
            {
                // Removes only the folder this run made a moment ago: the name was unused.
                try { Directory.Delete(folder, true); } catch { }
                throw;
            }
        }

        // Only a time that was converted is said to be shown in the zone. One written without a zone is shown as written, and the email's own notes say so.
        // An email whose contents could not be read at all has no body that the page was drawn from, and the log does not say that it has.
        // Nor is a page said to be drawn from a plain-text body that the email has not got: one whose only body is rich text, or one with no body at all.
        // And an email whose body was read and gave nothing for the page (rich text that holds a picture and no words, say) is not said to hold no body.
        notes.Add((mail.NotRead.Length > 0 && body.Blocks.Count == 0 ? (mail.NotReadInLog.Length > 0 ? mail.NotReadInLog : "No body could be read, so the page was drawn without one.")
                : fromHtml ? "The page was drawn from the email's HTML body."
                : mail.TextFromRichText ? "The page was drawn from the words of the email's rich-text body, set out as plain text. "
                    + (mail.HtmlBody.Length > 0 ? "The file's HTML body holds no words, and the file holds no plain-text body." : "The file holds no HTML body and no plain-text body.")
                : mail.TextBody.Trim().Length == 0 ? "The email holds no body, so the page was drawn without one."
                : "The page was drawn from the email's plain-text body.")
            + (mail.Sent is DateTimeOffset sent && mail.SentHasZone ? $" The sent time is shown in the time zone '{zone.Name}' ({MailTime.OffsetAt(zone.Zone, sent)} on that date)." : ""));
        notes.Add($"Text check: all {check.Words:N0} words given to the page ({check.Characters:N0} characters) were read back from the finished PDF, in order.");
        if (firstProblem.Length > 0)
            notes.Add($"CHECK THIS FILE: with its tables drawn as tables, the PDF failed the text check ({firstProblem}), most likely because a row of a table was too tall for a page. "
                + $"The page was drawn again with every table ({tablesRedrawn} table(s)) set out as ordinary paragraphs, cell by cell in order, with a line across the page between one row and the next. "
                + "The text check above is of that second PDF, which is the one kept. Compare the PDF with the original email.");
        else if (tablesSetOut > 0)
            notes.Add($"{tablesSetOut} table(s) in the email had a cell too long to fit on a page as a table. The words of each such table were set out as ordinary paragraphs instead, cell by cell in order, "
                + "with a line across the page between one row and the next, so that they run on from page to page and none is lost off the foot of a page.");
        if (body.PicturesShown > 0) notes.Add($"Pictures drawn: {body.PicturesShown}, each from bytes inside the email.");
        if (body.FirstFrameOnly.Count > 0)
            notes.Add($"Pictures of which only the first frame is drawn: {body.FirstFrameOnly.Count} ({string.Join(", ", body.FirstFrameOnly.Select(n => n.StartsWith("a picture") ? n : $"'{n}'"))}). "
                + "Each holds more than one frame (a moving picture, say), and a page cannot move. One that came as a part of the email is also saved whole with the attachments.");
        if (body.PicturesNotShown.Count > 0)
            notes.Add($"Pictures not shown: {body.PicturesNotShown.Count} ("
                + string.Join(", ", body.PicturesNotShown.GroupBy(k => k).OrderBy(g => g.Key).Select(g => $"{g.Count()} {MailHtml.Describe(g.Key)}"))
                + "). Nothing was fetched or opened. A line on the page marks where each belongs.");
        if (body.PicturesTooLarge.Count > 0)
            notes.Add($"CHECK THIS FILE: {body.PicturesTooLarge.Count} picture(s) inside the email are too large for this program to draw: " + string.Join(", ", body.PicturesTooLarge.Take(12))
                + (body.PicturesTooLarge.Count > 12 ? $", and {body.PicturesTooLarge.Count - 12} more" : "")
                + $". A picture that has to be unpacked to be drawn is drawn only if it has no more than {PictureLimits.MostDots:N0} dots in all and {PictureLimits.MostDotsASide:N0} along a side. "
                + "A line on the page marks where each belongs. One that came as a part of the email is saved with the attachments; one written into the body is in the original email only.");
        if (body.PicturesNotDrawn > 0) notes.Add($"CHECK THIS FILE: {body.PicturesNotDrawn} picture(s) inside the email are of a kind this program cannot draw. A line on the page marks where each belongs, and each is saved with the attachments.");
        if (cutShortBy.Length > 0)
            notes.Add($"CHECK THIS FILE: the email's HTML {cutShortBy}. The page was drawn from the email's plain-text version instead, in full. "
                + "It has the email's words without their formatting, and any pictures in the HTML are not shown: those inside the email are saved with the attachments. Compare the PDF with the original email.");
        if (htmlWordsUnseen)
            notes.Add("CHECK THIS FILE: the email's HTML body holds words, but none that this program could put on a page. The page was drawn from the email's plain-text version instead, in full. "
                + "A mail program shows the HTML, and the plain-text version may not say the same. The notes below say what was found in the HTML. Compare the PDF with the original email.");
        if (body.CutShortBy.Length > 0)
            notes.Add($"CHECK THIS FILE: the email's HTML {body.CutShortBy}. What follows was left out of the page. Compare the PDF with the original email.");
        // Beyond a depth that no real email has, an element's words are read and nothing else about it. A reader must know, because what is hidden there is then on the page.
        if (body.PassedOverTooDeep > 0)
            notes.Add($"CHECK THIS FILE: the email's HTML has more than {MailBody.DeepestRead} elements open at once, one inside another. Beyond that depth this program reads an element's words and nothing else about it, "
                + $"and {body.PassedOverTooDeep:N0} element(s) were passed over in that way. Text that the email hides, strikes through, raises, or lowers there was not read as such, and is on the page as ordinary words. "
                + "Where a link there leads is not written, and the page may differ from the email in other ways from that place on. "
                + (body.FirstWordsTooDeep.Count > 0 ? "The words that follow the first such place: " + string.Join(", ", body.FirstWordsTooDeep.Select(w => $"'{w}'")) + ". " : "")
                + "Compare the PDF with the original email.");
        // These are about the HTML, and are said whether the page was drawn from it or, in its stead, from the plain text.
        if (inHtml.LeftOutElements.Count > 0)
            notes.Add($"CHECK THIS FILE: words inside {inHtml.LeftOutElements.Values.Sum()} element(s) of a kind this program does not draw were left out of the page ("
                + string.Join(", ", inHtml.LeftOutElements.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => $"'{e.Key}': {e.Value}")) + "). Compare the PDF with the original email.");
        if (inHtml.ForOneProgramOnly > 0)
            notes.Add($"CHECK THIS FILE: {inHtml.ForOneProgramOnly} passage(s) that the email wrote for one mail program only (inside a conditional comment) were left out of the page. "
                + "A mail program of that kind may show them. Compare the PDF with the original email.");
        // A hidden passage that holds words is said to, with the first of its words: the words are in the email, though a reader of it does not ordinarily see them.
        // One that is more than a line of words marks the file: an element never closed takes in all that follows it, and one holding blocks of its own may hide what a reader is shown.
        if (inHtml.HiddenWithWords > 0)
            notes.Add((inHtml.HiddenNeverClosed + inHtml.HiddenHoldingBlocks > 0 ? "CHECK THIS FILE: " : "")
                + $"{inHtml.HiddenWithWords} passage(s) holding words are marked in the email as not to be displayed, and were left out of the page, as a mail program leaves them out. "
                + $"They hold {inHtml.HiddenWordCount:N0} word(s): " + string.Join(", ", inHtml.FirstHiddenWords.Select(w => $"'{w}'"))
                + (inHtml.HiddenWordCount > inHtml.FirstHiddenWords.Count ? $" (the first {inHtml.FirstHiddenWords.Count})" : "") + "."
                + (inHtml.HiddenNeverClosed > 0 ? $" {inHtml.HiddenNeverClosed} of them began at an element that the email never closed, so everything after it, to the end of the element around it or of the email, was hidden with it." : "")
                + (inHtml.HiddenHoldingBlocks > 0 ? $" {inHtml.HiddenHoldingBlocks} of them hold paragraphs or other blocks of their own, which is more than a line of words kept out of sight." : "")
                + (inHtml.HiddenNeverClosed + inHtml.HiddenHoldingBlocks > 0 ? " Compare the PDF with the original email." : ""));
        // Words struck through are on the page between marks, not with a line through them. A reader must know that, and which they are.
        if (body.StruckPassages > 0)
            notes.Add($"CHECK THIS FILE: {body.StruckPassages} passage(s) of the email are struck through. This program cannot draw a line through words, so each is shown on the page as "
                + $"'{MailBody.StruckOpens}...{MailBody.StruckCloses}'. They hold {body.StruckWordCount:N0} word(s): " + string.Join(", ", body.FirstStruckWords.Select(w => $"'{w}'"))
                + (body.StruckWordCount > body.FirstStruckWords.Count ? $" (the first {body.FirstStruckWords.Count})" : "") + ". Compare the PDF with the original email.");
        // A style sheet is not read. One that holds the setting that strikes text through may strike words that are then on the page as ordinary words.
        if (body.StyleSheetsThatStrike > 0)
            notes.Add("CHECK THIS FILE: a style sheet in the email holds the setting that strikes text through ('line-through'). This program does not read style sheets, so it cannot tell which words "
                + "the email strikes through in that way, if any: they are on the page as ordinary words, with no mark. Compare the PDF with the original email.");
        // A mark that turns the order of the letters about is dropped, and the page has the letters as they are stored. A reader of the email sees them the other way about.
        var itsLines = new[] { mail.Subject, mail.From, mail.Sender, mail.ReplyTo, mail.To, mail.Cc, mail.Bcc };
        int turnedInLines = itsLines.Sum(TurnedAbout.Count), turnedInNames = mail.Attachments.Sum(a => TurnedAbout.Count(a.Name));
        if (turnedInLines + body.OrderTurned + turnedInNames > 0)
        {
            string first = itsLines.Select(TurnedAbout.After).Append(body.FirstTurned).Concat(mail.Attachments.Select(a => TurnedAbout.After(a.Name))).FirstOrDefault(letters => letters.Length > 0) ?? "";
            var where = new List<string>();
            if (turnedInLines > 0) where.Add($"in the subject or the addresses: {turnedInLines:N0}");
            if (body.OrderTurned > 0) where.Add($"in the body: {body.OrderTurned:N0}");
            if (turnedInNames > 0) where.Add($"in the name of an attachment: {turnedInNames:N0}");
            notes.Add($"{turnedInLines + body.OrderTurned + turnedInNames:N0} place(s) in the email hold a mark or an instruction that turns the order of the letters after it about, so that a mail program shows them from right to left "
                + $"({string.Join("; ", where)}). This program drops it and writes the letters in the order the email stores them, which is not the order a reader of the email sees. "
                + (first.Length > 0 ? $"The letters after the first of them, as stored: {LogText.Quoted(first)}. " : "") + "Compare the PDF with the original email.");
        }
        if (body.RaisedOrLowered > 0)
            notes.Add($"{body.RaisedOrLowered} piece(s) of raised or lowered text hold figures. So that they are not read as part of the figures beside them, raised text is written after '^' and lowered text after '_' "
                + "(a raised 2 after 'm' as 'm^2', a lowered 2 in the formula for water as 'H_2O').");
        if (inHtml.HiddenPassages > inHtml.HiddenWithWords)
            notes.Add($"{inHtml.HiddenPassages - inHtml.HiddenWithWords} passage(s) that the email marks as not to be displayed, and that hold no words, were left out, as a mail program leaves them out.");
        if (prints.Count > 0)
        {
            notes.Add($"Attachments, saved as they are (not converted) in '{Path.GetFileName(folder)}':");
            for (int i = 0; i < savedAs.Count; i++)
                notes.Add($"  {i + 1}. {savedAs[i]}  ({MailLayout.Size(toSave[i].Data.Length)})  {(prints.TryGetValue(savedAs[i], out var print) ? print
                    : heldBack.Contains(savedAs[i]) ? "NOT SAVED: another program had the file open, and it could not be put in its place" : "NOT SAVED: the file was gone before it could be put in its place")}"
                    + (savedAs[i] != toSave[i].Name ? $"  [named '{MailHtml.Clean(toSave[i].Name).Replace('\n', ' ')}' in the email]" : ""));
        }
        else notes.Add(attachments.Count == 0 ? "Attachments: none." : "Attachments: none was saved. The notes below say why.");
        if (gone.Count > 0)
            notes.Add($"CHECK THIS FILE: {gone.Count} attachment(s) were saved and were then gone before they could be put beside the PDF or fingerprinted: "
                + string.Join(", ", savedAs.Where(gone.Contains).Select(n => $"'{n}'")) + ". The likeliest cause is security software on this computer taking away a file it judged harmful. "
                + "The page still lists each as an attachment, since the email holds it. Nothing else of the conversion is affected. To get the file, open the original email.");
        string waited = $"{Math.Max(0, options.WaitForHeldFileMs) / 1000.0:0.#} second(s)";
        if (heldBack.Count > 0)
            notes.Add($"CHECK THIS FILE: {heldBack.Count} attachment(s) were saved, and could not then be put beside the PDF, because another program had the file open and did not let go of it in the time this program waits ({waited} for one email): "
                + string.Join(", ", savedAs.Where(heldBack.Contains).Select(n => $"'{n}'")) + ". The likeliest cause is security software on this computer examining the file. Each was left out. "
                + "The page still lists each as an attachment, since the email holds it. Nothing else of the conversion is affected. To get the file, open the original email, or convert the email again.");
        if (unread.Count > 0)
            notes.Add($"CHECK THIS FILE: {unread.Count} attachment(s) were put in their place beside the PDF, but another program had the file open and its fingerprint could not be taken in the time this program waits ({waited} for one email): "
                + string.Join(", ", savedAs.Where(unread.Contains).Select(n => $"'{n}'")) + ". The likeliest cause is security software on this computer examining the file. "
                + "Each is there as it was saved, and this log cannot vouch for what it holds. Compare it with the attachment in the original email.");
        // A note that says whether a part of the email was saved was written as the email was read, by what the file holds. It is written again here,
        // by what is in its place beside the PDF: a part that is empty, or that was taken away or held back on its way there, was not saved.
        var savedUnder = savedAs;
        bool InItsPlace(MailAttachment a) => toSave.FindIndex(t => ReferenceEquals(t, a)) is int i and >= 0 && prints.ContainsKey(savedUnder[i]);
        foreach (var (at, write) in mail.NotesOnSaving) mail.Notes[at] = write(InItsPlace);
        // From here on, only the attachments that are in their place are spoken of.
        var emails = Enumerable.Range(0, savedAs.Count).Where(i => prints.ContainsKey(savedAs[i]) && (toSave[i].ContentType.Equals("message/rfc822", StringComparison.OrdinalIgnoreCase) || IsEmail(savedAs[i])))
            .Select(i => savedAs[i]).ToList();
        // Asked of each name as the email gave it, before the list is narrowed: several attachments of one name are saved under numbered names, and each of them counts.
        var madeHarmless = Enumerable.Range(0, savedAs.Count).Where(i => prints.ContainsKey(savedAs[i]) && AttachmentFiles.GivenHarmlessEnding(toSave[i].Name)).Select(i => savedAs[i]).ToList();
        savedAs = savedAs.Where(prints.ContainsKey).ToList();
        if (savedAs.Count > unmarked.Count)
            notes.Add((unmarked.Count == 0 ? "Each saved attachment is" : $"{savedAs.Count - unmarked.Count} of the {savedAs.Count} saved attachments are")
                + " marked as having come from the internet, as Windows marks a file that is downloaded, so that Windows and other programs take the same care with it.");
        if (unmarked.Count > 0)
            notes.Add($"CHECK THIS FILE: {unmarked.Count} saved attachment(s) could not be marked as having come from the internet, most likely because the drive they are on keeps no such marks: "
                + string.Join(", ", unmarked.Select(n => $"'{n}'")) + ". Windows will give no warning before opening one. Take the care due to any file that came with an email.");
        if (madeHarmless.Count > 0)
            notes.Add($"CHECK THIS FILE: {madeHarmless.Count} attachment(s) are of a kind that Windows acts on when the file is opened, or when its folder is merely looked at (a shortcut, a script, a program, and the like). "
                + $"Each was saved with '{AttachmentFiles.HarmlessEnding}' added to the end of its name, so that Windows does nothing with it: " + string.Join(", ", madeHarmless.Select(n => $"'{n}'"))
                + ". The file's contents are unchanged. Do not take the ending off unless the file is known to be safe.");
        foreach (string name in emails)
            notes.Add($"Attachment '{name}' is itself an email. It was saved as it is. To convert it in its turn, drag it onto the program.");
        foreach (var a in attachments.Where(a => a.Note.Length > 0)) notes.Add($"Attachment '{MailHtml.Clean(a.Name).Replace('\n', ' ')}': {a.Note}");
        foreach (var a in attachments.Where(a => a.Data.Length == 0 && a.Note.Length == 0)) notes.Add($"CHECK THIS FILE: the attachment '{MailHtml.Clean(a.Name).Replace('\n', ' ')}' is empty, so there was nothing to save.");
        notes.AddRange(mail.Notes);
        notes.AddRange(page.Notes);
        return notes;
    }

    /// <summary>
    /// The files to convert: those named, and those found in any folder named. A folder inside whose name begins as the name of one of this
    /// program's own output folders does is passed over, and nothing in it is looked at.
    /// </summary>
    /// <param name="passedOver">Each folder passed over is added here, by where it lies in the folder given, with why it was passed over, for the log.</param>
    static List<string> Gather(IReadOnlyList<string> targets, bool recursive, List<(string Folder, string Why)> passedOver)
    {
        var files = new List<string>();
        void Folder(string dir, string shown)
        {
            files.AddRange(Directory.GetFiles(dir).Where(NeedsConverting).OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase));
            if (!recursive) return;
            foreach (var sub in Directory.GetDirectories(dir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileName(sub);
                bool ofEmails = name.StartsWith(FolderPrefix, StringComparison.OrdinalIgnoreCase), ofABundle = name.StartsWith("Output ", StringComparison.OrdinalIgnoreCase);
                if (!ofEmails && !ofABundle) Folder(sub, Path.Combine(shown, name));
                else passedOver.Add((Path.Combine(shown, name), ofEmails
                    ? $"its name begins '{FolderPrefix}', which is how this program names a folder of converted emails"
                    : "its name begins 'Output ', which is how this program names a bundle's output folder"));
            }
        }
        foreach (var raw in targets)
        {
            string target = Path.GetFullPath(raw.Trim('"'));
            if (Directory.Exists(target)) Folder(target, new DirectoryInfo(target).Name);
            else if (File.Exists(target)) files.Add(target);
            else throw new ToolException($"Not found: {target}");
        }
        return files;
    }
}
