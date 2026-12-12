using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using Microsoft.Data.Sqlite;

internal static class ReliabilityTests
{
    private sealed class Locator(string database) : IDoomLauncherDatabaseLocator { public string FindDatabase() => database; }
    private sealed class Progress<T>(Action<T> action) : IProgress<T> { public void Report(T value) => action(value); }
    private sealed class ArchiveResponse(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(response(request));
    }
    private static void Check(bool value, string name)
    { if (!value) throw new InvalidOperationException(name); Console.WriteLine("PASS " + name); }
    private static async Task RejectAsync(Func<Task> action, string name)
    { try { await action(); } catch (Exception error) when (error is IOException or InvalidDataException or InvalidOperationException or OperationCanceledException) { Check(true, name); return; } throw new InvalidOperationException(name); }

    public static async Task PrepareUiAsync(string root, int count = 65)
    {
        if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
            throw new InvalidOperationException("UI fixture target must be empty.");
        Directory.CreateDirectory(root);
        var database = Path.Combine(root, "DoomLauncher.sqlite");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "DoomLauncher.Empty.sqlite"), database);
        var locator = new Locator(database); var library = new SqliteNativeLibraryService(locator);
        var setup = new FirstSetupService(locator, library);
        await setup.EnsureManagedLayoutAsync(); await setup.CompleteWizardAsync();
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
        await connection.OpenAsync();
        using var transaction = connection.BeginTransaction();
        for (var index = 0; index < count; index++)
        {
            await using var insert = connection.CreateCommand();
            insert.Transaction = transaction;
            insert.CommandText = "INSERT INTO GameFiles(FileName,Title,Author,Downloaded,MinutesPlayed,IsSyncNeeded) VALUES($file,$title,'UI test','2020-01-01',0,1);";
            insert.Parameters.AddWithValue("$file", $"Mods/seed-{index}.zip"); insert.Parameters.AddWithValue("$title", $"Seed {index:000}");
            await insert.ExecuteNonQueryAsync();
        }
        transaction.Commit();
        var statePath = Path.Combine(root, "Data", "UserState", "DoomLauncher.WinUI.state.json");
        Directory.CreateDirectory(Path.GetDirectoryName(statePath)!);
        await File.WriteAllTextAsync(statePath, """
            {
              "AchievementNotificationsInitialized": true,
              "NotifiedAchievementKeys": ["library.1", "library.3"],
              "UnseenAchievementKeys": ["library.1"],
              "PendingAchievementPopups": ["library.1"]
            }
            """);
        var inputs = Path.Combine(root, "UIInputs"); Directory.CreateDirectory(inputs);
        MakeArchive(inputs, "ui-alpha", "UI Alpha"); MakeArchive(inputs, "ui-beta", "UI Beta");
        var artwork = Path.Combine(root, "Data", "AchievementArtwork", "Originals");
        Directory.CreateDirectory(artwork);
        using (var picture = new System.Drawing.Bitmap(16, 16))
        {
            using (var graphics = System.Drawing.Graphics.FromImage(picture))
                graphics.FillRectangle(System.Drawing.Brushes.Cyan, 3, 3, 10, 10);
            picture.Save(Path.Combine(artwork, "ykeya0.png"), System.Drawing.Imaging.ImageFormat.Png);
        }
        await File.WriteAllTextAsync(Path.Combine(root, ".ui-test-instance"), "isolated-ui-fixture");
        Console.WriteLine("UI fixture ready: " + root);
    }

    public static async Task RunAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "DoomLauncher reliability " + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await VerifyRefreshAsync();
            VerifyCollection();
            VerifyFeaturedSelection();
            await VerifySettingsAsync(root);
            await VerifyLeaseAsync(root);
            await VerifyIwadMetadataProtectionAsync(root);
            await VerifyBackupsAndDuplicatesAsync(root);
            await VerifyStartupMapBackfillAsync(root);
            await VerifyBulkCatalogArtworkAsync(root);
            await VerifyLaunchChoicesAsync(root);
            await VerifyClassicMediaWritesAsync(root);
            await VerifyUrlArchiveAsync(root);
            await VerifyIdGamesDownloadAsync(root);
        }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
    }

    private static async Task VerifyLaunchChoicesAsync(string root)
    {
        var fixture = Path.Combine(root, "launch-choices");
        await PrepareUiAsync(fixture, count: 1);
        var database = Path.Combine(fixture, "DoomLauncher.sqlite");
        var locator = new Locator(database);
        var library = new SqliteNativeLibraryService(locator);
        var catalog = new SqliteLaunchOptionsCatalog(locator, new UiLocalization());
        await using var connection = new SqliteConnection($"Data Source={database}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO SourcePorts (Name, Directory, Executable, SupportedExtensions, FileOption, ExtraParameters, Archived, LaunchType)
            VALUES ('Hidden port', '.', 'hidden.exe', '.wad', '-file', '', 1, 0),
                   ('Active port', '.', 'active.exe', '.wad', '-file', '', 0, 0);
            UPDATE GameFiles SET Map = NULL;
            SELECT GameFileID FROM GameFiles LIMIT 1;
            """;
        var id = Convert.ToInt32(await command.ExecuteScalarAsync());
        var launch = await catalog.LoadAsync(id);
        var settings = await library.LoadSettingsAsync();
        var edit = await library.LoadGameAsync(id);
        Check(launch.Maps.Count == 1 && launch.Maps[0].Value is null,
            "An entry without stored maps still offers automatic launch");
        Check(launch.SourcePorts.Count(port => port.Id is null) == 1
            && launch.SourcePorts.Any(port => port.Name == "Active port")
            && launch.SourcePorts.All(port => port.Name != "Hidden port")
            && settings.SourcePorts.Any(port => port.Name == "Hidden port")
            && edit.SourcePorts.Any(port => port.Name == "Hidden port"),
            "Archived ports remain editable and are excluded from launch");
        await RejectAsync(() => catalog.LoadAsync(-1), "A missing game is distinct from a missing map list");
    }

    private static async Task VerifyClassicMediaWritesAsync(string root)
    {
        var fixture = Path.Combine(root, "classic-media");
        await PrepareUiAsync(fixture, count: 2);
        var database = Path.Combine(fixture, "DoomLauncher.sqlite");
        var library = new SqliteNativeLibraryService(new Locator(database));
        await using var connection = new SqliteConnection($"Data Source={database}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DROP TABLE Files;
            CREATE TABLE Files (
                FileID INTEGER PRIMARY KEY AUTOINCREMENT, GameFileID INTEGER NOT NULL,
                FileName TEXT NOT NULL, DateCreated TEXT NOT NULL, FileTypeID INTEGER NOT NULL,
                SourcePortID INTEGER NOT NULL, Description TEXT, OriginalFileName TEXT, OriginalFilePath TEXT,
                FileOrder INTEGER NOT NULL DEFAULT 0, UserTitle TEXT, UserDescription TEXT, Map TEXT,
                DerivedFromFileID INTEGER, IsMain INTEGER NOT NULL DEFAULT 0
            );
            SELECT MIN(GameFileID) FROM GameFiles;
            """;
        var gameId = Convert.ToInt32(await command.ExecuteScalarAsync());
        var picture = Path.Combine(fixture, "Data", "AchievementArtwork", "Originals", "ykeya0.png");
        await library.AddScreenshotsAsync(gameId, [picture]);
        var screenshot = (await library.LoadGameMediaAsync(gameId)).Screenshots.Single();
        await library.SetScreenshotAsTitleArtworkAsync(gameId, screenshot.FileId);
        var media = await library.LoadGameMediaAsync(gameId);
        command.CommandText = "SELECT SourcePortID FROM Files WHERE FileTypeID=6;";
        Check(media.TitleArtwork is not null && File.Exists(media.TitleArtwork.FullPath) && media.Screenshots.Count == 0
            && Convert.ToInt32(await command.ExecuteScalarAsync()) == -1,
            "Classic NOT NULL Files.SourcePortID permits adding and promoting a screenshot to title artwork");
        command.CommandText = "SELECT MAX(GameFileID) FROM GameFiles;";
        var otherId = Convert.ToInt32(await command.ExecuteScalarAsync());
        await library.AddScreenshotsAsync(gameId, [picture]);
        var shared = (await library.LoadGameMediaAsync(gameId)).Screenshots.Single();
        command.CommandText = """
            INSERT INTO Files(GameFileID, FileName, DateCreated, FileTypeID, SourcePortID)
                SELECT $other, FileName, DateCreated, FileTypeID, SourcePortID FROM Files WHERE GameFileID=$game;
            INSERT INTO Files(GameFileID, FileName, DateCreated, FileTypeID, SourcePortID)
                VALUES ($game, $external, '2026-01-01', 4, -1);
            """;
        command.Parameters.AddWithValue("$other", otherId);
        command.Parameters.AddWithValue("$game", gameId);
        command.Parameters.AddWithValue("$external", picture);
        await command.ExecuteNonQueryAsync();
        command.CommandText = """
            CREATE TRIGGER abort_promotion BEFORE DELETE ON Files WHEN OLD.FileTypeID=1
            BEGIN SELECT RAISE(ABORT, 'simulated screenshot failure'); END;
            """;
        await command.ExecuteNonQueryAsync();
        try
        {
            await library.SetScreenshotAsTitleArtworkAsync(gameId, shared.FileId);
            throw new InvalidOperationException("The failing screenshot trigger did not run.");
        }
        catch (SqliteException error) when (error.Message.Contains("simulated screenshot failure")) { }
        var rolledBack = await library.LoadGameMediaAsync(gameId);
        Check(rolledBack.TitleArtwork?.FullPath == media.TitleArtwork!.FullPath
            && rolledBack.Screenshots.Single().FileId == shared.FileId && File.Exists(picture),
            "Failed screenshot promotion rolls back both media changes together");
        command.CommandText = "DROP TRIGGER abort_promotion;";
        await command.ExecuteNonQueryAsync();
        await library.SetScreenshotAsTitleArtworkAsync(gameId, shared.FileId);
        var remaining = await library.LoadGameMediaAsync(otherId);
        Check(File.Exists(picture) && remaining.TitleArtwork?.FullPath == media.TitleArtwork!.FullPath
            && remaining.Screenshots.SingleOrDefault()?.FullPath == shared.FullPath,
            "Promoting a screenshot preserves shared media and files outside the managed artwork folders");
        await library.RemoveTitleArtworkAsync(otherId);
        await library.RemoveScreenshotAsync(otherId, remaining.Screenshots.Single().FileId);
        Check(!File.Exists(shared.FullPath) && !File.Exists(media.TitleArtwork!.FullPath),
            "Removing the last reference still cleans up the managed media files");
    }

    private static async Task VerifyBulkCatalogArtworkAsync(string root)
    {
        var fixture = Path.Combine(root, "catalog-artwork");
        await PrepareUiAsync(fixture);
        var locator = new Locator(Path.Combine(fixture, "DoomLauncher.sqlite"));
        var library = new SqliteNativeLibraryService(locator);
        var catalog = new SqliteLibraryCatalog(locator, new UiLocalization());
        var originals = (await catalog.LoadAsync()).Entries.Take(2).ToArray();
        var title = Path.Combine(fixture, "classic.png");
        var screenshot = Path.Combine(fixture, "capture.png");
        using (var picture = new System.Drawing.Bitmap(320, 200)) picture.Save(title, System.Drawing.Imaging.ImageFormat.Png);
        using (var picture = new System.Drawing.Bitmap(800, 600)) picture.Save(screenshot, System.Drawing.Imaging.ImageFormat.Png);
        foreach (var entry in originals)
        {
            await library.SetTitleArtworkAsync(entry.GameFileId, title);
            await library.AddScreenshotsAsync(entry.GameFileId, [screenshot]);
        }
        var missing = (await library.LoadGameMediaAsync(originals[1].GameFileId)).TitleArtwork!.FullPath;
        var existing = (await library.LoadGameMediaAsync(originals[0].GameFileId)).TitleArtwork!.FullPath;
        await catalog.LoadAsync();
        using (File.Open(existing, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var warm = await catalog.LoadAsync();
            Check(warm.Entries.Single(entry => entry.GameFileId == originals[0].GameFileId).UsesDoomPixelAspect,
                "Unchanged title pictures retain their VGA correction without reopening the file");
        }
        File.Copy(screenshot, missing, overwrite: true);
        var changed = await catalog.LoadAsync();
        Check(!changed.Entries.Single(entry => entry.GameFileId == originals[1].GameFileId).UsesDoomPixelAspect,
            "Replacing a title picture invalidates its cached VGA correction");
        await File.WriteAllTextAsync(Path.Combine(fixture, "Data", "UserState", "titlepic-aspects-v1.json"), "{");
        var recovered = await catalog.LoadAsync();
        Check(recovered.Entries.Single(entry => entry.GameFileId == originals[0].GameFileId).UsesDoomPixelAspect,
            "An unreadable aspect cache is rebuilt from the original artwork");
        File.Delete(missing);
        var items = (await catalog.LoadAsync()).Entries.ToDictionary(entry => entry.GameFileId);
        foreach (var original in originals)
        {
            var bulk = items[original.GameFileId];
            var single = (await catalog.LoadEntryAsync(original.GameFileId))!;
            Check(bulk.ArtworkPath == single.ArtworkPath && bulk.DetailArtworkPath == single.DetailArtworkPath
                && bulk.ScreenshotPaths.SequenceEqual(single.ScreenshotPaths) && bulk.ScreenshotPaths.Count == 1
                && bulk.UsesDoomPixelAspect == (original == originals[0]) && single.UsesDoomPixelAspect == bulk.UsesDoomPixelAspect,
                "Bulk artwork reads match single-entry results, retaining screenshots and applying VGA correction only to the existing title picture");
        }
    }

    private static async Task VerifyStartupMapBackfillAsync(string root)
    {
        var fixture = Path.Combine(root, "map-backfill");
        await PrepareUiAsync(fixture);
        await PerformanceTests.PrepareCollectionsAndArchiveAsync(fixture, 65);
        var source = Path.Combine(fixture, "UIInputs", "ui-alpha.zip");
        var first = Path.Combine(fixture, "Data", "Mods", "seed-0.zip");
        var second = Path.Combine(fixture, "Data", "Mods", "seed-1.zip");
        File.Copy(source, first);
        File.Copy(source, second);
        var database = Path.Combine(fixture, "DoomLauncher.sqlite");
        var library = new SqliteNativeLibraryService(new Locator(database));
        await using var connection = new SqliteConnection($"Data Source={database}");
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE GameFiles SET Map='MAP05', MapCount=1 WHERE FileName='Mods/seed-2.zip';
            CREATE TRIGGER reject_second_backfill BEFORE UPDATE OF Map ON GameFiles
            WHEN OLD.FileName='Mods/seed-1.zip' BEGIN SELECT RAISE(ABORT, 'fixture backfill failure'); END;
            """;
        await command.ExecuteNonQueryAsync();
        var failed = false;
        try { await library.BackfillMapMetadataAsync(); }
        catch (SqliteException exception) when (exception.Message.Contains("fixture backfill failure", StringComparison.Ordinal)) { failed = true; }
        command.CommandText = """
            SELECT (SELECT COUNT(*) FROM GameFiles WHERE Map='MAP01')
                 + (SELECT COUNT(*) FROM WinUI_Migrations WHERE MigrationKey='MapMetadataV1');
            """;
        Check(failed && Convert.ToInt32(await command.ExecuteScalarAsync()) == 0,
            "A failed startup map backfill rolls back both entry updates and the completion marker");
        command.CommandText = "DROP TRIGGER reject_second_backfill;";
        await command.ExecuteNonQueryAsync();
        Check(await library.BackfillMapMetadataAsync() == 2 && await library.BackfillMapMetadataAsync() == 0,
            "The startup backfill retries safely and skips its completed migration");
        command.CommandText = "SELECT COUNT(*) FROM GameFiles WHERE MapCount=1 AND Map IN ('MAP01', 'MAP05');";
        Check(Convert.ToInt32(await command.ExecuteScalarAsync()) == 3
            && File.ReadAllBytes(first).SequenceEqual(File.ReadAllBytes(source))
            && File.ReadAllBytes(second).SequenceEqual(File.ReadAllBytes(source)),
            "The archive inventory retains offline map metadata and leaves present archives intact");
    }

    private static async Task VerifyUrlArchiveAsync(string root)
    {
        var uri = new Uri("https://example.invalid/download");
        var bytes = "archive fixture"u8.ToArray();
        using var client = new HttpClient(new ArchiveResponse(request =>
        {
            var content = new ByteArrayContent(bytes);
            content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileNameStar = "Doom test.pk3" };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = content, RequestMessage = request };
        }));
        var staging = Path.Combine(root, "url-download");
        var path = await UrlArchiveDownload.DownloadAsync(client, uri, staging, null, default);
        var received = path is null ? [] : await File.ReadAllBytesAsync(path);
        Check(path == Path.Combine(staging, "Doom test.pk3") && bytes.SequenceEqual(received),
            "URL import stages the original response bytes under the supported download filename");
        using var page = new HttpClient(new ArchiveResponse(request => new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("<html>not an archive</html>", System.Text.Encoding.UTF8, "text/html"), RequestMessage = request }));
        Check(await UrlArchiveDownload.DownloadAsync(page, new Uri(uri, "/fake.zip"), staging, null, default) is null
            && !UrlArchiveDownload.IsHttpUrl(new Uri("file:///archive.wad")),
            "URL import rejects HTML pages and accepts only HTTP and HTTPS addresses");

        var attachment = new Uri("https://www.doomworld.com/applications/core/interface/file/attachment.php?id=430570");
        var zip = "PK\x03\x04-test"u8.ToArray();
        using var unnamed = new HttpClient(new ArchiveResponse(request => new HttpResponseMessage(HttpStatusCode.OK)
            { RequestMessage = request, Content = new ByteArrayContent(zip) }));
        var named = await UrlArchiveDownload.DownloadAsync(unnamed, attachment, staging, null, default);
        Check(named == Path.Combine(staging, "doomworld-attachment-430570.zip") && (await File.ReadAllBytesAsync(named)).SequenceEqual(zip),
            "Doomworld attachment URLs use a unique archive name when the response omits one");
        using var blocked = new HttpClient(new ArchiveResponse(request => new HttpResponseMessage(HttpStatusCode.Forbidden)
            { RequestMessage = request, Content = new StringContent("<html>Verification</html>", System.Text.Encoding.UTF8, "text/html") }));
        var browserRequired = false;
        try { await UrlArchiveDownload.DownloadAsync(blocked, attachment, staging, null, default); }
        catch (BrowserArchiveDownloadRequiredException error) { browserRequired = error.Url == attachment; }
        Check(browserRequired, "Protected Doomworld attachments enter the browser-assisted download flow");

        var requests = new List<Uri>();
        var firstMirror = new Uri("https://mirror.invalid/pub/idgames/");
        var validZip = await File.ReadAllBytesAsync(MakeArchive(root, "detail-archive", "Detail Archive"));
        using var mirror = new HttpClient(new ArchiveResponse(request =>
        {
            requests.Add(request.RequestUri!);
            return new HttpResponseMessage(request.RequestUri!.Host == firstMirror.Host ? HttpStatusCode.NotFound : HttpStatusCode.OK)
                { RequestMessage = request, Content = new ByteArrayContent(validZip) };
        }));
        var idgames = new Uri("https://www.doomworld.com/idgames/levels/doom2/Ports/j-l/ka_bor2024");
        var mirrorFile = await UrlArchiveDownload.DownloadAsync(mirror, idgames, staging, null, default, firstMirror);
        const string relative = "levels/doom2/Ports/j-l/ka_bor2024.zip";
        Check(mirrorFile == Path.Combine(staging, "ka_bor2024.zip")
            && requests.SequenceEqual([new Uri(firstMirror, relative), new Uri(new Uri(UrlArchiveDownload.DefaultIdGamesMirror), relative)])
            && UrlArchiveDownload.TryGetIdGamesPath(new Uri("https://www.doomworld.com/idgames/levels/%2Foutside/anything")) is null,
            "Doomworld /idgames detail URLs resolve through the configured mirror and a public fallback");
    }

    private static async Task VerifyIdGamesDownloadAsync(string root)
    {
        var fixture = Path.Combine(root, "idgames-download");
        Directory.CreateDirectory(fixture);
        var database = Path.Combine(fixture, "DoomLauncher.sqlite");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "DoomLauncher.Empty.sqlite"), database);
        var locator = new Locator(database);
        var library = new SqliteNativeLibraryService(locator);
        await new FirstSetupService(locator, library).EnsureManagedLayoutAsync();

        const string archivePath = "levels/doom2/m-o/nuts.zip";
        var quaddicted = new Uri("https://www.quaddicted.com/files/idgames/" + archivePath);
        var standard = new Uri(UrlArchiveDownload.DefaultIdGamesMirror + archivePath);
        var berlin = new Uri("https://ftp.fu-berlin.de/pc/games/idgames/" + archivePath);
        var custom = new Uri("https://mirror.invalid/custom/" + archivePath);
        var requests = new List<Uri>();
        var archive = await File.ReadAllBytesAsync(MakeArchive(fixture, "archive-fixture", "Mirror fixture"));
        var destination = Path.Combine(fixture, "nuts.zip");
        var item = new IdGamesItem
        {
            Id = 11402, Title = "Mirror fixture", Author = "Tester", Description = "",
            FileName = "nuts.zip", Directory = "levels/doom2/m-o/"
        };
        var mirror = "https://www.quaddicted.com/files/idgames/";
        await SetMirrorAsync(mirror);
        Check(UrlArchiveDownload.FailureKey(new HttpRequestException("offline")) == "UxNetwork"
            && UrlArchiveDownload.FailureKey(new HttpRequestException("mirror", new InvalidDataException())) == "UxMirror"
            && UrlArchiveDownload.FailureKey(new IOException("locked")) == "UxLocal"
            && UrlArchiveDownload.FailureKey(new UnauthorizedAccessException()) == "UxLocal"
            && UrlArchiveDownload.FailureKey(new InvalidDataException(), true) == "UxImportError",
            "Network, mirror, import and local write failures have distinct actions");
        using (var service = Open(_ => Success(archive)))
            await service.DownloadAsync(item, destination, alternateMirror: true);
        Check(requests.SequenceEqual([berlin]) && await ReadMirrorAsync() == mirror, "Explicit mirror retry leaves preferences intact");
        requests.Clear();

        using (var service = Open(uri => uri == quaddicted ? new(HttpStatusCode.NotFound) : Success(archive)))
            await service.DownloadAsync(item, destination);
        var imported = await library.ImportIdGamesAsync(item, destination);
        var catalog = await new SqliteLibraryCatalog(locator, new UiLocalization()).LoadAsync();
        Check(requests.SequenceEqual([quaddicted, standard])
            && catalog.Entries.Any(entry => entry.GameFileId == imported.GameFileId && entry.Title == item.Title)
            && await ReadMirrorAsync() == mirror,
            "The migrated Quaddicted 404 falls back to the default mirror and the archive imports without changing settings");

        requests.Clear();
        await SetMirrorAsync("https://mirror.invalid/custom/");
        using (var service = Open(_ => Success(archive)))
            await service.DownloadAsync(item, destination);
        Check(requests.SequenceEqual([custom]) && (await File.ReadAllBytesAsync(destination)).SequenceEqual(archive),
            "A working custom /idgames mirror is used without contacting any fallback");

        requests.Clear();
        using (var service = Open(uri => uri == custom ? throw new HttpRequestException("Network fixture")
                   : Success(uri == standard ? "Invalid ZIP"u8.ToArray() : archive)))
            await service.DownloadAsync(item, destination);
        Check(requests.SequenceEqual([custom, standard, berlin]) && (await File.ReadAllBytesAsync(destination)).SequenceEqual(archive),
            "/idgames tries the next mirror after network failure and an invalid ZIP");

        requests.Clear();
        using (var service = Open(_ => new(HttpStatusCode.NotFound)))
        {
            try
            {
                await service.DownloadAsync(item, destination);
                throw new InvalidOperationException("The missing archive was reported as downloaded.");
            }
            catch (HttpRequestException error) when (error.InnerException is HttpRequestException { StatusCode: HttpStatusCode.NotFound }) { }
        }
        Check(requests.SequenceEqual([custom, standard, berlin]) && (await File.ReadAllBytesAsync(destination)).SequenceEqual(archive)
            && !Directory.EnumerateFiles(fixture, "*.partial").Any(),
            "When every mirror fails, /idgames reports failure and preserves the existing destination");

        requests.Clear();
        using (var service = Open(_ => Success(archive)))
            await RejectAsync(() => service.DownloadAsync(item, Path.Combine(fixture, "missing-directory", "nuts.zip")),
                "A local /idgames write error reaches the caller");
        Check(requests.SequenceEqual([custom]), "A local write error does not try another mirror");

        requests.Clear();
        using var cancellation = new CancellationTokenSource();
        using (var service = Open(_ =>
        {
            cancellation.Cancel();
            return new(HttpStatusCode.NotFound);
        }))
            await RejectAsync(() => service.DownloadAsync(item, destination, cancellationToken: cancellation.Token),
                "An /idgames download can be cancelled");
        Check(requests.SequenceEqual([custom]), "Cancellation stops /idgames fallback before the next request");

        IdGamesService Open(Func<Uri, HttpResponseMessage> response) => new(locator, new HttpClient(new ArchiveResponse(request =>
        {
            requests.Add(request.RequestUri!);
            return response(request.RequestUri!);
        })));

        static HttpResponseMessage Success(byte[] data) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };

        async Task SetMirrorAsync(string value)
        {
            await using var connection = new SqliteConnection($"Data Source={database}");
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE Configuration SET Value = $value WHERE Name = 'MirrorUrl'";
            command.Parameters.AddWithValue("$value", value);
            Check(await command.ExecuteNonQueryAsync() == 1, "The fixture contains a persisted /idgames mirror");
        }

        async Task<string?> ReadMirrorAsync()
        {
            await using var connection = new SqliteConnection($"Data Source={database}");
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT Value FROM Configuration WHERE Name = 'MirrorUrl'";
            return (string?)await command.ExecuteScalarAsync();
        }
    }

    private static void VerifyFeaturedSelection()
    {
        var favorites = Enumerable.Range(1, 24).ToArray();
        var mods = favorites.Append(100).ToArray();
        var random = new Random(667);
        var seen = new HashSet<int>(); int? previous = null;
        for (var index = 0; index < 1000; index++)
        {
            var next = FeaturedModSelector.Choose(favorites, mods, previous, true, random);
            if (!next.HasValue || next == previous || !favorites.Contains(next.Value))
                throw new InvalidOperationException("Featured must rotate within the complete favorite pool.");
            seen.Add(next.Value); previous = next;
        }
        Check(seen.Count == favorites.Length, "Featured uses all favorites, including those outside the visible Home rail, without immediate repeats");
        Check(FeaturedModSelector.Choose(favorites, mods, previous, false, random) == previous,
            "Background Home rebuild retains the featured favorite");
        Check(FeaturedModSelector.Choose([7], mods, 7, true, random) == 7, "Single favorite remains featured");
        Check(FeaturedModSelector.Choose([], [7, 8], 7, true, random) == 8, "Featured falls back to available mods when there are no favorites");
        Check(FeaturedModSelector.Choose([], [], null, true, random) is null, "Empty library has no featured selection");
        Check(FeaturedModSelector.Choose([2], mods, 1, false, random) == 2, "Removing the current featured favorite selects an eligible favorite");
        var startupSelections = Enumerable.Range(0, 100).Select(_ => FeaturedModSelector.Choose(favorites, mods, null, false, random)).Distinct().Count();
        Check(startupSelections > 1, "Initial featured selection is randomized");
    }

    private static async Task VerifyIwadMetadataProtectionAsync(string root)
    {
        var folder = Path.Combine(root, "iwad-protection"); Directory.CreateDirectory(folder);
        var database = Path.Combine(folder, "DoomLauncher.sqlite");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "DoomLauncher.Empty.sqlite"), database);
        var locator = new Locator(database); var library = new SqliteNativeLibraryService(locator);
        await new FirstSetupService(locator, library).EnsureManagedLayoutAsync();
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO GameFiles(GameFileID,FileName,Title,Author,MapCount,MinutesPlayed,IsSyncNeeded)
            VALUES(50001,'GameWads/doom.zip','Doom (Registered)','id Software',27,42,1),
                  (50002,'Mods/example.zip','Example','Mapper',1,17,1);
            INSERT INTO IWads(Name,FileName,GameFileID) VALUES('Doom (Registered)','DOOM.WAD',50001);
            INSERT INTO WinUI_IdGamesMetadata(GameFileID,IdGamesID,ArchiveDirectory,ScrapedAt)
            VALUES(50001,16276,'levels/doom/a-c/','2026-07-29');
            """;
        await command.ExecuteNonQueryAsync();
        var metadata = new DoomLauncher.WinUI.Models.IdGamesItem { Id = 999, Title = "Wrong mod", Author = "Modder",
            Description = "Mod metadata", Directory = "levels/doom/", FileName = "example.zip", Rating = 5 };
        await RejectAsync(() => library.UpdateGameFromIdGamesAsync(50001, metadata), "Registered IWAD rejects mod metadata even with an existing wrong link");
        command.CommandText = "SELECT Title || '|' || Author || '|' || MapCount || '|' || MinutesPlayed FROM GameFiles WHERE GameFileID=50001;";
        Check(Convert.ToString(await command.ExecuteScalarAsync()) == "Doom (Registered)|id Software|27|42", "Rejected IWAD refresh leaves game metadata and playtime unchanged");
        command.CommandText = "SELECT IdGamesID FROM WinUI_IdGamesMetadata WHERE GameFileID=50001;";
        Check(Convert.ToInt32(await command.ExecuteScalarAsync()) == 16276, "Rejected IWAD refresh does not write a new metadata link");
        await library.UpdateGameFromIdGamesAsync(50002, metadata);
        command.CommandText = "SELECT Title || '|' || MinutesPlayed FROM GameFiles WHERE GameFileID=50002;";
        Check(Convert.ToString(await command.ExecuteScalarAsync()) == "Wrong mod|17", "Normal mod metadata refresh remains available and preserves playtime");
    }

    private static async Task VerifyRefreshAsync()
    {
        var coordinator = new RefreshCoordinator(); var count = 0; var last = 0;
        var started = new TaskCompletionSource(); var resume = new TaskCompletionSource();
        var running = coordinator.RequestAsync(async () => { count++; started.SetResult(); await resume.Task; return true; });
        await started.Task;
        var waiters = Enumerable.Range(1, 10).Select(index => coordinator.RequestAsync(() =>
            { count++; last = index; return Task.FromResult(true); })).ToArray();
        resume.SetResult(); await Task.WhenAll(waiters.Append(running));
        Check(count == 2 && last == 10, "Concurrent refresh requests coalesce and replay the newest request");
        await RejectAsync(() => coordinator.RequestAsync(() => throw new IOException("injected")), "Refresh errors propagate");
        Check(await coordinator.RequestAsync(() => Task.FromResult(true)), "Refresh coordinator recovers after failure");
    }

    private static void VerifyCollection()
    {
        var a = new object(); var b = new object(); var c = new object(); var d = new object();
        var values = new ObservableCollection<object> { a, b, c }; var resets = 0;
        values.CollectionChanged += (_, args) => { if (args.Action == NotifyCollectionChangedAction.Reset) resets++; };
        CollectionReconciler.Apply(values, new[] { c, a, d });
        Check(resets == 0 && values.SequenceEqual(new[] { c, a, d }), "Reconcile preserves collection identity and avoids reset notifications");
    }

    private static async Task VerifySettingsAsync(string root)
    {
        var before = Environment.GetEnvironmentVariable(JsonUserLibraryStateStore.StateEnvironmentVariable);
        var path = Path.Combine(root, "settings", "state.json");
        Environment.SetEnvironmentVariable(JsonUserLibraryStateStore.StateEnvironmentVariable, path);
        try
        {
            var store = new JsonUserLibraryStateStore();
            var original = UserLibraryState.Empty with { Language = "de-DE" };
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, """{"Language":"es-ES","ExpandedIwadVersionGroups":[null,"doom","","DOOM"]}""");
            var mixed = await store.LoadAsync();
            Check(mixed.Language == "es-ES" && mixed.ExpandedIwadVersionGroups?.SetEquals(["doom"]) == true,
                "Null or empty version group keys do not block loading other preferences");
            await File.WriteAllTextAsync(path, "{\"UnseenAchievementKeys\":[\"first\",\"second\"]}");
            var migrated = await store.LoadAsync();
            Check(migrated.PendingAchievementPopups!.SequenceEqual(new[] { "first", "second" }),
                "Previously unseen achievements are queued on the first launch after update");
            Check(!migrated.HideTrash && migrated.TrashGameFileIds?.Count == 0,
                "Existing portable settings start with trash visible and no marked items");
            await store.SaveAsync(migrated with { PendingAchievementPopups = ["second"] });
            Check((await new JsonUserLibraryStateStore().LoadAsync()).PendingAchievementPopups!.SequenceEqual(new[] { "second" }),
                "A shown achievement stays dismissed across restart while the next one remains queued");
            await Task.WhenAll(
                store.UpdateAsync(state => state with { TrashGameFileIds = new HashSet<int> { 667 }, HideTrash = true }),
                store.UpdateAsync(state => state with { TileWidth = 216, FavoriteGameFileIds = new HashSet<int> { 668 } }));
            var marked = await new JsonUserLibraryStateStore().LoadAsync();
            Check(marked.HideTrash && marked.TrashGameFileIds?.SetEquals([667]) == true
                && marked.TileWidth == 216 && marked.FavoriteGameFileIds.SetEquals([668]),
                "Concurrent portable settings updates preserve trash, favorites and tile size on restart");
            await store.SaveAsync(original);
            await store.SaveAsync(original with { Language = "fr-FR" });
            var folder = Path.GetDirectoryName(path)!;
            Directory.Move(folder, folder + ".offline");
            try
            {
                await RejectAsync(() => store.LoadAsync(), "Unavailable settings folder does not return empty defaults");
                await RejectAsync(() => store.SaveAsync(original), "Unavailable settings folder is not recreated on save");
                Check(!Directory.Exists(folder), "Missing settings location remains untouched");
            }
            finally { Directory.Move(folder + ".offline", folder); }
            await File.WriteAllTextAsync(path, "broken JSON");
            Check((await store.LoadAsync()).Language == "de-DE" && store.RecoveryNoticeKey == "StateRecovered", "Corrupt settings recover from last valid backup with a notice");
            await store.SaveAsync(original);
            Check(Directory.GetFiles(folder, "state.json.corrupt-*").Length == 1, "Corrupt settings retained for recovery before replacement");
            File.Delete(path + ".bak"); await File.WriteAllTextAsync(path, "broken again");
            await RejectAsync(() => store.LoadAsync(), "Unreadable settings without backup are not silently reset");
        }
        finally { Environment.SetEnvironmentVariable(JsonUserLibraryStateStore.StateEnvironmentVariable, before); }
    }

    public static async Task VerifyLeaseAsync(string root)
    {
        var ready = Path.Combine(root, "lease-ready");
        var database = Path.Combine(root, "lease-instance", "DoomLauncher.sqlite");
        var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardError = true, CreateNoWindow = true };
        if (Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add(typeof(ReliabilityTests).Assembly.Location);
        info.ArgumentList.Add("--hold-installation-lease"); info.ArgumentList.Add(database); info.ArgumentList.Add(ready);
        using var process = Process.Start(info)!;
        try
        {
            var timeout = Stopwatch.StartNew();
            while (!File.Exists(ready) && !process.HasExited && timeout.Elapsed < TimeSpan.FromSeconds(15)) await Task.Delay(25);
            if (!File.Exists(ready)) throw new InvalidOperationException("Lease child failed: " + await process.StandardError.ReadToEndAsync());
            await RejectAsync(() => { using var lease = InstallationLease.Acquire(database); return Task.CompletedTask; }, "Installation lock excludes a second process");
            await process.StandardInput.WriteLineAsync("exit");
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            using var next = InstallationLease.Acquire(database);
            Check(true, "Installation lock releases after normal process exit");
        }
        finally { if (!process.HasExited) { process.Kill(entireProcessTree: true); await process.WaitForExitAsync(); } }
    }

    private static async Task VerifyBackupsAndDuplicatesAsync(string root)
    {
        var estimate = new BackupTimeEstimate();
        Check(estimate.Observe(.5, TimeSpan.Zero) is null
            && estimate.Observe(1, TimeSpan.FromSeconds(1)) is null
            && estimate.Observe(2.5, TimeSpan.FromSeconds(2)) == TimeSpan.FromSeconds(97.5),
            "Backup ETA waits for measurable progress and estimates the total remaining time");
        Check(estimate.Observe(80, TimeSpan.FromSeconds(25)) is null
            && estimate.Observe(84, TimeSpan.FromSeconds(27)) == TimeSpan.FromSeconds(8)
            && estimate.Observe(100, TimeSpan.FromSeconds(35)) is null,
            "Backup ETA is recalculated at verification speed and clears at completion");

        var installation = Path.Combine(root, "installation");
        Directory.CreateDirectory(Path.Combine(installation, "WinUI"));
        await File.WriteAllTextAsync(Path.Combine(installation, "DoomLauncher667.exe"), "fixture launcher");
        await File.WriteAllTextAsync(Path.Combine(installation, "WinUI", "DoomLauncher.WinUI.exe"), "fixture client");
        var database = Path.Combine(installation, "DoomLauncher.sqlite");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "DoomLauncher.Empty.sqlite"), database);
        var locator = new Locator(database); var library = new SqliteNativeLibraryService(locator);
        await new FirstSetupService(locator, library).EnsureManagedLayoutAsync();
        var input = Path.Combine(root, "inputs"); Directory.CreateDirectory(input);
        var a = MakeArchive(input, "A", "Alpha"); var b = MakeArchive(input, "B", "Beta");
        var broken = Path.Combine(input, "broken.zip"); await File.WriteAllTextAsync(broken, "broken archive");
        var summary = await new ModImportBatch(library).RunAsync(new[] {
            new ModImportRequest(a, ImportFileConflictResolution.Fail), new(b, ImportFileConflictResolution.Fail),
            new(a, ImportFileConflictResolution.Skip), new(broken, ImportFileConflictResolution.Fail) }, null, default);
        Check(summary.Imported == 2 && summary.Skipped == 1 && summary.Failures.Count == 1 && summary.NewModIds.Distinct().Count() == 2,
            "Batch import reports successes, skips and per-file failures and returns only new mod IDs");
        Check(summary.RetryPaths.SequenceEqual([broken]) && (summary with { Cancelled = true }).RetryPaths.Count == 0,
            "Retry excludes successes, skipped items and cancelled batches");
        var otherBroken = Path.Combine(Directory.CreateDirectory(Path.Combine(input, "other")).FullName, "broken.zip");
        File.Copy(broken, otherBroken);
        var mixed = Enumerable.Repeat(new ModImportRequest(a, ImportFileConflictResolution.Skip), 8)
            .Append(new(broken, ImportFileConflictResolution.Fail)).Append(new(otherBroken, ImportFileConflictResolution.Fail)).ToArray();
        var report = await new ModImportBatch(library, installation).RunAsync(mixed, null, default);
        Check(report.Skipped == 8 && report.RetryPaths.SequenceEqual([broken, otherBroken])
            && RecoveryLog.Read(installation).Count == 0, "Retry keeps only both failed paths even when file names match");
        var cancelled = await new ModImportBatch(library).RunAsync(new[] { new ModImportRequest(a, ImportFileConflictResolution.Fail) }, null, new CancellationToken(true));
        Check(cancelled.Cancelled && !cancelled.HasChanges, "Cancelled batch does not import subsequent files");
        var mods = Path.Combine(installation, "Data", "Mods");
        File.Copy(Directory.GetFiles(mods).First(), Path.Combine(mods, "renamed-copy.zip"));
        var duplicates = await new DuplicateModService().FindAsync(mods, null, default);
        Check(duplicates.Count == 1 && duplicates[0].Paths.Count == 2, "Duplicate scan finds identical renamed archives");
        Check(Directory.GetFiles(mods).Length == 3, "Duplicate scan never removes files");
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Pooling = false }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand(); command.CommandText = "PRAGMA journal_mode=WAL;"; await command.ExecuteScalarAsync();
            command.CommandText = "UPDATE GameFiles SET Author='committed WAL data';"; await command.ExecuteNonQueryAsync();
            command.CommandText = "UPDATE Configuration SET Value=$folder WHERE Name='GameFileDirectory';";
            command.Parameters.AddWithValue("$folder", Path.Combine(installation, "Data"));
            await command.ExecuteNonQueryAsync();
            var backup = Path.Combine(root, "complete.zip");
            var service = new InstallationBackupService();
            await service.CreateAsync(installation, backup, true, null, default);
            var restored = Path.Combine(root, "restored"); Directory.CreateDirectory(restored);
            var manifest = await service.RestoreAsync(backup, restored, null, default);
            Check(manifest.IncludesMods && Directory.GetFiles(Path.Combine(restored, "Data", "Mods")).Length == 3, "Full backup restores archives and installation files");
            await using var restoredDb = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = Path.Combine(restored, "DoomLauncher.sqlite"), Pooling = false }.ToString());
            await restoredDb.OpenAsync(); await using var check = restoredDb.CreateCommand();
            check.CommandText = "SELECT Author FROM GameFiles LIMIT 1;";
            Check(Convert.ToString(await check.ExecuteScalarAsync()) == "committed WAL data", "Backup includes committed SQLite WAL data");
            check.CommandText = "SELECT Value FROM Configuration WHERE Name='GameFileDirectory';";
            Check(Convert.ToString(await check.ExecuteScalarAsync()) == Path.Combine(restored, "Data"), "Restore rebases installation paths to the new folder");
            await RejectAsync(() => service.RestoreAsync(backup, restored, null, default), "Restore refuses nonempty destination");
            var existing = await File.ReadAllBytesAsync(backup);
            await RejectAsync(() => service.CreateAsync(installation, backup, true, null, new CancellationToken(true)), "Cancelled backup leaves destination untouched");
            var after = await File.ReadAllBytesAsync(backup);
            Check(existing.SequenceEqual(after), "Existing backup survives failed replacement");
            var light = Path.Combine(root, "without-mods.zip"); await service.CreateAsync(installation, light, false, null, default);
            var lightTarget = Path.Combine(root, "light-restore"); Directory.CreateDirectory(lightTarget);
            Check(!(await service.RestoreAsync(light, lightTarget, null, default)).IncludesMods
                && !Directory.Exists(Path.Combine(lightTarget, "Data", "Mods")), "Mod archive exclusion is explicit in backup manifest");
            var tampered = Path.Combine(root, "tampered.zip"); File.Copy(backup, tampered);
            using (var zip = ZipFile.Open(tampered, ZipArchiveMode.Update))
            {
                var entry = zip.GetEntry("DoomLauncher667.exe")!; entry.Delete();
                using var writer = new StreamWriter(zip.CreateEntry("DoomLauncher667.exe").Open()); writer.Write("invalid launcher");
            }
            var invalidTarget = Path.Combine(root, "invalid-restore"); Directory.CreateDirectory(invalidTarget);
            await RejectAsync(() => service.RestoreAsync(tampered, invalidTarget, null, default), "Restore rejects corrupted backup content");
            Check(!Directory.EnumerateFileSystemEntries(invalidTarget).Any(), "Failed restore cleans up its own extracted files");
            var traversal = Path.Combine(root, "traversal.zip"); File.Copy(backup, traversal);
            using (var zip = ZipFile.Open(traversal, ZipArchiveMode.Update))
            {
                var entry = zip.GetEntry("dl667-backup.json")!; InstallationBackupManifest sourceManifest;
                using (var stream = entry.Open()) sourceManifest = JsonSerializer.Deserialize<InstallationBackupManifest>(stream)!;
                entry.Delete();
                using var output = zip.CreateEntry("dl667-backup.json").Open();
                JsonSerializer.Serialize(output, sourceManifest with { Files = new[] { sourceManifest.Files[0] with { Path = "../escaped.exe" } }.Concat(sourceManifest.Files.Skip(1)).ToArray() });
            }
            await RejectAsync(() => service.RestoreAsync(traversal, invalidTarget, null, default), "Restore rejects path traversal before extracting files");
            Check(!File.Exists(Path.Combine(root, "escaped.exe")), "Restore cannot write outside selected folder");
        }
    }

    public static string MakeArchive(string folder, string name, string title)
    {
        var path = Path.Combine(folder, name + ".zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        using var text = new StreamWriter(zip.CreateEntry("readme.txt").Open());
        text.Write($"Title : {title}\nAuthor : Test\nGame : Doom II\n");
        return path;
    }
}
