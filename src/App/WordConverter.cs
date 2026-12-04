using System.Diagnostics;
using System.Runtime.InteropServices;
using AnnexureTools;

namespace AnnexureTools.App;

/// <summary>
/// Converts a Word document to PDF with the Word installed on this computer. Word is started as a hidden copy of
/// its own for each document, never joined to one the user has open, and is closed again whatever happens.
/// Core has already checked the document for linked content, and hands over a working copy in which every field
/// is locked (see WordCheck), before this is called. Core also runs the time limit (see Converter.RunWord).
/// </summary>
public sealed class WordConverter : IWordConverter
{
    /// <summary>The three settings of the user's own Word that are changed for a conversion, as they stood beforehand.</summary>
    sealed record Settings(bool LinksAtOpen, bool FieldsAtPrint, bool LinksAtPrint);

    volatile OwnWord? _copy;
    volatile Settings? _before;

    public bool Installed => Type.GetTypeFromProgID("Word.Application") != null;

    public WordOutcome Convert(string document, string outPdf, bool markupAsFinal)
    {
        Type type = Type.GetTypeFromProgID("Word.Application") ?? throw new ToolException("Microsoft Word is not installed on this computer");
        dynamic? word = null, doc = null;
        bool ours = false;
        var copy = new OwnWord();
        _copy = copy;
        _before = null;
        try
        {
            var running = OwnWord.Running();
            word = Activator.CreateInstance(type) ?? throw new ToolException("Word could not be started");
            copy.Find(running);
            // A copy started here is hidden and has nothing open. Anything else is the user's own Word, which is left alone.
            if ((bool)word.Visible || (int)word.Documents.Count > 0)
                throw new ToolException("Word could not be started as a separate, hidden copy, so nothing was converted. Close Word and try again");
            ours = true;
            word.DisplayAlerts = 0;                                   // for this copy of Word only
            try { word.AutomationSecurity = 3; }                      // macros off, for this copy of Word only
            catch { throw new ToolException("Word would not turn macros off, so the document was not opened"); }
            // These three are the user's own Word settings, kept by Word from one run to the next. They are noted
            // first and put back before Word is closed. If Word has to be stopped instead, Abandon sees to them.
            try
            {
                var before = new Settings((bool)word.Options.UpdateLinksAtOpen, (bool)word.Options.UpdateFieldsAtPrint, (bool)word.Options.UpdateLinksAtPrint);
                _before = before;
                word.Options.UpdateLinksAtOpen = false;
                word.Options.UpdateFieldsAtPrint = false;
                word.Options.UpdateLinksAtPrint = false;
            }
            catch { throw new ToolException("Word would not turn link updates off, so the document was not opened"); }

            doc = word.Documents.Open(FileName: Path.GetFullPath(document), ConfirmConversions: false, ReadOnly: true, AddToRecentFiles: false, Visible: false);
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
            doc.ExportAsFixedFormat(Path.GetFullPath(outPdf), 17, false, 0, 0, 1, 1, 0, false, true, 0, true, true, false);
            return new WordOutcome(true, revisions, comments);
        }
        finally
        {
            if (doc != null) { try { doc.Close(SaveChanges: 0); } catch { } }
            if (word != null && ours)
            {
                if (_before is Settings before && PutBack(word, before)) _before = null;
                try { word!.Quit(SaveChanges: 0); } catch { }
            }
            if (doc != null) { try { Marshal.FinalReleaseComObject((object)doc); } catch { } }
            if (word != null) { try { Marshal.FinalReleaseComObject((object)word); } catch { } }
            if (ours) copy.Close(TimeSpan.FromSeconds(20));
        }
    }

