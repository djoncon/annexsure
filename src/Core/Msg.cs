using System.Globalization;
using System.Text;

namespace AnnexureTools;

/// <summary>
/// Reads an email that Outlook saved as a .msg file, giving the same Mail as the .eml reader does. Written for
/// this program from the published description of the format, using nothing outside .NET. The file is only read.
/// </summary>
public static class MsgReader
{
    const string PropertiesName = "__properties_version1.0";

    public static Mail Read(string path)
    {
        byte[] data;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            data = new byte[fs.Length];
            fs.ReadExactly(data);
        }
        return Parse(data);
    }

    public static Mail Parse(byte[] data)
    {
        if (data.Length == 0) throw new ToolException("this is not an email (the file is empty)");
        if (!CompoundFile.LooksLikeOne(data)) throw new ToolException("this is not an Outlook message (.msg) file, whatever its name says");
        var root = CompoundFile.Read(data);
        if (root.Child(PropertiesName) == null) throw new ToolException("this is not an Outlook message: it is some other file of the same general kind (an older Word or Excel file, perhaps)");
        return Message(root, root, headerLength: 32);
    }

    /// <summary>The properties of one message, recipient, or attachment: short ones kept together in one stream, longer ones in a stream each.</summary>
    sealed class Properties
    {
        readonly CfbEntry _storage;
        readonly Dictionary<int, (int Type, long Value)> _fixed = new();
        public int CodePage = 1252;
        /// <summary>False: the message names no code page for text kept one byte to a letter. Such text is read as an email's is: as UTF-8 if it is, otherwise as Western European.</summary>
        public bool CodePageNamed = true;
        /// <summary>Where a character set was assumed, for the log.</summary>
        public Charsets.Assumed? Assumed;
        /// <summary>How many places in text kept one byte to a letter held bytes that are not valid in the message's character set.</summary>
        public int NotValid;

        public Properties(CfbEntry storage, int headerLength)
        {
            _storage = storage;
            byte[] table = storage.Child(PropertiesName)?.Data ?? Array.Empty<byte>();
            for (int at = headerLength; at + 16 <= table.Length; at += 16)
                _fixed.TryAdd(BitConverter.ToUInt16(table, at + 2), (BitConverter.ToUInt16(table, at), BitConverter.ToInt64(table, at + 8)));
        }

        const string OneByteText = "text kept one byte to a letter (the subject, the names and addresses, the plain-text body, or the names of attachments)";

        public string? Text(int id)
        {
            if (_storage.Child($"__substg1.0_{id:X4}001F") is CfbEntry wide) return Encoding.Unicode.GetString(wide.Data, 0, wide.Data.Length & ~1).TrimEnd('\0');
            if (_storage.Child($"__substg1.0_{id:X4}001E") is CfbEntry narrow)
            {
                Encoding? encoding = CodePageNamed ? Charsets.ForPage(CodePage) : null;
                if (encoding != null)
                {
                    int noLetter = 0;
                    string named = Charsets.Counted(encoding, narrow.Data, ref NotValid, ref noLetter);
                    Assumed?.AddDropped($"{OneByteText} (code page {CodePage})", noLetter);
                    return named.TrimEnd('\0');
                }
                // No code page is named, or one this program does not know. The text is read as an email's is, and the log says which.
                string read = Charsets.DecodeLoose(narrow.Data, out bool assumed, out int dropped);
                if (!CodePageNamed) { if (assumed) Assumed?.Add(OneByteText + ", for which the message names no code page", dropped); }
                else if (narrow.Data.Any(b => b != 0)) Assumed?.AddNotKnown("the message's " + OneByteText, $"code page {CodePage}", narrow.Data, assumed, dropped);
                return read.TrimEnd('\0');
            }
            return null;
        }

        /// <summary>The first of these that is there and not empty.</summary>
        public string First(params int[] ids) => ids.Select(Text).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t))?.Trim() ?? "";
        public byte[]? Bytes(int id) => _storage.Child($"__substg1.0_{id:X4}0102")?.Data;
        public CfbEntry? Storage(int id) => _storage.Child($"__substg1.0_{id:X4}000D") is { IsStorage: true } s ? s : null;
        public int? Number(int id) => _fixed.TryGetValue(id, out var p) && p.Type is 0x0003 or 0x0002 ? (int)p.Value : null;
        public bool Flag(int id) => _fixed.TryGetValue(id, out var p) && p.Type == 0x000B && (p.Value & 0xFFFF) != 0;

        public DateTimeOffset? Time(int id)
        {
            if (!_fixed.TryGetValue(id, out var p) || p.Type != 0x0040 || p.Value <= 0) return null;
            try { return new DateTimeOffset(DateTime.FromFileTimeUtc(p.Value), TimeSpan.Zero); }
            catch (ArgumentOutOfRangeException) { return null; }
        }
    }

    static Mail Message(CfbEntry storage, CfbEntry root, int headerLength)
    {
        Charsets.Find("windows-1252");                                      // makes the code pages that come with .NET available
        var mail = new Mail();
        var p = new Properties(storage, headerLength);
        p.CodePage = p.Number(0x3FFD) ?? p.Number(0x3FDE) ?? 1252;
        p.CodePageNamed = (p.Number(0x3FFD) ?? p.Number(0x3FDE)) != null;
        var assumed = p.Assumed = new Charsets.Assumed();

        mail.Subject = p.First(0x0037);
        string headers = p.First(0x007D);
        Mail? fromHeaders = null;
        if (headers.Length > 0)
        {
            try { fromHeaders = EmlReader.Parse(Encoding.UTF8.GetBytes(headers.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n\r\n")); }
            catch (ToolException) { mail.Notes.Add("The lines the mail servers added to the email could not be read, so they were not used."); }
        }

        // Who it is from, and who sent it. Outlook keeps both: the one the message is from, and the one who sent it. For most messages they are
        // one person, and the page names that person once. Where one person sent it for another, the page names both, as an email's own lines do.
        // An address inside an organisation's own mail system is not an email address, and is left out.
        string Address(int smtp, int kind, int stored) => p.First(smtp) is { Length: > 0 } own ? own : p.First(kind).Equals("SMTP", StringComparison.OrdinalIgnoreCase) ? p.First(stored) : "";
        string authorName = p.First(0x0042), authorAddress = Address(0x5D02, 0x0064, 0x0065), authorStored = p.First(0x0065);
        string senderName = p.First(0x0C1A), senderAddress = Address(0x5D01, 0x0C1E, 0x0C1F), senderStored = p.First(0x0C1F);
        // Told apart by their email addresses where the file holds both; failing that by the addresses as stored, where they are of one kind; failing that by their names.
        bool onePerson = authorAddress.Length > 0 && senderAddress.Length > 0 ? authorAddress.Equals(senderAddress, StringComparison.OrdinalIgnoreCase)
            : authorStored.Length > 0 && senderStored.Length > 0 && p.First(0x0064).Equals(p.First(0x0C1E), StringComparison.OrdinalIgnoreCase) ? authorStored.Equals(senderStored, StringComparison.OrdinalIgnoreCase)
            : authorName.Length == 0 || senderName.Length == 0 || authorName.Trim('\'').Equals(senderName.Trim('\''), StringComparison.OrdinalIgnoreCase);
        string fromAddress;
        if (onePerson)
        {
            fromAddress = senderAddress.Length > 0 ? senderAddress : authorAddress;
            mail.From = Person(senderName.Length > 0 ? senderName : authorName, fromAddress);
        }
        else
        {
            fromAddress = authorAddress;
            mail.From = Person(authorName, authorAddress);
            mail.Sender = Person(senderName, senderAddress);
        }
        bool fromTheLines = mail.From.Length == 0 || (fromAddress.Length == 0 && fromHeaders?.From.Length > 0);
        if (fromTheLines) mail.From = fromHeaders?.From ?? mail.From;
        // The lines the mail servers wrote name a sender, and where replies are to go, with their addresses. Outlook itself keeps only the names replies go to.
        if (mail.Sender.Length == 0) mail.Sender = fromHeaders?.Sender ?? "";
        mail.ReplyTo = fromHeaders?.ReplyTo is { Length: > 0 } replies ? replies : p.First(0x0050);
        foreach (var (name, says) in fromHeaders?.GivenMoreThanOnce ?? new())
            mail.Notes.Add(EmlReader.MoreThanOnceInStoredLinesNote(name, says, name switch
            {
                "Subject" => "The page shows the subject that Outlook stored in the file apart from those lines.",
                "From" when !fromTheLines => "The page shows the sender that Outlook stored in the file apart from those lines.",
                "Date" => "For the sent time, the page goes by the first.",
                _ => "The page shows the first.",
            }));

        // Who it went to: from the list of recipients kept in the file, which (unlike the servers' lines) includes any blind copies.
        var lists = new Dictionary<int, List<string>> { [1] = new(), [2] = new(), [3] = new() };
        int notValid = 0;
        foreach (var recipient in storage.Children.Where(c => c.IsStorage && c.Name.StartsWith("__recip_version1.0_#", StringComparison.OrdinalIgnoreCase)).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            var r = new Properties(recipient, 8) { CodePage = p.CodePage, CodePageNamed = p.CodePageNamed, Assumed = assumed };
            string address = r.First(0x39FE);
            if (address.Length == 0 && (r.First(0x3002).Equals("SMTP", StringComparison.OrdinalIgnoreCase) || r.First(0x3003).Contains('@'))) address = r.First(0x3003);
            string person = Person(r.First(0x3001, 0x5FF6), address);
            if (person.Length > 0 && lists.TryGetValue((r.Number(0x0C15) ?? 1) & 0xF, out var list)) list.Add(person);
            notValid += r.NotValid;
        }
        mail.To = lists[1].Count > 0 ? string.Join(", ", lists[1]) : p.First(0x0E04);
        mail.Cc = lists[2].Count > 0 ? string.Join(", ", lists[2]) : p.First(0x0E03);
        mail.Bcc = lists[3].Count > 0 ? string.Join(", ", lists[3]) : p.First(0x0E02);

        Sent(mail, fromHeaders, p.Time(0x0039) ?? p.Time(0x0E06));
        Body(mail, p);

        foreach (var attachment in storage.Children.Where(c => c.IsStorage && c.Name.StartsWith("__attach_version1.0_#", StringComparison.OrdinalIgnoreCase)).OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase))
        {
            var a = new Properties(attachment, 8) { CodePage = p.CodePage, CodePageNamed = p.CodePageNamed, Assumed = assumed };
            mail.Attachments.Add(Attachment(a, mail.HtmlBody));
            notValid += a.NotValid;
        }
        SignedOrEncrypted(mail, p.First(0x001A));
        if (assumed.Note() is string assumedNote) mail.Notes.Add(assumedNote);
        if (assumed.DroppedNote() is string droppedNote) mail.Notes.Add(droppedNote);
        mail.Notes.AddRange(assumed.NotKnownNotes());
        notValid += p.NotValid;
        if (notValid > 0)
            mail.Notes.Add(Charsets.NotValidNote(notValid, "text of the message (its subject, its names and addresses, its plain-text body, or the names of its attachments)", $"the character set the message names for it (code page {p.CodePage})"));
        return mail;
    }

    /// <summary>
    /// Outlook marks a message that is encrypted or signed by its class, and keeps what was sent as one attachment. Such a message may hold no body
    /// of its own at all. Where it holds none, the page says why; where it holds one, the page is drawn from it and the log notes the signature.
    /// </summary>
    static void SignedOrEncrypted(Mail mail, string kind)
    {
        if (!kind.StartsWith("IPM.Note.SMIME", StringComparison.OrdinalIgnoreCase)) return;
        var found = new Secured.Found();
        bool bodyThere = mail.TextBody.Trim().Length > 0 || mail.HtmlBody.Trim().Length > 0;
        bool saysSigned = kind.EndsWith(".MultipartSigned", StringComparison.OrdinalIgnoreCase);
        var held = mail.Attachments.Where(a => a.Data.Length > 0).Select(a => Secured.Of(a.Data)).ToList();
        // Which attachment holds the signature, or what was sent, can be told only by how it begins, or by what it is called. Where none can be told,
        // the log does not say of some other attachment that it is that part.
        List<MailAttachment> Begins(Secured.Holds as_) => mail.Attachments.Where(a => a.Data.Length > 0 && Secured.Of(a.Data) == as_).ToList();
        var named = mail.Attachments.Where(Secured.NamedAsItsPart).ToList();
        if (bodyThere && saysSigned)
        {
            found.Signed.Add("S/MIME");
            found.SignedParts.AddRange(Begins(Secured.Holds.InsideSignature).Concat(named));
        }
        else if (bodyThere)
        {
            mail.Notes.Add("Outlook marks this message as one that is signed or encrypted. The file holds a body, and the page was drawn from it. No signature was checked.");
            return;
        }
        else if (held.Contains(Secured.Holds.Encrypted))
        {
            found.Encrypted.Add("S/MIME");
            found.EncryptedParts.AddRange(Begins(Secured.Holds.Encrypted));
        }
        else if (saysSigned || held.Contains(Secured.Holds.InsideSignature))
        {
            found.InsideSignature.Add("S/MIME");
            found.InsideSignatureParts.AddRange(Begins(Secured.Holds.InsideSignature).Concat(named));
        }
        else
        {
            found.Otherwise++;
            found.OtherwiseParts.AddRange(Begins(Secured.Holds.Otherwise).Concat(named));
        }
        Secured.Say(mail, found, bodyThere);
    }

    static string Person(string name, string address)
    {
        name = name.Trim().Trim('\'');
        if (address.Length == 0 || name.Equals(address, StringComparison.OrdinalIgnoreCase)) return name;
        return name.Length == 0 ? address : $"{name} <{address}>";
    }

    /// <summary>
    /// The sent time. The Date line the sender's mail program wrote is the record, and carries the sender's time
    /// zone. Outlook also stores the time, always in UTC; that is used when there is no Date line to go by.
    /// </summary>
    static void Sent(Mail mail, Mail? fromHeaders, DateTimeOffset? stored)
    {
        mail.SentRaw = fromHeaders?.SentRaw ?? "";
        string storedText = stored?.ToString("d MMMM yyyy HH:mm:ss 'UTC'", CultureInfo.InvariantCulture) ?? "";
        if (fromHeaders?.Sent != null && fromHeaders.SentHasZone)
        {
            mail.Sent = fromHeaders.Sent;
            mail.SentHasZone = true;
            if (stored != null && (stored.Value - mail.Sent.Value).Duration() > TimeSpan.FromMinutes(2))
                mail.Notes.Add($"CHECK THIS FILE: the Date line of the email and the sent time Outlook stored in the file differ. The Date line is shown. The stored time is {storedText}.");
            return;
        }
        if (stored != null)
        {
            mail.Sent = stored;
            mail.SentHasZone = true;
            mail.Notes.Add(mail.SentRaw.Length == 0
                ? "The file holds no Date line for the email (one sent from this mailbox, or never sent, has none). The sent time is the one Outlook stored in the file, which it keeps in UTC."
                : "The Date line of the email has no time zone, or could not be read. The sent time is the one Outlook stored in the file, which it keeps in UTC. The Date line is shown as written.");
            return;
        }
        mail.Sent = fromHeaders?.Sent;
        mail.Notes.Add(mail.SentRaw.Length == 0 ? "The file does not say when the email was sent." : mail.Sent == null ? "The Date header could not be read; it is shown as written." : "The Date header has no time zone; it is shown as written.");
    }

    /// <summary>
    /// An Outlook message can hold its body three times: as HTML, as rich text and as plain text. The page is drawn from one of
    /// them. Words of another that the one drawn does not hold, or holds in another order, would be missing from the page with
    /// nothing to show for it, so the log says so. The words are compared one by one, in order: the same words in another order
    /// can say another thing. Spacing and formatting are not compared. What the one drawn has and another lacks is no loss.
    /// </summary>
    /// <returns>The words of 'other', in order, for which no place could be found in 'drawn' after the place of the word before.</returns>
    internal static List<string> NotInOrder(string drawn, string other)
    {
        // A word here is letters and figures, with a currency mark or a minus sign that stands before a figure: '$500' is not '500', nor is '-500'.
        static List<string> Each(string text) =>
            System.Text.RegularExpressions.Regex.Matches(text, @"(?:(?<![\p{L}\p{N}])[-\u2212](?=\p{Sc}?\p{N}))?\p{Sc}?[\p{L}\p{N}]+(?:[.,'\u2019][\p{L}\p{N}]+)*").Select(m => m.Value.ToLowerInvariant()).ToList();
        // Where each word is to be found in what was drawn, so that the next place for a word is looked up and not searched for.
        var places = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        var shown = Each(drawn);
        for (int i = 0; i < shown.Count; i++)
        {
            if (!places.TryGetValue(shown[i], out var list)) places[shown[i]] = list = new List<int>();
            list.Add(i);
        }
        var missing = new List<string>();
        int after = 0;
        foreach (string word in Each(other))
        {
            int found = -1;
            if (places.TryGetValue(word, out var at))
            {
                int k = at.BinarySearch(after);
                if (k < 0) k = ~k;
                if (k < at.Count) found = at[k];
            }
            if (found < 0) missing.Add(word);
            else after = found + 1;
        }
        return missing;
    }

    /// <summary>The words of an HTML body alone, without anything this program writes on a page of its own accord (a line for a picture not shown, a link's address, a list's numbers).</summary>
    internal static string HtmlWords(string html) => MailLayout.Text(MailHtml.FromHtml(html, Array.Empty<MailAttachment>(), wordsOnly: true).Blocks);

    /// <summary>
    /// Plain text as a mail program writes it from HTML marks a picture's place as '[cid:...]' and writes where a link leads after its
    /// words, as '&lt;https://...&gt;' or '&lt;mailto:...&gt;'. None of these is a word of the email, and the HTML is read without them too.
    /// </summary>
    internal static string PlainWords(string plain) =>
        System.Text.RegularExpressions.Regex.Replace(plain, @"\[cid:[^\]\s]*\]|<(https?|ftp|mailto):[^>\s]*>|mailto:", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <param name="mark">True: the file is marked for checking. False: a plain note.</param>
    /// <param name="drawnWords">The words of the body the page is drawn from.</param>
    /// <param name="otherWords">The words of the other body. Each is looked for in the other, both ways: a word taken out of one is as much a difference as a word put in.</param>
    internal static void NoteDifference(Mail mail, string drawnWords, string otherWords, string other, string drawn, string advice, bool mark = true)
    {
        var missing = NotInOrder(drawnWords, otherWords);
        var extra = NotInOrder(otherWords, drawnWords);
        if (missing.Count == 0 && extra.Count == 0) return;
        const int shown = 12;
        string Part(List<string> words, string of, string notIn) => words.Count == 0 ? ""
            : $"{words.Count:N0} word(s) of the {of} are not in the {notIn}, or not in the same order: " + string.Join(", ", words.Take(shown).Select(w => $"'{w}'")) + (words.Count > shown ? $" (the first {shown})" : "") + ". ";
        mail.Notes.Add($"{(mark ? "CHECK THIS FILE: the" : "The")} message holds its body as {other} as well as {drawn}, and the two do not say the same. "
            + Part(missing, other, drawn) + Part(extra, drawn, other) + $"The page is drawn from the {drawn}, unless a note here says that it could not be. " + advice);
    }

    const string SeeInOutlook = "Open the original in Outlook to see what it shows there.";

    /// <summary>The message has HTML of its own and rich text as well: the rich text is compared with the HTML.</summary>
    static void CompareBodies(Mail mail, byte[] packed)
    {
        string other;
        try
        {
            byte[] rtf = Rtf.Decompress(packed);
            other = Rtf.ToHtml(rtf) is string wrapped && wrapped.Trim().Length > 0 ? HtmlWords(wrapped) : Rtf.ToText(rtf);
        }
        catch (ToolException) { return; }                               // the rich text cannot be read, so there is nothing to compare; the HTML is whole
        NoteDifference(mail, HtmlWords(mail.HtmlBody), other, "rich text", "HTML", SeeInOutlook);
    }

    /// <summary>The plain-text body is compared with the HTML that is drawn. A mail program set to show plain text shows the plain text.</summary>
    static void ComparePlain(Mail mail)
    {
        if (mail.HtmlBody.Trim().Length == 0 || mail.TextBody.Trim().Length == 0) return;
        NoteDifference(mail, HtmlWords(mail.HtmlBody), PlainWords(mail.TextBody), "plain text", "HTML", "A mail program set to show plain text shows the plain text. " + SeeInOutlook, mark: false);
    }

    static void Body(Mail mail, Properties p)
    {
        ReadBodies(mail, p);
        ComparePlain(mail);
    }

    static void ReadBodies(Mail mail, Properties p)
    {
        mail.TextBody = (p.Text(0x1000) ?? "").Replace("\r\n", "\n");
        if (p.Bytes(0x1013) is byte[] html)
        {
            int page = p.Number(0x3FDE) ?? 0;
            Encoding? encoding = page != 0 ? Charsets.ForPage(page) : null;
            int notValid = 0;
            bool htmlAssumed = false;
            int htmlDropped = 0;
            int htmlNoLetter = 0;
            mail.HtmlBody = encoding != null ? Charsets.Counted(encoding, html, ref notValid, ref htmlNoLetter) : Charsets.DecodeLoose(html, out htmlAssumed, out htmlDropped);
            p.Assumed?.AddDropped($"the HTML body (code page {page})", htmlNoLetter);
            if (encoding == null && page != 0) p.Assumed?.AddNotKnown("the message's HTML body", $"code page {page}", html, htmlAssumed, htmlDropped);
            else if (htmlAssumed) p.Assumed?.Add("the HTML body", htmlDropped);
            if (notValid > 0) mail.Notes.Add(Charsets.NotValidNote(notValid, "HTML body", $"the character set the message names for it (code page {page})"));
        }
        else if (p.Text(0x1013) is string htmlText) mail.HtmlBody = htmlText;
        if (p.Bytes(0x1009) is not byte[] packed) return;
        // HTML that holds nothing but spaces is no body to draw, and the rich text is read as it is where there is no HTML at all.
        if (mail.HtmlBody.Trim().Length > 0) { CompareBodies(mail, packed); return; }

        // No HTML of its own: the formatted body is rich text, which may have the original HTML wrapped inside it.
        byte[] rtf;
        try { rtf = Rtf.Decompress(packed); }
        catch (ToolException e)
        {
            RichTextNotRead(mail, e.Message);
            return;
        }
        string words;
        bool notWords;
        try
        {
            if (Rtf.ToHtml(rtf) is string wrapped && wrapped.Trim().Length > 0) { mail.HtmlBody = wrapped; return; }
            words = Rtf.ToText(rtf, out notWords).Replace("\r\n", "\n").Trim();
        }
        catch (ToolException e)
        {
            RichTextNotRead(mail, e.Message);
            return;
        }
        bool plainThere = mail.TextBody.Trim().Length > 0;
        if (!plainThere)
        {
            mail.TextBody = words;
            mail.TextFromRichText = words.Length > 0;
        }
        // The page is drawn from the plain text. Rich text that tells it differently is said to.
        else NoteDifference(mail, PlainWords(mail.TextBody), words, "rich text", "plain text", SeeInOutlook);
        if (words.Length > 0)
            mail.Notes.Add("CHECK THIS FILE: the email's formatted body is rich text, which this program does not draw. Its words are shown as plain text, without their formatting, and any pictures or tables in it are not shown.");
        else if (notWords)
        {
            // Rich text that holds a picture, a drawing or an object, and no words, is not an empty body: a reader of the email is shown something, and the page shows none of it.
            // Where it is the only body, the page says so in the body's place, and neither the page nor the log says that the email has no body.
            if (!plainThere)
            {
                mail.NotRead = RichTextWithoutWordsOnPage;
                mail.NotReadInLog = "The email's body is rich text in which no words were found, so the page was drawn without one.";
            }
            mail.Notes.Add("CHECK THIS FILE: the email's formatted body is rich text, and this program found no words in it to put on a page. It does hold something that is not words "
                + "(a picture, a drawing, or an object that another program placed there), which this program does not draw. " + (plainThere ? "The page was drawn from the email's plain-text body. " : "") + SeeInOutlook);
        }
    }

    /// <summary>What a page says in the body's place where the only body is rich text that gave nothing for it.</summary>
    public const string RichTextWithoutWordsOnPage = "This email's body is rich text in which this program found no words. What else it holds (a picture, a drawing, or an object) is not on this page.";
    public const string RichTextNotReadOnPage = "This email's body is rich text that this program could not read. It is not on this page.";

    /// <summary>The rich text could not be unpacked or read. Where a plain-text body is beside it, that is shown; where none is, the page says that the body could not be read, not that there is none.</summary>
    static void RichTextNotRead(Mail mail, string why)
    {
        if (mail.TextBody.Trim().Length > 0)
        {
            mail.Notes.Add($"CHECK THIS FILE: {why}, so only the plain-text body is shown.");
            return;
        }
        mail.NotRead = RichTextNotReadOnPage;
        mail.Notes.Add($"CHECK THIS FILE: {why}, and the file holds no plain-text body, so none of the email's body is on the page. {SeeInOutlook}");
    }

    /// <summary>What the page and the log say of an email kept inside another.</summary>
    public const string AttachedEmailNote = "CHECK THIS FILE: an email attached to this email. Outlook keeps it inside the file, not as a file of its own, and this program does not take it out. It was not extracted or saved. To get it, open the original email in Outlook.";

    static MailAttachment Attachment(Properties a, string htmlBody)
    {
        string name = a.First(0x3707, 0x3704, 0x3001), type = a.First(0x370E), contentId = a.First(0x3712).Trim('<', '>');
        int method = a.Number(0x3705) ?? 1;
        byte[] data = a.Bytes(0x3701) ?? Array.Empty<byte>();
        string note = "";
        bool attachedEmail = false, linkedOnly = false;
        if (a.Storage(0x3701) is CfbEntry inner)
        {
            if (method == 5 && inner.Child(PropertiesName) != null)
            {
                // An email attached to the email is kept inside it, not as a file. It is named and left where it is.
                if (name.Length == 0) name = new Properties(inner, 24).First(0x0037);
                if (name.Length == 0) name = "attached message";
                type = "application/vnd.ms-outlook";
                note = AttachedEmailNote;
                attachedEmail = true;
            }
            else note = "CHECK THIS FILE: this attachment is an object placed in the email by another program, not a file. It could not be saved.";
        }
        else if (method is 2 or 3 or 4 or 7 && data.Length == 0)
        {
            // Named on the page as well, as a linked file: a page that said 'Attachments: none' of such a message would say what is not so.
            note = $"CHECK THIS FILE: the email holds only a link to this attachment ({LogText.Quoted(a.First(0x370D, 0x3708))}), not the file itself. There was nothing to save.";
            linkedOnly = true;
        }
        // Outlook can give an ordinary attachment a content ID as well. It belongs in the body only if the body uses it.
        bool inline = contentId.Length > 0 && htmlBody.Contains("cid:" + contentId, StringComparison.OrdinalIgnoreCase);
        return new MailAttachment(name.Length > 0 ? name : AttachmentFiles.Unnamed, data, type, contentId, inline, note, attachedEmail, linkedOnly);
    }
}
