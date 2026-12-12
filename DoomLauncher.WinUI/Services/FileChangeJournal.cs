using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DoomLauncher.WinUI.Services;

// Tracks only files owned by the current operation. Until Commit, an exception
// (including cancellation) restores replaced files and removes new files.
internal sealed class FileChangeJournal(string? root = null, string operation = "ImportBatchTitle") : IDisposable
{
    private readonly List<(string Path, string? Backup)> changes = [];
    private readonly HashSet<string> tracked = new(StringComparer.OrdinalIgnoreCase);
    private RecoveryLog? log;
    private bool committed;

    private void Prepare(string path, string? backup)
    {
        if (root is null) return;
        log ??= new RecoveryLog(root, operation);
        log.Write(new("prepare", path, backup));
    }

    // A migration knows the next destinations up front. Flush one block of intents
    // before creating any files, and register only files we actually created for undo.
    private readonly HashSet<string> planned = new(StringComparer.OrdinalIgnoreCase);

    internal void PlanNewFiles(IEnumerable<string> destinations)
    {
        if (root is null) return;
        planned.Clear();
        foreach (var destination in destinations)
        {
            var path = Path.GetFullPath(destination);
            if (File.Exists(path) || !planned.Add(path)) continue;
            log ??= new RecoveryLog(root, operation);
            log.Write(new("prepare", path), flush: false);
        }
        if (planned.Count > 0) log!.Flush();
    }

    internal FileStream OpenMigrationTarget(string destination)
    {
        var path = Path.GetFullPath(destination);
        if (!planned.Remove(path))
        {
            Track(path);
            return File.Create(path);
        }
        // A file created externally since planning must survive a failed copy.
        var stream = File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        changes.Add((path, null));
        return stream;
    }

    public void Track(string path)
    {
        path = Path.GetFullPath(path);
        if (tracked.Contains(path)) return;
        string? backup = File.Exists(path) ? path + $".rollback-{Guid.NewGuid():N}" : null;
        Prepare(path, backup);
        if (backup is not null)
        {
            try
            {
                File.Copy(path, backup, overwrite: false);
                log?.Write(new("ready", path, backup, RecoveryLog.Hash(backup)));
            }
            catch
            {
                if (File.Exists(backup)) File.Delete(backup);
                throw;
            }
        }
        tracked.Add(path);
        changes.Add((path, backup));
    }

    public void Commit() => committed = true;

    public void Create(string path, Action create)
    {
        path = Path.GetFullPath(path);
        Prepare(path, null);
        create();
        changes.Add((path, null));
    }

    public void Delete(string path)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path))
            return;

        var backup = path + $".rollback-{Guid.NewGuid():N}";
        Prepare(path, backup);
        log?.Write(new("ready", path, backup, RecoveryLog.Hash(path)));
        File.Move(path, backup);
        changes.Add((path, backup));
    }

    public void Dispose()
    {
        List<Exception>? failures = null;
        if (committed) log?.MarkCommitted();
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
                    (failures ??= []).Add(new IOException($"Rollback failed: {change.Path} · {change.Backup} · {log?.FileName}", error));
            }
        }
        if (failures is null) log?.Complete();
        log?.Dispose();
        if (failures is not null)
            throw new IOException(string.Join(Environment.NewLine, failures.Select(e => e.Message)),
                new AggregateException(failures));
    }
}

internal sealed record RecoveryStep(string Stage, string Path, string? Backup = null, string? Digest = null);
internal sealed record RecoveryReport(string FileName, string Operation, IReadOnlyList<RecoveryStep> Steps,
    bool Incomplete, bool Committed);

// One append-only file per transaction. An exclusive handle distinguishes active work
// from an interrupted operation. The reader never executes paths taken from a report.
internal sealed class RecoveryLog : IDisposable
{
    private readonly FileStream stream;
    internal string FileName { get; }
    private static string Folder(string root) => Path.Combine(root, "Backups", "Recovery");

