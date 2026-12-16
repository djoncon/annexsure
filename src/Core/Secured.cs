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
    }

    /// <summary>
    /// Says on the page and in the log what was found. Where contents could not be read, the page says so in their place and the file
    /// is marked. A signature beside contents that could be read is a plain note: it was not checked.
    /// </summary>
    /// <param name="bodyThere">True if the email also holds words that were read.</param>
    public static void Say(Mail mail, Found found, bool bodyThere)
    {
        static string In(List<string> ways) => ways.Where(w => w.Length > 0).Distinct().ToList() is { Count: > 0 } named ? $" ({string.Join(", ", named)})" : "";
        const string kept = "saved with the attachments";
        // A part is said to be saved only where the file holds something to save. A message can be marked as signed and hold no part at all:
        // nothing is saved of it then, and the log does not say that something was.
        bool anySaved = mail.Attachments.Any(a => a.Data.Length > 0);
        const string nothingSaved = "The file holds no part that could be saved, so nothing was saved with it.";
        if (found.Encrypted.Count > 0)
        {
            mail.NotRead = bodyThere ? PartEncryptedOnPage : EncryptedOnPage;
            mail.NotReadInLog = "";
            mail.Notes.Add(bodyThere
                ? $"CHECK THIS FILE: part of the email is encrypted{In(found.Encrypted)}, and that part could not be read. The page says so above the words that could be read. "
                    + $"{(anySaved ? $"What is encrypted is {kept}, still encrypted." : nothingSaved)} To read it, open the original email in a mail program that holds its key."
                : $"CHECK THIS FILE: the email is encrypted{In(found.Encrypted)}, and its contents could not be read. The page says so where the body would be, and shows only what is outside the encryption: "
                    + $"who the email is from and to, when it was sent, and its subject. {(anySaved ? $"What is encrypted is {kept}, still encrypted." : nothingSaved)} To read it, open the original email in a mail program that holds its key.");
        }
        else if (found.InsideSignature.Count > 0)
        {
            mail.NotRead = InsideSignatureOnPage;
            mail.NotReadInLog = "";
            mail.Notes.Add($"CHECK THIS FILE: the email's contents are held inside its digital signature{In(found.InsideSignature)}, in a form this program does not read, so they are not on the page. "
                + $"The page says so{(bodyThere ? "" : " where the body would be")}. The signature was not checked. {(anySaved ? $"The part that holds them is {kept}." : nothingSaved)} To read the email, open the original in a mail program.");
        }
        else if (found.Otherwise > 0)
        {
            mail.NotRead = OtherwiseOnPage;
            mail.NotReadInLog = "";
            mail.Notes.Add("CHECK THIS FILE: the email's contents are held in a form this program does not read, so they are not on the page. "
                + $"The page says so{(bodyThere ? "" : " where the body would be")}. {(anySaved ? $"The part that holds them is {kept}." : nothingSaved)} To read the email, open the original in a mail program.");
        }
        if (found.Signed.Count > 0)
            mail.Notes.Add($"The email carries a digital signature{In(found.Signed)}, which was not checked. {(anySaved ? $"The part that holds it is {kept}." : nothingSaved)}");
    }
}
