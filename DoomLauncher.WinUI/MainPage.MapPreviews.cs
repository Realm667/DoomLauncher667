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
        if (games.Count == 0) return;
        var title = Strings["MapCaptureAction"];
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_loadCancellation.Token);
        var token = cancellation.Token;
        if (!await _app.LaunchService.IsMapPreviewSourcePortAvailableAsync(token))
        {
            await ShowMapPreviewSetupAsync();
            return;
        }

        var outcomes = new string?[games.Count];
        var completedGames = 0;
        var completedMaps = 0;
        var totalMaps = 0;
        var status = Strings["MapCapturePreparing"];
        string EntryStatus(int index) => games.Count == 1 ? games[index].Title
            : _app.Localization.Format("MapCaptureBatchProgress", index + 1, games.Count, games[index].Title);
        void SetOutcome(int index, string detail) => outcomes[index] = $"{games[index].Title} · {detail}";
        try
        {
            await RunProgressDialogAsync(title, status, async (IProgress<double> percent) =>
            {
                var prepared = new List<(int Index, string Archive, string[] Maps)>();
                for (var index = 0; index < games.Count; index++)
                {
                    token.ThrowIfCancellationRequested();
                    status = EntryStatus(index) + Environment.NewLine + Strings["MapCapturePreparing"];
                    percent.Report(0);
                    var gameFileId = games[index].GameFileId;
                    try
                    {
                        var input = await Task.Run(async () =>
                        {
                            var archive = await _app.NativeLibraryService.ResolveManagedGameFileAsync(gameFileId, token);
                            if (archive is null || !File.Exists(archive)) throw new FileNotFoundException(Strings["ArchiveMissing"]);
                            var maps = await MapBrowserService.ReadAsync(archive, doomGame: false, token);
                            return (Archive: archive, Maps: maps.Select(map => map.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
                        }, token);
                        if (input.Maps.Length == 0) SetOutcome(index, Strings["NoMaps"]);
                        else prepared.Add((index, input.Archive, input.Maps));
                    }
                    catch (Exception error) when (error is not OperationCanceledException)
                    {
                        SetOutcome(index, error.Message);
                    }
                }

                totalMaps = prepared.Sum(input => input.Maps.Length);
                foreach (var (index, archive, maps) in prepared)
                {
                    token.ThrowIfCancellationRequested();
                    var game = games[index];
                    var before = completedMaps;
                    void Report(int count)
                    {
                        completedMaps = before + count;
                        status = EntryStatus(index) + Environment.NewLine + _app.Localization.Format("MapCaptureProgress", completedMaps, totalMaps);
                        percent.Report(100d * completedMaps / totalMaps);
                    }
                    Report(0);
                    var acceptingProgress = true;
                    try
                    {
                        var progress = new Progress<MapPreviewCaptureProgress>(update =>
                        {
                            if (acceptingProgress) Report(update.Completed);
                        });
                        var result = await Task.Run(() => _app.LaunchService.CaptureMapPreviewsAsync(
                            new GameLaunchRequest(game.GameFileId, game.Title), archive, maps, progress, token), token);
                        Report(result.Completed);
                        if (result.Completed == result.Total) completedGames++;
                        SetOutcome(index, _app.Localization.Format("MapCaptureProgress", result.Completed, result.Total));
                    }
                    catch (MissingLaunchDefinitionException error) when (error.LocalizationKey != "MapCaptureMissingUZDoom")
                    {
                        SetOutcome(index, Strings[error.LocalizationKey]);
                    }
                    catch (Exception error) when (error is not (OperationCanceledException or MissingLaunchDefinitionException))
                    {
                        SetOutcome(index, error.Message);
                    }
                    finally { acceptingProgress = false; }
                }
                return completedGames;
            }, () => status, cancellation, outcome: n => n == games.Count ? "UxDone" : "UxIssues");
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (MissingLaunchDefinitionException error) when (error.LocalizationKey == "MapCaptureMissingUZDoom")
        {
            if (!_loadCancellation.IsCancellationRequested) await ShowMapPreviewSetupAsync();
        }
        finally
        {
            var selected = ViewModel.SelectedGame;
            if (games.Any(game => game.GameFileId == selected.GameFileId)) await RefreshSidebarMapPreviewsAsync(selected);
        }

        if (_loadCancellation.IsCancellationRequested) return;
        var report = outcomes.OfType<string>().ToList();
        if (token.IsCancellationRequested) report.Insert(0, Strings["Cancelled"]);
        if (games.Count > 1 && report.Count > 0)
        {
            var summary = _app.Localization.Format("MapCaptureBatchSummary", completedGames, games.Count);
            var maps = totalMaps > 0 ? " · " + _app.Localization.Format("MapCaptureProgress", completedMaps, totalMaps) : string.Empty;
            report.Insert(0, summary + maps);
        }
        if (report.Count > 0) ShowMapPreviewFeedback(string.Join(Environment.NewLine, report), completedGames == games.Count);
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
