using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AnnexureTools;

// What an email's PDF is made of. Core decides all of it; the Windows program only draws it.

/// <summary>A stretch of text in one style. A line break inside a paragraph is written as '\n'.</summary>
/// <param name="Struck">The email strikes these words through. The line is not drawn: the words stand between '[struck through: ' and ']', which are runs of their own.</param>
public sealed record MailRun(string Text, bool Bold = false, bool Italic = false, bool Underline = false, bool Mono = false, bool Struck = false);

public abstract record MailBlock;
/// <param name="Heading">0 for ordinary text; 1 to 6 for a heading, 1 the largest.</param>
/// <param name="Indent">How far in it is set: a quotation or a list, one step for each level.</param>
public sealed record MailParagraph(List<MailRun> Runs, int Heading = 0, int Indent = 0) : MailBlock;
/// <summary>A picture, drawn from these bytes and from nowhere else.</summary>
public sealed record MailPicture(byte[] Data, string Name) : MailBlock;
/// <summary>A simple grid of text: rows, each of cells, each of runs.</summary>
public sealed record MailTable(List<List<List<MailRun>>> Rows) : MailBlock;
/// <summary>A line across the page.</summary>
public sealed record MailRule : MailBlock;

/// <summary>Draws an email's page and reads its words back. The Windows program does this with MigraDoc.</summary>
public interface IMailRenderer
{
    /// <summary>Whether these bytes are a picture that can be drawn.</summary>
    bool CanDraw(byte[] picture);

    /// <summary>
    /// Whether the picture holds more than one frame (a moving picture, say). Only the first is drawn, since a page
    /// cannot move.
    /// </summary>
    bool OnlyFirstFrame(byte[] picture);

    /// <summary>Whether a font this computer has can draw the character (given as its Unicode number).</summary>
    bool CanWrite(int character);

    /// <summary>
    /// Writes the blocks to a new PDF, top to bottom. Returns the text of the finished PDF, read back from the
    /// file itself piece by piece in the order it is drawn, so that Core can check nothing was dropped. Text
    /// that the PDF places beyond the edges of its page is not on the paper, and is not given back.
    /// </summary>
    List<string> Render(IReadOnlyList<MailBlock> blocks, string title, string outPdf);
}

/// <summary>The time zone that sent times are shown in, and where that choice came from.</summary>
public sealed record MailZone(TimeZoneInfo Zone, string Name, string ChosenBy);

