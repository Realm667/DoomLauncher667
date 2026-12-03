using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Compression;
using DoomLauncher.WinUI.Services;
using Microsoft.Data.Sqlite;

internal static class BulkMetadataTests
{
    private sealed record Locator(string Database) : IDoomLauncherDatabaseLocator { public string FindDatabase() => Database; }

    public static async Task RunAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "DoomLauncher-bulk-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { await VerifyAsync(root); }
        finally { SqliteConnection.ClearAllPools(); Directory.Delete(root, true); }
    }

    private static async Task VerifyAsync(string root)
    {
        var database = Path.Combine(root, "DoomLauncher.sqlite");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "DoomLauncher.Empty.sqlite"), database);
        var locator = new Locator(database);
        var library = new SqliteNativeLibraryService(locator);
        var store = new LibraryFeatureStore(locator);
        await new FirstSetupService(locator, library).EnsureManagedLayoutAsync();
        async Task<NativeImportResult> Import(string name)
        {
            var file = Path.Combine(root, name + ".pk3");
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                using (var readme = new StreamWriter(zip.CreateEntry("readme.txt").Open()))
                    readme.Write($"Title: Archive title {name}\nAuthor: Archive author\nDescription: Archive description\nDate: 2020-03-16\nGame: Doom II\nAdvanced engine needed: UZDoom\nRequired files: add-on.pk3\nTested with: GZDoom\n");
                zip.CreateEntry("maps/MAP01.wad");
                using var picture = new Bitmap(10, 10);
                picture.SetPixel(0, 0, Color.Maroon);
                using var titlePic = zip.CreateEntry("graphics/TITLEPIC.png").Open();
                picture.Save(titlePic, ImageFormat.Png);
            }
            return await library.ImportAsync(file);
        }

        var fill = await Import("one");
        var keptArt = await Import("two");
        var changed = await Import("three");
        var damaged = await Import("four");
        var legacyIwad = await Import("five");
        var registeredIwad = await Import("six");
        var notSelected = await Import("seven");
        var addon = await Import("add-on");
        using (var zip = ZipFile.Open(legacyIwad.DestinationPath, ZipArchiveMode.Update))
        using (var writer = new StreamWriter(zip.CreateEntry("IWADINFO").Open()))
            writer.Write("IWad { Name = \"Synthetic IWAD\"; Game = \"Doom\"; }");
        await File.WriteAllTextAsync(damaged.DestinationPath, "broken archive");

        await using var db = await store.OpenAsync();
        async Task Write(string sql)
        {
            await using var command = db.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
        }
        var rootData = Path.Combine(root, (await library.LoadSettingsAsync()).GameFileDirectory);
        var artPath = Path.Combine(rootData, "TitlePics");
        var keptArtBefore = (await library.LoadGameMediaAsync(keptArt.GameFileId)).TitleArtwork;
        Check(keptArtBefore is not null && File.Exists(keptArtBefore.FullPath), "Synthetic custom artwork is available");
        await Write($"""
            UPDATE GameFiles SET Title='Manual title', Author=' ', Description='Manual description', ReleaseDate=NULL,
                Map=NULL, MapCount=0, MinutesPlayed=43, Rating=4, SettingsExtraParams='-nomusic';
            DELETE FROM Files WHERE FileTypeID IN (4,6) AND GameFileID IN ({fill.GameFileId},{changed.GameFileId});
            INSERT INTO Files(GameFileID,FileName,DateCreated,FileTypeID,FileOrder) VALUES ({fill.GameFileId},'missing.png','2020-01-01',6,0);
            INSERT INTO IWads(Name,FileName,GameFileID) VALUES ('Doom II','doom2.wad',{registeredIwad.GameFileId});
            """);
        await store.SetLocksAsync(fill.GameFileId, new HashSet<string> { "ReleaseDate" });
        var selected = new HashSet<int> { fill.GameFileId, keptArt.GameFileId, changed.GameFileId, damaged.GameFileId,
            legacyIwad.GameFileId, registeredIwad.GameFileId };
        var photosBefore = Directory.EnumerateFiles(artPath).Order().ToArray();
        var plan = await library.PreviewBulkMetadataAsync(selected, new(true, true, true, true, true, true), null, default);
        var proposed = plan.Rows.Single(row => row.Id == fill.GameFileId);
        Check(plan.Total == 5 && proposed.Fields is { Author: "Archive author", Description: null, ReleaseDate: null, Maps: "MAP01", MapCount: 1 }
            && proposed.ArtworkDigest is not null && await SqliteNativeLibraryService.ReadBulkPreviewArtworkAsync(proposed, default) is { Length: > 0 }
            && plan.Rows.Single(row => row.Id == legacyIwad.GameFileId).Notice == "BulkMetadataIwad"
            && plan.Rows.Single(row => row.Id == damaged.GameFileId).Notice == "BulkMetadataArchiveUnreadable"
            && plan.Rows.All(row => row.Id != notSelected.GameFileId && row.Id != registeredIwad.GameFileId),
            "Bulk preview respects scope, missing fields, locked fields, corrupt archives and both registered and legacy IWADs");
        Check(proposed.Dependencies.Any(item => item.Field == "Iwad" && item.Match == "Doom II")
            && proposed.Dependencies.Any(item => item.Field == "SourcePort" && item.Requirement == "UZDoom" && item.Match is null)
            && proposed.Dependencies.Any(item => item.ExactMatches == 1 && item.Match == addon.FileName)
            && proposed.Dependencies.All(item => !item.Requirement.Contains("GZDoom", StringComparison.Ordinal))
            && photosBefore.SequenceEqual(Directory.EnumerateFiles(artPath).Order())
            && (await library.LoadGameAsync(fill.GameFileId)).Author.Length == 0,
            "Bulk preview reads dependency evidence without assigning anything or writing metadata or art");

        await Write($"UPDATE GameFiles SET Author='Edited after preview' WHERE GameFileID={fill.GameFileId};");
        await store.SetLocksAsync(fill.GameFileId, new HashSet<string> { "ReleaseDate", "Maps" });
        var originalTimestamp = File.GetLastWriteTimeUtc(changed.DestinationPath);
        var replacedBytes = await File.ReadAllBytesAsync(changed.DestinationPath);
        replacedBytes[10] ^= 1;
        await File.WriteAllBytesAsync(changed.DestinationPath, replacedBytes);
        File.SetLastWriteTimeUtc(changed.DestinationPath, originalTimestamp);
        var result = await library.ApplyBulkMetadataAsync(plan.Rows.Where(row => row.HasChanges).ToArray(), null, default);
        var updated = await library.LoadGameAsync(fill.GameFileId);
        var keptArtAfter = (await library.LoadGameMediaAsync(keptArt.GameFileId)).TitleArtwork;
        var recoveredArtwork = (await new SqliteLibraryCatalog(locator, new UiLocalization()).LoadAsync()).Entries.Single(row => row.GameFileId == fill.GameFileId);
        Check(result is { Updated: 2, Artwork: 1, Skipped: 1, Cancelled: false } && result.Failed.Count == 0
            && updated is { Title: "Manual title", Author: "Edited after preview", Description: "Manual description", ReleaseDate: "", SourcePortId: null, IwadId: null }
            && recoveredArtwork is { MinutesPlayed: 43, MapCount: 0, RatingValue: 4 } && recoveredArtwork.ArtworkPath.Contains("TitlePics", StringComparison.Ordinal)
            && keptArtBefore == keptArtAfter && File.Exists(keptArtBefore!.FullPath),
            "Bulk apply adds only approved gaps, repairs dangling artwork, and preserves titles, ratings, art, launch configuration and edits made after preview");
        var history = await store.LoadHistoryAsync(keptArt.GameFileId);
        Check(history.First().Source.StartsWith("local-archive-batch:", StringComparison.Ordinal)
            && history[0].Before.Author == " " && history[0].After.Author == "Archive author",
            "Bulk metadata changes use the existing undo history");
        var replay = await library.ApplyBulkMetadataAsync(plan.Rows.Where(row => row.HasChanges).ToArray(), null, default);
        Check(replay.Updated == 0 && replay.Artwork == 0, "Reapplying the same bulk preview leaves existing files and fields intact");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }
}
