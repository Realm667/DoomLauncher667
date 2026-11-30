using DoomLauncher.Modern.Core.Launch;
using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async void MapCapture_Click(object sender, RoutedEventArgs args) =>
        await FeatureActionAsync(async () =>
        {
            var game = ViewModel.SelectedGame;
            if (!game.IsPlaceholder) await CaptureMapPreviewsAsync([game]);
        });

    private async Task<bool> OfferMapPreviewsAsync(IReadOnlyList<int> gameIds, string? importSummary = null)
    {
        if (gameIds.Count == 0 || ViewModel.IsGameRunning || _loadCancellation.IsCancellationRequested) return false;
        var ids = gameIds.ToHashSet();
        var games = ViewModel.CatalogItems.Where(game => ids.Contains(game.GameFileId) && game.Category != "IWAD" && game.MapCount > 0).ToArray();
        if (games.Length == 0) return false;
        var text = Strings["MapCapturePrompt"];
        if (importSummary is not null) text = importSummary + Environment.NewLine + Environment.NewLine + text;
        var dialog = FeatureDialog(Strings["MapCaptureAction"], new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
            Strings["MapCaptureAction"]);
        dialog.CloseButtonText = Strings["MapCaptureLater"];
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) await CaptureMapPreviewsAsync(games);
        return true;
    }

    private async Task CaptureMapPreviewsAsync(IReadOnlyList<LibraryItem> games)
    {
        var title = Strings["MapCaptureAction"];
        var outcomes = new List<string>();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_loadCancellation.Token);
        var token = cancellation.Token;
        foreach (var game in games)
        {
            if (token.IsCancellationRequested) break;
            var status = game.Title;
            try
            {
                var result = await RunProgressDialogAsync(title, game.Title, async percent =>
                {
                    var archive = await _app.NativeLibraryService.ResolveManagedGameFileAsync(game.GameFileId, token);
                    if (archive is null || !File.Exists(archive)) throw new FileNotFoundException(Strings["ArchiveMissing"]);
                    var progress = new Progress<MapPreviewCaptureProgress>(update =>
                    {
                        status = game.Title + Environment.NewLine + _app.Localization.Format("MapCaptureProgress", update.Completed, update.Total);
                        percent.Report(update.Total == 0 ? 0 : 100d * update.Completed / update.Total);
                    });
                    return await Task.Run(async () =>
                    {
                        var maps = await MapBrowserService.ReadAsync(archive, doomGame: false, token);
                        if (maps.Count == 0) return new MapPreviewCaptureResult(0, 0);
                        return await _app.LaunchService.CaptureMapPreviewsAsync(new GameLaunchRequest(game.GameFileId, game.Title),
                            archive, maps.Select(map => map.Name).ToArray(), progress, token);
                    }, token);
                }, () => status, cancellation);
                var detail = result.Total == 0 ? Strings["NoMaps"]
                    : _app.Localization.Format("MapCaptureProgress", result.Completed, result.Total);
                outcomes.Add($"{game.Title} · {detail}");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (MissingLaunchDefinitionException error)
            {
                outcomes.Add(Strings[error.LocalizationKey]);
                if (error.LocalizationKey == "MapCaptureMissingUZDoom") break;
            }
            catch (Exception error) { outcomes.Add($"{game.Title} · {error.Message}"); }
        }
        if (outcomes.Count > 0 && !_loadCancellation.IsCancellationRequested)
            await ShowActionMessageAsync(title, string.Join(Environment.NewLine, outcomes), Strings["Close"]);
    }
}