public static class MailTime
{
    /// <summary>Names of places, as many people write a time zone, against the names Windows uses.</summary>
    static readonly Dictionary<string, string> Places = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Australia/Sydney"] = "AUS Eastern Standard Time", ["Australia/Melbourne"] = "AUS Eastern Standard Time", ["Australia/Canberra"] = "AUS Eastern Standard Time",
        ["Australia/Hobart"] = "Tasmania Standard Time", ["Australia/Brisbane"] = "E. Australia Standard Time", ["Australia/Adelaide"] = "Cen. Australia Standard Time",
        ["Australia/Darwin"] = "AUS Central Standard Time", ["Australia/Perth"] = "W. Australia Standard Time", ["Pacific/Auckland"] = "New Zealand Standard Time",
        ["Europe/London"] = "GMT Standard Time", ["Asia/Singapore"] = "Singapore Standard Time", ["America/New_York"] = "Eastern Standard Time",
        ["America/Los_Angeles"] = "Pacific Standard Time", ["Etc/UTC"] = "UTC",
    };

    /// <param name="setting">Empty: this computer's zone. Otherwise a Windows zone name, one of the places this program knows, or an offset such as +10:00.</param>
    /// <param name="chosenBy">Where the setting came from, for the log.</param>
    public static MailZone Resolve(string? setting, string chosenBy = "")
    {
        string s = (setting ?? "").Trim();
        if (s.Length == 0 || s.Equals("computer", StringComparison.OrdinalIgnoreCase) || s.Equals("local", StringComparison.OrdinalIgnoreCase))
            return new MailZone(TimeZoneInfo.Local, TimeZoneInfo.Local.Id, "this computer's time zone");
        if (s.Equals("UTC", StringComparison.OrdinalIgnoreCase) || s.Equals("GMT", StringComparison.OrdinalIgnoreCase) || s.Equals("Z", StringComparison.OrdinalIgnoreCase))
            return new MailZone(TimeZoneInfo.Utc, "UTC", chosenBy);
        var offset = Regex.Match(s, @"^(?:UTC|GMT)?\s*([+\-\u2212])\s*([0-9]{1,2})(?::?([0-9]{2}))?$", RegexOptions.IgnoreCase);
        if (offset.Success)
        {
            int hours = int.Parse(offset.Groups[2].Value, CultureInfo.InvariantCulture), minutes = offset.Groups[3].Success ? int.Parse(offset.Groups[3].Value, CultureInfo.InvariantCulture) : 0;
            if (hours <= 14 && minutes < 60)
            {
                var span = new TimeSpan(hours, minutes, 0);
                if (offset.Groups[1].Value != "+") span = -span;
                string name = "UTC" + Offset(span);
                return new MailZone(TimeZoneInfo.CreateCustomTimeZone(name, span, name, name), name + " (a fixed offset, with no daylight saving)", chosenBy);
            }
        }
        foreach (string id in Places.TryGetValue(s, out var windows) ? new[] { windows, s } : new[] { s })
        {
            try { return new MailZone(TimeZoneInfo.FindSystemTimeZoneById(id), s, chosenBy); }
            catch (Exception e) when (e is TimeZoneNotFoundException || e is InvalidTimeZoneException) { }
        }
        throw new ToolException($"the time zone '{s}' is not one this program knows. Use the name Windows gives the zone (such as 'AUS Eastern Standard Time'), "
            + "a place such as 'Australia/Sydney' or 'Australia/Perth', or an offset such as '+10:00'. Leave it empty to use this computer's time zone");
    }

    static readonly string[] Months = { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" };

    /// <summary>
    /// The zone's distance from UTC in the year given: 'UTC+08:00', or 'UTC+10:00, and UTC+11:00 during daylight saving'.
    /// The name Windows gives a zone says 'Standard Time' the year round, so the name alone does not tell.
    /// </summary>
    public static string Offsets(TimeZoneInfo zone, int year)
    {
        var january = zone.GetUtcOffset(new DateTime(year, 1, 1, 12, 0, 0, DateTimeKind.Utc));
        var july = zone.GetUtcOffset(new DateTime(year, 7, 1, 12, 0, 0, DateTimeKind.Utc));
        if (january == july) return "UTC" + Offset(january);
        return $"UTC{Offset(january < july ? january : july)}, and UTC{Offset(january < july ? july : january)} during daylight saving";
    }

    /// <summary>'UTC+11:00': the zone's distance from UTC at the moment given.</summary>
    public static string OffsetAt(TimeZoneInfo zone, DateTimeOffset when) => "UTC" + Offset(zone.GetUtcOffset(when));

    public static string Offset(TimeSpan offset) => $"{(offset < TimeSpan.Zero ? "-" : "+")}{Math.Abs(offset.Hours):00}:{Math.Abs(offset.Minutes):00}";

    /// <summary>'4 December 2026, 4:39 pm': the date and time as the clock read, whatever language the computer is set to.</summary>
    public static string Clock(DateTimeOffset when) =>
        $"{when.Day} {Months[when.Month - 1]} {when.Year}, {(when.Hour % 12 == 0 ? 12 : when.Hour % 12)}:{when.Minute:00} {(when.Hour < 12 ? "am" : "pm")}";

    /// <summary>The moment, shown in the zone: '4 December 2026, 4:39 pm (UTC+11:00)'.</summary>
    public static string InZone(DateTimeOffset when, TimeZoneInfo zone)
    {
        var there = TimeZoneInfo.ConvertTime(when, zone);
        return $"{Clock(there)} (UTC{Offset(there.Offset)})";
    }
}

