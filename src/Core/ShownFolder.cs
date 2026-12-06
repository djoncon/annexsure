namespace AnnexureTools;

/// <summary>
/// Decides what is handed to Windows when a folder is to be shown at the end of a run. The Windows program starts File Explorer with
/// what this gives and nothing else, so everything that makes the hand-over safe is decided here, where it can be tested.
/// </summary>
public static class ShownFolder
{
    /// <summary>
    /// The one argument for File Explorer: the folder's full path inside a pair of quotation marks. Null if there is nothing that may
    /// be shown: no path, a path that is not a folder that is there (a file is never handed over), or one that cannot be written safely.
    ///
    /// File Explorer reads its own command line. It divides it at commas and takes a part that begins with '/' as an instruction, unless
    /// the part is inside quotation marks. So the marks are always written, also where the path has no space in it. A Windows path cannot
    /// hold a quotation mark, so nothing inside can close them early; one that somehow does is refused. The path is made whole first, so it
    /// begins with a drive or a network share and never with a dash or a slash. A backslash at the end is taken off, since a backslash
    /// before the closing mark would make the mark part of the name.
    /// </summary>
    public static string? Argument(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || folder.Any(c => c == '"' || char.IsControl(c))) return null;
        string full;
        try { full = Path.GetFullPath(folder); }
        catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException || e is System.Security.SecurityException) { return null; }
        full = full.TrimEnd('\\', '/');
        bool onDrive = full.Length > 3 && char.IsAsciiLetter(full[0]) && full[1] == ':' && full[2] == '\\';
        bool onShare = full.StartsWith(@"\\", StringComparison.Ordinal) && !full.StartsWith(@"\\?\", StringComparison.Ordinal) && !full.StartsWith(@"\\.\", StringComparison.Ordinal);
        if (!onDrive && !onShare) return null;
        if (full.Contains('"') || !Directory.Exists(full) || File.Exists(full)) return null;
        return "\"" + full + "\"";
    }
}
