using System.Diagnostics;
using DoomLauncher.Modern.Core.Launch;
using DoomLauncher.WinUI.Services;
using Microsoft.Data.Sqlite;

internal static class MapPreviewEngineTests
{
    internal static async Task RunAsync(string engine, string iwad, string fixture)
    {
        var scratch = Path.Combine(fixture, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        var db = Path.Combine(scratch, "DoomLauncher.sqlite");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Assets", "DoomLauncher.Empty.sqlite"), db);
        var locator = new Locator(db);
        var library = new SqliteNativeLibraryService(locator);
        await new FirstSetupService(locator, library).EnsureManagedLayoutAsync();
        await library.ImportIwadAsync(iwad);
        var launcher = new NativeGameLaunchService(locator, new SystemProcessStarter());
        await library.SaveSourcePortAsync(new(null, "Moved UZDoom", Path.Combine(scratch, "old-port"), "uzdoom.exe", ".wad,.pk3", "-file", ""));
        if (await launcher.IsMapPreviewSourcePortAvailableAsync(default))
            throw new InvalidOperationException("A registered UZDoom path without its executable was treated as available.");
        await library.SaveSourcePortAsync(new(null, "UZDoom", Path.GetDirectoryName(engine)!, Path.GetFileName(engine),
            ".wad,.pk3", "-file", ""));
        var definitions = await library.LoadLauncherDefinitionsAsync();
        var modPath = Path.Combine(scratch, "preview-fixture.wad");
        File.Copy(iwad, modPath);
        using (var wad = File.OpenWrite(modPath)) wad.Write("PWAD"u8);
        var mod = await library.ImportAsync(modPath);
        var entry = await library.LoadGameAsync(mod.GameFileId);
        await library.UpdateGameAsync(entry with { IwadId = definitions.Iwads.Single().IwadId });
        var missingPort = definitions.SourcePorts.Single(port => port.Name == "Moved UZDoom");
        var request = new GameLaunchRequest(mod.GameFileId, entry.Title, SourcePortId: missingPort.SourcePortId);
        var artwork = launcher.GetMapPreviewDirectory(mod.GameFileId, mod.DestinationPath);
        var maps = Enumerable.Range(1, 32).Select(number => $"MAP{number:00}").ToArray();
        var progress = new CaptureProgress();
        var clock = Stopwatch.StartNew();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var result = await launcher.CaptureMapPreviewsAsync(request, mod.DestinationPath, maps, progress, timeout.Token);
        if (result != new MapPreviewCaptureResult(32, 32) || !progress.Completed.SequenceEqual(Enumerable.Range(0, 33)))
            throw new InvalidOperationException($"Expected 32 maps and incremental progress. Result: {result}. Fixture: {scratch}");
        var images = Directory.GetFiles(artwork, "*.jpg");
        if (images.Length != maps.Length || images.Select(path => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))))
                .Distinct().Count() != maps.Length)
            throw new InvalidOperationException("Expected 32 distinct JPEG previews.");
        foreach (var path in images)
        {
            using var image = new System.Drawing.Bitmap(path);
            if (image.Width <= 0 || image.Height <= 0 || image.Width > 960 || image.Height > 540)
                throw new InvalidOperationException($"Capture dimensions: {image.Width} x {image.Height}.");
        }
        var bytes = images.Sum(path => new FileInfo(path).Length);
        Console.WriteLine($"PASS 32 distinct JPEGs, 32 progress updates, {clock.Elapsed.TotalSeconds:F2}s, {bytes:N0} bytes. {scratch}");
        var cacheProgress = new CaptureProgress();
        var cached = await launcher.CaptureMapPreviewsAsync(request with { IwadId = -1 }, mod.DestinationPath,
            maps, cacheProgress, timeout.Token);
        if (cached != result || !cacheProgress.Completed.SequenceEqual([32]))
            throw new InvalidOperationException("Expected complete cached previews without preparing a new launch.");

        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT MinutesPlayed, LastPlayed FROM GameFiles WHERE GameFileID=$id";
        command.Parameters.AddWithValue("$id", mod.GameFileId);
        await using var rows = await command.ExecuteReaderAsync();
        if (!await rows.ReadAsync() || rows.GetInt32(0) != 0 || !rows.IsDBNull(1) || (await library.LoadGameMediaAsync(mod.GameFileId)).Screenshots.Count != 0)
            throw new InvalidOperationException("Preview capture changed the play history or the regular screenshot gallery.");
        Console.WriteLine("PASS Play history, gallery and cached previews are preserved.");
    }

    private sealed class CaptureProgress : IProgress<MapPreviewCaptureProgress>
    {
        public List<int> Completed { get; } = [];
        public void Report(MapPreviewCaptureProgress value) => Completed.Add(value.Completed);
    }

    private sealed record Locator(string Database) : IDoomLauncherDatabaseLocator
    {
        public string FindDatabase() => Database;
    }
}