/// <summary>Emoji and other characters that a page may not be able to draw as the sender saw them.</summary>
public static class MailSymbols
{
    /// <summary>The mark that joins two emoji into one picture. It has no shape of its own.</summary>
    public const char Joiner = '\u200D';

    /// <summary>Whether this is a symbol, or one half of a character written as two halves (as every newer emoji is).</summary>
    public static bool IsPictureHalf(char c) => char.IsSurrogate(c) || (c >= 0x2190 && c <= 0x2BFF) || (c >= 0xFE00 && c <= 0xFE0F);

    /// <summary>Every character of the text that takes ink, as its Unicode number: the two halves of an emoji count as the one character they make.</summary>
    public static IEnumerable<int> Characters(string text) =>
        All(text).Where(c => c > 0xFFFF || (!char.IsWhiteSpace((char)c) && !char.IsControl((char)c) && char.GetUnicodeCategory((char)c) != UnicodeCategory.Format));

    static IEnumerable<int> All(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) yield return char.ConvertToUtf32(text[i], text[++i]);
            else yield return text[i];
        }
    }

    /// <summary>The character as text. Half an emoji left by itself is not a character, and is written as the mark for that.</summary>
    public static string Written(int c) => c is >= 0xD800 and <= 0xDFFF ? "�" : char.ConvertFromUtf32(c);

    /// <summary>The text with any half of an emoji that has lost its other half replaced by the mark for 'not a character'.</summary>
    public static string Whole(string text) => text.Any(char.IsSurrogate) ? string.Concat(All(text).Select(Written)) : text;

    static bool IsTone(int c) => c >= 0x1F3FB && c <= 0x1F3FF;
    static bool IsFlagLetter(int c) => c >= 0x1F1E6 && c <= 0x1F1FF;
    const int Keycap = 0x20E3;

    /// <summary>
    /// The emoji in the text that are made of more than one character: a skin tone on a hand, people joined into
    /// a family, two letters that make a flag, a figure in a key. Each is given once, in the order first met.
    /// </summary>
    public static List<string> Joined(string text)
    {
        var found = new List<string>();
        // Which have been found already is looked up, not searched for along the list: a hundred thousand different ones took twenty seconds to search.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var all = All(text).ToList();
        for (int i = 0; i < all.Count; i++)
        {
            int end = i;                                    // the last character of the one picture that starts at i
            bool more = true;
            while (more && end + 1 < all.Count)
            {
                int next = all[end + 1];
                if (IsTone(next) || next == Keycap || (next >= 0xFE00 && next <= 0xFE0F)) end++;
                else if (next == Joiner && end + 2 < all.Count) end += 2;
                else if (IsFlagLetter(all[i]) && IsFlagLetter(next) && end == i) end++;
                else more = false;
            }
            var parts = all.GetRange(i, end - i + 1).Where(c => c != Joiner && !(c >= 0xFE00 && c <= 0xFE0F)).ToList();
            if (parts.Count > 1 && !(IsTone(all[i]) || all[i] == Keycap || all[i] == Joiner))
            {
                string whole = string.Concat(all.GetRange(i, end - i + 1).Select(Written));
                if (seen.Add(whole)) found.Add(whole);
            }
            if (parts.Count > 1) i = end;
        }
        return found;
    }

    /// <summary>The characters set out for the log, each with its Unicode numbers so that it can be found whatever shows the log.</summary>
    public static string List(IReadOnlyList<string> characters, int most = 20)
    {
        string Numbers(string s) => string.Join(" ", All(s).Select(c => $"U+{c:X4}"));
        string shown = string.Join(", ", characters.Take(most).Select(s => $"'{s}' ({Numbers(s)})"));
        return characters.Count > most ? $"{shown}, and {characters.Count - most} more" : shown;
    }
}

