using System.Text;

namespace AnnexureTools;

/// <summary>
/// The rich text an Outlook message keeps its formatted body in. Outlook stores it compressed, and when the email
/// arrived as HTML, wraps the original HTML inside it. This unpacks the first and recovers the second. Written
/// for this program from the published descriptions of both, using nothing outside .NET.
/// </summary>
public static class Rtf
{
    // What the compression assumes has already been written, so that the common opening of a rich-text body costs nothing.
    const string Primer = "{\\rtf1\\ansi\\mac\\deff0\\deftab720{\\fonttbl;}{\\f0\\fnil \\froman \\fswiss \\fmodern \\fscript \\fdecor MS Sans SerifSymbolArialTimes New RomanCourier"
        + "{\\colortbl\\red0\\green0\\blue0\r\n\\par \\pard\\plain\\f0\\fs20\\b\\i\\u\\tab\\tx";

    /// <summary>Unpacks a compressed rich-text body. Throws ToolException if it is not one, or is damaged.</summary>
    public static byte[] Decompress(byte[] packed)
    {
        if (packed.Length < 16) throw new ToolException("the formatted body is cut short");
        uint packedSize = BitConverter.ToUInt32(packed, 0), rawSize = BitConverter.ToUInt32(packed, 4), kind = BitConverter.ToUInt32(packed, 8);
        if (rawSize > 256 * 1024 * 1024) throw new ToolException("the formatted body claims an impossible size");
        if (kind == 0x414C454D)                                            // 'MELA': not compressed
            return packed.AsSpan(16, (int)Math.Min(rawSize, (uint)packed.Length - 16)).ToArray();
        if (kind != 0x75465A4C) throw new ToolException("the formatted body is not packed in a way this program knows");      // 'LZFu'
        int end = (int)Math.Min((long)packedSize + 4, packed.Length);
        var window = new byte[4096];
        int write = Encoding.ASCII.GetBytes(Primer, 0, Primer.Length, window, 0);
        var raw = new MemoryStream();
        for (int at = 16; at < end;)
        {
            int control = packed[at++];
            for (int bit = 0; bit < 8 && at < end; bit++)
            {
                if ((control >> bit & 1) == 0)
                {
                    raw.WriteByte(window[write] = packed[at++]);
                    write = (write + 1) % 4096;
                    continue;
                }
                if (at + 1 >= end) return Finish(raw, rawSize);
                int offset = packed[at] << 4 | packed[at + 1] >> 4, length = (packed[at + 1] & 15) + 2;
                at += 2;
                if (offset == write) return Finish(raw, rawSize);          // a reference to the place being written marks the end
                for (int i = 0; i < length; i++)
                {
                    raw.WriteByte(window[write] = window[(offset + i) % 4096]);
                    write = (write + 1) % 4096;
                }
            }
        }
        return Finish(raw, rawSize);
    }

    static byte[] Finish(MemoryStream raw, uint rawSize)
    {
        if (raw.Length > rawSize) raw.SetLength(rawSize);
        return raw.ToArray();
    }

    /// <summary>The HTML that Outlook wrapped inside a rich-text body, or null if the body does not hold any.</summary>
    /// <summary>How deep the groups of a rich-text body may lie one inside another. Real bodies go a few dozen deep; the reader keeps a list, and does not call itself, so depth costs little.</summary>
    public const int MostNesting = 100_000;

    /// <summary>The HTML wrapped inside the rich text, or null if there is none. Throws ToolException where the body is nested beyond <see cref="MostNesting"/>: it is never cut short without a word.</summary>
    public static string? ToHtml(byte[] rtf) => new Reader(rtf, html: true).Run();

    /// <summary>The words of a rich-text body, without their formatting.</summary>
    public static string ToText(byte[] rtf) => new Reader(rtf, html: false).Run() ?? "";

