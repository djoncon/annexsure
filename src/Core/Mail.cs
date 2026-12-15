using System.Text;

namespace AnnexureTools;

/// <summary>A file that travelled with an email, or a picture that sits inside its body.</summary>
/// <param name="Name">Its file name, as the email gives it. Not yet made safe to use as a file name on disk.</param>
/// <param name="ContentType">What the email says it is, such as application/pdf.</param>
/// <param name="ContentId">The name the body uses to refer to it (cid:...), if it has one.</param>
/// <param name="Inline">True if the email marks it as part of the body, not as a separate file.</param>
/// <param name="Note">Anything about it that the log should say.</param>
/// <param name="AttachedEmail">True for an email kept inside an Outlook message, which this program does not take out. It has no data.</param>
public sealed record MailAttachment(string Name, byte[] Data, string ContentType = "", string ContentId = "", bool Inline = false, string Note = "", bool AttachedEmail = false);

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
    public List<MailAttachment> Attachments = new();
    /// <summary>
    /// Set where the email's own contents, or a part of them, could not be read at all: they are encrypted, or held inside a signature in a
    /// form this program does not open. It is what the page says in their place. Empty for an ordinary email.
    /// </summary>
    public string NotRead = "";
    /// <summary>Things noticed while reading that the log should say.</summary>
    public List<string> Notes = new();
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
            if (name.StartsWith("cp") && int.TryParse(name[2..], out int page)) return Encoding.GetEncoding(page);
            return Encoding.GetEncoding(name);
        }
        catch (Exception e) when (e is ArgumentException || e is NotSupportedException) { return null; }
    }

    /// <summary>Reads bytes whose character set is not stated, or is stated as plain ASCII: as UTF-8 if they are valid UTF-8, otherwise as Western European.</summary>
    public static string DecodeLoose(byte[] bytes)
    {
        try { return StrictUtf8.GetString(SkipMark(bytes)); }
        catch (DecoderFallbackException) { return Find("windows-1252")!.GetString(bytes); }
    }

    /// <summary>Reads bytes in the named character set. If the name is not known, reads them loosely and says so through 'unknown'.</summary>
    public static string Decode(byte[] bytes, string? charset, out bool unknown) => Decode(bytes, charset, out unknown, out _);

    /// <param name="replaced">How many places held bytes that are not valid in the character set. Each is read as the mark for a character that cannot be read.</param>
    public static string Decode(byte[] bytes, string? charset, out bool unknown, out int replaced)
    {
        unknown = false;
        replaced = 0;
        string name = (charset ?? "").Trim().Trim('"', '\'').ToLowerInvariant();
        if (name is "" or "us-ascii" or "ascii" or "ansi_x3.4-1968") return DecodeLoose(bytes);
        var encoding = Find(name);
        if (encoding == null) { unknown = true; return DecodeLoose(bytes); }
        return Counted(encoding, encoding.CodePage == 65001 ? SkipMark(bytes) : bytes, ref replaced);
    }

    /// <summary>
    /// Reads bytes in a character set, counting the places where they are not valid in it. Each such place is read as the mark for a
    /// character that cannot be read, as it always was; the count is so that the log can say it happened. The bytes are gone through once.
    /// </summary>
    public static string Counted(Encoding encoding, byte[] bytes, ref int replaced)
    {
        var reader = (Encoding)encoding.Clone();
        var counting = new CountingFallback();
        reader.DecoderFallback = counting;
        var letters = new char[reader.GetMaxCharCount(bytes.Length)];
        int length = reader.GetChars(bytes, 0, bytes.Length, letters, 0);
        replaced += counting.Places;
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
