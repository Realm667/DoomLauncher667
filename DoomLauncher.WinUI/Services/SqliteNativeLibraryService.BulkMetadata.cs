using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace DoomLauncher.WinUI.Services;

internal sealed record BulkMetadataOptions(bool Artwork, bool Author, bool Description, bool ReleaseDate, bool Maps, bool Dependencies,
    bool ApplyDependencies = false);
internal sealed record BulkMetadataFields(string? Author = null, string? Description = null, string? ReleaseDate = null, string? Maps = null, int MapCount = 0)
{
    public bool HasChanges => Author is not null || Description is not null || ReleaseDate is not null || Maps is not null;
}
internal sealed record BulkMetadataDependency(string Field, string Requirement, string? Match = null, int ExactMatches = -1,
    int? TargetId = null, string? TargetPath = null);
internal sealed record BulkMetadataRow(int Id, string Title, string FileName, string ArchivePath, long Length, DateTime WriteTime,
    BulkMetadataFields Fields, string? ArtworkDigest, IReadOnlyList<BulkMetadataDependency> Dependencies, string? Notice = null,
    string? ArchiveDigest = null)
{
    public bool HasChanges => Fields.HasChanges || ArtworkDigest is not null || Dependencies.Any(dependency => dependency.TargetId.HasValue);
}
internal sealed record BulkMetadataPreview(int Total, IReadOnlyList<BulkMetadataRow> Rows);
internal sealed record BulkMetadataProgress(int Completed, int Total, string Title);
internal sealed record BulkMetadataApplyResult(int Updated, int Artwork, int Skipped, bool Cancelled, IReadOnlyList<(string Title, string FileName)> Failed);

