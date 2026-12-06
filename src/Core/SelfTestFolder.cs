using System.Text.RegularExpressions;

namespace AnnexureTools;

/// <summary>
/// The folder a self-test works in. It is left in place when the self-test ends, because the pages in it are to be looked at
/// by eye. The next self-test removes it, so that only the latest is ever kept.
/// </summary>
public static class SelfTestFolder
{
    const string Prefix = "Annexsure selftest ";

    public static string Path(string temp, DateTime now) => System.IO.Path.Combine(temp, Prefix + now.ToString("yyyyMMdd HHmmss"));

    /// <summary>
    /// Removes the folders earlier self-tests left in the temporary folder: those named exactly as a self-test names its own, and
    /// no others. The one given is kept. Returns how many were removed. One that cannot be removed (a PDF in it is open, say) is left.
    /// </summary>
    public static int RemoveEarlier(string temp, string keep)
    {
        int removed = 0;
        try
        {
            if (!Directory.Exists(temp)) return 0;
            foreach (string folder in Directory.GetDirectories(temp, Prefix + "*"))
            {
                if (!Regex.IsMatch(System.IO.Path.GetFileName(folder), "^" + Regex.Escape(Prefix) + @"\d{8} \d{6}$")) continue;
                if (string.Equals(System.IO.Path.GetFullPath(folder), System.IO.Path.GetFullPath(keep), StringComparison.OrdinalIgnoreCase)) continue;
                try { Directory.Delete(folder, true); removed++; }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        return removed;
    }
}
