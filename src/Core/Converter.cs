using System.Runtime.InteropServices;

namespace AnnexureTools;

/// <summary>What Word found and did. Converted is false when the document was left alone because it still has tracked changes or comments.</summary>
public sealed record WordOutcome(bool Converted, int Revisions, int Comments);

/// <summary>
/// Turns a Word document into a PDF using the Word installed on the computer. Core decides which documents may
/// be opened and where the PDF goes; this only carries that out.
/// </summary>
public interface IWordConverter
{
    /// <summary>Whether Word is installed on this computer.</summary>
    bool Installed { get; }

    /// <summary>
    /// Opens the document read-only in a hidden copy of Word started for the purpose, with macros off, writes the
    /// PDF and closes Word again, whatever happens. It must not change any setting that Word keeps from one run to
    /// the next. If the document has tracked changes or comments
    /// and markupAsFinal is false, nothing is written. Throws ToolException with a plain message if Word reports a
    /// problem. Core calls this on a thread of its own, and gives it a working copy, never the source.
    /// </summary>
    WordOutcome Convert(string document, string outPdf, bool markupAsFinal);

    /// <summary>
    /// Called from another thread when Convert has not come back in time, or the program is being closed: stops the
    /// copy of Word that Convert started.
    /// </summary>
    void Abandon();
}