public sealed partial class SqliteNativeLibraryService
{
    internal async Task<BulkMetadataPreview> PreviewBulkMetadataAsync(IReadOnlySet<int> ids, BulkMetadataOptions options,
        IProgress<BulkMetadataProgress>? progress, CancellationToken token)
    {
        await using var connection = await OpenConnectionAsync(token);
        var root = ResolveGameFileDirectory(connection.DataSource, await LibraryConfiguration.ReadAsync(connection, token));
        var library = await ReadBulkMetadataEntriesAsync(connection, null, null, token);
        var targets = library.Where(entry => ids.Contains(entry.Id) && !entry.IsIwad).ToArray();
        var inspectDependencies = options.Dependencies || options.ApplyDependencies;
        LauncherDefinitionsData? definitions = null;
        var portableRoot = Path.GetDirectoryName(connection.DataSource)!;
        if (inspectDependencies)
        {
            var registered = await LoadLauncherDefinitionsAsync(token);
            definitions = new(
                registered.SourcePorts.Where(port => File.Exists(BulkSourcePortPath(portableRoot, port.Directory, port.Executable))).ToArray(),
                registered.Iwads.Where(iwad => File.Exists(Path.Combine(root, iwad.ArchiveFileName))).ToArray());
        }
        var fileNames = inspectDependencies ? library.ToLookup(entry => Path.GetFileName(entry.FileName), StringComparer.OrdinalIgnoreCase) : null;
        var rows = new List<BulkMetadataRow>();
        for (var index = 0; index < targets.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var entry = targets[index];
            progress?.Report(new(index, targets.Length, entry.Title));
            var row = new BulkMetadataRow(entry.Id, entry.Title, entry.FileName, string.Empty, 0, default, new(), null, []);
            try
            {
                var wantArtwork = options.Artwork && !HasBulkArtwork(root, entry.Artwork);
                var wantAuthor = options.Author && BulkFieldMissing(entry, "Author", entry.Fields.Author);
                var wantDescription = options.Description && BulkFieldMissing(entry, "Description", entry.Fields.Description);
                var wantDate = options.ReleaseDate && BulkFieldMissing(entry, "ReleaseDate", entry.Fields.ReleaseDate);
                var wantMaps = options.Maps && BulkMapsMissing(entry);
                var readText = wantAuthor || wantDescription || wantDate || inspectDependencies;
                if (!wantArtwork && !readText && !wantMaps) continue;
                var path = Path.GetFullPath(Path.Combine(root, entry.FileName));
                var file = new FileInfo(path);
                if (!file.Exists)
                {
                    rows.Add(row with { Notice = "BulkMetadataArchiveMissing" });
                    continue;
                }

                await using var source = File.OpenRead(path);
                row = row with { ArchivePath = path, Length = file.Length, WriteTime = file.LastWriteTimeUtc };
                var inspected = await Task.Run(async () =>
                {
                    using var payload = await ArchivePayload.OpenAsync(path, token);
                    if ((await IwadVersionDetector.ScanArchiveAsync(payload.Path, token)).Count > 0)
                        return row with { Notice = "BulkMetadataIwad" };
                    var text = readText
                        ? await ArchiveTextMetadataReader.ReadAsync(payload.Path, token, payload.FileName, entry.Title) : ArchiveTextMetadata.Empty;
                    var maps = wantMaps ? await MapNameExtractor.ExtractAsync(payload.Path, token) : [];
                    var titlePic = wantArtwork ? await TitlePicExtractor.TryExtractPngAsync(payload.Path, token) : null;
                    var fields = new BulkMetadataFields(wantAuthor ? NonEmpty(text.Author) : null,
                        wantDescription ? NonEmpty(text.Description) : null,
                        wantDate ? text.ReleaseDate?.ToStorage() : null,
                        maps.Count == 0 ? null : string.Join(", ", maps), maps.Count);
                    var dependencies = definitions is null ? [] : DescribeBulkDependencies(text, definitions, fileNames!, entry,
                        root, portableRoot, options.ApplyDependencies && !entry.ExtraParametersOnly);
                    return row with { Fields = fields, ArtworkDigest = titlePic is null ? null : Convert.ToHexString(SHA256.HashData(titlePic)),
                        Dependencies = dependencies };
                }, token);
                if (!BulkArchiveUnchanged(row)) inspected = row with { Notice = "BulkMetadataArchiveChanged" };
                else if (inspected.HasChanges) inspected = inspected with { ArchiveDigest = Convert.ToHexString(await SHA256.HashDataAsync(source, token)) };
                if (inspected.HasChanges || inspected.Dependencies.Count > 0 || inspected.Notice is not null)
                    rows.Add(inspected);
            }
            catch (Exception error) when (IsBulkArchiveError(error))
            {
                System.Diagnostics.Trace.TraceWarning("Bulk metadata inspection ({0}): {1}", entry.FileName, error.Message);
                rows.Add(row with { Notice = "BulkMetadataArchiveUnreadable" });
            }
        }
        progress?.Report(new(targets.Length, targets.Length, string.Empty));
        return new(targets.Length, rows);
    }

    internal async Task<BulkMetadataApplyResult> ApplyBulkMetadataAsync(IReadOnlyList<BulkMetadataRow> approved,
        IProgress<BulkMetadataProgress>? progress, CancellationToken token)
    {
        await using var connection = await OpenConnectionAsync(token);
        var root = ResolveGameFileDirectory(connection.DataSource, await LibraryConfiguration.ReadAsync(connection, token));
        var updated = 0;
        var artwork = 0;
        var skipped = 0;
        var failed = new List<(string Title, string FileName)>();
        for (var index = 0; index < approved.Count && !token.IsCancellationRequested; index++)
        {
            var row = approved[index];
            progress?.Report(new(index, approved.Count, row.Title));
            try
            {
                var result = await ApplyBulkMetadataRowAsync(connection, root, row, token);
                if (result.Changed) updated++;
                else skipped++;
                if (result.Artwork) artwork++;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception error) when (IsBulkArchiveError(error) || error is SqliteException)
            {
                System.Diagnostics.Trace.TraceWarning("Bulk metadata apply ({0}): {1}", row.FileName, error.Message);
                failed.Add((row.Title, row.FileName));
            }
        }
        if (!token.IsCancellationRequested) progress?.Report(new(approved.Count, approved.Count, string.Empty));
        return new(updated, artwork, skipped, token.IsCancellationRequested, failed);
    }

