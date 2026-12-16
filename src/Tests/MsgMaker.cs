using System.Text;

namespace AnnexureTools.Tests;

/// <summary>
/// Makes invented Outlook messages (.msg) for the tests, laid out as Outlook lays them out. Only the tests use
/// it. Everything put into one is invented.
/// </summary>
public sealed class MsgMaker
{
    /// <summary>False: text is kept one byte to a letter in CodePage, as older messages are.</summary>
    public bool Unicode = true;
    public int CodePage = 1252;

    readonly List<(int Id, int Type, long Value)> _table = new();
    readonly List<CfbEntry> _children = new();
    int _recipients, _attachments;

    public MsgMaker Text(int id, string value)
    {
        byte[] data = Unicode ? Encoding.Unicode.GetBytes(value) : Charsets.Find("cp" + CodePage)!.GetBytes(value);
        _children.Add(CfbEntry.Stream($"__substg1.0_{id:X4}{(Unicode ? "001F" : "001E")}", data));
        _table.Add((id, Unicode ? 0x001F : 0x001E, data.Length + (Unicode ? 2 : 1)));
        return this;
    }

    public MsgMaker Bytes(int id, byte[] value)
    {
        _children.Add(CfbEntry.Stream($"__substg1.0_{id:X4}0102", value));
        _table.Add((id, 0x0102, value.Length));
        return this;
    }

    public MsgMaker Number(int id, int value) { _table.Add((id, 0x0003, (uint)value)); return this; }
    public MsgMaker Flag(int id, bool value) { _table.Add((id, 0x000B, value ? 1 : 0)); return this; }
    public MsgMaker Time(int id, DateTimeOffset value) { _table.Add((id, 0x0040, value.UtcDateTime.ToFileTimeUtc())); return this; }

    /// <param name="kind">1: To. 2: Cc. 3: Bcc.</param>
    /// <param name="smtp">Null: a person inside an organisation's own mail system, who has no email address in the file.</param>
    public MsgMaker Recipient(int kind, string name, string? smtp)
    {
        var r = new MsgMaker { Unicode = Unicode, CodePage = CodePage }.Number(0x0C15, kind).Text(0x3001, name);
        if (smtp != null) r.Text(0x3002, "SMTP").Text(0x3003, smtp).Text(0x39FE, smtp);
        else r.Text(0x3002, "EX").Text(0x3003, "/o=Example Organisation/ou=Exchange Administrative Group/cn=Recipients/cn=" + name.Replace(" ", ""));
        _children.Add(r.Storage($"__recip_version1.0_#{_recipients++:X8}", 8));
        return this;
    }

    public MsgMaker Attachment(string name, byte[] data, string type = "", string? contentId = null, bool hidden = false)
    {
        var a = new MsgMaker { Unicode = Unicode, CodePage = CodePage }.Number(0x3705, 1).Bytes(0x3701, data).Text(0x3707, name).Text(0x3704, "SHORT~1.DAT");
        if (type.Length > 0) a.Text(0x370E, type);
        if (contentId != null) a.Text(0x3712, contentId);
        if (hidden) a.Flag(0x7FFE, true);
        _children.Add(a.Storage($"__attach_version1.0_#{_attachments++:X8}", 8));
        return this;
    }

    /// <summary>An email attached to this one: kept inside it, as Outlook keeps it, not as a file.</summary>
    public MsgMaker AttachedMessage(string displayName, MsgMaker message)
    {
        var a = new MsgMaker { Unicode = Unicode, CodePage = CodePage }.Number(0x3705, 5).Text(0x3001, displayName);
        a._children.Add(message.Storage("__substg1.0_3701000D", 24));
        a._table.Add((0x3701, 0x000D, 0xFFFFFFFF));
        _children.Add(a.Storage($"__attach_version1.0_#{_attachments++:X8}", 8));
        return this;
    }

    /// <summary>An object that another program placed in the email (a sheet of figures, a drawing): kept inside it as that program keeps it, not as a file.</summary>
    public MsgMaker PlacedObject(string name)
    {
        var a = new MsgMaker { Unicode = Unicode, CodePage = CodePage }.Number(0x3705, 6).Text(0x3707, name);
        a._children.Add(CfbEntry.Storage("__substg1.0_3701000D", CfbEntry.Stream("CONTENTS", new byte[] { 1, 2, 3, 4 })));
        a._table.Add((0x3701, 0x000D, 0xFFFFFFFF));
        _children.Add(a.Storage($"__attach_version1.0_#{_attachments++:X8}", 8));
        return this;
    }

