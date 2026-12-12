using System.Buffers.Binary;
using Microsoft.Data.Sqlite;
using SharpCompress.Archives;

namespace DoomLauncher.WinUI.Services;

public sealed partial class SqliteNativeLibraryService
{
    internal const string ManualModGroupPrefix = "manual-";

    public async Task SetManualModGroupAsync(int gameFileId, int? olderGameFileId, CancellationToken token = default)
    {
        if (gameFileId == olderGameFileId)
            throw new ArgumentException("Choose a different mod.", nameof(olderGameFileId));

        await using var connection = await OpenConnectionAsync(token);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(token);
        var current = await ReadModUpdateTargetAsync(connection, transaction, gameFileId, token);
        if (olderGameFileId is { } olderId)
        {
            if (current.GroupId is not null)
                throw new InvalidOperationException("The selected mod already belongs to a version group.");

            var older = await ReadModUpdateTargetAsync(connection, transaction, olderId, token);
            var groupId = older.GroupId ?? ManualModGroupPrefix + Guid.NewGuid().ToString("N");
            var latest = await FindLatestModVersionAsync(connection, transaction, older.GroupId, token);
            if (latest is null)
                await InsertModVersionAsync(connection, transaction, olderId, groupId, 1, token);
            await InsertModVersionAsync(connection, transaction, gameFileId, groupId, checked((latest?.Number ?? 1) + 1), token);
        }
        else if (current.GroupId is { } groupId)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "DELETE FROM WinUI_ModVersions WHERE GameFileID = $id;";
            command.Parameters.AddWithValue("$id", gameFileId);
            await command.ExecuteNonQueryAsync(token);
            if (groupId.StartsWith(ManualModGroupPrefix, StringComparison.Ordinal))
            {
                command.CommandText = "DELETE FROM WinUI_ModVersions WHERE GroupID = $group AND (SELECT COUNT(*) FROM WinUI_ModVersions WHERE GroupID = $group) = 1;";
                command.Parameters.AddWithValue("$group", groupId);
                await command.ExecuteNonQueryAsync(token);
            }
        }
        await transaction.CommitAsync(token);
    }

    public Task<NativeImportResult> UpdateModArchiveAsync(int gameFileId, string sourcePath, bool keepOldVersion,
        IProgress<double>? progress = null, CancellationToken cancellationToken = default) =>
        Task.Run(() => UpdateModArchiveCoreAsync(gameFileId, sourcePath, keepOldVersion, progress, cancellationToken), cancellationToken);

    private async Task<NativeImportResult> UpdateModArchiveCoreAsync(int gameFileId, string sourcePath, bool keepOldVersion,
        IProgress<double>? progress, CancellationToken token)
    {
        sourcePath = Path.GetFullPath(sourcePath);
        var sourceName = Path.GetFileName(sourcePath);
        var extension = Path.GetExtension(sourceName);
        if (!SupportedExtensions.Contains(extension))
            throw new NotSupportedException("Select a supported WAD, PK3 or mod archive.");

        await using var connection = await OpenConnectionAsync(token);
        var settings = await LibraryConfiguration.ReadAsync(connection, token);
        var dataRoot = Path.GetFullPath(ResolveGameFileDirectory(connection.DataSource, settings));
        var staging = Path.Combine(dataRoot, ".mod-update-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        var stagedFile = Path.Combine(staging, sourceName);
        try
        {
            await using (var source = File.OpenRead(sourcePath))
            await using (var output = new FileStream(stagedFile, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, true))
                await source.CopyToAsync(output, token);
            progress?.Report(0.35);
            var inspection = await InspectModUpdateAsync(stagedFile, token);
            progress?.Report(0.65);

            NativeImportResult result;
            using (var files = new FileChangeJournal(Path.GetDirectoryName(connection.DataSource)!, "UxUpdate"))
            await using (var transaction = connection.BeginTransaction())
            {
                var previous = await ReadModUpdateTargetAsync(connection, transaction, gameFileId, token);
                var previousPath = Path.GetFullPath(Path.Combine(dataRoot, previous.FileName));
                if (keepOldVersion && !File.Exists(previousPath))
                    throw new FileNotFoundException("The previous version’s archive is missing.", previousPath);
                var enabled = await GetEnabledMetadataFieldsAsync(connection, gameFileId, null, token, transaction);
                var knownPaths = await ReadModArchivePathsAsync(connection, transaction, dataRoot, gameFileId, token);
                var latest = await FindLatestModVersionAsync(connection, transaction, previous.GroupId, token);
                var latestPath = latest is null ? previousPath : Path.GetFullPath(Path.Combine(dataRoot, latest.Value.FileName));
                if (await SameModArchiveAsync(stagedFile, keepOldVersion ? latestPath : previousPath, token))
                    throw new InvalidOperationException("This file is identical to the existing mod archive.");

                if (keepOldVersion)
                {
                    var version = (latest?.Number ?? 1) + 1;
                    var relative = AvailableModUpdateName(dataRoot, Path.Combine("Mods", sourceName), knownPaths, version, previousPath);
                    var destination = WritableModArchivePath(dataRoot, relative);
                    MoveNewModArchive(stagedFile, destination, files);
                    var newId = await InsertImportedModAsync(connection, transaction, relative, inspection,
                        previous.SourcePortId, previous.IwadId, token, previous.Title);
                    var group = previous.GroupId ?? Guid.NewGuid().ToString("N");
                    if (previous.GroupId is null)
                        await InsertModVersionAsync(connection, transaction, gameFileId, group, 1, token);
                    await InsertModVersionAsync(connection, transaction, newId, group, version, token);
                    result = new NativeImportResult(newId, relative, destination);
                }
                else
                {
                    WritableModArchivePath(dataRoot, previous.FileName);
                    if (knownPaths.Contains(previousPath))
                        throw new InvalidOperationException("Another library entry uses this archive. Keep the old version to avoid changing that entry.");
                    var sameFormat = Path.GetExtension(previous.FileName).Equals(extension, StringComparison.OrdinalIgnoreCase);
                    var relative = sameFormat ? previous.FileName : AvailableModUpdateName(dataRoot,
                        Path.ChangeExtension(previous.FileName, extension), knownPaths, null, previousPath);
                    var destination = WritableModArchivePath(dataRoot, relative);
                    if (sameFormat)
                    {
                        files.Track(destination);
                        File.Move(stagedFile, destination, overwrite: true);
                    }
                    else
                    {
                        MoveNewModArchive(stagedFile, destination, files);
                        files.Delete(previousPath);
                    }
                    await ApplyLocalArchiveMetadataAsync(connection, transaction, gameFileId, inspection, enabled,
                        "mod-update:" + sourceName, token, relative);
                    result = new NativeImportResult(gameFileId, relative, destination, ReusedExisting: true);
                }

                await OperationProgress<double>.BeforeCommitAsync(progress, token);
                await transaction.CommitAsync(token);
                files.Commit();
            }

            progress?.Report(0.9);
            if (keepOldVersion)
            {
                try { await TryImportTitlePicAsync(result.GameFileId, result.DestinationPath, CancellationToken.None); }
                catch (Exception error) when (error is IOException or InvalidDataException or NotSupportedException or ArgumentException or SqliteException or UnauthorizedAccessException)
                { System.Diagnostics.Trace.TraceWarning("Optional mod-version artwork: {0}", error); }
            }
            progress?.Report(1);
            return result;
        }
        finally
        {
            try
            {
                File.Delete(stagedFile);
                Directory.Delete(staging);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            { System.Diagnostics.Trace.TraceWarning("Mod update staging cleanup: {0}", error); }
        }
    }

    private static async Task<ArchiveInspection> InspectModUpdateAsync(string stage, CancellationToken token)
    {
        using var payload = await ArchivePayload.OpenAsync(stage, token);
        if ((await IwadVersionDetector.ScanArchiveAsync(payload.Path, token)).Count > 0)
            throw new InvalidOperationException("An IWAD cannot replace a mod archive.");
        var extension = Path.GetExtension(payload.Path).ToLowerInvariant();
        if (extension == ".wad")
        {
            await using var stream = File.OpenRead(payload.Path);
            await ValidateModWadAsync(stream, stream.Length, token);
        }
        else
        {
            using var archive = ArchiveFactory.OpenArchive(payload.Path);
            var isPackage = extension is ".pk3" or ".pk7" or ".ipk3" or ".pke";
            var files = archive.Entries.Where(entry => !entry.IsDirectory && entry.Size > 0).ToArray();
            var playable = isPackage ? files : files.Where(entry => Path.GetExtension(entry.Key)?.ToLowerInvariant()
                is ".wad" or ".pk3" or ".pk7" or ".ipk3" or ".pke" or ".deh" or ".bex").ToArray();
            if (playable.Length == 0)
                throw new InvalidDataException("The archive contains no playable mod files.");
            foreach (var wad in playable.Where(entry => string.Equals(Path.GetExtension(entry.Key), ".wad", StringComparison.OrdinalIgnoreCase)))
            {
                await using var stream = wad.OpenEntryStream();
                await ValidateModWadAsync(stream, wad.Size, token);
            }
        }
        return await ArchiveInspection.ReadAsync(payload.Path, token, payload.FileName);
    }

    private static async Task ValidateModWadAsync(Stream stream, long length, CancellationToken token)
    {
        if (length < 12) throw new InvalidDataException("The mod WAD header is incomplete.");
        var header = new byte[12];
        await stream.ReadExactlyAsync(header, token);
        var lumps = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4, 4));
        var directory = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(8, 4));
        if ((!header.AsSpan(0, 4).SequenceEqual("PWAD"u8) && !header.AsSpan(0, 4).SequenceEqual("IWAD"u8))
            || lumps <= 0 || directory < 12 || directory + 16L * lumps > length)
            throw new InvalidDataException("The mod WAD directory is invalid.");
    }

    private sealed record ModUpdateTarget(string FileName, string? Title, int? SourcePortId, int? IwadId, string? GroupId);

    private static async Task<ModUpdateTarget> ReadModUpdateTargetAsync(SqliteConnection connection,
        SqliteTransaction transaction, int gameFileId, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT game.FileName, NULLIF(TRIM(game.Title), ''), game.SourcePortID, game.IWadID, version.GroupID
            FROM GameFiles game LEFT JOIN WinUI_ModVersions version ON version.GameFileID=game.GameFileID
            WHERE game.GameFileID=$id AND NOT EXISTS(SELECT 1 FROM IWads WHERE GameFileID=$id);
            """;
        command.Parameters.AddWithValue("$id", gameFileId);
        await using var row = await command.ExecuteReaderAsync(token);
        if (!await row.ReadAsync(token) || row.IsDBNull(0) || string.IsNullOrWhiteSpace(row.GetString(0)))
            throw new InvalidOperationException("The selected mod archive is unavailable or is protected as an IWAD.");
        return new(row.GetString(0), row.IsDBNull(1) ? null : row.GetString(1),
            row.IsDBNull(2) ? null : row.GetInt32(2), row.IsDBNull(3) ? null : row.GetInt32(3), row.IsDBNull(4) ? null : row.GetString(4));
    }

    private static async Task<HashSet<string>> ReadModArchivePathsAsync(SqliteConnection connection, SqliteTransaction transaction,
        string dataRoot, int exceptId, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "SELECT FileName FROM GameFiles WHERE GameFileID<>$id AND NULLIF(TRIM(FileName),'') IS NOT NULL;";
        command.Parameters.AddWithValue("$id", exceptId);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var rows = await command.ExecuteReaderAsync(token);
        while (await rows.ReadAsync(token))
        {
            try { paths.Add(Path.GetFullPath(Path.Combine(dataRoot, rows.GetString(0)))); }
            catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException) { }
        }
        return paths;
    }

    private static async Task<(int Number, string FileName)?> FindLatestModVersionAsync(SqliteConnection connection,
        SqliteTransaction transaction, string? group, CancellationToken token)
    {
        if (group is null) return null;
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT version.VersionNumber, game.FileName FROM WinUI_ModVersions version
            JOIN GameFiles game ON game.GameFileID=version.GameFileID
            WHERE version.GroupID=$group ORDER BY version.VersionNumber DESC LIMIT 1;
            """;
        command.Parameters.AddWithValue("$group", group);
        await using var row = await command.ExecuteReaderAsync(token);
        return await row.ReadAsync(token) ? (row.GetInt32(0), row.GetString(1)) : null;
    }

    private static async Task InsertModVersionAsync(SqliteConnection connection, SqliteTransaction transaction,
        int gameFileId, string group, int version, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "INSERT INTO WinUI_ModVersions(GameFileID,GroupID,VersionNumber) VALUES ($id,$group,$version);";
        command.Parameters.AddWithValue("$id", gameFileId);
        command.Parameters.AddWithValue("$group", group);
        command.Parameters.AddWithValue("$version", version);
        await command.ExecuteNonQueryAsync(token);
    }

    private static async Task<bool> SameModArchiveAsync(string staged, string existing, CancellationToken token)
    {
        var previous = new FileInfo(existing);
        return previous.Exists && previous.Length == new FileInfo(staged).Length
            && await SaveGameService.HashAsync(staged, token) == await SaveGameService.HashAsync(existing, token);
    }

    private static string AvailableModUpdateName(string dataRoot, string requested, IReadOnlySet<string> knownPaths,
        int? version, string previous)
    {
        var relative = requested;
        var directory = Path.GetDirectoryName(requested) ?? string.Empty;
        var stem = Path.GetFileNameWithoutExtension(requested);
        var extension = Path.GetExtension(requested);
        for (var attempt = 0; ; attempt++)
        {
            var destination = Path.GetFullPath(Path.Combine(dataRoot, relative));
            if (!File.Exists(destination) && !Directory.Exists(destination) && !knownPaths.Contains(destination)
                && !destination.Equals(previous, StringComparison.OrdinalIgnoreCase)) return relative;
            var suffix = attempt == 0 && version is { } number ? $" (v{number})" : $"-{Guid.NewGuid():N}";
            relative = Path.Combine(directory, stem[..Math.Min(stem.Length, 200)] + suffix + extension);
        }
    }

    private static string WritableModArchivePath(string dataRoot, string fileName)
    {
        var path = Path.GetFullPath(Path.Combine(dataRoot, fileName));
        var prefix = Path.TrimEndingDirectorySeparator(dataRoot) + Path.DirectorySeparatorChar;
        if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The existing archive is outside the managed data folder. Keep the old version to import a managed copy.");
        for (var part = path; part.Length >= prefix.Length; part = Path.GetDirectoryName(part)!)
            if ((File.Exists(part) || Directory.Exists(part)) && (File.GetAttributes(part) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException("Mod updates cannot replace or follow a linked file or directory.");
        return path;
    }

    private static void MoveNewModArchive(string stagedFile, string destination, FileChangeJournal files)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        files.Create(destination, () => File.Move(stagedFile, destination));
    }
}