/// <summary>The result of checking the finished PDF's text against the email's.</summary>
/// <param name="Words">How many words the page was given.</param>
/// <param name="Characters">How many letters, figures and marks those words come to.</param>
/// <param name="Problem">Empty if every one was read back in order; otherwise what differs.</param>
public sealed record TextCheck(int Words, int Characters, string Problem)
{
    public bool Passed => Problem.Length == 0;
}

/// <summary>Sets out an email as a page: who, when, what was attached, and then the body.</summary>
public static class MailLayout
{
    /// <summary>Everything about the page that Core decides.</summary>
    public sealed record Page(List<MailBlock> Blocks, string Title, MailBody Body, bool FromHtml, List<MailAttachment> Listed, List<string> Notes);

    /// <param name="savedAs">The name each attachment in 'listed' was saved under, in the same order.</param>
    /// <param name="notExtracted">What the email has attached but does not hold as a file: an email kept inside it, or a file it only links to. Each is named on the page and not saved.</param>
    /// <param name="canWrite">Says whether a font can draw a character. Null: every character can be drawn.</param>
    public static Page Build(Mail mail, MailZone zone, IReadOnlyList<MailAttachment> listed, IReadOnlyList<string> savedAs, MailBody body, bool fromHtml, IReadOnlyList<MailAttachment>? notExtracted = null,
        Func<int, bool>? canWrite = null)
    {
        var notes = new List<string>();
        var blocks = new List<MailBlock>();
        string OneLine(string s) => Regex.Replace(MailHtml.Clean(s), @"\s+", " ").Trim();
        string subject = OneLine(mail.Subject);
        blocks.Add(new MailParagraph(new List<MailRun> { new(subject.Length > 0 ? subject : "(no subject)") }, Heading: 1));
        void Line(string label, string value)
        {
            value = OneLine(value);
            if (value.Length > 0) blocks.Add(new MailParagraph(new List<MailRun> { new(label + " ", Bold: true), new(value) }));
        }
        Line("From:", mail.From);
        // Shown only where the email names them: a sender apart from the one it is from, and where replies are to go.
        Line("Sender:", mail.Sender);
        Line("Reply-To:", mail.ReplyTo);
        Line("To:", mail.To);
        Line("Cc:", mail.Cc);
        Line("Bcc:", mail.Bcc);
        if (mail.Sent is DateTimeOffset sent && mail.SentHasZone) Line("Sent:", MailTime.InZone(sent, zone.Zone));
        else if (mail.Sent is DateTimeOffset unzoned) Line("Sent:", MailTime.Clock(unzoned) + " (the email does not record a time zone, so the time is shown as written)");
        else Line("Sent:", "not recorded in a form this program can read");
        // The sent time as the file itself holds it, always shown beneath, so the page can be checked against the email.
        if (mail.SentRaw.Trim().Length > 0) Line("As recorded in the email:", mail.SentRaw);
        else if (mail.Sent is DateTimeOffset stored) Line("As recorded in the file:", $"{MailTime.Clock(stored)} (UTC{MailTime.Offset(stored.Offset)})");
        Line("Subject:", subject.Length > 0 ? subject : "(no subject)");
        notExtracted ??= Array.Empty<MailAttachment>();
        if (listed.Count + notExtracted.Count == 0) Line("Attachments:", "none");
        else
        {
            var runs = new List<MailRun> { new($"Attachments ({listed.Count + notExtracted.Count}):", Bold: true) };
            for (int i = 0; i < listed.Count; i++) runs.Add(new MailRun($"\n{i + 1}. {savedAs[i]} ({Size(listed[i].Data.Length)})"));
            for (int i = 0; i < notExtracted.Count; i++)
                runs.Add(new MailRun($"\n{listed.Count + i + 1}. {OneLine(notExtracted[i].Name)} " + (notExtracted[i].LinkedOnly
                    ? "(a linked file, not held in the message: the message holds only a link to it)"
                    : "(an attached email, not extracted: it is in the original email only)")));
            blocks.Add(new MailParagraph(runs));
        }
        blocks.Add(new MailRule());
        // An email whose contents could not be read is not one with no body: the page says which it is.
        if (mail.NotRead.Length > 0) blocks.Add(new MailParagraph(new List<MailRun> { new($"[{mail.NotRead}]", Italic: true) }));
        else if (body.Blocks.Count == 0) blocks.Add(new MailParagraph(new List<MailRun> { new("[The email has no body.]", Italic: true) }));
        blocks.AddRange(body.Blocks);

        string all = Text(blocks);
        if (all.Any(c => (c >= 0x0590 && c <= 0x08FF) || (c >= 0xFB1D && c <= 0xFDFF) || (c >= 0xFE70 && c <= 0xFEFF)))
            notes.Add("CHECK THIS FILE: the email has text in a script written from right to left (Hebrew or Arabic, say). This program sets every letter down from left to right and does not join letters, so those words will not read as they should. Check them against the original.");
        if (all.Any(c => (c >= 0x0900 && c <= 0x0E7F) || (c >= 0x1000 && c <= 0x109F) || (c >= 0x1780 && c <= 0x17FF)))
            notes.Add("CHECK THIS FILE: the email has text in a script whose letters combine as they are written (Hindi, Tamil or Thai, say). This program does not combine them, so those words may not read as they should. Check them against the original.");
        var joined = MailSymbols.Joined(all);
        if (joined.Count > 0)
            notes.Add("CHECK THIS FILE: the email has emoji that are several joined into one picture (a skin tone, a family or a flag, say). This program does not join them: it draws each part by itself, side by side. "
                + $"Check them against the original: {MailSymbols.List(joined)}.");
        var noShape = canWrite == null ? new List<string>() : MailSymbols.Characters(all).Where(c => !canWrite(c)).Distinct().Select(MailSymbols.Written).ToList();
        if (noShape.Count > 0)
            notes.Add("CHECK THIS FILE: no font this program uses on this computer has a shape for some of the email's characters, so each is drawn as an empty box or not at all. "
                + $"Check them against the original: {MailSymbols.List(noShape)}.");
        if (MailSymbols.Characters(all).Any(c => c >= 0x1F000 && (canWrite == null || canWrite(c))))
            notes.Add("The email has emoji. Each is drawn in one colour, in the shape Windows' own emoji font gives it, which may differ from the picture the sender saw.");
        return new Page(blocks, subject.Length > 0 ? subject : "Email", body, fromHtml, listed.ToList(), notes);
    }

