using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace AnnexureTools;

/// <summary>
/// Reads an .eml file: an email as it travels, with its headers, its body in plain text and HTML, and its
/// attachments. Written for this program, using nothing outside .NET. It only reads: nothing named in the email
/// is fetched, and the file is never changed. Mail in the wild is often not quite as the standards describe it,
/// so wherever something is missing or wrong the reader carries on with what is there and leaves a note.
/// </summary>
public static class EmlReader
{
    /// <summary>How deep parts may sit inside parts. Real mail goes four or five deep; this only stops a file built to exhaust the program.</summary>
    const int MaxDepth = 30;

    public static Mail Read(string path)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var data = new byte[fs.Length];
        fs.ReadExactly(data);
        return Parse(data);
    }

    public static Mail Parse(byte[] data)
    {
        if (data.All(b => b is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')) throw new ToolException("this is not an email (the file is empty)");
        var top = Entity.Parse(data, 0, data.Length, topLevel: true);
        if (top.Headers.Count == 0) throw new ToolException("this does not look like an email file (it does not start with the lines an email starts with)");
        int replaced = 0;
        // Where text names no character set and is not UTF-8, one is assumed. Each place is gathered here, and the log says so once.
        var assumed = new Charsets.Assumed();
        var mail = new Mail
        {
            Subject = Words(top.Header("Subject") ?? "", ref replaced, assumed),
            From = Words(top.Header("From") ?? "", ref replaced, assumed),
            Sender = Words(top.Header("Sender") ?? "", ref replaced, assumed),
            ReplyTo = Words(string.Join(", ", top.All("Reply-To")), ref replaced, assumed),
            To = Words(string.Join(", ", top.All("To")), ref replaced, assumed),
            Cc = Words(string.Join(", ", top.All("Cc")), ref replaced, assumed),
            Bcc = Words(string.Join(", ", top.All("Bcc")), ref replaced, assumed),
            SentRaw = (top.Header("Date") ?? "").Trim(),
        };
        if (replaced > 0) mail.Notes.Add(Charsets.NotValidNote(replaced, "subject or the addresses of the email", "the character set named for them"));
        // An email has one of each of these. Of two, the first is the one read here; another mail program may read another, so the log says what each says.
        foreach (string name in new[] { "From", "Subject", "Date" })
        {
            var says = top.All(name).Select(v => name == "Date" ? v.Trim() : Words(v)).ToList();
            if (says.Count < 2) continue;
            mail.GivenMoreThanOnce.Add((name, says));
            mail.Notes.Add(MoreThanOnceNote(name, says));
        }
        if (mail.SentRaw.Length == 0) mail.Notes.Add("The email has no Date header.");
        else
        {
            var (when, hasZone) = ParseDate(mail.SentRaw);
            mail.Sent = when;
            mail.SentHasZone = when != null && hasZone;
            if (when == null) mail.Notes.Add("The Date header could not be read; it is shown as written.");
            else if (!hasZone) mail.Notes.Add("The Date header has no time zone; it is shown as written.");
        }
        var found = new Secured.Found();
        var body = Walk(top, 0, mail, found, assumed);
        mail.TextBody = body.Text ?? "";
        mail.HtmlBody = body.Html ?? "";
        if (assumed.Note() is string assumedNote) mail.Notes.Add(assumedNote);
        if (assumed.DroppedNote() is string droppedNote) mail.Notes.Add(droppedNote);
        mail.Notes.AddRange(assumed.NotKnownNotes());
        Secured.Say(mail, found, bodyThere: mail.TextBody.Trim().Length > 0 || mail.HtmlBody.Trim().Length > 0);
        // The two versions of the body are compared, as the bodies of an Outlook message are. A mail program set to show plain text shows the plain text.
        if (mail.TextBody.Trim().Length > 0 && mail.HtmlBody.Trim().Length > 0)
            MsgReader.NoteDifference(mail, MsgReader.HtmlWords(mail.HtmlBody), MsgReader.PlainWords(mail.TextBody), "plain text", "HTML", "A mail program set to show plain text shows the plain text.", mark: false);
        mail.Notes = mail.Notes.Distinct().ToList();
        return mail;
    }

    /// <summary>How many of what a repeated line says are quoted in the log.</summary>
    const int RepeatsQuoted = 6;

    /// <summary>What the log says of a line that an email has once and this one has more than once.</summary>
    internal static string MoreThanOnceNote(string name, List<string> says)
    {
        var differing = says.Skip(1).Where(s => s != says[0]).Distinct().ToList();
        string opening = $"The email has {says.Count} '{name}' lines, where an email has one. ";
        if (differing.Count == 0) return opening + $"The page shows the first, and {(says.Count == 2 ? "the other" : "each of the others")} says the same.";
        string quoted = string.Join(", ", differing.Take(RepeatsQuoted).Select(LogText.Quoted)) + (differing.Count > RepeatsQuoted ? $" (the first {RepeatsQuoted})" : "");
        return opening + "The page shows the first. " + (says.Count == 2 ? "The other says: " : "What the others say that the first does not: ") + quoted
            + ". Another mail program may show another of them. Compare the PDF with the original email.";
    }

    /// <summary>The same, of the lines the mail servers wrote that Outlook keeps inside a message. The page is not drawn from those lines alone, so the note says what it shows.</summary>
    internal static string MoreThanOnceInStoredLinesNote(string name, List<string> says, string pageShows)
    {
        var each = says.Distinct().ToList();
        return $"The lines the mail servers wrote, which Outlook stored in the file, hold {says.Count} '{name}' lines, where an email has one. "
            + (each.Count == 1 ? "All say the same: " : "They say: ") + string.Join(", ", each.Take(RepeatsQuoted).Select(LogText.Quoted)) + (each.Count > RepeatsQuoted ? $" (the first {RepeatsQuoted})" : "")
            + $". {pageShows}" + (each.Count == 1 ? "" : " Compare the PDF with the original email.");
    }

    // ------------------------------------------------------------------ the parts of a message

    /// <summary>A message, or one part of one: some header lines, then a body, which may itself be made of parts.</summary>
    sealed class Entity
    {
        public readonly List<(string Name, string Value)> Headers = new();
        /// <summary>The header lines that were not UTF-8 and so were read as Western European, each with how many of its bytes were dropped as no letter in that set.</summary>
        public readonly List<(int At, string Name, int Dropped)> AssumedLines = new();
        public byte[] Data = Array.Empty<byte>();
        public int BodyStart, BodyEnd;

        public string? Header(string name) => Headers.Where(h => h.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value).FirstOrDefault();
        public IEnumerable<string> All(string name) => Headers.Where(h => h.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Select(h => h.Value);

        public static Entity Parse(byte[] data, int start, int end, bool topLevel = false)
        {
            var e = new Entity { Data = data, BodyStart = end, BodyEnd = end };
            int pos = start;
            string? name = null;
            var value = new List<byte>();
            void Close()
            {
                if (name != null)
                {
                    e.Headers.Add((name, Charsets.DecodeLoose(value.ToArray(), out bool assumed, out int dropped).Trim()));
                    if (assumed) e.AssumedLines.Add((e.Headers.Count - 1, name, dropped));
                }
                name = null;
                value.Clear();
            }
            bool first = true;
            while (pos < end)
            {
                int lineEnd = Array.IndexOf(data, (byte)'\n', pos, end - pos);
                int next = lineEnd < 0 ? end : lineEnd + 1;
                int stop = lineEnd < 0 ? end : lineEnd;
                if (stop > pos && data[stop - 1] == '\r') stop--;
                if (stop == pos) { e.BodyStart = next; break; }                              // the blank line that ends the headers
                if ((data[pos] == ' ' || data[pos] == '\t') && name != null)                 // a long header carried on to the next line
                {
                    value.AddRange(new ArraySegment<byte>(data, pos, stop - pos));
                }
                else
                {
                    int colon = Array.IndexOf(data, (byte)':', pos, stop - pos);
                    bool isHeader = colon > pos;
                    for (int i = pos; isHeader && i < colon; i++) isHeader = data[i] > 32 && data[i] < 127;
                    if (!isHeader)
                    {
                        // A mailbox file starts each message with a "From " line. Anything else that is not a header is where the body starts.
                        if (topLevel && first && stop - pos > 5 && Encoding.ASCII.GetString(data, pos, 5) == "From ") { pos = next; first = false; continue; }
                        e.BodyStart = pos;
                        break;
                    }
                    Close();
                    name = Encoding.ASCII.GetString(data, pos, colon - pos);
                    value.AddRange(new ArraySegment<byte>(data, colon + 1, stop - colon - 1));
                }
                first = false;
                pos = next;
            }
            Close();
            return e;
        }
    }

    /// <summary>What a part adds to the body: plain text, HTML, both (two versions of the same thing) or neither (an attachment).</summary>
    sealed record Piece(string? Text, string? Html);

    /// <summary>
    /// The name for an email attached to the email without a file name of its own: its subject, or 'attached message' if it has none.
    /// Only its opening lines are read. The name is cleaned when the file is saved, as any attachment's is.
    /// </summary>
    static string AttachedName(byte[] attached, Charsets.Assumed assumed)
    {
        string subject = "";
        try
        {
            var inner = Entity.Parse(attached, 0, attached.Length, topLevel: true);
            int unused = 0;
            subject = Regex.Replace(Words(inner.Header("Subject") ?? "", ref unused, assumed), @"\s+", " ").Trim();
            // The first subject line is the one read. Where it was not UTF-8, the name it gives was read as Western European.
            int first = inner.Headers.FindIndex(h => h.Name.Equals("Subject", StringComparison.OrdinalIgnoreCase));
            foreach (var line in inner.AssumedLines.Where(l => l.At == first))
                assumed.Add("the subject line of an email attached to this one, which gives the attachment its name", line.Dropped);
        }
        catch (ToolException) { }
        if (subject.Length > 80) subject = subject[..80].Trim();
        return (subject.Length > 0 ? subject : "attached message") + ".eml";
    }

    static Piece Walk(Entity e, int depth, Mail mail, Secured.Found found, Charsets.Assumed assumed)
    {
        if (e.AssumedLines.Count > 0)
            assumed.Add(Charsets.Assumed.Lines(e.AssumedLines.Select(l => l.Name)) + (depth == 0 ? "" : " of one of the email's parts"), e.AssumedLines.Sum(l => l.Dropped));
        int notValidInDetails = 0;
        var (type, typeDetails) = Details(e.Header("Content-Type") ?? "text/plain", ref notValidInDetails, assumed);
        type = type.ToLowerInvariant();
        if (!type.Contains('/')) type = "text/plain";
        var (placing, placingDetails) = Details(e.Header("Content-Disposition") ?? "", ref notValidInDetails, assumed);
        placing = placing.ToLowerInvariant();
        string? fileName = placingDetails.GetValueOrDefault("filename") ?? typeDetails.GetValueOrDefault("name");
        string contentId = (e.Header("Content-ID") ?? "").Trim().Trim('<', '>', ' ');
        string encoding = (e.Header("Content-Transfer-Encoding") ?? "").Trim().ToLowerInvariant();

        if (type.StartsWith("multipart/"))
        {
            List<Entity>? parts = depth >= MaxDepth ? null : Split(e, typeDetails.GetValueOrDefault("boundary"));
            if (parts == null)
            {
                mail.Notes.Add(depth >= MaxDepth
                    ? "CHECK THIS FILE: the email has parts nested too deeply to read. The innermost are shown as plain text."
                    : "CHECK THIS FILE: the email says it is made of several parts, but they could not be told apart. What it holds is shown as plain text.");
                string whole = Charsets.DecodeLoose(Transfer(e, encoding), out bool wholeAssumed, out int wholeDropped);
                if (wholeAssumed) assumed.Add("what the email holds, which could not be told apart into its parts", wholeDropped);
                return new Piece(Newlines(whole), null);
            }
            // An email encrypted in the way that uses two parts, and one signed with its signature as a part of its own. The parts are read as any are:
            // what is encrypted is kept as an attachment, and the contents that a signature stands beside are the body.
            if (type == "multipart/encrypted") found.Encrypted.Add(Secured.Way(typeDetails.GetValueOrDefault("protocol")));
            if (type == "multipart/signed") found.Signed.Add(Secured.Way(typeDetails.GetValueOrDefault("protocol")));
            // Which of the parts hold what is encrypted, and which hold the signature, is kept, so that the log says such a part was saved only where it was.
            // Of a signed email's parts it is each one after the first, which is the contents. Of an encrypted email's it is each one but the short part
            // that only says how the rest is encrypted.
            var pieces = new List<Piece>();
            int firstOfThese = mail.Attachments.Count;
            for (int k = 0; k < parts.Count; k++)
            {
                int before = mail.Attachments.Count;
                pieces.Add(Walk(parts[k], depth + 1, mail, found, assumed));
                if (k > 0 && type == "multipart/signed") found.SignedParts.AddRange(mail.Attachments.Skip(before));
            }
            if (type == "multipart/encrypted")
            {
                string says = (typeDetails.GetValueOrDefault("protocol") ?? "application/pgp-encrypted").Trim();
                found.EncryptedParts.AddRange(mail.Attachments.Skip(firstOfThese).Where(a => !a.ContentType.Equals(says, StringComparison.OrdinalIgnoreCase)));
            }
            if (type == "multipart/alternative")
            {
                // Versions of one body, the fullest last. A mail program shows the last it can, so the last of each kind is the one read here.
                var plain = pieces.Where(p => p.Text != null).Select(p => p.Text!).ToList();
                var html = pieces.Where(p => p.Html != null).Select(p => p.Html!).ToList();
                NotePassedOver(mail, plain, "plain-text", t => t);
                NotePassedOver(mail, html, "HTML", MsgReader.HtmlWords);
                return new Piece(plain.LastOrDefault(), html.LastOrDefault());
            }
            // Any other kind: the parts follow one another. Where some of the body is HTML, a part that is only plain text is carried into the HTML too, so neither version loses it.
            // Each part after the first is marked where it begins, so that it is not read as a continuation of the one before.
            var texts = pieces.Where(p => p.Text != null).Select(p => p.Text!).ToList();
            var shown = pieces.Where(p => p.Text != null || p.Html != null).ToList();
            bool anyHtml = shown.Any(p => p.Html != null);
            if (shown.Count > 1)
                mail.Notes.Add("The email holds more than one text part (a mail server or mailing list often adds one after the message). Each further part is shown after a line marking where it begins.");
            return new Piece(texts.Count > 0 ? string.Join($"\n\n{Mail.FurtherPartMarker}\n\n", texts) : null,
                anyHtml ? string.Join($"<hr><p><i>{Mail.FurtherPartMarker}</i></p>", shown.Select(p => p.Html ?? "<pre>" + Escape(p.Text!) + "</pre>")) : null);
        }

        byte[] content = Transfer(e, encoding);
        bool isBody = type is "text/plain" or "text/html" && placing != "attachment" && fileName == null;
        if (isBody)
        {
            string? charset = typeDetails.GetValueOrDefault("charset");
            if (charset == null && type == "text/html")
            {
                // An HTML body often names its own character set near the top.
                var declared = Regex.Match(Encoding.Latin1.GetString(content, 0, Math.Min(content.Length, 2000)), "charset\\s*=\\s*[\"']?([\\w-]+)", RegexOptions.IgnoreCase);
                if (declared.Success) charset = declared.Groups[1].Value;
            }
            string text = Charsets.Decode(content, charset, out bool unknown, out int notValid, out bool bodyAssumed, out int bodyDropped);
            if (unknown) mail.Notes.Add(Charsets.NotKnownNote("part of the email", LogText.Quoted(charset), bodyAssumed, !bodyAssumed, bodyDropped));
            else if (bodyAssumed)
                assumed.Add((type == "text/plain" ? "the plain-text body" : "the HTML body") + (Charsets.IsAscii(charset) ? " (which names plain ASCII, and holds bytes that are not ASCII)" : ""), bodyDropped);
            else assumed.AddDropped($"{(type == "text/plain" ? "the plain-text body" : "the HTML body")} ({LogText.Quoted(charset)})", bodyDropped);
            if (notValid > 0) mail.Notes.Add(Charsets.NotValidNote(notValid, type == "text/plain" ? "plain-text body" : "HTML body", $"the character set the email names for it ({LogText.Quoted(charset)})"));
            return type == "text/plain" ? new Piece(Newlines(text), null) : new Piece(null, text);
        }

        // The kind of part that stands in for an email's whole contents, encrypted or held inside a signature. It is the email's own where it is the whole
        // email, or is named as mail programs name such a part. A signed document that someone attached under a name of its own is an attachment like any other.
        var holds = Secured.Holds.Nothing;
        if (type is "application/pkcs7-mime" or "application/x-pkcs7-mime" && (depth == 0 || string.IsNullOrWhiteSpace(fileName) || fileName!.Trim().Equals("smime.p7m", StringComparison.OrdinalIgnoreCase)))
        {
            // The email says which it is, or the part does in its first bytes. A whole email of this kind that says neither is still not one that can be read.
            var told = Secured.Of(content);
            holds = (typeDetails.GetValueOrDefault("smime-type") ?? "").Trim().ToLowerInvariant() switch
            {
                "enveloped-data" or "authenveloped-data" => Secured.Holds.Encrypted,
                "signed-data" => Secured.Holds.InsideSignature,
                "compressed-data" => Secured.Holds.Otherwise,
                "certs-only" => Secured.Holds.Nothing,
                _ => told == Secured.Holds.Nothing && depth == 0 ? Secured.Holds.Otherwise : told,
            };
            if (holds == Secured.Holds.Encrypted) found.Encrypted.Add("S/MIME");
            else if (holds == Secured.Holds.InsideSignature) found.InsideSignature.Add("S/MIME");
            else if (holds == Secured.Holds.Otherwise) found.Otherwise++;
        }

        // Everything else travels with the email as a file: nothing is left out without being listed.
        string name = !string.IsNullOrWhiteSpace(fileName) ? fileName!.Trim()
            : type == "message/rfc822" ? AttachedName(content, assumed)
            : contentId.Length > 0 ? $"inline-{contentId}" + type switch
                { "image/png" => ".png", "image/jpeg" or "image/jpg" => ".jpg", "image/gif" => ".gif", "image/bmp" => ".bmp", "image/webp" => ".webp", "image/tiff" => ".tif", _ => "" }
            : "unnamed attachment";
        bool inline = placing == "inline" || (placing.Length == 0 && contentId.Length > 0);
        if (notValidInDetails > 0 && !string.IsNullOrWhiteSpace(fileName)) mail.Notes.Add(Charsets.NotValidNote(notValidInDetails, "name of an attachment", "the character set named for it"));
        var part = new MailAttachment(name, content, type, contentId, inline);
        mail.Attachments.Add(part);
        // This is the part that the log speaks of, where it says what became of what is encrypted or of the contents inside a signature.
        if (holds == Secured.Holds.Encrypted) found.EncryptedParts.Add(part);
        else if (holds == Secured.Holds.InsideSignature) found.InsideSignatureParts.Add(part);
        else if (holds == Secured.Holds.Otherwise) found.OtherwiseParts.Add(part);
        return new Piece(null, null);
    }

    /// <summary>
    /// Where an email offers more than one version of a kind, says so: the last is read, and the others are not on the page.
    /// The file is marked where an earlier one does not say the same as the last, and the words in which it differs are given.
    /// </summary>
    static void NotePassedOver(Mail mail, List<string> versions, string kind, Func<string, string> words)
    {
        if (versions.Count < 2) return;
        string last = words(versions[^1]);
        var theirs = new List<string>();
        bool lastHasMore = false;
        foreach (var earlier in versions.Take(versions.Count - 1))
        {
            string its = words(earlier);
            theirs.AddRange(MsgReader.NotInOrder(last, its));
            lastHasMore |= MsgReader.NotInOrder(its, last).Count > 0;
        }
        string opening = $"the email offers {versions.Count} {kind} versions of its body as alternatives to one another. The last is the one read here, as a mail program shows the last, and the {(versions.Count == 2 ? "other was" : "others were")} passed over. ";
        const int shown = 12;
        if (theirs.Count == 0 && !lastHasMore) { mail.Notes.Add("T" + opening[1..] + "All hold the same words in the same order."); return; }
        mail.Notes.Add("CHECK THIS FILE: " + opening + "They do not say the same. "
            + (theirs.Count > 0 ? $"{theirs.Count:N0} word(s) of a version passed over are not in the last, or not in the same order: " + string.Join(", ", theirs.Take(shown).Select(w => $"'{w}'")) + (theirs.Count > shown ? $" (the first {shown})" : "") + ". " : "")
            + (lastHasMore ? "The last holds words that a version passed over does not. " : "") + "Compare the PDF with the original email.");
    }

    /// <summary>The parts of a multipart body, or null if the dividing line it names appears nowhere.</summary>
    static List<Entity>? Split(Entity e, string? boundary)
    {
        if (string.IsNullOrEmpty(boundary)) return null;
        byte[] mark = Encoding.Latin1.GetBytes("--" + boundary);
        var data = e.Data;
        var parts = new List<Entity>();
        int partStart = -1, pos = e.BodyStart;
        bool found = false;
        while (pos < e.BodyEnd)
        {
            int lineEnd = Array.IndexOf(data, (byte)'\n', pos, e.BodyEnd - pos);
            int next = lineEnd < 0 ? e.BodyEnd : lineEnd + 1;
            int stop = lineEnd < 0 ? e.BodyEnd : lineEnd;
            if (stop - pos >= mark.Length && data.AsSpan(pos, mark.Length).SequenceEqual(mark))
            {
                var rest = Encoding.Latin1.GetString(data, pos + mark.Length, stop - pos - mark.Length).TrimEnd();
                if (rest is "" or "--")
                {
                    found = true;
                    if (partStart >= 0) parts.Add(Entity.Parse(data, partStart, EndBefore(data, partStart, pos)));
                    partStart = rest == "--" ? -1 : next;
                    if (rest == "--") break;
                }
            }
            pos = next;
        }
        // The closing line is sometimes missing: what follows the last dividing line is still a part.
        if (partStart >= 0 && partStart <= e.BodyEnd) parts.Add(Entity.Parse(data, partStart, e.BodyEnd));
        return found ? parts : null;
    }

    /// <summary>The line break just before a dividing line belongs to the dividing line, not to the part above it.</summary>
    static int EndBefore(byte[] data, int start, int pos)
    {
        if (pos > start && data[pos - 1] == '\n') pos--;
        if (pos > start && data[pos - 1] == '\r') pos--;
        return pos;
    }

    // ------------------------------------------------------------------ undoing the encodings

    static byte[] Transfer(Entity e, string encoding)
    {
        var raw = new ArraySegment<byte>(e.Data, e.BodyStart, Math.Max(0, e.BodyEnd - e.BodyStart));
        return encoding switch
        {
            "base64" => Base64(raw),
            "quoted-printable" => QuotedPrintable(raw, underscoreIsSpace: false),
            _ => raw.ToArray(),
        };
    }

    /// <summary>
    /// Base64 as mail carries it: broken into lines, and sometimes with stray characters or its padding missing. Whatever can be read is read.
    /// Padding ('=') ends one run of it, not the whole: some programs encode each line or each piece by itself, so what follows padding is read too.
    /// </summary>
    static byte[] Base64(IEnumerable<byte> raw)
    {
        var bytes = new List<byte>();
        var sb = new StringBuilder();
        void Run()
        {
            if (sb.Length % 4 == 1) sb.Length--;
            while (sb.Length % 4 != 0) sb.Append('=');
            bytes.AddRange(Convert.FromBase64String(sb.ToString()));
            sb.Clear();
        }
        foreach (byte b in raw)
        {
            char c = (char)b;
            if (c == '=') { if (sb.Length > 0) Run(); }
            else if (c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '+' or '/') sb.Append(c);
        }
        Run();
        return bytes.ToArray();
    }

    static byte[] QuotedPrintable(IList<byte> raw, bool underscoreIsSpace)
    {
        var bytes = new List<byte>(raw.Count);
        for (int i = 0; i < raw.Count; i++)
        {
            byte b = raw[i];
            if (b == '_' && underscoreIsSpace) { bytes.Add((byte)' '); continue; }
            if (b != '=') { bytes.Add(b); continue; }
            if (i + 2 < raw.Count && Uri.IsHexDigit((char)raw[i + 1]) && Uri.IsHexDigit((char)raw[i + 2]))
            {
                bytes.Add((byte)((Uri.FromHex((char)raw[i + 1]) << 4) | Uri.FromHex((char)raw[i + 2])));
                i += 2;
                continue;
            }
            // "=" at the end of a line joins it to the next.
            int j = i + 1;
            while (j < raw.Count && (raw[j] == ' ' || raw[j] == '\t')) j++;
            if (j < raw.Count && raw[j] == '\r') j++;
            if (j < raw.Count && raw[j] == '\n') { i = j; continue; }
            if (j >= raw.Count) { i = j; continue; }
            bytes.Add(b);                                                                    // not an encoding at all: leave it as written
        }
        return bytes.ToArray();
    }

    /// <summary>Decodes words written as =?charset?B?...?= or =?charset?Q?...?=, which is how a header carries anything but plain ASCII.</summary>
    public static string Words(string value)
    {
        int replaced = 0;
        return Words(value, ref replaced);
    }

    /// <param name="replaced">Added to: how many places held bytes that are not valid in the character set named for them.</param>
    /// <param name="assumed">Added to, if given: where a word named no character set that could be read by, and was not UTF-8.</param>
    public static string Words(string value, ref int replaced, Charsets.Assumed? assumed = null)
    {
        value = Regex.Replace(value, @"\r?\n", "");
        var word = new Regex(@"=\?([^?\s]+)\?([bBqQ])\?([^?\s]*)\?=");
        var result = new StringBuilder();
        int at = 0;
        var m = word.Match(value);
        while (m.Success)
        {
            result.Append(value, at, m.Index - at);
            // Words that follow one another in the same character set are joined before they are read, because a letter is sometimes split between two.
            string charset = m.Groups[1].Value.Split('*')[0];
            var bytes = new List<byte>();
            Match last = m;
            for (var run = m; run.Success; run = run.NextMatch())
            {
                bool adjoining = run == m || (string.IsNullOrWhiteSpace(value[(last.Index + last.Length)..run.Index]) && run.Groups[1].Value.Split('*')[0].Equals(charset, StringComparison.OrdinalIgnoreCase));
                if (!adjoining) break;
                byte[] text = Encoding.Latin1.GetBytes(run.Groups[3].Value);
                bytes.AddRange(run.Groups[2].Value is "b" or "B" ? Base64(text) : QuotedPrintable(text, underscoreIsSpace: true));
                last = run;
            }
            byte[] joined = bytes.ToArray();
            result.Append(Charsets.Decode(joined, charset, out bool unknown, out int notValid, out bool wordAssumed, out int wordDropped));
            if (unknown) assumed?.AddNotKnown("an encoded word in a header line (the subject, a name, or an attachment's name, say)", LogText.Quoted(charset), joined, wordAssumed, wordDropped);
            else if (wordAssumed)
                assumed?.Add("an encoded word in a header line" + (Charsets.IsAscii(charset) ? " (which names plain ASCII, and holds bytes that are not ASCII)" : ", which names no character set"), wordDropped);
            else assumed?.AddDropped($"an encoded word in a header line ({LogText.Quoted(charset)})", wordDropped);
            replaced += notValid;
            at = last.Index + last.Length;
            m = last.NextMatch();
            // The space between two encoded words is not part of the text.
            if (m.Success && string.IsNullOrWhiteSpace(value[at..m.Index])) at = m.Index;
        }
        result.Append(value, at, value.Length - at);
        return result.ToString().Trim();
    }

    /// <summary>
    /// Splits a header such as  text/plain; charset="utf-8"; name*=UTF-8''r%C3%A9sum%C3%A9.txt  into its value and its
    /// named details. A detail may be quoted, written in another character set, or continued over several pieces.
    /// </summary>
    public static (string Value, Dictionary<string, string> Details) Details(string header)
    {
        int replaced = 0;
        return Details(header, ref replaced);
    }

    /// <param name="replaced">Added to: how many places held bytes that are not valid in the character set named for them.</param>
    public static (string Value, Dictionary<string, string> Details) Details(string header, ref int replaced, Charsets.Assumed? assumed = null)
    {
        var raw = new List<(string Name, string Value, bool Quoted)>();
        int i = 0, n = header.Length;
        while (i < n && header[i] != ';') i++;
        string value = header[..i].Trim();
        while (i < n)
        {
            i++;                                                                             // past the semicolon
            int nameStart = i;
            while (i < n && header[i] != '=' && header[i] != ';') i++;
            string name = header[nameStart..i].Trim().ToLowerInvariant();
            if (i >= n || header[i] == ';') continue;
            i++;                                                                             // past the equals sign
            while (i < n && char.IsWhiteSpace(header[i])) i++;
            var text = new StringBuilder();
            bool quoted = i < n && header[i] == '"';
            if (quoted)
            {
                for (i++; i < n && header[i] != '"'; i++)
                {
                    if (header[i] == '\\' && i + 1 < n) i++;
                    text.Append(header[i]);
                }
                while (i < n && header[i] != ';') i++;
            }
            else
            {
                while (i < n && header[i] != ';') text.Append(header[i++]);
            }
            if (name.Length > 0) raw.Add((name, quoted ? text.ToString() : text.ToString().Trim(), quoted));
        }

        var details = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in raw.GroupBy(r => r.Name.Split('*')[0]))
        {
            // Pieces numbered *0, *1 ... are put back in order. A name ending in * is in a named character set, with %XX for its bytes.
            var pieces = group.Where(r => r.Name.Contains('*'))
                .Select(r => (Parts: r.Name.Split('*'), r.Value))
                .Select(r => (Index: r.Parts.Length > 1 && int.TryParse(r.Parts[1], out int k) ? k : 0, Extended: r.Parts[^1].Length == 0, r.Value))
                .OrderBy(r => r.Index).ToList();
            if (pieces.Count == 0)
            {
                details[group.Key] = Words(group.First().Value, ref replaced, assumed);
                continue;
            }
            string? charset = null;
            var bytes = new List<byte>();
            for (int k = 0; k < pieces.Count; k++)
            {
                string piece = pieces[k].Value;
                if (!pieces[k].Extended) { bytes.AddRange(Encoding.UTF8.GetBytes(piece)); continue; }
                if (k == 0)
                {
                    var marks = piece.Split('\'');
                    if (marks.Length >= 3) { charset = marks[0]; piece = string.Join("'", marks.Skip(2)); }
                }
                for (int c = 0; c < piece.Length; c++)
                {
                    if (piece[c] == '%' && c + 2 < piece.Length && Uri.IsHexDigit(piece[c + 1]) && Uri.IsHexDigit(piece[c + 2]))
                    {
                        bytes.Add((byte)((Uri.FromHex(piece[c + 1]) << 4) | Uri.FromHex(piece[c + 2])));
                        c += 2;
                    }
                    else bytes.AddRange(Encoding.UTF8.GetBytes(piece[c].ToString()));
                }
            }
            byte[] detail = bytes.ToArray();
            details[group.Key] = Charsets.Decode(detail, charset ?? "utf-8", out bool unknown, out int notValid, out bool detailAssumed, out int detailDropped);
            if (unknown) assumed?.AddNotKnown("an attachment's name, or another detail of a header line,", LogText.Quoted(charset), detail, detailAssumed, detailDropped);
            else if (detailAssumed)
                assumed?.Add("an attachment's name, or another detail of a header line, written in the form that names a character set but naming " + (Charsets.IsAscii(charset) ? "plain ASCII" : "none"), detailDropped);
            else assumed?.AddDropped($"an attachment's name, or another detail of a header line ({LogText.Quoted(charset)})", detailDropped);
            replaced += notValid;
        }
        return (value, details);
    }

    // ------------------------------------------------------------------ the date

    static readonly string[] Months = { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };
    static readonly Dictionary<string, int> ZoneNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["UT"] = 0, ["UTC"] = 0, ["GMT"] = 0, ["Z"] = 0,
        ["EST"] = -5, ["EDT"] = -4, ["CST"] = -6, ["CDT"] = -5, ["MST"] = -7, ["MDT"] = -6, ["PST"] = -8, ["PDT"] = -7,
    };

    /// <summary>
    /// Reads a Date header, such as  Fri, 4 Dec 2026 09:15:00 +1100 . The time comes back with the offset the email
    /// gives. HasZone is false if it gives none (or the '-0000' that means 'not known'): the time is then exactly as written.
    /// </summary>
    public const int MostDateLength = 1000;

    public static (DateTimeOffset? When, bool HasZone) ParseDate(string raw)
    {
        // No real date is anywhere near this long. One that is was written to waste time, and is not read as a date.
        if (raw.Length > MostDateLength) return (null, false);
        // Remarks in brackets are passed over, however many lie one inside another, in one pass. Runs of spaces become one space.
        var plain = new StringBuilder(raw.Length);
        int inside = 0;
        foreach (char c in raw)
        {
            if (c == '(') inside++;
            else if (c == ')' && inside > 0) { if (--inside == 0) plain.Append(' '); }
            else if (inside == 0) plain.Append(char.IsWhiteSpace(c) ? ' ' : c);
        }
        string s = Regex.Replace(plain.ToString(), " {2,}", " ");
        // A figure is one of the plain ten, written out as such: '\d' would take the figures of any script, which the reading of the number below does not.
        var m = Regex.Match(s, @"^\s*(?:[A-Za-z]{3,9}\.?\s*,?\s*)?([0-9]{1,2})[\s-]+([A-Za-z]{3,9})\.?[\s-]+([0-9]{2,4})\s+([0-9]{1,2}):([0-9]{2})(?::([0-9]{2}))?\s*([+-][0-9]{4}|[A-Za-z]+)?");
        if (!m.Success || m.Groups[2].Value.Length < 3) return (null, false);
        int month = Array.IndexOf(Months, m.Groups[2].Value[..3].ToLowerInvariant()) + 1;
        if (month == 0) return (null, false);
        int day = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), year = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
        if (m.Groups[3].Length == 2) year += year < 50 ? 2000 : 1900;
        else if (m.Groups[3].Length == 3) year += 1900;
        int hour = int.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture), minute = int.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture);
        int second = m.Groups[6].Success ? Math.Min(59, int.Parse(m.Groups[6].Value, CultureInfo.InvariantCulture)) : 0;
        string zone = m.Groups[7].Value;
        bool hasZone = false;
        var offset = TimeSpan.Zero;
        // An offset is a sign and four figures. A name can be five letters long too ('AEDST'), and is not an offset.
        if (zone.Length == 5 && zone[0] is '+' or '-' && zone != "-0000")
        {
            offset = new TimeSpan(int.Parse(zone[1..3], CultureInfo.InvariantCulture), int.Parse(zone[3..5], CultureInfo.InvariantCulture), 0);
            if (zone[0] == '-') offset = -offset;
            hasZone = true;
        }
        else if (ZoneNames.TryGetValue(zone, out int hours)) { offset = TimeSpan.FromHours(hours); hasZone = true; }
        try { return (new DateTimeOffset(year, month, day, hour, minute, second, offset), hasZone); }
        catch (ArgumentException) { return (null, false); }
    }

    static string Newlines(string s) => s.Replace("\r\n", "\n").Replace('\r', '\n');

    static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
