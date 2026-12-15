using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace AnnexureTools.Tests;

/// <summary>
/// Reads a built program file for what was packed into it, and holds that against the table of packages in THIRD-PARTY-NOTICES.md.
///
/// The program file is one file that holds the program's own code, every library it uses, and .NET itself. The notices name each of
/// those that is someone else's, with its version. This shows that they name what is really there: that the file holds no package the
/// table leaves out, none at another version, and no library that came from somewhere else.
///
/// .NET itself is the one thing the notices name without a patch number ('10.0'): each build takes in the fixes to .NET 10 that are
/// current when it is made, so the patch number differs from one release to the next. Its libraries and the part of it that starts the
/// program must still be .NET 10.0, a finished release, and of one version with each other. Every other package is held to its whole version.
///
/// Three things in the file are read. The build's own record of the packages it used (the file ending '.deps.json'), which gives
/// each package's name and version and the libraries that came from it. Each library, for the version written into it, so that the
/// record is not simply believed. And the part of the file that is not packed at all: the part of .NET that starts the program, which
/// states its own version in its messages.
/// </summary>
public static class ProgramFile
{
    /// <summary>One file packed into the program file.</summary>
    public sealed record Packed(string Name, byte[] Bytes);

    /// <summary>A program file taken apart: the part that starts it, and the files packed after that.</summary>
    public sealed record Contents(byte[] Host, IReadOnlyList<Packed> Files);

    /// <summary>The package the part of .NET that starts the program comes from. It is in no record inside the file, so it is read for itself.</summary>
    public const string HostPackage = "Microsoft.NETCore.App.Host.win-x64";

    /// <summary>True for the two packages that are .NET itself: its libraries, and the part of it that starts the program.</summary>
    public static bool IsDotNetItself(string package) => package == HostPackage || package.StartsWith("Microsoft.NETCore.App.Runtime.", StringComparison.Ordinal);

    /// <summary>
    /// True if a package at this version is what the notices name. For every package but .NET itself that is the same version, to the letter.
    /// .NET itself may be named by its first two numbers alone, and is then any finished release that begins with them.
    /// </summary>
    public static bool Agrees(string package, string named, string held) =>
        named == held || (IsDotNetItself(package) && Regex.IsMatch(named, @"^\d+\.\d+$") && Regex.IsMatch(held, "^" + Regex.Escape(named) + @"\.\d+$"));

    /// <summary>The heading in the notices that the table of packages follows.</summary>
    public const string Heading = "## What the program file holds";

    /// <summary>The mark .NET puts in a program file that has files packed into it. The eight bytes before it say where the list of those files is.</summary>
    public static readonly byte[] Mark =
    {
        0x8b, 0x12, 0x02, 0xb9, 0x6a, 0x61, 0x20, 0x38, 0x72, 0x7b, 0x93, 0x02, 0x14, 0xd7, 0xa0, 0x32,
        0x13, 0xf5, 0xb9, 0xe6, 0xef, 0xae, 0x33, 0x18, 0xee, 0x3b, 0x2d, 0xce, 0x24, 0xb3, 0x6a, 0xae,
    };

    /// <summary>Takes a program file apart. Says why not if it is not a .NET program with its files packed into it.</summary>
    public static Contents Read(byte[] data)
    {
        int mark = data.AsSpan().IndexOf(Mark);
        if (mark < 8 || data.AsSpan(mark + 1).IndexOf(Mark) >= 0) throw new ToolException("This is not a .NET program with its files packed into it: the mark of one was not found exactly once.");
        long listAt = BitConverter.ToInt64(data, mark - 8);
        if (listAt <= 0 || listAt > data.Length - 12) throw new ToolException("The program file does not say where its list of packed files is.");
        try
        {
            using var reader = new BinaryReader(new MemoryStream(data, false), Encoding.UTF8);
            reader.BaseStream.Position = listAt;
            uint format = reader.ReadUInt32();
            reader.ReadUInt32();
            int count = reader.ReadInt32();
            reader.ReadString();
            if (format >= 2) reader.BaseStream.Position += 40;      // where two of the files are, and a set of flags
            if (count < 0 || count > 100_000) throw new ToolException("The program file's list of packed files cannot be read.");
            var files = new List<Packed>();
            long first = data.Length;
            for (int i = 0; i < count; i++)
            {
                long at = reader.ReadInt64(), size = reader.ReadInt64(), squeezed = format >= 6 ? reader.ReadInt64() : 0;
                reader.ReadByte();
                string name = reader.ReadString();
                long held = squeezed > 0 ? squeezed : size;
                if (at <= 0 || size < 0 || held > data.Length - at) throw new ToolException($"The program file's list of packed files gives no good place for {name}.");
                byte[] bytes;
                if (squeezed > 0)
                {
                    using var unpacked = new MemoryStream();
                    using (var deflate = new DeflateStream(new MemoryStream(data, (int)at, (int)squeezed, false), CompressionMode.Decompress)) deflate.CopyTo(unpacked);
                    bytes = unpacked.ToArray();
                }
                else bytes = data.AsSpan((int)at, (int)size).ToArray();
                files.Add(new Packed(name, bytes));
                first = Math.Min(first, at);
            }
            return new Contents(data.AsSpan(0, (int)first).ToArray(), files);
        }
        catch (Exception e) when (e is EndOfStreamException or IOException or InvalidDataException or ArgumentException)
        {
            throw new ToolException("The program file's list of packed files cannot be read: " + e.Message);
        }
    }

