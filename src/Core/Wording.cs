using System.Text.RegularExpressions;

namespace AnnexureTools;

/// <summary>
/// The sentences and labels printed on an annexure's first page and at the head of the index. The built-in
/// wording is a New South Wales default, and a placeholder rather than a statement of what any court
/// requires. A service that needs something else changes it once, on the
/// Wording sheet of its defaults spreadsheet, and every list made after that carries a Wording sheet of its
/// own - so a list builds the same on any computer, whatever defaults that computer has.
/// </summary>
public sealed class Wording
{
    public sealed record Part(string Key, string Default, string Help);

    public const string HeaderKey = "Part";
    public const string BlankLine = "____________________";
    public static readonly string[] Placeholders = { "annexure", "letter", "document", "deponent", "sworn", "place", "date" };

    public static readonly Part[] Parts =
    {
        new("Label heading", "This is the {annexure} marked '{letter}' referred to in the {document} of {deponent} {sworn} at {place} on {date}.",
            "The sentence under the letter for the Label style."),
        new("Certificate heading", "This is the {annexure} marked '{letter}' referred to in the {document} of {deponent} {sworn} at {place} on {date} before me:",
            "The sentence for the two Certificate styles. The signature lines follow it."),
        new("Reference heading", "This is the {annexure} marked '{letter}' referred to in the {document}[ from {deponent}][ dated {date}].",
            "The sentence for the Reference style (documents collated behind a letter)."),
        new("Deponent signature", "Signature of deponent", "Printed under the deponent's line in the Certificate (both sign) style."),
        new("Witness signature", "Signature of witness", "Printed under the witness's line in both Certificate styles."),
        new("Name label", "Name:", "Printed beside the first line to write on, when 'Witness detail lines' is Yes."),
        new("Capacity label", "Capacity:", "Printed beside the second line to write on, when 'Witness detail lines' is Yes."),
        new("Index heading", "Index of {annexure}s[ to the {document} of {deponent}]", "The title of the index."),
        new("Index heading (Reference)", "Index of {annexure}s[ to the {document} from {deponent}]", "The title of the index for the Reference style."),
    };

    public static readonly string[] SheetNotes =
    {
        "Placeholders, each replaced when a bundle is built: {annexure} is the 'Annexure word' in lower case, {letter} the annexure's letter,",
        "{document}, {deponent}, {sworn}, {place} and {date} the settings of those names ({sworn} is 'Sworn or affirmed').",
        "Anything inside [square brackets] is left out when a placeholder inside it is blank. Outside brackets, a blank {place} or {date}",
        "becomes a line to write on (except in the Reference heading, where it is simply left out).",
        "A row left blank uses the built-in New South Wales default. It is a placeholder, not a statement of what is required: check it, and any change, against the rules that apply.",
    };

    static readonly Regex Slot = new(@"\{([a-z]+)\}");
    static readonly Regex AnyBraces = new(@"\{([^{}]*)\}");
    static readonly Regex Optional = new(@"\[([^\[\]]*)\]");

    readonly Dictionary<string, string> _text = Parts.ToDictionary(p => p.Key, p => p.Default, StringComparer.OrdinalIgnoreCase);

    public string this[string key] => _text[key];

    public static bool IsKey(string key) => Parts.Any(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase));
    public static string DefaultFor(string key) => Parts.First(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Default;

    /// <summary>True when any part differs from the built-in wording.</summary>
    public bool IsCustom => Parts.Any(p => _text[p.Key] != p.Default);

    public void Set(string key, string text) => _text[key] = text;

    /// <summary>What is wrong with a piece of wording, as the end of a sentence beginning with its name; null if nothing is.</summary>
    public static string? Problem(string text)
    {
        int depth = 0;
        foreach (char c in text)
        {
            if (c == '[') depth++;
            else if (c == ']') depth--;
            if (depth is < 0 or > 1) break;
        }
        if (depth != 0) return "has square brackets that do not pair up, or that sit inside one another.";
        string all = string.Join(", ", Placeholders.Select(p => "{" + p + "}"));
        foreach (Match m in AnyBraces.Matches(text))
            if (!Placeholders.Contains(m.Groups[1].Value))
                return "uses " + m.Value + ", which is not a placeholder. The placeholders are " + all + ".";
        return null;
    }

    /// <summary>
    /// Puts the values into the wording. A part in [square brackets] is dropped when any placeholder inside it is blank.
    /// With blankLines, a blank {place} or {date} outside brackets becomes a line to write on.
    /// </summary>
    public static string Fill(string template, IReadOnlyDictionary<string, string> values, bool blankLines)
    {
        string kept = Optional.Replace(template, m =>
        {
            string inner = m.Groups[1].Value;
            foreach (Match slot in Slot.Matches(inner))
                if (!values.TryGetValue(slot.Groups[1].Value, out var inside) || inside.Length == 0) return "";
            return inner;
        });
        return Slot.Replace(kept, m =>
        {
            string key = m.Groups[1].Value;
            if (!values.TryGetValue(key, out var value)) return m.Value;
            return value.Length == 0 && blankLines && (key == "place" || key == "date") ? BlankLine : value;
        });
    }

    /// <summary>The rows of a Wording sheet: the heading row, one row per part, then the notes.</summary>
    public List<IReadOnlyList<object?>> SheetRows()
    {
        var rows = new List<IReadOnlyList<object?>> { new object?[] { HeaderKey, "Wording", "What it is" } };
        foreach (var p in Parts) rows.Add(new object?[] { p.Key, _text[p.Key], p.Help });
        rows.Add(new object?[] { "", "", "" });
        foreach (var note in SheetNotes) rows.Add(new object?[] { "", "", note });
        return rows;
    }

    /// <summary>
    /// Reads a Wording sheet into this wording. A name that is not a part goes to warnings; wording that cannot be
    /// used goes to problems and is left out, so the built-in wording stands for that part.
    /// </summary>
    public void ReadSheet(List<List<object?>> rows, string where, List<string> problems, List<string> warnings)
    {
        foreach (var row in rows)
        {
            string key = row.Count > 0 ? Text.S(row[0]) : "", text = row.Count > 1 ? Text.S(row[1]) : "";
            if (key.Length == 0 || text.Length == 0 || key.Equals(HeaderKey, StringComparison.OrdinalIgnoreCase)) continue;
            if (!IsKey(key)) { warnings.Add($"{where}: '{key}' is not a part of the wording this program knows, so it was ignored. Check the spelling in the first column."); continue; }
            string? problem = Problem(text);
            if (problem != null) problems.Add($"{where}: '{key}' {problem}");
            else Set(key, text);
        }
    }
}
