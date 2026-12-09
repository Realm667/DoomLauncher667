using DoomLauncher.Modern.Core.Launch;
using DoomLauncher.WinUI.Services;
using Microsoft.Data.Sqlite;

if (args.Length == 4 && args[0] == "--verify-map-preview-engine")
{
    await MapPreviewEngineTests.RunAsync(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), Path.GetFullPath(args[3]));
    return 0;
}

if (args.Length == 4 && args[0] == "--verify-mod-update-engine")
{
    await ModUpdateEngineTests.RunAsync(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), Path.GetFullPath(args[3]));
    return 0;
}

if (args.Length == 4 && args[0] == "--verify-referenced-iwad-launch")
{
    await ModUpdateEngineTests.VerifyReferencedEngineAsync(Path.GetFullPath(args[1]), int.Parse(args[2]), Path.GetFullPath(args[3]));
    return 0;
}

if (args.Length == 3 && args[0] == "--verify-archive-url")
{
    using var client = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(30) };
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(75));
    var uri = new Uri(args[1]);
    try
    {
        var archive = await UrlArchiveDownload.DownloadAsync(client, uri, Path.GetFullPath(args[2]), null, timeout.Token)
            ?? throw new InvalidDataException("The URL did not provide an archive.");
        var scan = await MapBrowserService.ReadWithDiagnosticsAsync(archive, doomGame: false, timeout.Token);
        if (scan.Maps.Count == 0) throw new InvalidDataException("No maps were found in the downloaded archive.");
        Console.WriteLine($"PASS {Path.GetFileName(archive)} · {scan.Maps.Count} maps");
    }
    catch (BrowserArchiveDownloadRequiredException error) when (error.Url == uri)
    { Console.WriteLine("PASS the website requests browser verification; the attachment is routed to assisted import."); }
    return 0;
}

if (args.Length == 3 && args[0] == "--prepare-version-performance-ui")
{
    var root = Path.GetFullPath(args[1]);
    await ReliabilityTests.PrepareUiAsync(root, int.Parse(args[2]));
    // Deliberate stress fixture: repeated known metadata on synthetic payloads,
    // not a claim of 11,000 unique Doom releases or actual checksum validation.
    await using var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource=Path.Combine(root,"DoomLauncher.sqlite") }.ToString());
    await db.OpenAsync(); await WinUiDatabaseSchema.EnsureAsync(db, default);
    await using var command=db.CreateCommand();
    command.CommandText="""
        INSERT INTO IWads(Name,FileName,GameFileID) SELECT Title,'DOOM.WAD',GameFileID FROM GameFiles;
        INSERT INTO WinUI_IwadMetadata(IWadID,Version,Md5,FileSize,CatalogLabel,DetectedAt)
        SELECT IWadID,CASE GameFileID%3 WHEN 0 THEN '1.9' WHEN 1 THEN '1.8' ELSE '1.666' END,
            CASE GameFileID%3 WHEN 0 THEN '1cd63c5ddff1bf8ce844237f580e9cf3' WHEN 1 THEN '11e1cd216801ea2657723abc86ecb01f' ELSE '54978d12de87f162b9bcc011676cb3c0' END,
            11159840,'',NULL FROM IWads;
        """;
    await command.ExecuteNonQueryAsync(); return 0;
}

if (args.Length == 3 && args[0] == "--verify-local-archive-copy")
{
    await LocalArchiveRefreshTests.VerifyRealCopyAsync(Path.GetFullPath(args[1]), int.Parse(args[2]));
    return 0;
}

if (args.Length == 1 && args[0] == "--verify-local-archive-refresh")
{
    await LocalArchiveRefreshTests.RunAsync();
    await BulkMetadataTests.RunAsync();
    return 0;
}

if(args.Length==3 && args[0]=="--prepare-historical-release-test")
{await ReleaseAcceptanceTests.PrepareHistoricalAsync(Path.GetFullPath(args[1]),Path.GetFullPath(args[2]));return 0;}
if(args.Length==2 && args[0]=="--verify-historical-release-test")
{await ReleaseAcceptanceTests.VerifyHistoricalAsync(Path.GetFullPath(args[1]));return 0;}
if(args.Length==3 && args[0]=="--prepare-large-migration-test")
{await ReleaseAcceptanceTests.PrepareLargeMigrationAsync(Path.GetFullPath(args[1]),int.Parse(args[2]));return 0;}