    /// <summary>The file version written into a library, and whether the file is .NET code at all.</summary>
    public static (bool IsDotNetCode, string? FileVersion) Says(byte[] library)
    {
        try
        {
            using var pe = new PEReader(new MemoryStream(library, false));
            if (!pe.HasMetadata) return (false, null);
            var md = pe.GetMetadataReader();
            if (!md.IsAssembly) return (false, null);
            foreach (var handle in md.GetAssemblyDefinition().GetCustomAttributes())
            {
                var attribute = md.GetCustomAttribute(handle);
                string name, space;
                if (attribute.Constructor.Kind == HandleKind.MemberReference)
                {
                    var parent = md.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
                    if (parent.Kind != HandleKind.TypeReference) continue;
                    var type = md.GetTypeReference((TypeReferenceHandle)parent);
                    (name, space) = (md.GetString(type.Name), md.GetString(type.Namespace));
                }
                else if (attribute.Constructor.Kind == HandleKind.MethodDefinition)
                {
                    // The library that defines the attribute itself (.NET's own first library) uses its own definition of it.
                    var type = md.GetTypeDefinition(md.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType());
                    (name, space) = (md.GetString(type.Name), md.GetString(type.Namespace));
                }
                else continue;
                if (name != "AssemblyFileVersionAttribute" || space != "System.Reflection") continue;
                var value = md.GetBlobReader(attribute.Value);
                if (value.ReadUInt16() != 1) continue;
                return (true, value.ReadSerializedString());
            }
            return (true, null);
        }
        catch (BadImageFormatException) { return (false, null); }
    }

    /// <summary>The packages the notices name, with the version of each: the rows of the table under <see cref="Heading"/>.</summary>
    public static IReadOnlyList<(string Package, string Version)> Named(string notices)
    {
        var rows = new List<(string, string)>();
        string[] lines = notices.Replace("\r\n", "\n").Split('\n');
        int at = Array.FindIndex(lines, l => l.Trim() == Heading);
        if (at < 0) return rows;
        bool inTable = false;
        for (int i = at + 1; i < lines.Length; i++)
        {
            string line = lines[i].Trim();
            if (line.StartsWith("## ")) break;
            if (!line.StartsWith('|')) { if (inTable) break; continue; }
            inTable = true;
            string[] cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
            if (cells.Length < 2 || cells[0].Trim('-', ':', ' ').Length == 0) continue;      // the ruled line under the headings
            var name = Regex.Match(cells[0], "^`([^`]+)`$");
            if (!name.Success) continue;                                                       // the headings themselves
            rows.Add((name.Groups[1].Value, cells[1]));
        }
        return rows;
    }

