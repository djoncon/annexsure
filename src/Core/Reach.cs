using System.Reflection;
using System.Reflection.Emit;

namespace AnnexureTools;

/// <summary>
/// Reads a built part of this program and lists what its code names outside itself. The tests and the self-test use it to hold the
/// program to what it says of itself: that it makes no network connection, reads no registry, and starts no program but File Explorer.
///
/// It reads the code as built, not as written. A name spelt another way in the source, or put on another line, or kept in a file the
/// tests do not read, is the same name once built, and is found here. Nothing that is read is run.
///
/// What it does not show: what a library the program is built from does inside itself, and what a name looked up while the program
/// runs would lead to. The ways of looking code up by name are themselves on the list of what is not allowed, for that reason.
/// </summary>
public static class Reach
{
    /// <summary>One thing the built code names.</summary>
    /// <param name="Type">The full name of the type named, or of the type that the member named belongs to.</param>
    /// <param name="Member">The member, with the kinds of thing it is given: 'Move(String, String)'. Empty where only the type is named.</param>
    /// <param name="In">The type of this program whose code names it. Code the compiler sets apart in a type of its own counts with the type it was written in.</param>
    public sealed record Use(string Type, string Member, string In);

    const string Unread = "(could not be read)", OutsideDotNet = "(a function outside .NET)", ThroughCom = "(a type of another program, reached through COM)", ThroughPointer = "(a call through a pointer)";

