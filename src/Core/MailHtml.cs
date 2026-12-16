using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AnnexureTools;

/// <summary>Where a picture in an email's body says it is to be found.</summary>
public enum PictureSource { InsideTheEmail, WrittenIntoTheBody, WebAddress, NetworkShare, FileOnAComputer, Other, NoSource }

/// <summary>An email's body as plain building blocks, and what was left out of it on the way.</summary>
public sealed class MailBody
{
    public List<MailBlock> Blocks = new();
    public int PicturesShown;
    /// <summary>One entry for each picture that was not shown, saying where the email wanted it fetched from.</summary>
    public List<PictureSource> PicturesNotShown = new();
    /// <summary>Pictures inside the email that could not be drawn. They stay in the list of attachments.</summary>
    public int PicturesNotDrawn;
    /// <summary>
    /// Pictures inside the email that say they are larger than this program unpacks, each as it is named in the log: its name where
    /// it has one, and its size in dots. None is handed to the page drawer. One that came as a part of the email stays in the list of attachments.
    /// </summary>
    public List<string> PicturesTooLarge = new();
    /// <summary>
    /// The names of pictures that hold more than one frame (a moving picture, say), of which only the first is
    /// drawn. One that came as a part of the email stays in the list of attachments, so that it is saved whole.
    /// </summary>
    public List<string> FirstFrameOnly = new();
    /// <summary>
    /// Places where the email turns the order of the letters about, so that a mail program shows them from right to left: by a mark among
    /// the letters, or by an element or a style that asks for it. The page has the letters in the order they are stored. The letters
    /// after the first such place, as stored, are kept for the log.
    /// </summary>
    public int OrderTurned;
    public string FirstTurned = "";
    /// <summary>Passages the email marks as not to be displayed. They are not shown here either.</summary>
    public int HiddenPassages;
    /// <summary>Of those, the ones that held words. The words are in the email, though a reader of it does not see them.</summary>
    public int HiddenWithWords;
    /// <summary>How many words the hidden passages held in all, and the first few of them as written, for the log.</summary>
    public int HiddenWordCount;
    public List<string> FirstHiddenWords = new();
    public const int HiddenWordsKept = 12;
    /// <summary>
    /// Of the hidden passages holding words, those that are more than a line of words: one whose element was never closed, so that it
    /// took in whatever followed, and one that holds paragraphs or other blocks of its own. Either may hide what a reader is shown.
    /// </summary>
    public int HiddenNeverClosed, HiddenHoldingBlocks;
    /// <summary>
    /// Pieces of raised or lowered text that hold figures: raised or lowered by a 'sup' or 'sub' element, or by an element's own style of
    /// 'vertical-align: super' or 'sub'. Each is written after '^' or '_', so that it does not run into the figures beside it.
    /// </summary>
    public int RaisedOrLowered;
    /// <summary>
    /// Passages the email strikes through. The page cannot show the line, so each is written between '[struck through: ' and ']'.
    /// How many words they hold in all, and the first few as written, for the log.
    /// </summary>
    public int StruckPassages, StruckWordCount;
    public List<string> FirstStruckWords = new();
    public const string StruckOpens = "[struck through: ", StruckCloses = "]";
    /// <summary>
    /// Style sheets in the email that hold 'line-through', the setting that strikes text through. Style sheets are not read, so which words
    /// such a sheet strikes, if any, is not known: they are on the page as ordinary words, and the log says so.
    /// </summary>
    public int StyleSheetsThatStrike;
    /// <summary>
    /// Empty, or why the reading of the HTML stopped before its end, in words that follow 'the email's HTML': it opens
    /// an element (a script, say) or a comment and never closes it, or it holds more elements than are read. The rest
    /// of the body was left out.
    /// </summary>
    public string CutShortBy = "";
    /// <summary>How many elements may be open at once, one inside another, before the next is passed over. No real email comes near it.</summary>
    public const int DeepestRead = 400;
    /// <summary>
    /// Elements passed over because more than that many were open. Only the words of such an element are read: what the email says of it
    /// (that it is hidden, struck through, raised or lowered, or where a link leads) is not. The first words read after the first of them
    /// are kept for the log, so that the place can be found in the email.
    /// </summary>
    public int PassedOverTooDeep;
    public List<string> FirstWordsTooDeep = new();
    /// <summary>Elements this program does not draw (a drawing, an embedded page) that held words, by name, with how many of each. The words are not on the page.</summary>
    public Dictionary<string, int> LeftOutElements = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Passages holding words that the email wrote for one mail program only (inside a conditional comment). They are not on the page.</summary>
    public int ForOneProgramOnly;
    /// <summary>The attachments that were drawn in the body: the very parts, since two parts of an email can share a content ID.</summary>
    public List<MailAttachment> Drawn = new();
}

