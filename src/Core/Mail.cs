using System.Text;

namespace AnnexureTools;

/// <summary>A file that travelled with an email, or a picture that sits inside its body.</summary>
/// <param name="Name">Its file name, as the email gives it. Not yet made safe to use as a file name on disk.</param>
/// <param name="ContentType">What the email says it is, such as application/pdf.</param>
/// <param name="ContentId">The name the body uses to refer to it (cid:...), if it has one.</param>
/// <param name="Inline">True if the email marks it as part of the body, not as a separate file.</param>
/// <param name="Note">Anything about it that the log should say.</param>
/// <param name="AttachedEmail">True for an email kept inside an Outlook message, which this program does not take out. It has no data.</param>
/// <param name="LinkedOnly">True for an attachment of which an Outlook message holds only a link (a path or an address), not the file. It has no data, and what the link points to is never opened.</param>
public sealed record MailAttachment(string Name, byte[] Data, string ContentType = "", string ContentId = "", bool Inline = false, string Note = "", bool AttachedEmail = false, bool LinkedOnly = false);

/// <summary>One email, read from a file, in a form that does not depend on what kind of file it was.</summary>
public sealed class Mail
{
    /// <summary>
    /// Put into the body where a further text part of the email begins, so that text a mail server or mailing list
    /// added after the message is not read as part of what the sender wrote.
    /// </summary>
    public const string FurtherPartMarker = "[A separate text part of the email begins here. It may not have been written by the sender.]";

    public string Subject = "", From = "", To = "", Cc = "", Bcc = "";
    /// <summary>
    /// Who sent it, where the email names a sender apart from the one it is from (one person writing for another, or a mailing list),
    /// and where it asks for replies to be sent. Each is empty where the email names none.
    /// </summary>
    public string Sender = "", ReplyTo = "";
    /// <summary>The lines an email has once that this one has more than once ('From', 'Subject', 'Date'), each with all that its lines say, in order.</summary>
    public List<(string Name, List<string> Says)> GivenMoreThanOnce = new();
    /// <summary>When it was sent, with the time-zone offset the email itself records. Null if there is no date, or it could not be read.</summary>
    public DateTimeOffset? Sent;
    /// <summary>False if the email gives a date and time but no time zone. Sent then holds the time exactly as written.</summary>
    public bool SentHasZone;
    /// <summary>The date exactly as the file records it.</summary>
    public string SentRaw = "";
    /// <summary>The body as HTML, exactly as the email holds it. Nothing in it has been made safe yet. Empty if there is none.</summary>
    public string HtmlBody = "";
    /// <summary>The body as plain text. Empty if there is none.</summary>
    public string TextBody = "";
    /// <summary>
    /// True where the email holds no plain-text body and no HTML, and TextBody is the words of its rich-text body. The log then says that
    /// the page was drawn from those, and not from a plain-text body that the email has not got.
    /// </summary>
    public bool TextFromRichText;
    public List<MailAttachment> Attachments = new();
    /// <summary>
    /// Set where the email's own contents, or a part of them, could not be read at all: they are encrypted, or held inside a signature in a
    /// form this program does not open. It is what the page says in their place. Empty for an ordinary email.
    /// </summary>
    public string NotRead = "";
    /// <summary>
    /// What the log says first of such an email, where 'No body could be read' would not be exact: of rich text that was read and held
    /// no words, say. Empty: the usual sentence. It counts only where NotRead is set.
    /// </summary>
    public string NotReadInLog = "";
    /// <summary>Things noticed while reading that the log should say.</summary>
    public List<string> Notes = new();
    /// <summary>
    /// Notes that say whether a part of the email was saved, which is not known until the attachments have been. Each is written as the
    /// email is read, by what the file holds, and is written again by the converter, by what was in fact put beside the PDF.
    /// 'At' is its place in Notes; 'Write' is given the test of whether an attachment was saved.
    /// </summary>
    public List<(int At, Func<Func<MailAttachment, bool>, string> Write)> NotesOnSaving = new();
}

/// <summary>
/// The mark that makes a mail program show the letters after it from right to left, whatever letters they are: '$5,000' can be stored
/// as '000,5$' behind one. This program writes letters in the order they are stored and drops the mark, so the page then differs from
/// what a reader of the email sees. The places are counted, so that the log can say so.
/// </summary>
public static class TurnedAbout
{
    public const char Mark = '\u202E';
    /// <summary>The mark that ends its effect.</summary>
    const char Ends = '\u202C';
    /// <summary>The most of the letters after a mark that is quoted.</summary>
    public const int Longest = 60;

