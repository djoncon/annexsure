namespace AnnexureTools;

/// <summary>
/// What can be told, from the outside, of an email that is encrypted or carries a digital signature. Nothing is decrypted here and no
/// signature is checked: this only finds such an email out, so that its page and its log say so in plain words. Without it the page of
/// an encrypted email said that the email had no body, which is not so.
/// </summary>
public static class Secured
{
    /// <summary>How a part that stands in for an email's contents holds them.</summary>
    public enum Holds
    {
        /// <summary>Not such a part, as far as can be told.</summary>
        Nothing,
        /// <summary>Encrypted: they cannot be read without a key.</summary>
        Encrypted,
        /// <summary>Inside a digital signature: not secret, but packed in a form this program does not open.</summary>
        InsideSignature,
        /// <summary>Packed in some other form this program does not open.</summary>
        Otherwise,
    }

    /// <summary>What a page says where the contents of an email could not be read.</summary>
    public const string EncryptedOnPage = "This email is encrypted. Its contents could not be read, and are not on this page.";
    public const string PartEncryptedOnPage = "Part of this email is encrypted. That part could not be read, and is not on this page.";
    public const string InsideSignatureOnPage = "This email's contents are held inside its digital signature, in a form this program does not read. They are not on this page.";
    public const string OtherwiseOnPage = "This email's contents are held in a form this program does not read. They are not on this page.";

    // The numbers by which such a part says what it is, as they are written in its first bytes.
    static readonly byte[] Family = { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x07 };                    // followed by one byte: 2 signed, 3 encrypted, 4 both, 6 encrypted
    static readonly byte[] Later = { 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x09, 0x10, 0x01 };          // followed by one byte: 23 encrypted, 9 packed small

    /// <summary>
    /// How a part begins: as encrypted contents, as contents inside a signature, or as neither. A part of the kind that mail programs use
    /// for both says which it is in its first few bytes. So does a whole signed email that Outlook keeps as one attachment.
    /// </summary>
    public static Holds Of(byte[] data)
    {
        // A whole email kept as text, which begins by saying that it is signed.
        string start = System.Text.Encoding.Latin1.GetString(data, 0, Math.Min(data.Length, 2000));
        int blank = start.IndexOf("\n\r\n", StringComparison.Ordinal) is int a and >= 0 ? a : start.IndexOf("\n\n", StringComparison.Ordinal);
        string lines = blank >= 0 ? start[..blank] : start;
        if (System.Text.RegularExpressions.Regex.IsMatch(lines, @"(?im)^content-type:\s*multipart/signed\b")) return Holds.InsideSignature;

        // A sequence, its length, then the number that says what it holds.
        if (data.Length < 16 || data[0] != 0x30) return Holds.Nothing;
        int at = data[1] < 0x80 || data[1] == 0x80 ? 2 : 2 + (data[1] & 0x7F);
        if (at + 2 >= data.Length || data[at] != 0x06) return Holds.Nothing;
        int length = data[at + 1];
        var number = data.AsSpan(at + 2, Math.Min(length, data.Length - at - 2));
        if (number.Length == Family.Length + 1 && number.StartsWith(Family))
            return number[^1] switch { 2 => Holds.InsideSignature, 3 or 4 or 6 => Holds.Encrypted, _ => Holds.Nothing };
        if (number.Length == Later.Length + 1 && number.StartsWith(Later))
            return number[^1] switch { 23 => Holds.Encrypted, 9 => Holds.Otherwise, _ => Holds.Nothing };
        return Holds.Nothing;
    }

    /// <summary>Which of the two ways of encrypting and signing email a part names, for the log: S/MIME or OpenPGP. Empty if it names neither.</summary>
    public static string Way(string? named) =>
        named == null ? "" : named.Contains("pgp", StringComparison.OrdinalIgnoreCase) ? "OpenPGP" : named.Contains("pkcs7", StringComparison.OrdinalIgnoreCase) ? "S/MIME" : "";

    /// <summary>What was met of encryption and signatures as an email was read.</summary>
    public sealed class Found
    {
        /// <summary>The way each was done, one entry for each part met.</summary>
        public readonly List<string> Encrypted = new(), InsideSignature = new(), Signed = new();
        public int Otherwise;
        /// <summary>
        /// The attachments that hold what each of those speaks of: what is encrypted, the contents inside a signature, the signature itself, and
        /// contents held in another form. The log says that a part was saved only of these, and only where they were. Empty where no such part could be told.
        /// </summary>
        public readonly List<MailAttachment> EncryptedParts = new(), InsideSignatureParts = new(), SignedParts = new(), OtherwiseParts = new();
    }

    /// <summary>True for an attachment of an Outlook message that is named, or typed, as mail programs name the part that holds a signature or what was sent.</summary>
    public static bool NamedAsItsPart(MailAttachment a)
    {
        string name = a.Name.Trim(), type = a.ContentType.Trim();
        return name.Equals("smime.p7m", StringComparison.OrdinalIgnoreCase) || name.Equals("smime.p7s", StringComparison.OrdinalIgnoreCase)
            || type.StartsWith("multipart/signed", StringComparison.OrdinalIgnoreCase) || type.Contains("pkcs7", StringComparison.OrdinalIgnoreCase)
            || type.Contains("pgp-signature", StringComparison.OrdinalIgnoreCase) || type.Contains("pgp-encrypted", StringComparison.OrdinalIgnoreCase);
    }