    /// <summary>The version the part of .NET that starts the program gives of itself, wherever it gives one. A sound program file gives one version only.</summary>
    public static IReadOnlyList<string> HostVersions(byte[] host)
    {
        // Its messages are held two bytes to a letter. One of them is its version followed by the commit it was built from.
        string text = Encoding.Unicode.GetString(host, 0, host.Length & ~1) + "\n" + Encoding.Unicode.GetString(host, 1, (host.Length - 1) & ~1);
        return Regex.Matches(text, @"(?<![0-9.])(\d+\.\d+\.\d+) @Commit: [0-9a-f]{40}").Select(m => m.Groups[1].Value).Distinct().OrderBy(v => v, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Every way in which the program file and the notices disagree, in plain words. Empty if they agree: each package in the file is in
    /// the table at the version it is there at, the table names none that is not there, each library in the file is one the build's
    /// record lists at the version the record gives, and the part that starts the program is of the version the table gives for it.
    /// </summary>
    public static IReadOnlyList<string> NotAsNoticed(Contents program, string notices)
    {
        var wrong = new List<string>();
        var table = Named(notices);
        if (table.Count == 0) return new[] { $"The notices have no table of packages under the heading '{Heading}'." };
        foreach (var twice in table.GroupBy(r => r.Package).Where(g => g.Count() > 1)) wrong.Add($"The notices name {twice.Key} more than once.");

        var records = program.Files.Where(f => f.Name.EndsWith(".deps.json", StringComparison.OrdinalIgnoreCase)).ToList();
        if (records.Count != 1) return new[] { $"The program file holds {records.Count} records of the packages it was built from, where there should be one." };

        // What the build's own record says: each package with its version, and each library with the package it came from.
        var packages = new List<(string Name, string Version)>();
        var libraries = new Dictionary<string, (string From, bool Ours, string? FileVersion)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var record = JsonDocument.Parse(records[0].Bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble) ? records[0].Bytes.AsMemory(3) : records[0].Bytes.AsMemory());
            var kinds = new Dictionary<string, string>();
            foreach (var library in record.RootElement.GetProperty("libraries").EnumerateObject())
            {
                string kind = library.Value.GetProperty("type").GetString() ?? "";
                kinds[library.Name] = kind;
                if (kind is "project" or "reference") continue;
                int slash = library.Name.LastIndexOf('/');
                string name = library.Name[..slash], version = library.Name[(slash + 1)..];
                if (kind == "runtimepack" && name.StartsWith("runtimepack.")) name = name["runtimepack.".Length..];
                else if (kind != "package") { wrong.Add($"The program file's record holds {library.Name}, of a kind this check does not know ('{kind}')."); continue; }
                packages.Add((name, version));
            }
            foreach (var target in record.RootElement.GetProperty("targets").EnumerateObject())
                foreach (var library in target.Value.EnumerateObject())
                    foreach (string group in new[] { "runtime", "native" })
                    {
                        if (!library.Value.TryGetProperty(group, out var files)) continue;
                        bool ours = kinds.TryGetValue(library.Name, out string? kind) && kind is "project" or "reference";
                        foreach (var file in files.EnumerateObject())
                        {
                            string name = file.Name[(file.Name.LastIndexOf('/') + 1)..];
                            string? version = file.Value.ValueKind == JsonValueKind.Object && file.Value.TryGetProperty("fileVersion", out var v) ? v.GetString() : null;
                            if (libraries.TryGetValue(name, out var already) && already.Ours && ours) continue;     // the program's own library is listed twice
                            if (libraries.ContainsKey(name)) wrong.Add($"The program file's record lists {name} twice, from {libraries[name].From} and from {library.Name}.");
                            libraries[name] = (library.Name, ours, version);
                        }
                    }
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or ArgumentOutOfRangeException)
        {
            return new[] { "The program file's record of the packages it was built from cannot be read: " + e.Message };
        }

        // The packages, both ways about.
        foreach (var (name, version) in packages)
        {
            var named = table.Where(r => r.Package == name).Select(r => r.Version).ToList();
            if (named.Count == 0) wrong.Add($"The program file holds {name} {version}, and the notices do not name {name}.");
            else if (!named.Any(n => Agrees(name, n, version))) wrong.Add($"The program file holds {name} {version}, and the notices name {name} {named[0]}.");
        }
        foreach (var (name, version) in table)
            if (name != HostPackage && !packages.Any(p => p.Name == name))
                wrong.Add($"The notices name {name} {version}, and the program file does not hold {name}.");

        // The libraries: each is one the record lists, and says of itself what the record says of it.
        var packed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in program.Files)
        {
            if (file.Name.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;      // the record itself, and the program's settings
            string name = file.Name[(file.Name.LastIndexOf('/') + 1)..];
            packed.Add(name);
            if (!libraries.TryGetValue(name, out var listed)) { wrong.Add($"The program file holds {file.Name}, and its record of what was built into it does not list that file."); continue; }
            if (listed.Ours) continue;
            var says = Says(file.Bytes);
            if (!says.IsDotNetCode) wrong.Add($"The program file holds {file.Name} (from {listed.From}), which is not .NET code, so its version cannot be read.");
            else if (listed.FileVersion == null || says.FileVersion != listed.FileVersion)
                wrong.Add($"The program file holds {file.Name} with the file version {says.FileVersion ?? "(none)"} written into it, and its record (from {listed.From}) gives {listed.FileVersion ?? "(none)"}.");
        }
        foreach (var (name, listed) in libraries)
            if (!packed.Contains(name)) wrong.Add($"The program file's record lists {name} (from {listed.From}), and the file is not in the program file.");

        // The part that starts the program. It comes from a package of its own, which must be the same version as .NET's libraries.
        var host = HostVersions(program.Host);
        var hostNamed = table.Where(r => r.Package == HostPackage).Select(r => r.Version).ToList();
        var runtime = packages.Where(p => p.Name.StartsWith("Microsoft.NETCore.App.Runtime.")).Select(p => p.Version).ToList();
        if (host.Count != 1) wrong.Add(host.Count == 0 ? "The part of .NET that starts the program does not give its version where this check looks for it." : $"The part of .NET that starts the program gives more than one version: {string.Join(", ", host)}.");
        else
        {
            if (hostNamed.Count == 0) wrong.Add($"The part of .NET that starts the program is {host[0]}, and the notices do not name {HostPackage}.");
            else if (!Agrees(HostPackage, hostNamed[0], host[0])) wrong.Add($"The part of .NET that starts the program is {host[0]}, and the notices name {HostPackage} {hostNamed[0]}.");
            if (runtime.Count != 1) wrong.Add($"The program file's record holds {runtime.Count} packages of .NET's own libraries, where there should be one.");
            else if (runtime[0] != host[0]) wrong.Add($"The part of .NET that starts the program is {host[0]}, and .NET's libraries in the program file are {runtime[0]}.");
        }
        return wrong;
    }

    /// <summary>The packages the notices name, each with its version, in one line.</summary>
    public static string Summary(string notices) => string.Join(", ", Named(notices).Select(r => $"{r.Package} {r.Version}"));
}