    public void Abandon(bool programClosing)
    {
        _copy?.Close(TimeSpan.Zero);
        // A Word that is stopped, not closed, does not keep the settings changed in it. That is how Word behaves,
        // not something it promises, so a fresh hidden copy is started to look, and to put back any that differ.
        // Not when the program itself is closing: Windows allows only a few seconds, and nothing more should be started.
        if (_before is not Settings before || programClosing || Environment.HasShutdownStarted) return;
        var check = new OwnWord();
        var thread = new Thread(() =>
        {
            dynamic? word = null;
            bool ours = false;
            try
            {
                Type? type = Type.GetTypeFromProgID("Word.Application");
                if (type == null) return;
                var running = OwnWord.Running();
                object? made = Activator.CreateInstance(type);
                check.Find(running);
                if (made == null) return;
                word = made;
                dynamic fresh = made;
                if ((bool)fresh.Visible || (int)fresh.Documents.Count > 0) return;
                ours = true;
                fresh.DisplayAlerts = 0;
                if (PutBack(fresh, before)) _before = null;
            }
            catch { /* reported below: the settings could not be confirmed */ }
            finally
            {
                if (word != null && ours) { try { word!.Quit(SaveChanges: 0); } catch { } }
                if (word != null) { try { Marshal.FinalReleaseComObject((object)word); } catch { } }
                if (ours) check.Close(TimeSpan.FromSeconds(20));
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        if (!thread.Join(TimeSpan.FromSeconds(60))) check.Close(TimeSpan.Zero);
        if (_before != null)
            throw new ToolException("Word did not finish and was closed, and its settings could not be checked afterwards. In Word, look at File, Options, Advanced, General: "
                + $"'Update automatic links at open' should be {(before.LinksAtOpen ? "ticked" : "unticked")}");
    }

    /// <summary>Sets each of the three settings back to what it was, where it differs. True if all three are then as they were.</summary>
    static bool PutBack(dynamic word, Settings before)
    {
        try
        {
            if ((bool)word.Options.UpdateLinksAtOpen != before.LinksAtOpen) word.Options.UpdateLinksAtOpen = before.LinksAtOpen;
            if ((bool)word.Options.UpdateFieldsAtPrint != before.FieldsAtPrint) word.Options.UpdateFieldsAtPrint = before.FieldsAtPrint;
            if ((bool)word.Options.UpdateLinksAtPrint != before.LinksAtPrint) word.Options.UpdateLinksAtPrint = before.LinksAtPrint;
            return true;
        }
        catch { return false; }
    }

    /// <summary>
    /// Keeps track of the one copy of Word that a conversion started, so that it can be made sure of closing.
    /// It is recognised as the single Word process that appeared while it was being started. If that cannot be
    /// told for certain, no process is ever stopped. The copy is also tied to this program, so that Windows
    /// closes it if this program is ended without the chance to do so itself.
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
                Tie.To(p);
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
                if (!p.WaitForExit((int)wait.TotalMilliseconds)) { p.Kill(); p.WaitForExit(5000); }
            }
            catch { /* it has closed */ }
        }
    }

    /// <summary>
    /// A Windows 'job' that ends its members when this program ends, however it ends. Each hidden copy of Word is
    /// put in it. Without this, ending the program from Task Manager would leave a hidden Word running.
    /// </summary>
    static class Tie
    {
        static readonly IntPtr Job = Make();

        public static void To(Process process)
        {
            try { if (Job != IntPtr.Zero) AssignProcessToJobObject(Job, process.Handle); }
            catch { /* the copy is still closed in the ordinary way */ }
        }

        static IntPtr Make()
        {
            try
            {
                IntPtr job = CreateJobObject(IntPtr.Zero, null);
                if (job == IntPtr.Zero) return job;
                var info = new ExtendedLimits { Basic = new BasicLimits { LimitFlags = 0x2000 } };      // end the members when the job's last handle closes
                return SetInformationJobObject(job, 9, ref info, Marshal.SizeOf<ExtendedLimits>()) ? job : IntPtr.Zero;
            }
            catch { return IntPtr.Zero; }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct BasicLimits
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct IoCounters { public ulong ReadOperations, WriteOperations, OtherOperations, ReadBytes, WriteBytes, OtherBytes; }

        [StructLayout(LayoutKind.Sequential)]
        struct ExtendedLimits
        {
            public BasicLimits Basic;
            public IoCounters Io;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateJobObject(IntPtr attributes, string? name);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref ExtendedLimits info, int length);
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
    }
}
