using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DoomLauncher.Modern.Core.Launch;
using Microsoft.Data.Sqlite;
using SharpCompress.Archives;
using SharpCompress.Common;

namespace DoomLauncher.WinUI.Services;

public sealed class NativeGameLaunchService(
    IDoomLauncherDatabaseLocator databaseLocator,
    IProcessStarter processStarter) : ILaunchService
{
    private static readonly HashSet<string> DehackedExtensions =
        new([".deh", ".bex"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ScreenshotExtensions =
        new([".png", ".jpg", ".jpeg", ".bmp"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> ZDoomSaveExtensions =
        new([".zds"], StringComparer.OrdinalIgnoreCase);

    public Task<GameLaunchResult> LaunchAsync(
        GameLaunchRequest request,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => LaunchCoreAsync(request, cancellationToken), cancellationToken);

    private async Task<GameLaunchResult> LaunchCoreAsync(GameLaunchRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var plan = await BuildPlanAsync(request, cancellationToken);
        var beforeCapture = SnapshotCaptureFiles(plan, cancellationToken);
        var startedAt = DateTimeOffset.Now;

        var startInfo = new ProcessStartInfo
        {
            FileName = plan.ExecutablePath,
            WorkingDirectory = plan.WorkingDirectory,
            UseShellExecute = false,
        };
        foreach (var argument in plan.Arguments)
            startInfo.ArgumentList.Add(argument);

        var innerSession = processStarter.Start(startInfo);
        await SetLastPlayedAsync(request.GameFileId, startedAt, cancellationToken);
        var session = new NativeGameLaunchSession(
            innerSession,
            async () =>
            {
                try
                {
                    await CompleteSessionAsync(
                        plan,
                        request.GameFileId,
                        startedAt,
                        beforeCapture);
                }
                finally
                {
                    TryDeleteDirectory(plan.SessionDirectory);
                }
            });
        return new GameLaunchResult(
            session,
            plan.SourcePortName);
    }

    internal sealed record Preview(string Port, string Game, string? Map, string? Skill,
        IReadOnlyList<string> Files, bool CustomOnly, bool HasExtra);

    // Reuse the native resolver, including archive membership and patch ordering.
    // Preview has its own temporary directory and never starts save/tracker sessions.
    internal Task<Preview> PreviewAsync(GameLaunchRequest request, CancellationToken token = default) =>
        Task.Run(async () =>
        {
            var plan = await BuildPlanAsync(request, token, previewOnly: true);
            try { return plan.Summary!; }
            finally { TryDeleteDirectory(plan.SessionDirectory); }
        }, token);

    private async Task<NativeLaunchPlan> BuildPlanAsync(
        GameLaunchRequest request,
        CancellationToken cancellationToken,
        bool capturePreviews = false, bool previewOnly = false)
    {
        var databasePath = databaseLocator.FindDatabase();
        var databaseDirectory = Path.GetDirectoryName(databasePath)!;
        await using var connection = await OpenAsync(databasePath, readOnly: true, cancellationToken);
        var configuration = await LibraryConfiguration.ReadAsync(connection, cancellationToken);
        var game = await LoadGameAsync(connection, request.GameFileId, cancellationToken);

        var sourcePortId = request.SourcePortId
            ?? game.SourcePortId
            ?? ParseInt(configuration.GetValueOrDefault("DefaultSourcePort"));
        if (capturePreviews)
            sourcePortId = await FindMapPreviewSourcePortAsync(connection, databaseDirectory, sourcePortId, cancellationToken)
                ?? throw new MissingLaunchDefinitionException("MapCaptureMissingUZDoom");
        await IwadVersionDetector.EnsureLoadedAsync(cancellationToken);
        var iwadId = request.IwadId ?? game.IwadId;
        await using (var own = connection.CreateCommand())
        {
            own.CommandText = """
                SELECT i.IWadID,i.FileName,COALESCE(m.Md5,''),COALESCE(m.CatalogLabel,'')
                FROM IWads i LEFT JOIN WinUI_IwadMetadata m ON m.IWadID=i.IWadID
                WHERE i.GameFileID=$game ORDER BY i.IWadID
                """;
            own.Parameters.AddWithValue("$game", game.GameFileId);
            await using var rows = await own.ExecuteReaderAsync(cancellationToken);
            int? first = null;
            var count = 0;
            while (await rows.ReadAsync(cancellationToken))
            {
                var id = rows.GetInt32(0);
                first ??= id;
                count++;
                if (IwadVersionDetector.RequiredBase(rows.GetString(1), rows.GetString(2), rows.GetString(3)) == "Hexen: Beyond Heretic")
                {
                    iwadId = id;
                    break;
                }
            }
            if (!iwadId.HasValue)
            {
                if (count > 1)
                    throw new InvalidOperationException("Mehrere IWAD-Definitionen teilen dieses Archiv. Bitte die gewünschte Basis in den Launch Options auswählen.");
                iwadId = first;
            }
        }
        iwadId ??= ParseInt(configuration.GetValueOrDefault("DefaultIWad"));
        if (!sourcePortId.HasValue)
            throw new MissingLaunchDefinitionException("MissingSourcePortAction");
        if (!iwadId.HasValue)
            throw new MissingLaunchDefinitionException("MissingIwadAction");

        var sourcePort = await LoadSourcePortAsync(
            connection,
            sourcePortId.Value,
            cancellationToken);
        var selectedIwad = await LoadIwadAsync(
            connection,
            iwadId.Value,
            cancellationToken);
        var requiredBase = IwadVersionDetector.RequiredBase(selectedIwad.InternalFileName, selectedIwad.Md5, selectedIwad.CatalogLabel);
        var hasBaseDependency = requiredBase.Length > 0;
        var baseIwad = hasBaseDependency
            ? await LoadIwadDependencyAsync(connection, requiredBase, cancellationToken)
                ?? throw new InvalidOperationException($"{selectedIwad.InternalFileName} benötigt {requiredBase}.")
            : selectedIwad;
        var gameDirectory = ResolvePath(
            databaseDirectory,
            configuration.GetValueOrDefault("GameFileDirectory", "Data"));
        var tempDirectory = ResolvePath(
            databaseDirectory,
            configuration.GetValueOrDefault("TempDirectory", "Data\\Temp"));
        var screenshotDirectory = ResolvePath(
            databaseDirectory,
            configuration.GetValueOrDefault(
                "ScreenshotDirectory",
                "Data\\Screenshots"));
        var sourcePortDirectory = ResolvePath(databaseDirectory, sourcePort.Directory);
        var executablePath = Path.Combine(sourcePortDirectory, sourcePort.Executable);
        if (!File.Exists(executablePath))
        {
            if (capturePreviews) throw new MissingLaunchDefinitionException("MapCaptureMissingUZDoom");
            throw new FileNotFoundException("Die Sourceport-EXE wurde nicht gefunden.", executablePath);
        }

        var sessionDirectory = Path.Combine(
            previewOnly ? Path.GetTempPath() : tempDirectory,
            previewOnly ? "DoomLauncher-Preview" : "WinUI-Sessions",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(sessionDirectory);

        try
        {
            var supportedExtensions = SplitValues(sourcePort.SupportedExtensions)
                .Select(NormalizeExtension)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var iwadPath = await PrepareIwadAsync(
                databaseDirectory,
                gameDirectory,
                sessionDirectory,
                baseIwad,
                cancellationToken);

            var storedSettings = MergeSettings(game);
            var settings = storedSettings with
            {
                Map = request.Map ?? storedSettings.Map,
                Skill = request.Skill ?? storedSettings.Skill,
            };
            if (request.Multiplayer is not null) settings = settings with { Map = request.Map, Skill = request.Skill, Files = null, FilesIwad = null, FilesSourcePort = null, SpecificFiles = null, ExtraParameters = null, ExtraParametersOnly = false };
            var modLoadOrder = capturePreviews || request.Multiplayer is not null ? null : request.ModLoadOrder;
            if (modLoadOrder is not null)
            {
                if (settings.ExtraParametersOnly)
                    throw new MissingLaunchDefinitionException("ModLoadOrderExtraParametersOnly");
                if (!modLoadOrder.Contains(game.GameFileId) || modLoadOrder.Count != modLoadOrder.Distinct().Count())
                    throw new MissingLaunchDefinitionException("ModLoadOrderInvalid");
            }
            var launchFiles = new List<string>();
            if (hasBaseDependency)
            {
                launchFiles.Add(await PrepareIwadAsync(
                    databaseDirectory,
                    gameDirectory,
                    sessionDirectory,
                    selectedIwad,
                    cancellationToken));
            }
            if (request.Multiplayer is null)
            {
                foreach (var id in modLoadOrder ?? [game.GameFileId])
                {
                    if (id == selectedIwad.GameFileId)
                        continue;

                    if (id == game.GameFileId)
                    {
                        var specificFiles = SplitValues(settings.SpecificFiles);
                        launchFiles.AddRange(await PrepareGameArchiveAsync(
                            Path.Combine(gameDirectory, game.FileName), sessionDirectory, supportedExtensions,
                            specificFiles, cancellationToken, archive => PrepareReferencedModIwadAsync(connection,
                                gameDirectory, sessionDirectory, archive, specificFiles, cancellationToken)));
                        continue;
                    }

                    var mod = await LoadGameAsync(connection, id, cancellationToken);
                    if (mod.IsRegisteredGame)
                        throw new MissingLaunchDefinitionException("ModLoadOrderInvalid");
                    launchFiles.AddRange(await PrepareGameArchiveAsync(Path.Combine(gameDirectory, mod.FileName),
                        sessionDirectory, supportedExtensions, SplitValues(mod.SpecificFiles), cancellationToken));
                }
            }

            if (request.Multiplayer?.Mods is { } networkFiles)
                foreach (var file in networkFiles)
                {
                    var networkMod = await LoadGameAsync(connection, file.GameFileId, cancellationToken);
                    launchFiles.AddRange(await PrepareGameArchiveAsync(Path.Combine(gameDirectory, networkMod.FileName), sessionDirectory,
                        supportedExtensions, string.IsNullOrEmpty(file.InternalName) ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                            : new HashSet<string>(new[] { file.InternalName }, StringComparer.OrdinalIgnoreCase), cancellationToken));
                }

            var additionalNames = SplitValues(settings.Files)
                .Concat(SplitValues(settings.FilesSourcePort))
                .Concat(SplitValues(settings.FilesIwad))
                .Concat(request.Multiplayer is null ? SplitValues(sourcePort.SettingsFiles) : [])
                .Distinct(StringComparer.OrdinalIgnoreCase);
            foreach (var additionalName in additionalNames)
            {
                var additional = await FindGameFileAsync(
                    connection,
                    additionalName,
                    cancellationToken);
                if (additional is null || additional.GameFileId == game.GameFileId
                    || modLoadOrder?.Contains(additional.GameFileId) == true)
                    continue;
                launchFiles.AddRange(await PrepareGameArchiveAsync(
                    Path.Combine(gameDirectory, additional.FileName),
                    sessionDirectory,
                    supportedExtensions,
                    new HashSet<string>(StringComparer.OrdinalIgnoreCase),
                    cancellationToken));
            }

            var distinctFiles = launchFiles.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var arguments = BuildArguments(
                capturePreviews ? sourcePort with { ExtraParameters = "", FileOption = "-file" }
                    : request.Multiplayer is null ? sourcePort : sourcePort with { ExtraParameters = "" },
                iwadPath,
                distinctFiles,
                capturePreviews ? settings with { Map = null, Skill = null, ExtraParameters = null, ExtraParametersOnly = false }
                    : settings).ToList();
            MapTrackingContext? mapTracking = null;
            if (!previewOnly && !capturePreviews && request.Multiplayer is null && !settings.ExtraParametersOnly
                && !arguments.Any(argument => argument.Equals("+logfile", StringComparison.OrdinalIgnoreCase)
                    || argument.Equals("-logfile", StringComparison.OrdinalIgnoreCase)))
            {
                mapTracking = await MapTrackingService.PrepareAsync(executablePath, sessionDirectory,
                    Path.Combine(gameDirectory, game.FileName), iwadPath, cancellationToken);
                if (mapTracking is not null)
                {
                    // Append to the existing -file group; adding a second group
                    // is not handled consistently by all compatible engines.
                    var fileIndex = arguments.IndexOf("-file");
                    if (fileIndex < 0) arguments.InsertRange(2, ["-file", mapTracking.HelperPath]);
                    else
                    {
                        var end = fileIndex + 1;
                        while (end < arguments.Count && !arguments[end].StartsWith('-') && !arguments[end].StartsWith('+')) end++;
                        arguments.Insert(end, mapTracking.HelperPath);
                    }
                    arguments.AddRange(["+logfile", mapTracking.LogPath, "+set", "dl667_track_session", mapTracking.SessionToken]);
                }
            }
            ManagedSaveContext? managedSaves = null;
            if (!previewOnly && !capturePreviews && SaveGameService.SupportsManagedSaves(sourcePort.Executable)
                && File.Exists(Path.Combine(gameDirectory, game.FileName)) && launchFiles.All(File.Exists))
            {
                managedSaves = await SaveGameService.PrepareAsync(databaseDirectory, game.FileName,
                    Path.Combine(gameDirectory, game.FileName), executablePath, sourcePort.Name,
                    iwadPath, launchFiles, settings.ExtraParameters ?? "", cancellationToken);
                arguments.AddRange(["-savedir", managedSaves.Directory]);
                if (request.SaveGamePath is not null)
                {
                    await SaveGameService.ValidateResumeAsync(managedSaves, request.SaveGamePath, request.AllowUnverifiedSave, cancellationToken);
                    arguments.AddRange(["-loadgame", SaveGameService.BuildLoadGameArgument(managedSaves.Directory, request.SaveGamePath)]);
                }
            }
            else if (request.SaveGamePath is not null) throw new InvalidOperationException("This source port has no supported managed-save adapter.");
            if (request.Multiplayer is not null) arguments.AddRange(MultiplayerService.BuildLaunchArguments(sourcePort.Executable, request.Multiplayer));
            var screenshotCaptureDirectories =
                sourcePort.ScreenshotSupport.Equals(
                    "None",
                    StringComparison.OrdinalIgnoreCase)
                    ? []
                    : BuildCaptureDirectories(
                        sourcePortDirectory,
                        sourcePort.Name,
                        sourcePort.ScreenshotDirectories,
                        configuration.GetValueOrDefault("ScreenshotCaptureDirectories"),
                        includeKnownDefaults: sourcePort.ScreenshotSupport.Equals(
                            "Auto",
                            StringComparison.OrdinalIgnoreCase));
            var statisticsCaptureDirectories = sourcePort.StatisticsAdapter.Equals(
                    "None",
                    StringComparison.OrdinalIgnoreCase)
                ? []
                : BuildCaptureDirectories(
                    sourcePortDirectory,
                    sourcePort.Name,
                        sourcePort.StatisticsDirectories,
                        configuration.GetValueOrDefault("ScreenshotCaptureDirectories"),
                    includeKnownDefaults: true);
            if (managedSaves is not null) statisticsCaptureDirectories = statisticsCaptureDirectories.Append(managedSaves.Directory).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return new NativeLaunchPlan(
                databasePath,
                executablePath,
                sourcePortDirectory,
                sourcePort.Name,
                sourcePort.SourcePortId,
                arguments,
                sessionDirectory,
                screenshotDirectory,
                screenshotCaptureDirectories,
                statisticsCaptureDirectories,
                SplitValues(sourcePort.ScreenshotExtensions)
                    .Select(NormalizeExtension)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase)
                    is { Count: > 0 } screenshotExtensions
                        ? screenshotExtensions
                        : ScreenshotExtensions,
                SplitValues(sourcePort.SaveGameExtensions)
                    .Select(NormalizeExtension)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase)
                    is { Count: > 0 } saveGameExtensions
                        ? saveGameExtensions
                        : ZDoomSaveExtensions,
                sourcePort.StatisticsAdapter,
                ParseBool(configuration.GetValueOrDefault("ImportScreenshots"), true)
                    && !sourcePort.ScreenshotSupport.Equals(
                        "None",
                        StringComparison.OrdinalIgnoreCase),
                ParseBool(configuration.GetValueOrDefault("DeleteScreenshotsAfterImport"), false), managedSaves, mapTracking,
                previewOnly ? new Preview(sourcePort.Name, Path.GetFileName(iwadPath), settings.Map, settings.Skill,
                    settings.ExtraParametersOnly ? [] : arguments.Where(distinctFiles.Contains).Select(path => Path.GetFileName(path)).ToArray(),
                    settings.ExtraParametersOnly, !string.IsNullOrWhiteSpace(settings.ExtraParameters)
                        || !string.IsNullOrWhiteSpace(sourcePort.ExtraParameters)) : null);
        }
        catch
        {
            TryDeleteDirectory(sessionDirectory);
            throw;
        }
    }

    internal async Task<bool> IsMapPreviewSourcePortAvailableAsync(CancellationToken token)
    {
        var database = databaseLocator.FindDatabase();
        await using var connection = await OpenAsync(database, readOnly: true, token);
        return await FindMapPreviewSourcePortAsync(connection, Path.GetDirectoryName(database)!, null, token) is not null;
    }

    private static async Task<int?> FindMapPreviewSourcePortAsync(SqliteConnection connection, string databaseDirectory,
        int? preferredPort, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT SourcePortID, Directory, Executable FROM SourcePorts
            WHERE lower(Executable) = 'uzdoom.exe' AND COALESCE(Archived, 0) = 0
            ORDER BY CASE WHEN SourcePortID = $current THEN 0 ELSE 1 END, SourcePortID
            """;
        command.Parameters.AddWithValue("$current", preferredPort ?? (object)DBNull.Value);
        await using var ports = await command.ExecuteReaderAsync(token);
        while (await ports.ReadAsync(token))
        {
            if (ports.IsDBNull(1)) continue;
            var directory = ResolvePath(databaseDirectory, ports.GetString(1));
            if (File.Exists(Path.Combine(directory, ports.GetString(2)))) return ports.GetInt32(0);
        }
        return null;
    }

    internal string GetMapPreviewGameDirectory(int gameFileId) =>
        MapPreviewCapture.GameDirectory(databaseLocator.FindDatabase(), gameFileId);

    internal string GetMapPreviewDirectory(int gameFileId, string archivePath) =>
        MapPreviewCapture.ArchiveDirectory(databaseLocator.FindDatabase(), gameFileId, archivePath);

    internal async Task<MapPreviewCaptureResult> CaptureMapPreviewsAsync(GameLaunchRequest request, string archivePath,
        IReadOnlyList<string> maps, IProgress<MapPreviewCaptureProgress> progress, CancellationToken token)
    {
        var destination = GetMapPreviewDirectory(request.GameFileId, archivePath);
        if (MapPreviewCapture.GetCachedResult(destination, maps) is { } cached)
        {
            token.ThrowIfCancellationRequested();
            progress.Report(new(cached.Completed, cached.Total));
            return cached;
        }
        var plan = await BuildPlanAsync(request, token, capturePreviews: true).ConfigureAwait(false);
        try
        {
            return await MapPreviewCapture.RunAsync(plan.ExecutablePath, plan.Arguments, plan.SessionDirectory,
                destination, maps, progress, token).ConfigureAwait(false);
        }
        finally { TryDeleteDirectory(plan.SessionDirectory); }
    }

    private static IReadOnlyList<string> BuildArguments(
        SourcePortRow sourcePort,
        string iwadPath,
        IReadOnlyList<string> launchFiles,
        EffectiveSettings settings)
    {
        if (settings.ExtraParametersOnly)
            return Tokenize(settings.ExtraParameters);

        var arguments = new List<string> { "-iwad", iwadPath };
        var regularFiles = launchFiles
            .Where(path => !DehackedExtensions.Contains(Path.GetExtension(path)))
            .ToArray();
        var dehackedFiles = launchFiles
            .Where(path => DehackedExtensions.Contains(Path.GetExtension(path)))
            .ToArray();
        if (regularFiles.Length > 0)
        {
            arguments.Add("-file");
            arguments.AddRange(regularFiles);
        }
        if (dehackedFiles.Length > 0)
        {
            arguments.Add("-deh");
            arguments.AddRange(dehackedFiles);
        }
        if (!string.IsNullOrWhiteSpace(settings.Map))
            arguments.AddRange(BuildMapArguments(settings.Map));
        if (!string.IsNullOrWhiteSpace(settings.Skill))
        {
            arguments.Add("-skill");
            arguments.Add(settings.Skill);
        }
        arguments.AddRange(Tokenize(settings.ExtraParameters));
        arguments.AddRange(Tokenize(sourcePort.ExtraParameters));
        return arguments;
    }

    private static IReadOnlyList<string> BuildMapArguments(string map)
    {
        map = DatabaseTextSanitizer.SingleLine(map).ToUpperInvariant();
        if (System.Text.RegularExpressions.Regex.IsMatch(map, "^E\\dM\\d$"))
            return ["-warp", map[1].ToString(), map[3].ToString()];
        if (System.Text.RegularExpressions.Regex.IsMatch(map, "^MAP\\d\\d$"))
            return ["-warp", int.Parse(map[3..], CultureInfo.InvariantCulture).ToString()];
        return ["+map", map];
    }

    private async Task CompleteSessionAsync(
        NativeLaunchPlan plan,
        int gameFileId,
        DateTimeOffset startedAt,
        CaptureSnapshot beforeCapture)
    {
        var endedAt = DateTimeOffset.Now;
        var elapsedMinutes = Convert.ToInt32((endedAt - startedAt).TotalMinutes);
        await using var connection = await OpenAsync(
            plan.DatabasePath,
            readOnly: false,
            CancellationToken.None);
        await using (var command = connection.CreateCommand())
        {
            command.CommandText =
                """
                UPDATE GameFiles
                SET MinutesPlayed = COALESCE(MinutesPlayed, 0) + $minutes,
                    LastPlayed = $lastPlayed,
                    IsSyncNeeded = 1
                WHERE GameFileID = $gameFileId;
                """;
            command.Parameters.AddWithValue("$minutes", elapsedMinutes);
            command.Parameters.AddWithValue(
                "$lastPlayed",
                endedAt.LocalDateTime.ToString(
                    "yyyy-MM-dd HH:mm:ss.fffffff",
                    CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$gameFileId", gameFileId);
            await command.ExecuteNonQueryAsync();
        }

        var afterCapture = SnapshotCaptureFiles(plan, CancellationToken.None);
        if (plan.ManagedSaves is not null) await SaveGameService.RecordSessionAsync(plan.ManagedSaves);
        if (plan.MapTracking is not null)
            await MapTrackingService.ImportAsync(plan.MapTracking, new LibraryFeatureStore(databaseLocator), gameFileId);
        foreach (var saveGame in ChangedCaptureFiles(beforeCapture.SaveGames, afterCapture.SaveGames))
        {
            await TryImportZDoomStatisticsAsync(connection, saveGame, gameFileId, plan.SourcePortId);
        }

        if (!plan.ImportScreenshots)
            return;
        var newScreenshots = ChangedCaptureFiles(beforeCapture.Screenshots, afterCapture.Screenshots);
        if (newScreenshots.Length == 0)
            return;

        Directory.CreateDirectory(plan.ScreenshotDirectory);
        using var addedFiles = new FileChangeJournal(Path.GetDirectoryName(plan.DatabasePath)!, "Media");
        var imported = new List<string>();
        await using var transaction = await connection.BeginTransactionAsync();
        var nextOrder = 0;
        await using (var order = connection.CreateCommand())
        {
            order.Transaction = (SqliteTransaction)transaction;
            order.CommandText =
                """
                SELECT COALESCE(MAX(FileOrder), -1) + 1
                FROM Files
                WHERE GameFileID=$gameFileId AND FileTypeID=1;
                """;
            order.Parameters.AddWithValue("$gameFileId", gameFileId);
            nextOrder = Convert.ToInt32(
                await order.ExecuteScalarAsync(),
                CultureInfo.InvariantCulture);
        }
        foreach (var screenshot in newScreenshots)
        {
            if (!File.Exists(screenshot)) continue;
            var destinationName =
                $"{Guid.NewGuid():N}{Path.GetExtension(screenshot).ToLowerInvariant()}";
            var destinationPath = Path.Combine(plan.ScreenshotDirectory, destinationName);
            addedFiles.Create(destinationPath, () => File.Copy(screenshot, destinationPath, overwrite: false));
            await using var command = connection.CreateCommand();
            command.Transaction = (SqliteTransaction)transaction;
            command.CommandText =
                """
                INSERT INTO Files
                    (GameFileID, FileName, DateCreated, FileTypeID, SourcePortID,
                     OriginalFileName, OriginalFilePath, FileOrder, IsMain)
                VALUES
                    ($gameFileId, $fileName, $created, 1, $sourcePortId,
                     $originalName, $originalPath, $fileOrder, 0);
                """;
            command.Parameters.AddWithValue("$gameFileId", gameFileId);
            command.Parameters.AddWithValue("$fileName", destinationName);
            command.Parameters.AddWithValue(
                "$created",
                File.GetCreationTime(screenshot).ToString(
                    "yyyy-MM-dd HH:mm:ss.fffffff",
                    CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$sourcePortId", plan.SourcePortId);
            command.Parameters.AddWithValue("$originalName", Path.GetFileName(screenshot));
            command.Parameters.AddWithValue("$originalPath", screenshot);
            command.Parameters.AddWithValue("$fileOrder", nextOrder++);
            await command.ExecuteNonQueryAsync();
            imported.Add(screenshot);
        }
        await transaction.CommitAsync();
        addedFiles.Commit();
        if (plan.DeleteImportedScreenshots)
            foreach (var screenshot in imported)
                try { File.Delete(screenshot); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                { Trace.TraceWarning("Imported screenshot retained: {0}", error.Message); }
    }

    private async Task SetLastPlayedAsync(
        int gameFileId,
        DateTimeOffset startedAt,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenAsync(
            databaseLocator.FindDatabase(),
            readOnly: false,
            cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            UPDATE GameFiles
            SET LastPlayed = $lastPlayed, IsSyncNeeded = 1
            WHERE GameFileID = $gameFileId;
            """;
        command.Parameters.AddWithValue(
            "$lastPlayed",
            startedAt.LocalDateTime.ToString(
                "yyyy-MM-dd HH:mm:ss.fffffff",
                CultureInfo.InvariantCulture));
        command.Parameters.AddWithValue("$gameFileId", gameFileId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<string?> PrepareReferencedModIwadAsync(SqliteConnection connection, string gameDirectory,
        string sessionDirectory, ZipArchive zip, IReadOnlySet<string> specificFiles, CancellationToken token)
    {
        if (specificFiles.Count == 0) return null;
        var entry = zip.GetEntry("DoomLauncher667.IwadReference.json");
        if (entry is null) return null;
        if (entry.Length is <= 0 or > 4096) throw new InvalidDataException("Invalid mod IWAD reference.");
        await using var referenceStream = entry.Open();
        var reference = await JsonSerializer.DeserializeAsync<ModIwadReference>(referenceStream, cancellationToken: token);
        if (reference is null || string.IsNullOrWhiteSpace(reference.FileName)
            || reference.FileName != Path.GetFileName(reference.FileName) || reference.FileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || !reference.FileName.EndsWith(".wad", StringComparison.OrdinalIgnoreCase)
            || !IsHexDigest(reference.Md5, 32) || !IsHexDigest(reference.Sha256, 64))
            throw new InvalidDataException("Invalid mod IWAD reference.");

        // A saved explicit file selection opts in to resolving the missing member locally.
        if (!specificFiles.Contains(reference.FileName) || zip.Entries.Any(file => file.Name.Equals(reference.FileName, StringComparison.OrdinalIgnoreCase)))
            return null;
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT g.FileName, i.FileName FROM WinUI_IwadMetadata m
            JOIN IWads i ON i.IWadID=m.IWadID JOIN GameFiles g ON g.GameFileID=i.GameFileID
            WHERE m.Md5=$md5 COLLATE NOCASE ORDER BY i.IWadID;
            """;
        command.Parameters.AddWithValue("$md5", reference.Md5);
        await using var matches = await command.ExecuteReaderAsync(token);
        while (await matches.ReadAsync(token))
        {
            var source = Path.Combine(gameDirectory, Environment.ExpandEnvironmentVariables(matches.GetString(0)));
            if (!File.Exists(source)) continue;
            await using var input = await IwadVersionDetector.OpenIwadStreamAsync(source, matches.GetString(1), token);
            var digest = Convert.ToHexString(await SHA256.HashDataAsync(input, token));
            if (!digest.Equals(reference.Sha256, StringComparison.OrdinalIgnoreCase)) continue;
            input.Position = 0;
            var target = Path.Combine(sessionDirectory, reference.FileName);
            await using var output = File.Create(target);
            await input.CopyToAsync(output, token);
            return target;
        }
        throw new MissingLaunchDefinitionException("ModReferencedIwadMissing");
    }

    private sealed record ModIwadReference(string FileName, string Md5, string Sha256);

    private static bool IsHexDigest(string? digest, int length) => digest?.Length == length && digest.All(Uri.IsHexDigit);

    private static async Task<IReadOnlyList<string>> PrepareGameArchiveAsync(
        string archivePath,
        string sessionDirectory,
        IReadOnlySet<string> supportedExtensions,
        IReadOnlySet<string> specificFiles,
        CancellationToken cancellationToken,
        Func<ZipArchive, Task<string?>>? prepareReferencedIwad = null)
    {
        if (!File.Exists(archivePath) && !Directory.Exists(archivePath))
            throw new FileNotFoundException("Eine Mod-Datei wurde nicht gefunden.", archivePath);
        if (Directory.Exists(archivePath))
            return [archivePath];
        var extension = Path.GetExtension(archivePath);
        var container = extension.ToLowerInvariant() is ".zip" or ".7z" or ".rar" or ".pk3" or ".ipk3" or ".pk7" or ".pke";
        if (supportedExtensions.Contains(extension) && (specificFiles.Count == 0 || !container))
            return [archivePath];

        var output = Path.Combine(
            sessionDirectory,
            Path.GetFileNameWithoutExtension(archivePath)
                + "-"
                + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(output);
        var result = new List<string>();
        if (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".pk3", StringComparison.OrdinalIgnoreCase) || extension.Equals(".ipk3", StringComparison.OrdinalIgnoreCase) || extension.Equals(".pke", StringComparison.OrdinalIgnoreCase))
        {
            using var archive = ZipFile.OpenRead(archivePath);
            if (prepareReferencedIwad is not null && await prepareReferencedIwad(archive) is { } reference)
                result.Add(reference);
            foreach (var entry in archive.Entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(entry.Name)
                    || !ShouldExtract(entry.FullName, supportedExtensions, specificFiles))
                {
                    continue;
                }
                var destination = UniqueDestination(output, entry.Name);
                entry.ExtractToFile(destination);
                result.Add(destination);
            }
        }
        else if (extension.Equals(".7z", StringComparison.OrdinalIgnoreCase) || extension.Equals(".pk7", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".rar", StringComparison.OrdinalIgnoreCase))
        {
            using var archive = ArchiveFactory.OpenArchive(archivePath);
            foreach (var entry in archive.Entries.Where(entry => !entry.IsDirectory))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!ShouldExtract(entry.Key ?? string.Empty, supportedExtensions, specificFiles))
                    continue;
                var entryName = Path.GetFileName(entry.Key ?? string.Empty);
                if (entryName.Length == 0)
                    continue;
                var destination = UniqueDestination(output, entryName);
                entry.WriteToFile(
                    destination,
                    new ExtractionOptions
                    {
                        ExtractFullPath = false,
                        Overwrite = false,
                    });
                result.Add(destination);
            }
        }
        else
        {
            throw new NotSupportedException(
                $"Das Archivformat {extension} kann nicht nativ gestartet werden.");
        }
        if (result.Count == 0)
            throw new InvalidDataException(
                $"Das Archiv {Path.GetFileName(archivePath)} enthält keine für den Sourceport geeigneten Dateien.");
        return result;
    }

    private static async Task<string> PrepareIwadAsync(
        string databaseDirectory,
        string gameDirectory,
        string sessionDirectory,
        IwadRow iwad,
        CancellationToken cancellationToken)
    {
        var configuredArchive = Environment.ExpandEnvironmentVariables(
            iwad.ArchiveFileName.Trim());
        var archivePath = Path.IsPathFullyQualified(configuredArchive)
            ? Path.GetFullPath(configuredArchive)
            : Path.GetFullPath(Path.Combine(gameDirectory, configuredArchive));
        if (!File.Exists(archivePath))
            throw new FileNotFoundException("Das IWAD-Archiv wurde nicht gefunden.", archivePath);
        if (Path.GetExtension(archivePath).Equals(".wad", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(archivePath).Equals(
                iwad.InternalFileName,
                StringComparison.OrdinalIgnoreCase))
        {
            return archivePath;
        }

        var output = Path.Combine(sessionDirectory, "IWAD");
        Directory.CreateDirectory(output);
        if (Path.GetExtension(archivePath).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            using var archive = ZipFile.OpenRead(archivePath);
            var entry = archive.Entries.FirstOrDefault(item =>
                Path.GetFileName(item.FullName).Equals(
                    iwad.InternalFileName,
                    StringComparison.OrdinalIgnoreCase));
            if (entry is null)
                throw new InvalidDataException(
                    $"IWAD {iwad.InternalFileName} wurde in {iwad.ArchiveFileName} nicht gefunden.");
            var destination = Path.Combine(output, Path.GetFileName(iwad.InternalFileName));
            entry.ExtractToFile(destination);
            return destination;
        }

        using var compressed = ArchiveFactory.OpenArchive(archivePath);
        var compressedEntry = compressed.Entries.FirstOrDefault(item =>
            !item.IsDirectory
            && Path.GetFileName(item.Key ?? string.Empty).Equals(
                iwad.InternalFileName,
                StringComparison.OrdinalIgnoreCase));
        if (compressedEntry is null)
            throw new InvalidDataException(
                $"IWAD {iwad.InternalFileName} wurde in {iwad.ArchiveFileName} nicht gefunden.");
        var extracted = Path.Combine(output, Path.GetFileName(iwad.InternalFileName));
        compressedEntry.WriteToFile(
            extracted,
            new ExtractionOptions { ExtractFullPath = false, Overwrite = false });
        await Task.CompletedTask;
        return extracted;
    }

    private static bool ShouldExtract(
        string entryName,
        IReadOnlySet<string> supportedExtensions,
        IReadOnlySet<string> specificFiles)
    {
        if (specificFiles.Count > 0)
            return specificFiles.Any(file =>
                file.Equals(entryName, StringComparison.OrdinalIgnoreCase)
                || Path.GetFileName(file).Equals(
                    Path.GetFileName(entryName),
                    StringComparison.OrdinalIgnoreCase));
        return supportedExtensions.Contains(Path.GetExtension(entryName));
    }

    private static string UniqueDestination(string directory, string fileName)
    {
        fileName = Path.GetFileName(fileName);
        var destination = Path.Combine(directory, fileName);
        for (var suffix = 2; File.Exists(destination); suffix++)
        {
            destination = Path.Combine(
                directory,
                $"{Path.GetFileNameWithoutExtension(fileName)}-{suffix}{Path.GetExtension(fileName)}");
        }
        return destination;
    }

    private static string[] ChangedCaptureFiles(IReadOnlyDictionary<string, FileStamp> before,
        IReadOnlyDictionary<string, FileStamp> after) => after
        .Where(pair => !before.TryGetValue(pair.Key, out var previous) || previous != pair.Value)
        .Select(pair => pair.Key).ToArray();

    private static CaptureSnapshot SnapshotCaptureFiles(NativeLaunchPlan plan, CancellationToken token)
    {
        var screenshotDirectories = new HashSet<string>(plan.ImportScreenshots ? plan.ScreenshotCaptureDirectories : [], StringComparer.OrdinalIgnoreCase);
        var saveDirectories = new HashSet<string>(plan.StatisticsAdapter.Equals("ZDoomSave", StringComparison.OrdinalIgnoreCase)
            ? plan.StatisticsCaptureDirectories : [], StringComparer.OrdinalIgnoreCase);
        var screenshots = new Dictionary<string, FileStamp>(StringComparer.OrdinalIgnoreCase);
        var saves = new Dictionary<string, FileStamp>(StringComparer.OrdinalIgnoreCase);
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
        foreach (var directory in screenshotDirectories.Union(saveDirectories, StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            if (!Directory.Exists(directory)) continue;
            var scanScreenshots = screenshotDirectories.Contains(directory);
            var scanSaves = saveDirectories.Contains(directory);
            try
            {
                foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*", options))
                {
                    token.ThrowIfCancellationRequested();
                    var screenshot = scanScreenshots && plan.ScreenshotExtensions.Contains(file.Extension);
                    var save = scanSaves && plan.SaveGameExtensions.Contains(file.Extension);
                    if (!screenshot && !save) continue;
                    var stamp = new FileStamp(file.Length, file.LastWriteTimeUtc);
                    if (screenshot) screenshots[file.FullName] = stamp;
                    if (save) saves[file.FullName] = stamp;
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        return new CaptureSnapshot(screenshots, saves);
    }

    private static IReadOnlyList<string> BuildCaptureDirectories(
        string sourcePortDirectory,
        string sourcePortName,
        string? capabilityDirectories,
        string? globallyConfiguredDirectories,
        bool includeKnownDefaults)
    {
        var user = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var localAppData = Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData);
        var engineNames = new[]
        {
            sourcePortName,
            "GZDoom",
            "UZDoom",
            "VKDoom",
            "LZDoom",
            "QZDoom",
            "ZDoom",
            "Zandronum",
            "Skulltag",
            "Eternity",
            "Doom Retro",
            "Woof",
            "DSDA-Doom",
            "Crispy Doom",
            "Chocolate Doom",
        }.Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var configured = SplitValues(capabilityDirectories)
            .Concat(SplitValues(globallyConfiguredDirectories));
        var defaults = new List<string> { sourcePortDirectory };
        if (includeKnownDefaults)
        {
            defaults.AddRange(engineNames.Select(name =>
                Path.Combine(user, "Pictures", "Screenshots", name)));
            defaults.AddRange(engineNames.Select(name =>
                Path.Combine(documents, "My Games", name)));
            defaults.AddRange(engineNames.Select(name =>
                Path.Combine(user, "Saved Games", name)));
            defaults.AddRange(engineNames.Select(name =>
                Path.Combine(appData, name)));
            defaults.AddRange(engineNames.Select(name =>
                Path.Combine(localAppData, name)));
        }
        return configured
            .Concat(defaults)
            .Select(path => Environment.ExpandEnvironmentVariables(path))
            .Select(path => Path.IsPathFullyQualified(path)
                ? path
                : Path.Combine(sourcePortDirectory, path))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static async Task TryImportZDoomStatisticsAsync(
        SqliteConnection connection,
        string saveGamePath,
        int gameFileId,
        int sourcePortId)
    {
        try
        {
            using var archive = ZipFile.OpenRead(saveGamePath);
            var globals = archive.Entries.FirstOrDefault(entry =>
                entry.Name.Equals("globals.json", StringComparison.OrdinalIgnoreCase));
            if (globals is null)
                return;
            await using var stream = globals.Open();
            using var document = await JsonDocument.ParseAsync(stream);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("statistics", out var statistics)
                || statistics.ValueKind != JsonValueKind.Object
                || !statistics.TryGetProperty("levels", out var levels)
                || levels.ValueKind != JsonValueKind.Array)
            {
                return;
            }
            var skill = TryReadZDoomSkill(root);
            foreach (var level in levels.EnumerateArray())
            {
                if (level.ValueKind != JsonValueKind.Object)
                    continue;
                var mapName = JsonString(level, "levelname");
                if (string.IsNullOrWhiteSpace(mapName))
                    continue;
                var killCount = JsonInt(level, "killcount");
                var totalKills = JsonInt(level, "totalkills");
                var secretCount = JsonInt(level, "secretcount");
                var totalSecrets = JsonInt(level, "totalsecrets");
                var itemCount = JsonInt(level, "itemcount");
                var totalItems = JsonInt(level, "totalitems");
                var levelTime = JsonInt(level, "leveltime") / 35d;
                await using var command = connection.CreateCommand();
                command.CommandText =
                    """
                    INSERT INTO Stats
                        (GameFileID, KillCount, TotalKills, SecretCount,
                         TotalSecrets, LevelTime, ItemCount, TotalItems,
                         SourcePortID, MapName, RecordTime, Skill)
                    SELECT $gameFileId, $killCount, $totalKills, $secretCount,
                           $totalSecrets, $levelTime, $itemCount, $totalItems,
                           $sourcePortId, $mapName, $recordTime, $skill
                    WHERE NOT EXISTS (
                        SELECT 1 FROM Stats
                        WHERE GameFileID=$gameFileId
                          AND SourcePortID=$sourcePortId
                          AND MapName=$mapName
                          AND KillCount=$killCount
                          AND TotalKills=$totalKills
                          AND SecretCount=$secretCount
                          AND TotalSecrets=$totalSecrets
                          AND ItemCount=$itemCount
                          AND TotalItems=$totalItems
                    );
                    """;
                command.Parameters.AddWithValue("$gameFileId", gameFileId);
                command.Parameters.AddWithValue("$killCount", killCount);
                command.Parameters.AddWithValue("$totalKills", totalKills);
                command.Parameters.AddWithValue("$secretCount", secretCount);
                command.Parameters.AddWithValue("$totalSecrets", totalSecrets);
                command.Parameters.AddWithValue("$levelTime", levelTime);
                command.Parameters.AddWithValue("$itemCount", itemCount);
                command.Parameters.AddWithValue("$totalItems", totalItems);
                command.Parameters.AddWithValue("$sourcePortId", sourcePortId);
                command.Parameters.AddWithValue("$mapName", mapName);
                command.Parameters.AddWithValue(
                    "$recordTime",
                    File.GetLastWriteTime(saveGamePath).ToString(
                        "yyyy-MM-dd HH:mm:ss.fffffff",
                        CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("$skill", skill ?? (object)DBNull.Value);
                await command.ExecuteNonQueryAsync();
            }
        }
        catch (Exception exception)
            when (exception is IOException
                or InvalidDataException
                or JsonException
                or SqliteException)
        {
            // Statistics are optional. A malformed or still-locked save game
            // must never turn a successful play session into a launcher error.
        }
    }

    private static int? TryReadZDoomSkill(JsonElement root)
    {
        if (root.TryGetProperty("servercvars", out var cvars)
            && cvars.ValueKind == JsonValueKind.Object
            && cvars.TryGetProperty("skill", out var skill)
            && TryReadJsonInt32(skill, out var numeric))
        {
            return numeric + 1;
        }
        if (root.TryGetProperty("importantcvars", out var important)
            && important.ValueKind == JsonValueKind.String)
        {
            var parts = important.GetString()!.Split('\\');
            for (var index = 0; index + 1 < parts.Length; index++)
            {
                if (parts[index].Equals("skill", StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(parts[index + 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var legacySkill))
                    return legacySkill + 1;
            }
        }
        return null;
    }

    private static int JsonInt(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && TryReadJsonInt32(value, out var numeric)
            ? numeric
            : 0;

    private static bool TryReadJsonInt32(JsonElement element, out int numeric)
    {
        if (element.ValueKind == JsonValueKind.Number)
            return element.TryGetInt32(out numeric);

        numeric = 0;
        return element.ValueKind == JsonValueKind.String
            && int.TryParse(element.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out numeric);
    }

    private static string JsonString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value)
            ? value.ToString()
            : string.Empty;

    private static EffectiveSettings MergeSettings(GameRow game) =>
        new(
            game.Map,
            game.Skill,
            game.ExtraParameters,
            game.Files,
            game.FilesSourcePort,
            game.FilesIwad,
            game.SpecificFiles,
            game.ExtraParametersOnly);

    private static IReadOnlyList<string> Tokenize(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
            return [];
        var result = new List<string>();
        var value = new StringBuilder();
        var quoted = false;
        foreach (var character in commandLine)
        {
            if (character == '"')
            {
                quoted = !quoted;
                continue;
            }
            if (char.IsWhiteSpace(character) && !quoted)
            {
                if (value.Length > 0)
                {
                    result.Add(value.ToString());
                    value.Clear();
                }
                continue;
            }
            value.Append(character);
        }
        if (value.Length > 0)
            result.Add(value.ToString());
        return result;
    }

    private static HashSet<string> SplitValues(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? []
            : value.Split(
                    [';', ','],
                    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(DatabaseTextSanitizer.SingleLine)
                .Where(item => item.Length > 0)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static string NormalizeExtension(string extension) =>
        extension.StartsWith('.') ? extension : "." + extension;

    private static string ResolvePath(string root, string path)
    {
        path = Environment.ExpandEnvironmentVariables(path.Trim());
        return Path.GetFullPath(Path.IsPathFullyQualified(path)
            ? path
            : Path.Combine(root, path));
    }

    private static bool ParseBool(string? value, bool defaultValue) =>
        bool.TryParse(value, out var parsed) ? parsed : defaultValue;

    private static int? ParseInt(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;

    private static async Task<SqliteConnection> OpenAsync(
        string databasePath,
        bool readOnly,
        CancellationToken cancellationToken)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
            Pooling = true,
            DefaultTimeout = 5,
        }.ToString());
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    private static async Task<GameRow> LoadGameAsync(
        SqliteConnection connection,
        int gameFileId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT GameFileID, FileName, SourcePortID, IWadID,
                   SettingsMap, SettingsSkill, SettingsExtraParams, SettingsFiles,
                   SettingsFilesSourcePort, SettingsFilesIWAD, SettingsSpecificFiles,
                   COALESCE(SettingsExtraParamsOnly, 0),
                   EXISTS (SELECT 1 FROM IWads WHERE IWads.GameFileID = GameFiles.GameFileID)
            FROM GameFiles WHERE GameFileID = $id;
            """;
        command.Parameters.AddWithValue("$id", gameFileId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException($"GameFileID {gameFileId} wurde nicht gefunden.");
        return new GameRow(
            reader.GetInt32(0),
            reader.GetString(1),
            NullableInt(reader, 2),
            NullableInt(reader, 3),
            NullableString(reader, 4),
            NullableString(reader, 5),
            NullableString(reader, 6),
            NullableString(reader, 7),
            NullableString(reader, 8),
            NullableString(reader, 9),
            NullableString(reader, 10),
            reader.GetInt32(11) != 0,
            reader.GetBoolean(12));
    }

    private static async Task<SourcePortRow> LoadSourcePortAsync(
        SqliteConnection connection,
        int sourcePortId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT source.SourcePortID, source.Name, source.Executable,
                   source.SupportedExtensions, source.Directory,
                   source.SettingsFiles, source.FileOption, source.ExtraParameters,
                   COALESCE(capability.ScreenshotSupport, 'Auto'),
                   COALESCE(capability.ScreenshotDirectories, ''),
                   COALESCE(capability.ScreenshotExtensions, '.png,.jpg,.jpeg,.bmp'),
                   COALESCE(capability.ScreenshotArgument, ''),
                   COALESCE(capability.StatisticsAdapter, 'None'),
                   COALESCE(capability.StatisticsDirectories, ''),
                   COALESCE(capability.SaveGameExtensions, '.zds')
            FROM SourcePorts source
            LEFT JOIN WinUI_SourcePortCapabilities capability
                ON capability.SourcePortID = source.SourcePortID
            WHERE source.SourcePortID = $id
              AND COALESCE(source.Archived, 0) = 0;
            """;
        command.Parameters.AddWithValue("$id", sourcePortId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException($"Sourceport {sourcePortId} wurde nicht gefunden.");
        return new SourcePortRow(
            reader.GetInt32(0),
            reader.GetString(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            NullableString(reader, 5),
            NullableString(reader, 6),
            NullableString(reader, 7),
            NullableString(reader, 8) ?? "Auto",
            NullableString(reader, 9) ?? string.Empty,
            NullableString(reader, 10) ?? ".png,.jpg,.jpeg,.bmp",
            NullableString(reader, 11) ?? string.Empty,
            NullableString(reader, 12) ?? "None",
            NullableString(reader, 13) ?? string.Empty,
            NullableString(reader, 14) ?? ".zds");
    }

    private static async Task<IwadRow> LoadIwadAsync(
        SqliteConnection connection,
        int iwadId,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT i.IWadID, i.GameFileID, i.FileName, gf.FileName,
                   COALESCE(metadata.Md5, ''), COALESCE(metadata.CatalogLabel, '')
            FROM IWads i
            JOIN GameFiles gf ON gf.GameFileID = i.GameFileID
            LEFT JOIN WinUI_IwadMetadata metadata ON metadata.IWadID = i.IWadID
            WHERE i.IWadID = $id;
            """;
        command.Parameters.AddWithValue("$id", iwadId);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidOperationException($"IWAD {iwadId} wurde nicht gefunden.");
        return new IwadRow(
            reader.GetInt32(0),
            reader.GetInt32(1),
            reader.GetString(2),
            reader.GetString(3), reader.GetString(4), reader.GetString(5));
    }

    private static async Task<IwadRow?> LoadIwadDependencyAsync(SqliteConnection connection, string required, CancellationToken token)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT i.IWadID, i.GameFileID, i.FileName, gf.FileName,
                   COALESCE(m.Md5,''), COALESCE(m.CatalogLabel,'')
            FROM IWads i JOIN GameFiles gf ON gf.GameFileID=i.GameFileID
            LEFT JOIN WinUI_IwadMetadata m ON m.IWadID=i.IWadID
            ORDER BY i.IWadID
            """;
        await using var reader = await command.ExecuteReaderAsync(token);
        while (await reader.ReadAsync(token))
            if (IwadVersionDetector.IsBase(reader.GetString(2), reader.GetString(4), reader.GetString(5), required))
                return new(reader.GetInt32(0), reader.GetInt32(1), reader.GetString(2), reader.GetString(3), reader.GetString(4), reader.GetString(5));
        return null;
    }

    private static async Task<GameFileReference?> FindGameFileAsync(
        SqliteConnection connection,
        string fileName,
        CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            SELECT GameFileID, FileName
            FROM GameFiles
            WHERE FileName = $fileName COLLATE NOCASE
            LIMIT 1;
            """;
        command.Parameters.AddWithValue("$fileName", fileName);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new GameFileReference(reader.GetInt32(0), reader.GetString(1))
            : null;
    }

    private static string? NullableString(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetString(ordinal);

    private static int? NullableInt(SqliteDataReader reader, int ordinal) =>
        reader.IsDBNull(ordinal) ? null : reader.GetInt32(ordinal);

    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
        catch
        {
            // Temp cleanup is best effort and must not hide the game result.
        }
    }

    private sealed record GameRow(
        int GameFileId,
        string FileName,
        int? SourcePortId,
        int? IwadId,
        string? Map,
        string? Skill,
        string? ExtraParameters,
        string? Files,
        string? FilesSourcePort,
        string? FilesIwad,
        string? SpecificFiles,
        bool ExtraParametersOnly,
        bool IsRegisteredGame);

    private sealed record SourcePortRow(
        int SourcePortId,
        string Name,
        string Executable,
        string SupportedExtensions,
        string Directory,
        string? SettingsFiles,
        string? FileOption,
        string? ExtraParameters,
        string ScreenshotSupport,
        string ScreenshotDirectories,
        string ScreenshotExtensions,
        string ScreenshotArgument,
        string StatisticsAdapter,
        string StatisticsDirectories,
        string SaveGameExtensions);

    private sealed record IwadRow(
        int IwadId,
        int GameFileId,
        string InternalFileName,
        string ArchiveFileName,
        string Md5 = "",
        string CatalogLabel = "");

    private sealed record GameFileReference(int GameFileId, string FileName);

    private sealed record EffectiveSettings(
        string? Map,
        string? Skill,
        string? ExtraParameters,
        string? Files,
        string? FilesSourcePort,
        string? FilesIwad,
        string? SpecificFiles,
        bool ExtraParametersOnly);

    private sealed record NativeLaunchPlan(
        string DatabasePath,
        string ExecutablePath,
        string WorkingDirectory,
        string SourcePortName,
        int SourcePortId,
        IReadOnlyList<string> Arguments,
        string SessionDirectory,
        string ScreenshotDirectory,
        IReadOnlyList<string> ScreenshotCaptureDirectories,
        IReadOnlyList<string> StatisticsCaptureDirectories,
        IReadOnlySet<string> ScreenshotExtensions,
        IReadOnlySet<string> SaveGameExtensions,
        string StatisticsAdapter,
        bool ImportScreenshots,
        bool DeleteImportedScreenshots,
        ManagedSaveContext? ManagedSaves,
        MapTrackingContext? MapTracking,
        Preview? Summary);

    private sealed record FileStamp(long Length, DateTime LastWriteTimeUtc);
    private sealed record CaptureSnapshot(IReadOnlyDictionary<string, FileStamp> Screenshots, IReadOnlyDictionary<string, FileStamp> SaveGames);
}

internal sealed class NativeGameLaunchSession(
    IGameLaunchSession inner,
    Func<Task> onExited) : IGameLaunchSession
{
    public int ProcessId => inner.ProcessId;

    public async Task WaitForExitAsync(CancellationToken cancellationToken = default)
    {
        await inner.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        await Task.Run(onExited).ConfigureAwait(false);
    }
}