    public static int Count(string? text)
    {
        int count = 0;
        if (text != null) foreach (char c in text) if (c == Mark) count++;
        return count;
    }

    /// <summary>The letters that follow the first such mark, as they are stored, as far as its effect goes or the line ends. Empty if there is no such mark.</summary>
    public static string After(string? text)
    {
        int at = text?.IndexOf(Mark) ?? -1;
        if (at < 0) return "";
        int end = text!.IndexOfAny(new[] { Ends, '\n', '\r' }, at + 1);
        return Sample(text[(at + 1)..(end < 0 ? text.Length : end)]);
    }

    public static string Sample(string stored)
    {
        string letters = MailHtml.Clean(stored).Replace('\n', ' ').Trim();
        return letters.Length > Longest ? letters[..Longest] : letters;
    }
}

/// <summary>Turns bytes into text by the name of a character set, using only the code pages that come with .NET.</summary>
public static class Charsets
{
    static readonly Encoding StrictUtf8 = new UTF8Encoding(false, true);

    static Charsets() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>The encoding with this name, or null if it is not one this program knows.</summary>
    public static Encoding? Find(string? name)
    {
        name = (name ?? "").Trim().Trim('"', '\'').ToLowerInvariant();
        if (name.Length == 0) return null;
        name = name switch
        {
            "utf8" => "utf-8",
            // Mail that says Latin-1 very often holds Windows punctuation, and Windows-1252 reads both.
            "iso-8859-1" or "iso8859-1" or "latin1" or "latin-1" or "l1" or "cp1252" or "x-cp1252" or "ansi" => "windows-1252",
            _ => name,
        };
        try
        {
            if (name.StartsWith("cp") && int.TryParse(name[2..], out int page)) return ForPage(page);
            return AsRead(Encoding.GetEncoding(name));
        }
        catch (Exception e) when (e is ArgumentException || e is NotSupportedException) { return null; }
    }

    /// <summary>The encoding with this code page number, as an Outlook message gives it, or null if it is not one this program knows.</summary>
    public static Encoding? ForPage(int page)
    {
        try { return page == 65001 ? Encoding.UTF8 : AsRead(Encoding.GetEncoding(page)); }
        catch (Exception e) when (e is ArgumentException || e is NotSupportedException) { return null; }
    }

    // Latin-1 by any of its names, or by its number, is read as Windows-1252, for the reason given above.
    static Encoding AsRead(Encoding found) => found.CodePage == 28591 ? Encoding.GetEncoding(1252) : found;

    /// <summary>Reads bytes whose character set is not stated, or is stated as plain ASCII: as UTF-8 if they are valid UTF-8, otherwise as Western European.</summary>
    public static string DecodeLoose(byte[] bytes) => DecodeLoose(bytes, out _, out _);

    /// <param name="assumed">True if the bytes are not valid UTF-8, so that Western European was assumed.</param>
    /// <param name="dropped">How many of the bytes are no letter in Western European. They are left out of what is read.</param>
    public static string DecodeLoose(byte[] bytes, out bool assumed, out int dropped)
    {
        assumed = false;
        dropped = 0;
        try { return StrictUtf8.GetString(SkipMark(bytes)); }
        catch (DecoderFallbackException) { }
        assumed = true;
        // Five byte values are no letter in Western European. They were always lost further on, as characters with no shape are. They are
        // left out here, where they can be counted, so that the log can say how many there were.
        var kept = new byte[bytes.Length];
        int length = 0;
        foreach (byte b in bytes)
        {
            if (b is 0x81 or 0x8D or 0x8F or 0x90 or 0x9D) dropped++;
            else kept[length++] = b;
        }
        return Find("windows-1252")!.GetString(kept, 0, length);
    }

    /// <summary>True if the name is one of those for plain ASCII.</summary>
    public static bool IsAscii(string? charset) => (charset ?? "").Trim().Trim('"', '\'').ToLowerInvariant() is "us-ascii" or "ascii" or "ansi_x3.4-1968";

    /// <summary>
    /// Where text in one email was not UTF-8 and named no character set to read it by, so that it was read as Western European, and how
    /// many of its bytes were dropped as no letter in that set. One is kept for each email as it is read, so that the log says so once.
    /// </summary>
    public sealed class Assumed
    {
        readonly List<string> _places = new();
        public int Dropped { get; private set; }