    internal RecoveryLog(string root, string operation)
    {
        Directory.CreateDirectory(Folder(root));
        FileName = Path.Combine(Folder(root), $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.pending");
        stream = new FileStream(FileName, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try { Write(new("begin", operation)); }
        catch { Dispose(); throw; }
    }

    internal void Write(RecoveryStep step, bool flush = true)
    {
        stream.Write(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(step) + "\n"));
        if (flush) Flush();
    }

    internal void Flush() => stream.Flush(flushToDisk: true);

    internal void MarkCommitted()
    {
        try { Write(new("commit", "")); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { System.Diagnostics.Trace.TraceWarning(e.Message); }
    }

    internal void Complete()
    {
        Dispose();
        try { File.Delete(FileName); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { System.Diagnostics.Trace.TraceWarning(e.Message); }
    }

    public void Dispose()
    {
        try { stream.Dispose(); }
        catch (IOException e) { System.Diagnostics.Trace.TraceWarning(e.Message); }
    }

    internal static string Hash(string path)
    {
        using var source = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(source));
    }

    internal static IReadOnlyList<RecoveryReport> Read(string root)
    {
        var reports = new List<RecoveryReport>();
        if (!Directory.Exists(Folder(root))) return reports;
        foreach (var file in Directory.EnumerateFiles(Folder(root), "*.pending"))
        {
            var steps = new Dictionary<string, RecoveryStep>(StringComparer.OrdinalIgnoreCase);
            var operation = "";
            var incomplete = false;
            var committed = false;
            try
            {
                using var input = new StreamReader(new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None));
                while (input.ReadLine() is { } line)
                {
                    try
                    {
                        var step = JsonSerializer.Deserialize<RecoveryStep>(line);
                        if (step?.Path is null) { incomplete = true; continue; }
                        switch (step.Stage)
                        {
                            case "begin": operation = step.Path; break;
                            case "prepare": case "ready": case "batch": steps[step.Path] = step; break;
                            case "commit": committed = true; break;
                            default: incomplete = true; break;
                        }
                    }
                    catch (JsonException) { incomplete = true; }
                }
            }
            catch (IOException e) when ((e.HResult & 0xFFFF) is 32 or 33) { continue; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { incomplete = true; }
            reports.Add(new(file, operation, steps.Values.ToArray(), incomplete || operation.Length == 0, committed));
        }
        return reports;
    }

    internal static bool Managed(string root, string path)
    {
        try
        {
            var data = Path.Combine(Path.GetFullPath(root), "Data") + Path.DirectorySeparatorChar;
            if (!path.StartsWith(data, StringComparison.OrdinalIgnoreCase) || path.Length <= data.Length ||
                path[data.Length..].Contains(':') || !Path.GetFullPath(path).Equals(path, StringComparison.OrdinalIgnoreCase))
                return false;
            for (var dir = Path.GetDirectoryName(path); dir is not null && dir.Length >= data.Length - 1; dir = Path.GetDirectoryName(dir))
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return false;
            return !File.Exists(path) || (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        { return false; }
    }

    internal static bool InUse(string path)
    {
        try
        {
            using var check = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return true; }
    }

    internal static bool HasBackup(string root, RecoveryStep step)
    {
        var prefix = step.Path + ".rollback-";
        return step.Backup is { } copy && copy.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            && Guid.TryParseExact(copy[prefix.Length..], "N", out _) && Managed(root, copy) && File.Exists(copy);
    }

    internal static bool CanRestore(string root, RecoveryStep step) =>
        step is { Stage: "ready", Digest.Length: 64 } && Managed(root, step.Path)
        && Path.GetExtension(step.Path).ToLowerInvariant() is ".zip" or ".wad" or ".pk3" or ".pk7" or ".ipk3"
            or ".7z" or ".rar" or ".pke" or ".zds" or ".png" or ".jpg" or ".jpeg" or ".webp"
        && !Path.Exists(step.Path) && HasBackup(root, step);

    internal static void RestoreMissing(string root, RecoveryStep step)
    {
        if (!CanRestore(root, step)) throw new IOException(step.Path);
        var temp = step.Path + ".restore-" + Guid.NewGuid().ToString("N");
        try
        {
            File.Copy(step.Backup!, temp, overwrite: false);
            if (!CanRestore(root, step) || Hash(temp) != step.Digest) throw new InvalidDataException(step.Path);
            File.Move(temp, step.Path, overwrite: false);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    internal static void Acknowledge(RecoveryReport report) =>
        File.Move(report.FileName, Path.ChangeExtension(report.FileName, ".reviewed"), overwrite: false);
}
