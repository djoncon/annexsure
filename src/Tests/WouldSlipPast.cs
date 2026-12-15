using System.Runtime.Versioning;

// Invented code that is never run. The tests scan the program's source for telltale words, and that scan can be walked around. Each
// class here does it one way: it names a thing the program must not reach for in words the scan does not see. The tests point the
// check of the built code at each class, to show that it is found there all the same. None of these does anything if it is run: each
// only names the thing. The network and the part of Windows that opens addresses are named through stand-ins, set out at the foot
// of this file, so that no code that could reach either is written anywhere.
namespace AnnexureTools.Tests.WouldSlipPast
{
    /// <summary>The name of the type is put together from pieces, so that the word is nowhere in the source.</summary>
    static class NameInPieces
    {
        public static object? Named() => Type.GetType("System.Diagnostics.Pro" + "cess, System.Diagnostics.Pro" + "cess")?.GetMethod("Start", new[] { typeof(string) });
    }

    /// <summary>One letter of the name is written as its number, which the compiler reads as the letter and a scan for the word does not.</summary>
    static class NameWithAnEscape
    {
        public static Delegate Named() => (Func<string, System.Diagnostics.Process?>)System.Diagnostics.Process.Start;
    }

    /// <summary>Code brought in as bytes and loaded, which could then be anything.</summary>
    static class LoadedFromBytes
    {
        public static object Named(byte[] bytes) => System.Reflection.Assembly.Load(bytes);
    }

    /// <summary>The network, by a stand-in of the same family of names.</summary>
    static class OverTheNetwork
    {
        public static object Named() => new System.Net.Invented.StandIn();
    }

    /// <summary>The part of Windows that starts programs and opens addresses, by a stand-in of the same name.</summary>
    static class ThroughWindows
    {
        public static bool Named() => Windows.System.Launcher.LaunchUriAsync("an invented address");
    }

    [SupportedOSPlatform("windows")]
    static class FromTheRegistry
    {
        public static object Named() => typeof(Microsoft.Win32.RegistryKey);
    }

    /// <summary>A function of Windows itself, called from outside .NET. This one only tells the time since Windows started.</summary>
    static class OutsideDotNet
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern uint GetTickCount();
    }

    /// <summary>A member looked up by its name only when the program runs, which is how another program is driven.</summary>
    static class LateBound
    {
        public static object? Named(dynamic thing) => thing.Name;
    }

    /// <summary>A program found by the name it is registered under.</summary>
    [SupportedOSPlatform("windows")]
    static class ByRegisteredName
    {
        public static object? Named() => Type.GetTypeFromProgID("Invented.Application");
    }

    /// <summary>Ordinary code, which reaches for nothing it should not: the check must pass it.</summary>
    static class Ordinary
    {
        public static string Named(string folder) => string.Join(", ", Directory.GetFiles(folder).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal)) + new System.Text.StringBuilder("x").Append(Uri.EscapeDataString(folder));
    }
}

namespace System.Net.Invented
{
    /// <summary>A stand-in. It has a name of the family that the network's own types have, and does nothing.</summary>
    sealed class StandIn { }
}

namespace Windows.System
{
    /// <summary>A stand-in. It has the name of the part of Windows that starts programs and opens addresses, and does nothing.</summary>
    static class Launcher
    {
        public static bool LaunchUriAsync(string address) => false;
    }
}
