using System.Globalization;
using System.Drawing;
using Microsoft.Data.Sqlite;

namespace DoomLauncher.WinUI.Services;

public sealed class SqliteLibraryCatalog(
    IDoomLauncherDatabaseLocator databaseLocator,
    UiLocalization localization) : ILibraryCatalog
{
    private const int ThumbnailFileType = 4;
    private const int ScreenshotFileType = 1;

    public Task<LibraryCatalogResult> LoadAsync(CancellationToken cancellationToken = default) =>
        Task.Run(() => LoadCoreAsync(cancellationToken), cancellationToken);

    public Task<LibraryCatalogEntry?> LoadEntryAsync(int gameFileId, CancellationToken cancellationToken = default) =>
        Task.Run(async () => (await LoadCoreAsync(cancellationToken, gameFileId)).Entries.SingleOrDefault(), cancellationToken);

    private async Task<LibraryCatalogResult> LoadCoreAsync(CancellationToken cancellationToken, int? gameFileId = null)
    {
        var databasePath = databaseLocator.FindDatabase();
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWrite,
            Pooling = true,
        }.ToString();

        await using var connection = new SqliteConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await WinUiDatabaseSchema.EnsureAsync(connection, cancellationToken);

        var gameFileDirectory = await GetGameFileDirectoryAsync(
            connection,
            Path.GetDirectoryName(databasePath)!,
            cancellationToken);
        var pageSize = gameFileId.HasValue ? 0 : await GetPageSizeAsync(connection, cancellationToken);
        var homeItemsPerGroup = gameFileId.HasValue ? 0 : await GetHomeItemsPerGroupAsync(
            connection,
            cancellationToken);
        var placeholderArtworkStyle =
            await GetPlaceholderArtworkStyleAsync(
                connection,
                cancellationToken);
        await IwadVersionDetector.EnsureLoadedAsync(cancellationToken);
        var collectionNames = gameFileId.HasValue ? new HashSet<string>() : await GetCollectionNamesAsync(
            connection,
            cancellationToken);

        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT
                game.GameFileID,
                game.FileName,
                modVersion.GroupID AS ModVersionGroupId,
                modVersion.VersionNumber AS ModVersionNumber,
                NULLIF(TRIM(game.Title), '') AS Title,
                NULLIF(TRIM(game.Author), '') AS Author,
                CASE WHEN authorLock.GameFileID IS NULL THEN 0 ELSE 1 END AS AuthorLocked,
                CASE WHEN releaseDateLock.GameFileID IS NULL THEN 0 ELSE 1 END AS ReleaseDateLocked,
                CASE WHEN mapsLock.GameFileID IS NULL THEN 0 ELSE 1 END AS MapsLocked,
                game.ReleaseDate,
                NULLIF(TRIM(game.Map), '') AS Maps,
                COALESCE(game.MapCount, 0) AS MapCount,
                COALESCE(game.Rating, 0) AS Rating,
                NULLIF(TRIM(game.Description), '') AS Description,
                COALESCE(game.MinutesPlayed, 0) AS MinutesPlayed,
                game.LastPlayed,
                game.Downloaded,
                COALESCE(winState.Finished, 0) AS IsFinished,
                CASE WHEN idgames.GameFileID IS NULL
                          AND idgamesMetadata.GameFileID IS NULL
                     THEN 0 ELSE 1 END AS IsIdGamesDownload,
                COALESCE(idgames.IdGamesID, idgamesMetadata.IdGamesID) AS IdGamesID,
                (
                    SELECT GROUP_CONCAT(tag.Name, '|')
                    FROM TagMapping mapping
                    JOIN Tags tag ON tag.TagID = mapping.TagID
                    WHERE mapping.FileID = game.GameFileID
                ) AS TagNames,
                CASE WHEN game.SourcePortID IS NULL AND sourcePort.Name IS NOT NULL
                    THEN sourcePort.Name || $defaultSuffix ELSE NULLIF(TRIM(sourcePort.Name), '') END AS SourcePort,
                NULLIF(TRIM(baseIwad.FileName), '') AS BaseIwadFileName,
                CASE WHEN game.IWadID IS NULL THEN 1 ELSE 0 END AS UsesDefaultIwad,
                ownIwad.IWadID AS OwnIwadId,
                NULLIF(TRIM(ownIwad.FileName), '') AS OwnIwadFileName,
                COALESCE(ownIwadMetadata.Version, '') AS OwnIwadVersion,
                COALESCE(ownIwadMetadata.Md5, '') AS OwnIwadMd5,
                COALESCE(ownIwadMetadata.FileSize, 0) AS OwnIwadSize,
                COALESCE(ownIwadMetadata.CatalogLabel, '') AS OwnIwadCatalogLabel,
                COALESCE(titlePic.FileName, thumbnail.FileName) AS ThumbnailFileName,
                COALESCE(titlePic.FileName, artworkOriginal.FileName) AS DetailArtworkFileName,
                COALESCE(titlePic.FileTypeID, artworkOriginal.FileTypeID) AS DetailArtworkFileType,
                (
                    SELECT GROUP_CONCAT(screenshot.FileName, '|')
                    FROM Files screenshot
                    WHERE screenshot.GameFileID = game.GameFileID
                      AND screenshot.FileTypeID = $screenshotFileType
                      AND NOT EXISTS (
                          SELECT 1
                          FROM Files thumbnail
                          WHERE thumbnail.GameFileID = game.GameFileID
                            AND thumbnail.FileTypeID = $thumbnailFileType
                            AND thumbnail.DerivedFromFileID = screenshot.FileID
                      )
                    ORDER BY COALESCE(screenshot.FileOrder, 0), screenshot.FileID
                ) AS ScreenshotFileNames
            FROM GameFiles game
            LEFT JOIN Files titlePic ON titlePic.FileID = (
                SELECT file.FileID FROM Files file
                WHERE file.GameFileID = game.GameFileID AND file.FileTypeID = 6
                ORDER BY COALESCE(file.FileOrder, 0), file.FileID LIMIT 1
            )
            LEFT JOIN Files thumbnail ON thumbnail.FileID = CASE WHEN titlePic.FileName IS NULL THEN (
                SELECT file.FileID FROM Files file
                WHERE file.GameFileID = game.GameFileID AND file.FileTypeID = $thumbnailFileType
                ORDER BY COALESCE(file.FileOrder, 0), file.FileID LIMIT 1
            ) END
            LEFT JOIN Files artworkOriginal ON artworkOriginal.FileID = CASE WHEN titlePic.FileName IS NULL THEN (
                SELECT original.FileID FROM Files file
                JOIN Files original ON original.FileID = file.DerivedFromFileID
                WHERE file.GameFileID = game.GameFileID AND file.FileTypeID = $thumbnailFileType
                ORDER BY COALESCE(file.FileOrder, 0), file.FileID LIMIT 1
            ) END
            LEFT JOIN WinUI_ModVersions modVersion ON modVersion.GameFileID = game.GameFileID
            LEFT JOIN WinUI_MetadataLocks authorLock
                ON authorLock.GameFileID = game.GameFileID AND authorLock.Field = 'Author'
            LEFT JOIN WinUI_MetadataLocks releaseDateLock
                ON releaseDateLock.GameFileID = game.GameFileID AND releaseDateLock.Field = 'ReleaseDate'
            LEFT JOIN WinUI_MetadataLocks mapsLock
                ON mapsLock.GameFileID = game.GameFileID AND mapsLock.Field = 'Maps'
            LEFT JOIN SourcePorts sourcePort
                ON sourcePort.SourcePortID = COALESCE(game.SourcePortID,
                    (SELECT CAST(Value AS INTEGER) FROM Configuration WHERE Name='DefaultSourcePort' LIMIT 1))
                AND COALESCE(sourcePort.Archived,0)=0
            LEFT JOIN IWads baseIwad
                ON baseIwad.IWadID = COALESCE(game.IWadID,
                    (SELECT CAST(Value AS INTEGER) FROM Configuration WHERE Name='DefaultIWad' LIMIT 1))
            LEFT JOIN IWads ownIwad
                ON ownIwad.GameFileID = game.GameFileID
            LEFT JOIN WinUI_IwadMetadata ownIwadMetadata
                ON ownIwadMetadata.IWadID = ownIwad.IWadID
            LEFT JOIN WinUI_GameState winState
                ON winState.GameFileID = game.GameFileID
            LEFT JOIN WinUI_IdGamesDownloads idgames
                ON idgames.GameFileID = game.GameFileID
            LEFT JOIN WinUI_IdGamesMetadata idgamesMetadata
                ON idgamesMetadata.GameFileID = game.GameFileID
            __entryFilter__
            ORDER BY COALESCE(NULLIF(TRIM(game.Title), ''), game.FileName) COLLATE NOCASE;
            """;
        command.CommandText = command.CommandText.Replace("__entryFilter__", gameFileId.HasValue ? "WHERE game.GameFileID=$entryId" : "", StringComparison.Ordinal);
        if (gameFileId.HasValue) command.Parameters.AddWithValue("$entryId", gameFileId.Value);
        command.Parameters.AddWithValue("$thumbnailFileType", ThumbnailFileType);
        command.Parameters.AddWithValue("$defaultSuffix", localization.Format("DefaultLaunchChoice", "").TrimEnd());
        command.Parameters.AddWithValue("$screenshotFileType", ScreenshotFileType);

        var entries = new List<LibraryCatalogEntry>();
        var titlePicProbes = new List<(int Index, string Path)>();
        var mediaFiles = new CatalogMediaFiles(gameFileDirectory, bulkLoad: !gameFileId.HasValue);
        var placeholderPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var fileName = GetString(reader, "FileName");
            string? ownIwad = DatabaseTextSanitizer.SingleLine(
                GetNullableString(reader, "OwnIwadFileName"));
            string? baseIwad = DatabaseTextSanitizer.SingleLine(
                GetNullableString(reader, "BaseIwadFileName"));
            ownIwad = ownIwad.Length == 0 ? null : ownIwad;
            baseIwad = baseIwad.Length == 0 ? null : baseIwad;
            var iwad = ownIwad ?? (baseIwad is not null
                ? GetInt32(reader, "UsesDefaultIwad") == 1 ? localization.Format("DefaultLaunchChoice", baseIwad) : baseIwad
                : localization.Get("NotSet"));
            var title = DatabaseTextSanitizer.SingleLine(
                GetNullableString(reader, "Title"));
            if (title.Length == 0)
                title = Path.GetFileNameWithoutExtension(fileName);
            var thumbnail = GetNullableString(reader, "ThumbnailFileName");
            var artwork = ResolveArtwork(
                mediaFiles,
                Path.GetDirectoryName(databasePath)!,
                thumbnail,
                iwad,
                title,
                placeholderArtworkStyle,
                placeholderPaths);
            var detailArtworkFileName =
                GetNullableString(reader, "DetailArtworkFileName");
            var detailArtworkFileType =
                GetNullableInt32(reader, "DetailArtworkFileType");
            var (detailArtwork, detailArtworkIsScreenshot, titlePic) = ResolveDetailArtwork(
                mediaFiles,
                detailArtworkFileName,
                detailArtworkFileType,
                artwork);
            if (titlePic is not null)
                titlePicProbes.Add((entries.Count, titlePic));
            var storedReleaseDate = GetNullableString(reader, "ReleaseDate");
            var releaseDate = PublicationDate.ParseStored(storedReleaseDate);
            var downloadedAt = ParseNullableDate(reader, "Downloaded");
            var mapCount = GetInt32(reader, "MapCount");
            var maps = GetNullableString(reader, "Maps");
            var ratingValue = GetDouble(reader, "Rating");

            var minutesPlayed = GetInt32(reader, "MinutesPlayed");
            var lastPlayedAt = ParseNullableDate(reader, "LastPlayed");
            var author = DatabaseTextSanitizer.SingleLine(GetNullableString(reader, "Author"));
            var md5 = GetString(reader, "OwnIwadMd5");
            var catalogLabel = GetString(reader, "OwnIwadCatalogLabel");
            var version = GetString(reader, "OwnIwadVersion");
            var grouping = IwadVersionDetector.StoredGrouping(md5, catalogLabel, version);
            var description = DatabaseTextSanitizer.Multiline(GetNullableString(reader, "Description"));
            if (ownIwad is not null)
            {
                var size = reader.GetInt64(reader.GetOrdinal("OwnIwadSize"));
                var notes = IwadVersionDetector.StoredVersionNotes(md5, size, localization.Language);
                if (notes.Length > 0)
                    description = description.Length > 0 ? notes + "\n\n" + description : notes;
                if (author.Length == 0 && GetInt32(reader, "AuthorLocked") == 0)
                    author = IwadVersionDetector.StoredAuthor(md5, catalogLabel);
                var needsDate = string.IsNullOrWhiteSpace(storedReleaseDate)
                    && GetInt32(reader, "ReleaseDateLocked") == 0;
                var needsMaps = mapCount <= 0 && maps is null && GetInt32(reader, "MapsLocked") == 0;
                if (needsDate || needsMaps)
                {
                    var release = IwadVersionDetector.StoredReleaseMetadata(md5, size, catalogLabel, version);
                    if (needsDate) releaseDate = release.ReleaseDate;
                    if (needsMaps && release.MapCount.HasValue) mapCount = release.MapCount.Value;
                }
            }
            entries.Add(new LibraryCatalogEntry(
                reader.GetInt32(reader.GetOrdinal("GameFileID")),
                fileName,
                title,
                author.Length > 0 ? author : "—",
                ownIwad is null ? "Mod" : "IWAD",
                releaseDate?.Year.ToString(CultureInfo.InvariantCulture) ?? "—",
                releaseDate?.ToDisplay() ?? "—",
                mapCount > 0 ? mapCount.ToString(CultureInfo.CurrentCulture) : maps ?? "—",
                FormatRating(reader),
                !string.IsNullOrWhiteSpace(GetNullableString(reader, "Downloaded"))
                    ? localization.Get("Yes")
                    : localization.Get("No"),
                artwork,
                detailArtwork,
                false,
                ResolveScreenshots(
                    mediaFiles,
                    GetNullableString(reader, "ScreenshotFileNames")),
                description.Length > 0 ? description : localization.Get("NoDescription"),
                DatabaseTextSanitizer.SingleLine(GetNullableString(reader, "SourcePort"))
                    is { Length: > 0 } sourcePort
                    ? sourcePort
                    : localization.Get("NotSet"),
                iwad,
                FormatPlaytime(minutesPlayed),
                FormatLastPlayed(lastPlayedAt),
                minutesPlayed,
                lastPlayedAt,
                releaseDate?.SortDate,
                downloadedAt,
                mapCount,
                ratingValue,
                GetNullableInt32(reader, "IdGamesID"),
                GetInt32(reader, "IsFinished") != 0,
                GetInt32(reader, "IsIdGamesDownload") != 0,
                !string.IsNullOrWhiteSpace(GetNullableString(reader, "Downloaded")),
                SplitTags(GetNullableString(reader, "TagNames")),
                IwadVersionDetector.StoredVersion(md5, DatabaseTextSanitizer.SingleLine(version)),
                IwadVersionDetector.StoredEdition(md5, catalogLabel),
                grouping.Key, grouping.Order, grouping.Label, baseIwad, IwadVersionDetector.StoredBaseVersion(md5),
                detailArtworkIsScreenshot, GetNullableInt32(reader, "OwnIwadId"),
                GetNullableString(reader, "ModVersionGroupId"), GetNullableInt32(reader, "ModVersionNumber")));
        }

        var resultEntries = entries.ToArray();
        var cache = titlePicProbes.Count > 1 ? new TitlePictureAspectCache(Path.GetDirectoryName(databasePath)!) : null;
        // The folder listing already supplies size and timestamps over SMB.
        // Only new or changed title pictures need a separate header read.
        if (titlePicProbes.Count == 1)
            ReadTitlePicAspect(titlePicProbes[0]);
        else if (titlePicProbes.Count > 1)
            Parallel.ForEach(titlePicProbes, new ParallelOptions
            {
                CancellationToken = cancellationToken,
                MaxDegreeOfParallelism = 8,
            }, ReadTitlePicAspect);
        cache?.Save();

        return new LibraryCatalogResult(
            resultEntries,
            databasePath,
            pageSize,
            homeItemsPerGroup,
            collectionNames);

        void ReadTitlePicAspect((int Index, string Path) probe)
        {
            var correct = cache is not null && mediaFiles.TitlePictures.TryGetValue(probe.Path, out var file)
                ? cache.UsesDoomPixelAspect(file)
                : UsesDoomPixelAspect(probe.Path);
            if (correct)
                resultEntries[probe.Index] = resultEntries[probe.Index] with { UsesDoomPixelAspect = true };
        }
    }

    private static async Task<int> GetHomeItemsPerGroupAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT Value
            FROM Configuration
            WHERE Name = 'HomeItemsPerGroup'
            LIMIT 1;
            """;
        var rawValue = Convert.ToString(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
        return int.TryParse(
            rawValue,
            NumberStyles.Integer,
            CultureInfo.InvariantCulture,
            out var value)
            ? Math.Clamp(value, 1, 20)
            : 10;
    }

    private static async Task<string> GetPlaceholderArtworkStyleAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT Value
            FROM Configuration
            WHERE Name = 'PlaceholderArtworkStyle'
            LIMIT 1;
            """;
        var value = Convert.ToString(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
        return string.Equals(
            value,
            "Colored",
            StringComparison.OrdinalIgnoreCase)
            ? "colored"
            : "grayscale";
    }

    private static async Task<IReadOnlySet<string>> GetCollectionNamesAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT Name
            FROM Tags
            WHERE NULLIF(TRIM(Name), '') IS NOT NULL
            ORDER BY Name COLLATE NOCASE;
            """;
        await using var reader = await command.ExecuteReaderAsync(
            cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var name = DatabaseTextSanitizer.SingleLine(reader.GetString(0));
            if (name.Length > 0)
                result.Add(name);
        }
        return result;
    }

    private static async Task<int> GetPageSizeAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT Value
            FROM Configuration
            WHERE Name = 'ItemsPerPage'
            LIMIT 1;
            """;
        var rawValue = Convert.ToString(
            await command.ExecuteScalarAsync(cancellationToken),
            CultureInfo.InvariantCulture);
        return int.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? Math.Clamp(value, 20, 250)
            : 60;
    }

    private static async Task<string> GetGameFileDirectoryAsync(
        SqliteConnection connection,
        string dataDirectory,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT Value
            FROM Configuration
            WHERE Name = 'GameFileDirectory'
            LIMIT 1;
            """;

        var configuredValue = await command.ExecuteScalarAsync(cancellationToken) as string;
        if (string.IsNullOrWhiteSpace(configuredValue))
            configuredValue = "Data";

        configuredValue = Environment.ExpandEnvironmentVariables(configuredValue);
        return Path.GetFullPath(
            Path.IsPathFullyQualified(configuredValue)
                ? configuredValue
                : Path.Combine(dataDirectory, configuredValue));
    }

    private static string ResolveArtwork(
        CatalogMediaFiles mediaFiles,
        string portableRoot,
        string? thumbnailFileName,
        string iwad,
        string title,
        string placeholderArtworkStyle,
        IDictionary<string, string> placeholderPaths)
    {
        if (!string.IsNullOrWhiteSpace(thumbnailFileName))
        {
            if (Uri.TryCreate(thumbnailFileName, UriKind.Absolute, out var remoteUri)
                && remoteUri.Scheme is "http" or "https")
            {
                return remoteUri.AbsoluteUri;
            }

            var artworkPath = mediaFiles.Find("TitlePics", thumbnailFileName) ?? mediaFiles.Find("Thumbnails", thumbnailFileName);
            if (artworkPath is not null)
                return new Uri(artworkPath).AbsoluteUri;
        }

        return ResolvePlaceholderArtwork(portableRoot, iwad, title, placeholderArtworkStyle, placeholderPaths);
    }

    internal static string ResolvePlaceholderArtwork(string portableRoot, string iwad, string title, string placeholderArtworkStyle,
        IDictionary<string, string>? placeholderPaths = null)
    {
        placeholderArtworkStyle = placeholderArtworkStyle.Equals("colored", StringComparison.OrdinalIgnoreCase) ? "colored" : "grayscale";
        var lookupValue = $"{iwad} {title}".ToUpperInvariant();
        var fallbackFile = lookupValue switch
        {
            var value when value.Contains("PLUTONIA") => "plutonia.png",
            var value when value.Contains("TNT") => "tnt.png",
            var value when value.Contains("HERETIC") => "heretic.png",
            var value when value.Contains("HEXEN") => "hexen.png",
            var value when value.Contains("STRIFE") => "strife.png",
            var value when value.Contains("DOOM64") || value.Contains("DOOM 64") => "doom64.png",
            var value when value.Contains("CHEX") => "chexquest.png",
            var value when value.Contains("ULTIMATE DOOM")
                || value.Contains("DOOM.WAD")
                || value.Contains("DOOM1.WAD")
                || value.Contains("DOOM 1")
                || value.Contains("DOOM SHAREWARE")
                || value.Contains("DOOM (SHAREWARE)") => "doom.png",
            _ => "doom2.png",
        };

        var portablePlaceholder = Path.Combine(
            portableRoot,
            "Data",
            "TileImages",
            placeholderArtworkStyle,
            fallbackFile);
        if (placeholderPaths is not null && placeholderPaths.TryGetValue(portablePlaceholder, out var cached))
            return cached;
        var resolved = File.Exists(portablePlaceholder) ? new Uri(portablePlaceholder).AbsoluteUri
            : $"ms-appx:///Assets/Library/{placeholderArtworkStyle}/{fallbackFile}";
        if (placeholderPaths is not null) placeholderPaths[portablePlaceholder] = resolved;
        return resolved;
    }

    private static (string Path, bool IsScreenshot, string? TitlePic) ResolveDetailArtwork(
        CatalogMediaFiles mediaFiles,
        string? fileName,
        int? fileType,
        string fallbackArtwork)
    {
        if (string.IsNullOrWhiteSpace(fileName))
            return (fallbackArtwork, false, null);

        var directory = fileType switch
        {
            1 => "Screenshots",
            6 => "TitlePics",
            _ => null,
        };
        var path = directory is null ? null : mediaFiles.Find(directory, fileName);
        return path is not null
            ? (new Uri(path).AbsoluteUri, fileType == 1, fileType == 6 ? path : null)
            : (fallbackArtwork, false, null);
    }

    internal static bool UsesDoomPixelAspect(string path) => ReadTitlePictureAspect(path) == true;

    internal static bool? ReadTitlePictureAspect(string path)
    {
        try
        {
            // PNG dimensions live in the 24-byte header. Decoding every full
            // artwork during each catalog reload needlessly blocks large libraries.
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1))
            {
                Span<byte> header = stackalloc byte[24];
                ReadOnlySpan<byte> pngSignature = [137, 80, 78, 71, 13, 10, 26, 10];
                if (stream.ReadAtLeast(header, header.Length, false) == header.Length
                    && header[..8].SequenceEqual(pngSignature)
                    && header.Slice(12, 4).SequenceEqual("IHDR"u8))
                    return System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header[16..20]) == 320
                        && System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header[20..24]) == 200;
            }
            using var image = Image.FromFile(path);
            return image.Width == 320 && image.Height == 200;
        }
        catch (Exception exception) when (
            exception is ArgumentException
            or OutOfMemoryException
            or IOException
            or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static IReadOnlyList<string> ResolveScreenshots(
        CatalogMediaFiles mediaFiles,
        string? fileNames)
    {
        if (string.IsNullOrWhiteSpace(fileNames))
            return [];

        return fileNames
            .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(fileName => mediaFiles.Find("Screenshots", fileName))
            .OfType<string>()
            .Select(path => new Uri(path).AbsoluteUri)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private sealed class CatalogMediaFiles(string gameFileDirectory, bool bulkLoad)
    {
        private readonly Dictionary<string, HashSet<string>?> _namesByFolder = new(StringComparer.Ordinal);
        internal Dictionary<string, FileInfo> TitlePictures { get; } = new(StringComparer.Ordinal);

        internal string? Find(string folder, string fileName)
        {
            var parent = Path.Combine(gameFileDirectory, folder);
            var path = Path.Combine(parent, fileName);
            if (bulkLoad && fileName.AsSpan().IndexOfAny('\\', '/', ':') < 0)
            {
                if (!_namesByFolder.TryGetValue(folder, out var names))
                {
                    try
                    {
                        if (folder == "TitlePics")
                        {
                            names = new HashSet<string>(StringComparer.Ordinal);
                            foreach (var file in new DirectoryInfo(parent).EnumerateFiles())
                            {
                                names.Add(file.Name);
                                TitlePictures[file.FullName] = file;
                            }
                        }
                        else names = Directory.EnumerateFiles(parent).Select(Path.GetFileName)
                                .OfType<string>().ToHashSet(StringComparer.Ordinal);
                    }
                    catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
                    {
                        // Some shares allow opening known files without listing the directory.
                        names = null;
                    }
                    _namesByFolder.Add(folder, names);
                }

                if (names?.Contains(fileName) == true)
                    return path;
            }

            // Handle legacy paths, case differences and files created during this read.
            return File.Exists(path) ? path : null;
        }
    }

    private static string FormatRating(SqliteDataReader reader)
    {
        var rating = GetInt32(reader, "Rating");
        return rating > 0 ? $"{rating}/5" : "—";
    }

    private string FormatPlaytime(int minutes)
    {
        if (minutes <= 0)
            return localization.Get("UnplayedValue");
        if (minutes < 60)
            return $"{minutes} min";

        var hours = minutes / 60d;
        return $"{hours:0.#} h";
    }

    private string FormatLastPlayed(DateTime? lastPlayedAt)
    {
        if (!lastPlayedAt.HasValue)
            return localization.Get("Never");

        var date = lastPlayedAt.Value;
        var elapsed = DateTime.Now - date.ToLocalTime();
        if (elapsed.TotalDays < 1 && elapsed.TotalDays >= 0)
            return localization.Get("Today");
        if (elapsed.TotalDays < 2 && elapsed.TotalDays >= 0)
            return localization.Get("Yesterday");
        if (elapsed.TotalDays < 14 && elapsed.TotalDays >= 0)
            return localization.Format("DaysAgo", (int)elapsed.TotalDays);

        return date.ToLocalTime().ToString("d", CultureInfo.CurrentCulture);
    }

    private static bool TryParseDate(string? value, out DateTime date)
    {
        return DateTime.TryParse(
                   value,
                   CultureInfo.InvariantCulture,
                   DateTimeStyles.AssumeLocal,
                   out date)
               || DateTime.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out date);
    }

    private static DateTime? ParseNullableDate(SqliteDataReader reader, string column)
    {
        var rawValue = GetNullableString(reader, column);
        return TryParseDate(rawValue, out var date) ? date : null;
    }

    private static int GetInt32(SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal)
            ? 0
            : Convert.ToInt32(reader.GetValue(ordinal), CultureInfo.InvariantCulture);
    }

    private static int? GetNullableInt32(
        SqliteDataReader reader,
        string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal)
            ? null
            : Convert.ToInt32(
                reader.GetValue(ordinal),
                CultureInfo.InvariantCulture);
    }

    private static double GetDouble(SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal)
            ? 0
            : Convert.ToDouble(reader.GetValue(ordinal), CultureInfo.InvariantCulture);
    }

    private static IReadOnlyList<string> SplitTags(string? tags)
    {
        return string.IsNullOrWhiteSpace(tags)
            ? []
            : tags.Split(
                    '|',
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(DatabaseTextSanitizer.SingleLine)
                .Where(tag => tag.Length > 0)
                .ToArray();
    }

    private static string GetString(SqliteDataReader reader, string column)
    {
        return reader.GetString(reader.GetOrdinal(column));
    }

    private static string? GetNullableString(SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        return reader.IsDBNull(ordinal) ? null : Convert.ToString(reader.GetValue(ordinal), CultureInfo.CurrentCulture);
    }
}
