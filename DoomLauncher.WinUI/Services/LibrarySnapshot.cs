namespace DoomLauncher.WinUI.Services;

internal sealed record LibrarySnapshot(
    LibraryCatalogResult Catalog,
    LibraryStatisticsData Statistics,
    IReadOnlyDictionary<int, PersonalModData> PersonalData,
    IReadOnlySet<int> TrackingGameIds)
{
    internal static async Task<LibrarySnapshot> ReadAsync(ILibraryCatalog catalog, INativeLibraryService library,
        LibraryFeatureStore features, bool schemaReady, CancellationToken token)
    {
        var entries = catalog.LoadAsync(token);
        // Existing startup libraries have completed schema validation. Other callers let the catalog do it first.
        if (!schemaReady)
            await entries.ConfigureAwait(false);
        var statistics = Task.Run(() => library.LoadStatisticsAsync(token), token);
        var personal = Task.Run(() => features.LoadAsync(token), token);
        var tracking = Task.Run(() => MapTrackingService.LoadCompatibleGameIdsAsync(features.DatabasePath, token), token);
        await Task.WhenAll(entries, statistics, personal, tracking).ConfigureAwait(false);
        return new(await entries, await statistics, await personal, await tracking);
    }
}
