using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async void SidebarScreenshotDelete(object? sender, SidebarScreenshotEventArgs screenshot) =>
        await FeatureActionAsync(async () =>
        {
            var title = Strings["DeleteScreenshot"];
            var confirmation = FeatureDialog(title, new TextBlock
            {
                Text = Strings["DeleteScreenshotConfirm"],
                TextWrapping = TextWrapping.Wrap,
            }, title);
            if (await confirmation.ShowAsync() != ContentDialogResult.Primary)
                return;

            var token = _loadCancellation.Token;
            if (screenshot.IsMapPreview)
            {
                await RemoveSidebarMapPreviewAsync(screenshot, token);
                return;
            }
            var media = await _app.NativeLibraryService.LoadGameMediaAsync(screenshot.GameFileId, token);
            var file = media.Screenshots.FirstOrDefault(item => Path.GetFullPath(item.FullPath)
                .Equals(screenshot.Uri.LocalPath, StringComparison.OrdinalIgnoreCase));
            if (file is null)
            {
                await ViewModel.RefreshAsync(token);
                return;
            }
            await _app.NativeLibraryService.RemoveScreenshotAsync(screenshot.GameFileId, file.FileId, token);
            await ViewModel.RefreshAsync(token);
            SyncSelection();
        });
    private async void SidebarScreenshotsDelete(object? sender, SidebarScreenshotEventArgs screenshot) =>
        await FeatureActionAsync(async () =>
        {
            var token = _loadCancellation.Token;
            var media = await _app.NativeLibraryService.LoadGameMediaAsync(screenshot.GameFileId, token);
            var mapPaths = await Task.Run(() => ReadSidebarMapPreviewPathsAsync(screenshot.GameFileId, token), token);
            var choices = media.Screenshots.Select((item, index) => new ScreenshotDeletionChoice(
                    item.FileId, new Uri(item.FullPath), _app.Localization.Format("ScreenshotSelectionItem", index + 1)))
                .Concat(mapPaths.Select(path =>
                {
                    var uri = new Uri(path);
                    return new ScreenshotDeletionChoice(null, uri, Path.GetFileNameWithoutExtension(uri.LocalPath));
                }))
                .ToArray();
            if (choices.Length == 0)
                return;

            var thumbnails = new GridView
            {
                Name = "ScreenshotDeletionGrid",
                ItemsSource = choices,
                ItemsPanel = (ItemsPanelTemplate)Resources["ScreenshotDeletionPanel"],
                ItemTemplate = (DataTemplate)Resources["ScreenshotDeletionThumbnail"],
                SelectionMode = ListViewSelectionMode.Multiple,
                IsMultiSelectCheckBoxEnabled = true,
                MaxHeight = Math.Min(380, Math.Max(126, UiLayoutPolicy.DialogHeight(XamlRoot.Size.Height) - 108)),
            };
            AutomationProperties.SetName(thumbnails, Strings["Screenshots"]);
            ScrollViewer.SetHorizontalScrollMode(thumbnails, ScrollMode.Disabled);
            ScrollViewer.SetHorizontalScrollBarVisibility(thumbnails, ScrollBarVisibility.Disabled);
            var content = new StackPanel
            {
                Width = UiLayoutPolicy.DialogWidth(XamlRoot.Size.Width, 690),
                Spacing = 8,
                Children =
                {
                    new TextBlock { Text = screenshot.Title, TextWrapping = TextWrapping.Wrap },
                    new TextBlock { Text = Strings["ScreenshotDeleteSelectionIntro"], TextWrapping = TextWrapping.Wrap },
                    thumbnails,
                },
            };
            var dialog = FeatureDialog(Strings["DeleteMultipleScreenshots"], content, _app.Localization.Format("DeleteScreenshotSelectionCount", 0));
            dialog.CloseButtonText = Strings["Cancel"];
            dialog.IsPrimaryButtonEnabled = false;
            thumbnails.SelectionChanged += (_, _) =>
            {
                var count = thumbnails.SelectedItems.Count;
                dialog.IsPrimaryButtonEnabled = count > 0;
                dialog.PrimaryButtonText = _app.Localization.Format("DeleteScreenshotSelectionCount", count);
            };
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
                return;

            var selected = thumbnails.SelectedItems.OfType<ScreenshotDeletionChoice>().ToArray();
            var ids = selected.Where(item => item.FileId.HasValue).Select(item => item.FileId!.Value).ToArray();
            var previews = selected.Where(item => !item.FileId.HasValue).Select(item => item.Uri.LocalPath).ToArray();
            await Task.Run(async () =>
            {
                using var files = new FileChangeJournal();
                if (previews.Length > 0)
                {
                    var current = (await ReadSidebarMapPreviewPathsAsync(screenshot.GameFileId, token))
                        .Select(path => new Uri(path).LocalPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    if (previews.Any(path => !current.Contains(path)))
                        throw new InvalidOperationException(Strings["ScreenshotSelectionChanged"]);
                    foreach (var path in previews)
                    {
                        token.ThrowIfCancellationRequested();
                        files.Delete(path);
                    }
                }
                await _app.NativeLibraryService.RemoveScreenshotsAsync(screenshot.GameFileId, ids, token);
                files.Commit();
            }, token);

            if (ids.Length > 0)
            {
                await ViewModel.RefreshAsync(token);
                SyncSelection();
            }
            if (ViewModel.SelectedGame.GameFileId == screenshot.GameFileId)
                await RefreshSidebarMapPreviewsAsync(ViewModel.SelectedGame);
        });
}
