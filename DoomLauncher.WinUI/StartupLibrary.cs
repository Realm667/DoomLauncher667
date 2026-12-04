using System.Diagnostics;
using DoomLauncher.WinUI.Services;

namespace DoomLauncher.WinUI;

internal enum StartupStep { Migration, Wizard, Ready, LayoutFailed }

internal sealed record StartupLibrary(StartupStep Step, LibrarySnapshot? Snapshot = null)
{
    internal static async Task<StartupLibrary> PrepareAsync(App app, CancellationToken token)
    {
        // A legacy migration may move artwork into the same folders as the defaults.
        TileImageDefaults.EnsurePortableCopies();
        app.MarkStartup("tile-images");
        token.ThrowIfCancellationRequested();
        return app.MigrationService.DatabaseExists()
            ? await PrepareExistingAsync(app, token, preloadCatalog: true)
            : new(StartupStep.Migration);
    }

    internal static async Task<StartupLibrary> PrepareExistingAsync(App app, CancellationToken token, bool preloadCatalog)
    {
        try
        {
            await app.FirstSetupService.EnsureManagedLayoutAsync(token);
            app.MarkStartup("managed-layout");
            if (await app.FirstSetupService.ShouldRunWizardAsync(token))
                return new(StartupStep.Wizard);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Debug.WriteLine($"Startup layout failed: {ex}");
            return new(StartupStep.LayoutFailed);
        }

        await RunMaintenanceAsync(app, token);
        // Old settings migrate finished flags into SQLite before the view model reads the catalog.
        if (preloadCatalog && app.InitialUserState.FinishedGameFileIds.Count == 0)
        {
            try
            {
                app.MarkStartup("catalog-prefetch-start");
                var snapshot = await LibrarySnapshot.ReadAsync(app.LibraryCatalog, app.NativeLibraryService,
                    app.LibraryFeatures, schemaReady: true, token);
                app.MarkStartup("catalog-prefetch-end");
                return new(StartupStep.Ready, snapshot);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The regular view-model loader handles read failures and displays recovery actions.
                Debug.WriteLine($"Startup catalog read failed: {ex}");
            }
        }
        return new(StartupStep.Ready);
    }

    internal static async Task RunMaintenanceAsync(App app, CancellationToken token)
    {
        try
        {
            app.MarkStartup("maintenance-start");
            await app.NativeLibraryService.CleanupDerivedThumbnailsAsync(token);
            app.MarkStartup("thumbnail-cleanup");
            await app.NativeLibraryService.RepairEarlyAlphaArtworkAsync(token);
            app.MarkStartup("alpha-artwork");
            await app.NativeLibraryService.BackfillMapMetadataAsync(token);
            app.MarkStartup("map-backfill");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Debug.WriteLine($"Startup library maintenance failed: {ex}");
        }
    }
}
