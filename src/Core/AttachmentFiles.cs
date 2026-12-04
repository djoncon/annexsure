using System.Globalization;
using System.Text;

namespace AnnexureTools;

/// <summary>
/// Saves an email's attachments into a folder. A name taken from an email is whatever its sender chose to write,
/// so it is never used as it comes: it is first made into a plain file name that can only land in that folder.
/// Nothing is overwritten: a second attachment with the same name gets a number.
/// </summary>
public static class AttachmentFiles
{
    public const string Unnamed = "unnamed attachment";
    /// <summary>The longest name written. Long enough for any sensible name, short enough to leave room for the folders above it.</summary>
    public const int MaxLength = 120;

    static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "CLOCK$",
        "COM0", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "COM¹", "COM²", "COM³",
        "LPT0", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9", "LPT¹", "LPT²", "LPT³",
    };

    /// <summary>
    /// Makes a name from an email into a file name with no folder in it. Folder separators and '..' cannot survive,
    /// nor can characters Windows does not allow, characters that cannot be seen, or a name Windows keeps for a device.
    /// </summary>
    public static string SafeName(string? name)
    {
        var kept = new StringBuilder();
        foreach (char c in name ?? "")
        {
            // Left out altogether: control characters, and invisible ones that can make a name read differently from what it is.
            var kind = char.GetUnicodeCategory(c);
            if (char.IsControl(c) || kind is UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned) continue;
            kept.Append(c is ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '-' : c);
        }
        // What looks like a path is taken apart at each separator. A piece that means 'this folder' or 'the folder above' is dropped.
        var pieces = kept.ToString().Split('/', '\\').Select(p => p.Trim(' ', '.')).Where(p => p.Length > 0).ToList();
        string safe = string.Join("-", pieces);
        if (safe.Length == 0) return Unnamed;

        // A name Windows keeps for a device (CON, NUL, COM1 ...) is one whatever follows its first dot.
        string stem = safe.Split('.')[0].Trim();
        if (Reserved.Contains(stem)) safe = "_" + safe;

        if (safe.Length > MaxLength)
        {
            string ext = Path.GetExtension(safe);
            if (ext.Length > 20 || ext.Length == safe.Length) ext = "";
            int keep = MaxLength - ext.Length;
            if (char.IsHighSurrogate(safe[keep - 1])) keep--;                   // never half of a two-part character
            safe = safe[..keep].TrimEnd(' ', '.') + ext;
        }
        return safe;
    }

    /// <summary>
    /// Writes each attachment into the folder, which is made if there is anything to write. Returns the name each
    /// was saved under, in the order given. A file is only ever created, never replaced.
    /// </summary>
    public static List<string> Save(IEnumerable<MailAttachment> attachments, string folder)
    {
        string inside = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var saved = new List<string>();
        foreach (var attachment in attachments)
        {
            Directory.CreateDirectory(folder);
            string path = Path.GetFullPath(Builder.Unique(Path.Combine(folder, SafeName(attachment.Name))));
            // SafeName cannot produce a name that leaves the folder. This is checked all the same, at the last moment before writing.
            if (!string.Equals(Path.GetDirectoryName(path) + Path.DirectorySeparatorChar, inside, StringComparison.OrdinalIgnoreCase))
                throw new ToolException($"an attachment's name would have been written outside its folder, so it was not saved ({SafeName(attachment.Name)})");
            using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                fs.Write(attachment.Data, 0, attachment.Data.Length);
            saved.Add(Path.GetFileName(path));
        }
        return saved;
    }
}
