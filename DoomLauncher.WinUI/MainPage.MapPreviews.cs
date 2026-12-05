using DoomLauncher.Modern.Core.Launch;
using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private CancellationTokenSource? _sidebarMapPreviewLoad;

    private async Task RemoveSidebarMapPreviewAsync(SidebarScreenshotEventArgs screenshot, CancellationToken token)
    {
        await Task.Run(async () =>
        {
            var archive = await _app.NativeLibraryService.ResolveManagedGameFileAsync(screenshot.GameFileId, token);
            if (!File.Exists(archive)) return;
            var directory = _app.LaunchService.GetMapPreviewDirectory(screenshot.GameFileId, archive!);
            var selectedPath = Path.GetFullPath(screenshot.Uri.LocalPath);
            var preview = MapPreviewCapture.ImagePath(directory, Path.GetFileNameWithoutExtension(selectedPath));
            token.ThrowIfCancellationRequested();
            if (string.Equals(preview, selectedPath, StringComparison.OrdinalIgnoreCase)) File.Delete(preview!);
        }, token);
        var game = ViewModel.SelectedGame;
        if (game.GameFileId == screenshot.GameFileId) await RefreshSidebarMapPreviewsAsync(game);
    }

    private async Task RefreshSidebarMapPreviewsAsync(LibraryItem game)
    {
        _sidebarMapPreviewLoad?.Cancel();
        if (game.IsPlaceholder || _loadCancellation.IsCancellationRequested) return;
        using var load = CancellationTokenSource.CreateLinkedTokenSource(_loadCancellation.Token);
        _sidebarMapPreviewLoad = load;
        var token = load.Token;
        try
        {
            var paths = await Task.Run(() => ReadSidebarMapPreviewPathsAsync(game.GameFileId, token), token);
            if (!token.IsCancellationRequested && ReferenceEquals(ViewModel.SelectedGame, game)) game.SetMapPreviewPaths(paths);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            if (!token.IsCancellationRequested && ReferenceEquals(ViewModel.SelectedGame, game)) game.SetMapPreviewPaths([]);
            System.Diagnostics.Trace.TraceWarning("Sidebar map previews: {0}", error.Message);
        }
        finally { if (ReferenceEquals(_sidebarMapPreviewLoad, load)) _sidebarMapPreviewLoad = null; }
    }

    private async Task<IReadOnlyList<string>> ReadSidebarMapPreviewPathsAsync(int gameFileId, CancellationToken token)
    {
        if (!Directory.Exists(_app.LaunchService.GetMapPreviewGameDirectory(gameFileId)))
            return [];
        var archive = await _app.NativeLibraryService.ResolveManagedGameFileAsync(gameFileId, token);
        return File.Exists(archive)
            ? MapPreviewCapture.ImagePaths(_app.LaunchService.GetMapPreviewDirectory(gameFileId, archive!)) : [];
    }

    private async void MapCapture_Click(object sender, RoutedEventArgs args) =>
        await FeatureActionAsync(async () =>
        {
            var game = ViewModel.SelectedGame;
            if (!game.IsPlaceholder) await CaptureMapPreviewsAsync([game]);
        });

    private async Task<bool> OfferMapPreviewsAsync(IReadOnlyList<int> gameIds, string? importSummary = null,
        IReadOnlyDictionary<int, int>? importedPreviewCounts = null)
    {
        if (gameIds.Count == 0 || ViewModel.IsGameRunning || _loadCancellation.IsCancellationRequested) return false;
        var ids = gameIds.ToHashSet();
        var games = ViewModel.CatalogItems.Where(game => ids.Contains(game.GameFileId) && game.Category != "IWAD" && game.MapCount > 0
            && (importedPreviewCounts is null || importedPreviewCounts.GetValueOrDefault(game.GameFileId) < game.MapCount)).ToArray();
        if (games.Length == 0) return false;
        if (!await _app.LaunchService.IsMapPreviewSourcePortAvailableAsync(_loadCancellation.Token))
        {
            await ShowMapPreviewSetupAsync(importSummary);
            return true;
        }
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
        var completedGames = 0;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_loadCancellation.Token);
        var token = cancellation.Token;
        if (!await _app.LaunchService.IsMapPreviewSourcePortAvailableAsync(token))
        {
            await ShowMapPreviewSetupAsync();
            return;
        }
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
                if (result.Total > 0 && result.Completed == result.Total) completedGames++;
                outcomes.Add($"{game.Title} · {detail}");
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (MissingLaunchDefinitionException error)
            {
                if (error.LocalizationKey == "MapCaptureMissingUZDoom")
                {
                    await ShowMapPreviewSetupAsync();
                    break;
                }
                outcomes.Add(Strings[error.LocalizationKey]);
            }
            catch (Exception error) { outcomes.Add($"{game.Title} · {error.Message}"); }
            finally
            {
                if (ReferenceEquals(ViewModel.SelectedGame, game)) await RefreshSidebarMapPreviewsAsync(game);
            }
        }
        if (outcomes.Count > 0 && !_loadCancellation.IsCancellationRequested)
            ShowMapPreviewFeedback(string.Join(Environment.NewLine, outcomes), completedGames == games.Count);
    }

    private void ShowMapPreviewFeedback(string message, bool complete)
    {
        var icon = complete ? new FontIconSource
        {
            Glyph = "\uE73E",
            Foreground = (Brush)Application.Current.Resources["DoomControlAccentBrush"]
        } : null;
        ShowFeedback(Strings["MapCaptureAction"], message, icon: icon);
    }

    private async Task ShowMapPreviewSetupAsync(string? importSummary = null)
    {
        var message = Strings["MapCaptureMissingUZDoom"];
        if (importSummary is not null) message = importSummary + Environment.NewLine + Environment.NewLine + message;
        var dialog = FeatureDialog(Strings["MapCaptureAction"], new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
            Strings["LauncherDefinitions"]);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary) await ShowLauncherDefinitionsDialogAsync();
    }
}