    private static async Task<(bool Changed, bool Artwork)> ApplyBulkMetadataRowAsync(SqliteConnection connection,
        string root, BulkMetadataRow row, CancellationToken token)
    {
        if (!row.HasChanges || row.ArchiveDigest is null || !BulkArchiveUnchanged(row)) return default;
        await using var source = File.OpenRead(row.ArchivePath);
        if (Convert.ToHexString(await SHA256.HashDataAsync(source, token)) != row.ArchiveDigest) return default;
        var bytes = await ReadBulkPreviewArtworkAsync(row, token);
        if (row.ArtworkDigest is not null && bytes is null) return default;

        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync(token);
        var current = (await ReadBulkMetadataEntriesAsync(connection, tx, row.Id, token)).SingleOrDefault();
        if (current is null || current.IsIwad || current.FileName != row.FileName
            || !string.Equals(Path.GetFullPath(Path.Combine(root, current.FileName)), row.ArchivePath, StringComparison.OrdinalIgnoreCase)
            || !BulkArchiveUnchanged(row)) return default;

        var fields = SelectMissingFields(current, row.Fields);
        var addArtwork = bytes is not null && !HasBulkArtwork(root, current.Artwork);
        var launch = await ValidateBulkDependenciesAsync(connection, tx, root, current, row.Dependencies, token);
        if (!fields.HasChanges && !addArtwork && !launch.HasChanges) return default;
        string? stagedArtwork = null;
        try
        {
            if (fields.HasChanges)
            {
                var before = await LibraryFeatureStore.CaptureMetadataAsync(connection, tx, row.Id, token);
                await using var update = connection.CreateCommand(); update.Transaction = tx;
                update.CommandText = """
                    UPDATE GameFiles SET Author=COALESCE($author,Author), Description=COALESCE($description,Description),
                        ReleaseDate=COALESCE($date,ReleaseDate), Map=COALESCE($maps,Map),
                        MapCount=CASE WHEN $maps IS NULL THEN MapCount ELSE $count END, IsSyncNeeded=1
                    WHERE GameFileID=$id;
                    """;
                update.Parameters.AddWithValue("$id", row.Id);
                update.Parameters.AddWithValue("$author", DbValue(fields.Author));
                update.Parameters.AddWithValue("$description", DbValue(fields.Description));
                update.Parameters.AddWithValue("$date", DbValue(fields.ReleaseDate));
                update.Parameters.AddWithValue("$maps", DbValue(fields.Maps));
                update.Parameters.AddWithValue("$count", fields.MapCount);
                await update.ExecuteNonQueryAsync(token);
                await LibraryFeatureStore.RecordMetadataAsync(connection, tx, row.Id, "local-archive-batch:" + Path.GetFileName(row.FileName), before, token);
            }
            if (launch.HasChanges)
            {
                await using var update = connection.CreateCommand(); update.Transaction = tx;
                update.CommandText = """
                    UPDATE GameFiles SET SourcePortID=COALESCE($port,SourcePortID), IWadID=COALESCE($iwad,IWadID),
                        SettingsFiles=COALESCE($files,SettingsFiles), IsSyncNeeded=1 WHERE GameFileID=$id;
                    """;
                update.Parameters.AddWithValue("$id", row.Id);
                update.Parameters.AddWithValue("$port", DbValue(launch.SourcePortId));
                update.Parameters.AddWithValue("$iwad", DbValue(launch.IwadId));
                update.Parameters.AddWithValue("$files", DbValue(launch.Files));
                await update.ExecuteNonQueryAsync(token);
            }
            if (addArtwork)
            {
                var directory = Path.Combine(root, "TitlePics");
                Directory.CreateDirectory(directory);
                var name = Guid.NewGuid().ToString("N") + ".png";
                stagedArtwork = Path.Combine(directory, name);
                await File.WriteAllBytesAsync(stagedArtwork, bytes!, token);
                // Keep old references in place. A new picture takes precedence over dangling references.
                await InsertTitlePicAsync(connection, tx, row.Id, name, current.EarliestArtworkOrder - 1, token);
            }
            token.ThrowIfCancellationRequested();
            await tx.CommitAsync(CancellationToken.None);
            return (true, addArtwork);
        }
        catch
        {
            if (stagedArtwork is not null) DeleteIfExists(stagedArtwork);
            throw;
        }
    }