    static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!).ToDictionary(c => c.Value);

    const BindingFlags Everything = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;

    /// <summary>Every name in the code of every type of an assembly.</summary>
    public static List<Use> Of(Assembly assembly)
    {
        var uses = new List<Use>();
        Type?[] types;
        try { types = assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e)
        {
            types = e.Types;
            uses.Add(new Use(Unread, $"{e.Types.Count(t => t == null)} type(s) of {assembly.GetName().Name}", assembly.GetName().Name ?? ""));
        }
        foreach (var type in types) if (type != null) Read(type, uses);
        return uses;
    }

    /// <summary>Every name in the code of one type, and of the types set inside it.</summary>
    public static List<Use> Of(Type type)
    {
        var uses = new List<Use>();
        void Each(Type t) { Read(t, uses); foreach (var inner in t.GetNestedTypes(Everything)) Each(inner); }
        Each(type);
        return uses;
    }

    static void Read(Type type, List<Use> uses)
    {
        Type outermost = type;
        while (outermost.DeclaringType != null) outermost = outermost.DeclaringType;
        string owner = Name(outermost);
        void Mention(Type? named)
        {
            if (named == null) return;
            while (named.HasElementType) named = named.GetElementType()!;
            if (named.IsGenericParameter) return;
            if (named.IsConstructedGenericType) foreach (var given in named.GetGenericArguments()) Mention(given);
            uses.Add(new Use(Name(named), "", owner));
        }
        void Unreadable(string what, Exception e) => uses.Add(new Use(Unread, $"{what}: {e.GetType().Name}", owner));

        try
        {
            if (type.IsImport) uses.Add(new Use(ThroughCom, Name(type), owner));
            Mention(type.BaseType);
            foreach (var kept in type.GetInterfaces()) Mention(kept);
            foreach (var field in type.GetFields(Everything)) Mention(field.FieldType);
        }
        catch (Exception e) when (Expected(e)) { Unreadable(Name(type), e); }

        var typeGiven = type.IsGenericType ? type.GetGenericArguments() : null;
        foreach (var method in type.GetMethods(Everything).Cast<MethodBase>().Concat(type.GetConstructors(Everything)))
        {
            string where = $"{Name(type)}.{method.Name}";
            try
            {
                if ((method.Attributes & MethodAttributes.PinvokeImpl) != 0) uses.Add(new Use(OutsideDotNet, method.Name, owner));
                foreach (var taken in method.GetParameters()) Mention(taken.ParameterType);
                if (method is MethodInfo returning) Mention(returning.ReturnType);
                var body = method.GetMethodBody();
                if (body == null) continue;
                foreach (var local in body.LocalVariables) Mention(local.LocalType);
                foreach (var clause in body.ExceptionHandlingClauses) if (clause.Flags == ExceptionHandlingClauseOptions.Clause) Mention(clause.CatchType);
                byte[] code = body.GetILAsByteArray() ?? Array.Empty<byte>();
                var methodGiven = method.IsGenericMethod ? method.GetGenericArguments() : null;
                for (int at = 0; at < code.Length;)
                {
                    short value = code[at++];
                    if (value == 0xFE && at < code.Length) value = unchecked((short)(0xFE00 | code[at++]));
                    if (!Codes.TryGetValue(value, out var op)) { uses.Add(new Use(Unread, $"{where}: an instruction this reader does not know", owner)); break; }
                    switch (op.OperandType)
                    {
                        case OperandType.InlineNone: break;
                        case OperandType.ShortInlineBrTarget: case OperandType.ShortInlineI: case OperandType.ShortInlineVar: at += 1; break;
                        case OperandType.InlineVar: at += 2; break;
                        case OperandType.InlineI8: case OperandType.InlineR: at += 8; break;
                        case OperandType.InlineSwitch: at += 4 + 4 * BitConverter.ToInt32(code, at); break;
                        case OperandType.InlineSig: uses.Add(new Use(ThroughPointer, where, owner)); at += 4; break;
                        case OperandType.InlineMethod: case OperandType.InlineField: case OperandType.InlineType: case OperandType.InlineTok:
                            int token = BitConverter.ToInt32(code, at);
                            at += 4;
                            MemberInfo? named;
                            try { named = method.Module.ResolveMember(token, typeGiven, methodGiven); }
                            catch (Exception e) when (Expected(e)) { Unreadable($"{where}, token {token:X8}", e); break; }
                            switch (named)
                            {
                                case Type aType: Mention(aType); break;
                                case MethodBase called:
                                    Mention(called.DeclaringType);
                                    foreach (var taken in called.GetParameters()) Mention(taken.ParameterType);
                                    if (called is MethodInfo gives) Mention(gives.ReturnType);
                                    if (called.IsGenericMethod) foreach (var given in called.GetGenericArguments()) Mention(given);
                                    uses.Add(new Use(called.DeclaringType == null ? "" : Name(called.DeclaringType), $"{called.Name}({string.Join(", ", called.GetParameters().Select(p => p.ParameterType.Name))})", owner));
                                    break;
                                case FieldInfo held:
                                    Mention(held.DeclaringType);
                                    Mention(held.FieldType);
                                    uses.Add(new Use(held.DeclaringType == null ? "" : Name(held.DeclaringType), held.Name, owner));
                                    break;
                            }
                            break;
                        default: at += 4; break;       // a string, a branch, a number, a number with a point: four bytes each
                    }
                }
            }
            catch (Exception e) when (Expected(e)) { Unreadable(where, e); }
        }
    }

    /// <summary>The errors that reading built code can give where a part of it cannot be found or made sense of. Each is recorded as unread, and what is unread is not allowed.</summary>
    static bool Expected(Exception e) =>
        e is ArgumentException || e is BadImageFormatException || e is IOException || e is TypeLoadException || e is MissingMemberException || e is NotSupportedException || e is InvalidOperationException || e is IndexOutOfRangeException;

    static string Name(Type type)
    {
        if (type.IsConstructedGenericType) type = type.GetGenericTypeDefinition();
        return type.FullName ?? ((type.Namespace is { Length: > 0 } space ? space + "." : "") + type.Name);
    }

    /// <summary>What kind of forbidden thing a name is, in words for a report. Null for a name the program may use.</summary>
    public static string? Kind(Use use)
    {
        string type = use.Type, member = use.Member;
        bool In(string family) => type.StartsWith(family + ".", StringComparison.Ordinal);
        bool Called(params string[] names) => names.Any(n => member.StartsWith(n + "(", StringComparison.Ordinal));
        if (type == Unread) return "could not be read";
        if (type is OutsideDotNet or ThroughPointer) return "code outside .NET";
        if (type == ThroughCom) return "finding or loading code by its name";
        // The network: .NET's own types for it, and the ones Windows offers a Windows program.
        if (In("System.Net") || In("Windows.Networking") || In("Windows.Web")) return "the network";
        // The registry. The handles of files live beside it under a longer name, and are no part of it.
        if (In("Microsoft.Win32") && !In("Microsoft.Win32.SafeHandles")) return "the registry";
        // Starting a program: .NET's types for it, and the parts of Windows that start programs and open addresses and files.
        if (type.StartsWith("System.Diagnostics.Process", StringComparison.Ordinal) || In("Windows.System") || In("Windows.ApplicationModel")) return "starting a program";
        // Reaching outside .NET, or driving another program.
        if (type is "System.Runtime.InteropServices.Marshal" or "System.Runtime.InteropServices.NativeLibrary" || In("System.Runtime.InteropServices.ComTypes") || In("Microsoft.CSharp") || In("Microsoft.VisualBasic"))
            return "finding or loading code by its name";
        // Finding code by a name given as text, loading code, making code, or running what was so found. With any of these the lists above could be walked around.
        // Going through the types and methods that are there, as this reader does, is not among them: nothing is found by a name, and nothing found is run.
        if (type == "System.Type" && Called("GetType", "GetTypeFromProgID", "GetTypeFromCLSID", "InvokeMember", "GetMethod", "GetMember", "GetProperty", "GetField", "GetEvent", "GetNestedType")
            || type is "System.Reflection.Assembly" or "System.Reflection.Module" && Called("Load", "LoadFrom", "LoadFile", "UnsafeLoadFrom", "LoadWithPartialName", "GetType", "CreateInstance")
            || type is "System.RuntimeMethodHandle" && Called("GetFunctionPointer")
            || type is "System.Reflection.MethodBase" or "System.Reflection.MethodInfo" or "System.Reflection.ConstructorInfo" or "System.Reflection.PropertyInfo" && Called("Invoke", "CreateDelegate", "GetValue", "SetValue")
            || type == "System.Delegate" && Called("DynamicInvoke", "CreateDelegate")
            || type == "System.AppDomain" && Called("Load", "CreateInstance", "CreateInstanceAndUnwrap", "CreateInstanceFrom", "ExecuteAssembly", "ExecuteAssemblyByName", "GetAssemblies")
            || type is "System.Activator" or "System.Runtime.Loader.AssemblyLoadContext" or "System.Runtime.CompilerServices.RuntimeHelpers" && member.Length > 0 && !Called("InitializeArray", "CreateSpan", "IsReferenceOrContainsReferences", "GetSubArray", "EnsureSufficientExecutionStack", "GetHashCode", "Equals")
            || In("System.Reflection.Emit") && type is not ("System.Reflection.Emit.OpCodes" or "System.Reflection.Emit.OpCode" or "System.Reflection.Emit.OperandType")
            || In("System.Linq.Expressions") || In("System.CodeDom"))
            return "finding or loading code by its name";
        return null;
    }

    /// <summary>
    /// What of the names read is not allowed, each as a line for a report. A forbidden name is allowed only where it is listed: in the
    /// one type, by its exact name, the exact number of times. A listing that the code no longer bears out is an offence too, so that the
    /// list cannot come to allow more than the code does. Where a member of a type is allowed in a type, so is naming that type there.
    /// </summary>
    public static List<string> Offences(IReadOnlyList<Use> uses, IReadOnlyList<(string In, string Type, string Member, int Times)>? allowed = null)
    {
        allowed ??= Array.Empty<(string, string, string, int)>();
        var found = new List<string>();
        var counted = uses.Where(u => Kind(u) != null).GroupBy(u => u).ToDictionary(g => g.Key, g => g.Count());
        foreach (var (use, times) in counted.OrderBy(c => c.Key.In, StringComparer.Ordinal).ThenBy(c => c.Key.Type, StringComparer.Ordinal).ThenBy(c => c.Key.Member, StringComparer.Ordinal))
        {
            string named = use.Type.StartsWith('(') ? $"{use.Type} {use.Member}" : use.Member.Length > 0 ? $"{use.Type}.{use.Member}" : use.Type;
            int listed = allowed.Where(a => a.In == use.In && a.Type == use.Type && a.Member == use.Member).Select(a => a.Times).DefaultIfEmpty(-1).First();
            if (listed == times) continue;
            if (listed < 0 && use.Member.Length == 0 && allowed.Any(a => a.In == use.In && a.Type == use.Type)) continue;
            found.Add(listed < 0 ? $"{use.In} names {named} ({Kind(use)}), {times} time(s)" : $"{use.In} names {named} ({Kind(use)}) {times} time(s), where {listed} is allowed");
        }
        foreach (var a in allowed)
            if (!counted.Keys.Any(u => u.In == a.In && u.Type == a.Type && u.Member == a.Member))
                found.Add($"{a.In} is listed as naming {a.Type}.{a.Member}, and does not: the list of what is allowed is out of date");
        return found;
    }

    /// <summary>
    /// The whole of what the Windows program is allowed from the lists above, and where. File Explorer is started in one place, to show a
    /// folder. The self-test asks, in one place, whether three libraries the program should not hold are there, by trying to load each by name.
    /// </summary>
    public static readonly IReadOnlyList<(string In, string Type, string Member, int Times)> AllowedInTheWindowsProgram = new[]
    {
        ("AnnexureTools.App.FolderWindow", "System.Diagnostics.Process", "Start(ProcessStartInfo)", 1),
        ("AnnexureTools.App.FolderWindow", "System.Diagnostics.ProcessStartInfo", ".ctor(String, String)", 1),
        ("AnnexureTools.App.FolderWindow", "System.Diagnostics.ProcessStartInfo", "set_UseShellExecute(Boolean)", 1),
        ("AnnexureTools.App.SelfTest", "System.Reflection.Assembly", "Load(AssemblyName)", 1),
    };

    /// <summary>The libraries the Windows program's own code may refer to: Core, the three packages and what they bring, Windows' own reader of pages and pictures, and parts of .NET.</summary>
    public static readonly IReadOnlyList<string> TheWindowsProgramRefersTo = new[]
    {
        "AnnexureTools.Core", "PdfSharp", "MigraDoc.DocumentObjectModel", "MigraDoc.Rendering", "Microsoft.Windows.SDK.NET",
        "System.Collections", "System.Console", "System.Diagnostics.Process", "System.IO.Compression", "System.Linq", "System.Memory", "System.Runtime", "System.Text.RegularExpressions", "System.Threading",
    };

    /// <summary>The libraries an assembly refers to that are not on a list of those it may.</summary>
    public static List<string> NotOnTheList(Assembly assembly, IEnumerable<string> allowed)
    {
        var may = new HashSet<string>(allowed, StringComparer.OrdinalIgnoreCase);
        return assembly.GetReferencedAssemblies().Select(a => a.Name ?? "").Where(n => !may.Contains(n)).OrderBy(n => n, StringComparer.Ordinal).ToList();
    }
}