    /// <summary>How many lines of a table's cell are sure to fit on one page. The page holds about sixty; the count of lines is only an estimate, so room is left.</summary>
    public const int MostLinesInACell = 40;

    /// <summary>
    /// A row of a table is drawn whole on one page, so a cell with more text than a page holds would run off the
    /// foot of the page. A table with such a cell is not drawn as a table: its cells are set out as ordinary
    /// paragraphs, in order, with a line between one row and the next. Paragraphs run on from page to page.
    /// </summary>
    /// <param name="setOut">How many tables were set out this way.</param>
    /// <param name="every">True: set out every table so, whatever its size. The rule above is an estimate, and this is what is done when a PDF drawn by it fails its text check.</param>
    public static List<MailBlock> WithoutOversizeTables(IReadOnlyList<MailBlock> blocks, out int setOut, bool every = false)
    {
        var made = new List<MailBlock>();
        setOut = 0;
        foreach (var block in blocks)
        {
            if (block is not MailTable table) { made.Add(block); continue; }
            // How many columns the table has is worked out once. Worked out afresh for every cell, a table of 50,000 rows took half a minute.
            int columns = table.Rows.Count == 0 ? 1 : Math.Max(1, table.Rows.Max(r => r.Count));
            if (!every && !table.Rows.Any(row => row.Any(cell => Lines(cell, columns) > MostLinesInACell)))
            {
                made.Add(block);
                continue;
            }
            setOut++;
            made.Add(new MailRule());
            foreach (var row in table.Rows)
            {
                foreach (var cell in row.Where(c => c.Any(r => r.Text.Trim().Length > 0))) made.Add(new MailParagraph(cell.ToList()));
                made.Add(new MailRule());
            }
        }
        return made;
    }

