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
        async Task<NativeImportResult> Import(string name, string game = "Doom II", string required = "add-on.pk3")
        {
            var file = Path.Combine(root, name + ".pk3");
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                using (var readme = new StreamWriter(zip.CreateEntry("readme.txt").Open()))
                    readme.Write($"Title: Archive title {name}\nAuthor: Archive author\nDescription: Archive description\nDate: 2020-03-16\nGame: {game}\nAdvanced engine needed: UZDoom\nRequired files: {required}\nTested with: GZDoom\n");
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

        var executable = Path.Combine(root, "uzdoom.exe");
        await File.WriteAllTextAsync(executable, "synthetic executable path");
        await library.SaveSourcePortAsync(new(null, "UZDoom", ".", "uzdoom.exe", ".wad,.pk3", "-file", ""));
        await Write($"UPDATE IWads SET Name='Bulk Base' WHERE GameFileID={registeredIwad.GameFileId};");
        var definitions = await library.LoadLauncherDefinitionsAsync();
        var portId = definitions.SourcePorts.Single(port => port.Name == "UZDoom").SourcePortId;
        var iwadId = definitions.Iwads.Single(iwad => iwad.Name == "Bulk Base").IwadId;
        var complete = await Import("complete", "Bulk Base");
        var race = await Import("race", "Bulk Base");
        var alternative = await Import("alternative", "Bulk Base", "add-on.pk3 or missing.pk3");
        var partial = await Import("partial", "Bulk Base", "add-on.pk3, missing.pk3");
        var existing = await Import("existing", "Bulk Base");
        var dependencyScope = new HashSet<int> { complete.GameFileId, race.GameFileId, alternative.GameFileId, partial.GameFileId, existing.GameFileId };
        await Write($"UPDATE GameFiles SET SourcePortID=NULL, IWadID=NULL WHERE GameFileID IN ({string.Join(',', dependencyScope)});");
        await Write($"UPDATE GameFiles SET SettingsFiles='existing.pk3', SourcePortID={portId}, IWadID={iwadId} WHERE GameFileID={existing.GameFileId};");
        var dependencyPlan = await library.PreviewBulkMetadataAsync(dependencyScope, new(false, false, false, false, false, true, true), null, default);
        var assignments = dependencyPlan.Rows.Single(row => row.Id == complete.GameFileId);
        Check(assignments.Dependencies.Count(dependency => dependency.TargetId.HasValue) == 3
            && dependencyPlan.Rows.Where(row => row.Id == alternative.GameFileId || row.Id == partial.GameFileId)
                .All(row => row.Dependencies.Where(dependency => dependency.Field == "BulkMetadataRequiredFiles").All(dependency => !dependency.TargetId.HasValue))
            && !dependencyPlan.Rows.Single(row => row.Id == existing.GameFileId).HasChanges
            && (await library.LoadGameAsync(complete.GameFileId)).SourcePortId is null,
            "Dependency opt-in proposes exact installed matches, preserves choices and leaves alternatives and incomplete file lists in the report");
        await Write($"UPDATE GameFiles SET SettingsFiles='edited-after-preview.pk3' WHERE GameFileID={race.GameFileId};");
        var dependenciesApplied = await library.ApplyBulkMetadataAsync([assignments, dependencyPlan.Rows.Single(row => row.Id == race.GameFileId)], null, default);
        async Task<string?> SavedFiles(int id)
        {
            await using var command = db.CreateCommand();
            command.CommandText = "SELECT SettingsFiles FROM GameFiles WHERE GameFileID=$id";
            command.Parameters.AddWithValue("$id", id);
            return await command.ExecuteScalarAsync() as string;
        }
        var configured = await library.LoadGameAsync(complete.GameFileId);
        Check(dependenciesApplied is { Updated: 2, Artwork: 0 } && dependenciesApplied.Failed.Count == 0
            && configured.SourcePortId == portId && configured.IwadId == iwadId && await SavedFiles(complete.GameFileId) == addon.FileName
            && await SavedFiles(existing.GameFileId) == "existing.pk3" && await SavedFiles(race.GameFileId) == "edited-after-preview.pk3",
            "Confirmed dependencies write the native launch fields and never replace settings edited after preview");
        var confirmedAgain = await library.ApplyBulkMetadataAsync([assignments], null, default);
        Check(confirmedAgain is { Updated: 0, Skipped: 1 }, "Applying the same launch dependency plan twice is idempotent");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
        Console.WriteLine("PASS " + message);
    }
}