    /// <summary>The words of a rich-text body, and whether it holds anything that is not words and that a reader of the email is shown.</summary>
    /// <param name="notWords">True where the body holds a picture, a drawing, an object, or the place of one. None of those is drawn, so a body that holds one and no words is not an empty body.</param>
    public static string ToText(byte[] rtf, out bool notWords)
    {
        var reader = new Reader(rtf, html: false);
        string words = reader.Run() ?? "";
        notWords = reader.NotWords;
        return words;
    }

    static readonly HashSet<string> NotShown = new(StringComparer.Ordinal)
    {
        "fonttbl", "colortbl", "stylesheet", "info", "pict", "object", "objdata", "datastore", "themedata", "colorschememapping", "latentstyles", "listtable",
        "listoverridetable", "rsidtbl", "generator", "xmlnstbl", "header", "footer", "headerl", "headerr", "headerf", "footerl", "footerr", "footerf", "footnote",
        "filetbl", "revtbl", "pgptbl", "mmathPr", "fldinst", "bkmkstart", "bkmkend", "nonshppict",
    };

    struct State
    {
        public bool Skip, InTag, Suppressed;
        public int CodePage, UnicodeSkip, Font;
    }

    sealed class Reader
    {
        readonly byte[] _rtf;
        readonly bool _html;
        readonly StringBuilder _out = new();
        readonly List<byte> _pending = new();
        readonly Dictionary<int, int> _fontPages = new();
        int _pendingPage, _defaultPage = 1252, _toSkip;
        bool _fromHtml, _inFontTable;
        int _fontTableDepth;
        /// <summary>True once a picture, a drawing, an object, or the place of an object has been met.</summary>
        public bool NotWords;

        public Reader(byte[] rtf, bool html) { _rtf = rtf; _html = html; }

        public string? Run()
        {
            Charsets.Find("windows-1252");                                  // makes the code pages that come with .NET available
            var stack = new Stack<State>();
            var state = new State { CodePage = 0, UnicodeSkip = 1 };
            bool starred = false, groupStart = false;
            int i = 0, n = _rtf.Length;
            while (i < n)
            {
                byte b = _rtf[i];
                if (b == '{')
                {
                    if (stack.Count >= MostNesting) throw new ToolException("the email's rich-text body is nested more deeply than this program reads");
                    Flush(); stack.Push(state); groupStart = true; starred = false; _toSkip = 0; i++;
                    continue;
                }
                if (b == '}')
                {
                    Flush();
                    if (_inFontTable && stack.Count <= _fontTableDepth) _inFontTable = false;
                    if (stack.Count > 0) state = stack.Pop();
                    groupStart = false; _toSkip = 0; i++;
                    continue;
                }
                if (b is (byte)'\r' or (byte)'\n' or 0) { i++; continue; }
                if (b != '\\') { Byte(b, ref state); groupStart = false; i++; continue; }
                if (++i >= n) break;
                byte c = _rtf[i];
                if (c == '\'')
                {
                    if (i + 2 < n && Hex(_rtf[i + 1]) >= 0 && Hex(_rtf[i + 2]) >= 0) Byte((byte)(Hex(_rtf[i + 1]) << 4 | Hex(_rtf[i + 2])), ref state);
                    i += 3; groupStart = false;
                    continue;
                }
                if (!IsLetter(c))
                {
                    i++;
                    if (c == '*') { starred = true; continue; }
                    groupStart = false;
                    switch ((char)c)
                    {
                        case '{': case '}': case '\\': Byte(c, ref state); break;
                        case '~': Text("\u00A0", ref state); break;
                        case '_': Text("-", ref state); break;
                        case '\r': case '\n': Text("\r\n", ref state); break;
                    }
                    continue;
                }
                int wordStart = i;
                while (i < n && IsLetter(_rtf[i])) i++;
                string word = Encoding.ASCII.GetString(_rtf, wordStart, i - wordStart);
                int? value = null;
                int numberStart = i;
                if (i < n && _rtf[i] == '-') i++;
                while (i < n && _rtf[i] is >= (byte)'0' and <= (byte)'9' && i - numberStart < 11) i++;
                if (i > numberStart && int.TryParse(Encoding.ASCII.GetString(_rtf, numberStart, i - numberStart), out int parsed)) value = parsed; else i = numberStart;
                if (i < n && _rtf[i] == ' ') i++;

                // The first word of a group says what the group is for.
                if (groupStart)
                {
                    if (word == "htmltag" && starred) { state.InTag = true; state.Skip = !_html; }
                    else if (starred || NotShown.Contains(word)) state.Skip = true;
                    if (word == "fonttbl") { _inFontTable = true; _fontTableDepth = stack.Count; }
                }
                groupStart = false; starred = false;

                switch (word)
                {
                    // A picture, an object and the place of one, a drawing of the newer kind and of the older. Their words, if they have any, are not read.
                    case "pict": case "object": case "objattph": case "shp": case "do": NotWords = true; break;
                    case "fromhtml": _fromHtml = value != 0; break;
                    case "ansicpg": if (value is int page) _defaultPage = page; break;
                    case "uc": state.UnicodeSkip = Math.Clamp(value ?? 1, 0, 16); break;
                    case "u":
                        Flush();
                        if (value is int code) Text(((char)(code < 0 ? code + 65536 : code)).ToString(), ref state);
                        _toSkip = state.UnicodeSkip;
                        break;
                    case "f":
                        if (_inFontTable) state.Font = value ?? 0;
                        else if (value is int font) state.CodePage = _fontPages.GetValueOrDefault(font);
                        break;
                    case "fcharset":
                        if (_inFontTable && value is int set && PageOf(set) is int p) _fontPages[state.Font] = p;
                        break;
                    case "htmlrtf": state.Suppressed = value != 0; break;
                    case "par": case "line": Text("\r\n", ref state); break;
                    case "tab": Text("\t", ref state); break;
                    case "lquote": Text("\u2018", ref state); break;
                    case "rquote": Text("\u2019", ref state); break;
                    case "ldblquote": Text("\u201C", ref state); break;
                    case "rdblquote": Text("\u201D", ref state); break;
                    case "bullet": Text("\u2022", ref state); break;
                    case "endash": Text("\u2013", ref state); break;
                    case "emdash": Text("\u2014", ref state); break;
                    case "bin":
                        if (value is int bytes && bytes > 0) i = (int)Math.Min((long)i + bytes, n);       // raw bytes, never text
                        break;
                }
            }
            Flush();
            if (_html && !_fromHtml) return null;
            return _out.ToString();
        }