if (args.Length == 1 && args[0] == "--verify-library-reconciliation")
{
    PerformanceTests.VerifyReconciliation();
    return 0;
}
if (args.Length == 2 && args[0] == "--benchmark-services")
{
    await PerformanceTests.RunAsync(Path.GetFullPath(args[1]));
    return 0;
}
if (args.Length == 3 && args[0] == "--prepare-performance-ui")
{
    await ReliabilityTests.PrepareUiAsync(Path.GetFullPath(args[1]), int.Parse(args[2]));
    await PerformanceTests.PrepareCollectionsAndArchiveAsync(Path.GetFullPath(args[1]), int.Parse(args[2]));
    return 0;
}
if (args.Length == 3 && args[0] == "--verify-map-tracker-regression")
{
    await MapTrackingRegressionTests.RunAsync(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
    return 0;
}
if (args.Length == 3 && args[0] == "--verify-tracking-capability")
{
    var supported = MapTrackingService.SupportsEngine(Path.GetFullPath(args[1]));
    Console.WriteLine($"Tracking capability: {supported}; {args[1]}");
    return supported == bool.Parse(args[2]) ? 0 : 1;
}

if (args.Length == 3 && args[0] == "--verify-map-tracker-engine")
{
    await MapTrackingEngineTests.RunAsync(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
    return 0;
}
if (args.Length == 3 && args[0] == "--hold-installation-lease")
{
    using var lease = InstallationLease.Acquire(args[1]);
    await File.WriteAllTextAsync(args[2], "ready");
    Console.ReadLine();
    return 0;
}
if (args.Length == 2 && args[0] == "--prepare-ui-fixture")
{
    await ReliabilityTests.PrepareUiAsync(Path.GetFullPath(args[1]));
    return 0;
}
if (args.Length == 2 && args[0] == "--prepare-expansion-ui")
{
    await ExpansionTests.PrepareUiAsync(Path.GetFullPath(args[1]));
    return 0;
}
if (args.Length == 1 && args[0] == "--probe-zandronum-master")
{
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(55));
    var servers = await MultiplayerService.BrowseInternetAsync(MultiplayerService.DefaultMaster, null, timeout.Token);
    Console.WriteLine($"ZANDRONUM MASTER: {servers.Count} responding servers");
    return servers.Count > 0 ? 0 : 1;
}
if (args.Length == 3 && args[0] == "--verify-zandronum-local")
{
    await ExpansionTests.VerifyLocalEngineAsync(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
    return 0;
}
if (args.Length == 3 && args[0] == "--verify-upgrade-copy")
{
    await ExpansionTests.VerifyUpgradeCopyAsync(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
    return 0;
}
if (args.Length == 2 && args[0] == "--verify-shared-storage")
{
    var testRoot = Path.Combine(Path.GetFullPath(args[1]), "DoomLauncher-storage-test-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(testRoot);
    try { await ReliabilityTests.VerifyLeaseAsync(testRoot); }
    finally { Directory.Delete(testRoot, true); }
    return 0;
}

if (args.Length == 3 && args[0] == "--verify-update-package")
{
    var root = Path.Combine(Path.GetTempPath(), "DL667-actual-package-" + Guid.NewGuid().ToString("N"));
    try { var files = LauncherUpdateService.ExtractPackage(Path.GetFullPath(args[1]), root, args[2], default); Console.WriteLine($"PASS actual release package: {files.Count} verified program files; {args[2]}"); }
    finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    return 0;
}

if (args.Length == 1 && args[0] == "--verify-iwad-versions")
{
    await IwadLibraryTests.VerifyAsync();
    await IwadIdentityTests.VerifyAsync();
    await LauncherUpdateTests.VerifyAsync();
    return 0;
}

if (args.Length == 3 && args[0] == "--verify-iwad-mod-scan")
{
    await IwadIdentityTests.VerifyModScanAsync(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]));
    return 0;
}

if (args.Length == 1
    && args[0].Equals(
        "--verify-archive-text-encoding",
        StringComparison.OrdinalIgnoreCase))
{
    byte[] legacyText =
    [
        0x54, 0x69, 0x74, 0x6C, 0x65, 0x20, 0x3A, 0x20,
        0x4A, 0xE4, 0x67, 0x65, 0x72, 0x6D, 0xF6, 0x72,
        0x64, 0x65, 0x72, 0x20, 0x30, 0x32,
    ];
    var decoded = ArchiveTextMetadataReader.DecodeText(legacyText);
    var metadata = ArchiveTextMetadataReader.Parse(decoded);
    if (!metadata.Title.Equals(
            "Jägermörder 02",
            StringComparison.Ordinal))
    {
        throw new InvalidOperationException(
            $"Legacy text decoding failed: {metadata.Title}");
    }
    var unicode = ArchiveTextMetadataReader.DecodeText(
        System.Text.Encoding.UTF8.GetBytes("Title : Jägermörder 02"));
    if (!ArchiveTextMetadataReader.Parse(unicode).Title.Equals(
            "Jägermörder 02",
            StringComparison.Ordinal))
    {
        throw new InvalidOperationException("UTF-8 text decoding failed.");
    }
    Console.WriteLine("ARCHIVE_TEXT_ENCODING PASS");
    return 0;
}

if (args.Length == 1
    && args[0].Equals("--verify-first-setup", StringComparison.OrdinalIgnoreCase))
{
    await VerifyFirstSetupAsync();
    Console.WriteLine("FIRST_SETUP PASS");
    return 0;
}

if (args.Length == 2
    && args[0].Equals(
        "--verify-obsidian-batch",
        StringComparison.OrdinalIgnoreCase))
{
    var targetDatabase = Path.GetFullPath(args[1]);
    Environment.SetEnvironmentVariable(
        DoomLauncherDatabaseLocator.DatabaseEnvironmentVariable,
        targetDatabase);
    try
    {
        var locator = new DoomLauncherDatabaseLocator();
        var library = new SqliteNativeLibraryService(locator);
        var setup = new FirstSetupService(locator, library);
        await setup.EnsureDatabaseAsync();
        await setup.EnsureManagedLayoutAsync();
        var testIwadPath = Path.Combine(
            Path.GetDirectoryName(targetDatabase)!,
            $"obsidian-test-doom-{Guid.NewGuid():N}.wad");
        CreateFlatTitlePicWad(testIwadPath, isIwad: true);
        var testIwadImport = await library.ImportAsync(testIwadPath);
        await library.SaveIwadAsync(new NativeIwadDefinition(
            null,
            "The Ultimate Doom",
            testIwadImport.FileName,
            "DOOM.WAD",
            "1.9"));
        await library.SaveSourcePortAsync(new NativeSourcePortDefinition(
            null,
            "UZDoom",
            "Data\\Sourceports\\UZDoom",
            "uzdoom.exe",
            ".wad,.pk3,.pk7",
            "-file",
            string.Empty,
            "4.14.3"));
        var obsidian = new ObsidianService(locator, library);
        var detected = await obsidian.DetectAsync();
        if (!detected.IsAvailable)
            throw new FileNotFoundException("Obsidian smoke-test installation missing.");
        var result = await obsidian.GenerateAsync(new ObsidianGenerationOptions(
            "Obsidian integration smoke test",
            "doom1",
            "zdoom",
            "single",
            "original",
            667,
            "22",
            "few",
            "few",
            "some",
            "mixed",
            "some",
            "0.5",
            "0.75",
            "easier",
            "few",
            "few",
            "bit_more",
            "bit_more",
            "normal",
            true,
            false),
            new Progress<ObsidianGenerationProgress>(progress =>
                Console.WriteLine(
                    $"OBSIDIAN_BATCH {progress.Value:P0} {progress.Status}")));
        if (!File.Exists(result.DestinationPath))
            throw new FileNotFoundException("Generated WAD was not imported.");
        var game = await library.LoadGameAsync(result.GameFileId);
        var collections = await library.LoadGameCollectionsAsync(result.GameFileId);
        var generated = collections.Collections.FirstOrDefault(collection =>
            collection.Name.Equals("Generated", StringComparison.OrdinalIgnoreCase));
        if (generated is null || !collections.SelectedTagIds.Contains(generated.TagId))
            throw new InvalidOperationException("Generated collection was not assigned.");
        await using (var connection = new SqliteConnection(
                         new SqliteConnectionStringBuilder
                         {
                             DataSource = targetDatabase,
                             Mode = SqliteOpenMode.ReadOnly,
                             Pooling = false,
                         }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                SELECT game.Map, game.MapCount, game.ReleaseDate,
                       game.Description, game.Author,
                       COALESCE(source.Name, ''), COALESCE(iwad.Name, '')
                FROM GameFiles game
                LEFT JOIN SourcePorts source
                    ON source.SourcePortID=game.SourcePortID
                LEFT JOIN IWads iwad ON iwad.IWadID=game.IWadID
                WHERE game.GameFileID=$id;
                """;
            command.Parameters.AddWithValue("$id", result.GameFileId);
            await using var reader = await command.ExecuteReaderAsync();
            if (!await reader.ReadAsync()
                || reader.GetString(0) != "E1M1"
                || reader.GetInt32(1) != 1
                || !reader.GetString(2).StartsWith(
                    DateTime.Now.ToString("yyyy-MM-dd"),
                    StringComparison.Ordinal)
                || !reader.GetString(3).Contains(
                    result.Seed,
                    StringComparison.Ordinal)
                || !reader.GetString(3).Contains(
                    "Game: Doom",
                    StringComparison.Ordinal)
                || !reader.GetString(3).Contains(
                    "Length: Single level",
                    StringComparison.Ordinal)
                || reader.GetString(4) != "Obsidian Level Maker"
                || reader.GetString(5) != "UZDoom"
                || reader.GetString(6) != "The Ultimate Doom")
            {
                throw new InvalidOperationException(
                    "Generated map metadata was not persisted correctly.");
            }
            if (!result.Seed.Equals("667", StringComparison.OrdinalIgnoreCase)
                && !reader.GetString(3).Contains(
                    "Requested seed: 667",
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "The generated description does not document the requested seed.");
            }
        }
        Console.WriteLine(
            $"OBSIDIAN_BATCH PASS file={game.FileName} maps={result.MapCount} " +
            $"seed={result.Seed} version={result.ObsidianVersion}");
        return 0;
    }
    finally
    {
        Environment.SetEnvironmentVariable(
            DoomLauncherDatabaseLocator.DatabaseEnvironmentVariable,
            null);
    }
}

if (args.Length == 2
    && args[0].Equals("--migrate-layout", StringComparison.OrdinalIgnoreCase))
{
    var targetDatabase = Path.GetFullPath(args[1]);
    Environment.SetEnvironmentVariable(
        DoomLauncherDatabaseLocator.DatabaseEnvironmentVariable,
        targetDatabase);
    try
    {
        var locator = new DoomLauncherDatabaseLocator();
        var service = new FirstSetupService(
            locator,
            new SqliteNativeLibraryService(locator));
        var result = await service.EnsureManagedLayoutAsync();
        Console.WriteLine(
            $"LAYOUT references={result.UpdatedReferences} moved={result.MovedFiles}");
        return 0;
    }
    finally
    {
        Environment.SetEnvironmentVariable(
            DoomLauncherDatabaseLocator.DatabaseEnvironmentVariable,
            null);
    }
}

if (args.Length == 2
    && args[0].Equals("--scan-iwads", StringComparison.OrdinalIgnoreCase))
{
    var targetDatabase = Path.GetFullPath(args[1]);
    Environment.SetEnvironmentVariable(
        DoomLauncherDatabaseLocator.DatabaseEnvironmentVariable,
        targetDatabase);
    try
    {
        var locator = new DoomLauncherDatabaseLocator();
        var service = new FirstSetupService(
            locator,
            new SqliteNativeLibraryService(locator));
        var result = await service.ScanIwadsAsync();
        Console.WriteLine(
            $"IWAD_SCAN imported={result.Imported} updated={result.Updated} " +
            $"removed={result.Removed} skipped={result.Skipped}");
        foreach (var removed in result.RemovedItems)
            Console.WriteLine($"IWAD_SCAN removed-item={removed}");
        foreach (var warning in result.Warnings)
            Console.WriteLine($"IWAD_SCAN warning={warning}");
        return result.Warnings.Count == 0 ? 0 : 1;
    }
    finally
    {
        Environment.SetEnvironmentVariable(
            DoomLauncherDatabaseLocator.DatabaseEnvironmentVariable,
            null);
    }
}

if (args.Length == 2
    && args[0].Equals(
        "--consolidate-generated-duplicates",
        StringComparison.OrdinalIgnoreCase))
{
    var targetDatabase = Path.GetFullPath(args[1]);
    Environment.SetEnvironmentVariable(
        DoomLauncherDatabaseLocator.DatabaseEnvironmentVariable,
        targetDatabase);
    try
    {
        var service = new SqliteNativeLibraryService(
            new DoomLauncherDatabaseLocator());
        var result = await service.ConsolidateGeneratedNameDuplicatesAsync();
        Console.WriteLine(
            $"DUPLICATES removed={result.RemovedEntries} renamed={result.RenamedEntries}");
        foreach (var fileName in result.RemovedFileNames)
            Console.WriteLine($"DUPLICATES removed-file={fileName}");
        foreach (var fileName in result.RenamedFileNames)
            Console.WriteLine($"DUPLICATES renamed-file={fileName}");
        return 0;
    }
    finally
    {
        Environment.SetEnvironmentVariable(
            DoomLauncherDatabaseLocator.DatabaseEnvironmentVariable,
            null);
    }
}

if (args.Length == 2
    && args[0].Equals(
        "--infer-launch-definitions",
        StringComparison.OrdinalIgnoreCase))
{
    var targetDatabase = Path.GetFullPath(args[1]);
    Environment.SetEnvironmentVariable(
        DoomLauncherDatabaseLocator.DatabaseEnvironmentVariable,
        targetDatabase);
    try
    {
        var service = new SqliteNativeLibraryService(
            new DoomLauncherDatabaseLocator());
        var result = await service.InferLaunchDefinitionsAsync();
        Console.WriteLine(
            $"LAUNCH_INFERENCE processed={result.Processed} " +
            $"sourceports={result.AssignedSourcePorts} iwads={result.AssignedIwads} " +
            $"unchanged={result.Unchanged} failed={result.Failed}");
        return result.Failed == 0 ? 0 : 1;
    }
    finally
    {
        Environment.SetEnvironmentVariable(
            DoomLauncherDatabaseLocator.DatabaseEnvironmentVariable,
            null);
    }
}

if (args.Length == 2
    && args[0].Equals(
        "--verify-legacy-database",
        StringComparison.OrdinalIgnoreCase))
{
    var sourceDatabase = Path.GetFullPath(args[1]);
    var testDatabase = Path.Combine(
        Path.GetTempPath(),
        $"DoomLauncher-LegacyDatabase-{Guid.NewGuid():N}.sqlite");
    try
    {
        File.Copy(sourceDatabase, testDatabase, overwrite: false);
        await using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = testDatabase,
                Mode = SqliteOpenMode.ReadWrite,
                Pooling = false,
            }.ToString());
        await connection.OpenAsync();
        await WinUiDatabaseSchema.EnsureAsync(connection, default);
        var integrity = await ScalarStringAsync(connection, "PRAGMA integrity_check;");
        if (integrity != "ok")
            throw new InvalidOperationException($"Upgraded database: {integrity}");
        Console.WriteLine("LEGACY_DATABASE PASS");
        return 0;
    }
    finally
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(testDatabase))
            File.Delete(testDatabase);
    }
}

if (args.Length > 2)
{
    Console.Error.WriteLine(
        "Usage: DoomLauncher.Modern.Tests [DoomLauncher.sqlite] [expected-count] " +
        "| --migrate-layout DoomLauncher.sqlite");
    return 2;
}

var databasePath = args.Length >= 1 ? Path.GetFullPath(args[0]) : null;
var expectedCount = args.Length >= 2 ? int.Parse(args[1]) : (int?)null;
var failures = new List<string>();

void Check(bool condition, string message)
{
    if (condition)
        Console.WriteLine($"PASS {message}");
    else
    {
        Console.WriteLine($"FAIL {message}");
        failures.Add(message);
    }
}

try
{
    await StabilizationTests.RunAsync();
    await ReliabilityTests.RunAsync();
    await LocalArchiveRefreshTests.RunAsync();
    await BulkMetadataTests.RunAsync();
    await DiscoverLoadingTests.RunAsync();
    await RepositoryPackageTests.RunAsync();
    await PackageArchiveReferenceTests.RunAsync();
    await PortableMapPreviewTests.RunAsync();
    PerformanceTests.VerifyReconciliation();
    await ExpansionTests.RunAsync();
    Check(
        AppVersion.Current == "1.4.3",
        "Die sichtbare Version stammt aus der zentralen Buildversion");
    VerifyTileImageDefaults();
    Check(
        DatabaseTextSanitizer.SingleLine("Alpha\t\t\tBeta") == "Alpha Beta",
        "Mehrere Tabulatoren werden zu einem Leerzeichen normalisiert");
    Check(
        DatabaseTextSanitizer.Multiline("Alpha\t\tBeta\r\nGamma")
            == $"Alpha Beta{Environment.NewLine}Gamma",
        "Mehrzeilige Importtexte werden ohne Tabulatoren gespeichert");
    var parsedArchiveMetadata = ArchiveTextMetadataReader.Parse(
        "Title : A Better Title\nAuthor : Test Author\n" +
        "Description : First line\n  second line\n" +
        "Date Finished : 2024-05-06\nGame : Doom II\n" +
        "Advanced engine needed : GZDoom");
    Check(
        parsedArchiveMetadata.Title == "A Better Title"
        && parsedArchiveMetadata.Author == "Test Author"
        && parsedArchiveMetadata.Description.Contains("second line")
        && parsedArchiveMetadata.ReleaseDate?.ToStorage() == "2024-05-06"
        && parsedArchiveMetadata.Game == "Doom II"
        && parsedArchiveMetadata.SourcePort == "GZDoom",
        "Archiv-Textmetadaten werden als Bibliotheksdaten erkannt");
    Check(
        ArchiveTextMetadataReader.Parse("Release date: August 2004").ReleaseDate?.ToStorage() == "2004-08"
        && ArchiveTextMetadataReader.Parse("Release date: 1996").ReleaseDate?.ToStorage() == "1996"
        && ArchiveTextMetadataReader.Parse("Release date: May 6th, 2024").ReleaseDate?.ToStorage() == "2024-05-06"
        && ArchiveTextMetadataReader.Parse("Release date: May 6").ReleaseDate is null,
        "Archive metadata preserves year and month precision and requires a year");
    byte[] legacyIdGamesText =
    [
        0x54, 0x69, 0x74, 0x6C, 0x65, 0x20, 0x3A, 0x20,
        0x4A, 0xE4, 0x67, 0x65, 0x72, 0x6D, 0xF6, 0x72,
        0x64, 0x65, 0x72, 0x20, 0x30, 0x32,
    ];
    Check(
        ArchiveTextMetadataReader.Parse(
            ArchiveTextMetadataReader.DecodeText(legacyIdGamesText)).Title
        == "Jägermörder 02",
        "Windows-1252-Metadaten aus klassischen /idgames-Archiven bleiben lesbar");
    var inferredDefinitions = LaunchDefinitionMatcher.Infer(
        parsedArchiveMetadata,
        new LauncherDefinitionsData(
            [
                new NativeSourcePortDefinition(
                    3, "GZDoom", "", "gzdoom.exe", "", "-file", "", "4.12.1"),
                new NativeSourcePortDefinition(
                    4, "GZDoom", "", "gzdoom.exe", "", "-file", "", "4.13.2"),
            ],
            [
                new NativeIwadDefinition(7, "Doom II", "DOOM2.zip", "DOOM2.WAD", "1.9"),
            ]));
    Check(
        inferredDefinitions.SourcePortId == 4
        && inferredDefinitions.IwadId == 7,
        "Launch-Zuordnungen verwenden eindeutige Angaben und die neueste Definition");
    var englishLocalization = new UiLocalization();
    englishLocalization.SetLanguage("en-US");
    Check(
        englishLocalization.Format("IwadTargetAlreadyExists", "DOOM.zip")
            == "DOOM.zip already exists in the game folder.",
        "Game scan warnings use the active language and terminology");
    var obsidianOptions = new ObsidianGenerationOptions(
        "Test map",
        "doom1",
        "zdoom",
        "single",
        "original",
        667,
        "22",
        "few",
        "few",
        "some",
        "mixed",
        "some",
        "0.5",
        "0.75",
        "easier",
        "few",
        "few",
        "bit_more",
        "bit_more",
        "normal",
        true,
        false);
    var obsidianBatchSettings = ObsidianService.BuildBatchSettings(
        obsidianOptions);
    Check(
        obsidianBatchSettings.Contains("game=doom1")
        && obsidianBatchSettings.Contains("length=single")
        && obsidianBatchSettings.Contains("seed=667")
        && obsidianBatchSettings.Contains("@compress_output=0"),
        "Obsidian erhÃ¤lt Spiel, LÃ¤nge, Seed und Ausgabeformat als Batch-Argumente");
    var generatedDescription = ObsidianService.BuildGeneratedDescription(
        obsidianOptions,
        "21.20251226",
        "actual seed",
        new DateTime(2026, 8, 10));
    var normalizedGeneratedDescription = generatedDescription.Replace(
        "\r\n",
        "\n",
        StringComparison.Ordinal);
    Check(
        normalizedGeneratedDescription.Contains(
            "Effective seed: actual seed",
            StringComparison.Ordinal)
        && normalizedGeneratedDescription.Contains("Game: Doom", StringComparison.Ordinal)
        && normalizedGeneratedDescription.Contains(
            "Length: Single level",
            StringComparison.Ordinal)
        && normalizedGeneratedDescription.Contains("21.20251226", StringComparison.Ordinal)
        && normalizedGeneratedDescription.Contains(
            "Architecture\nMap size: 22",
            StringComparison.Ordinal)
        && normalizedGeneratedDescription.Contains(
            "Combat\nMonsters: 0.5",
            StringComparison.Ordinal),
        "Generierte Beschreibungen dokumentieren Seed, Version und Einstellungen");
    var obsidianDefinitions = ObsidianService.InferLaunchDefinitions(
        obsidianOptions,
        new LauncherDefinitionsData(
            [
                new NativeSourcePortDefinition(
                    11, "GZDoom", "", "gzdoom.exe", "", "-file", "", "4.12.1"),
                new NativeSourcePortDefinition(
                    12, "UZDoom", "", "uzdoom.exe", "", "-file", "", "4.14.3"),
            ],
            [
                new NativeIwadDefinition(
                    21,
                    "The Ultimate Doom",
                    "DOOM.zip",
                    "DOOM.WAD",
                    "1.9"),
                new NativeIwadDefinition(
                    22,
                    "Doom II - Hell on Earth",
                    "DOOM2.zip",
                    "DOOM2.WAD",
                    "1.9"),
            ]));
    Check(
        obsidianDefinitions.SourcePortId == 12
        && obsidianDefinitions.IwadId == 21,
        "Obsidian setzt die passende IWAD und neueste kompatible Source-Port-Definition");
    await VerifyLegacyNotNullSchemaAsync();
    await IwadLibraryTests.VerifyAsync();
    await IwadIdentityTests.VerifyAsync();
    await LauncherUpdateTests.VerifyAsync();
    Check(
        MapNameExtractor.ParseStored("MAP01-MAP03, E1M1")
            .SequenceEqual(["E1M1", "MAP01", "MAP02", "MAP03"]),
        "Map-Bereiche werden für die Startauswahl expandiert und sortiert");
    var statePath = Path.Combine(
        Path.GetTempPath(),
        $"DoomLauncher-State-{Guid.NewGuid():N}.json");
    Environment.SetEnvironmentVariable(
        JsonUserLibraryStateStore.StateEnvironmentVariable,
        statePath);
    try
    {
        var stateStore = new JsonUserLibraryStateStore();
        await File.WriteAllTextAsync(statePath, """{"FavoriteGameFileIds":[]}""");
        Check((await stateStore.LoadAsync()).TileWidth is null,
            "Vorhandene Einstellungen ohne Kachelgröße bleiben lesbar");
        await File.WriteAllTextAsync(statePath, """{"CollectionTileWidth":184}""");
        var legacyCollectionWidth = await stateStore.LoadAsync();
        Check(legacyCollectionWidth.CollectionTileWidth == 184 && legacyCollectionWidth.CollectionDetailTileWidth is null,
            "Die bisherige Kachelgröße bleibt als Vorgabe für Collection-Details lesbar");
        await stateStore.SaveAsync(UserLibraryState.Empty with
        {
            CollapsedCollectionNames = new HashSet<string>(
                ["Cacowards 2019"],
                StringComparer.OrdinalIgnoreCase),
            CollectionArtworkPaths = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase)
            {
                ["Cacowards 2019"] =
                    Path.Combine("Data", "CollectionArtworks", "cacowards.png"),
            },
            WindowWidth = 1280,
            WindowHeight = 760,
            TileWidth = 232,
            HomeTileWidth = 248,
            CollectionTileWidth = 184,
            CollectionDetailTileWidth = 216,
        });
        var restoredState = await new JsonUserLibraryStateStore().LoadAsync();
        Check(
            restoredState.CollapsedCollectionNames.Contains("cacowards 2019"),
            "Accordion-Zustände der Sammlungen werden persistent gespeichert");
        Check(
            restoredState.CollectionArtworkPaths.TryGetValue(
                "CACOWARDS 2019",
                out var artworkPath)
            && artworkPath.EndsWith(
                Path.Combine("Data", "CollectionArtworks", "cacowards.png"),
                StringComparison.OrdinalIgnoreCase),
            "Collection-Artworks werden portabel und persistent gespeichert");
        Check(
            restoredState.WindowWidth == 1280
            && restoredState.WindowHeight == 760,
            "Die Fenstergröße wird portabel und persistent gespeichert");
        Check(restoredState.TileWidth == 232 && restoredState.HomeTileWidth == 248 &&
            restoredState.CollectionTileWidth == 184 && restoredState.CollectionDetailTileWidth == 216,
            "Die Kachelgrößen für Home, Library, Collection-Übersicht und Collection-Details werden unabhängig gespeichert");
    }
    finally
    {
        Environment.SetEnvironmentVariable(
            JsonUserLibraryStateStore.StateEnvironmentVariable,
            null);
        if (File.Exists(statePath))
            File.Delete(statePath);
    }

    if (databasePath is null)
    {
        Console.WriteLine("SKIP Reale Datenbankintegration (keine Pfade angegeben)");
    }
    else
    {
        Check(File.Exists(databasePath), "Datenbank vorhanden");

        await using (var connection = await OpenReadOnlyAsync(databasePath))
        {
            Check(await ScalarStringAsync(connection, "PRAGMA integrity_check;") == "ok", "SQLite-Integrität");
            var gameCount = await ScalarIntAsync(connection, "SELECT COUNT(*) FROM GameFiles;");
            Console.WriteLine($"INFO GameFiles={gameCount}");
            Check(gameCount > 0, "Bibliothek ist nicht leer");
            if (expectedCount.HasValue)
                Check(gameCount == expectedCount.Value, $"Bibliothek enthält {expectedCount.Value} Einträge");

            var storedMapCount = await ScalarIntAsync(
                connection,
                "SELECT COALESCE(SUM(COALESCE(MapCount, 0)), 0) FROM GameFiles;");
            var derivedMapCount = await ScalarIntAsync(
                connection,
                """
                SELECT COALESCE(SUM(
                    CASE
                        WHEN NULLIF(TRIM(Map), '') IS NULL THEN 0
                        ELSE LENGTH(Map) - LENGTH(REPLACE(Map, ',', '')) + 1
                    END), 0)
                FROM GameFiles;
                """);
            var entriesWithMaps = await ScalarIntAsync(
                connection,
                "SELECT COUNT(*) FROM GameFiles WHERE COALESCE(MapCount, 0) > 0;");
            var mapCountMismatches = await ScalarIntAsync(
                connection,
                """
                SELECT COUNT(*)
                FROM GameFiles
                WHERE COALESCE(MapCount, 0) !=
                    CASE
                        WHEN NULLIF(TRIM(Map), '') IS NULL THEN 0
                        ELSE LENGTH(Map) - LENGTH(REPLACE(Map, ',', '')) + 1
                    END;
                """);
            var mapCountUndercounts = await ScalarIntAsync(
                connection,
                """
                SELECT COUNT(*)
                FROM GameFiles
                WHERE COALESCE(MapCount, 0) <
                    CASE
                        WHEN NULLIF(TRIM(Map), '') IS NULL THEN 0
                        ELSE LENGTH(Map) - LENGTH(REPLACE(Map, ',', '')) + 1
                    END;
                """);
            Console.WriteLine(
                $"INFO Maps stored={storedMapCount}, derived={derivedMapCount}, " +
                $"entriesWithMaps={entriesWithMaps}, mismatches={mapCountMismatches}, " +
                $"undercounts={mapCountUndercounts}");
            await using (var audit = connection.CreateCommand())
            {
                audit.CommandText =
                    """
                    SELECT GameFileID,
                           COALESCE(NULLIF(Title, ''), FileName),
                           COALESCE(MapCount, 0),
                           CASE
                               WHEN NULLIF(TRIM(Map), '') IS NULL THEN 0
                               ELSE LENGTH(Map) - LENGTH(REPLACE(Map, ',', '')) + 1
                           END
                    FROM GameFiles
                    ORDER BY COALESCE(MapCount, 0) DESC
                    LIMIT 12;
                    """;
                await using var reader = await audit.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    Console.WriteLine(
                        $"INFO MapTop ID={reader.GetInt32(0)} " +
                        $"stored={reader.GetInt32(2)} derived={reader.GetInt32(3)} " +
                        $"title={reader.GetString(1)}");
                }
            }
            Check(
                storedMapCount >= derivedMapCount && mapCountUndercounts == 0,
                "MapCount deckt alle gespeicherten Map-Listen ab");

            var dataDirectory = Path.GetDirectoryName(databasePath)!;
            var configuredGameDirectory = await ScalarStringAsync(
                connection,
                "SELECT Value FROM Configuration WHERE Name='GameFileDirectory';");
            var gameDirectory = ResolvePath(dataDirectory, configuredGameDirectory ?? "Data");
            var missingGames = await CountMissingAsync(
                connection,
                """
                SELECT game.FileName,
                       game.GameFileID,
                       COALESCE(game.Title, ''),
                       CASE WHEN iwad.IWadID IS NULL THEN 0 ELSE 1 END
                FROM GameFiles game
                LEFT JOIN IWads iwad ON iwad.GameFileID = game.GameFileID;
                """,
                fileName => Path.Combine(gameDirectory, fileName));
            var missingTitlePics = await CountMissingAsync(
                connection,
                "SELECT FileName FROM Files WHERE FileTypeID=6;",
                fileName => Path.Combine(gameDirectory, "TitlePics", fileName));
            var thumbnailCount = await ScalarIntAsync(
                connection,
                "SELECT COUNT(*) FROM Files WHERE FileTypeID=4;");
            var titlePicCount = await ScalarIntAsync(
                connection,
                "SELECT COUNT(*) FROM Files WHERE FileTypeID=6;");
            Console.WriteLine(
                $"INFO Artwork titlePics={titlePicCount}, legacyThumbnails={thumbnailCount}");
            var missingPorts = await CountMissingPairsAsync(
                connection,
                "SELECT Directory, Executable FROM SourcePorts;",
                (directory, executable) =>
                    Path.Combine(ResolvePath(dataDirectory, directory), executable));
            Check(missingGames == 0, "Alle GameFiles sind referenziert");
            Check(missingTitlePics == 0, "Alle TITLEPIC-Originale sind referenziert");
            Check(missingPorts == 0, "Alle Source-Port-Executables sind referenziert");
        }

        await ExerciseNativeWritesAsync(databasePath);
    }
}
catch (Exception exception)
{
    failures.Add(exception.Message);
    Console.Error.WriteLine(exception);
}

Console.WriteLine(failures.Count == 0
    ? "RESULT PASS"
    : $"RESULT FAIL ({failures.Count})");
return failures.Count == 0 ? 0 : 1;

static async Task ExerciseNativeWritesAsync(string sourceDatabasePath)
{
    var scratchRoot = Path.Combine(
        Path.GetTempPath(),
        $"DoomLauncher-ModernTests-{Guid.NewGuid():N}");
    Directory.CreateDirectory(scratchRoot);
    try
    {
        var scratchDatabase = Path.Combine(scratchRoot, "DoomLauncher.sqlite");
        File.Copy(sourceDatabasePath, scratchDatabase);
        var managedDirectory = Path.Combine(scratchRoot, "GameFiles");
        Directory.CreateDirectory(managedDirectory);
        var migrationGameFileId = 0;

        await using (var connection = new SqliteConnection(
                         new SqliteConnectionStringBuilder
                         {
                             DataSource = scratchDatabase,
                             Mode = SqliteOpenMode.ReadWrite,
                         }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                "UPDATE Configuration SET Value=$value WHERE Name='GameFileDirectory';";
            command.Parameters.AddWithValue("$value", managedDirectory);
            await command.ExecuteNonQueryAsync();
            command.CommandText = "SELECT MIN(GameFileID) FROM GameFiles;";
            command.Parameters.Clear();
            migrationGameFileId = Convert.ToInt32(await command.ExecuteScalarAsync());
            command.CommandText =
                """
                INSERT INTO Tags (Name, HasTab)
                SELECT 'Finished', 0
                WHERE NOT EXISTS (
                    SELECT 1 FROM Tags WHERE Name='Finished' COLLATE NOCASE
                );
                INSERT INTO TagMapping (FileID, TagID)
                SELECT $gameFileId, TagID
                FROM Tags
                WHERE Name='Finished' COLLATE NOCASE
                  AND NOT EXISTS (
                      SELECT 1 FROM TagMapping
                      WHERE FileID=$gameFileId AND TagID=Tags.TagID
                  );
                """;
            command.Parameters.AddWithValue("$gameFileId", migrationGameFileId);
            await command.ExecuteNonQueryAsync();
        }

        Environment.SetEnvironmentVariable(
            DoomLauncherDatabaseLocator.DatabaseEnvironmentVariable,
            scratchDatabase);
        var service = new SqliteNativeLibraryService(new DoomLauncherDatabaseLocator());
        var importSource = Path.Combine(scratchRoot, "native-import.wad");
        await File.WriteAllBytesAsync(
            importSource,
            [
                0x50, 0x57, 0x41, 0x44,
                0x01, 0x00, 0x00, 0x00,
                0x0C, 0x00, 0x00, 0x00,
                0x0C, 0x00, 0x00, 0x00,
                0x00, 0x00, 0x00, 0x00,
                0x4D, 0x41, 0x50, 0x30, 0x31, 0x00, 0x00, 0x00,
            ]);
        var import = await service.ImportAsync(importSource);
        if (!File.Exists(import.DestinationPath))
            throw new InvalidOperationException("Der native Import hat keine verwaltete Datei erzeugt.");
        var unknownIwad = await service.DetectIwadVersionAsync(
            importSource,
            Path.GetFileName(importSource));
        if (unknownIwad.IsKnown
            || string.IsNullOrWhiteSpace(unknownIwad.Md5)
            || unknownIwad.FileSize != new FileInfo(importSource).Length)
        {
            throw new InvalidOperationException(
                "Die IWAD-Hash-Erkennung hat einen unbekannten Test-WAD nicht transparent ausgewertet.");
        }
        await using (var connection = await OpenReadOnlyAsync(scratchDatabase))
        {
            var legacyFinishedTags = await ScalarIntAsync(
                connection,
                "SELECT COUNT(*) FROM Tags WHERE Name='Finished' COLLATE NOCASE;");
            var migratedFinished = await ScalarIntAsync(
                connection,
                $"SELECT Finished FROM WinUI_GameState WHERE GameFileID={migrationGameFileId};");
            var importedMapCount = await ScalarIntAsync(
                connection,
                $"SELECT MapCount FROM GameFiles WHERE GameFileID={import.GameFileId};");
            if (legacyFinishedTags != 0 || migratedFinished != 1)
            {
                throw new InvalidOperationException(
                    "Die alte Finished-Sammlung wurde nicht in den nativen Abschlussstatus migriert.");
            }
            if (importedMapCount != 1)
                throw new InvalidOperationException("MAP01 wurde beim WAD-Import nicht erkannt.");
        }

        var game = await service.LoadGameAsync(import.GameFileId);
        await service.UpdateGameAsync(
            game with
            {
                Title = "\tNative\t Integration \r\n Test",
                Author = "\tCodex\t",
                Description = "Transactional\twrite\r\ntest",
            });
        var updated = await service.LoadGameAsync(import.GameFileId);
        if (updated.Title != "Native Integration Test"
            || updated.Author != "Codex"
            || updated.Description != $"Transactional write{Environment.NewLine}test")
            throw new InvalidOperationException("Die native Bearbeitung wurde nicht gespeichert.");

        var settings = await service.LoadSettingsAsync();
        await service.UpdateSettingsAsync(
            settings with
            {
                ItemsPerPage = 90,
                HomeItemsPerGroup = 17,
                ShowPlayDialog = !settings.ShowPlayDialog,
            });
        var updatedSettings = await service.LoadSettingsAsync();
        if (updatedSettings.ItemsPerPage != 90
            || updatedSettings.HomeItemsPerGroup != 17
            || updatedSettings.ShowPlayDialog == settings.ShowPlayDialog)
        {
            throw new InvalidOperationException("Die nativen Einstellungen wurden nicht gespeichert.");
        }

        await service.SetGameFinishedAsync(import.GameFileId, true);
        await using (var connection = await OpenReadOnlyAsync(scratchDatabase))
        {
            var finished = await ScalarIntAsync(
                connection,
                $"SELECT Finished FROM WinUI_GameState WHERE GameFileID={import.GameFileId};");
            if (finished != 1)
                throw new InvalidOperationException("Der Finished-Status wurde nicht gespeichert.");
        }

        await service.SaveGameCollectionsAsync(
            import.GameFileId,
            new HashSet<int>(),
            "Modern Integration Test");
        var collections = await service.LoadGameCollectionsAsync(import.GameFileId);
        if (!collections.Collections.Any(tag => tag.Name == "Modern Integration Test")
            || !collections.Collections
                .Where(tag => tag.Name == "Modern Integration Test")
                .All(tag => collections.SelectedTagIds.Contains(tag.TagId)))
        {
            throw new InvalidOperationException("Die Collection-Zuordnung wurde nicht gespeichert.");
        }
        var disposableTag = collections.Collections.First(
            tag => tag.Name == "Modern Integration Test");
        await service.AddGamesToCollectionAsync(
            disposableTag.Name,
            new HashSet<int> { migrationGameFileId });
        await using (var connection = await OpenReadOnlyAsync(scratchDatabase))
        {
            var assignments = await ScalarIntAsync(
                connection,
                $"SELECT COUNT(*) FROM TagMapping WHERE TagID={disposableTag.TagId};");
            if (assignments != 2)
                throw new InvalidOperationException("Mehrere Mods wurden nicht gemeinsam zur Sammlung hinzugefügt.");
        }
        await service.DeleteCollectionAsync(disposableTag.TagId);
        await using (var connection = await OpenReadOnlyAsync(scratchDatabase))
        {
            var collectionRows = await ScalarIntAsync(
                connection,
                $"SELECT COUNT(*) FROM Tags WHERE TagID={disposableTag.TagId};");
            var gameRows = await ScalarIntAsync(
                connection,
                $"SELECT COUNT(*) FROM GameFiles WHERE GameFileID={import.GameFileId};");
            if (collectionRows != 0 || gameRows != 1)
            {
                throw new InvalidOperationException(
                    "Das Löschen einer Sammlung muss ihre Zuordnung entfernen und den Mod behalten.");
            }
        }

        await using (var writable = new SqliteConnection(
                         new SqliteConnectionStringBuilder
                         {
                             DataSource = scratchDatabase,
                             Mode = SqliteOpenMode.ReadWrite,
                             Pooling = false,
                         }.ToString()))
        {
            await writable.OpenAsync();
            await using var staleMaps = writable.CreateCommand();
            staleMaps.CommandText =
                $"UPDATE GameFiles SET Map='MAP01, MAP99', MapCount=99 WHERE GameFileID={import.GameFileId};";
            await staleMaps.ExecuteNonQueryAsync();
        }
        await service.UpdateGameFromIdGamesAsync(
            import.GameFileId,
            new DoomLauncher.WinUI.Models.IdGamesItem
            {
                Id = 424242,
                Title = "Improved\t\tTitle",
                Author = "Better\tAuthor",
                Description = "Updated\t\tmetadata\r\nwithout local state loss",
                FileName = "native-import.wad",
                Directory = "levels/doom2/Ports/",
                ReleaseDate = new DateTime(2025, 12, 24),
                Rating = 4.25,
            });
        await using (var connection = await OpenReadOnlyAsync(scratchDatabase))
        {
            var title = await ScalarStringAsync(
                connection,
                $"SELECT Title FROM GameFiles WHERE GameFileID={import.GameFileId};");
            var author = await ScalarStringAsync(
                connection,
                $"SELECT Author FROM GameFiles WHERE GameFileID={import.GameFileId};");
            var description = await ScalarStringAsync(
                connection,
                $"SELECT Description FROM GameFiles WHERE GameFileID={import.GameFileId};");
            var metadataCount = await ScalarIntAsync(
                connection,
                $"SELECT COUNT(*) FROM WinUI_IdGamesMetadata " +
                $"WHERE GameFileID={import.GameFileId} AND IdGamesID=424242;");
            var finished = await ScalarIntAsync(
                connection,
                $"SELECT Finished FROM WinUI_GameState WHERE GameFileID={import.GameFileId};");
            var refreshedMapCount = await ScalarIntAsync(
                connection,
                $"SELECT MapCount FROM GameFiles WHERE GameFileID={import.GameFileId};");
            if (title != "Improved Title"
                || author != "Better Author"
                || description != $"Updated metadata{Environment.NewLine}without local state loss"
                || metadataCount != 1
                || finished != 1
                || refreshedMapCount != 1)
            {
                throw new InvalidOperationException(
                    "Die /idgames-Metadatenverbesserung oder der lokale Zustand wurde nicht korrekt gespeichert.");
            }
        }

        var manualScreenshot1 = Path.Combine(scratchRoot, "manual-shot-1.png");
        var manualScreenshot2 = Path.Combine(scratchRoot, "manual-shot-2.png");
        using (var bitmap = new System.Drawing.Bitmap(640, 480))
        {
            using var graphics = System.Drawing.Graphics.FromImage(bitmap);
            graphics.Clear(System.Drawing.Color.DarkBlue);
            bitmap.Save(
                manualScreenshot1,
                System.Drawing.Imaging.ImageFormat.Png);
            graphics.Clear(System.Drawing.Color.DarkGreen);
            bitmap.Save(
                manualScreenshot2,
                System.Drawing.Imaging.ImageFormat.Png);
        }
        await service.AddScreenshotsAsync(
            import.GameFileId,
            [manualScreenshot1, manualScreenshot2]);
        var media = await service.LoadGameMediaAsync(import.GameFileId);
        if (media.Screenshots.Count != 2)
            throw new InvalidOperationException("Manuelle Screenshots wurden nicht gespeichert.");
        await service.SetScreenshotOrderAsync(
            import.GameFileId,
            media.Screenshots.Reverse().Select(item => item.FileId).ToArray());
        media = await service.LoadGameMediaAsync(import.GameFileId);
        await service.SetScreenshotAsTitleArtworkAsync(
            import.GameFileId,
            media.Screenshots[0].FileId);
        media = await service.LoadGameMediaAsync(import.GameFileId);
        if (media.TitleArtwork is null
            || media.Screenshots.Count != 1)
        {
            throw new InvalidOperationException(
                "Medienreihenfolge oder Titelbild-Zuweisung wurde nicht gespeichert.");
        }

        var artworkArchive = Path.Combine(scratchRoot, "titlepic-integration.zip");
        using (var archiveStream = File.Create(artworkArchive))
        using (var archive = new System.IO.Compression.ZipArchive(
                   archiveStream,
                   System.IO.Compression.ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("graphics/TITLEPIC.png");
            await using var entryStream = entry.Open();
            using var artwork = new System.Drawing.Bitmap(320, 200);
            using (var graphics = System.Drawing.Graphics.FromImage(artwork))
                graphics.Clear(System.Drawing.Color.DarkRed);
            artwork.Save(entryStream, System.Drawing.Imaging.ImageFormat.Png);
        }
        if (!await service.TryImportTitlePicAsync(
                import.GameFileId,
                artworkArchive))
        {
            throw new InvalidOperationException("TITLEPIC wurde nicht erkannt.");
        }
        var lzmaArtworkArchive = Path.Combine(
            scratchRoot,
            "titlepic-lzma-integration.zip");
        await File.WriteAllBytesAsync(
            lzmaArtworkArchive,
            Convert.FromBase64String(
                "UEsDBD8AAgAOAKAB/lw4aLZhkgAAAE0CAAAVAAAAZ3JhcGhpY3MvVElUTEVQSUMucG5nCQQFAF0AAIAAAESUBcR6J/b37omOUJCIs6rMGy5/yfdXCfHY3/i4uT2u1VxN+Id7l0jk9bbtVdqyKGznuwZeu5j91H3RNpMQm6L4AoQXv1iVJCZnToXXk1Ubq03y7rH2/KC50ZRq5MwKi/3oAs42gPoJX3XkMD2HSoNULpd5mnfqsMzpDawsB68bEa///zoWmgBQSwECPwA/AAIADgCgAf5cOGi2YZIAAABNAgAAFQAAAAAAAAAAAAAAgAEAAAAAZ3JhcGhpY3MvVElUTEVQSUMucG5nUEsFBgAAAAABAAEAQwAAAMUAAAAAAA=="));
        if (!await service.TryImportTitlePicAsync(
                import.GameFileId,
                lzmaArtworkArchive))
        {
            throw new InvalidOperationException(
                "LZMA-komprimierter TITLEPIC wurde nicht erkannt.");
        }
        var classicArtwork = Path.Combine(scratchRoot, "classic-titlepic.wad");
        CreateFlatTitlePicWad(classicArtwork);
        if (!await service.TryImportTitlePicAsync(
                import.GameFileId,
                classicArtwork))
        {
            throw new InvalidOperationException(
                "Klassischer TITLEPIC-Lump wurde nicht erkannt.");
        }
        await using (var connection = await OpenReadOnlyAsync(scratchDatabase))
        {
            var titlePicName = await ScalarStringAsync(
                connection,
                $"SELECT FileName FROM Files WHERE GameFileID={import.GameFileId} AND FileTypeID=6;");
            var thumbnailCount = await ScalarIntAsync(
                connection,
                $"SELECT COUNT(*) FROM Files WHERE GameFileID={import.GameFileId} AND FileTypeID=4;");
            if (string.IsNullOrWhiteSpace(titlePicName)
                || !File.Exists(Path.Combine(managedDirectory, "TitlePics", titlePicName))
                || thumbnailCount != 0)
            {
                throw new InvalidOperationException(
                    "Das TITLEPIC-Original wurde nicht ohne Thumbnail gespeichert.");
            }
        }

        const string portableCollection = "Portable Integration Test";
        await service.SaveGameCollectionsAsync(
            import.GameFileId,
            new HashSet<int>(),
            portableCollection);
        var personalBundle = Path.Combine(scratchRoot, "personal.dl667pack");
        await service.ExportPortableBundleAsync(
            [import.GameFileId],
            personalBundle,
            new PortableBundleExportOptions(
                IncludeGeneralMetadata: true,
                IncludePersonalMetadata: true,
                IncludeScreenshots: true,
                IncludeTitleArtwork: true,
                IncludeCollections: true,
                FavoriteGameFileIds: new HashSet<int> { import.GameFileId },
                CollectionArtworkPaths: new Dictionary<string, string>
                {
                    [portableCollection] = manualScreenshot1,
                },
                LibraryFilterCollections: new HashSet<string>
                {
                    portableCollection,
                }));
        using (var package = System.IO.Compression.ZipFile.OpenRead(personalBundle))
        {
            var manifestEntry = package.GetEntry("manifest.json")
                ?? throw new InvalidOperationException(
                    "Das portable Paket enthält kein Manifest.");
            using var manifestStream = manifestEntry.Open();
            using var manifest = await System.Text.Json.JsonDocument.ParseAsync(
                manifestStream);
            var root = manifest.RootElement;
            var packageEntry = root.GetProperty("Entries")[0];
            var collection = root.GetProperty("Collections")[0];
            if (root.GetProperty("FormatVersion").GetInt32() != 3
                || !root.GetProperty("ContainsPersonalMetadata").GetBoolean()
                || !packageEntry.GetProperty("IsFavorite").GetBoolean()
                || !collection.GetProperty("ShowAsLibraryFilter").GetBoolean()
                || string.IsNullOrWhiteSpace(
                    collection.GetProperty("Artwork").GetString()))
            {
                throw new InvalidOperationException(
                    "Das persönliche Paket enthält nicht alle Metadaten.");
            }
        }
        var bundleInspection = await service.InspectPortableBundleAsync(
            personalBundle);
        if (bundleInspection.FormatVersion != 3
            || !bundleInspection.ContainsGeneralMetadata
            || !bundleInspection.ContainsPersonalMetadata
            || !bundleInspection.ContainsScreenshots
            || !bundleInspection.ContainsTitleArtwork
            || !bundleInspection.ContainsCollections
            || bundleInspection.Entries.Single().Conflict is null)
        {
            throw new InvalidOperationException(
                "Die Paketinspektion erkennt Inhalte oder Dateikonflikte nicht korrekt.");
        }

        var cleanBundle = Path.Combine(scratchRoot, "clean.dl667pack");
        await service.ExportPortableBundleAsync(
            [import.GameFileId],
            cleanBundle,
            new PortableBundleExportOptions(
                IncludeGeneralMetadata: true,
                IncludePersonalMetadata: false,
                IncludeScreenshots: true,
                IncludeTitleArtwork: true,
                IncludeCollections: true,
                FavoriteGameFileIds: new HashSet<int> { import.GameFileId },
                CollectionArtworkPaths: new Dictionary<string, string>(),
                LibraryFilterCollections: new HashSet<string>()));
        using (var package = System.IO.Compression.ZipFile.OpenRead(cleanBundle))
        {
            var manifestEntry = package.GetEntry("manifest.json")
                ?? throw new InvalidOperationException(
                    "Das saubere Paket enthält kein Manifest.");
            using var manifestStream = manifestEntry.Open();
            using var manifest = await System.Text.Json.JsonDocument.ParseAsync(
                manifestStream);
            var root = manifest.RootElement;
            var packageEntry = root.GetProperty("Entries")[0];
            if (root.GetProperty("ContainsPersonalMetadata").GetBoolean()
                || packageEntry.GetProperty("MinutesPlayed").GetInt32() != 0
                || packageEntry.GetProperty("IsFinished").GetBoolean()
                || packageEntry.GetProperty("IsFavorite").GetBoolean())
            {
                throw new InvalidOperationException(
                    "Das saubere Paket enthält persönliche Metadaten.");
            }
        }
        var granularImport = await service.ImportPortableBundleAsync(
            cleanBundle,
            new PortableBundleImportOptions(
                IncludeGeneralMetadata: true,
                IncludePersonalMetadata: false,
                IncludeScreenshots: false,
                IncludeTitleArtwork: false,
                IncludeCollections: false,
                ConflictResolutions: new Dictionary<string, ImportFileConflictResolution>(
                    StringComparer.OrdinalIgnoreCase)
                {
                    [Path.GetFileName(importSource)] =
                        ImportFileConflictResolution.Overwrite,
                }));
        if (granularImport.ImportedEntries != 1
            || granularImport.ImportedMediaFiles != 0
            || granularImport.Collections.Count != 0
            || granularImport.FavoriteGameFileIds.Count != 0)
        {
            throw new InvalidOperationException(
                "Die granularen Importoptionen wurden nicht eingehalten.");
        }
        await using (var connection = await OpenReadOnlyAsync(scratchDatabase))
        {
            var originalNameCount = await ScalarIntAsync(
                connection,
                "SELECT COUNT(*) FROM GameFiles WHERE FileName=" +
                $"'{Path.Combine("Mods", Path.GetFileName(importSource)).Replace("'", "''")}' " +
                "COLLATE NOCASE;");
            if (originalNameCount != 1)
            {
                throw new InvalidOperationException(
                    "Der Paketimport hat den Originaldateinamen nicht konfliktfrei wiederverwendet.");
            }
        }

        var idGamesSource = Path.Combine(scratchRoot, "idgames-integration.zip");
        await File.WriteAllBytesAsync(
            idGamesSource,
            [0x50, 0x4B, 0x05, 0x06, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        var idGamesImport = await service.ImportIdGamesAsync(
            new DoomLauncher.WinUI.Models.IdGamesItem
            {
                Id = 999999,
                Title = "IdGames\t\tIntegration\tTest",
                Author = "Codex\t\tTeam",
                Description = "Metadata\t\tand source mapping\r\ntest",
                FileName = "idgames-integration.zip",
                Directory = "levels/doom2/Ports/",
                ReleaseDate = new DateTime(2026, 1, 2),
                Rating = 4.5,
                SizeBytes = 22,
            },
            idGamesSource);
        await using (var connection = await OpenReadOnlyAsync(scratchDatabase))
        {
            var title = await ScalarStringAsync(
                connection,
                $"SELECT Title FROM GameFiles WHERE GameFileID={idGamesImport.GameFileId};");
            var author = await ScalarStringAsync(
                connection,
                $"SELECT Author FROM GameFiles WHERE GameFileID={idGamesImport.GameFileId};");
            var description = await ScalarStringAsync(
                connection,
                $"SELECT Description FROM GameFiles WHERE GameFileID={idGamesImport.GameFileId};");
            var mappingCount = await ScalarIntAsync(
                connection,
                $"SELECT COUNT(*) FROM WinUI_IdGamesDownloads " +
                $"WHERE GameFileID={idGamesImport.GameFileId} AND IdGamesID=999999;");
            if (title != "IdGames Integration Test"
                || author != "Codex Team"
                || description != $"Metadata and source mapping{Environment.NewLine}test"
                || mappingCount != 1)
                throw new InvalidOperationException("Der /idgames-Import wurde nicht korrekt gespeichert.");
        }

        var systemDirectory = Environment.GetFolderPath(
            Environment.SpecialFolder.System);
        await service.SaveSourcePortAsync(
            new NativeSourcePortDefinition(
                null,
                "Native Integration Port",
                systemDirectory,
                "cmd.exe",
                ".wad,.pk3,.deh,.bex",
                "-file",
                string.Empty,
                "1.2.3-test",
                "Auto",
                string.Empty,
                ".png,.jpg",
                string.Empty,
                "ZDoomSave",
                string.Empty,
                ".zds"));
        await service.SaveIwadAsync(
            new NativeIwadDefinition(
                null,
                "Native Integration IWAD",
                import.FileName,
                import.FileName,
                "manual-test",
                unknownIwad.Md5,
                unknownIwad.FileSize));
        var hasHexenDefinition = false;
        await using (var connection = await OpenReadOnlyAsync(scratchDatabase))
        {
            hasHexenDefinition = await ScalarIntAsync(
                connection,
                "SELECT COUNT(*) FROM IWads WHERE FileName='HEXEN.WAD' COLLATE NOCASE;") > 0;
        }
        var hexddRejected = false;
        try
        {
            await service.SaveIwadAsync(
                new NativeIwadDefinition(
                    null,
                    "Deathkings integration",
                    import.FileName,
                    "HEXDD.WAD"));
        }
        catch (InvalidOperationException exception)
            when (exception.Message.Contains("HEXEN.WAD", StringComparison.Ordinal))
        {
            hexddRejected = true;
        }
        if (hexddRejected == hasHexenDefinition)
        {
            throw new InvalidOperationException(
                "Die HEXDD.WAD-Abhängigkeit von HEXEN.WAD wurde nicht korrekt validiert.");
        }
        var definitions = await service.LoadLauncherDefinitionsAsync();
        var testPort = definitions.SourcePorts.Single(
            item => item.Name == "Native Integration Port");
        var testIwad = definitions.Iwads.Single(
            item => item.Name == "Native Integration IWAD");
        if (testPort.Version != "1.2.3-test"
            || testPort.ScreenshotSupport != "Auto"
            || testPort.ScreenshotExtensions != ".png,.jpg"
            || testPort.StatisticsAdapter != "ZDoomSave"
            || testPort.SaveGameExtensions != ".zds"
            || testIwad.Version != "manual-test"
            || testIwad.Md5 != unknownIwad.Md5)
        {
            throw new InvalidOperationException(
                "Die Sourceport-Fähigkeiten wurden nicht vollständig gespeichert.");
        }
        var versionedSettings = await service.LoadSettingsAsync();
        if (!versionedSettings.SourcePorts.Any(item =>
                item.Id == testPort.SourcePortId
                && item.Name.Contains("1.2.3-test", StringComparison.Ordinal))
            || !versionedSettings.Iwads.Any(item =>
                item.Id == testIwad.IwadId
                && item.Name.Contains("manual-test", StringComparison.Ordinal)))
        {
            throw new InvalidOperationException(
                "Versionen fehlen in den Sourceport- oder IWAD-Auswahllisten.");
        }
        definitions = await service.LoadLauncherDefinitionsAsync();
        if (!definitions.SourcePorts.Any(item =>
                item.SourcePortId == testPort.SourcePortId)
            || !definitions.Iwads.Any(item =>
                item.IwadId == testIwad.IwadId))
        {
            throw new InvalidOperationException(
                "Die nativen Launcher-Definitionen wurden nicht gespeichert.");
        }

        var captureDirectory = Path.Combine(scratchRoot, "captures");
        var screenshotDirectory = Path.Combine(scratchRoot, "screenshots");
        Directory.CreateDirectory(captureDirectory);
        await using (var connection = new SqliteConnection(
                         new SqliteConnectionStringBuilder
                         {
                             DataSource = scratchDatabase,
                             Mode = SqliteOpenMode.ReadWrite,
                         }.ToString()))
        {
            await connection.OpenAsync();
            await UpsertConfigurationAsync(
                connection,
                "ScreenshotCaptureDirectories",
                captureDirectory);
            await UpsertConfigurationAsync(
                connection,
                "ScreenshotDirectory",
                screenshotDirectory);
            await UpsertConfigurationAsync(connection, "ImportScreenshots", "true");
            await using var command = connection.CreateCommand();
            command.CommandText =
                """
                UPDATE GameFiles
                SET SourcePortID=$sourcePortId, IWadID=$iwadId,
                    SettingsExtraParamsOnly=1,
                    SettingsExtraParams='/c ping 127.0.0.1 -n 3 >nul'
                WHERE GameFileID=$gameFileId;
                """;
            command.Parameters.AddWithValue("$sourcePortId", testPort.SourcePortId!.Value);
            command.Parameters.AddWithValue("$iwadId", testIwad.IwadId!.Value);
            command.Parameters.AddWithValue("$gameFileId", import.GameFileId);
            await command.ExecuteNonQueryAsync();
        }

        var launcher = new NativeGameLaunchService(
            new DoomLauncherDatabaseLocator(),
            new SystemProcessStarter());
        var launchResult = await launcher.LaunchAsync(
            new GameLaunchRequest(import.GameFileId, "Native Integration"));
        await Task.Delay(250);
        var nestedCaptureDirectory = Path.Combine(captureDirectory, "Screenshots");
        Directory.CreateDirectory(nestedCaptureDirectory);
        var capturedScreenshot = Path.Combine(nestedCaptureDirectory, "native-shot.png");
        await File.WriteAllBytesAsync(capturedScreenshot, [0x89, 0x50, 0x4E, 0x47]);
        await launchResult.Session.WaitForExitAsync();
        await using (var connection = await OpenReadOnlyAsync(scratchDatabase))
        {
            var lastPlayed = await ScalarStringAsync(
                connection,
                $"SELECT LastPlayed FROM GameFiles WHERE GameFileID={import.GameFileId};");
            var screenshotCount = await ScalarIntAsync(
                connection,
                $"SELECT COUNT(*) FROM Files " +
                $"WHERE GameFileID={import.GameFileId} AND FileTypeID=1;");
            if (string.IsNullOrWhiteSpace(lastPlayed)
                || screenshotCount == 0
                || !Directory.EnumerateFiles(screenshotDirectory).Any())
            {
                throw new InvalidOperationException(
                    "Nativer Spielstart, Spielzeit oder Screenshot-Import war nicht erfolgreich.");
            }
        }

        await ExerciseMigrationAsync(scratchRoot, scratchDatabase);
        Console.WriteLine(
            "PASS Import, Tab-Bereinigung, /idgames-IDs, LZMA-TITLEPIC, Paketmodi, Definitionen, nativer Start, Spielzeit, Screenshots und Migration (isolierte DB-Kopie)");
    }
    finally
    {
        Environment.SetEnvironmentVariable(
            DoomLauncherDatabaseLocator.DatabaseEnvironmentVariable,
            null);
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(scratchRoot))
            Directory.Delete(scratchRoot, recursive: true);
    }
}

static async Task ExerciseMigrationAsync(
    string scratchRoot,
    string sourceDatabase)
{
    var sourceRoot = Path.Combine(scratchRoot, "legacy-source");
    var sourceFiles = Path.Combine(sourceRoot, "GameFiles");
    Directory.CreateDirectory(sourceFiles);
    var sourceIwads = Path.Combine(sourceRoot, "IWADs");
    var sourcePorts = Path.Combine(sourceRoot, "Sourceports", "LegacyPort");
    var sourceTiles = Path.Combine(sourceRoot, "TileImages");
    var sourceScreenshots = Path.Combine(sourceFiles, "Screenshots");
    var sourceTitlePics = Path.Combine(sourceFiles, "TitlePics");
    Directory.CreateDirectory(sourceIwads);
    Directory.CreateDirectory(sourcePorts);
    Directory.CreateDirectory(sourceTiles);
    Directory.CreateDirectory(sourceScreenshots);
    Directory.CreateDirectory(sourceTitlePics);
    var sourceCopy = Path.Combine(sourceRoot, "DoomLauncher.sqlite");
    SqliteConnection.ClearAllPools();
    File.Copy(sourceDatabase, sourceCopy);
    await File.WriteAllTextAsync(
        Path.Combine(sourceFiles, "migration-marker.wad"),
        "migration");
    await File.WriteAllTextAsync(Path.Combine(sourceIwads, "legacy-iwad.zip"), "iwad");
    await File.WriteAllTextAsync(Path.Combine(sourcePorts, "legacy-port.exe"), "port");
    await File.WriteAllTextAsync(Path.Combine(sourceTiles, "doom.png"), "tile");
    await File.WriteAllTextAsync(Path.Combine(sourceScreenshots, "legacy-shot.png"), "shot");
    await File.WriteAllTextAsync(Path.Combine(sourceTitlePics, "legacy-title.png"), "title");
    await using (var connection = new SqliteConnection(
                     new SqliteConnectionStringBuilder
                     {
                         DataSource = sourceCopy,
                         Mode = SqliteOpenMode.ReadWrite,
                         Pooling = false,
                     }.ToString()))
    {
        await connection.OpenAsync();
        await UpsertConfigurationAsync(connection, "GameFileDirectory", "GameFiles");
        await UpsertConfigurationAsync(connection, "GameWadDirectory", "IWADs");
        await UpsertConfigurationAsync(
            connection,
            "ScreenshotDirectory",
            @"GameFiles\Screenshots");
        await using var legacySchema = connection.CreateCommand();
        legacySchema.CommandText =
            "ALTER TABLE Files DROP COLUMN DerivedFromFileID;";
        await legacySchema.ExecuteNonQueryAsync();
    }

    var migrationRoot = Path.Combine(scratchRoot, "migration-target");
    var migrationDatabase = Path.Combine(migrationRoot, "DoomLauncher.sqlite");
    Environment.SetEnvironmentVariable(
        DoomLauncherDatabaseLocator.DatabaseEnvironmentVariable,
        migrationDatabase);
    var migration = new LegacyInstallationMigrationService(
        new DoomLauncherDatabaseLocator());
    var migrationProgress = new RecordedProgress();
    var result = await migration.MigrateAsync(
        sourceRoot,
        migrationProgress);
    if (!File.Exists(result.DatabasePath)
        || !File.Exists(Path.Combine(
            migrationRoot,
            "Data",
            "Mods",
            "migration-marker.wad"))
        || !File.Exists(Path.Combine(
            migrationRoot,
            "Data",
            "GameWads",
            "legacy-iwad.zip"))
        || !File.Exists(Path.Combine(
            migrationRoot,
            "Data",
            "Sourceports",
            "LegacyPort",
            "legacy-port.exe"))
        || !File.Exists(Path.Combine(
            migrationRoot,
            "Data",
            "TileImages",
            "doom.png"))
        || !File.Exists(Path.Combine(
            migrationRoot,
            "Data",
            "Screenshots",
            "legacy-shot.png"))
        || !File.Exists(Path.Combine(
            migrationRoot,
            "Data",
            "TitlePics",
            "legacy-title.png")))
    {
        throw new InvalidOperationException(
            "Die Migration hat Datenbank oder referenzierte Dateien nicht übernommen.");
    }
    await using var migrated = await OpenReadOnlyAsync(result.DatabasePath);
    if (await ScalarStringAsync(migrated, "PRAGMA integrity_check;") != "ok")
        throw new InvalidOperationException("Die migrierte Datenbank ist nicht integer.");
    if (await ScalarIntAsync(
            migrated,
            "SELECT COUNT(*) FROM pragma_table_info('Files') " +
            "WHERE name='DerivedFromFileID';") != 1)
    {
        throw new InvalidOperationException(
            "Die Migration hat die fehlende DerivedFromFileID-Spalte nicht repariert.");
    }
    if (migrationProgress.Values.Count == 0
        || migrationProgress.Values[^1] != 100
        || migrationProgress.Values.Zip(
                migrationProgress.Values.Skip(1),
                (left, right) => right >= left)
            .Any(monotonic => !monotonic))
    {
        throw new InvalidOperationException(
            "Der Migrationsfortschritt ist unvollständig oder nicht monoton.");
    }
}

static async Task UpsertConfigurationAsync(
    SqliteConnection connection,
    string name,
    string value)
{
    await using var command = connection.CreateCommand();
    command.CommandText =
        """
        UPDATE Configuration SET Value=$value WHERE Name=$name;
        """;
    command.Parameters.AddWithValue("$name", name);
    command.Parameters.AddWithValue("$value", value);
    if (await command.ExecuteNonQueryAsync() != 0)
        return;
    command.CommandText =
        "INSERT INTO Configuration (Name, Value) VALUES ($name, $value);";
    await command.ExecuteNonQueryAsync();
}

static async Task<SqliteConnection> OpenReadOnlyAsync(string path)
{
    var connection = new SqliteConnection(new SqliteConnectionStringBuilder
    {
        DataSource = path,
        Mode = SqliteOpenMode.ReadOnly,
    }.ToString());
    await connection.OpenAsync();
    return connection;
}

static async Task<int> ScalarIntAsync(SqliteConnection connection, string sql)
{
    await using var command = connection.CreateCommand();
    command.CommandText = sql;
    return Convert.ToInt32(await command.ExecuteScalarAsync());
}

static async Task<string?> ScalarStringAsync(SqliteConnection connection, string sql)
{
    await using var command = connection.CreateCommand();
    command.CommandText = sql;
    return Convert.ToString(await command.ExecuteScalarAsync());
}

static async Task<int> CountMissingAsync(
    SqliteConnection connection,
    string sql,
    Func<string, string> resolve)
{
    var missing = 0;
    await using var command = connection.CreateCommand();
    command.CommandText = sql;
    await using var reader = await command.ExecuteReaderAsync();
    while (await reader.ReadAsync())
    {
        var value = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
        if (!string.IsNullOrWhiteSpace(value) && !File.Exists(resolve(value)))
        {
            var context = reader.FieldCount <= 1
                ? string.Empty
                : " [" + string.Join(
                    ", ",
                    Enumerable.Range(1, reader.FieldCount - 1)
                        .Select(index => reader.IsDBNull(index)
                            ? "NULL"
                            : Convert.ToString(reader.GetValue(index)) ?? string.Empty))
                    + "]";
            Console.WriteLine(
                $"INFO Missing reference: {value}{context} -> {resolve(value)}");
            missing++;
        }
    }
    return missing;
}

static async Task<int> CountMissingPairsAsync(
    SqliteConnection connection,
    string sql,
    Func<string, string, string> resolve)
{
    var missing = 0;
    await using var command = connection.CreateCommand();
    command.CommandText = sql;
    await using var reader = await command.ExecuteReaderAsync();
    while (await reader.ReadAsync())
    {
        var directory = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
        var executable = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
        var resolved = resolve(directory, executable);
        if (!string.IsNullOrWhiteSpace(executable) && !File.Exists(resolved))
        {
            Console.WriteLine(
                $"INFO Missing source port: {directory} + {executable} -> {resolved}");
            missing++;
        }
    }
    return missing;
}

static string ResolvePath(string baseDirectory, string value)
{
    value = Environment.ExpandEnvironmentVariables(value);
    return Path.GetFullPath(
        Path.IsPathFullyQualified(value)
            ? value
            : Path.Combine(baseDirectory, value));
}

static void CreateFlatTitlePicWad(string path, bool isIwad = false)
{
    var palette = new byte[256 * 3];
    for (var index = 0; index < 256; index++)
    {
        palette[index * 3] = (byte)index;
        palette[(index * 3) + 1] = (byte)(255 - index);
        palette[(index * 3) + 2] = (byte)(index / 2);
    }
    var titlePic = Enumerable.Repeat((byte)160, 320 * 200).ToArray();
    var directoryOffset = 12 + palette.Length + titlePic.Length;
    using var stream = File.Create(path);
    using var writer = new BinaryWriter(stream, System.Text.Encoding.ASCII);
    writer.Write(System.Text.Encoding.ASCII.GetBytes(isIwad ? "IWAD" : "PWAD"));
    writer.Write(2);
    writer.Write(directoryOffset);
    writer.Write(palette);
    writer.Write(titlePic);
    WriteDirectoryEntry(writer, 12, palette.Length, "PLAYPAL");
    WriteDirectoryEntry(writer, 12 + palette.Length, titlePic.Length, "TITLEPIC");

    static void WriteDirectoryEntry(
        BinaryWriter writer,
        int offset,
        int length,
        string name)
    {
        writer.Write(offset);
        writer.Write(length);
        var bytes = new byte[8];
        System.Text.Encoding.ASCII.GetBytes(name, bytes);
        writer.Write(bytes);
    }
}

static async Task VerifyFirstSetupAsync()
{
    var root = Path.Combine(
        Path.GetTempPath(),
        $"DoomLauncher-FirstSetup-{Guid.NewGuid():N}");
    Directory.CreateDirectory(root);
    var database = Path.Combine(root, "DoomLauncher.sqlite");
    Environment.SetEnvironmentVariable(
        DoomLauncherDatabaseLocator.DatabaseEnvironmentVariable,
        database);
    try
    {
        var locator = new DoomLauncherDatabaseLocator();
        var library = new SqliteNativeLibraryService(locator);
        var obsidian = new ObsidianService(locator, library);
        var setup = new FirstSetupService(
            locator,
            library,
            obsidianService: obsidian);
        await setup.EnsureDatabaseAsync();
        var legacyGameFiles = Path.Combine(root, "Data", "GameFiles");
        var legacyMods = Path.Combine(legacyGameFiles, "Mods");
        Directory.CreateDirectory(legacyMods);
        await File.WriteAllTextAsync(
            Path.Combine(legacyMods, "layout-migration-marker.pk3"),
            "layout migration");
        await using (var legacyLayoutConnection = new SqliteConnection(
                         new SqliteConnectionStringBuilder
                         {
                             DataSource = database,
                             Mode = SqliteOpenMode.ReadWrite,
                         }.ToString()))
        {
            await legacyLayoutConnection.OpenAsync();
            await UpsertConfigurationAsync(
                legacyLayoutConnection,
                "GameFileDirectory",
                "Data\\GameFiles\\");
        }
        await setup.EnsureManagedLayoutAsync();
        var gameFiles = Path.Combine(root, "Data");
        var obsidianDirectory = Path.Combine(gameFiles, "Tools", "Obsidian");
        if (!Directory.Exists(obsidianDirectory))
        {
            throw new InvalidOperationException(
                "Das portable Obsidian-Verzeichnis wurde nicht angelegt.");
        }
        var missingObsidian = await setup.ScanObsidianAsync();
        if (missingObsidian.Discovered != 0 || missingObsidian.Warnings.Count == 0)
        {
            throw new InvalidOperationException(
                "Eine fehlende Obsidian-Installation wurde nicht korrekt gemeldet.");
        }
        await File.WriteAllBytesAsync(
            Path.Combine(obsidianDirectory, "obsidian.exe"),
            [0x4D, 0x5A]);
        var detectedObsidian = await setup.ScanObsidianAsync();
        if (detectedObsidian.Discovered != 1 || detectedObsidian.Imported != 1)
        {
            throw new InvalidOperationException(
                "Die portable Obsidian-Installation wurde nicht erkannt.");
        }
        if (!File.Exists(Path.Combine(
                gameFiles,
                "Mods",
                "layout-migration-marker.pk3"))
            || Directory.Exists(legacyGameFiles))
        {
            throw new InvalidOperationException(
                "Das alte Data\\GameFiles-Layout wurde nicht vollständig nach Data migriert.");
        }
        await using (var migratedConnection = await OpenReadOnlyAsync(database))
        {
            var configuredRoot = await ScalarStringAsync(
                migratedConnection,
                "SELECT Value FROM Configuration WHERE Name='GameFileDirectory';");
            if (!string.Equals(
                    configuredRoot,
                    "Data\\",
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "GameFileDirectory verweist nach der Layoutmigration nicht auf Data.");
            }
        }

        var iwadDirectory = Path.Combine(gameFiles, "GameWads");
        Directory.CreateDirectory(iwadDirectory);
        var iwadPath = Path.Combine(iwadDirectory, "TESTIWAD.WAD");
        CreateFlatTitlePicWad(iwadPath, isIwad: true);

        var sourcePortDirectory = Path.Combine(
            gameFiles,
            "Sourceports",
            "TestPort");
        Directory.CreateDirectory(sourcePortDirectory);
        File.Copy(
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "cmd.exe"),
            Path.Combine(sourcePortDirectory, "TestPort.exe"));

        var modsDirectory = Path.Combine(gameFiles, "Mods");
        Directory.CreateDirectory(modsDirectory);
        var modPath = Path.Combine(modsDirectory, "sample.pk3");
        using (var stream = File.Create(modPath))
        using (var archive = new System.IO.Compression.ZipArchive(
                   stream,
                   System.IO.Compression.ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("README.txt");
            await using var writer = new StreamWriter(entry.Open());
            await writer.WriteAsync(
                "Title : The First Setup Title\n" +
                "Author : Setup Author\n" +
                "Description : Imported from archive text.\n" +
                "Date Finished : 2024-05-06");
        }

        var iwadProgress = new RecordedProgress();
        var sourcePortProgress = new RecordedProgress();
        var modProgress = new RecordedProgress();
        var iwads = await setup.ScanIwadsAsync(default, iwadProgress);
        var sourcePorts = await setup.ScanSourcePortsAsync(
            default,
            sourcePortProgress);
        var mods = await setup.ScanModsAsync(default, modProgress);
        if (iwads.Imported != 1
            || sourcePorts.Imported != 1
            || mods.Imported != 1
            || iwadProgress.Values.LastOrDefault() != 100
            || sourcePortProgress.Values.LastOrDefault() != 100
            || modProgress.Values.LastOrDefault() != 100)
        {
            throw new InvalidOperationException(
                $"First setup scan failed: IWAD={iwads.Imported}, " +
                $"SourcePort={sourcePorts.Imported}, Mod={mods.Imported}");
        }

        int iwadGameFileId;
        await using (var iwadConnection = await OpenReadOnlyAsync(database))
        {
            iwadGameFileId = await ScalarIntAsync(
                iwadConnection,
                "SELECT GameFileID FROM IWads LIMIT 1;");
        }
        var iwadMedia = await library.LoadGameMediaAsync(iwadGameFileId);
        if (iwadMedia.TitleArtwork is null
            || !File.Exists(iwadMedia.TitleArtwork.FullPath))
        {
            throw new InvalidOperationException(
                "First setup did not extract and assign the IWAD TITLEPIC artwork.");
        }

        int sampleModId;
        await using (var modConnection = await OpenReadOnlyAsync(database))
        {
            sampleModId = await ScalarIntAsync(
                modConnection,
                "SELECT GameFileID FROM GameFiles " +
                "WHERE FileName='Mods\\sample.pk3';");
            var importedTitle = await ScalarStringAsync(
                modConnection,
                "SELECT Title FROM GameFiles WHERE GameFileID=" + sampleModId + ";");
            var importedAuthor = await ScalarStringAsync(
                modConnection,
                "SELECT Author FROM GameFiles WHERE GameFileID=" + sampleModId + ";");
            if (importedTitle != "The First Setup Title"
                || importedAuthor != "Setup Author")
            {
                throw new InvalidOperationException(
                    "First setup did not use the archive text metadata for title and author.");
            }
        }
        var mediaSource = Path.Combine(root, "media-source.png");
        await File.WriteAllBytesAsync(
            mediaSource,
            Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
        await library.SetTitleArtworkAsync(sampleModId, mediaSource);
        await library.AddScreenshotsAsync(sampleModId, [mediaSource]);
        var media = await library.LoadGameMediaAsync(sampleModId);
        if (media.TitleArtwork is null || media.Screenshots.Count != 1)
        {
            throw new InvalidOperationException(
                "Managed title artwork and screenshot were not created.");
        }
        var titleArtworkPath = media.TitleArtwork.FullPath;
        var screenshotPath = media.Screenshots[0].FullPath;
        await library.RemoveTitleArtworkAsync(sampleModId);
        await library.RemoveScreenshotAsync(
            sampleModId,
            media.Screenshots[0].FileId);
        media = await library.LoadGameMediaAsync(sampleModId);
        if (media.TitleArtwork is not null
            || media.Screenshots.Count != 0
            || File.Exists(titleArtworkPath)
            || File.Exists(screenshotPath))
        {
            throw new InvalidOperationException(
                "Managed media deletion left database rows or physical files behind.");
        }

        var definitions = await library.LoadLauncherDefinitionsAsync();
        var iwadBytes = await File.ReadAllBytesAsync(iwadPath);
        var iwadArchivePath = Path.Combine(iwadDirectory, "TESTIWAD.zip");
        using (var stream = File.Create(iwadArchivePath))
        using (var archive = new System.IO.Compression.ZipArchive(
                   stream,
                   System.IO.Compression.ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("TESTIWAD.WAD");
            await using var destination = entry.Open();
            await using var source = File.OpenRead(iwadPath);
            await source.CopyToAsync(destination);
        }
        File.Delete(iwadPath);

        iwads = await setup.ScanIwadsAsync();
        definitions = await library.LoadLauncherDefinitionsAsync();
        var relocatedIwad = definitions.Iwads.Single();
        if (iwads.Updated != 1
            || iwads.Removed != 0
            || !relocatedIwad.ArchiveFileName.Equals(
                @"GameWads\TESTIWAD.zip",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "An existing IWAD hash was not reassigned to its new archive " +
                "during the first scan.");
        }

        await library.DeleteIwadAsync(definitions.Iwads.Single().IwadId!.Value);
        await library.DeleteSourcePortAsync(
            definitions.SourcePorts.Single().SourcePortId!.Value);
        await using (var deletedConnection = await OpenReadOnlyAsync(database))
        {
            if (await ScalarIntAsync(deletedConnection, "SELECT COUNT(*) FROM IWads;") != 0
                || await ScalarIntAsync(
                    deletedConnection,
                    "SELECT COUNT(*) FROM SourcePorts;") != 0)
            {
                throw new InvalidOperationException(
                    "Manual launcher-definition deletion did not remove both definitions.");
            }
        }

        iwads = await setup.ScanIwadsAsync();
        sourcePorts = await setup.ScanSourcePortsAsync();
        if (iwads.Imported != 1 || sourcePorts.Imported != 1)
        {
            throw new InvalidOperationException(
                "Definitions were not recreated from files after manual deletion.");
        }

        File.Delete(iwadArchivePath);
        File.Delete(Path.Combine(sourcePortDirectory, "TestPort.exe"));
        iwads = await setup.ScanIwadsAsync();
        sourcePorts = await setup.ScanSourcePortsAsync();
        if (iwads.Removed != 1
            || sourcePorts.Removed != 1
            || iwads.RemovedItems.Count != 1
            || sourcePorts.RemovedItems.Count != 1)
        {
            throw new InvalidOperationException(
                $"Missing-definition reconciliation failed: IWAD={iwads.Removed}, " +
                $"SourcePort={sourcePorts.Removed}");
        }

        using (var stream = File.Create(iwadArchivePath))
        using (var archive = new System.IO.Compression.ZipArchive(
                   stream,
                   System.IO.Compression.ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("TESTIWAD.WAD");
            await using var destination = entry.Open();
            await destination.WriteAsync(iwadBytes);
        }
        Directory.CreateDirectory(sourcePortDirectory);
        File.Copy(
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.System),
                "cmd.exe"),
            Path.Combine(sourcePortDirectory, "TestPort.exe"));
        iwads = await setup.ScanIwadsAsync();
        sourcePorts = await setup.ScanSourcePortsAsync();
        definitions = await library.LoadLauncherDefinitionsAsync();
        await library.DeleteIwadAsync(
            definitions.Iwads.Single().IwadId!.Value,
            deletePhysicalFiles: true);
        await library.DeleteSourcePortAsync(
            definitions.SourcePorts.Single().SourcePortId!.Value,
            deletePhysicalFiles: true);
        if (File.Exists(iwadArchivePath)
            || Directory.Exists(sourcePortDirectory))
        {
            throw new InvalidOperationException(
                "Optional physical definition deletion left an IWAD archive " +
                "or source-port directory behind.");
        }

        var deletableModPath = Path.Combine(modsDirectory, "delete-me.pk3");
        using (var stream = File.Create(deletableModPath))
        using (var archive = new System.IO.Compression.ZipArchive(
                   stream,
                   System.IO.Compression.ZipArchiveMode.Create))
        {
            _ = archive.CreateEntry("DELETE-ME.txt");
        }
        mods = await setup.ScanModsAsync();
        if (mods.Imported != 1)
        {
            throw new InvalidOperationException(
                "The disposable mod was not imported for physical deletion testing.");
        }
        int deletableModId;
        await using (var modConnection = await OpenReadOnlyAsync(database))
        {
            deletableModId = await ScalarIntAsync(
                modConnection,
                "SELECT GameFileID FROM GameFiles " +
                "WHERE FileName='Mods\\delete-me.pk3';");
        }
        await library.DeleteGameAsync(
            deletableModId,
            deletePhysicalFiles: true);
        if (File.Exists(deletableModPath))
        {
            throw new InvalidOperationException(
                "Optional physical mod deletion left the archive behind.");
        }
        await using (var deletedModConnection = await OpenReadOnlyAsync(database))
        {
            if (await ScalarIntAsync(
                    deletedModConnection,
                    "SELECT COUNT(*) FROM GameFiles " +
                    "WHERE GameFileID=" +
                    deletableModId.ToString(
                        System.Globalization.CultureInfo.InvariantCulture) +
                    ";") != 0)
            {
                throw new InvalidOperationException(
                    "Physical mod deletion left the database entry behind.");
            }
        }

        var missingModPath = Path.Combine(modsDirectory, "missing-after-refresh.pk3");
        using (var stream = File.Create(missingModPath))
        using (var archive = new System.IO.Compression.ZipArchive(
                   stream,
                   System.IO.Compression.ZipArchiveMode.Create))
        {
            _ = archive.CreateEntry("MISSING.txt");
        }
        mods = await setup.ScanModsAsync();
        if (mods.Imported != 1)
            throw new InvalidOperationException("Refresh test mod was not imported.");
        File.Delete(missingModPath);
        mods = await setup.ScanModsAsync();
        await using (var missingConnection = await OpenReadOnlyAsync(database))
        {
            var missingRows = await ScalarIntAsync(
                missingConnection,
                "SELECT COUNT(*) FROM GameFiles " +
                "WHERE FileName='Mods\\missing-after-refresh.pk3';");
            if (mods.Removed != 1 || missingRows != 0)
            {
                throw new InvalidOperationException(
                    "Refresh did not remove the entry for a missing managed mod archive.");
            }
        }

        var misplacedIwad = Path.Combine(modsDirectory, "MISPLACED.WAD");
        await File.WriteAllBytesAsync(misplacedIwad, iwadBytes);
        var iwadInspection = await setup.InspectModsForIwadsAsync(default);
        var iwadPrompts = iwadInspection.Prompts;
        if (iwadPrompts.Count != 1
            || !iwadPrompts[0].FileName.Equals(
                "MISPLACED.WAD",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                "An IWAD in the Mods folder was not offered for user resolution.");
        }
        var decisions = new Dictionary<string, IwadInModsAction>(
            StringComparer.OrdinalIgnoreCase)
        {
            [Path.GetFullPath(misplacedIwad)] = IwadInModsAction.MoveAndRegister,
        };
        mods = await setup.ScanModsAsync(default, null, new(decisions, iwadInspection.UnreadableArchives));
        if (mods.Updated != 1
            || File.Exists(misplacedIwad)
            || !File.Exists(Path.Combine(iwadDirectory, "MISPLACED.WAD")))
        {
            throw new InvalidOperationException(
                "The selected IWAD was not moved and registered from Mods.");
        }

        var existingArchive = Path.Combine(modsDirectory, "sample.pk3");
        var brokenArchive = Path.Combine(modsDirectory, "broken.zip");
        var healthyArchive = Path.Combine(modsDirectory, "valid-after-broken.zip");
        using (var zip = System.IO.Compression.ZipFile.Open(healthyArchive, System.IO.Compression.ZipArchiveMode.Create))
            zip.CreateEntry("maps/MAP01.wad");
        var truncatedHeader = new byte[128];
        "PK\u0003\u0004"u8.CopyTo(truncatedHeader);
        await File.WriteAllBytesAsync(existingArchive, truncatedHeader);
        await File.WriteAllBytesAsync(brokenArchive, truncatedHeader);

        var refreshInspection = await setup.InspectModsForIwadsAsync(default);
        mods = await setup.ScanModsAsync(default, null,
            new(new Dictionary<string, IwadInModsAction>(), refreshInspection.UnreadableArchives));
        var existingBytes = await File.ReadAllBytesAsync(existingArchive);
        var brokenBytes = await File.ReadAllBytesAsync(brokenArchive);
        if (refreshInspection.Prompts.Count != 0 || mods.Imported != 1 || mods.Removed != 0 || mods.Skipped < 2
            || !mods.Warnings.Any(warning => warning.Contains("sample.pk3", StringComparison.Ordinal))
            || !mods.Warnings.Any(warning => warning.Contains("broken.zip", StringComparison.Ordinal))
            || !truncatedHeader.SequenceEqual(existingBytes)
            || !truncatedHeader.SequenceEqual(brokenBytes))
        {
            throw new InvalidOperationException($"Refresh must import healthy archives and report unreadable new and registered archives without altering them. "
                + $"IWAD prompts: {refreshInspection.Prompts.Count}, imported: {mods.Imported}, removed: {mods.Removed}, warnings: {string.Join(" | ", mods.Warnings)}.");
        }

        await setup.CompleteWizardAsync();
        if (await setup.ShouldRunWizardAsync())
            throw new InvalidOperationException("First setup marker was not stored.");
        await using var connection = await OpenReadOnlyAsync(database);
        if (await ScalarIntAsync(connection, "SELECT COUNT(*) FROM IWads;") != 1
            || await ScalarIntAsync(connection, "SELECT COUNT(*) FROM SourcePorts;") != 0
            || await ScalarIntAsync(
                connection,
                "SELECT COUNT(*) FROM GameFiles WHERE FileName='Mods\\sample.pk3';") != 1)
        {
            throw new InvalidOperationException(
                "First setup did not create the expected portable database references.");
        }
    }
    finally
    {
        Environment.SetEnvironmentVariable(
            DoomLauncherDatabaseLocator.DatabaseEnvironmentVariable,
            null);
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }
}

void VerifyTileImageDefaults()
{
    var root = Path.Combine(
        Path.GetTempPath(),
        $"DoomLauncher-TileImages-{Guid.NewGuid():N}");
    try
    {
        var source = Path.Combine(root, "source");
        var destination = Path.Combine(root, "destination");
        Directory.CreateDirectory(Path.Combine(source, "colored"));
        Directory.CreateDirectory(Path.Combine(source, "grayscale"));
        Directory.CreateDirectory(Path.Combine(destination, "colored"));
        File.WriteAllText(Path.Combine(source, "colored", "doom.png"), "new-default");
        File.WriteAllText(Path.Combine(source, "grayscale", "doom.png"), "gray-default");
        File.WriteAllText(Path.Combine(destination, "colored", "doom.png"), "user-customized");

        TileImageDefaults.EnsurePortableCopies(source, destination);

        Check(
            File.ReadAllText(Path.Combine(destination, "colored", "doom.png"))
                == "user-customized"
            && File.ReadAllText(Path.Combine(destination, "grayscale", "doom.png"))
                == "gray-default"
            && TileImageDefaults.IsLegacyDefaultHash(
                "791B625046B79C23418EB1775F90D6F7E5B1CDE7119E61FFC0964718A39AD2E9"),
            "TileImage-Defaults ergänzen fehlende Dateien und bewahren Nutzeränderungen");
    }
    finally
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }
}

static async Task VerifyLegacyNotNullSchemaAsync()
{
    var database = Path.Combine(
        Path.GetTempPath(),
        $"DoomLauncher-LegacySchema-{Guid.NewGuid():N}.sqlite");
    try
    {
        await using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder
            {
                DataSource = database,
                Mode = SqliteOpenMode.ReadWriteCreate,
            }.ToString());
        await connection.OpenAsync();
        await using (var create = connection.CreateCommand())
        {
            create.CommandText =
                """
                CREATE TABLE GameFiles (GameFileID INTEGER PRIMARY KEY);
                CREATE TABLE SourcePorts (
                    SourcePortID INTEGER PRIMARY KEY,
                    Name TEXT NOT NULL);
                CREATE TABLE IWads (IWadID INTEGER PRIMARY KEY);
                CREATE TABLE Files (
                    FileID INTEGER PRIMARY KEY,
                    GameFileID INTEGER NOT NULL,
                    FileName TEXT NOT NULL,
                    FileTypeID INTEGER NOT NULL,
                    SourcePortID INTEGER NOT NULL);
                CREATE TABLE Tags (TagID INTEGER PRIMARY KEY, Name TEXT NOT NULL);
                CREATE TABLE TagMapping (FileID INTEGER NOT NULL, TagID INTEGER NOT NULL);
                INSERT INTO GameFiles (GameFileID) VALUES (1);
                INSERT INTO SourcePorts (SourcePortID, Name) VALUES (17, 'Legacy Port');
                INSERT INTO Files
                    (FileID, GameFileID, FileName, FileTypeID, SourcePortID)
                VALUES (3, 1, 'legacy-thumb.png', 4, 17);
                """;
            await create.ExecuteNonQueryAsync();
        }
        await WinUiDatabaseSchema.EnsureAsync(connection, default);
        await using var verify = connection.CreateCommand();
        verify.CommandText =
            "SELECT SourcePortID, DerivedFromFileID FROM Files WHERE FileID=3;";
        await using var reader = await verify.ExecuteReaderAsync();
        if (!await reader.ReadAsync()
            || reader.GetInt32(0) != 17
            || reader.GetInt32(1) != 17)
        {
            throw new InvalidOperationException(
                "Legacy thumbnail repair did not preserve NOT NULL SourcePortID.");
        }
        Console.WriteLine(
            "PASS Legacy Files.SourcePortID NOT NULL migration remains compatible");
    }
    finally
    {
        SqliteConnection.ClearAllPools();
        if (File.Exists(database))
            File.Delete(database);
    }
}

sealed class RecordedProgress : IProgress<double>
{
    public List<double> Values { get; } = [];

    public void Report(double value) => Values.Add(value);
}
