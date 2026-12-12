namespace DoomLauncher.WinUI.Services;

public sealed record ModImportRequest(string Path, ImportFileConflictResolution Resolution);
public sealed record ModImportProgress(int Completed, int Total, string FileName);
public sealed record ModImportFailure(string FileName, string Message, string SourcePath);
public sealed record ModImportSummary(int Imported, int Updated, int Skipped, bool Cancelled,
    IReadOnlyList<ModImportFailure> Failures, IReadOnlyList<int> NewModIds)
{
    public IReadOnlyList<string> RetryPaths => Cancelled ? [] : Failures.Select(f => f.SourcePath)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    public bool HasChanges => Imported + Updated > 0;
}

public sealed class ModImportBatch(INativeLibraryService library, string? root = null)
{
    public static IReadOnlyList<string> SupportedExtensions { get; } =
        Array.AsReadOnly(new[] { ".zip", ".7z", ".rar", ".wad", ".pk3", ".ipk3", ".pk7", ".pke" });
    public async Task<ModImportSummary> RunAsync(IReadOnlyList<ModImportRequest> requests,
        IProgress<ModImportProgress>? progress, CancellationToken cancellationToken, bool iwads = false)
    {
        var imported = 0; var updated = 0; var skipped = 0; var cancelled = false;
        var failures = new List<ModImportFailure>();
        var newMods = new List<int>();
        using var batch = root is not null && requests.Count > 1 ? new RecoveryLog(root, "ImportBatchTitle") : null;
        for (var index = 0; index < requests.Count; index++)
        {
            var request = requests[index];
            var name = Path.GetFileName(request.Path);
            batch?.Write(new("batch", request.Path));
            progress?.Report(new(index, requests.Count, name));
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = await Task.Run(() => iwads
                    ? library.ImportIwadAsync(request.Path, cancellationToken)
                    : library.ImportAsync(request.Path, request.Resolution, cancellationToken), cancellationToken);
                if (result.WasSkipped) skipped++;
                else if (result.ReusedExisting) updated++;
                else
                {
                    imported++;
                    if (!iwads) newMods.Add(result.GameFileId);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            { cancelled = true; break; }
            catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException
                or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException or NotSupportedException)
            { failures.Add(new(name, error.Message, request.Path)); }
            progress?.Report(new(index + 1, requests.Count, name));
        }
        batch?.Complete();
        return new(imported, updated, skipped, cancelled, failures, newMods);
    }
}
