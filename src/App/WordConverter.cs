using System.Diagnostics;
using System.Runtime.InteropServices;
using AnnexureTools;

namespace AnnexureTools.App;

/// <summary>
/// Converts a Word document to PDF with the Word installed on this computer. Word is started as a hidden copy of
/// its own for each document, never joined to one the user has open, and is closed again whatever happens.
/// Core has already checked the document for linked content, and hands over a working copy in which every field
/// is locked (see WordCheck), before this is called.
/// </summary>
public sealed class WordConverter : IWordConverter
{
    static readonly TimeSpan Limit = TimeSpan.FromMinutes(5);
    const string NotInstalled = "Microsoft Word is not installed on this computer, so Word documents cannot be converted. Open the document on a computer that has Word and save it as a PDF there";

    public WordOutcome Convert(string source, string outPdf, bool markupAsFinal)
    {
        Type? type = Type.GetTypeFromProgID("Word.Application");
        if (type == null) throw new ToolException(NotInstalled);

        // Word is driven from a thread of its own, so that a Word that stops answering can be given up on.
        var copy = new OwnWord();
        WordOutcome? outcome = null;
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try { outcome = Work(type, copy, Path.GetFullPath(source), Path.GetFullPath(outPdf), markupAsFinal); }
            catch (Exception e) { error = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(Limit))
        {
            copy.Close(TimeSpan.Zero);
            thread.Join(TimeSpan.FromSeconds(15));
            throw new ToolException("Word did not finish within 5 minutes, so it was closed. The document may be asking a question that could not be shown: open it in Word to see");
        }
        if (error is ToolException) throw new ToolException(error.Message);
        if (error != null) throw new ToolException($"Word reported: {error.Message.Trim().TrimEnd('.')}");
        return outcome!;
    }

    static WordOutcome Work(Type type, OwnWord copy, string source, string outPdf, bool markupAsFinal)
    {
        dynamic? word = null, doc = null;
        bool ours = false;
        var restore = new List<Action>();
        try
        {
            var before = OwnWord.Running();
            word = Activator.CreateInstance(type) ?? throw new ToolException(NotInstalled);
            copy.Find(before);
            // A copy started here is hidden and has nothing open. Anything else is the user's own Word, which is left alone.
            if ((bool)word.Visible || (int)word.Documents.Count > 0)
                throw new ToolException("Word could not be started as a separate, hidden copy, so nothing was converted. Close Word and try again");
            ours = true;
            word.DisplayAlerts = 0;
            try { word.AutomationSecurity = 3; }                    // macros off
            catch { throw new ToolException("Word would not turn macros off, so the document was not opened"); }
            // These are the user's own Word settings, so each is put back before Word is closed.
            try
            {
                bool linksAtOpen = word.Options.UpdateLinksAtOpen;
                word.Options.UpdateLinksAtOpen = false;
                restore.Add(() => word.Options.UpdateLinksAtOpen = linksAtOpen);
            }
            catch { throw new ToolException("Word would not turn link updates off, so the document was not opened"); }
            try
            {
                bool fieldsAtPrint = word.Options.UpdateFieldsAtPrint, linksAtPrint = word.Options.UpdateLinksAtPrint;
                word.Options.UpdateFieldsAtPrint = false;
                word.Options.UpdateLinksAtPrint = false;
                restore.Add(() => { word.Options.UpdateFieldsAtPrint = fieldsAtPrint; word.Options.UpdateLinksAtPrint = linksAtPrint; });
            }
            catch { /* fields are locked below as well */ }

            doc = word.Documents.Open(FileName: source, ConfirmConversions: false, ReadOnly: true, AddToRecentFiles: false, Visible: false);
            int revisions = doc.Revisions.Count, comments = doc.Comments.Count;
            if ((revisions > 0 || comments > 0) && !markupAsFinal) return new WordOutcome(false, revisions, comments);

            // The copy handed over already has its fields locked. Locking them here as well covers any that Word made on opening.
            foreach (dynamic story in doc.StoryRanges)
            {
                object? next = story;
                while (next != null)
                {
                    dynamic range = next;
                    try { range.Fields.Locked = -1; } catch { }
                    next = range.NextStoryRange;
                }
            }
            // 17 = PDF; print quality; the whole document; 0 = the document's content without markup; no document
            // properties (so no author); bookmarks none; tagged; fonts that cannot be embedded drawn as pictures.
            doc.ExportAsFixedFormat(outPdf, 17, false, 0, 0, 1, 1, 0, false, true, 0, true, true, false);
            return new WordOutcome(true, revisions, comments);
        }
        finally
        {
            if (doc != null) { try { doc.Close(SaveChanges: 0); } catch { } }
            if (word != null && ours)
            {
                foreach (var put in restore) { try { put(); } catch { } }
                try { word!.Quit(SaveChanges: 0); } catch { }
            }
            if (doc != null) { try { Marshal.FinalReleaseComObject((object)doc); } catch { } }
            if (word != null) { try { Marshal.FinalReleaseComObject((object)word); } catch { } }
            if (ours) copy.Close(TimeSpan.FromSeconds(20));
        }
    }

    /// <summary>
    /// Keeps track of the one copy of Word that this conversion started, so that it can be made sure of closing.
    /// It is recognised as the single Word process that appeared while it was being started. If that cannot be
    /// told for certain, no process is ever stopped.
    /// </summary>
    sealed class OwnWord
    {
        int _id;
        DateTime _started;

        public static HashSet<int> Running()
        {
            var ids = new HashSet<int>();
            foreach (var p in Process.GetProcessesByName("WINWORD")) { ids.Add(p.Id); p.Dispose(); }
            return ids;
        }

        public void Find(HashSet<int> before)
        {
            var appeared = Running().Where(id => !before.Contains(id)).ToList();
            if (appeared.Count != 1) return;
            try
            {
                using var p = Process.GetProcessById(appeared[0]);
                _started = p.StartTime;
                _id = p.Id;
            }
            catch { /* gone already, or not ours to look at */ }
        }

        /// <summary>Waits for the copy to close by itself, then stops it if it has not.</summary>
        public void Close(TimeSpan wait)
        {
            if (_id == 0) return;
            try
            {
                using var p = Process.GetProcessById(_id);
                if (p.StartTime != _started || !p.ProcessName.Equals("WINWORD", StringComparison.OrdinalIgnoreCase)) return;
                if (!p.WaitForExit((int)wait.TotalMilliseconds)) p.Kill();
            }
            catch { /* it has closed */ }
        }
    }
}