    const string NothingSaved = "The file holds no part that could be saved, so nothing was saved with it.";

    /// <summary>
    /// The sentence that says what became of the part spoken of. It says that the part is saved only where that part was: not where some
    /// other attachment was, and not where the part is empty or was taken away before it reached its place.
    /// </summary>
    /// <param name="parts">The attachments that hold what is spoken of. None, where it could not be told which do.</param>
    /// <param name="saved">Whether an attachment was saved.</param>
    /// <param name="what">What is spoken of, to begin a sentence, and as it is written inside one.</param>
    static string Kept(Mail mail, IReadOnlyList<MailAttachment> parts, Func<MailAttachment, bool> saved, string what, string within, string how = "")
    {
        int kept = parts.Count(saved);
        if (parts.Count > 0 && kept == parts.Count) return $"{what} is saved with the attachments{how}.";
        if (kept > 0)
            return $"Of the {parts.Count} parts concerned, {kept} {(kept == 1 ? "was" : "were")} saved with the attachments{how}, and a note here says why the {(parts.Count - kept == 1 ? "other was" : "others were")} not.";
        // Nothing of it was saved. Where the file holds nothing at all that could be, that is what is said.
        if (!mail.Attachments.Any(a => a.Data.Length > 0)) return NothingSaved;
        return parts.Count > 0 ? $"{what} was not saved: a note here says why." : $"This program cannot tell which part of the file holds {within}, if any does.";
    }

    /// <summary>
    /// Says on the page and in the log what was found. Where contents could not be read, the page says so in their place and the file
    /// is marked. A signature beside contents that could be read is a plain note: it was not checked.
    /// </summary>
    /// <param name="bodyThere">True if the email also holds words that were read.</param>
    public static void Say(Mail mail, Found found, bool bodyThere)
    {
        static string In(List<string> ways) => ways.Where(w => w.Length > 0).Distinct().ToList() is { Count: > 0 } named ? $" ({string.Join(", ", named)})" : "";
        // One attachment is counted once, however many times it was met.
        static List<MailAttachment> Once(List<MailAttachment> parts) => parts.Where((p, i) => !parts.Take(i).Any(q => ReferenceEquals(p, q))).ToList();
        // Whether a part was saved is not known yet. Each note that speaks of it is written now, by what the file holds, and its writing is kept,
        // so that the converter can write it again once it is known which attachments were in fact put beside the PDF.
        void Note(Func<Func<MailAttachment, bool>, string> write)
        {
            mail.NotesOnSaving.Add((mail.Notes.Count, write));
            mail.Notes.Add(write(a => a.Data.Length > 0));
        }
        if (found.Encrypted.Count > 0)
        {
            mail.NotRead = bodyThere ? PartEncryptedOnPage : EncryptedOnPage;
            mail.NotReadInLog = "";
            var parts = Once(found.EncryptedParts);
            Note(saved => (bodyThere
                ? $"CHECK THIS FILE: part of the email is encrypted{In(found.Encrypted)}, and that part could not be read. The page says so above the words that could be read. "
                : $"CHECK THIS FILE: the email is encrypted{In(found.Encrypted)}, and its contents could not be read. The page says so where the body would be, and shows only what is outside the encryption: "
                    + "who the email is from and to, when it was sent, and its subject. ")
                + Kept(mail, parts, saved, "What is encrypted", "what is encrypted", ", still encrypted") + " To read it, open the original email in a mail program that holds its key.");
        }
        else if (found.InsideSignature.Count > 0)
        {
            mail.NotRead = InsideSignatureOnPage;
            mail.NotReadInLog = "";
            var parts = Once(found.InsideSignatureParts);
            Note(saved => $"CHECK THIS FILE: the email's contents are held inside its digital signature{In(found.InsideSignature)}, in a form this program does not read, so they are not on the page. "
                + $"The page says so{(bodyThere ? "" : " where the body would be")}. The signature was not checked. {Kept(mail, parts, saved, "The part that holds them", "them")} To read the email, open the original in a mail program.");
        }
        else if (found.Otherwise > 0)
        {
            mail.NotRead = OtherwiseOnPage;
            mail.NotReadInLog = "";
            var parts = Once(found.OtherwiseParts);
            Note(saved => "CHECK THIS FILE: the email's contents are held in a form this program does not read, so they are not on the page. "
                + $"The page says so{(bodyThere ? "" : " where the body would be")}. {Kept(mail, parts, saved, "The part that holds them", "them")} To read the email, open the original in a mail program.");
        }
        if (found.Signed.Count > 0)
        {
            var parts = Once(found.SignedParts);
            Note(saved => $"The email carries a digital signature{In(found.Signed)}, which was not checked. {Kept(mail, parts, saved, "The part that holds it", "it")}");
        }
    }
}
