using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using DoomLauncher.WinUI.ViewModels;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async Task VerifyMixedScreenshotDeletionAsync(string root, int gameId, Action<bool, string> check, Func<Task> layout)
    {
        var oldSection = ViewModel.ActiveSection;
        var oldSelection = ViewModel.SelectedGame.GameFileId;
        var library = _app.NativeLibraryService;
        var archive = await library.ResolveManagedGameFileAsync(gameId);
        check(File.Exists(archive), "The screenshot gallery fixture has a managed archive");
        var directory = _app.LaunchService.GetMapPreviewDirectory(gameId, archive!);
        Directory.CreateDirectory(directory);
        var removePreview = MapPreviewCapture.ImagePath(directory, "MAP01")!;
        var secondPreview = MapPreviewCapture.ImagePath(directory, "MAP02")!;
        var keepPreview = MapPreviewCapture.ImagePath(directory, "MAP03")!;
        using (var picture = new System.Drawing.Bitmap(96, 54))
        {
            using var canvas = System.Drawing.Graphics.FromImage(picture);
            canvas.Clear(System.Drawing.Color.Teal);
            picture.Save(removePreview, System.Drawing.Imaging.ImageFormat.Jpeg);
            canvas.Clear(System.Drawing.Color.DarkOrchid);
            picture.Save(secondPreview, System.Drawing.Imaging.ImageFormat.Jpeg);
            canvas.Clear(System.Drawing.Color.DarkOrange);
            picture.Save(keepPreview, System.Drawing.Imaging.ImageFormat.Jpeg);
        }

        var original = await library.LoadGameMediaAsync(gameId);
        var screenshot = Path.Combine(root, "mixed-gallery-screenshot.png");
        WriteArtwork(screenshot, 320, 200);
        try
        {
            await library.AddScreenshotsAsync(gameId, [screenshot]);
            var imported = (await library.LoadGameMediaAsync(gameId)).Screenshots.Single(item =>
                original.Screenshots.All(previous => previous.FileId != item.FileId));
            await ViewModel.RefreshAsync();
            ViewModel.SetSection(LibrarySection.Library);
            RestoreActiveNavigationSelection();
            ViewModel.SelectGame(gameId);
            SyncSelection();
            var game = ViewModel.SelectedGame;
            await RefreshSidebarMapPreviewsAsync(game);
            game.ShowPreviousImage();
            await layout();
            check(game.CurrentImageIsMapPreview && game.CurrentImage.UriSource == new Uri(keepPreview)
                && game.ScreenshotPaths.Count == original.Screenshots.Count + 1,
                "Generated map previews are available in the screenshot carousel");

            var frame = (Border)LibraryDetailsPane.FindName("ArtworkFrame");
            var menu = (MenuFlyout)frame.ContextFlyout;
            menu.ShowAt(frame);
            await layout();
            var batch = menu.Items.OfType<MenuFlyoutItem>().Single(item => item.Text == Strings["DeleteMultipleScreenshots"]);
            check(batch.IsEnabled, "The batch delete command is available from a generated map preview");
            ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(batch).GetPattern(PatternInterface.Invoke)).Invoke();
            for (var attempt = 0; attempt < 80 && _activeThemedDialog?.Title as string != Strings["DeleteMultipleScreenshots"]; attempt++)
                await Task.Delay(25);
            var dialog = _activeThemedDialog!;
            await layout();
            var grid = FindDescendant<GridView>(dialog, "ScreenshotDeletionGrid")!;
            var choices = grid.Items.OfType<ScreenshotDeletionChoice>().ToArray();
            for (var attempt = 0; attempt < 80 && VisualDescendants<Image>(grid).Count(photo => photo.Source is BitmapImage { PixelWidth: > 0 }) < 4; attempt++)
                await Task.Delay(25);
            check(choices.Length == original.Screenshots.Count + 4 && choices.Count(item => item.FileId is null) == 3
                && VisualDescendants<Image>(grid).Count(photo => photo.Source is BitmapImage { PixelWidth: > 0 }) >= 4,
                "The selection dialog loads thumbnails for map previews and regular screenshots");
            grid.SelectedItems.Add(choices.Single(item => item.FileId == imported.FileId));
            grid.SelectedItems.Add(choices.Single(item => item.Uri == new Uri(removePreview)));
            grid.SelectedItems.Add(choices.Single(item => item.Uri == new Uri(secondPreview)));
            await layout();
            var visuals = Path.Combine(root, "visual-qa");
            Directory.CreateDirectory(visuals);
            await CapturePolishAsync(Path.Combine(visuals, "mixed-screenshot-selection.png"), 1, dialog);
            var confirm = FindDescendant<Button>(dialog, "PrimaryButton")!;
            ((IInvokeProvider)new ButtonAutomationPeer(confirm).GetPattern(PatternInterface.Invoke)).Invoke();
            for (var attempt = 0; attempt < 80 && ViewModel.SelectedGame.ScreenshotPaths.Count != original.Screenshots.Count; attempt++)
                await Task.Delay(25);
            check(!File.Exists(removePreview) && !File.Exists(secondPreview) && !File.Exists(imported.FullPath) && File.Exists(keepPreview)
                && ViewModel.SelectedGame.GameFileId == gameId && ViewModel.SelectedGame.ScreenshotPaths.Count == original.Screenshots.Count
                && (await library.LoadGameMediaAsync(gameId)).Screenshots.Select(item => item.FileId)
                    .SequenceEqual(original.Screenshots.Select(item => item.FileId)),
                "One confirmation deletes both selected map previews and the regular screenshot and keeps the unchecked preview");
        }
        finally
        {
            var current = await library.LoadGameMediaAsync(gameId);
            foreach (var item in current.Screenshots.Where(item => original.Screenshots.All(previous => previous.FileId != item.FileId)))
                await library.RemoveScreenshotAsync(gameId, item.FileId);
            File.Delete(removePreview);
            File.Delete(secondPreview);
            File.Delete(keepPreview);
            await ViewModel.RefreshAsync();
            await RefreshSidebarMapPreviewsAsync(ViewModel.SelectedGame);
            ViewModel.SetSection(oldSection);
            RestoreActiveNavigationSelection();
            ViewModel.SelectGame(oldSelection);
            SyncSelection();
            await layout();
        }
    }
}
