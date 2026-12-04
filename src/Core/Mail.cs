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
    /// <summary>Things noticed while reading that the log should say.</summary>
    public List<string> Notes = new();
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
    public static string Decode(byte[] bytes, string? charset, out bool unknown)
    {
        unknown = false;
        string name = (charset ?? "").Trim().Trim('"', '\'').ToLowerInvariant();
        if (name is "" or "us-ascii" or "ascii" or "ansi_x3.4-1968") return DecodeLoose(bytes);
        var encoding = Find(name);
        if (encoding == null) { unknown = true; return DecodeLoose(bytes); }
        return encoding.GetString(encoding.CodePage == 65001 ? SkipMark(bytes) : bytes);
    }

    static byte[] SkipMark(byte[] bytes) =>
        bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? bytes[3..] : bytes;
}
