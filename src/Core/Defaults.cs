namespace AnnexureTools;

/// <summary>
/// A service's own starting point: the settings it nearly always uses, and its wording. They live in one
/// spreadsheet beside the program. A new list is filled in from it; a list that already exists is never changed,
/// and a build reads only the list. With no defaults spreadsheet, the program behaves as it always has.
/// </summary>
public sealed class ServiceDefaults
{
    public const string FileName = "Annexsure defaults.xlsx";

    /// <summary>A setting kept only here, not on a list: the zone that emails' sent times are shown in when they are turned into PDFs.</summary>
    public const string TimeZoneSetting = "Time zone";

    /// <summary>Settings that belong to one matter. They are left off the defaults spreadsheet.</summary>
    static readonly string[] PerMatter = { "Case title", "Deponent", "Date", "Output name", "First annexure page number" };

    static readonly string[] HowTo =
    {
        "Annexsure - your service's defaults",
        "",
        "This spreadsheet sits beside Annexsure.exe. Every new list the program makes starts from what is set here.",
        "",
        "1. On the Defaults sheet, fill in what your service nearly always uses: the place, the heading style, the witness's details.",
        "2. On the Wording sheet, change a sentence only if your court's rules or your service's practice call for different words.",
        "3. Save and close. The next list you make (drag a folder onto the program) starts from these values.",
        "",
        "Lists you already have are not changed. Anyone can still change a setting on a list for one matter.",
        "Leave this spreadsheet as it is, or delete it, and the program uses its built-in settings and wording.",
        "If the program is on a shared drive, this one spreadsheet serves everyone who uses that copy.",
        "",
        "The built-in wording is a New South Wales default, modelled on forms commonly used there. Treat it as a placeholder, not a statement",
        "of what is required: check it against the rules that apply. Which wording and heading style a document needs is for the solicitor responsible for it.",
    };

    /// <summary>Where the defaults were read from.</summary>
    public string Location { get; private set; } = "";
    /// <summary>Setting name -> value, for the settings the service has filled in.</summary>
    public Dictionary<string, string> Values { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Wording Phrases { get; } = new();
    /// <summary>Things in the defaults spreadsheet that were left out, each with the reason.</summary>
    public List<string> Warnings { get; } = new();

    /// <summary>Reads the defaults spreadsheet in the folder. Null when no folder is given or the folder has none.</summary>
    public static ServiceDefaults? Load(string? folder)
    {
        if (string.IsNullOrEmpty(folder)) return null;
        string path = Path.Combine(folder, FileName);
        if (!File.Exists(path)) return null;
        var defaults = new ServiceDefaults { Location = path };
        var sheets = XlsxReader.Read(path);
        var known = new HashSet<string>(ListMaker.SettingNames, StringComparer.OrdinalIgnoreCase);
        if (sheets.TryGetValue("Defaults", out var rows))
            foreach (var row in rows)
            {
                string name = row.Count > 0 ? Text.S(row[0]) : "", value = row.Count > 1 ? Text.S(row[1]) : "";
                if (name.Length == 0 || value.Length == 0 || name.Equals("Setting", StringComparison.OrdinalIgnoreCase)) continue;
                if (known.Contains(name) || name.Equals(TimeZoneSetting, StringComparison.OrdinalIgnoreCase)) defaults.Values[name] = value;
                else defaults.Warnings.Add($"Defaults sheet: '{name}' is not a setting this program knows, so it was ignored. Check the spelling in the first column.");
            }
        if (sheets.TryGetValue("Wording", out var wording))
            defaults.Phrases.ReadSheet(wording, "Wording sheet", defaults.Warnings, defaults.Warnings);
        return defaults;
    }

    /// <summary>Makes the defaults spreadsheet in the folder, holding the built-in settings and wording. Never overwrites. Returns the path.</summary>
    public static string Create(string folder)
    {
        string path = Path.Combine(folder, FileName);
        var settings = ListMaker.SettingsRows().Where(r => !PerMatter.Contains(Text.S(r[0]))).ToList();
        settings.Add(new object?[] { TimeZoneSetting, "", "For emails turned into PDFs: the time zone their sent times are shown in. Leave empty to use each computer's own. "
            + "Otherwise the name Windows gives the zone (AUS Eastern Standard Time), a place (Australia/Sydney, Australia/Perth), or an offset (+10:00)." });
        XlsxWriter.Write(path, new[]
        {
            new XlsxWriter.Sheet("How to use", HowTo.Select(l => (IReadOnlyList<object?>)new object?[] { l }).ToList(), new double[] { 120 }),
            new XlsxWriter.Sheet("Defaults", settings, new double[] { 30, 46, 95 }, BoldFirstRow: true, BoldFirstColumn: true),
            new XlsxWriter.Sheet("Wording", new Wording().SheetRows(), new double[] { 28, 95, 70 }, BoldFirstRow: true, BoldFirstColumn: true),
        });
        return path;
    }
}