    internal static async Task<byte[]?> ReadBulkPreviewArtworkAsync(BulkMetadataRow row, CancellationToken token)
    {
        if (row.ArtworkDigest is null || !BulkArchiveUnchanged(row)) return null;
        var bytes = await TitlePicExtractor.TryExtractPngAsync(row.ArchivePath, token);
        return bytes is not null && Convert.ToHexString(SHA256.HashData(bytes)) == row.ArtworkDigest ? bytes : null;
    }

    private sealed record BulkEntry(int Id, string Title, string FileName, bool IsIwad, BulkMetadataFields Fields,
        string[] Locks, string[] Artwork, long EarliestArtworkOrder, int? SourcePortId, int? IwadId,
        bool ExtraParametersOnly, bool CanAddFiles);

    private static async Task<List<BulkEntry>> ReadBulkMetadataEntriesAsync(SqliteConnection connection, SqliteTransaction? tx,
        int? id, CancellationToken token)
    {
        await using var command = connection.CreateCommand(); command.Transaction = tx;
        command.CommandText = """
            SELECT g.GameFileID, g.Title, g.FileName, EXISTS(SELECT 1 FROM IWads i WHERE i.GameFileID=g.GameFileID),
                   g.Author, g.Description, g.ReleaseDate, g.Map, COALESCE(g.MapCount,0),
                   (SELECT json_group_array(l.Field) FROM WinUI_MetadataLocks l WHERE l.GameFileID=g.GameFileID),
                   (SELECT json_group_array(f.FileName) FROM Files f WHERE f.GameFileID=g.GameFileID AND f.FileTypeID IN (4,6) AND f.FileName IS NOT NULL),
                   (SELECT COALESCE(MIN(COALESCE(f.FileOrder,0)),1) FROM Files f WHERE f.GameFileID=g.GameFileID AND f.FileTypeID=6),
                   g.SourcePortID, g.IWadID, COALESCE(g.SettingsExtraParamsOnly,0),
                   TRIM(COALESCE(g.SettingsFiles,'') || COALESCE(g.SettingsFilesSourcePort,'') || COALESCE(g.SettingsFilesIWAD,'')
                        || COALESCE(g.SettingsSpecificFiles,'') || COALESCE(g.SettingsExtraParams,'')) = ''
                        AND COALESCE(g.SettingsGameProfileID,0) = 0
            FROM GameFiles g
            """ + (id is null ? " ORDER BY g.Title COLLATE NOCASE, g.GameFileID" : " WHERE g.GameFileID=$id");
        if (id.HasValue) command.Parameters.AddWithValue("$id", id.Value);
        var entries = new List<BulkEntry>();
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
        {
            var file = reader.GetString(2);
            entries.Add(new(reader.GetInt32(0), NonEmpty(GetNullableString(reader, 1)) ?? Path.GetFileNameWithoutExtension(file), file,
                reader.GetBoolean(3), new(GetNullableString(reader, 4), GetNullableString(reader, 5), GetNullableString(reader, 6),
                    GetNullableString(reader, 7), reader.GetInt32(8)), JsonSerializer.Deserialize<string[]>(reader.GetString(9))!,
                JsonSerializer.Deserialize<string[]>(reader.GetString(10))!, reader.GetInt64(11),
                reader.IsDBNull(12) ? null : reader.GetInt32(12), reader.IsDBNull(13) ? null : reader.GetInt32(13),
                reader.GetBoolean(14), reader.GetBoolean(15)));
        }
        return entries;
    }

