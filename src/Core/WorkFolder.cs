namespace AnnexureTools;

/// <summary>
/// A folder of its own, in the computer's temporary folder, in which one email's PDF and attachments are made before they
/// are moved into place. It is removed as soon as that email is done. Should the program be stopped before it can do that, the
/// folder is found and removed the next time the program runs: every such folder lives under one known place.
///
/// Beside each folder lies a lock file of the same name, which the run that made the folder holds open, shared with nobody, for as
/// long as it uses the folder. The lock is made before the folder and let go after the folder is gone, so that at no moment is
/// there a folder in use without a held lock beside it. Another run that sweeps the place removes a folder only if it could first
/// remove the folder's lock, which Windows refuses while the lock is held. So runs at the same time leave each other's folders alone.
/// </summary>
public sealed class WorkFolder : IDisposable
{
    public const string RootName = "Annexsure working copies";
    const string LockEnding = ".lock";
    /// <summary>The marker an earlier build kept inside the folder. A folder that still has one, held open, is in use by such a build.</summary>
    const string Marker = "in use";

    public static string DefaultRoot => Path.Combine(Path.GetTempPath(), RootName);

    public string Folder { get; }
    readonly string _root;
    readonly object _gate = new();
    FileStream? _lock;

    public WorkFolder(string? root = null)
    {
        _root = root ?? DefaultRoot;
        // Another run may take the root away, empty, in the moment between its being made here and the lock being made in it. Then it is made again.
        for (int attempt = 0; ; attempt++)
        {
            string folder = Path.Combine(_root, Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(_root);
                _lock = new FileStream(folder + LockEnding, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                Directory.CreateDirectory(folder);
                Folder = folder;
                return;
            }
            catch (Exception e) when ((e is DirectoryNotFoundException || e is UnauthorizedAccessException || e is IOException) && attempt < 100)
            {
                _lock?.Dispose();
                _lock = null;
                Thread.Sleep(attempt < 10 ? 0 : 10);
            }
        }
    }

    /// <summary>True if the folder is still there after Dispose, which means something still had a file in it open.</summary>
    public bool Left => Directory.Exists(Folder);

    public void Dispose()
    {
        lock (_gate)
        {
            if (_lock == null) return;
            // Another program that has just looked at a file in it (security software, say) can take a moment to let go.
            for (int attempt = 0; attempt < 10 && Directory.Exists(Folder); attempt++)
            {
                try { Directory.Delete(Folder, true); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { Thread.Sleep(100); }
            }
            // The lock goes last. If the folder could not be removed, the lock stays behind with it, no longer held, and the next sweep takes both.
            string lockFile = _lock.Name;
            _lock.Dispose();
            _lock = null;
            if (!Directory.Exists(Folder)) try { File.Delete(lockFile); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            try { Directory.Delete(_root); } catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { /* not empty: another run is using it */ }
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
                    // The lock first: Windows refuses to delete it while the run that made the folder holds it, and then the folder is left alone.
                    if (File.Exists(folder + LockEnding)) File.Delete(folder + LockEnding);
                    else
                    {
                        string marker = Path.Combine(folder, Marker);
                        if (File.Exists(marker)) File.Delete(marker);
                    }
                    Directory.Delete(folder, true);
                }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { /* in use, or not yet let go of: tried again next time */ }
            }
            // A lock with no folder: a run that ended, or was stopped, between the two. One that is held belongs to a run that is just starting.
            foreach (var lockFile in Directory.GetFiles(root, "*" + LockEnding))
            {
                try { if (!Directory.Exists(lockFile[..^LockEnding.Length])) File.Delete(lockFile); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            }
            Directory.Delete(root);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
    }
}