        /// <param name="place">Where it was, in words for the log.</param>
        public void Add(string place, int dropped)
        {
            if (!_places.Contains(place)) _places.Add(place);
            Dropped += dropped;
        }

        /// <summary>Names header lines for the log: a few of them, each of a bounded length.</summary>
        public static string Lines(IEnumerable<string> names)
        {
            var each = names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            const int most = 6;
            return $"the header line{(each.Count == 1 ? "" : "s")} {string.Join(", ", each.Take(most).Select(LogText.Quoted))}{(each.Count > most ? $" and {each.Count - most} more" : "")}";
        }

        /// <summary>What the log says, or null where nothing was assumed.</summary>
        public string? Note() => _places.Count == 0 ? null
            : $"Part of the email is not UTF-8 and names no character set to read it by, so it was read as Western European (Windows-1252): {string.Join("; ", _places)}. "
              + (Dropped == 0 ? "No byte was dropped." : Dropped == 1 ? "1 byte that is no letter in that set was dropped." : $"{Dropped:N0} bytes that are no letter in that set were dropped.");

        // Where text that does name its character set held bytes that are no letter in it, and how many such bytes were dropped.
        readonly List<string> _namedPlaces = new();
        int _namedDropped;

        /// <summary>Notes that bytes were dropped from text that names its character set, as no letter in that set.</summary>
        /// <param name="place">Where it was, with the name of the set, in words for the log.</param>
        public void AddDropped(string place, int dropped)
        {
            if (dropped <= 0) return;
            if (!_namedPlaces.Contains(place)) _namedPlaces.Add(place);
            _namedDropped += dropped;
        }

        /// <summary>What the log says of them, or null where no such byte was dropped.</summary>
        public string? DroppedNote() => _namedPlaces.Count == 0 ? null
            : $"Part of the email holds bytes that are no letter in the character set it names for them: {string.Join("; ", _namedPlaces)}. "
              + (_namedDropped == 1 ? "1 byte was dropped." : $"{_namedDropped:N0} bytes were dropped.");

        // What names a character set this program does not know, each with how it was read and how many bytes were dropped.
        readonly List<(string What, string Named, bool Western, bool Utf8, int Dropped)> _notKnown = new();

        /// <summary>Notes something outside the body that names a character set this program does not know. One thing may be several pieces of text, each read by itself.</summary>
        /// <param name="what">What it is, in words that begin the note.</param>
        /// <param name="named">The name it gives, as the note is to show it.</param>
        /// <param name="western">True if this piece was read as Western European; false if as UTF-8.</param>
        public void AddNotKnown(string what, string named, byte[] bytes, bool western, int dropped)
        {
            // A piece in plain ASCII reads the same either way, and does not say which way the rest was read.
            bool utf8 = !western && bytes.Any(b => b >= 0x80);
            int at = _notKnown.FindIndex(k => k.What == what && k.Named == named);
            if (at < 0) _notKnown.Add((what, named, western, utf8, dropped));
            else _notKnown[at] = (what, named, _notKnown[at].Western || western, _notKnown[at].Utf8 || utf8, _notKnown[at].Dropped + dropped);
        }

        /// <summary>What the log says of each: a note that marks the file.</summary>
        public IEnumerable<string> NotKnownNotes() => _notKnown.Select(k => NotKnownNote(k.What, k.Named, k.Western, k.Utf8, k.Dropped));
    }

    /// <summary>
    /// What the log says where a character set is named that this program does not know. Such text is read as UTF-8 if it is valid UTF-8,
    /// otherwise as Western European. Either may be wrong, so the file is marked.
    /// </summary>
    /// <param name="western">True if any of it was read as Western European.</param>
    /// <param name="utf8">True if any of it that is not plain ASCII was read as UTF-8.</param>
    public static string NotKnownNote(string what, string named, bool western, bool utf8, int dropped) =>
        $"CHECK THIS FILE: {what} is in a character set this program does not know ({named}). It was read as "
        + (western && utf8 ? "UTF-8 where its bytes are valid UTF-8, and as Western European where they are not" : western ? "Western European" : "UTF-8, which its bytes are valid as")
        + ", so some letters may be wrong."
        + (dropped == 0 ? "" : dropped == 1 ? " 1 byte that is no letter in that set was dropped." : $" {dropped:N0} bytes that are no letter in that set were dropped.");