    private static BulkMetadataFields SelectMissingFields(BulkEntry entry, BulkMetadataFields proposed) => new(
        BulkFieldMissing(entry, "Author", entry.Fields.Author) ? proposed.Author : null,
        BulkFieldMissing(entry, "Description", entry.Fields.Description) ? proposed.Description : null,
        BulkFieldMissing(entry, "ReleaseDate", entry.Fields.ReleaseDate) ? proposed.ReleaseDate : null,
        BulkMapsMissing(entry) ? proposed.Maps : null, proposed.MapCount);

    private static bool BulkFieldMissing(BulkEntry entry, string field, string? value) =>
        string.IsNullOrWhiteSpace(value) && !entry.Locks.Contains(field, StringComparer.Ordinal);

    private static bool BulkMapsMissing(BulkEntry entry) => entry.Fields.MapCount <= 0 && BulkFieldMissing(entry, "Maps", entry.Fields.Maps);

    private static bool HasBulkArtwork(string root, IEnumerable<string> names) => names.Any(name =>
        (Uri.TryCreate(name, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
        || File.Exists(Path.Combine(root, "TitlePics", name)) || File.Exists(Path.Combine(root, "Thumbnails", name)));

    private static IReadOnlyList<BulkMetadataDependency> DescribeBulkDependencies(ArchiveTextMetadata text,
        LauncherDefinitionsData definitions, ILookup<string, BulkEntry> fileNames, BulkEntry entry, string root,
        string portableRoot, bool apply)
    {
        var dependencies = new List<BulkMetadataDependency>();
        var inferred = LaunchDefinitionMatcher.Infer(text with { SourcePort = text.RequiredEngine }, definitions);
        if (DependencyValue(text.Game) is { } game)
        {
            var exact = definitions.Iwads.Where(iwad => iwad.IwadId.HasValue
                && IwadVersionDetector.RequiredBase(iwad.InternalFileName, iwad.Md5, iwad.CatalogLabel).Length == 0
                && IsExactBulkRequirement(game, iwad.Name, iwad.DisplayLabel, iwad.Edition, iwad.InternalFileName)).Take(2).ToArray();
            var match = exact.Length == 1 ? exact[0] : exact.Length == 0
                ? definitions.Iwads.FirstOrDefault(iwad => iwad.IwadId == inferred.IwadId) : null;
            var selected = apply && entry.IwadId is null && exact.Length == 1 ? exact[0] : null;
            dependencies.Add(new("Iwad", game, match?.DisplayLabel, exact.Length, selected?.IwadId,
                selected is null ? null : Path.GetFullPath(Path.Combine(root, selected.ArchiveFileName))));
        }
        if (DependencyValue(text.RequiredEngine) is { } engine)
        {
            var exact = definitions.SourcePorts.Where(port => port.SourcePortId.HasValue
                && IsExactBulkRequirement(engine, port.Name, port.DisplayLabel, port.Executable, Path.GetFileNameWithoutExtension(port.Executable)))
                .Take(2).ToArray();
            var match = exact.Length == 1 ? exact[0] : exact.Length == 0
                ? definitions.SourcePorts.FirstOrDefault(port => port.SourcePortId == inferred.SourcePortId) : null;
            var selected = apply && entry.SourcePortId is null && exact.Length == 1 ? exact[0] : null;
            dependencies.Add(new("SourcePort", engine, match?.DisplayLabel, exact.Length, selected?.SourcePortId,
                selected is null ? null : BulkSourcePortPath(portableRoot, selected.Directory, selected.Executable)));
        }
        if (DependencyValue(text.RequiredFiles) is { } fileRequirements)
        {
            var names = BulkDependencyFilePattern().Matches(fileRequirements).Select(match => match.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var explicitList = fileRequirements.Trim().TrimEnd('.').Split([',', ';'], StringSplitOptions.TrimEntries);
            var canApply = apply && entry.CanAddFiles && names.Length > 0
                && explicitList.Distinct(StringComparer.OrdinalIgnoreCase).SequenceEqual(names, StringComparer.OrdinalIgnoreCase);
            var files = new List<BulkMetadataDependency>();
            foreach (var name in names)
            {
                var registered = fileNames[name].Where(file => file.Id != entry.Id).ToArray();
                var matches = registered.Where(file => File.Exists(Path.Combine(root, file.FileName))).Take(2).ToArray();
                var match = matches.Length == 1 ? matches[0] : null;
                var selected = canApply && registered.Length == 1 && match is { IsIwad: false }
                    && match.FileName.IndexOfAny([',', ';', '\r', '\n']) < 0 ? match : null;
                files.Add(new("BulkMetadataRequiredFiles", name, match?.FileName, matches.Length, selected?.Id,
                    selected is null ? null : Path.GetFullPath(Path.Combine(root, selected.FileName))));
            }
            if (names.Length == 0) files.Add(new("BulkMetadataRequiredFiles", fileRequirements));
            dependencies.AddRange(files.All(file => file.TargetId.HasValue) ? files
                : files.Select(file => file with { TargetId = null, TargetPath = null }));
        }
        return dependencies;
    }

    private static bool IsExactBulkRequirement(string requirement, params string[] labels) => labels.Any(label =>
        requirement.Trim().TrimEnd('.').Equals(label, StringComparison.OrdinalIgnoreCase));

    private static string BulkSourcePortPath(string portableRoot, string directory, string executable) =>
        Path.Combine(portableRoot, Environment.ExpandEnvironmentVariables(directory.Trim()), executable);

    private sealed record BulkLaunchChanges(int? SourcePortId = null, int? IwadId = null, string? Files = null)
    {
        public bool HasChanges => SourcePortId.HasValue || IwadId.HasValue || Files is not null;
    }

    private static async Task<BulkLaunchChanges> ValidateBulkDependenciesAsync(SqliteConnection connection, SqliteTransaction tx,
        string root, BulkEntry entry, IReadOnlyList<BulkMetadataDependency> dependencies, CancellationToken token)
    {
        if (entry.ExtraParametersOnly) return new();
        int? sourcePortId = null, iwadId = null;
        var files = new List<string>();
        var filesValid = entry.CanAddFiles;
        foreach (var dependency in dependencies.Where(item => item.TargetId.HasValue))
        {
            await using var command = connection.CreateCommand(); command.Transaction = tx;
            command.Parameters.AddWithValue("$id", dependency.TargetId!.Value);
            switch (dependency.Field)
            {
                case "SourcePort" when entry.SourcePortId is null:
                    command.CommandText = "SELECT COALESCE(Directory,''), COALESCE(Executable,''), COALESCE(Name,''), COALESCE(c.Version,'') FROM SourcePorts s LEFT JOIN WinUI_SourcePortCapabilities c USING (SourcePortID) WHERE s.SourcePortID=$id AND COALESCE(s.Archived,0)=0";
                    await using (var port = await command.ExecuteReaderAsync(token))
                        if (await port.ReadAsync(token))
                        {
                            var executable = port.GetString(1);
                            var label = port.GetString(2);
                            var version = port.GetString(3);
                            if (IsExactBulkRequirement(dependency.Requirement, label, $"{label} · {version}", executable, Path.GetFileNameWithoutExtension(executable))
                                && SameBulkDependencyFile(dependency, BulkSourcePortPath(Path.GetDirectoryName(connection.DataSource)!, port.GetString(0), executable)))
                                sourcePortId = dependency.TargetId;
                        }
                    break;
                case "Iwad" when entry.IwadId is null:
                    command.CommandText = "SELECT g.FileName, i.FileName, i.Name, COALESCE(m.Version,''), COALESCE(m.Md5,''), COALESCE(m.CatalogLabel,'') FROM IWads i JOIN GameFiles g USING (GameFileID) LEFT JOIN WinUI_IwadMetadata m USING (IWadID) WHERE i.IWadID=$id";
                    await using (var iwad = await command.ExecuteReaderAsync(token))
                        if (await iwad.ReadAsync(token))
                        {
                            var definition = new NativeIwadDefinition(dependency.TargetId, iwad.GetString(2), iwad.GetString(0), iwad.GetString(1),
                                IwadVersionDetector.StoredVersion(iwad.GetString(4), iwad.GetString(3)), iwad.GetString(4), CatalogLabel: iwad.GetString(5));
                            if (IwadVersionDetector.RequiredBase(definition.InternalFileName, definition.Md5, definition.CatalogLabel).Length == 0
                                && IsExactBulkRequirement(dependency.Requirement, definition.Name, definition.DisplayLabel, definition.Edition, definition.InternalFileName)
                                && SameBulkDependencyFile(dependency, Path.GetFullPath(Path.Combine(root, definition.ArchiveFileName))))
                                iwadId = dependency.TargetId;
                        }
                    break;
                case "BulkMetadataRequiredFiles" when filesValid:
                    command.CommandText = """
                        SELECT g.FileName FROM GameFiles g WHERE g.GameFileID=$id AND NOT EXISTS(SELECT 1 FROM IWads i WHERE i.GameFileID=g.GameFileID)
                        AND NOT EXISTS(SELECT 1 FROM GameFiles other WHERE other.GameFileID NOT IN ($id,$entry) AND (
                            other.FileName=$name COLLATE NOCASE OR substr(replace(other.FileName,'\','/'),-length($name)-1)='/' || $name COLLATE NOCASE));
                        """;
                    command.Parameters.AddWithValue("$entry", entry.Id);
                    command.Parameters.AddWithValue("$name", dependency.Requirement);
                    if (await command.ExecuteScalarAsync(token) is string file && file.Equals(dependency.Match, StringComparison.OrdinalIgnoreCase)
                        && SameBulkDependencyFile(dependency, Path.GetFullPath(Path.Combine(root, file))))
                        files.Add(file);
                    else filesValid = false;
                    break;
            }
        }
        return new(sourcePortId, iwadId, filesValid && files.Count > 0 ? string.Join(';', files) : null);
    }

    private static bool SameBulkDependencyFile(BulkMetadataDependency dependency, string path) =>
        string.Equals(dependency.TargetPath, path, StringComparison.OrdinalIgnoreCase) && File.Exists(path);

    [System.Text.RegularExpressions.GeneratedRegex(@"[\p{L}\p{N}_.-]+\.(?:iwad|wad|ipk3|pk3|pk7|pke|deh|bex|zip|7z|rar)\b",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex BulkDependencyFilePattern();

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    private static string? DependencyValue(string value) => value.Trim().TrimEnd('.').ToLowerInvariant() switch
    {
        "" or "none" or "no" or "n/a" or "not required" or "-" or "—" => null,
        _ => value,
    };

    private static bool BulkArchiveUnchanged(BulkMetadataRow row)
    {
        var file = new FileInfo(row.ArchivePath);
        return file.Exists && file.Length == row.Length && file.LastWriteTimeUtc == row.WriteTime;
    }

    private static bool IsBulkArchiveError(Exception error) => error is IOException or InvalidDataException or UnauthorizedAccessException
        or NotSupportedException or SharpCompress.Common.ArchiveOperationException;
}
