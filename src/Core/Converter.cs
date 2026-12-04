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
    /// Opens the document read-only in a hidden copy of Word started for the purpose, with macros and link updates
    /// off, writes the PDF and closes Word again, whatever happens. If the document has tracked changes or comments
    /// and markupAsFinal is false, nothing is written. Throws ToolException with a plain message if Word reports a
    /// problem. Core calls this on a thread of its own, and gives it a working copy, never the source.
    /// </summary>
    WordOutcome Convert(string document, string outPdf, bool markupAsFinal);

    /// <summary>
    /// Called from another thread when Convert has not come back in time, or the program is being closed: stops the
    /// copy of Word that Convert started, and makes sure the user's own Word settings are as they were.
    /// </summary>
    /// <param name="programClosing">True when the program itself is being closed, and there is time only to stop Word.</param>
    void Abandon(bool programClosing);
}

/// <param name="Recursive">Look in the folders inside a folder too.</param>
/// <param name="WordMarkupAsFinal">Convert a Word document that still has tracked changes or comments, showing the text as if every change were accepted.</param>
/// <param name="WordTimeLimit">How long Word is given for one document before it is closed. Null: five minutes.</param>
/// <param name="WorkRoot">Where working copies are kept while Word has them open. Null: the computer's temporary folder.</param>
public sealed record ConvertOptions(bool Recursive = false, bool WordMarkupAsFinal = false, TimeSpan? WordTimeLimit = null, string? WorkRoot = null);

public sealed record ConvertResult(int ExitCode, string? OutputFolder, List<string> Log);

/// <summary>
/// Runs a whole conversion: finds the files, converts each into a new folder beside the sources, and writes a log.
/// Never overwrites, and never changes a source file.
/// </summary>
public static class Converter
{
    public const string FolderPrefix = "Converted to PDF";
    public const string LogName = "Conversion log.txt";

    static readonly HashSet<string> WordTypes = new(StringComparer.OrdinalIgnoreCase) { ".docx", ".docm" };
    /// <summary>Known, but not converted: there is no way to check one of these for linked content before Word opens it.</summary>
    static readonly HashSet<string> OlderWordTypes = new(StringComparer.OrdinalIgnoreCase) { ".doc", ".rtf" };

    /// <summary>True for a file this command deals with, including the kinds it can only explain how to prepare.</summary>
    public static bool NeedsConverting(string path) =>
        !Path.GetFileName(path).StartsWith("~$") && (WordTypes.Contains(Path.GetExtension(path)) || OlderWordTypes.Contains(Path.GetExtension(path)));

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

    public static ConvertResult Run(IReadOnlyList<string> targets, IPdfEngine engine, IWordConverter? word, ConvertOptions? options = null, DateTime? now = null)
    {
        options ??= new ConvertOptions();
        var started = now ?? DateTime.Now;
        var log = new List<string> { $"Annexsure {Builder.Version} - converting to PDF", $"Run: {started:d MMMM yyyy HH:mm}", "" };
        WorkFolder.Sweep(options.WorkRoot);
        var files = Gather(targets, options.Recursive);
        if (files.Count == 0)
        {
            log.Add("No Word documents (.docx, .docm) were found. Nothing was converted.");
            return new ConvertResult(1, null, log);
        }

        string first = Path.GetFullPath(targets[0].Trim('"'));
        string baseFolder = Directory.Exists(first) ? first : Path.GetDirectoryName(first) ?? ".";
        // The folder is made when the first finished PDF is ready to go into it, so a run that makes nothing leaves nothing.
        string outDir = Builder.Unique(Path.Combine(baseFolder, $"{FolderPrefix} {started:yyyy-MM-dd HHmm}"));
        int done = 0, failed = 0;
        foreach (var source in files)
        {
            string name = Path.GetFileName(source), ext = Path.GetExtension(source).ToLowerInvariant();
            string outPdf = Builder.Unique(Path.Combine(outDir, $"{Text.SafeFileName(Path.GetFileNameWithoutExtension(name))} (from {ext.TrimStart('.')}).pdf"));
            log.Add(name);
            try
            {
                string before = Builder.Sha256(source);
                log.Add($"  source fingerprint (SHA-256): {before}");
                var notes = ConvertWord(source, outPdf, word, options);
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
            }
            log.Add("");
        }
        log.Add($"Converted: {done}.  Not converted: {failed}.");
        if (done == 0) return new ConvertResult(1, null, log);
        log.Add("");
        log.Add("Check each PDF against its original before using it. The original file remains the record.");
        File.WriteAllLines(Path.Combine(outDir, LogName), log);
        return new ConvertResult(failed == 0 ? 0 : 1, outDir, log);
    }

    static List<string> ConvertWord(string source, string outPdf, IWordConverter? word, ConvertOptions options)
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

        // Word is given a copy with every field locked, never the source: see WordCheck.LockedCopy.
        WordOutcome outcome;
        var work = new WorkFolder(options.WorkRoot);
        // If the program is closed while Word is at work (its window closed, Ctrl+C, the user signing out), Word is
        // stopped and the copy removed on the way out. The program then closes as it was going to.
        void Tidy() { try { word.Abandon(programClosing: true); } catch { } work.Dispose(); }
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
        }
        if (!outcome.Converted)
            throw new ToolException($"the document still has {outcome.Revisions} tracked change(s) and {outcome.Comments} comment(s). Accept or reject the changes and remove the comments first. "
                + "Or, if the solicitor responsible agrees, run 'Annexsure convert' on it with --word-markup-as-final added, which shows the text as if every change were accepted");
        var notes = new List<string>
        {
            "Converted by the Word installed on this computer, opened read-only, with macros off and link updates off.",
            "The PDF was made from a working copy of the document, not from the document itself. Every field in the copy was locked first, because Word otherwise "
                + "fills in a date field with today's date as it opens a file. A date or the like therefore shows what was last saved. The copy was kept in this "
                + "computer's temporary folder while Word had it open, and " + (work.Left ? "is still there." : "was deleted afterwards."),
        };
        if (work.Left) notes.Add($"CHECK: the working copy could not be deleted ({work.Folder}). Delete that folder, or run the program again, which removes it.");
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
            word.Abandon(programClosing: false);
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