/// <param name="Recursive">Look in the folders inside a folder too.</param>
/// <param name="WordMarkupAsFinal">Convert a Word document that still has tracked changes or comments, showing the text as if every change were accepted.</param>
/// <param name="WordTimeLimit">How long Word is given for one document before it is closed. Null: five minutes.</param>
/// <param name="WorkRoot">Where working copies are kept while Word has them open. Null: the computer's temporary folder.</param>
/// <param name="TimeZone">The zone an email's sent time is shown in. Null or empty: this computer's. See MailTime.Resolve.</param>
/// <param name="TimeZoneChosenBy">Where TimeZone came from, for the log.</param>
public sealed record ConvertOptions(bool Recursive = false, bool WordMarkupAsFinal = false, TimeSpan? WordTimeLimit = null, string? WorkRoot = null,
    string? TimeZone = null, string TimeZoneChosenBy = "given with --timezone");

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

    static readonly HashSet<string> WordTypes = new(StringComparer.OrdinalIgnoreCase) { ".docx", ".docm" };
    /// <summary>Known, but not converted: there is no way to check one of these for linked content before Word opens it.</summary>
    static readonly HashSet<string> OlderWordTypes = new(StringComparer.OrdinalIgnoreCase) { ".doc", ".rtf" };

    /// <summary>The most attachments saved from one email. No real email comes near it; a file of a megabyte can be written to hold forty thousand.</summary>
    public const int MostAttachments = 1000;
    static readonly HashSet<string> MailTypes = new(StringComparer.OrdinalIgnoreCase) { ".eml", ".msg" };

    /// <summary>True for a file this command deals with, including the kinds it can only explain how to prepare.</summary>
    public static bool NeedsConverting(string path) =>
        !Path.GetFileName(path).StartsWith("~$") && (WordTypes.Contains(Path.GetExtension(path)) || OlderWordTypes.Contains(Path.GetExtension(path)) || MailTypes.Contains(Path.GetExtension(path)));

    public static bool IsEmail(string path) => MailTypes.Contains(Path.GetExtension(path));

    public static bool IsOlderWordType(string path) => OlderWordTypes.Contains(Path.GetExtension(path));

    /// <summary>
    /// What a PDF was converted from, going by its name ('Letter (from docx).pdf'): "a Word document" or "an email".
    /// Null if the name does not say. PDFs made by the earlier converter are named the same way.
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
    public static ConvertResult Run(IReadOnlyList<string> targets, IPdfEngine engine, IWordConverter? word, ConvertOptions? options = null, DateTime? now = null, IMailRenderer? mail = null)
    {
        options ??= new ConvertOptions();
        var started = now ?? DateTime.Now;
        var log = new List<string> { $"Annexsure {Builder.Version} - converting to PDF", $"Run: {started:d MMMM yyyy HH:mm}", "" };
        WorkFolder.Sweep(options.WorkRoot);
        var files = Gather(targets, options.Recursive);
        if (files.Count == 0)
        {
            log.Add("No Word documents (.docx, .docm) or emails (.eml, .msg) were found. Nothing was converted.");
            return new ConvertResult(1, null, log);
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
            // Half an emoji left by itself (in a damaged email, say) cannot be written to a file: it is replaced by the mark for 'not a character'.
            for (int i = saved; i < log.Count; i++) log[i] = MailSymbols.Whole(log[i]);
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
            // With nowhere to put a PDF, no conversion is begun: Word is not started and no email is drawn.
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
            // What this file's conversion puts beside the PDF, so that all of it can be taken away again if the conversion fails later.
            var placed = new List<string>();
            // A working folder that could not be deleted when the conversion ended, whichever way it ended.
            var left = new List<string>();
            try
            {
                string before = Builder.Sha256(source);
                log.Add($"  source fingerprint (SHA-256): {before}");
                var notes = IsEmail(source) ? ConvertMail(source, outPdf, mail, zone!, options, placed, left) : ConvertWord(source, outPdf, word, options, left);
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
                return new ConvertResult(1, null, log, alone);
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                log.Add("");
                log.Add($"This log could not be saved as a file beside the sources ({e.Message}). It is shown here only.");
                return new ConvertResult(1, null, log);
            }
        }
        if (logFault.Length > 0)
        {
            log.Add("");
            log.Add($"The last part of this log could not be saved to '{logFile}' ({logFault}). It is shown here in full.");
        }
        return new ConvertResult(failed == 0 ? 0 : 1, outDir, log, logFile);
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

    static string LeftBehind(string folder) => $"CHECK: the working copy could not be deleted ({folder}). Delete that folder, or run the program again, which removes it.";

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
        string cutShortBy = "";
        if (fromHtml && (body.Blocks.Count == 0 || body.CutShortBy.Length > 0) && mail.TextBody.Trim().Length > 0)
        {
            cutShortBy = body.CutShortBy;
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
        var page = MailLayout.Build(mail, zone, toSave, savedAs, body, fromHtml, attachments.Where(a => a.AttachedEmail).ToList(), renderer.CanWrite);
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
                    try { File.Move(Path.Combine(staging, name), Path.Combine(folder, name)); }
                    catch (Exception e) when (e is FileNotFoundException || e is DirectoryNotFoundException) { gone.Add(name); continue; }
                    // The mark goes with a file that is moved within one drive. Moved to another drive it may not, so it is looked for, and put on again if need be.
                    bool marked = AttachmentFiles.IsMarked(Path.Combine(folder, name)) || AttachmentFiles.Mark(Path.Combine(folder, name));
                    if (FingerprintIfThere(Path.Combine(folder, name)) is string print) { prints[name] = print; if (!marked) unmarked.Add(name); }
                    else gone.Add(name);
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
        notes.Add($"The page was drawn from the email's {(fromHtml ? "HTML" : "plain-text")} body."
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
        if (body.PicturesNotDrawn > 0) notes.Add($"CHECK THIS FILE: {body.PicturesNotDrawn} picture(s) inside the email are of a kind this program cannot draw. A line on the page marks where each belongs, and each is saved with the attachments.");
        if (cutShortBy.Length > 0)
            notes.Add($"CHECK THIS FILE: the email's HTML {cutShortBy}. The page was drawn from the email's plain-text version instead, in full. "
                + "It has the email's words without their formatting, and any pictures in the HTML are not shown: those inside the email are saved with the attachments. Compare the PDF with the original email.");
        if (body.CutShortBy.Length > 0)
            notes.Add($"CHECK THIS FILE: the email's HTML {body.CutShortBy}. What follows was left out of the page. Compare the PDF with the original email.");
        if (body.LeftOutElements.Count > 0)
            notes.Add($"CHECK THIS FILE: words inside {body.LeftOutElements.Values.Sum()} element(s) of a kind this program does not draw were left out of the page ("
                + string.Join(", ", body.LeftOutElements.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => $"'{e.Key}': {e.Value}")) + "). Compare the PDF with the original email.");
        if (body.ForOneProgramOnly > 0)
            notes.Add($"CHECK THIS FILE: {body.ForOneProgramOnly} passage(s) that the email wrote for one mail program only (inside a conditional comment) were left out of the page. "
                + "A mail program of that kind may show them. Compare the PDF with the original email.");
        // A hidden passage that holds words is said to, with the first of its words: the words are in the email, though a reader of it does not ordinarily see them.
        if (body.HiddenWithWords > 0)
            notes.Add($"{body.HiddenWithWords} passage(s) holding words are marked in the email as not to be displayed, and were left out of the page, as a mail program leaves them out. "
                + $"They hold {body.HiddenWordCount:N0} word(s): " + string.Join(", ", body.FirstHiddenWords.Select(w => $"'{w}'"))
                + (body.HiddenWordCount > body.FirstHiddenWords.Count ? $" (the first {body.FirstHiddenWords.Count})" : "") + ".");
        if (body.HiddenPassages > body.HiddenWithWords)
            notes.Add($"{body.HiddenPassages - body.HiddenWithWords} passage(s) that the email marks as not to be displayed, and that hold no words, were left out, as a mail program leaves them out.");
        if (prints.Count > 0)
        {
            notes.Add($"Attachments, saved as they are (not converted) in '{Path.GetFileName(folder)}':");
            for (int i = 0; i < savedAs.Count; i++)
                notes.Add($"  {i + 1}. {savedAs[i]}  ({MailLayout.Size(toSave[i].Data.Length)})  {(prints.TryGetValue(savedAs[i], out var print) ? print : "NOT SAVED: the file was gone before it could be put in its place")}"
                    + (savedAs[i] != toSave[i].Name ? $"  [named '{MailHtml.Clean(toSave[i].Name).Replace('\n', ' ')}' in the email]" : ""));
        }
        else notes.Add(attachments.Count == 0 ? "Attachments: none." : "Attachments: none was saved. The notes below say why.");
        if (gone.Count > 0)
            notes.Add($"CHECK THIS FILE: {gone.Count} attachment(s) were saved and were then gone before they could be put beside the PDF or fingerprinted: "
                + string.Join(", ", savedAs.Where(gone.Contains).Select(n => $"'{n}'")) + ". The likeliest cause is security software on this computer taking away a file it judged harmful. "
                + "The page still lists each as an attachment, since the email holds it. Nothing else of the conversion is affected. To get the file, open the original email.");
        // From here on, only the attachments that are in their place are spoken of.
        var emails = Enumerable.Range(0, savedAs.Count).Where(i => prints.ContainsKey(savedAs[i]) && (toSave[i].ContentType.Equals("message/rfc822", StringComparison.OrdinalIgnoreCase) || IsEmail(savedAs[i])))
            .Select(i => savedAs[i]).ToList();
        savedAs = savedAs.Where(prints.ContainsKey).ToList();
        if (savedAs.Count > unmarked.Count)
            notes.Add((unmarked.Count == 0 ? "Each saved attachment is" : $"{savedAs.Count - unmarked.Count} of the {savedAs.Count} saved attachments are")
                + " marked as having come from the internet, as Windows marks a file that is downloaded, so that Windows and other programs take the same care with it.");
        if (unmarked.Count > 0)
            notes.Add($"CHECK THIS FILE: {unmarked.Count} saved attachment(s) could not be marked as having come from the internet, most likely because the drive they are on keeps no such marks: "
                + string.Join(", ", unmarked.Select(n => $"'{n}'")) + ". Windows will give no warning before opening one. Take the care due to any file that came with an email.");
        var madeHarmless = savedAs.Where(n => n.EndsWith(AttachmentFiles.HarmlessEnding, StringComparison.Ordinal) && AttachmentFiles.ActedOnByWindows(n[..^AttachmentFiles.HarmlessEnding.Length])).ToList();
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

    static List<string> ConvertWord(string source, string outPdf, IWordConverter? word, ConvertOptions options, List<string> left)
    {
        string ext = Path.GetExtension(source).ToLowerInvariant();
        if (OlderWordTypes.Contains(ext))
            throw new ToolException($"'{ext}' files are not converted. Open it in Word, save it as a Word Document (.docx), and convert that");
        if (!WordTypes.Contains(ext))
            throw new ToolException($"'{ext}' files are not converted");
        // Checked before Word sees it. A document that would make Word fetch something is never opened.
        var findings = WordCheck.Inspect(source);
        if (findings.Refusals.Count > 0) throw new ToolException(string.Join(". Also, ", findings.Refusals));
        if (word == null) throw new ToolException("Word documents can be converted only by the Windows program, using the Word installed on the computer");
        if (!word.Installed)
            throw new ToolException("Microsoft Word is not installed on this computer, so Word documents cannot be converted. Open the document on a computer that has Word and save it as a PDF there");

        // Word is given a copy with every field and linked object locked, never the source: see WordCheck.LockedCopy.
        WordOutcome outcome;
        var work = new WorkFolder(options.WorkRoot);
        // If the program is closed while Word is at work (its window closed, Ctrl+C, the user signing out), Word is
        // stopped and the copy removed on the way out. The program then closes as it was going to.
        void Tidy() { try { word.Abandon(); } catch { } work.Dispose(); }
        EventHandler leaving = (_, _) => Tidy();
        AppDomain.CurrentDomain.ProcessExit += leaving;
        var signals = new List<IDisposable>();
        foreach (var signal in new[] { PosixSignal.SIGINT, PosixSignal.SIGQUIT, PosixSignal.SIGHUP, PosixSignal.SIGTERM })
        {
            try { signals.Add(PosixSignalRegistration.Create(signal, _ => Tidy())); }
            catch (Exception e) when (e is PlatformNotSupportedException || e is IOException) { }
        }
        try
        {
            string copy = Path.Combine(work.Folder, Path.GetFileName(source));
            WordCheck.LockedCopy(source, copy);
            // Word writes the PDF beside the working copy. Only a finished PDF is moved to the output folder, so a
            // half-written one, and anything else Word leaves while it works, never reaches the user's documents.
            string made = Path.Combine(work.Folder, "made.pdf");
            outcome = RunWord(word, copy, made, options.WordMarkupAsFinal, options.WordTimeLimit ?? TimeSpan.FromMinutes(5));
            if (outcome.Converted)
            {
                if (!File.Exists(made)) throw new ToolException("Word finished without writing the PDF");
                Directory.CreateDirectory(Path.GetDirectoryName(outPdf)!);
                File.Move(made, outPdf);
            }
        }
        finally
        {
            AppDomain.CurrentDomain.ProcessExit -= leaving;
            foreach (var signal in signals) signal.Dispose();
            work.Dispose();
            if (work.Left) left.Add(work.Folder);
        }
        if (!outcome.Converted)
            throw new ToolException($"the document still has {outcome.Revisions} tracked change(s) and {outcome.Comments} comment(s). Accept or reject the changes and remove the comments first. "
                + "Or, if the solicitor responsible agrees, run 'Annexsure convert' on it with --word-markup-as-final added, which shows the text as if every change were accepted");
        var notes = new List<string>
        {
            "Converted by the Word installed on this computer, opened read-only, with macros off. None of Word's own settings was changed.",
            "The PDF was made from a working copy of the document, not from the document itself. Every field in the copy was locked first, because Word otherwise "
                + "fills in a date field with today's date as it opens a file. A date or the like therefore shows what was last saved. The copy was kept in this "
                + "computer's temporary folder while Word had it open, and " + (work.Left ? "is still there." : "was deleted afterwards."),
        };
        if (work.Left) notes.Add(LeftBehind(work.Folder));
        notes.AddRange(findings.Notes);
        if (outcome.Revisions > 0 || outcome.Comments > 0)
            notes.Add($"CHECK THIS FILE: {outcome.Revisions} tracked change(s) and {outcome.Comments} comment(s) were present. The PDF shows the text as if every change were accepted, without the comments.");
        return notes;
    }

    /// <summary>Runs Word on a thread of its own, so that a Word that stops answering can be given up on and closed.</summary>
    static WordOutcome RunWord(IWordConverter word, string copy, string outPdf, bool markupAsFinal, TimeSpan limit)
    {
        WordOutcome? outcome = null;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { outcome = word.Convert(copy, outPdf, markupAsFinal); }
            catch (Exception e) { error = e; }
        });
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(limit))
        {
            word.Abandon();
            thread.Join(TimeSpan.FromSeconds(15));
            string time = limit.TotalMinutes >= 1 ? $"{limit.TotalMinutes:0.#} minute(s)" : $"{limit.TotalSeconds:0.#} second(s)";
            throw new ToolException($"Word did not finish within {time}, so it was closed. The document may be asking a question that could not be shown: open it in Word to see");
        }
        if (error is ToolException) throw new ToolException(error.Message);
        if (error != null) throw new ToolException($"Word reported: {error.Message.Trim().TrimEnd('.')}");
        return outcome!;
    }

    /// <summary>The files to convert: those named, and those found in any folder named. Earlier output folders are passed over.</summary>
    static List<string> Gather(IReadOnlyList<string> targets, bool recursive)
    {
        var files = new List<string>();
        void Folder(string dir)
        {
            files.AddRange(Directory.GetFiles(dir).Where(NeedsConverting).OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase));
            if (!recursive) return;
            foreach (var sub in Directory.GetDirectories(dir).OrderBy(d => d, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileName(sub);
                if (!name.StartsWith(FolderPrefix, StringComparison.OrdinalIgnoreCase) && !name.StartsWith("Output ", StringComparison.OrdinalIgnoreCase)) Folder(sub);
            }
        }
        foreach (var raw in targets)
        {
            string target = Path.GetFullPath(raw.Trim('"'));
            if (Directory.Exists(target)) Folder(target);
            else if (File.Exists(target)) files.Add(target);
            else throw new ToolException($"Not found: {target}");
        }
        return files;
    }
}
