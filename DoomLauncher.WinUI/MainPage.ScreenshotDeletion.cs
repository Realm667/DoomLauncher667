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
            var choices = media.Screenshots.Select((item, index) => new ScreenshotDeletionChoice(
                    item.FileId, new Uri(item.FullPath), _app.Localization.Format("ScreenshotSelectionItem", index + 1)))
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

            var ids = thumbnails.SelectedItems.OfType<ScreenshotDeletionChoice>()
                .Select(item => item.FileId!.Value).ToArray();
            await _app.NativeLibraryService.RemoveScreenshotsAsync(screenshot.GameFileId, ids, token);
            await ViewModel.RefreshAsync(token);
            SyncSelection();
        });
}
