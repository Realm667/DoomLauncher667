namespace DoomLauncher.WinUI.Services;

// The watcher is a session-only shortcut. A new process or an interrupted
// watcher must compare the files on disk with the persisted snapshot once.
internal sealed class PackageArchiveChanges : IDisposable
{
    private FileSystemWatcher? _watcher;
    private HashSet<string>? _paths;
    private string? _root;
    private long _revision;
    private volatile bool _failed;
    private readonly HashSet<string> _changedPaths = new(StringComparer.OrdinalIgnoreCase);
    internal event Action? Changed;

    internal HashSet<string> ChangedPaths()
    {
        lock (_changedPaths) return new(_changedPaths, StringComparer.OrdinalIgnoreCase);
    }

    internal void Acknowledge(long? revision)
    {
        lock (_changedPaths)
            if (revision == Interlocked.Read(ref _revision) || _watcher is null || _failed) _changedPaths.Clear();
    }

    internal long? Observe(string root, HashSet<string> paths)
    {
        if (_watcher is not null && string.Equals(root, _root, StringComparison.OrdinalIgnoreCase)
            && _paths!.SetEquals(paths)) return _failed ? null : Interlocked.Read(ref _revision);

        Dispose();
        var prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        if (paths.Any(path => !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))) return null;
        var parents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            var dir = Path.GetDirectoryName(path);
            while (dir is not null && dir.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && parents.Add(dir))
                dir = Path.GetDirectoryName(dir);
        }

        void Invalidate(string path, bool directoryEvent)
        {
            lock (_changedPaths)
            {
                if (paths.Contains(path)) _changedPaths.Add(path);
                else if (directoryEvent && parents.Contains(path))
                {
                    var directory = path + Path.DirectorySeparatorChar;
                    _changedPaths.UnionWith(paths.Where(file => file.StartsWith(directory, StringComparison.OrdinalIgnoreCase)));
                }
                else return;
                Interlocked.Increment(ref _revision);
            }
            Changed?.Invoke();
        }
        try
        {
            var watcher = new FileSystemWatcher(root)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite
            };
            _watcher = watcher;
            _root = root;
            _paths = paths;
            _failed = false;
            watcher.Changed += (_, e) => Invalidate(e.FullPath, false);
            watcher.Created += (_, e) => Invalidate(e.FullPath, true);
            watcher.Deleted += (_, e) => Invalidate(e.FullPath, true);
            watcher.Renamed += (_, e) => { Invalidate(e.OldFullPath, true); Invalidate(e.FullPath, true); };
            watcher.Error += (_, _) => { _failed = true; Interlocked.Increment(ref _revision); Changed?.Invoke(); };
            watcher.EnableRaisingEvents = true;
            return Interlocked.Increment(ref _revision);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or PlatformNotSupportedException or System.ComponentModel.Win32Exception)
        {
            Dispose();
            return null;
        }
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _watcher = null;
        _paths = null;
    }
}
