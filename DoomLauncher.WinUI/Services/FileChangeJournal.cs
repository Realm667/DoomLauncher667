namespace DoomLauncher.WinUI.Services;

// Tracks only files owned by the current operation. Until Commit, an exception
// (including cancellation) restores replaced files and removes new files.
internal sealed class FileChangeJournal : IDisposable
{
    private readonly List<(string Path, string? Backup)> changes = [];
    private bool committed;

    public void Track(string path)
    {
        path = Path.GetFullPath(path);
        if (changes.Any(change => change.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
            return;
        string? backup = null;
        if (File.Exists(path))
        {
            backup = path + $".rollback-{Guid.NewGuid():N}";
            File.Copy(path, backup, overwrite: false);
        }
        changes.Add((path, backup));
    }

    public void Commit() => committed = true;

    public void TrackCreated(string path) => changes.Add((Path.GetFullPath(path), null));

    public void Delete(string path)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path))
            return;

        var backup = path + $".rollback-{Guid.NewGuid():N}";
        File.Move(path, backup);
        changes.Add((path, backup));
    }

    public void Dispose()
    {
        List<Exception>? failures = null;
        foreach (var change in changes.AsEnumerable().Reverse())
        {
            try
            {
                if (committed)
                {
                    if (change.Backup is not null)
                        File.Delete(change.Backup);
                }
                else if (change.Backup is not null)
                    File.Move(change.Backup, change.Path, overwrite: true);
                else if (File.Exists(change.Path))
                    File.Delete(change.Path);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Cleanup after commit is best effort. During rollback, keep the
                // recovery copy and finish restoring other paths before reporting.
                if (!committed)
                    (failures ??= []).Add(new IOException($"Rollback failed: {change.Path}", error));
            }
        }
        if (failures is not null)
            throw new IOException(string.Join(Environment.NewLine, failures.Select(e => e.Message)),
                new AggregateException(failures));
    }
}
