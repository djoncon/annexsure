namespace AnnexureTools;

/// <summary>
/// One invented email with an attachment, written out as an .eml file. The 'sample' command and the self-test both turn it into a
/// PDF with the real page drawer, and the tests read it with Core, so that all three speak of the same email. Every name and
/// address in it is made up.
/// </summary>
public static class SampleEmail
{
    public const string FileName = "3 Email from the agent.eml";
    /// <summary>The name 'convert' gives the PDF it makes of that file, and the folder it saves the attachment in.</summary>
    public const string PdfName = "3 Email from the agent (from eml).pdf";
    public const string AttachmentsFolder = "3 Email from the agent (from eml) - attachments";
    public const string AttachmentName = "Receipt for the bond.pdf";
    public const string Subject = "Receipt for your bond";
    public const string From = "Example Property Agents <office@example.net>";
    public const string To = "Alex Sample <alex.sample@example.org>";

    /// <summary>
    /// The email as the bytes of an .eml file, with the bytes given as its one attachment. It holds its body twice, as mail programs
    /// write one: as plain text and as HTML. The two say the same words in the same order, so the log has no difference to note.
    /// </summary>
    public static byte[] Bytes(byte[] attachment)
    {
        string[] lines =
        {
            "From: " + From,
            "To: " + To,
            "Subject: " + Subject,
            "Date: Mon, 2 Nov 2026 10:05:00 +1100",
            "Message-ID: <invented-receipt-1@example.net>",
            "MIME-Version: 1.0",
            "Content-Type: multipart/mixed; boundary=\"invented-mixed\"",
            "",
            "--invented-mixed",
            "Content-Type: multipart/alternative; boundary=\"invented-alternative\"",
            "",
            "--invented-alternative",
            "Content-Type: text/plain; charset=utf-8",
            "",
            "Dear Alex,",
            "",
            "Thank you for the bond. The receipt is attached.",
            "",
            "Item  Sum",
            "Bond  $1,600",
            "Rent in advance  $800",
            "",
            "Regards,",
            "Sam Example",
            "Example Property Agents",
            "",
            "--invented-alternative",
            "Content-Type: text/html; charset=utf-8",
            "",
            "<html><body>",
            "<p>Dear Alex,</p>",
            "<p>Thank you for the bond. The receipt is <b>attached</b>.</p>",
            "<table><tr><th>Item</th><th>Sum</th></tr><tr><td>Bond</td><td>$1,600</td></tr><tr><td>Rent in advance</td><td>$800</td></tr></table>",
            "<p>Regards,<br>Sam Example<br>Example Property Agents</p>",
            "</body></html>",
            "",
            "--invented-alternative--",
            "--invented-mixed",
            $"Content-Type: application/pdf; name=\"{AttachmentName}\"",
            $"Content-Disposition: attachment; filename=\"{AttachmentName}\"",
            "Content-Transfer-Encoding: base64",
            "",
            Convert.ToBase64String(attachment, Base64FormattingOptions.InsertLineBreaks),
            "--invented-mixed--",
            "",
        };
        return System.Text.Encoding.UTF8.GetBytes(string.Join("\r\n", lines));
    }

    /// <summary>Writes the email as a new file. It never takes the place of a file already there.</summary>
    public static void Write(string path, byte[] attachment)
    {
        byte[] bytes = Bytes(attachment);
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(bytes, 0, bytes.Length);
    }
}
