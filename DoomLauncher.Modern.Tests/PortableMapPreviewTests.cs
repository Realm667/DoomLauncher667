using System.Drawing;
using System.Drawing.Imaging;
using System.IO.Compression;
using DoomLauncher.WinUI.Services;
using Microsoft.Data.Sqlite;

internal static class PortableMapPreviewTests
{
    public static async Task RunAsync()
    {
        var root = Path.Combine(Path.GetTempPath(), "DoomLauncher-package-previews-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            VerifyRenderedMapConfirmation(root);
            var sourceRoot = Path.Combine(root, "source");
            await ReliabilityTests.PrepareUiAsync(sourceRoot, count: 0);
            var sourceDatabase = new Locator(Path.Combine(sourceRoot, "DoomLauncher.sqlite"));
            var source = new SqliteNativeLibraryService(sourceDatabase);
            var game = await source.ImportAsync(Path.Combine(sourceRoot, "UIInputs", "ui-alpha.zip"));
            var previewDirectory = MapPreviewCapture.ArchiveDirectory(sourceDatabase.FindDatabase(), game.GameFileId, game.DestinationPath);
            Directory.CreateDirectory(previewDirectory);
            var mapPreview = Path.Combine(previewDirectory, "MAP01.jpg");
            using (var picture = new Bitmap(16, 9))
            {
                picture.Save(mapPreview, ImageFormat.Jpeg);
                picture.Save(Path.Combine(previewDirectory, "automap.png"), ImageFormat.Png);
            }
            var staleDirectory = Path.Combine(MapPreviewCapture.GameDirectory(sourceDatabase.FindDatabase(), game.GameFileId), "previous-revision");
            Directory.CreateDirectory(staleDirectory);
            File.Copy(mapPreview, Path.Combine(staleDirectory, "MAP02.jpg"));
            await source.AddScreenshotsAsync(game.GameFileId, [mapPreview]);

            var export = new PortableBundleExportOptions(false, false, false, false, false,
                new HashSet<int>(), new Dictionary<string, string>(), new HashSet<string>(), IncludeMapPreviews: true);
            var withPreviews = Path.Combine(root, "previews.dl667pack");
            var withoutPreviews = Path.Combine(root, "screenshots-only.dl667pack");
            await source.ExportPortableBundleAsync([game.GameFileId], withPreviews, export);
            await source.ExportPortableBundleAsync([game.GameFileId], withoutPreviews,
                export with { IncludeMapPreviews = false, IncludeScreenshots = true });
            using (var archive = ZipFile.OpenRead(withPreviews))
            {
                var media = archive.Entries.Select(entry => entry.FullName)
                    .Where(name => name.Contains("/map-previews/") || name.Contains("/screenshots/") || name.EndsWith(".png"));
                Check(media.SequenceEqual(["entries/0001/map-previews/MAP01.jpg"]),
                    "Package exports only current-revision player-start previews when screenshot export is disabled");
            }
            var previewInspection = await source.InspectPortableBundleAsync(withPreviews);
            var screenshotsInspection = await source.InspectPortableBundleAsync(withoutPreviews);
            Check(previewInspection.FormatVersion == 3 && previewInspection.ContainsMapPreviews && !previewInspection.ContainsScreenshots
                && screenshotsInspection.ContainsScreenshots && !screenshotsInspection.ContainsMapPreviews,
                "Portable v3 inspection reports captured screenshots and generated previews independently");

            var import = new PortableBundleImportOptions(false, false, false, false, false);
            var destinationRoot = Path.Combine(root, "destination");
            await ReliabilityTests.PrepareUiAsync(destinationRoot, count: 3);
            var destinationDatabase = new Locator(Path.Combine(destinationRoot, "DoomLauncher.sqlite"));
            var destination = new SqliteNativeLibraryService(destinationDatabase);
            var result = await destination.ImportPortableBundleAsync(withPreviews, import);
            var importedId = result.NewModIds.Single();
            Check(result.ImportedMediaFiles == 0 && !Directory.Exists(MapPreviewCapture.GameDirectory(destinationDatabase.FindDatabase(), importedId)),
                "Declining map previews on import leaves the preview cache empty");

            var replace = new Dictionary<string, ImportFileConflictResolution>(StringComparer.OrdinalIgnoreCase)
            {
                [Path.GetFileName(game.DestinationPath)] = ImportFileConflictResolution.Overwrite,
            };
            result = await destination.ImportPortableBundleAsync(withPreviews, import with
            {
                ConflictResolutions = replace,
                IncludeMapPreviews = true,
            });
            var importedArchive = await destination.ResolveManagedGameFileAsync(importedId);
            var importedDirectory = MapPreviewCapture.ArchiveDirectory(destinationDatabase.FindDatabase(), importedId, importedArchive!);
            var importedPreview = MapPreviewCapture.ImageFiles(importedDirectory).Single();
            Check(importedId != game.GameFileId && result.ImportedMediaFiles == 1 && Path.GetFileName(importedPreview) == "MAP01.jpg"
                && result.ImportedMapPreviewCounts[importedId] == 1
                && File.ReadAllBytes(importedPreview).SequenceEqual(File.ReadAllBytes(mapPreview))
                && (await destination.LoadGameMediaAsync(importedId)).Screenshots.Count == 0,
                "A preview is restored byte-for-byte under the destination game and current archive revision, outside the screenshot gallery storage");
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static void VerifyRenderedMapConfirmation(string root)
    {
        var trace = Path.Combine(root, "capture.log");
        File.WriteAllText(trace, """
            MAP01 - Ready
            DL667_RENDERED_map01
            DL667_CAPTURE_MAP01
            MAP02 - Renders too late
            DL667_CAPTURE_MAP02
            DL667_RENDERED_MAP02
            MAP03 - Previous frame
            DL667_RENDERED_MAP02
            DL667_CAPTURE_MAP03
            MAP04 - Ready
            DL667_RENDERED_MAP04
            DL667_CAPTURE_MAP04
            MAP05 - Replaced frame
            DL667_RENDERED_MAP05
            DL667_RENDERED_MAP04
            DL667_CAPTURE_MAP05
            """);
        Check(MapPreviewCapture.ConfirmedMaps(trace).SetEquals(["MAP01", "MAP04"]),
            "Map previews accept only captures preceded by a rendered frame from the requested map");
    }

    private static void Check(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
        Console.WriteLine("PASS " + description);
    }

    private sealed record Locator(string Database) : IDoomLauncherDatabaseLocator
    {
        public string FindDatabase() => Database;
    }
}
