using System.Diagnostics;

namespace AnnexureTools.App;

/// <summary>
/// Shows a folder in Windows' own File Explorer. This is the only place where the program starts another program. Core decides what
/// is handed over (see ShownFolder); this starts File Explorer from the Windows folder itself, by its full path, with that and no more.
/// </summary>
static class FolderWindow
{
    public static void Show(string? folder)
    {
        try
        {
            string? argument = ShownFolder.Argument(folder);
            if (argument == null) return;
            string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            if (!File.Exists(explorer)) return;
            using var started = Process.Start(new ProcessStartInfo(explorer, argument) { UseShellExecute = false });
        }
        catch { /* showing the folder is a convenience only */ }
    }
}
