namespace AnnexureTools;

/// <summary>
/// A folder of its own, in the computer's temporary folder, in which one email's PDF and attachments are made before they
/// are moved into place. It is removed as soon as that email is done. Should the program be stopped before it can do that, the
/// folder is found and removed the next time the program runs: every such folder lives under one known place, and
/// each holds a marker file that stays locked for as long as the run that made it is alive.
/// </summary>
public sealed class WorkFolder : IDisposable
{
    public const string RootName = "Annexsure working copies";
    const string Marker = "in use";

    public static string DefaultRoot => Path.Combine(Path.GetTempPath(), RootName);

    public string Folder { get; }
    readonly string _root;
    readonly object _gate = new();
    FileStream? _marker;

    public WorkFolder(string? root = null)
    {
        _root = root ?? DefaultRoot;
        Folder = Path.Combine(_root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Folder);
        _marker = new FileStream(Path.Combine(Folder, Marker), FileMode.CreateNew, FileAccess.Write, FileShare.None);
    }

    /// <summary>True if the folder is still there after Dispose, which means something still had a file in it open.</summary>
    public bool Left => Directory.Exists(Folder);

    public void Dispose()
    {
        lock (_gate)
        {
            _marker?.Dispose();
            _marker = null;
            // Another program that has just looked at a file in it (security software, say) can take a moment to let go.
            for (int attempt = 0; attempt < 10 && Directory.Exists(Folder); attempt++)
            {
                try { Directory.Delete(Folder, true); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Thread.Sleep(100); }
            }
            try { Directory.Delete(_root); } catch { /* not empty: another run is using it */ }
        }
    }

    /// <summary>Removes what an earlier run left behind because it was stopped part-way. A folder whose run is still alive is passed over.</summary>
    public static void Sweep(string? root = null)
    {
        root ??= DefaultRoot;
        if (!Directory.Exists(root)) return;
        try
        {
            foreach (var folder in Directory.GetDirectories(root))
            {
                try
                {
                    string marker = Path.Combine(folder, Marker);
                    if (File.Exists(marker)) File.Delete(marker);       // fails while the run that made it is alive
                    Directory.Delete(folder, true);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { /* in use, or not yet let go of: tried again next time */ }
            }
            Directory.Delete(root);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
    }
}
