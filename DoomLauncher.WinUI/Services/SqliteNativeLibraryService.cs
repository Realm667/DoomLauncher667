using System.Globalization;
using System.Drawing;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DoomLauncher.WinUI.Models;
using Microsoft.Data.Sqlite;

namespace DoomLauncher.WinUI.Services;

public sealed partial class SqliteNativeLibraryService(
    IDoomLauncherDatabaseLocator databaseLocator) : INativeLibraryService
{
    private static readonly HashSet<string> SupportedExtensions = new(
        [".zip", ".wad", ".pk3", ".ipk3", ".pk7", ".pke", ".7z", ".rar"],
        StringComparer.OrdinalIgnoreCase);

    public async Task<GameEditData> LoadGameAsync(
        int gameFileId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        var sourcePorts = await LoadChoicesAsync(
            connection,
            """
            SELECT source.SourcePortID,
                   source.Name || CASE
                       WHEN NULLIF(TRIM(capability.Version), '') IS NULL THEN ''
                       ELSE ' · ' || TRIM(capability.Version)
                   END
            FROM SourcePorts source
            LEFT JOIN WinUI_SourcePortCapabilities capability
                ON capability.SourcePortID = source.SourcePortID
            ORDER BY source.Name COLLATE NOCASE;
            """,
            cancellationToken);
        var iwads = await LoadIwadChoicesAsync(connection, cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT game.FileName, game.Title, game.Author, game.Description, game.SourcePortID, game.IWadID,
                own.FileName, COALESCE(meta.Md5,''), COALESCE(meta.CatalogLabel,''), game.ReleaseDate
            FROM GameFiles game
            LEFT JOIN IWads own ON own.IWadID = (SELECT MIN(IWadID) FROM IWads WHERE GameFileID = game.GameFileID)
            LEFT JOIN WinUI_IwadMetadata meta ON meta.IWadID=own.IWadID
            WHERE game.GameFileID = $gameFileId;
            """;
        command.Parameters.AddWithValue("$gameFileId", gameFileId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException($"GameFileID {gameFileId} wurde nicht gefunden.");

        return new GameEditData(
            gameFileId,
            reader.GetString(0),
            DatabaseTextSanitizer.SingleLine(GetNullableString(reader, 1))
                is { Length: > 0 } title
                ? title
                : Path.GetFileNameWithoutExtension(reader.GetString(0)),
            DatabaseTextSanitizer.SingleLine(GetNullableString(reader, 2)),
            DatabaseTextSanitizer.Multiline(GetNullableString(reader, 3)),
            GetNullableInt32(reader, 4),
            GetNullableInt32(reader, 5),
            sourcePorts,
            iwads,
            IsIwad: !reader.IsDBNull(6),
            RequiredIwad: reader.IsDBNull(6) ? "" : IwadVersionDetector.RequiredBase(
                reader.GetString(6), reader.GetString(7), reader.GetString(8)),
            ReleaseDate: PublicationDate.ParseStored(GetNullableString(reader, 9))?.ToStorage()
                ?? GetNullableString(reader, 9) ?? "");
    }

    public async Task UpdateGameAsync(
        GameEditData game,
        CancellationToken cancellationToken = default)
    {
        var title = DatabaseTextSanitizer.SingleLine(game.Title);
        var author = DatabaseTextSanitizer.SingleLine(game.Author);
        var description = DatabaseTextSanitizer.Multiline(game.Description);
        if (string.IsNullOrWhiteSpace(title))
            throw new ArgumentException("Der Titel darf nicht leer sein.", nameof(game));

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        var before = await LibraryFeatureStore.CaptureMetadataAsync(connection, transaction, game.GameFileId, cancellationToken);
        var previousDate = PublicationDate.ParseStored(before.ReleaseDate)?.ToStorage() ?? before.ReleaseDate ?? "";
        var enteredDate = game.ReleaseDate?.Trim();
        var updateDate = enteredDate is not null && enteredDate != previousDate;
        var date = updateDate ? PublicationDate.ParseReadable(enteredDate, CultureInfo.CurrentCulture) : null;
        if (updateDate && enteredDate!.Length > 0 && date is null)
            throw new ArgumentException("Enter a valid publication date with a year and optional month and day.", nameof(game));
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            UPDATE GameFiles
            SET Title = $title,
                Author = $author,
                Description = $description,
                ReleaseDate = CASE WHEN $updateDate THEN $date ELSE ReleaseDate END,
                SourcePortID = $sourcePortId,
                IWadID = $iwadId,
                IsSyncNeeded = 1
            WHERE GameFileID = $gameFileId;
            """;
        command.Parameters.AddWithValue("$title", title);
        command.Parameters.AddWithValue("$author", DbValue(author));
        command.Parameters.AddWithValue("$description", DbValue(description));
        command.Parameters.AddWithValue("$updateDate", updateDate);
        command.Parameters.AddWithValue("$date", DbValue(date?.ToStorage()));
        command.Parameters.AddWithValue("$sourcePortId", DbValue(game.SourcePortId));
        command.Parameters.AddWithValue("$iwadId", DbValue(game.IwadId));
        command.Parameters.AddWithValue("$gameFileId", game.GameFileId);
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            throw new InvalidOperationException("Der Bibliothekseintrag konnte nicht aktualisiert werden.");
        await LibraryFeatureStore.RecordMetadataAsync(connection, transaction, game.GameFileId, "manual", before, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task UpdateLaunchDefinitionAsync(int gameFileId, bool editGame, int? choiceId)
    {
        const string origin = "manual";
        var token = CancellationToken.None;
        await using var connection = await OpenConnectionAsync(token);
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(token);
        var before = await LibraryFeatureStore.CaptureMetadataAsync(connection, transaction, gameFileId, token);
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = editGame
            ? "UPDATE GameFiles SET IWadID = $id, IsSyncNeeded = 1 WHERE GameFileID = $game;"
            : "UPDATE GameFiles SET SourcePortID = $id, IsSyncNeeded = 1 WHERE GameFileID = $game;";
        command.Parameters.AddWithValue("$id", DbValue(choiceId));
        command.Parameters.AddWithValue("$game", gameFileId);
        await command.ExecuteNonQueryAsync(token);
        await LibraryFeatureStore.RecordMetadataAsync(connection, transaction, gameFileId, origin, before, token);
        await transaction.CommitAsync(token);
    }

    public async Task<LauncherSettingsData> LoadSettingsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        var values = await LoadConfigurationAsync(connection, cancellationToken);
        var sourcePorts = await LoadChoicesAsync(
            connection,
            """
            SELECT source.SourcePortID,
                   source.Name || CASE
                       WHEN NULLIF(TRIM(capability.Version), '') IS NULL THEN ''
                       ELSE ' · ' || TRIM(capability.Version)
                   END
            FROM SourcePorts source
            LEFT JOIN WinUI_SourcePortCapabilities capability
                ON capability.SourcePortID = source.SourcePortID
            ORDER BY source.Name COLLATE NOCASE;
            """,
            cancellationToken);
        var iwads = await LoadIwadChoicesAsync(connection, cancellationToken);

        return new LauncherSettingsData(
            values.GetValueOrDefault("GameFileDirectory", "Data\\"),
            ParseNullableInt(values.GetValueOrDefault("DefaultSourcePort")),
            ParseNullableInt(values.GetValueOrDefault("DefaultIWad")),
            ParseBool(values.GetValueOrDefault("ShowPlayDialog"), true),
            ParseBool(values.GetValueOrDefault("ImportScreenshots"), true),
            Math.Clamp(ParseNullableInt(values.GetValueOrDefault("ItemsPerPage")) ?? 60, 20, 250),
            Math.Clamp(ParseNullableInt(values.GetValueOrDefault("HomeItemsPerGroup")) ?? 10, 1, 20),
            values.GetValueOrDefault("ColorThemeType", "Dark"),
            NormalizePlaceholderArtworkStyle(
                values.GetValueOrDefault(
                    "PlaceholderArtworkStyle",
                    "Grayscale")),
            sourcePorts,
            iwads);
    }

    public async Task UpdateSettingsAsync(
        LauncherSettingsData settings,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(settings.GameFileDirectory))
            throw new ArgumentException("Das Spieleverzeichnis darf nicht leer sein.", nameof(settings));

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var transaction =
            (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await UpsertConfigurationAsync(
            connection,
            transaction,
            "GameFileDirectory",
            settings.GameFileDirectory.Trim(),
            cancellationToken);
        await UpsertConfigurationAsync(
            connection,
            transaction,
            "DefaultSourcePort",
            settings.DefaultSourcePortId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            cancellationToken);
        await UpsertConfigurationAsync(
            connection,
            transaction,
            "DefaultIWad",
            settings.DefaultIwadId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            cancellationToken);
        await UpsertConfigurationAsync(
            connection,
            transaction,
            "ShowPlayDialog",
            settings.ShowPlayDialog.ToString().ToLowerInvariant(),
            cancellationToken);
        await UpsertConfigurationAsync(
            connection,
            transaction,
            "ImportScreenshots",
            settings.ImportScreenshots.ToString().ToLowerInvariant(),
            cancellationToken);
        await UpsertConfigurationAsync(
            connection,
            transaction,
            "ItemsPerPage",
            Math.Clamp(settings.ItemsPerPage, 20, 250).ToString(CultureInfo.InvariantCulture),
            cancellationToken);
        await UpsertConfigurationAsync(
            connection,
            transaction,
            "HomeItemsPerGroup",
            Math.Clamp(settings.HomeItemsPerGroup, 1, 20).ToString(CultureInfo.InvariantCulture),
            cancellationToken);
        await UpsertConfigurationAsync(
            connection,
            transaction,
            "ColorThemeType",
            settings.ColorTheme,
            cancellationToken);
        await UpsertConfigurationAsync(
            connection,
            transaction,
            "PlaceholderArtworkStyle",
            NormalizePlaceholderArtworkStyle(settings.PlaceholderArtworkStyle),
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private static string NormalizePlaceholderArtworkStyle(string? value) =>
        string.Equals(value, "Colored", StringComparison.OrdinalIgnoreCase)
            ? "Colored"
            : "Grayscale";

    public Task<NativeImportResult> ImportAsync(
        string sourcePath,
        CancellationToken cancellationToken = default) =>
        ImportAsync(
            sourcePath,
            ImportFileConflictResolution.Fail,
            cancellationToken);

    public async Task<NativeImportResult> ImportAsync(
        string sourcePath,
        ImportFileConflictResolution conflictResolution,
        CancellationToken cancellationToken = default)
    {
        var result = await ImportCoreAsync(sourcePath, conflictResolution, cancellationToken);
        if (!result.WasSkipped)
        {
            try
            {
                // The archive and metadata are committed. Optional artwork is a
                // separate atomic update and must not turn a successful import
                // into a reported cancellation after its commit point.
                await TryImportTitlePicAsync(result.GameFileId, result.DestinationPath, CancellationToken.None);
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or NotSupportedException or ArgumentException)
            {
                System.Diagnostics.Trace.TraceWarning("Optional import artwork: {0}", exception);
            }
        }
        return result;
    }

    private async Task<NativeImportResult> ImportCoreAsync(
        string sourcePath,
        ImportFileConflictResolution conflictResolution,
        CancellationToken cancellationToken)
    {
        sourcePath = Path.GetFullPath(sourcePath);
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException("Die Importdatei wurde nicht gefunden.", sourcePath);
        if (!SupportedExtensions.Contains(Path.GetExtension(sourcePath)))
            throw new NotSupportedException("Unterstützt werden WAD, PK3, PK7, ZIP, 7Z und RAR.");

        var databasePath = databaseLocator.FindDatabase();
        await using var connection = await OpenConnectionAsync(cancellationToken);
        var values = await LoadConfigurationAsync(connection, cancellationToken);
        var gameFileDirectory = ResolveGameFileDirectory(databasePath, values);
        var modsDirectory = Path.Combine(gameFileDirectory, "Mods");
        Directory.CreateDirectory(modsDirectory);

        var relativeSource = Path.GetRelativePath(modsDirectory, sourcePath);
        var sourceIsManaged = !Path.IsPathFullyQualified(relativeSource)
            && !relativeSource.Equals("..", StringComparison.Ordinal)
            && !relativeSource.StartsWith(
                $"..{Path.DirectorySeparatorChar}",
                StringComparison.Ordinal);
        var relativeModFile = sourceIsManaged
            ? relativeSource
            : Path.GetFileName(sourcePath);
        var destinationFileName = Path.Combine("Mods", relativeModFile);
        var destinationPath = sourceIsManaged
            ? sourcePath
            : Path.Combine(modsDirectory, relativeModFile);
        int? existingGameFileId = null;
        await using (var duplicate = connection.CreateCommand())
        {
            duplicate.CommandText =
                """
                SELECT GameFileID
                FROM GameFiles
                WHERE FileName=$file COLLATE NOCASE
                   OR FileName=$bare COLLATE NOCASE
                ORDER BY GameFileID
                LIMIT 1;
                """;
            duplicate.Parameters.AddWithValue("$file", destinationFileName);
            duplicate.Parameters.AddWithValue("$bare", relativeModFile);
            var value = await duplicate.ExecuteScalarAsync(cancellationToken);
            if (value is not null && value != DBNull.Value)
                existingGameFileId = Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }
        var hasConflict = existingGameFileId.HasValue
            || (!sourceIsManaged && File.Exists(destinationPath));
        if (hasConflict)
        {
            if (conflictResolution == ImportFileConflictResolution.Fail)
            {
                throw new InvalidOperationException(
                    $"Der Mod {relativeModFile} ist bereits in der Bibliothek vorhanden.");
            }
            if (conflictResolution == ImportFileConflictResolution.Skip)
            {
                return new NativeImportResult(
                    existingGameFileId ?? 0,
                    destinationFileName,
                    destinationPath,
                    WasSkipped: true,
                    ReusedExisting: existingGameFileId.HasValue);
            }
        }
        using var files = new FileChangeJournal();

        {
            if (!sourceIsManaged)
            {
                files.Track(destinationPath);
                Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
                var temporaryPath = destinationPath + $".importing-{Guid.NewGuid():N}";
                try
                {
                    await using var source = new FileStream(
                        sourcePath,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.Read,
                        1024 * 1024,
                        FileOptions.Asynchronous | FileOptions.SequentialScan);
                    await using (var destination = new FileStream(
                                     temporaryPath,
                                     FileMode.CreateNew,
                                     FileAccess.Write,
                                     FileShare.None,
                                     1024 * 1024,
                                     FileOptions.Asynchronous | FileOptions.SequentialScan))
                    {
                        await source.CopyToAsync(destination, cancellationToken);
                    }

                    File.Move(
                        temporaryPath,
                        destinationPath,
                        overwrite: conflictResolution == ImportFileConflictResolution.Overwrite);
                }
                finally
                {
                    if (File.Exists(temporaryPath))
                        File.Delete(temporaryPath);
                }
            }

            var inspection = await ArchiveInspection.ReadAsync(destinationPath, cancellationToken);
            var detectedMaps = inspection.Maps;
            var textMetadata = inspection.Text;
            var inferred = LaunchDefinitionMatcher.Infer(textMetadata,
                await LoadLauncherDefinitionsAsync(cancellationToken));
            await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
            if (existingGameFileId.HasValue)
            {
                await using var refresh = connection.CreateCommand();
                refresh.Transaction = transaction;
                refresh.CommandText =
                    """
                    UPDATE GameFiles
                    SET Map=$maps, MapCount=$mapCount, IsSyncNeeded=1,
                        SourcePortID=COALESCE(SourcePortID, $port), IWadID=COALESCE(IWadID, $iwad)
                    WHERE GameFileID=$id;
                    """;
                refresh.Parameters.AddWithValue(
                    "$maps",
                    detectedMaps.Count == 0
                        ? DBNull.Value
                        : string.Join(", ", detectedMaps));
                refresh.Parameters.AddWithValue("$mapCount", detectedMaps.Count);
                refresh.Parameters.AddWithValue("$id", existingGameFileId.Value);
                refresh.Parameters.AddWithValue("$port", (object?)inferred.SourcePortId ?? DBNull.Value);
                refresh.Parameters.AddWithValue("$iwad", (object?)inferred.IwadId ?? DBNull.Value);
                await refresh.ExecuteNonQueryAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                files.Commit();
                return new NativeImportResult(
                    existingGameFileId.Value,
                    destinationFileName,
                    destinationPath,
                    ReusedExisting: true);
            }
            var gameFileId = await InsertImportedModAsync(connection, transaction, destinationFileName,
                inspection, inferred.SourcePortId, inferred.IwadId, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            files.Commit();
            return new NativeImportResult(gameFileId, destinationFileName, destinationPath);
        }
    }

    private static async Task<int> InsertImportedModAsync(SqliteConnection connection, SqliteTransaction transaction,
        string fileName, ArchiveInspection inspection, int? sourcePortId, int? iwadId, CancellationToken token,
        string? titleFallback = null)
    {
        var metadata = inspection.Text;
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO GameFiles
                (FileName, Title, Author, Description, ReleaseDate,
                 Downloaded, MinutesPlayed, Map, MapCount, IsSyncNeeded, SourcePortID, IWadID)
            VALUES
                ($fileName, $title, $author, $description, $releaseDate,
                 $downloaded, 0, $maps, $mapCount, 1, $port, $iwad);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$fileName", fileName);
        command.Parameters.AddWithValue("$title", string.IsNullOrWhiteSpace(metadata.Title)
            ? DatabaseTextSanitizer.SingleLine(titleFallback ?? Path.GetFileNameWithoutExtension(fileName)) : metadata.Title);
        command.Parameters.AddWithValue("$author", DbValue(string.IsNullOrWhiteSpace(metadata.Author) ? null : metadata.Author));
        command.Parameters.AddWithValue("$description", DbValue(string.IsNullOrWhiteSpace(metadata.Description) ? null : metadata.Description));
        command.Parameters.AddWithValue("$releaseDate", DbValue(metadata.ReleaseDate?.ToStorage()));
        command.Parameters.AddWithValue("$downloaded", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fffffff", CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$maps", DbValue(inspection.Maps.Count == 0 ? null : string.Join(", ", inspection.Maps)));
        command.Parameters.AddWithValue("$mapCount", inspection.Maps.Count);
        command.Parameters.AddWithValue("$port", (object?)sourcePortId ?? DBNull.Value);
        command.Parameters.AddWithValue("$iwad", (object?)iwadId ?? DBNull.Value);
        return Convert.ToInt32(await command.ExecuteScalarAsync(token), CultureInfo.InvariantCulture);
    }

    public async Task<int> UpdateGeneratedMetadataAsync(
        int gameFileId,
        string archivePath,
        string author,
        string description,
        DateTime releaseDate,
        CancellationToken cancellationToken = default)
    {
        archivePath = Path.GetFullPath(archivePath);
        if (!File.Exists(archivePath))
            throw new FileNotFoundException(
                "The generated archive could not be found.",
                archivePath);

        var detectedMaps = await MapNameExtractor.ExtractAsync(
            archivePath,
            cancellationToken);
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            UPDATE GameFiles
            SET Author=$author,
                Description=$description,
                ReleaseDate=$releaseDate,
                Map=$maps,
                MapCount=$mapCount,
                IsSyncNeeded=1
            WHERE GameFileID=$id;
            """;
        command.Parameters.AddWithValue(
            "$author",
            DbValue(DatabaseTextSanitizer.SingleLine(author)));
        command.Parameters.AddWithValue(
            "$description",
            DbValue(DatabaseTextSanitizer.Multiline(description)));
        command.Parameters.AddWithValue(
            "$releaseDate",
            releaseDate.Date.ToString(
                "yyyy-MM-dd HH:mm:ss",
                CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue(
            "$maps",
            detectedMaps.Count == 0
                ? DBNull.Value
                : string.Join(", ", detectedMaps));
        command.Parameters.AddWithValue("$mapCount", detectedMaps.Count);
        command.Parameters.AddWithValue("$id", gameFileId);
        if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
        {
            throw new InvalidOperationException(
                $"Generated library entry {gameFileId} was not found.");
        }
        return detectedMaps.Count;
    }

    public async Task<NativeImportConflict?> FindImportConflictAsync(
        string originalFileName,
        CancellationToken cancellationToken = default)
    {
        var safeName = Path.GetFileName(originalFileName);
        if (string.IsNullOrWhiteSpace(safeName))
            throw new ArgumentException("A file name is required.", nameof(originalFileName));
        var databasePath = databaseLocator.FindDatabase();
        await using var connection = await OpenConnectionAsync(cancellationToken);
        var configuration = await LoadConfigurationAsync(connection, cancellationToken);
        var destinationReference = Path.Combine("Mods", safeName);
        int? existingGameFileId = null;
        await using (var command = connection.CreateCommand())
        {
            command.CommandText =
                """
                SELECT GameFileID
                FROM GameFiles
                WHERE FileName=$file COLLATE NOCASE
                   OR FileName=$bare COLLATE NOCASE
                ORDER BY GameFileID
                LIMIT 1;
                """;
            command.Parameters.AddWithValue("$file", destinationReference);
            command.Parameters.AddWithValue("$bare", safeName);
            var value = await command.ExecuteScalarAsync(cancellationToken);
            if (value is not null && value != DBNull.Value)
                existingGameFileId = Convert.ToInt32(value, CultureInfo.InvariantCulture);
        }
        var destination = Path.Combine(
            ResolveGameFileDirectory(databasePath, configuration),
            destinationReference);
        var physicalExists = File.Exists(destination);
        return existingGameFileId.HasValue || physicalExists
            ? new NativeImportConflict(safeName, existingGameFileId, physicalExists)
            : null;
    }

    public async Task<GameCollectionsData> LoadGameCollectionsAsync(
        int gameFileId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        var tags = new List<NativeTag>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT TagID, Name FROM Tags ORDER BY Name COLLATE NOCASE;";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                tags.Add(new NativeTag(reader.GetInt32(0), reader.GetString(1)));
        }

        var selected = new HashSet<int>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT TagID FROM TagMapping WHERE FileID = $gameFileId;";
            command.Parameters.AddWithValue("$gameFileId", gameFileId);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                selected.Add(reader.GetInt32(0));
        }

        return new GameCollectionsData(tags, selected);
    }

    public async Task SaveGameCollectionsAsync(
        int gameFileId,
        IReadOnlySet<int> tagIds,
        string? newCollectionName,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var transaction =
            (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        var selected = new HashSet<int>(tagIds);

        if (!string.IsNullOrWhiteSpace(newCollectionName))
        {
            await using var create = connection.CreateCommand();
            create.Transaction = transaction;
            create.CommandText =
                """
                INSERT INTO Tags (Name, HasTab)
                SELECT $name, 1
                WHERE NOT EXISTS (
                    SELECT 1 FROM Tags WHERE Name = $name COLLATE NOCASE
                );
                SELECT TagID FROM Tags WHERE Name = $name COLLATE NOCASE LIMIT 1;
                """;
            create.Parameters.AddWithValue("$name", newCollectionName.Trim());
            selected.Add(Convert.ToInt32(
                await create.ExecuteScalarAsync(cancellationToken),
                CultureInfo.InvariantCulture));
        }

        await using (var delete = connection.CreateCommand())
        {
            delete.Transaction = transaction;
            delete.CommandText = "DELETE FROM TagMapping WHERE FileID = $gameFileId;";
            delete.Parameters.AddWithValue("$gameFileId", gameFileId);
            await delete.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var tagId in selected)
        {
            await using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText =
                "INSERT INTO TagMapping (FileID, TagID) VALUES ($gameFileId, $tagId);";
            insert.Parameters.AddWithValue("$gameFileId", gameFileId);
            insert.Parameters.AddWithValue("$tagId", tagId);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task AddGamesToCollectionAsync(
        string collectionName,
        IReadOnlySet<int> gameFileIds,
        CancellationToken cancellationToken = default,
        bool createOnly = false,
        bool createIfMissing = false)
    {
        var normalizedName = DatabaseTextSanitizer.SingleLine(collectionName);
        if (normalizedName.Length == 0 || gameFileIds.Count == 0)
            return;

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var transaction =
            (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        int tagId;
        await using (var tag = connection.CreateCommand())
        {
            tag.Transaction = transaction;
            tag.CommandText =
                "SELECT TagID FROM Tags WHERE Name=$name COLLATE NOCASE LIMIT 1;";
            tag.Parameters.AddWithValue("$name", normalizedName);
            var value = await tag.ExecuteScalarAsync(cancellationToken);
            if (value is not null and not DBNull)
            {
                if (createOnly) return;
                tagId = Convert.ToInt32(value, CultureInfo.InvariantCulture);
            }
            else
            {
                if (!createOnly && !createIfMissing)
                    throw new InvalidOperationException("The collection was not found.");
                tag.CommandText = "INSERT INTO Tags (Name, HasTab) VALUES ($name, 0) RETURNING TagID;";
                tagId = Convert.ToInt32(await tag.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
            }
        }

        foreach (var gameFileId in gameFileIds)
        {
            await using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText =
                """
                INSERT INTO TagMapping (FileID, TagID)
                SELECT $gameFileId, $tagId
                WHERE EXISTS (SELECT 1 FROM GameFiles WHERE GameFileID=$gameFileId)
                  AND NOT EXISTS (
                      SELECT 1 FROM TagMapping
                      WHERE FileID=$gameFileId AND TagID=$tagId
                  );
                """;
            insert.Parameters.AddWithValue("$gameFileId", gameFileId);
            insert.Parameters.AddWithValue("$tagId", tagId);
            var inserted = await insert.ExecuteNonQueryAsync(cancellationToken);
            if (createOnly && inserted != 1)
                throw new InvalidOperationException("A collection member is no longer in the library.");
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task DeleteCollectionAsync(
        int tagId,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var transaction =
            (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using (var mappings = connection.CreateCommand())
        {
            mappings.Transaction = transaction;
            mappings.CommandText = "DELETE FROM TagMapping WHERE TagID = $tagId;";
            mappings.Parameters.AddWithValue("$tagId", tagId);
            await mappings.ExecuteNonQueryAsync(cancellationToken);
        }
        await using (var collection = connection.CreateCommand())
        {
            collection.Transaction = transaction;
            collection.CommandText = "DELETE FROM Tags WHERE TagID = $tagId;";
            collection.Parameters.AddWithValue("$tagId", tagId);
            if (await collection.ExecuteNonQueryAsync(cancellationToken) != 1)
                throw new InvalidOperationException("Die Sammlung wurde nicht gefunden.");
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task CreateCollectionAsync(
        string name,
        CancellationToken cancellationToken = default)
    {
        var normalizedName = DatabaseTextSanitizer.SingleLine(name);
        if (normalizedName.Length == 0)
            throw new ArgumentException("A collection name is required.", nameof(name));

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO Tags (Name, HasTab)
            SELECT $name, 1
            WHERE NOT EXISTS (
                SELECT 1
                FROM Tags
                WHERE Name = $name COLLATE NOCASE
            );
            """;
        command.Parameters.AddWithValue("$name", normalizedName);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task SetGameFinishedAsync(
        int gameFileId,
        bool isFinished,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO WinUI_GameState (GameFileID, Finished)
            VALUES ($gameFileId, $finished)
            ON CONFLICT(GameFileID) DO UPDATE SET Finished = excluded.Finished;
            UPDATE WinUI_PersonalMods SET QueuePosition=NULL,UpdatedUtc=strftime('%Y-%m-%dT%H:%M:%fZ','now')
            WHERE GameFileID=$gameFileId AND AutoDequeue=1 AND $finished=1;
            """;
        command.Parameters.AddWithValue("$gameFileId", gameFileId);
        command.Parameters.AddWithValue("$finished", isFinished ? 1 : 0);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task MigrateFinishedStateAsync(
        IReadOnlySet<int> gameFileIds,
        CancellationToken cancellationToken = default)
    {
        if (gameFileIds.Count == 0)
            return;

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var transaction =
            (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        foreach (var gameFileId in gameFileIds)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText =
                """
                INSERT INTO WinUI_GameState (GameFileID, Finished)
                SELECT $gameFileId, 1
                WHERE EXISTS (
                    SELECT 1 FROM GameFiles WHERE GameFileID = $gameFileId
                )
                ON CONFLICT(GameFileID) DO UPDATE SET Finished = 1;
                """;
            command.Parameters.AddWithValue("$gameFileId", gameFileId);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    public Task<NativeImportResult> ImportIdGamesAsync(
        IdGamesItem item,
        string downloadedPath,
        CancellationToken cancellationToken = default) =>
        ImportIdGamesAsync(
            item,
            downloadedPath,
            ImportFileConflictResolution.Fail,
            cancellationToken);

    public async Task<NativeImportResult> ImportIdGamesAsync(
        IdGamesItem item,
        string downloadedPath,
        ImportFileConflictResolution conflictResolution,
        CancellationToken cancellationToken = default)
    {
        var result = await ImportAsync(
            downloadedPath,
            conflictResolution,
            cancellationToken);
        if (result.WasSkipped)
            return result;
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var transaction =
            (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        await using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText =
                """
                UPDATE GameFiles
                SET Title = $title,
                    Author = $author,
                    Description = $description,
                    ReleaseDate = $releaseDate,
                    Rating = $rating,
                    Downloaded = $downloaded,
                    IsSyncNeeded = 1
                WHERE GameFileID = $gameFileId;
                """;
            update.Parameters.AddWithValue(
                "$title",
                DatabaseTextSanitizer.SingleLine(item.Title));
            update.Parameters.AddWithValue(
                "$author",
                DbValue(DatabaseTextSanitizer.SingleLine(item.Author)));
            update.Parameters.AddWithValue(
                "$description",
                DbValue(DatabaseTextSanitizer.Multiline(item.Description)));
            update.Parameters.AddWithValue(
                "$releaseDate",
                item.ReleaseDate?.ToString(
                    "yyyy-MM-dd HH:mm:ss",
                    CultureInfo.InvariantCulture) ?? (object)DBNull.Value);
            update.Parameters.AddWithValue("$rating", item.Rating);
            update.Parameters.AddWithValue(
                "$downloaded",
                DateTime.Now.ToString(
                    "yyyy-MM-dd HH:mm:ss.fffffff",
                    CultureInfo.InvariantCulture));
            update.Parameters.AddWithValue("$gameFileId", result.GameFileId);
            await update.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var mapping = connection.CreateCommand())
        {
            mapping.Transaction = transaction;
            mapping.CommandText =
                """
                INSERT INTO WinUI_IdGamesDownloads
                    (GameFileID, IdGamesID, ArchiveDirectory, DownloadedAt)
                VALUES
                    ($gameFileId, $idGamesId, $directory, $downloadedAt)
                ON CONFLICT(GameFileID) DO UPDATE SET
                    IdGamesID = excluded.IdGamesID,
                    ArchiveDirectory = excluded.ArchiveDirectory,
                    DownloadedAt = excluded.DownloadedAt;
                """;
            mapping.Parameters.AddWithValue("$gameFileId", result.GameFileId);
            mapping.Parameters.AddWithValue("$idGamesId", item.Id);
            mapping.Parameters.AddWithValue("$directory", item.Directory);
            mapping.Parameters.AddWithValue(
                "$downloadedAt",
                DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
            await mapping.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task UpdateGameFromIdGamesAsync(
        int gameFileId,
        IdGamesItem item,
        CancellationToken cancellationToken = default,
        IReadOnlySet<string>? fieldsToUpdate = null)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        var enabled = await GetEnabledMetadataFieldsAsync(connection, gameFileId, fieldsToUpdate, cancellationToken);
        if (enabled.Count == 0) return;
        var archivePath = await ResolveManagedGameFileAsync(gameFileId, cancellationToken);
        var inspection = !string.IsNullOrWhiteSpace(archivePath) && File.Exists(archivePath)
            ? await ArchiveInspection.ReadAsync(archivePath, cancellationToken) : null;
        var inferred = LaunchDefinitionMatcher.Infer(inspection?.Text ?? ArchiveTextMetadata.Empty,
            await LoadLauncherDefinitionsAsync(cancellationToken));
        await using var transaction =
            (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        var beforeMetadata = await LibraryFeatureStore.CaptureMetadataAsync(connection, transaction, gameFileId, cancellationToken);
        await using (var update = connection.CreateCommand())
        {
            update.Transaction = transaction;
            update.CommandText =
                """
                UPDATE GameFiles
                SET Title = CASE WHEN $TitleEnabled THEN $title ELSE Title END,
                    Author = CASE WHEN $AuthorEnabled THEN $author ELSE Author END,
                    Description = CASE WHEN $DescriptionEnabled THEN $description ELSE Description END,
                    ReleaseDate = CASE WHEN $ReleaseDateEnabled THEN $releaseDate ELSE ReleaseDate END,
                    Rating = CASE WHEN $RatingEnabled THEN $rating ELSE Rating END,
                    Map = CASE WHEN $hasArchive AND $MapsEnabled THEN $maps ELSE Map END,
                    MapCount = CASE WHEN $hasArchive AND $MapsEnabled THEN $mapCount ELSE MapCount END,
                    SourcePortID = COALESCE(SourcePortID, $port),
                    IWadID = COALESCE(IWadID, $iwad),
                    IsSyncNeeded = 1
                WHERE GameFileID = $gameFileId
                  AND NOT EXISTS (SELECT 1 FROM IWads WHERE GameFileID = $gameFileId);
                """;
            update.Parameters.AddWithValue(
                "$title",
                DatabaseTextSanitizer.SingleLine(item.Title));
            update.Parameters.AddWithValue(
                "$author",
                DbValue(DatabaseTextSanitizer.SingleLine(item.Author)));
            update.Parameters.AddWithValue(
                "$description",
                DbValue(DatabaseTextSanitizer.Multiline(item.Description)));
            update.Parameters.AddWithValue(
                "$releaseDate",
                item.ReleaseDate?.ToString(
                    "yyyy-MM-dd HH:mm:ss",
                    CultureInfo.InvariantCulture) ?? (object)DBNull.Value);
            update.Parameters.AddWithValue("$rating", item.Rating);
            update.Parameters.AddWithValue("$hasArchive", inspection is not null);
            update.Parameters.AddWithValue("$maps", inspection?.Maps.Count > 0 ? string.Join(", ", inspection.Maps) : DBNull.Value);
            update.Parameters.AddWithValue("$mapCount", inspection?.Maps.Count ?? 0);
            update.Parameters.AddWithValue("$port", (object?)inferred.SourcePortId ?? DBNull.Value);
            update.Parameters.AddWithValue("$iwad", (object?)inferred.IwadId ?? DBNull.Value);
            update.Parameters.AddWithValue("$gameFileId", gameFileId);
            foreach (var field in LibraryFeatureStore.MetadataFields) update.Parameters.AddWithValue("$" + field + "Enabled", enabled.Contains(field) ? 1 : 0);
            if (await update.ExecuteNonQueryAsync(cancellationToken) != 1)
            {
                throw new InvalidOperationException(
                    "The library entry is missing or protected as an IWAD.");
            }
        }

        await using (var mapping = connection.CreateCommand())
        {
            mapping.Transaction = transaction;
            mapping.CommandText =
                """
                INSERT INTO WinUI_IdGamesMetadata
                    (GameFileID, IdGamesID, ArchiveDirectory, ScrapedAt)
                VALUES
                    ($gameFileId, $idGamesId, $directory, $scrapedAt)
                ON CONFLICT(GameFileID) DO UPDATE SET
                    IdGamesID = excluded.IdGamesID,
                    ArchiveDirectory = excluded.ArchiveDirectory,
                    ScrapedAt = excluded.ScrapedAt;
                """;
            mapping.Parameters.AddWithValue("$gameFileId", gameFileId);
            mapping.Parameters.AddWithValue("$idGamesId", item.Id);
            mapping.Parameters.AddWithValue("$directory", item.Directory);
            mapping.Parameters.AddWithValue(
                "$scrapedAt",
                DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
            await mapping.ExecuteNonQueryAsync(cancellationToken);
        }
        await LibraryFeatureStore.RecordMetadataAsync(connection, transaction, gameFileId, "idgames:" + item.Id, beforeMetadata, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<string?> ResolveManagedGameFileAsync(
        int gameFileId,
        CancellationToken cancellationToken = default)
    {
        var databasePath = databaseLocator.FindDatabase();
        await using var connection = await OpenConnectionAsync(cancellationToken);
        var values = await LoadConfigurationAsync(connection, cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            "SELECT FileName FROM GameFiles WHERE GameFileID = $gameFileId;";
        command.Parameters.AddWithValue("$gameFileId", gameFileId);
        var fileName = Convert.ToString(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
        if (string.IsNullOrWhiteSpace(fileName))
            return null;
        return Path.Combine(
            ResolveGameFileDirectory(databasePath, values),
            fileName);
    }

    public async Task<bool> TryImportTitlePicAsync(
        int gameFileId,
        string archivePath,
        CancellationToken cancellationToken = default)
        => await TryImportTitlePicCoreAsync(
            gameFileId,
            archivePath,
            internalWadFileName: null,
            cancellationToken);

    public async Task<bool> TryImportTitlePicAsync(
        int gameFileId,
        string archivePath,
        string internalWadFileName,
        CancellationToken cancellationToken = default)
        => await TryImportTitlePicCoreAsync(
            gameFileId,
            archivePath,
            internalWadFileName,
            cancellationToken);

    private async Task<bool> TryImportTitlePicCoreAsync(
        int gameFileId,
        string archivePath,
        string? internalWadFileName,
        CancellationToken cancellationToken)
    {
        var titlePic = await TitlePicExtractor.TryExtractPngAsync(
            archivePath,
            internalWadFileName,
            cancellationToken);
        if (titlePic is null)
            return false;
        var databasePath = databaseLocator.FindDatabase();
        await using var connection = await OpenConnectionAsync(cancellationToken);
        var values = await LoadConfigurationAsync(connection, cancellationToken);
        var gameFileDirectory = ResolveGameFileDirectory(databasePath, values);
        var titlePicDirectory = Path.Combine(gameFileDirectory, "TitlePics");
        Directory.CreateDirectory(titlePicDirectory);

        var titlePicName = $"{Guid.NewGuid():N}.png";
        var titlePicPath = Path.Combine(titlePicDirectory, titlePicName);
        var titlePicTemporary = titlePicPath + ".importing";
        var oldFiles = new List<(int Type, string Name)>();
        try
        {
            await File.WriteAllBytesAsync(
                titlePicTemporary,
                titlePic,
                cancellationToken);
            File.Move(titlePicTemporary, titlePicPath);

            await using var transaction =
                (SqliteTransaction)await connection.BeginTransactionAsync(
                    cancellationToken);
            await using (var existing = connection.CreateCommand())
            {
                existing.Transaction = transaction;
                existing.CommandText =
                    """
                    SELECT FileTypeID, FileName
                    FROM Files
                    WHERE GameFileID = $gameFileId
                      AND FileTypeID IN (4, 6);
                    """;
                existing.Parameters.AddWithValue("$gameFileId", gameFileId);
                await using var reader =
                    await existing.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                    oldFiles.Add((reader.GetInt32(0), reader.GetString(1)));
            }
            await using (var delete = connection.CreateCommand())
            {
                delete.Transaction = transaction;
                delete.CommandText =
                    """
                    DELETE FROM Files
                    WHERE GameFileID = $gameFileId
                      AND FileTypeID IN (4, 6);
                    """;
                delete.Parameters.AddWithValue("$gameFileId", gameFileId);
                await delete.ExecuteNonQueryAsync(cancellationToken);
            }
            await InsertTitlePicAsync(connection, transaction, gameFileId, titlePicName, 0, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            DeleteIfExists(titlePicPath);
            throw;
        }
        finally
        {
            DeleteIfExists(titlePicTemporary);
        }

        foreach (var oldFile in oldFiles)
        {
            var directory = oldFile.Type == 6
                ? titlePicDirectory
                : Path.Combine(gameFileDirectory, "Thumbnails");
            DeleteIfExists(Path.Combine(directory, oldFile.Name));
        }
        return true;
    }

    // Classic databases used -1 for media that was not captured by a source port.
    private const string UnassignedFileSourcePort =
        "CASE (SELECT [notnull] FROM pragma_table_info('Files') WHERE name='SourcePortID') WHEN 1 THEN -1 END";

    private static async Task InsertTitlePicAsync(SqliteConnection connection, SqliteTransaction transaction,
        int gameFileId, string fileName, long order, CancellationToken token)
    {
        await using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = $"""
            INSERT INTO Files (GameFileID, FileName, DateCreated, FileTypeID, FileOrder, SourcePortID)
            VALUES ($gameFileId, $fileName, $created, 6, $order, {UnassignedFileSourcePort});
            """;
        insert.Parameters.AddWithValue("$gameFileId", gameFileId);
        insert.Parameters.AddWithValue("$fileName", fileName);
        insert.Parameters.AddWithValue("$created", DateTime.Now.ToString("O", CultureInfo.InvariantCulture));
        insert.Parameters.AddWithValue("$order", order);
        await insert.ExecuteNonQueryAsync(token);
    }

    public async Task<LibraryStatisticsData> LoadStatisticsAsync(
        CancellationToken cancellationToken = default)
    {
        await using var connection = await OpenConnectionAsync(cancellationToken);
        var played = 0;
        var unplayed = 0;
        var finished = 0;
        var totalMinutes = 0;
        var idGamesDownloads = 0;
        await using (var command = connection.CreateCommand())
        {
            command.CommandText =
                """
                SELECT
                    SUM(CASE WHEN COALESCE(g.MinutesPlayed, 0) > 0 THEN 1 ELSE 0 END),
                    SUM(CASE WHEN COALESCE(g.MinutesPlayed, 0) = 0 THEN 1 ELSE 0 END),
                    SUM(CASE WHEN COALESCE(s.Finished, 0) = 1 THEN 1 ELSE 0 END),
                    SUM(COALESCE(g.MinutesPlayed, 0)),
                    COUNT(DISTINCT downloads.GameFileID)
                FROM GameFiles g
                LEFT JOIN WinUI_GameState s ON s.GameFileID = g.GameFileID
                LEFT JOIN WinUI_IdGamesDownloads downloads
                    ON downloads.GameFileID = g.GameFileID;
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                played = reader.IsDBNull(0) ? 0 : reader.GetInt32(0);
                unplayed = reader.IsDBNull(1) ? 0 : reader.GetInt32(1);
                finished = reader.IsDBNull(2) ? 0 : reader.GetInt32(2);
                totalMinutes = reader.IsDBNull(3) ? 0 : reader.GetInt32(3);
                idGamesDownloads = reader.IsDBNull(4) ? 0 : reader.GetInt32(4);
            }
        }

        var byIwad = new List<IwadLibraryStatistic>();
        var statisticDataRoot = ResolveGameFileDirectory(databaseLocator.FindDatabase(),
            await LoadConfigurationAsync(connection, cancellationToken));
        await using (var command = connection.CreateCommand())
        {
            command.CommandText =
                """
                WITH usage AS (
                    SELECT COALESCE(NULLIF(i.Name, ''), i.FileName, 'Not assigned') AS Name,
                           COUNT(*) AS Entries, SUM(COALESCE(g.MapCount, 0)) AS Maps,
                           MAX(i.IWadID) AS LogoIwadId
                    FROM GameFiles g
                    LEFT JOIN IWads i ON i.IWadID = g.IWadID
                    GROUP BY COALESCE(NULLIF(i.Name, ''), i.FileName, 'Not assigned')
                )
                SELECT usage.Name, usage.Entries, usage.Maps, game.FileName, logo.FileName
                FROM usage
                LEFT JOIN IWads logo ON logo.IWadID = usage.LogoIwadId
                LEFT JOIN GameFiles game ON game.GameFileID = logo.GameFileID
                ORDER BY usage.Entries DESC, usage.Name COLLATE NOCASE;
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                byIwad.Add(new IwadLibraryStatistic(
                    reader.GetString(0),
                    reader.GetInt32(1),
                    reader.IsDBNull(2) ? 0 : reader.GetInt32(2),
                    reader.IsDBNull(3) ? null : Path.Combine(statisticDataRoot, reader.GetString(3)),
                    reader.IsDBNull(4) ? null : reader.GetString(4)));
            }
        }

        var session = new SessionStatisticsData(0, 0, 0, 0, 0, 0, 0, 0);
        if (await TableExistsAsync(connection, "Stats", cancellationToken))
        {
            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                WITH latest AS (
                    SELECT s.*
                    FROM Stats s
                    JOIN (
                        SELECT GameFileID, MapName, MAX(StatID) AS StatID
                        FROM Stats
                        GROUP BY GameFileID, MapName
                    ) newest ON newest.StatID = s.StatID
                )
                SELECT COUNT(*),
                       SUM(COALESCE(KillCount, 0)), SUM(COALESCE(TotalKills, 0)),
                       SUM(COALESCE(SecretCount, 0)), SUM(COALESCE(TotalSecrets, 0)),
                       SUM(COALESCE(ItemCount, 0)), SUM(COALESCE(TotalItems, 0)),
                       COUNT(DISTINCT Skill)
                FROM latest;
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken))
            {
                session = new SessionStatisticsData(
                    reader.IsDBNull(0) ? 0 : reader.GetInt32(0),
                    reader.IsDBNull(1) ? 0 : reader.GetInt32(1),
                    reader.IsDBNull(2) ? 0 : reader.GetInt32(2),
                    reader.IsDBNull(3) ? 0 : reader.GetInt32(3),
                    reader.IsDBNull(4) ? 0 : reader.GetInt32(4),
                    reader.IsDBNull(5) ? 0 : reader.GetInt32(5),
                    reader.IsDBNull(6) ? 0 : reader.GetInt32(6),
                    reader.IsDBNull(7) ? 0 : reader.GetInt32(7));
            }
        }
        return new LibraryStatisticsData(
            played,
            unplayed,
            finished,
            totalMinutes,
            idGamesDownloads,
            byIwad,
            session);
    }

    public async Task<int> BackfillMapMetadataAsync(
        CancellationToken cancellationToken = default)
    {
        const string migrationKey = "MapMetadataV1";
        var databasePath = databaseLocator.FindDatabase();
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using (var completed = connection.CreateCommand())
        {
            completed.CommandText =
                "SELECT COUNT(*) FROM WinUI_Migrations WHERE MigrationKey = $key;";
            completed.Parameters.AddWithValue("$key", migrationKey);
            if (Convert.ToInt32(
                    await completed.ExecuteScalarAsync(cancellationToken),
                    CultureInfo.InvariantCulture) > 0)
            {
                return 0;
            }
        }

        var values = await LoadConfigurationAsync(connection, cancellationToken);
        var gameFileDirectory = ResolveGameFileDirectory(databasePath, values);
        var entries = new List<(
            int Id,
            string FileName,
            string? Maps,
            int MapCount)>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText =
                "SELECT GameFileID, FileName, Map, COALESCE(MapCount, 0) FROM GameFiles;";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                entries.Add((
                    reader.GetInt32(0),
                    reader.GetString(1),
                    GetNullableString(reader, 2),
                    reader.GetInt32(3)));
            }
        }

        // A catalog can contain thousands of entries whose archives are offline.
        // Check a shared directory once instead of issuing a stat for each missing file.
        var candidates = entries.Select(entry =>
        {
            var path = Path.Combine(gameFileDirectory, entry.FileName);
            return (Entry: entry, Path: path, Directory: Path.GetDirectoryName(path) ?? string.Empty);
        }).ToArray();
        var directoryContents = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in candidates.GroupBy(candidate => candidate.Directory, StringComparer.OrdinalIgnoreCase))
        {
            if (group.Key.Length == 0 || !group.Skip(63).Any())
                continue;
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                directoryContents[group.Key] = Directory.EnumerateFiles(group.Key)
                    .Select(Path.GetFileName).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
            {
                // Some shares allow opening known files without listing the directory.
            }
        }

        var updates = new List<(int Id, string? PreviousMaps, int PreviousCount, string Maps, int Count)>();
        foreach (var (entry, path, directory) in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyList<string> maps = [];
            if (!directoryContents.TryGetValue(directory, out var names) || names.Contains(Path.GetFileName(path)))
            {
                try
                {
                    maps = await MapNameExtractor.ExtractAsync(path, cancellationToken);
                }
                catch (Exception exception) when (
                    exception is IOException
                    or InvalidDataException
                    or UnauthorizedAccessException
                    or NotSupportedException)
                {
                    continue;
                }
            }
            var mergedMaps = MapNameExtractor.ParseStored(entry.Maps)
                .Concat(maps)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(map => map, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            if (mergedMaps.Length == 0)
                continue;
            var storedMaps = string.Join(", ", mergedMaps);
            var count = Math.Max(entry.MapCount, mergedMaps.Length);
            if (storedMaps != entry.Maps || count != entry.MapCount)
                updates.Add((entry.Id, entry.Maps, entry.MapCount, storedMaps, count));
        }

        // Keep archive I/O outside the write transaction. Commit the changes and
        // the migration marker together to avoid a durable commit per game.
        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        var updated = 0;
        await using (var command = connection.CreateCommand())
        {
            command.Transaction = transaction;
            command.CommandText = """
                UPDATE GameFiles SET Map = $maps, MapCount = $count, IsSyncNeeded = 1
                WHERE GameFileID = $id AND Map IS $previousMaps AND COALESCE(MapCount, 0) = $previousCount;
                """;
            var maps = command.Parameters.Add("$maps", SqliteType.Text);
            var mapCount = command.Parameters.Add("$count", SqliteType.Integer);
            var id = command.Parameters.Add("$id", SqliteType.Integer);
            var previousMaps = command.Parameters.Add("$previousMaps", SqliteType.Text);
            var previousCount = command.Parameters.Add("$previousCount", SqliteType.Integer);
            foreach (var update in updates)
            {
                id.Value = update.Id;
                previousMaps.Value = DbValue(update.PreviousMaps);
                previousCount.Value = update.PreviousCount;
                maps.Value = update.Maps;
                mapCount.Value = update.Count;
                updated += await command.ExecuteNonQueryAsync(cancellationToken);
            }
        }
        await using (var marker = connection.CreateCommand())
        {
            marker.Transaction = transaction;
            marker.CommandText =
                """
                INSERT OR REPLACE INTO WinUI_Migrations (MigrationKey, CompletedAt)
                VALUES ($key, $completedAt);
                """;
            marker.Parameters.AddWithValue("$key", migrationKey);
            marker.Parameters.AddWithValue(
                "$completedAt",
                DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture));
            await marker.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        return updated;
    }

    public async Task<LaunchDefinitionInferenceResult> InferLaunchDefinitionsAsync(
        int? gameFileId = null,
        CancellationToken cancellationToken = default)
    {
        var definitions = await LoadLauncherDefinitionsAsync(cancellationToken);
        var databasePath = databaseLocator.FindDatabase();
        await using var connection = await OpenConnectionAsync(cancellationToken);
        var values = await LoadConfigurationAsync(connection, cancellationToken);
        var gameFileDirectory = ResolveGameFileDirectory(databasePath, values);
        var entries = new List<(int Id, string FileName, int? SourcePortId, int? IwadId)>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText =
                """
                SELECT game.GameFileID, game.FileName,
                       game.SourcePortID, game.IWadID
                FROM GameFiles game
                LEFT JOIN IWads ownIwad ON ownIwad.GameFileID=game.GameFileID
                WHERE ownIwad.IWadID IS NULL
                  AND ($gameFileId IS NULL OR game.GameFileID=$gameFileId)
                ORDER BY game.GameFileID;
                """;
            command.Parameters.AddWithValue(
                "$gameFileId",
                gameFileId.HasValue ? gameFileId.Value : DBNull.Value);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                entries.Add((
                    reader.GetInt32(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetInt32(2),
                    reader.IsDBNull(3) ? null : reader.GetInt32(3)));
            }
        }

        var assignedSourcePorts = 0;
        var assignedIwads = 0;
        var unchanged = 0;
        var failed = 0;
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.SourcePortId.HasValue && entry.IwadId.HasValue)
            {
                unchanged++;
                continue;
            }
            try
            {
                var archivePath = Path.Combine(gameFileDirectory, entry.FileName);
                if (!File.Exists(archivePath))
                {
                    failed++;
                    continue;
                }
                var metadata = await ArchiveTextMetadataReader.ReadAsync(
                    archivePath,
                    cancellationToken);
                var inferred = LaunchDefinitionMatcher.Infer(metadata, definitions);
                var sourcePortId = entry.SourcePortId ?? inferred.SourcePortId;
                var iwadId = entry.IwadId ?? inferred.IwadId;
                if (sourcePortId == entry.SourcePortId && iwadId == entry.IwadId)
                {
                    unchanged++;
                    continue;
                }
                await using var update = connection.CreateCommand();
                update.CommandText =
                    """
                    UPDATE GameFiles
                    SET SourcePortID=$sourcePortId,
                        IWadID=$iwadId,
                        IsSyncNeeded=1
                    WHERE GameFileID=$gameFileId;
                    """;
                update.Parameters.AddWithValue("$sourcePortId", DbValue(sourcePortId));
                update.Parameters.AddWithValue("$iwadId", DbValue(iwadId));
                update.Parameters.AddWithValue("$gameFileId", entry.Id);
                await update.ExecuteNonQueryAsync(cancellationToken);
                if (!entry.SourcePortId.HasValue && sourcePortId.HasValue)
                    assignedSourcePorts++;
                if (!entry.IwadId.HasValue && iwadId.HasValue)
                    assignedIwads++;
            }
            catch (Exception exception) when (
                exception is IOException
                or InvalidDataException
                or UnauthorizedAccessException
                or NotSupportedException)
            {
                failed++;
            }
        }
        return new LaunchDefinitionInferenceResult(
            entries.Count,
            assignedSourcePorts,
            assignedIwads,
            unchanged,
            failed);
    }

    public async Task<DatabaseHealthReport> CheckDatabaseHealthAsync(
        bool repair,
        CancellationToken cancellationToken = default)
    {
        var databasePath = databaseLocator.FindDatabase();
        await using var connection = await OpenConnectionAsync(cancellationToken);
        var integrity = "unknown";
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA integrity_check;";
            integrity = Convert.ToString(
                await command.ExecuteScalarAsync(cancellationToken),
                CultureInfo.InvariantCulture) ?? "unknown";
        }

        var orphanedFiles = await ScalarIntAsync(
            connection,
            "SELECT COUNT(*) FROM Files f LEFT JOIN GameFiles g ON g.GameFileID=f.GameFileID WHERE g.GameFileID IS NULL;",
            cancellationToken);
        var orphanedMappings = await ScalarIntAsync(
            connection,
            """
            SELECT COUNT(*) FROM TagMapping m
            LEFT JOIN GameFiles g ON g.GameFileID=m.FileID
            LEFT JOIN Tags t ON t.TagID=m.TagID
            WHERE g.GameFileID IS NULL OR t.TagID IS NULL;
            """,
            cancellationToken);
        var values = await LoadConfigurationAsync(connection, cancellationToken);
        var gameDirectory = ResolveGameFileDirectory(databasePath, values);
        var missingManagedFiles = 0;
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT FileName FROM GameFiles WHERE COALESCE(FileName, '') <> '';";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (!File.Exists(Path.Combine(gameDirectory, reader.GetString(0))))
                    missingManagedFiles++;
            }
        }

        var backupPath = string.Empty;
        var messages = new List<string>();
        if (repair)
        {
            var backupDirectory = Path.Combine(
                Path.GetDirectoryName(databasePath)!,
                "Backups");
            Directory.CreateDirectory(backupDirectory);
            backupPath = Path.Combine(
                backupDirectory,
                $"DoomLauncher-before-health-repair-{DateTime.Now:yyyy-MM-dd-HHmmss}.sqlite");
            await using (var backup = new SqliteConnection(
                             new SqliteConnectionStringBuilder
                             {
                                 DataSource = backupPath,
                                 Mode = SqliteOpenMode.ReadWriteCreate,
                             }.ToString()))
            {
                await backup.OpenAsync(cancellationToken);
                connection.BackupDatabase(backup);
            }
            await using var transaction =
                (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
            await using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText =
                    "DELETE FROM Files WHERE GameFileID NOT IN (SELECT GameFileID FROM GameFiles);";
                await command.ExecuteNonQueryAsync(cancellationToken);
                command.CommandText =
                    """
                    DELETE FROM TagMapping
                    WHERE FileID NOT IN (SELECT GameFileID FROM GameFiles)
                       OR TagID NOT IN (SELECT TagID FROM Tags);
                    """;
                await command.ExecuteNonQueryAsync(cancellationToken);
            }
            await transaction.CommitAsync(cancellationToken);
            messages.Add("Orphaned database relations were removed.");
            messages.Add("Missing content files were reported but not deleted from the database.");
        }
        if (missingManagedFiles > 0)
            messages.Add($"{missingManagedFiles} managed game files are missing on disk.");
        if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
            messages.Add($"SQLite integrity check: {integrity}");

        return new DatabaseHealthReport(
            string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase)
                && orphanedFiles == 0
                && orphanedMappings == 0
                && missingManagedFiles == 0,
            repair,
            integrity,
            orphanedFiles,
            orphanedMappings,
            missingManagedFiles,
            backupPath,
            messages);
    }

    public async Task<DuplicateConsolidationResult> ConsolidateGeneratedNameDuplicatesAsync(
        CancellationToken cancellationToken = default)
    {
        var databasePath = databaseLocator.FindDatabase();
        await using var connection = await OpenConnectionAsync(cancellationToken);
        var rows = new List<(int Id, string Reference)>();
        await using (var command = connection.CreateCommand())
        {
            command.CommandText =
                """
                SELECT GameFileID, FileName
                FROM GameFiles
                WHERE COALESCE(FileName, '') <> ''
                ORDER BY GameFileID;
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
                rows.Add((reader.GetInt32(0), reader.GetString(1)));
        }
        var generatedGroups = rows
            .Select(row => (
                Row: row,
                BaseName: Path.GetFileName(row.Reference),
                CanonicalName: StripAllGeneratedImportPrefixes(
                    Path.GetFileName(row.Reference))))
            .Where(item => !item.BaseName.Equals(
                item.CanonicalName,
                StringComparison.OrdinalIgnoreCase))
            .GroupBy(item => item.CanonicalName, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var groups = rows
            .Select(row => (
                Row: row,
                BaseName: Path.GetFileName(row.Reference),
                CanonicalName: StripAllGeneratedImportPrefixes(
                    Path.GetFileName(row.Reference))))
            .GroupBy(item => item.CanonicalName, StringComparer.OrdinalIgnoreCase)
            .Where(group => generatedGroups.Any(generated =>
                generated.Key.Equals(group.Key, StringComparison.OrdinalIgnoreCase)))
            .Select(group =>
            {
                var keeper = group.OrderBy(item => item.Row.Id).First();
                return (
                    CanonicalName: group.Key,
                    Keeper: keeper,
                    Duplicates: group
                        .Where(item => item.Row.Id != keeper.Row.Id)
                        .ToArray());
            })
            .ToArray();
        var duplicates = groups
            .SelectMany(group => group.Duplicates.Select(item => (
                Row: item.Row,
                Keeper: group.Keeper.Row)))
            .ToArray();
        if (duplicates.Length == 0 && groups.All(group =>
                group.Keeper.BaseName.Equals(
                    group.CanonicalName,
                    StringComparison.OrdinalIgnoreCase)))
        {
            return new DuplicateConsolidationResult(
                0,
                0,
                new Dictionary<int, int>(),
                [],
                []);
        }

        var physicalFiles = new List<string>();
        foreach (var duplicate in duplicates)
        {
            physicalFiles.AddRange(await CollectGamePhysicalFilesAsync(
                connection,
                databasePath,
                duplicate.Row.Id,
                cancellationToken));
        }
        var configuration = await LoadConfigurationAsync(connection, cancellationToken);
        var managedRoot = ResolveGameFileDirectory(databasePath, configuration);
        var renamePlans = new List<(
            int Id,
            string Reference,
            string CanonicalReference,
            string Source,
            string Destination)>();
        foreach (var group in groups)
        {
            if (group.Keeper.BaseName.Equals(
                    group.CanonicalName,
                    StringComparison.OrdinalIgnoreCase))
                continue;
            var directory = Path.GetDirectoryName(group.Keeper.Row.Reference)
                ?? "Mods";
            var canonicalReference = Path.Combine(directory, group.CanonicalName);
            var source = Path.GetFullPath(Path.Combine(
                managedRoot,
                group.Keeper.Row.Reference));
            var destination = Path.GetFullPath(Path.Combine(
                managedRoot,
                canonicalReference));
            if (!IsPathWithin(source, managedRoot)
                || !IsPathWithin(destination, managedRoot)
                || (!File.Exists(source) && !File.Exists(destination)))
                continue;
            renamePlans.Add((
                group.Keeper.Row.Id,
                group.Keeper.Row.Reference,
                canonicalReference,
                source,
                destination));
        }
        var copiedTargets = new List<string>();
        try
        {
            foreach (var plan in renamePlans)
            {
                if (File.Exists(plan.Destination))
                    continue;
                Directory.CreateDirectory(Path.GetDirectoryName(plan.Destination)!);
                File.Copy(plan.Source, plan.Destination, overwrite: false);
                copiedTargets.Add(plan.Destination);
            }
        }
        catch
        {
            foreach (var target in copiedTargets)
                DeleteIfExists(target);
            throw;
        }
        var mapping = new Dictionary<int, int>();
        var removedNames = new List<string>();
        await using var transaction =
            (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken);
        foreach (var duplicate in duplicates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await using (var tags = connection.CreateCommand())
            {
                tags.Transaction = transaction;
                tags.CommandText =
                    """
                    INSERT INTO TagMapping (FileID, TagID)
                    SELECT $keeper, TagID
                    FROM TagMapping duplicate
                    WHERE duplicate.FileID=$duplicate
                      AND NOT EXISTS (
                          SELECT 1 FROM TagMapping existing
                          WHERE existing.FileID=$keeper
                            AND existing.TagID=duplicate.TagID
                      );
                    """;
                tags.Parameters.AddWithValue("$keeper", duplicate.Keeper.Id);
                tags.Parameters.AddWithValue("$duplicate", duplicate.Row.Id);
                await tags.ExecuteNonQueryAsync(cancellationToken);
            }
            await DeleteGameDatabaseRowsAsync(
                connection,
                transaction,
                duplicate.Row.Id,
                cancellationToken);
            mapping[duplicate.Row.Id] = duplicate.Keeper.Id;
            removedNames.Add(Path.GetFileName(duplicate.Row.Reference));
        }
        foreach (var plan in renamePlans)
        {
            await using var rename = connection.CreateCommand();
            rename.Transaction = transaction;
            rename.CommandText =
                """
                UPDATE GameFiles
                SET FileName=$fileName, IsSyncNeeded=1
                WHERE GameFileID=$id;
                """;
            rename.Parameters.AddWithValue("$fileName", plan.CanonicalReference);
            rename.Parameters.AddWithValue("$id", plan.Id);
            await rename.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
        DeletePhysicalFilesAfterDatabase(physicalFiles, "Duplikat");
        foreach (var plan in renamePlans)
        {
            if (!plan.Source.Equals(
                    plan.Destination,
                    StringComparison.OrdinalIgnoreCase))
                DeleteIfExists(plan.Source);
        }
        return new DuplicateConsolidationResult(
            mapping.Count,
            renamePlans.Count,
            mapping,
            removedNames,
            renamePlans
                .Select(plan =>
                    $"{Path.GetFileName(plan.Reference)} -> " +
                    Path.GetFileName(plan.CanonicalReference))
                .ToArray());
    }

    private async Task<SqliteConnection> OpenConnectionAsync(
        CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databaseLocator.FindDatabase(),
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = true,
            DefaultTimeout = 5,
        }.ToString());
        try
        {
            await connection.OpenAsync(cancellationToken);
            await WinUiDatabaseSchema.EnsureAsync(connection, cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static async Task<IReadOnlyList<NativeChoice>> LoadChoicesAsync(
        SqliteConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        var result = new List<NativeChoice>
        {
            new(null, "Nicht festgelegt"),
        };
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result.Add(new NativeChoice(reader.GetInt32(0), reader.GetString(1)));
        return result;
    }

    private static async Task<Dictionary<string, string>> LoadConfigurationAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Name, Value FROM Configuration;";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            result[reader.GetString(0)] = GetNullableString(reader, 1) ?? string.Empty;
        return result;
    }

    private static async Task UpsertConfigurationAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string name,
        string value,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText =
            """
            UPDATE Configuration
            SET Value = $value
            WHERE Name = $name;
            """;
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$value", value);
        if (await command.ExecuteNonQueryAsync(cancellationToken) > 0)
            return;

        command.CommandText =
            """
            INSERT INTO Configuration
                (Name, Value, AvailableValues, UserCanModify)
            VALUES
                ($name, $value, '', 1);
            """;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string FindAvailableFileName(string directory, string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        var candidate = fileName;
        for (var suffix = 2; File.Exists(Path.Combine(directory, candidate)); suffix++)
            candidate = $"{stem} ({suffix}){extension}";
        return candidate;
    }

    private static string? StripGeneratedImportPrefix(string fileName)
    {
        var segments = fileName.Split('-', 3);
        if (segments.Length >= 3
            && segments[0].Equals("DoomLauncher", StringComparison.OrdinalIgnoreCase)
            && IsGeneratedHexToken(segments[1]))
        {
            return segments[2];
        }
        var separator = fileName.IndexOf('-');
        if (separator > 0
            && IsGeneratedHexToken(fileName[..separator]))
        {
            return fileName[(separator + 1)..];
        }
        return null;
    }

    private static string StripAllGeneratedImportPrefixes(string fileName)
    {
        var current = fileName;
        while (StripGeneratedImportPrefix(current) is { } stripped
               && !stripped.Equals(current, StringComparison.OrdinalIgnoreCase))
        {
            current = stripped;
        }
        return current;
    }

    private static bool IsGeneratedHexToken(string value) =>
        value.Length is 32 or 64
        && value.All(character =>
            character is >= '0' and <= '9'
            or >= 'a' and <= 'f'
            or >= 'A' and <= 'F');

    private async Task<string> ResolveIwadArchivePathAsync(
        string archiveReference,
        CancellationToken cancellationToken)
    {
        var databasePath = databaseLocator.FindDatabase();
        var databaseDirectory = Path.GetDirectoryName(databasePath)!;
        var expanded = Environment.ExpandEnvironmentVariables(archiveReference);
        var direct = Path.IsPathFullyQualified(expanded)
            ? Path.GetFullPath(expanded)
            : Path.GetFullPath(Path.Combine(databaseDirectory, expanded));
        if (File.Exists(direct))
            return direct;

        await using var connection = await OpenConnectionAsync(cancellationToken);
        var configuration = await LoadConfigurationAsync(connection, cancellationToken);
        var managed = Path.Combine(
            ResolveGameFileDirectory(databasePath, configuration),
            expanded.TrimStart('\\', '/'));
        if (File.Exists(managed))
            return managed;

        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT FileName
            FROM GameFiles
            WHERE FileName=$file COLLATE NOCASE
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$file", Path.GetFileName(expanded));
        var storedName = Convert.ToString(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(storedName))
        {
            var storedPath = Path.Combine(
                ResolveGameFileDirectory(databasePath, configuration),
                storedName);
            if (File.Exists(storedPath))
                return storedPath;
        }

        throw new FileNotFoundException(
            "Die konfigurierte IWAD- oder Archivdatei wurde weder relativ zum " +
            "Programmverzeichnis noch im verwalteten Spieleverzeichnis gefunden.",
            archiveReference);
    }

    private static string ResolveGameFileDirectory(
        string databasePath,
        IReadOnlyDictionary<string, string> values)
    {
        var configured = Environment.ExpandEnvironmentVariables(
            values.GetValueOrDefault("GameFileDirectory", "Data\\"));
        return Path.GetFullPath(
            Path.IsPathFullyQualified(configured)
                ? configured
                : Path.Combine(Path.GetDirectoryName(databasePath)!, configured));
    }

    private static void DeleteIfExists(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static int? ParseNullableInt(string? value)
    {
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    private static bool ParseBool(string? value, bool defaultValue)
    {
        return bool.TryParse(value, out var parsed) ? parsed : defaultValue;
    }

    private static object DbValue(object? value) => value ?? DBNull.Value;

    private static string? GetNullableString(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);
    }

    private static int? GetNullableInt32(SqliteDataReader reader, int ordinal)
    {
        return reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);
    }
}
