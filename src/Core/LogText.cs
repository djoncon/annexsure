using System.Text;

namespace AnnexureTools;

/// <summary>
/// The one place where text is made fit for a line of the log or of the screen. An email is written by somebody else, and what
/// it says of itself (a name, a path, a character set) is quoted in the log. None of it may end a line and begin another, or
/// the email could write lines of the log for itself.
/// </summary>
public static class LogText
{
    /// <summary>The most of one string from an email that is quoted.</summary>
    public const int Longest = 200;

    /// <summary>True for a character that ends a line, steers a screen, or turns the order of the letters about.</summary>
    static bool Breaks(char c) => char.IsControl(c) || c is '\u2028' or '\u2029' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');

    /// <summary>
    /// A line as it may be written: every character that ends a line or steers a screen is turned into a space, and half an emoji
    /// left by itself into the mark for 'not a character'. Every line of the log passes through this before it is saved or shown.
    /// </summary>
    public static string Line(string text)
    {
        if (text.Any(Breaks))
        {
            var kept = new StringBuilder(text.Length);
            foreach (char c in text) kept.Append(Breaks(c) ? ' ' : c);
            text = kept.ToString();
        }
        return MailSymbols.Whole(text);
    }

    /// <summary>Something an email says of itself, for quoting in a note: on one line, trimmed, of a bounded length, and inside quotation marks.</summary>
    public static string Quoted(string? fromEmail)
    {
        string text = System.Text.RegularExpressions.Regex.Replace(Line(fromEmail ?? ""), " {2,}", " ").Trim();
        return text.Length > Longest ? $"'{text[..Longest]}' (cut short)" : $"'{text}'";
    }
}