    /// <summary>Reads bytes in the named character set. If the name is not known, reads them loosely and says so through 'unknown'.</summary>
    public static string Decode(byte[] bytes, string? charset, out bool unknown) => Decode(bytes, charset, out unknown, out _);

    /// <param name="replaced">How many places held bytes that are not valid in the character set. Each is read as the mark for a character that cannot be read.</param>
    public static string Decode(byte[] bytes, string? charset, out bool unknown, out int replaced) => Decode(bytes, charset, out unknown, out replaced, out _, out _);

    /// <param name="assumed">True if no character set was named, or one that is not known, or plain ASCII, and the bytes are not valid UTF-8, so that Western European was assumed.</param>
    /// <param name="dropped">How many of the bytes were dropped as no letter in the character set they were read in: the one named, or Western European where that was assumed.</param>
    public static string Decode(byte[] bytes, string? charset, out bool unknown, out int replaced, out bool assumed, out int dropped)
    {
        unknown = false;
        replaced = 0;
        assumed = false;
        dropped = 0;
        string name = (charset ?? "").Trim().Trim('"', '\'').ToLowerInvariant();
        if (name.Length == 0 || IsAscii(name)) return DecodeLoose(bytes, out assumed, out dropped);
        var encoding = Find(name);
        if (encoding == null) { unknown = true; return DecodeLoose(bytes, out assumed, out dropped); }
        return Counted(encoding, encoding.CodePage == 65001 ? SkipMark(bytes) : bytes, ref replaced, ref dropped);
    }

    /// <summary>
    /// Reads bytes in a character set, counting the places where they are not valid in it. Each such place is read as the mark for a
    /// character that cannot be read, as it always was; the count is so that the log can say it happened. The bytes are gone through once.
    /// </summary>
    /// <param name="dropped">
    /// Added to: how many bytes were left out as no letter in the set. In a set that keeps one byte to a letter (Western European, Latin-1 and
    /// the like), a byte the set gives no letter to is read as one of the 32 control characters that follow the ASCII ones. Such a character
    /// was always lost further on, with nothing said. It is left out here, where it can be counted. One of the 32 starts a new line in the sets
    /// that have it: it is kept, and still parts two words further on.
    /// </param>
    public static string Counted(Encoding encoding, byte[] bytes, ref int replaced, ref int dropped)
    {
        var reader = (Encoding)encoding.Clone();
        var counting = new CountingFallback();
        reader.DecoderFallback = counting;
        var letters = new char[reader.GetMaxCharCount(bytes.Length)];
        int length = reader.GetChars(bytes, 0, bytes.Length, letters, 0);
        replaced += counting.Places;
        if (encoding.IsSingleByte)
        {
            int kept = 0;
            for (int i = 0; i < length; i++)
            {
                if (letters[i] >= '\u0080' && letters[i] <= '\u009F' && letters[i] != '\u0085') dropped++;
                else letters[kept++] = letters[i];
            }
            length = kept;
        }
        return new string(letters, 0, length);
    }

    /// <summary>What the log says where bytes were not valid in their character set.</summary>
    /// <param name="where">Where they were, in words that follow 'in the'.</param>
    /// <param name="set">The character set, in words that follow 'not valid in'.</param>
    public static string NotValidNote(int places, string where, string set) =>
        $"{places:N0} place(s) in the {where} hold bytes that are not valid in {set}. Each is shown as the mark for a character that cannot be read, and what the sender wrote there cannot be told from the file. "
        + "Compare the PDF with the original email.";

    sealed class CountingFallback : DecoderFallback
    {
        public int Places;
        public override int MaxCharCount => 1;
        public override DecoderFallbackBuffer CreateFallbackBuffer() => new Buffer(this);

        sealed class Buffer : DecoderFallbackBuffer
        {
            readonly CountingFallback _owner;
            int _left;
            public Buffer(CountingFallback owner) => _owner = owner;
            public override bool Fallback(byte[] bytesUnknown, int index) { _owner.Places++; _left = 1; return true; }
            public override char GetNextChar() { if (_left <= 0) return '\0'; _left--; return '\uFFFD'; }
            public override bool MovePrevious() { if (_left != 0) return false; _left = 1; return true; }
            public override int Remaining => _left;
            public override void Reset() => _left = 0;
        }
    }

    static byte[] SkipMark(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? bytes[3..] : bytes;
}
