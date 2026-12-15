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
    /// <summary>Added to the name of an attachment of a kind Windows acts on. Windows knows no program for a file that ends this way, so it does nothing with one.</summary>
    public const string HarmlessEnding = ".attachment";

    /// <summary>
    /// Endings of files that Windows acts on: a program or script that runs when the file is opened, a package that installs or
    /// mounts, or a file Windows reads when the folder holding it is merely looked at (a shortcut or a search connector, whose
    /// picture can be asked of another computer). A document, a picture or an archive is not among them: those are opened by a
    /// program that takes its own care with a file marked as having come from the internet.
    /// </summary>
    static readonly HashSet<string> ActedOn = new(StringComparer.OrdinalIgnoreCase)
    {
        ".lnk", ".url", ".scf", ".library-ms", ".searchconnector-ms", ".search-ms", ".website", ".pif", ".theme", ".themepack", ".deskthemepack", ".contact", ".group", ".job",
        ".exe", ".com", ".scr", ".bat", ".cmd", ".ps1", ".ps1xml", ".ps2", ".ps2xml", ".psc1", ".psc2", ".psm1", ".psd1", ".vb", ".vbs", ".vbe", ".js", ".jse", ".ws", ".wsf", ".wsc", ".wsh", ".sct", ".shb", ".shs",
        ".hta", ".msi", ".msp", ".mst", ".msu", ".msc", ".cpl", ".jar", ".jnlp", ".reg", ".inf", ".ins", ".isp", ".dll", ".ocx", ".sys", ".drv", ".gadget", ".application", ".appref-ms", ".appx", ".appxbundle",
        ".msix", ".msixbundle", ".appinstaller", ".settingcontent-ms", ".chm", ".hlp", ".iso", ".img", ".vhd", ".vhdx", ".diagcab", ".diagpkg", ".cab", ".xll", ".wll", ".xbap", ".mad", ".maf", ".mag", ".mam",
        ".maq", ".mar", ".mas", ".mat", ".mau", ".mav", ".maw", ".mda", ".mdb", ".mde", ".mdt", ".mdw", ".mdz", ".ade", ".adp", ".accde", ".bas", ".pcd", ".prf", ".prg",
        ".rdp", ".wsb", ".pyz", ".pyzw", ".vsto", ".appcontent-ms", ".accdb", ".msrcincident", ".cdxml",
        ".py", ".pyc", ".pyw", ".osd", ".plg", ".udl", ".vsmacros", ".vsw", ".webpnp", ".xnk", ".mcf", ".grp", ".ops", ".its", ".fxp",
        // Found by a third review, each with the other endings of its family: Access files, 'send to' targets, queries that fetch when opened,
        // a spreadsheet form that is opened without the usual care, old shell scripts, Perl, certificates, OneNote, and a package of settings.
        ".accdr", ".accda", ".accdt", ".accdc", ".accdu", ".desklink", ".mapimail", ".zfsendtotarget", ".iqy", ".dqy", ".oqy", ".rqy", ".slk",
        ".msh", ".msh1", ".msh2", ".mshxml", ".msh1xml", ".msh2xml", ".pl", ".pyo", ".crt", ".cer", ".der", ".one", ".onepkg", ".ppkg",
    };
    /// <summary>Whole names that Windows reads for instructions when it shows a folder or a drive.</summary>
    static readonly HashSet<string> ActedOnByName = new(StringComparer.OrdinalIgnoreCase) { "desktop.ini", "autorun.inf", "thumbs.db" };

    /// <summary>Whether a file of this name is of a kind Windows acts on, going by the name alone.</summary>
    public static bool ActedOnByWindows(string name) => ActedOnByName.Contains(name) || ActedOn.Contains(Path.GetExtension(name));

    /// <summary>
    /// Puts on a file the mark Windows puts on one that was downloaded: that it came from the internet. Windows, Office and other
    /// programs then treat it with the care they give such a file (a warning before it is run; a document opened for reading only).
    /// The mark is kept beside the file's contents and does not change them. False if it could not be put there: a drive that is
    /// not of Windows' own kind (a memory stick, some network drives) keeps no such marks.
    /// </summary>
    public static bool Mark(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            File.WriteAllText(path + MarkName, "[ZoneTransfer]\r\nZoneId=3\r\n", Encoding.ASCII);
            return IsMarked(path);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is NotSupportedException || e is ArgumentException) { return false; }
    }

    /// <summary>Whether the file carries the mark of one that came from the internet, or from somewhere trusted less still.</summary>
    public static bool IsMarked(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            var zone = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(path + MarkName), @"^\s*ZoneId\s*=\s*([0-9]+)\s*$", System.Text.RegularExpressions.RegexOptions.Multiline);
            return zone.Success && zone.Groups[1].Value is "3" or "4";
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is NotSupportedException || e is ArgumentException) { return false; }
    }
    const string MarkName = ":Zone.Identifier";

    public static string SafeName(string? name) => Safe(name, out _);

    /// <summary>
    /// Whether the name an email gives is one this program saves under the harmless ending. It is asked of the name as the email gave it:
    /// the name as saved may carry a number, and an attachment the email itself named with the ending was not given it here.
    /// </summary>
    public static bool GivenHarmlessEnding(string? name) { Safe(name, out bool given); return given; }

    static string Safe(string? name, out bool givenHarmlessEnding)
    {
        givenHarmlessEnding = false;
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
        // A file of a kind Windows acts on is given an ending Windows does nothing with. The whole of its name stays in front, to be read.
        if (ActedOnByWindows(safe))
        {
            int room = MaxLength - HarmlessEnding.Length;
            if (safe.Length > room)
            {
                string ext = Path.GetExtension(safe);
                int keep = Math.Max(1, room - ext.Length);
                if (char.IsHighSurrogate(safe[keep - 1])) keep--;
                safe = safe[..keep].TrimEnd(' ', '.') + ext;
            }
            safe += HarmlessEnding;
            givenHarmlessEnding = true;
        }
        return safe;
    }

    /// <summary>
    /// Writes each attachment into the folder, which is made if there is anything to write. Returns the name each
    /// was saved under, in the order given. A file is only ever created, never replaced.
    /// </summary>
    /// <summary>How many names have been tried against the disk in all, so that a test can count the work and need not time it.</summary>
    public static long NamesTried;

    public static List<string> Save(IEnumerable<MailAttachment> attachments, string folder)
    {
        string inside = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var saved = new List<string>();
        // Where the numbering of each name has got to, so that a thousand attachments of one name are not each tried against every number from 2.
        var next = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var attachment in attachments)
        {
            Directory.CreateDirectory(folder);
            string safe = SafeName(attachment.Name), stem = Path.GetFileNameWithoutExtension(safe), ext = Path.GetExtension(safe);
            string path;
            for (int number = next.GetValueOrDefault(safe, 1); ; number++)
            {
                path = Path.GetFullPath(Path.Combine(folder, number == 1 ? safe : $"{stem} ({number}){ext}"));
                NamesTried++;
                if (File.Exists(path) || Directory.Exists(path)) continue;
                next[safe] = number + 1;
                break;
            }
            // SafeName cannot produce a name that leaves the folder. This is checked all the same, at the last moment before writing.
            if (!string.Equals(Path.GetDirectoryName(path) + Path.DirectorySeparatorChar, inside, StringComparison.OrdinalIgnoreCase))
                throw new ToolException($"an attachment's name would have been written outside its folder, so it was not saved ({SafeName(attachment.Name)})");
            using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
                fs.Write(attachment.Data, 0, attachment.Data.Length);
            Mark(path);
            saved.Add(Path.GetFileName(path));
        }
        return saved;
    }
}