        bool Shown(in State state) => !state.Skip && (_html ? state.InTag || !state.Suppressed : !state.InTag);

        void Byte(byte b, ref State state)
        {
            if (_toSkip > 0) { _toSkip--; return; }
            if (!Shown(state)) return;
            int page = state.CodePage != 0 ? state.CodePage : _defaultPage;
            if (page != _pendingPage) Flush();
            _pendingPage = page;
            _pending.Add(b);
        }

        void Text(string text, ref State state)
        {
            Flush();
            if (Shown(state)) _out.Append(text);
        }

        void Flush()
        {
            if (_pending.Count == 0) return;
            Encoding? encoding = null;
            try { encoding = Encoding.GetEncoding(_pendingPage); } catch (Exception e) when (e is ArgumentException || e is NotSupportedException) { }
            _out.Append((encoding ?? Charsets.Find("windows-1252")!).GetString(_pending.ToArray()));
            _pending.Clear();
        }

        static int? PageOf(int charset) => charset switch
        {
            0 => 1252, 128 => 932, 129 => 949, 130 => 1361, 134 => 936, 136 => 950, 161 => 1253, 162 => 1254, 163 => 1258, 177 => 1255, 178 => 1256,
            186 => 1257, 204 => 1251, 222 => 874, 238 => 1250, 77 => 10000,
            _ => null,
        };

        static bool IsLetter(byte b) => b is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z';
        static int Hex(byte b) => b switch { >= (byte)'0' and <= (byte)'9' => b - '0', >= (byte)'a' and <= (byte)'f' => b - 'a' + 10, >= (byte)'A' and <= (byte)'F' => b - 'A' + 10, _ => -1 };
    }
}