/// <summary>
/// Turns the HTML of an email's body into plain building blocks: paragraphs, simple tables, and pictures. Nothing
/// of the HTML itself is passed on, so no script, style sheet, frame, form or link to anything outside can reach
/// the PDF. A picture is taken only from bytes inside the email. A picture the email wants fetched from anywhere
/// else (the web, a network share, a file on a computer) is never fetched or opened: a line says it is not shown.
/// </summary>
public static class MailHtml
{
    /// <summary>
    /// Elements whose contents are not text to be read: they are skipped whole. 'head' and 'xml' are not among them. A mail program
    /// shows words written straight into either, and what a head ordinarily holds (a title, a style sheet, a script) is skipped
    /// in its own right.
    /// </summary>
    static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "title", "svg", "math", "object", "embed", "iframe", "frame", "frameset", "noframes",
        "template", "applet", "audio", "video", "canvas", "datalist", "meta", "link", "base",
    };
    /// <summary>Of those, the ones that hold instructions to a program and never words for a reader. Words found inside any other skipped element are counted, so the log can say so.</summary>
    static readonly HashSet<string> NeverWords = new(StringComparer.OrdinalIgnoreCase) { "script", "style", "title", "meta", "link", "base" };
    static readonly HashSet<string> Void = new(StringComparer.OrdinalIgnoreCase)
        { "br", "img", "hr", "input", "col", "wbr", "area", "source", "track", "param", "meta", "link", "base", "embed", "frame" };
    static readonly HashSet<string> Blocky = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "h1", "h2", "h3", "h4", "h5", "h6", "li", "ul", "ol", "blockquote", "pre", "center", "section", "article", "header", "footer", "address",
        "dl", "dt", "dd", "form", "fieldset", "button", "textarea", "select", "option", "optgroup", "noscript", "table", "thead", "tbody", "tfoot", "tr", "td", "th", "caption", "main", "aside", "nav", "figure", "figcaption",
        "details", "summary", "dialog", "menu", "dir", "hgroup", "search", "legend",
    };

    public static PictureSource Classify(string source)
    {
        string s = source.Trim().Trim('"', '\'').Trim();
        if (s.StartsWith("cid:", StringComparison.OrdinalIgnoreCase)) return PictureSource.InsideTheEmail;
        if (s.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return PictureSource.WrittenIntoTheBody;
        string slashes = s.Replace('\\', '/');
        if (slashes.StartsWith("//")) return s.StartsWith("\\\\") ? PictureSource.NetworkShare : PictureSource.WebAddress;
        var scheme = Regex.Match(s, @"^([A-Za-z][A-Za-z0-9+.\-]*):");
        if (!scheme.Success || scheme.Groups[1].Length == 1) return PictureSource.FileOnAComputer;       // a path, with or without a drive letter
        string name = scheme.Groups[1].Value.ToLowerInvariant();
        if (name is "http" or "https" or "ftp" or "ftps" or "ws" or "wss") return PictureSource.WebAddress;
        // Only a name for the log: the picture is not opened whichever it is. A file: address that goes straight to a drive letter is a file on a computer.
        if (name == "file") return Regex.IsMatch(slashes, @"^file:(//localhost/|///|/)?[A-Za-z]:", RegexOptions.IgnoreCase) ? PictureSource.FileOnAComputer : PictureSource.NetworkShare;
        return PictureSource.Other;
    }

    public static string Describe(PictureSource source) => source switch
    {
        PictureSource.WebAddress => "at a web address",
        PictureSource.NetworkShare => "on a network share",
        PictureSource.FileOnAComputer => "in a file on a computer",
        PictureSource.InsideTheEmail => "named as inside the email, but not there",
        PictureSource.WrittenIntoTheBody => "written into the body in a form that could not be read",
        PictureSource.NoSource => "with words to describe it and no picture named",
        _ => "somewhere this program does not know how to describe",
    };

    /// <summary>A plain-text body: a paragraph for each run of lines, with the line breaks kept.</summary>
    public static MailBody FromText(string text)
    {
        var body = new MailBody();
        foreach (var paragraph in Regex.Split(text.Replace("\r\n", "\n").Replace('\r', '\n'), @"\n[ \t]*\n"))
        {
            if (TurnedAbout.Count(paragraph) is > 0 and var turned)
            {
                if (body.OrderTurned == 0) body.FirstTurned = TurnedAbout.After(paragraph);
                body.OrderTurned += turned;
            }
            string clean = Clean(paragraph).Trim('\n');
            if (clean.Trim().Length > 0) body.Blocks.Add(new MailParagraph(new List<MailRun> { new(clean) }));
        }
        return body;
    }

    /// <summary>Takes out what cannot be drawn: control characters, and characters that have no shape of their own (among them the soft hyphen).</summary>
    public static string Clean(string text)
    {
        var kept = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            // What parts two words still parts them: a tab, a form feed, a vertical tab, the 'next line' character, and a carriage return that has no line feed after it.
            if (c is '\t' or '\f' or '\v' or '\u0085') { kept.Append(' '); continue; }
            if (c == '\r') { if (i + 1 >= text.Length || text[i + 1] != '\n') kept.Append(' '); continue; }
            // The mark that joins emoji into one picture is kept where it joins two, so that the page's notes can name the emoji.
            if (c == MailSymbols.Joiner && kept.Length > 0 && MailSymbols.IsPictureHalf(kept[^1]) && i + 1 < text.Length && MailSymbols.IsPictureHalf(text[i + 1])) { kept.Append(c); continue; }
            if (c != '\n' && (char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format)) continue;
            if (c >= 0xFE00 && c <= 0xFE0F) continue;       // asks for one look of a character over another; it has no shape itself
            kept.Append(c);
        }
        return kept.ToString();
    }

    sealed class Element
    {
        public string Tag = "";
        public bool Bold, Italic, Underline, Mono, Pre;
        /// <summary>Struck through. An element inside cannot take the line away again.</summary>
        public bool Struck;
        /// <summary>Not displayed at all: nothing inside it can be shown, whatever its own style says.</summary>
        public bool Gone;
        /// <summary>Not visible. Unlike 'Gone', an element inside it can make itself visible again.</summary>
        public bool Invisible;
        /// <summary>Of no size: its letters are there and take up no room. An element inside can give itself a size again.</summary>
        public bool NoSize;
        public bool Hidden => Gone || Invisible || NoSize;
        /// <summary>Set inside raised or lowered text, until its first words have been seen.</summary>
        public Raising? Raise;
        /// <summary>The hidden passage this is part of, so that one holding words is counted once.</summary>
        public HiddenPassage? Passage;
        /// <summary>True for the element at which a hidden passage begins.</summary>
        public bool BeginsHidden;
        /// <summary>What the element's own tag said, kept so that it can be begun again where HTML carries it on into the next block.</summary>
        public Dictionary<string, string>? Attributes;
        public int Heading, Indent;
        public string? Link;
        /// <summary>Where the link's own words begin: which run of the paragraph, how far into it, and which paragraph that was.</summary>
        public int LinkRun, LinkOffset, LinkParagraph;
    }

    sealed class Raising { public char Mark; public bool Decided; }
    /// <summary>A size or an opacity of nought, however written: '0', '0px', '0.0em', '.0', '0%'.</summary>
    static readonly Regex Nought = new(@"^[+-]?(0+(\.0*)?|\.0+)[a-z%]*$", RegexOptions.CultureInvariant);
    /// <summary>A font size measured against the size around it. Inside an element of no size it is still no size.</summary>
    static readonly Regex AgainstParent = new(@"(em|ex|ch|lh|%)$|^(smaller|larger|inherit|unset|revert)$", RegexOptions.CultureInvariant);
    /// <summary>Where a link leads, without the 'https://' in front or a '/' at the end, for telling whether its words are the same address.</summary>
    static string Bare(string address) => Regex.Replace(address.Trim(), @"^https?://", "", RegexOptions.IgnoreCase).TrimEnd('/').ToLowerInvariant();
    sealed class HiddenPassage { public bool HoldsWords, HoldsBlocks, NeverClosed; }
    /// <summary>
    /// Elements whose beginning ends a paragraph still open, as HTML lays down: a paragraph cannot hold any of them. And the elements a
    /// paragraph is not looked for beyond: one opened outside a table's cell is not ended by a block inside the cell.
    /// </summary>
    static readonly HashSet<string> EndsParagraph = new(StringComparer.OrdinalIgnoreCase)
    {
        "address", "article", "aside", "blockquote", "center", "details", "dialog", "dir", "div", "dl", "fieldset", "figcaption", "figure", "footer", "form",
        "h1", "h2", "h3", "h4", "h5", "h6", "header", "hgroup", "hr", "main", "menu", "nav", "ol", "p", "pre", "section", "summary", "table", "ul",
    };
    static readonly HashSet<string> CarriedOn = new(StringComparer.OrdinalIgnoreCase) { "a", "b", "big", "code", "em", "font", "i", "nobr", "s", "small", "strike", "strong", "tt", "u" };
    static readonly string[] Paragraph = { "p" }, Item = { "li" }, Cell = { "td", "th" }, Row = { "tr" }, RowGroup = { "tbody", "thead", "tfoot" }, Term = { "dd", "dt" };
    static readonly string[] AroundParagraph = { "td", "th", "table", "caption", "button", "object" }, AroundItem = { "ul", "ol", "td", "th", "table" }, AroundCell = { "table" }, AroundTerm = { "dl", "td", "th", "table" };
    static readonly Regex HiddenWord = new(@"[\p{L}\p{N}]+(?:[.,'\u2019][\p{L}\p{N}]+)*", RegexOptions.CultureInvariant);

    sealed class TableInProgress
    {
        public List<List<List<MailBlock>>> Rows = new();
        public List<MailBlock> Outer = null!;
    }

    /// <param name="canDraw">Says whether a picture's bytes can be drawn. Null: every picture can.</param>
    /// <param name="onlyFirstFrame">Says whether a picture holds more than one frame, of which only the first is drawn. Null: none does.</param>
    /// <param name="wordsOnly">True: only the email's own words are given, for comparing one body with another. Nothing is added that this program writes of its own accord.</param>
    public static MailBody FromHtml(string html, IReadOnlyList<MailAttachment> attachments, Func<byte[], bool>? canDraw = null, Func<byte[], bool>? onlyFirstFrame = null, bool wordsOnly = false)
    {
        var body = new MailBody();
        var output = body.Blocks;
        var runs = new List<MailRun>();
        StringBuilder? tail = null;
        var open = new List<Element>();
        var lists = new List<(bool Numbered, int Count)>();
        var tables = new List<TableInProgress>();
        var now = new Element();
        string pendingBullet = "";
        // How many times a paragraph has been ended, so that a link can tell whether the paragraph it began in is still the one in hand.
        int ended = 0;
        // Set where an element turns the order of its letters about and none have yet been kept for the log: the next words read are the ones.
        bool turnedAwaitsWords = false;

        void Flush()
        {
            // Spaces at either end of a paragraph, and paragraphs with nothing to read in them, are dropped.
            Settle();
            ended++;
            // The empty runs at the start are counted and taken away together. Taken one at a time from the front of the list, 200,000 of them took a quarter of a minute.
            int empty = 0;
            while (empty < runs.Count && runs[empty].Text.Trim(' ', '\n', '\u00A0').Length == 0) empty++;
            if (empty > 0) runs.RemoveRange(0, empty);
            while (runs.Count > 0 && runs[^1].Text.Trim(' ', '\n', '\u00A0').Length == 0) runs.RemoveAt(runs.Count - 1);
            if (runs.Count > 0)
            {
                // Text set as typed keeps the spaces it begins with.
                runs[0] = runs[0] with { Text = now.Pre ? runs[0].Text.TrimStart('\n') : runs[0].Text.TrimStart(' ', '\n') };
                runs[^1] = runs[^1] with { Text = runs[^1].Text.TrimEnd(' ', '\n') };
                MarkStruck();
                if (pendingBullet.Length > 0) runs.Insert(0, new MailRun(pendingBullet));
                output.Add(new MailParagraph(runs.ToList(), now.Heading, now.Indent));
                pendingBullet = "";
            }
            runs.Clear();
        }

        // Words struck through are set between two marks, since the line itself cannot be drawn. A space at either end of them stays outside the marks.
        void MarkStruck()
        {
            if (wordsOnly || !runs.Any(r => r.Struck)) return;
            var marked = new List<MailRun>();
            for (int r = 0; r < runs.Count; r++)
            {
                if (!runs[r].Struck || runs[r].Text.Trim(' ', '\n', '\u00A0').Length == 0) { marked.Add(runs[r] with { Struck = false }); continue; }
                int last = r;
                for (int next = r + 1; next < runs.Count && runs[next].Struck && !runs[next].Text.Contains('\n'); next++) if (runs[next].Text.Trim(' ', '\u00A0').Length > 0) last = next;
                string first = runs[r].Text, final = runs[last].Text;
                string lead = first[..(first.Length - first.TrimStart(' ').Length)], trail = final[final.TrimEnd(' ').Length..];
                if (lead.Length > 0) marked.Add(new MailRun(lead));
                marked.Add(new MailRun(MailBody.StruckOpens));
                var whole = new StringBuilder();
                for (int k = r; k <= last; k++)
                {
                    string text = runs[k].Text;
                    if (k == r) text = text.TrimStart(' ');
                    if (k == last) text = text.TrimEnd(' ');
                    marked.Add(runs[k] with { Text = text });
                    whole.Append(text);
                }
                foreach (var word in whole.ToString().Split(new[] { ' ', '\u00A0' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    body.StruckWordCount++;
                    if (body.FirstStruckWords.Count < MailBody.HiddenWordsKept) body.FirstStruckWords.Add(word);
                }
                marked.Add(new MailRun(MailBody.StruckCloses));
                if (trail.Length > 0) marked.Add(new MailRun(trail));
                body.StruckPassages++;
                r = last;
            }
            runs.Clear();
            runs.AddRange(marked);
        }

        // Text added to the last run is gathered here and joined to it only when the run is next looked at: an email can
        // put a hundred thousand scraps of text into one run, and joining each to all that came before takes far too long.
        void Settle()
        {
            if (tail != null && runs.Count > 0) runs[^1] = runs[^1] with { Text = tail.ToString() };
            tail = null;
        }

        void Say(string text)
        {
            if (text.Length == 0) return;
            if (now.Hidden)
            {
                if (!text.Any(char.IsLetterOrDigit)) return;
                if (now.Passage is { HoldsWords: false } passage) { passage.HoldsWords = true; body.HiddenWithWords++; }
                foreach (Match word in HiddenWord.Matches(text))
                {
                    body.HiddenWordCount++;
                    if (body.FirstHiddenWords.Count < MailBody.HiddenWordsKept) body.FirstHiddenWords.Add(Clean(word.Value));
                }
                return;
            }
            // A mark that turns the order of the letters about is counted before it is dropped with the other marks that have no shape.
            if (TurnedAbout.Count(text) is > 0 and var turned)
            {
                if (body.OrderTurned == 0) { body.FirstTurned = TurnedAbout.After(text); turnedAwaitsWords = false; }
                body.OrderTurned += turned;
            }
            else if (turnedAwaitsWords && text.Any(char.IsLetterOrDigit))
            {
                body.FirstTurned = TurnedAbout.Sample(text);
                turnedAwaitsWords = false;
            }
            text = Clean(text);
            if (!now.Pre)
            {
                text = Regex.Replace(text, @"[ \n\r\f\v]+", " ");
                char before = runs.Count == 0 ? ' ' : tail != null ? (tail.Length == 0 ? '\0' : tail[^1]) : runs[^1].Text.Length == 0 ? '\0' : runs[^1].Text[^1];
                bool afterSpace = before is ' ' or '\n';
                if (afterSpace) text = text.TrimStart(' ');
            }
            if (text.Length == 0) return;
            if (body.PassedOverTooDeep > 0 && body.FirstWordsTooDeep.Count < MailBody.HiddenWordsKept)
                foreach (Match word in HiddenWord.Matches(text))
                {
                    if (body.FirstWordsTooDeep.Count >= MailBody.HiddenWordsKept) break;
                    body.FirstWordsTooDeep.Add(word.Value);
                }
            // Raised or lowered figures would otherwise read as part of the figures beside them ('$5' and a raised '00' as '$500').
            if (now.Raise is { Decided: false } raise && text.Trim(' ', '\u00A0').Length > 0)
            {
                raise.Decided = true;
                if (!wordsOnly && text.Any(char.IsDigit)) { text = raise.Mark + text.TrimStart(' '); body.RaisedOrLowered++; }
            }
            if (runs.Count > 0 && runs[^1] is var last && last.Bold == now.Bold && last.Italic == now.Italic && last.Underline == now.Underline && last.Mono == now.Mono && last.Struck == now.Struck)
                (tail ??= new StringBuilder(last.Text)).Append(text);
            else { Settle(); runs.Add(new MailRun(text, now.Bold, now.Italic, now.Underline, now.Mono, now.Struck)); }
        }


        void Aside(string text)
        {
            Flush();
            if (wordsOnly) return;
            output.Add(new MailParagraph(new List<MailRun> { new(text, Italic: true) }, 0, now.Indent));
        }

        // A picture written into the body is read from its letters once, however often the body shows it, and a picture that is byte for byte
        // the same as one already read is that picture: the page drawer is handed one array for all its places, and unpacks it once.
        var written = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        var known = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        byte[]? Written(string source)
        {
            if (written.TryGetValue(source, out var before)) return before;
            byte[]? data = null;
            var m = Regex.Match(source, @"^data:image/[A-Za-z0-9.+\-]+;base64,(.*)$", RegexOptions.IgnoreCase | RegexOptions.Singleline);
            if (m.Success)
            {
                try { data = Convert.FromBase64String(Regex.Replace(Uri.UnescapeDataString(m.Groups[1].Value), @"\s+", "")); }
                catch (FormatException) { data = null; }
            }
            if (data != null)
            {
                string print = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));
                if (known.TryGetValue(print, out var same)) data = same;
                else known[print] = data;
            }
            return written[source] = data;
        }
        // Asked of the picture's own opening bytes, before the page drawer is asked anything: one too large is not handed to it at all.
        string? TooLarge(byte[] data) =>
            PictureLimits.TooLarge(data) && PictureLimits.DeclaredSize(data) is var (width, height) ? $"{width:N0} by {height:N0} dots" : null;
        bool Draws(byte[] data) => !PictureLimits.TooLarge(data) && (canDraw == null || canDraw(data));

        void Picture(Dictionary<string, string> attributes)
        {
            if (now.Hidden) return;
            string source = attributes.GetValueOrDefault("src", "").Trim();
            string described = Clean(attributes.GetValueOrDefault("alt", "")).Replace('\n', ' ').Trim();
            string alt = described.Length > 0 ? $" The email describes it as '{described}'." : "";
            if (source.Length == 0)
            {
                // Nothing to draw. The words that describe it are still words of the email, and a mail program shows them in the picture's place.
                if (described.Length == 0) return;
                body.PicturesNotShown.Add(PictureSource.NoSource);
                Aside($"[A picture belongs here, but the email names no picture to show.{alt}]");
                return;
            }
            var kind = Classify(source);
            byte[]? data = null;
            string name = "picture";
            if (kind == PictureSource.InsideTheEmail)
            {
                string id = Uri.UnescapeDataString(source[4..]).Trim('<', '>');
                // Two parts can share an ID. The picture meant is the first that can be drawn, or failing that the first.
                var named = attachments.Where(a => a.ContentId.Length > 0 && a.ContentId.Equals(id, StringComparison.OrdinalIgnoreCase) && a.Data.Length > 0).ToList();
                var held = named.Count > 1 ? named.FirstOrDefault(a => Draws(a.Data)) ?? named[0] : named.FirstOrDefault();
                if (held != null)
                {
                    if (TooLarge(held.Data) is string size)
                    {
                        body.PicturesTooLarge.Add($"'{Clean(held.Name).Replace('\n', ' ')}' ({size})");
                        Aside($"[A picture belongs here ('{Clean(held.Name)}'), but it is too large for this program to draw: {size}. It is saved with the attachments.{alt}]");
                    }
                    else if (Draws(held.Data))
                    {
                        Flush();
                        output.Add(new MailPicture(held.Data, held.Name));
                        body.PicturesShown++;
                        if (onlyFirstFrame != null && onlyFirstFrame(held.Data)) body.FirstFrameOnly.Add(Clean(held.Name).Replace('\n', ' '));
                        else body.Drawn.Add(held);
                    }
                    else
                    {
                        body.PicturesNotDrawn++;
                        Aside($"[A picture belongs here ('{Clean(held.Name)}'), but it is of a kind this program cannot draw. It is saved with the attachments.{alt}]");
                    }
                    return;
                }
            }
            else if (kind == PictureSource.WrittenIntoTheBody)
            {
                // The picture's bytes are written out in the body itself, so they are inside the email.
                data = Written(source);
                if (data != null && TooLarge(data) is string size)
                {
                    body.PicturesTooLarge.Add($"a picture written into the body ({size})");
                    Aside($"[A picture belongs here, but it is too large for this program to draw: {size}. It is written into the body of the email, and is in the original email only.{alt}]");
                    return;
                }
                if (data != null && data.Length > 0 && Draws(data))
                {
                    Flush();
                    output.Add(new MailPicture(data, name));
                    body.PicturesShown++;
                    if (onlyFirstFrame != null && onlyFirstFrame(data)) body.FirstFrameOnly.Add("a picture written into the body");
                    return;
                }
            }
            body.PicturesNotShown.Add(kind);
            Aside(kind is PictureSource.InsideTheEmail or PictureSource.WrittenIntoTheBody
                ? $"[A picture belongs here, but it could not be shown: it is {Describe(kind)}.{alt}]"
                : $"[A picture belongs here, but it is not shown: the email keeps it {Describe(kind)}, and this program fetches nothing.{alt}]");
        }

        void OpenTable()
        {
            Flush();
            tables.Add(new TableInProgress { Outer = output });
        }
        void OpenRow()
        {
            if (tables.Count == 0) return;
            Flush();
            tables[^1].Rows.Add(new List<List<MailBlock>>());
            output = tables[^1].Outer;
        }
        void OpenCell()
        {
            if (tables.Count == 0) return;
            Flush();
            if (tables[^1].Rows.Count == 0) tables[^1].Rows.Add(new List<List<MailBlock>>());
            var cell = new List<MailBlock>();
            tables[^1].Rows[^1].Add(cell);
            output = cell;
        }
        void CloseTable()
        {
            if (tables.Count == 0) return;
            Flush();
            var table = tables[^1];
            tables.RemoveAt(tables.Count - 1);
            output = table.Outer;
            var rows = table.Rows.Where(r => r.Count > 0).ToList();
            int columns = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
            bool plain = rows.All(r => r.All(c => c.All(b => b is MailParagraph { Heading: 0 })));
            // Most tables in an email are there to arrange the page, not to hold a table. Only a simple grid of text is kept as one.
            if (plain && columns is >= 2 and <= 6 && rows.Count >= 2 && tables.Count == 0 && rows.Sum(r => r.Count) >= 4)
            {
                output.Add(new MailTable(rows.Select(r => r.Select(c =>
                {
                    var cellRuns = new List<MailRun>();
                    foreach (var paragraph in c.Cast<MailParagraph>())
                    {
                        if (cellRuns.Count > 0) cellRuns.Add(new MailRun("\n"));
                        cellRuns.AddRange(paragraph.Runs);
                    }
                    return cellRuns;
                }).ToList()).ToList()));
                return;
            }
            foreach (var row in rows) foreach (var cell in row) output.AddRange(cell);
        }

        var passages = new List<HiddenPassage>();
        // HTML lets some end tags be left out: a paragraph ends where a block begins, a cell at the next cell, a row at the next row, an item
        // at the next item. A mail program ends them there, so a hidden one of these does not take in what follows it.
        // Where the element ended holds bold, a link or the like still open, HTML carries those on into what follows: they are begun again,
        // outside the element that ended, so that they no longer take after it (a hidden paragraph, say).
        bool carryingOn = false, begunAgain = false;
        void EndImplied(string[] tags, string[] around)
        {
            if (open.Count == 0) return;
            if (Array.IndexOf(tags, now.Tag) >= 0) { Pop(now.Tag, implied: true); return; }
            if (Array.IndexOf(around, now.Tag) >= 0) return;
            for (int k = open.Count - 1; k >= 1; k--)
            {
                if (Array.IndexOf(around, open[k].Tag) >= 0) return;
                if (Array.IndexOf(tags, open[k].Tag) < 0) continue;
                var again = open.Skip(k + 1).Append(now).Where(e => CarriedOn.Contains(e.Tag)).ToList();
                carryingOn = true;
                Pop(open[k].Tag, implied: true);
                carryingOn = false;
                begunAgain = true;
                foreach (var e in again) Push(e.Tag, e.Attributes ?? new Dictionary<string, string>());
                begunAgain = false;
                return;
            }
        }

        void Push(string tag, Dictionary<string, string> attributes)
        {
            open.Add(now);
            string style = attributes.GetValueOrDefault("style", "").ToLowerInvariant().Replace(" ", "");
            now = new Element
            {
                Tag = tag, Attributes = attributes, Bold = now.Bold, Italic = now.Italic, Underline = now.Underline, Mono = now.Mono, Pre = now.Pre, Struck = now.Struck, Gone = now.Gone, Invisible = now.Invisible, Passage = now.Passage,
                NoSize = now.NoSize, Raise = now.Raise, Heading = now.Heading, Indent = now.Indent, Link = now.Link, LinkRun = now.LinkRun, LinkOffset = now.LinkOffset, LinkParagraph = now.LinkParagraph,
            };
            var says = Declarations(attributes.GetValueOrDefault("style", ""));
            bool wasHidden = now.Hidden;
            // Not displayed: by its style, or by the 'hidden' attribute where its own style does not say to display it after all
            // (a style counts for more than the attribute). An element inside one that is not displayed cannot undo that.
            string? display = says.GetValueOrDefault("display");
            if (display == "none" || says.GetValueOrDefault("mso-hide") == "all" || attributes.ContainsKey("hidden") && display is null or "revert" or "revert-layer") now.Gone = true;
            // Not visible: this is handed down, and an element can take itself out of it.
            switch (says.GetValueOrDefault("visibility"))
            {
                case "hidden": case "collapse": now.Invisible = true; break;
                case "visible": case "initial": now.Invisible = false; break;
            }
            // Wholly see-through, or of no size: the words are there and a reader sees none of them.
            if (says.GetValueOrDefault("opacity") is string opacity && Nought.IsMatch(opacity)) now.Gone = true;
            if (says.GetValueOrDefault("font-size") is string size)
            {
                if (Nought.IsMatch(size)) now.NoSize = true;
                else if (!AgainstParent.IsMatch(size)) now.NoSize = false;
            }
            if (now.Hidden && !wasHidden)
            {
                now.Passage = new HiddenPassage();
                now.BeginsHidden = true;
                passages.Add(now.Passage);
                body.HiddenPassages++;
            }
            else if (wasHidden && now.Passage != null && Blocky.Contains(tag)) now.Passage.HoldsBlocks = true;
            // An element or a style that has its letters shown from right to left, whatever they are, does what the mark for it does. It is counted where it
            // is shown, and once: an element begun again in the next block is the same element.
            string towards = (says.GetValueOrDefault("direction") ?? attributes.GetValueOrDefault("dir", "")).Trim().ToLowerInvariant();
            if (towards == "rtl" && !now.Hidden && !begunAgain && (tag == "bdo" || says.GetValueOrDefault("unicode-bidi") is "bidi-override" or "isolate-override"))
            {
                if (body.OrderTurned == 0) turnedAwaitsWords = true;
                body.OrderTurned++;
            }
            if (Regex.IsMatch(style, @"font-weight:(bold|[6-9]00)")) now.Bold = true;
            if (style.Contains("font-style:italic")) now.Italic = true;
            // Read from the settings already told apart: looking through the whole style again from each mention of the property took minutes on a long one.
            if (says.GetValueOrDefault("text-decoration") is string decoration) now.Underline = decoration.Contains("underline");
            if (says.GetValueOrDefault("text-decoration-line") is string line) now.Underline = line.Contains("underline");
            if ((says.GetValueOrDefault("text-decoration") ?? "").Contains("line-through") || (says.GetValueOrDefault("text-decoration-line") ?? "").Contains("line-through")) now.Struck = true;
            switch (tag)
            {
                case "b": case "strong": now.Bold = true; break;
                case "i": case "em": case "cite": case "var": now.Italic = true; break;
                case "u": case "ins": now.Underline = true; break;
                case "s": case "strike": case "del": now.Struck = true; break;
                case "code": case "tt": case "kbd": case "samp": now.Mono = true; break;
                case "pre": now.Mono = true; now.Pre = true; break;
                case "h1": case "h2": case "h3": case "h4": case "h5": case "h6": now.Heading = tag[1] - '0'; break;
                case "blockquote": case "dd": now.Indent = Math.Min(now.Indent + 1, 8); break;
                case "sup": now.Raise = new Raising { Mark = '^' }; break;
                case "sub": now.Raise = new Raising { Mark = '_' }; break;
                case "ul": case "ol":
                    // A numbered list begins where it says it does.
                    int first = tag == "ol" && int.TryParse(attributes.GetValueOrDefault("start", "").Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int start) && Math.Abs(start) < 10_000_000 ? start : 1;
                    lists.Add((tag == "ol", first - 1));
                    now.Indent = Math.Min(now.Indent + 1, 8);
                    break;
                case "li":
                    if (lists.Count > 0)
                    {
                        var list = lists[^1];
                        // An item can give its own number, and those after it count on from there.
                        int number = list.Numbered && int.TryParse(attributes.GetValueOrDefault("value", "").Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int own) && Math.Abs(own) < 10_000_000 ? own : list.Count + 1;
                        lists[^1] = (list.Numbered, number);
                        pendingBullet = list.Numbered ? $"{number}. " : "\u2022 ";
                    }
                    else pendingBullet = "\u2022 ";
                    if (wordsOnly) pendingBullet = "";
                    break;
                case "a":
                    now.Link = attributes.GetValueOrDefault("href", "").Trim();
                    // The place is kept as a run and a distance into it. Adding up the paragraph so far, for every link, took minutes where a paragraph held tens of thousands.
                    // Nor is the last run put together to measure it: it may be long, and there may be a link after every few words of it.
                    now.LinkRun = Math.Max(0, runs.Count - 1);
                    now.LinkOffset = runs.Count == 0 ? 0 : tail?.Length ?? runs[^1].Text.Length;
                    now.LinkParagraph = ended;
                    break;
                case "th": now.Bold = true; break;
            }
            // Raised or lowered by the element's own style, which is read as the 'sup' and 'sub' elements are. Where an element and its own style disagree, the style decides.
            // The setting is read only on an element that lies within a line (a 'span', say). On a paragraph, a heading, a list's item, a table's cell, or any other
            // block it raises and lowers nothing, and a mail program does nothing with it there, so the words of such a block are written as they are.
            if (!Blocky.Contains(tag) && tag is not ("html" or "head" or "body"))
                switch (says.GetValueOrDefault("vertical-align"))
                {
                    case "super": now.Raise = new Raising { Mark = '^' }; break;
                    case "sub": now.Raise = new Raising { Mark = '_' }; break;
                }
        }

        // 'implied' is true where HTML itself ends the element (a paragraph at a block, a cell at the next cell). Anything else that is
        // ended only because an element around it ended was never closed.
        void Pop(string tag, bool implied = false)
        {
            // Those still open, outermost first: 'now' is the innermost, and each entry of 'open' is the state to go back to.
            if (open.Count == 0) return;
            var chain = open.Skip(1).Append(now).ToList();
            int found = chain.FindLastIndex(e => e.Tag == tag);
            if (found < 0) return;
            for (int i = chain.Count - 1; i >= found; i--)
            {
                var closing = chain[i];
                if (closing.BeginsHidden && closing.Passage != null && i > found && !CanBeLeftOpen(closing.Tag)) closing.Passage.NeverClosed = true;
                if (closing.Tag is "ul" or "ol" && lists.Count > 0) lists.RemoveAt(lists.Count - 1);
                if (closing.Tag == "li") pendingBullet = "";
                if (closing.Tag == "a" && !closing.Hidden && !wordsOnly && !carryingOn && closing.Link is { Length: > 0 } link)
                {
                    // Where a link leads is part of what the email says, so it is written out after the words that carry it.
                    // Only the link's own words are put together, not the whole paragraph each time.
                    string Part(int r, int from) => r == runs.Count - 1 && tail != null ? tail.ToString(from, tail.Length - from) : runs[r].Text[from..];
                    int Length(int r) => r == runs.Count - 1 && tail != null ? tail.Length : runs[r].Text.Length;
                    // A link that held paragraphs of its own ends with none in hand: its address goes after the last of them.
                    MailParagraph? lastOfIts = closing.LinkParagraph != ended && runs.Count == 0 && output.Count > 0 ? output[^1] as MailParagraph : null;
                    var its = new StringBuilder();
                    if (lastOfIts != null) foreach (var run in lastOfIts.Runs) its.Append(run.Text);
                    else
                        for (int r = closing.LinkParagraph == ended ? closing.LinkRun : 0; r < runs.Count; r++)
                            its.Append(Part(r, closing.LinkParagraph == ended && r == closing.LinkRun && closing.LinkOffset <= Length(r) ? closing.LinkOffset : 0));
                    string shown = its.ToString().Trim();
                    string target = link.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) ? link[7..].Split('?')[0] : link;
                    // The address is left off only where the words are the address itself. Words that are only a part of it (its last part,
                    // or a name that merely appears in it) are not the same place, and then the address is written out.
                    bool same = shown.Equals(target, StringComparison.OrdinalIgnoreCase) || shown.Equals(link, StringComparison.OrdinalIgnoreCase) || Bare(shown) == Bare(link);
                    if (!same && !link.StartsWith("#") && shown.Length > 0 && lastOfIts != null)
                        lastOfIts.Runs.Add(new MailRun($" <{Clean(link).Replace('\n', ' ')}>", closing.Bold, closing.Italic, false, closing.Mono));
                    else if (!same && !link.StartsWith("#") && shown.Length > 0)
                    {
                        now = closing;
                        var before = (now.Bold, now.Italic, now.Underline);
                        now.Underline = false;
                        Say($" <{Clean(link).Replace('\n', ' ')}>");
                        (now.Bold, now.Italic, now.Underline) = before;
                    }
                }
                now = open[^1];
                open.RemoveAt(open.Count - 1);
            }
        }

        int i = 0, n = html.Length, guard = 0, nextOther = -2;
        while (i < n && guard++ < MostElements)
        {
            int lt = html.IndexOf('<', i);
            if (lt < 0) { Say(Decode(html[i..])); break; }
            if (lt > i) Say(Decode(html[i..lt]));
            i = lt;
            if (string.CompareOrdinal(html, i, "<!--", 0, 4) == 0)
            {
                // A comment ends as a mail program ends it: at once if it is '<!-->' or '<!--->', and otherwise at the first '-->' or '--!>'.
                if (string.CompareOrdinal(html, i + 4, ">", 0, 1) == 0) { i += 5; continue; }
                if (string.CompareOrdinal(html, i + 4, "->", 0, 2) == 0) { i += 6; continue; }
                int end = html.IndexOf("-->", i + 4, StringComparison.Ordinal), endLength = 3;
                // The second ending is rare. Where the next is, or that there is none, is remembered, so that an email of many comments is not searched to its end for each.
                if (nextOther != -1 && nextOther < i + 4) nextOther = html.IndexOf("--!>", i + 4, StringComparison.Ordinal);
                if (nextOther >= 0 && (end < 0 || nextOther < end)) { end = nextOther; endLength = 4; }
                if (end < 0)
                {
                    if (HasWords(html[(i + 4)..])) body.CutShortBy = "opens a comment and never closes it, so what follows it could not be told apart from it";
                    i = n;
                    continue;
                }
                // A comment written for one mail program only ('[if mso]', say): that program shows what is inside, and others do not.
                string comment = html[(i + 4)..end];
                if (comment.TrimStart().StartsWith("[if", StringComparison.OrdinalIgnoreCase))
                {
                    if (HasWords(comment[(comment.IndexOf('>') + 1)..], forOffice: true)) body.ForOneProgramOnly++;
                    // The mail program it is written for reads a style sheet inside it.
                    if (HoldsSheetThatStrikes(comment)) body.StyleSheetsThatStrike++;
                }
                i = end + endLength;
                continue;
            }
            if (i + 1 < n && html[i + 1] is '!' or '?')
            {
                int end = html.IndexOf('>', i);
                if (end < 0 && HasWords(html[i..])) body.CutShortBy = "opens a declaration and never closes it, so what follows it could not be told apart from it";
                i = end < 0 ? n : end + 1;
                continue;
            }
            bool closing = i + 1 < n && html[i + 1] == '/';
            int nameStart = i + (closing ? 2 : 1), p = nameStart;
            while (p < n && (char.IsAsciiLetterOrDigit(html[p]) || html[p] is ':' or '-' or '_')) p++;
            if (p == nameStart || !char.IsAsciiLetter(html[nameStart])) { Say("<"); i++; continue; }          // a '<' that is only a '<'
            string tag = html[nameStart..p].ToLowerInvariant();
            var attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            // Attributes, up to the '>' that ends the tag. A '>' inside quotes does not end it.
            while (p < n && html[p] != '>')
            {
                if (char.IsWhiteSpace(html[p]) || html[p] == '/') { p++; continue; }
                int keyStart = p;
                while (p < n && !char.IsWhiteSpace(html[p]) && html[p] is not ('=' or '>' or '/')) p++;
                string key = html[keyStart..p];
                while (p < n && char.IsWhiteSpace(html[p])) p++;
                string value = "";
                if (p < n && html[p] == '=')
                {
                    p++;
                    while (p < n && char.IsWhiteSpace(html[p])) p++;
                    if (p < n && html[p] is '"' or '\'')
                    {
                        char quote = html[p++];
                        int close = html.IndexOf(quote, p);
                        if (close < 0) close = n;
                        value = html[p..close];
                        p = Math.Min(n, close + 1);
                    }
                    else
                    {
                        int valueStart = p;
                        while (p < n && !char.IsWhiteSpace(html[p]) && html[p] != '>') p++;
                        value = html[valueStart..p];
                    }
                }
                if (key.Length > 0) attributes.TryAdd(key, Decode(value));
                else if (p == keyStart) p++;                                // nothing was read (a stray '='): step over it, and no further
            }
            if (p >= n && HasWords(html[i..]))
                body.CutShortBy = $"begins a '{tag}' element and never finishes the line that begins it (a quotation mark is left open, say), so what follows could not be told apart from it";
            i = Math.Min(n, p + 1);
            if (closing)
            {
                if (Blocky.Contains(tag)) Flush();
                if (tag == "table") CloseTable();
                else if (tag is "td" or "th" or "tr" && tables.Count > 0) { Flush(); if (tag == "tr") output = tables[^1].Outer; }
                Pop(tag);
                continue;
            }
            if (Skipped.Contains(tag))
            {
                if (Void.Contains(tag)) continue;
                // Everything up to the matching end is passed over. With no end, nothing after it is trusted as text.
                // The search starts where the element's contents begin, in the email as it stands: no copy of the rest of it is made.
                var end = EndOf(tag).Match(html, i);
                // A style sheet is passed over like the rest, unread. Whether it holds the setting that strikes text through is all that is looked for.
                if (tag == "style" && html.AsSpan(i, (end.Success ? end.Index : n) - i).Contains(StrikesThrough, StringComparison.OrdinalIgnoreCase)) body.StyleSheetsThatStrike++;
                if (!end.Success && html.AsSpan(i).Trim().Length > 0) body.CutShortBy = $"opens a '{tag}' element and never closes it, so what follows it could not be told apart from it";
                else if (!NeverWords.Contains(tag) && !now.Hidden && end.Success && end.Index > i && HasWords(html[i..end.Index]))
                    body.LeftOutElements[tag] = body.LeftOutElements.GetValueOrDefault(tag) + 1;
                i = !end.Success ? n : end.Index + (end.Value.StartsWith("</") ? end.Length : 0);
                continue;
            }
            switch (tag)
            {
                case "br": if (!now.Hidden) { Settle(); if (runs.Count > 0) runs.Add(new MailRun("\n", now.Bold, now.Italic, now.Underline, now.Mono)); } continue;
                case "hr": Flush(); EndImplied(Paragraph, AroundParagraph); if (!now.Hidden) output.Add(new MailRule()); continue;
                case "img": Picture(attributes); continue;
            }
            if (Void.Contains(tag)) continue;
            // Nesting no real email has. What is inside is still read, as text, and the log is told, because what the email says of the element is not read.
            // A block that is passed over still ends the paragraph before it, so that its words do not run into the words before them.
            if (open.Count > MailBody.DeepestRead)
            {
                body.PassedOverTooDeep++;
                if (Blocky.Contains(tag)) Flush();
                continue;
            }
            if (Blocky.Contains(tag)) Flush();
            if (EndsParagraph.Contains(tag)) EndImplied(Paragraph, AroundParagraph);        // a paragraph ends where a block begins
            if (tag == "li") EndImplied(Item, AroundItem);
            if (tag is "dd" or "dt") EndImplied(Term, AroundTerm);
            if (tables.Count > 0)
            {
                if (tag is "td" or "th" or "tr" or "tbody" or "thead" or "tfoot") EndImplied(Cell, AroundCell);
                if (tag is "tr" or "tbody" or "thead" or "tfoot") EndImplied(Row, AroundCell);
                if (tag is "tbody" or "thead" or "tfoot") EndImplied(RowGroup, AroundCell);
            }
            if (tag == "table") OpenTable();
            else if (tag == "tr") OpenRow();
            else if (tag is "td" or "th") OpenCell();
            Push(tag, attributes);
        }
        if (i < n && guard >= MostElements && body.CutShortBy.Length == 0 && HasWords(html[i..]))
            body.CutShortBy = $"holds more elements than this program reads ({MostElements:N0}), so the rest of it was not read";
        Flush();
        while (tables.Count > 0) CloseTable();
        // A hidden element still open when the email ends was never closed: everything after it went with it.
        foreach (var left in open.Skip(1).Append(now)) if (left.BeginsHidden && left.Passage != null && !CanBeLeftOpen(left.Tag)) left.Passage.NeverClosed = true;
        body.HiddenNeverClosed = passages.Count(p => p.HoldsWords && p.NeverClosed);
        body.HiddenHoldingBlocks = passages.Count(p => p.HoldsWords && p.HoldsBlocks && !p.NeverClosed);
        return body;
    }

    const int MostElements = 5_000_000;

    /// <summary>Elements whose end tag HTML allows to be left out: one of these ended by what follows it, or by the end of what holds it, is not one that was 'never closed'.</summary>
    static bool CanBeLeftOpen(string tag) => tag is "p" or "li" or "td" or "th" or "tr" or "tbody" or "thead" or "tfoot" or "dd" or "dt" or "option" or "optgroup" or "html" or "body" or "colgroup" or "caption";

    /// <summary>
    /// What ends an element that is passed over whole: its end tag, with or without anything written after the name
    /// ('&lt;/style foo&gt;' ends a style sheet as surely as '&lt;/style&gt;' does). Each is worked out once.
    /// </summary>
    static readonly Dictionary<string, Regex> Ends = Skipped.ToDictionary(t => t,
        t => new Regex($@"</{Regex.Escape(t)}(?=[\s/>])[^>]*>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), StringComparer.OrdinalIgnoreCase);
    static Regex EndOf(string tag) => Ends[tag];

    /// <summary>
    /// Whether an HTML body holds any words at all that some mail program might show: in its text, or in a passage that is hidden, or
    /// written for one mail program only, or inside an element that is not drawn. Only what is never words (a script, a style sheet,
    /// a title, the tags themselves, an ordinary comment) is left aside.
    /// </summary>
    public static bool HoldsAnyWords(string html)
    {
        string text = Regex.Replace(html, @"<(script|style|title)\b.*?(</\1(?=[\s/>])[^>]*>|$)", " ", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        text = Regex.Replace(text, @"<!--(?!\s*\[if).*?(--!?>|$)|<[^>]*(>|$)", " ", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        return Decode(text).Any(char.IsLetterOrDigit);
    }

    /// <summary>The setting by which a style strikes text through.</summary>
    const string StrikesThrough = "line-through";

    /// <summary>Whether a piece of HTML that is not read element by element (a comment written for one mail program) holds a style sheet with that setting in it.</summary>
    static bool HoldsSheetThatStrikes(string html)
    {
        if (!html.Contains(StrikesThrough, StringComparison.OrdinalIgnoreCase)) return false;
        int at = 0;
        while ((at = html.IndexOf("<style", at, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            at += 6;
            if (at < html.Length && char.IsAsciiLetterOrDigit(html[at])) continue;       // an element of another name that begins the same way
            var end = EndOf("style").Match(html, at);
            int to = end.Success ? end.Index : html.Length;
            if (html.AsSpan(at, to - at).Contains(StrikesThrough, StringComparison.OrdinalIgnoreCase)) return true;
            at = to;
        }
        return false;
    }

    /// <summary>Whether a piece of HTML holds any words a reader would see, once its elements and anything that is only instructions are taken away.</summary>
    /// <param name="forOffice">True for what is written for Word alone, which reads an 'xml' element as its own settings and shows none of it.</param>
    static bool HasWords(string html, bool forOffice = false)
    {
        string text = Regex.Replace(html, forOffice ? @"<(script|style|title|xml)\b.*?(</\1(?=[\s/>])[^>]*>|$)" : @"<(script|style|title)\b.*?(</\1(?=[\s/>])[^>]*>|$)", " ", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        text = Regex.Replace(text, @"<!--.*?(--!?>|$)|<[^>]*(>|$)", " ", RegexOptions.Singleline);
        return Decode(text).Any(c => char.IsLetterOrDigit(c));
    }

    /// <summary>
    /// What a style says, property by property. Where a property is set twice the last setting counts, unless an earlier one is marked
    /// important. A value in quotation marks or brackets is kept whole, so that a ';' or ':' inside it is not taken for the end of a setting.
    /// </summary>
    static readonly Regex DisplayValue = new(
        @"^(none|contents|initial|inherit|unset|revert|revert-layer|list-item|run-in|flow|flow-root|ruby|(inline-)?(block|flex|grid|table|list-item)|inline|table-[a-z-]+|ruby-[a-z-]+|-(webkit|moz|ms)-[a-z-]+)"
        + @"( (flow|flow-root|flex|grid|table|ruby|list-item|inline|block))*$", RegexOptions.CultureInvariant);

    static Dictionary<string, string> Declarations(string style)
    {
        var set = new Dictionary<string, string>(StringComparer.Ordinal);
        var important = new HashSet<string>(StringComparer.Ordinal);
        style = Regex.Replace(style, @"/\*.*?(\*/|$)", " ", RegexOptions.Singleline);
        var piece = new System.Text.StringBuilder();
        char quote = '\0';
        int brackets = 0;
        void End()
        {
            string text = piece.ToString();
            piece.Clear();
            int colon = text.IndexOf(':');
            if (colon <= 0) return;
            string property = text[..colon].Trim().ToLowerInvariant(), value = text[(colon + 1)..].Trim().ToLowerInvariant();
            bool marked = value.EndsWith("!important", StringComparison.Ordinal) || Regex.IsMatch(value, @"!\s*important$");
            if (marked) value = value[..value.LastIndexOf('!')].Trim();
            if (important.Contains(property) && !marked) return;
            // A setting a mail program would not understand is passed over by it, and the one before it stands. That matters for the two that decide whether words are shown.
            if (property == "display" && !DisplayValue.IsMatch(value) || property == "visibility" && value is not ("visible" or "hidden" or "collapse" or "inherit" or "initial" or "unset" or "revert" or "revert-layer")) return;
            set[property] = value;
            if (marked) important.Add(property);
        }
        foreach (char c in style)
        {
            if (quote != '\0') { if (c == quote) quote = '\0'; piece.Append(c); continue; }
            if (c is '"' or '\'') quote = c;
            else if (c == '(') brackets++;
            else if (c == ')' && brackets > 0) brackets--;
            else if (c == ';' && brackets == 0) { End(); continue; }
            piece.Append(c);
        }
        End();
        return set;
    }

    static readonly Dictionary<string, string> Named = new(StringComparer.Ordinal)
    {
        ["amp"] = "&", ["lt"] = "<", ["gt"] = ">", ["quot"] = "\"", ["apos"] = "'", ["nbsp"] = "\u00A0", ["copy"] = "\u00A9", ["reg"] = "\u00AE", ["trade"] = "\u2122",
        ["ndash"] = "\u2013", ["mdash"] = "\u2014", ["lsquo"] = "\u2018", ["rsquo"] = "\u2019", ["ldquo"] = "\u201C", ["rdquo"] = "\u201D", ["sbquo"] = "\u201A", ["bdquo"] = "\u201E",
        ["hellip"] = "\u2026", ["bull"] = "\u2022", ["middot"] = "\u00B7", ["laquo"] = "\u00AB", ["raquo"] = "\u00BB", ["euro"] = "\u20AC", ["pound"] = "\u00A3", ["yen"] = "\u00A5",
        ["cent"] = "\u00A2", ["sect"] = "\u00A7", ["para"] = "\u00B6", ["deg"] = "\u00B0", ["plusmn"] = "\u00B1", ["times"] = "\u00D7", ["divide"] = "\u00F7", ["frac12"] = "\u00BD",
        ["frac14"] = "\u00BC", ["frac34"] = "\u00BE", ["sup2"] = "\u00B2", ["sup3"] = "\u00B3", ["micro"] = "\u00B5", ["iexcl"] = "\u00A1", ["iquest"] = "\u00BF", ["shy"] = "\u00AD",
        ["ensp"] = " ", ["emsp"] = " ", ["thinsp"] = " ", ["zwnj"] = "", ["zwj"] = "\u200D", ["lrm"] = "", ["rlm"] = "", ["dagger"] = "\u2020", ["prime"] = "\u2032", ["minus"] = "\u2212",
        ["larr"] = "\u2190", ["rarr"] = "\u2192", ["uarr"] = "\u2191", ["darr"] = "\u2193", ["ne"] = "\u2260", ["le"] = "\u2264", ["ge"] = "\u2265", ["infin"] = "\u221E",
        ["agrave"] = "\u00E0", ["aacute"] = "\u00E1", ["acirc"] = "\u00E2", ["atilde"] = "\u00E3", ["auml"] = "\u00E4", ["aring"] = "\u00E5", ["aelig"] = "\u00E6", ["ccedil"] = "\u00E7",
        ["egrave"] = "\u00E8", ["eacute"] = "\u00E9", ["ecirc"] = "\u00EA", ["euml"] = "\u00EB", ["igrave"] = "\u00EC", ["iacute"] = "\u00ED", ["icirc"] = "\u00EE", ["iuml"] = "\u00EF",
        ["ntilde"] = "\u00F1", ["ograve"] = "\u00F2", ["oacute"] = "\u00F3", ["ocirc"] = "\u00F4", ["otilde"] = "\u00F5", ["ouml"] = "\u00F6", ["oslash"] = "\u00F8", ["ugrave"] = "\u00F9",
        ["uacute"] = "\u00FA", ["ucirc"] = "\u00FB", ["uuml"] = "\u00FC", ["yacute"] = "\u00FD", ["yuml"] = "\u00FF", ["szlig"] = "\u00DF",
        ["Agrave"] = "\u00C0", ["Aacute"] = "\u00C1", ["Acirc"] = "\u00C2", ["Atilde"] = "\u00C3", ["Auml"] = "\u00C4", ["Aring"] = "\u00C5", ["AElig"] = "\u00C6", ["Ccedil"] = "\u00C7",
        ["Egrave"] = "\u00C8", ["Eacute"] = "\u00C9", ["Ecirc"] = "\u00CA", ["Euml"] = "\u00CB", ["Igrave"] = "\u00CC", ["Iacute"] = "\u00CD", ["Icirc"] = "\u00CE", ["Iuml"] = "\u00CF",
        ["Ntilde"] = "\u00D1", ["Ograve"] = "\u00D2", ["Oacute"] = "\u00D3", ["Ocirc"] = "\u00D4", ["Otilde"] = "\u00D5", ["Ouml"] = "\u00D6", ["Oslash"] = "\u00D8", ["Ugrave"] = "\u00D9",
        ["Uacute"] = "\u00DA", ["Ucirc"] = "\u00DB", ["Uuml"] = "\u00DC", ["Yacute"] = "\u00DD",
    };

    /// <summary>Turns the HTML's own spellings of characters (&amp;amp; &amp;#233; &amp;#xE9;) into the characters.</summary>
    public static string Decode(string text)
    {
        if (!text.Contains('&')) return text;
        return Regex.Replace(text, @"&(#[xX][0-9A-Fa-f]{1,6}|#[0-9]{1,7}|[A-Za-z][A-Za-z0-9]{1,10});?", m =>
        {
            string body = m.Groups[1].Value;
            if (body[0] != '#') return m.Value.EndsWith(';') && Named.TryGetValue(body, out var named) ? named : m.Value;
            bool hex = body[1] is 'x' or 'X';
            if (!int.TryParse(body[(hex ? 2 : 1)..], hex ? NumberStyles.HexNumber : NumberStyles.Integer, CultureInfo.InvariantCulture, out int code)) return m.Value;
            if (code is >= 0x80 and <= 0x9F) return Charsets.Find("windows-1252")!.GetString(new[] { (byte)code });       // as browsers read them
            if (code <= 0 || code > 0x10FFFF || code is >= 0xD800 and <= 0xDFFF) return "\uFFFD";
            return char.ConvertFromUtf32(code);
        });
    }
}
