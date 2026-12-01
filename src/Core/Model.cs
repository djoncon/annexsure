using System.Globalization;

namespace AnnexureTools;

/// <summary>
/// Label: identifying sentence only.  Certificate: adds "before me:" and a line for the witness.
/// CertificateBoth: lines for the deponent and the witness.  Reference: for a bundle attached to a letter
/// or other unsworn document - "referred to in the letter from X dated D", nothing to sign.  None: letter only.
/// </summary>
public enum HeadingStyle { Label, Certificate, CertificateBoth, Reference, None }

public sealed class Settings
{
    public string CaseTitle = "";
    public string DocumentWord = "affidavit";
    public string Deponent = "";
    public string Verb = "affirmed";
    public string Place = "";
    public string Date = "";
    public HeadingStyle Heading = HeadingStyle.Label;
    public string AnnexureWord = "Annexure";
    /// <summary>Optional, printed under the witness's signature line in the Certificate styles.</summary>
    public string WitnessName = "", WitnessCapacity = "", WitnessAddress = "";
    /// <summary>True: print "Name:" and "Capacity:" with lines to write on, where no witness details are given.</summary>
    public bool WitnessDetailLines;
    /// <summary>Null means "auto": the page after the last front document.</summary>
    public int? FirstPage;
    public string PageNumberFormat = "Page {n}";
    public string FooterText = "";
    public string OutputName = "Bundle";
    public double? SizeLimitMb;
    public bool IndexAtFront;
    /// <summary>The heading sentences and labels. The built-in wording unless the list has a Wording sheet.</summary>
    public Wording Wording = new();
}

public sealed record AnnexRow(int Row, string Letter, string Description, string File, string Pages, bool Flatten);
public sealed record FrontRow(int Row, string File, string Description);
/// <summary>Either BundlePage is set, or Annexure and AnnexurePage are.</summary>
public sealed record ReplaceRow(int Row, int? BundlePage, string Annexure, int? AnnexurePage, string File, int PageInFile);

public sealed class Job
{
    public string Folder = "";
    public Settings Settings = new();
    public List<AnnexRow> Annexures = new();
    public List<FrontRow> Front = new();
    public List<ReplaceRow> Replace = new();
    /// <summary>Problems found while reading the spreadsheet itself.</summary>
    public List<string> ReadErrors = new();
    /// <summary>Things worth checking that were noticed while reading the spreadsheet.</summary>
    public List<string> ReadWarnings = new();

    public string Resolve(string file)
    {
        file = file.Trim().Trim('"');
        return Path.IsPathRooted(file) ? file : Path.GetFullPath(Path.Combine(Folder, file));
    }
}

public static class Text
{
    public static string S(object? v) => v switch
    {
        null => "",
        string s => s.Trim(),
        double d => d == Math.Floor(d) && Math.Abs(d) < 1e15 ? ((long)d).ToString(CultureInfo.InvariantCulture) : d.ToString(CultureInfo.InvariantCulture),
        bool b => b ? "Yes" : "No",
        DateTime dt => FormatDate(dt),
        _ => v.ToString()?.Trim() ?? ""
    };

    public static bool Yes(object? v) => S(v).ToLowerInvariant() is "y" or "yes" or "true" or "1" or "x";

    static readonly string[] Months = { "January", "February", "March", "April", "May", "June", "July", "August", "September", "October", "November", "December" };
    public static string FormatDate(DateTime d) => $"{d.Day} {Months[d.Month - 1]} {d.Year}";

    /// <summary>A, B ... Z, AA, AB ... for n = 0, 1 ...</summary>
    public static string Letter(int n)
    {
        string s = "";
        for (n++; n > 0; n = (n - 1) / 26) s = (char)('A' + (n - 1) % 26) + s;
        return s;
    }

    public static string SafeFileName(string name)
    {
        var bad = new HashSet<char>("\\/:*?\"<>|\r\n\t");
        var s = new string(name.Select(c => bad.Contains(c) ? '-' : c).ToArray()).Trim(' ', '.');
        return s.Length == 0 ? "unnamed" : s;
    }

    /// <summary>1, 2, 3, 5 -> "1-3, 5".</summary>
    public static string Ranges(IEnumerable<int> numbers)
    {
        var parts = new List<string>();
        int start = 0, prev = 0;
        bool open = false;
        void Close() { if (open) parts.Add(start == prev ? start.ToString() : $"{start}-{prev}"); }
        foreach (int n in numbers.Distinct().OrderBy(n => n))
        {
            if (open && n == prev + 1) { prev = n; continue; }
            Close();
            start = prev = n; open = true;
        }
        Close();
        return string.Join(", ", parts);
    }

    /// <summary>True for scripts whose letters join or reorder (Hebrew, Arabic, the Indian scripts, Thai, Lao, Tibetan). This program draws letters one by one, so it cannot be relied on for them.</summary>
    public static bool HasJoiningScript(string s) => s.Any(c => c >= 0x0590 && c <= 0x0FFF);

    /// <summary>"1-3, 5" -> 0, 1, 2, 4. Blank means every page.</summary>
    public static List<int> ParsePages(string spec, int pageCount, string where)
    {
        var list = new List<int>();
        if (string.IsNullOrWhiteSpace(spec)) { for (int i = 0; i < pageCount; i++) list.Add(i); return list; }
        foreach (var raw in spec.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
        {
            var part = raw.Trim().Replace('–', '-');
            var bits = part.Split('-', StringSplitOptions.TrimEntries);
            if (bits.Length is < 1 or > 2 || !int.TryParse(bits[0], out int a) || (bits.Length == 2 && !int.TryParse(bits[1], out _)))
                throw new ToolException($"{where}: cannot read the page range '{spec}'. Use the form 1-3, 5.");
            int b = bits.Length == 2 ? int.Parse(bits[1]) : a;
            if (a < 1 || b < a || b > pageCount)
                throw new ToolException($"{where}: pages '{part}' are outside the file, which has {pageCount} page(s).");
            for (int i = a; i <= b; i++) list.Add(i - 1);
        }
        return list;
    }
}