    /// <summary>About how many lines a cell's text takes in a table of so many columns, counted generously: letters are taken as wide ones.</summary>
    static int Lines(List<MailRun> cell, int columns)
    {
        // The page is 17 cm across (482 points) and a cell's text is 9 points high. A letter is taken as six tenths of that
        // across, and a letter of Chinese, Japanese or Korean, or an emoji, as twice a letter.
        double across = Math.Max(4, (482.0 / columns - 6) / (9 * 0.6));
        int lines = 0;
        foreach (string line in string.Concat(cell.Select(r => r.Text)).Split('\n'))
        {
            double letters = line.Sum(c => c >= 0x1100 ? 2.0 : 1.0);
            lines += Math.Max(1, (int)Math.Ceiling(letters / across));
        }
        return lines;
    }

    public static string Size(long bytes) => bytes < 1024 ? $"{bytes} bytes" : bytes < 1024 * 1024 ? $"{bytes / 1024.0:0.#} KB" : $"{bytes / (1024.0 * 1024.0):0.#} MB";

    /// <summary>All the text of the blocks, in the order it is drawn.</summary>
    public static string Text(IEnumerable<MailBlock> blocks)
    {
        var text = new StringBuilder();
        foreach (var block in blocks)
        {
            if (block is MailParagraph p) foreach (var run in p.Runs) text.Append(run.Text);
            else if (block is MailTable t) foreach (var row in t.Rows) foreach (var cell in row) { foreach (var run in cell) text.Append(run.Text); text.Append('\n'); }
            text.Append('\n');
        }
        return text.ToString();
    }

    /// <summary>What is left of text when everything that takes no ink is removed: spaces, line breaks, and characters with no shape.</summary>
    static string Ink(string text)
    {
        var kept = new StringBuilder(text.Length);
        foreach (char c in text)
            if (!char.IsWhiteSpace(c) && !char.IsControl(c) && char.GetUnicodeCategory(c) != UnicodeCategory.Format) kept.Append(c);
        return kept.ToString();
    }

    /// <summary>
    /// Compares the text the page was given with the text read back from the finished PDF, letter by letter and in
    /// order, ignoring only spaces and line breaks (the PDF holds words at places on a page, not the spaces between).
    /// </summary>
    public static TextCheck Check(IReadOnlyList<MailBlock> blocks, IEnumerable<string> readBack)
    {
        string given = Text(blocks), expected = Ink(given), found = Ink(string.Concat(readBack));
        int words = given.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
        if (expected == found) return new TextCheck(words, expected.Length, "");
        int at = 0;
        while (at < expected.Length && at < found.Length && expected[at] == found[at]) at++;
        string Near(string s)
        {
            int from = Math.Max(0, at - 20), to = Math.Min(s.Length, at + 20);
            // An emoji is written as two halves: neither end of the piece quoted may fall between them.
            if (from < to && char.IsLowSurrogate(s[from])) from++;
            if (to > from && char.IsHighSurrogate(s[to - 1])) to--;
            return s[from..to];
        }
        string problem = at >= found.Length
            ? $"the PDF's text stops early, after {found.Length:N0} of {expected.Length:N0} characters (near '{Near(expected)}')"
            : at >= expected.Length
                ? $"the PDF holds more text than the email gave it ({found.Length:N0} characters against {expected.Length:N0})"
                : $"the text differs after {at:N0} of {expected.Length:N0} characters: the email has '{Near(expected)}' where the PDF has '{Near(found)}'";
        return new TextCheck(words, expected.Length, problem);
    }
}