    /// <summary>An attachment the email only points to, at a place on a disk.</summary>
    public MsgMaker LinkedAttachment(string name, string path)
    {
        var a = new MsgMaker { Unicode = Unicode, CodePage = CodePage }.Number(0x3705, 2).Text(0x3707, name).Text(0x370D, path);
        _children.Add(a.Storage($"__attach_version1.0_#{_attachments++:X8}", 8));
        return this;
    }

    public MsgMaker Add(CfbEntry child) { _children.Add(child); return this; }

    public byte[] Build() => CompoundFileWriter.Write(Storage("Root Entry", 32));

    CfbEntry Storage(string name, int headerLength)
    {
        var table = new MemoryStream();
        var header = new byte[headerLength];
        if (headerLength >= 24)
        {
            BitConverter.TryWriteBytes(header.AsSpan(8), _recipients); BitConverter.TryWriteBytes(header.AsSpan(12), _attachments);
            BitConverter.TryWriteBytes(header.AsSpan(16), _recipients); BitConverter.TryWriteBytes(header.AsSpan(20), _attachments);
        }
        table.Write(header);
        foreach (var (id, type, value) in _table)
        {
            table.Write(BitConverter.GetBytes((ushort)type)); table.Write(BitConverter.GetBytes((ushort)id));
            table.Write(BitConverter.GetBytes(6)); table.Write(BitConverter.GetBytes(value));
        }
        var storage = CfbEntry.Storage(name, _children.ToArray());
        storage.Children.Add(CfbEntry.Stream("__properties_version1.0", table.ToArray()));
        return storage;
    }

    /// <summary>Packs rich text the way Outlook does, reusing earlier text wherever it repeats.</summary>
    public static byte[] CompressRtf(byte[] raw)
    {
        const string primer = "{\\rtf1\\ansi\\mac\\deff0\\deftab720{\\fonttbl;}{\\f0\\fnil \\froman \\fswiss \\fmodern \\fscript \\fdecor MS Sans SerifSymbolArialTimes New RomanCourier"
            + "{\\colortbl\\red0\\green0\\blue0\r\n\\par \\pard\\plain\\f0\\fs20\\b\\i\\u\\tab\\tx";
        var window = new byte[4096];
        int write = Encoding.ASCII.GetBytes(primer, 0, primer.Length, window, 0);
        var tokens = new List<byte[]>();
        var isReference = new List<bool>();
        for (int at = 0; at < raw.Length;)
        {
            int best = 0, bestAt = 0;
            for (int start = 0; start < 4096 && best < 17; start++)
            {
                if (start == write) continue;
                int length = 0;
                // The text being written can itself be read back as it goes: a place already written in this run holds the new text.
                byte Held(int k) { int place = (start + k) % 4096, ahead = (place - write + 4096) % 4096; return ahead < k ? raw[at + ahead] : window[place]; }
                while (length < 17 && at + length < raw.Length && Held(length) == raw[at + length]) length++;
                if (length > best) { best = length; bestAt = start; }
            }
            if (best >= 2)
            {
                tokens.Add(new[] { (byte)(bestAt >> 4), (byte)((bestAt & 15) << 4 | (best - 2)) });
                isReference.Add(true);
            }
            else { best = 1; tokens.Add(new[] { raw[at] }); isReference.Add(false); }
            for (int i = 0; i < best; i++) { window[write] = raw[at + i]; write = (write + 1) % 4096; }
            at += best;
        }
        tokens.Add(new[] { (byte)(write >> 4), (byte)((write & 15) << 4) });          // pointing at the place being written: the end
        isReference.Add(true);
        var body = new MemoryStream();
        for (int t = 0; t < tokens.Count; t += 8)
        {
            int control = 0;
            for (int bit = 0; bit < 8 && t + bit < tokens.Count; bit++) if (isReference[t + bit]) control |= 1 << bit;
            body.WriteByte((byte)control);
            for (int bit = 0; bit < 8 && t + bit < tokens.Count; bit++) body.Write(tokens[t + bit]);
        }
        var packed = new MemoryStream();
        packed.Write(BitConverter.GetBytes((uint)(body.Length + 12))); packed.Write(BitConverter.GetBytes((uint)raw.Length));
        packed.Write(BitConverter.GetBytes(0x75465A4Cu)); packed.Write(BitConverter.GetBytes(0u));
        body.WriteTo(packed);
        return packed.ToArray();
    }
}
