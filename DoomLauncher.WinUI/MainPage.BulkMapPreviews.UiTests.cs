using System.IO.Compression;
using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async Task VerifyBulkMapPreviewsAsync(string root, string mapArchive, string preview, int iwadId,
        Action<bool, string> check, Func<Task> layout)
    {
        var library = _app.NativeLibraryService;
        var entries = new List<(int Id, string Cache)>();
        var originalSelection = ViewModel.SelectedGame.GameFileId;
        try
        {
            foreach (var label in new[] { "First", "Second", "Unselected" })
            {
                var file = Path.Combine(root, $"ui-bulk-preview-{label}.zip");
                File.Copy(mapArchive, file);
                using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
                using (var marker = new StreamWriter(zip.CreateEntry($"{label}.fixture").Open()))
                    marker.Write(label);
                var imported = await library.ImportAsync(file);
                var cache = _app.LaunchService.GetMapPreviewDirectory(imported.GameFileId, imported.DestinationPath);
                entries.Add((imported.GameFileId, cache));
                var game = await library.LoadGameAsync(imported.GameFileId);
                await library.UpdateGameAsync(game with { Title = $"UI batch previews {label}", IwadId = iwadId });
                if (label == "Unselected") continue;
                Directory.CreateDirectory(cache);
                foreach (var map in new[] { "MAP01", "MAP02" })
                    File.Copy(preview, MapPreviewCapture.ImagePath(cache, map)!);
            }

            await ViewModel.RefreshAsync();
            var workflow = ShowBulkEditAsync();
            for (var attempt = 0; attempt < 80 && _activeThemedDialog?.SecondaryButtonText != Strings["MapCaptureAction"]; attempt++)
                await Task.Delay(25);
            var picker = _activeThemedDialog ?? throw new InvalidOperationException("The bulk-edit picker did not open.");
            await layout();
            check(picker.PrimaryButtonText == Strings["Next"] && picker.SecondaryButtonText == Strings["MapCaptureAction"]
                && !picker.IsPrimaryButtonEnabled && !picker.IsSecondaryButtonEnabled,
                "Bulk edit offers a separate localized Generate map previews action and requires a selection");
            var list = FindDescendant<ListView>(picker, "BulkEditItems")!;
            var filter = FindDescendant<TextBox>(picker, "BulkEditFilter")!;
            list.SelectedItems.Add(list.Items.OfType<LibraryItem>().Single(item => item.GameFileId == entries[0].Id));
            filter.Text = "UI batch previews Second";
            await layout();
            list.SelectedItems.Add(list.Items.OfType<LibraryItem>().Single(item => item.GameFileId == entries[1].Id));
            filter.Text = string.Empty;
            await layout();
            check(picker.IsPrimaryButtonEnabled && picker.IsSecondaryButtonEnabled
                && list.SelectedItems.OfType<LibraryItem>().Select(item => item.GameFileId).ToHashSet().SetEquals(entries.Take(2).Select(item => item.Id)),
                "Selections from different filters remain selected for the map preview batch");
            await CapturePolishAsync(Path.Combine(root, "visual-qa", "bulk-map-preview-selection.png"), 1, picker);
            ((IInvokeProvider)new ButtonAutomationPeer(FindDescendant<Button>(picker, "SecondaryButton")!)
                .GetPattern(PatternInterface.Invoke)).Invoke();
            await workflow.WaitAsync(TimeSpan.FromSeconds(25));
            check(FeedbackBar.IsOpen && FeedbackBar.Title == Strings["MapCaptureAction"]
                && FeedbackBar.Message.Contains(_app.Localization.Format("MapCaptureBatchSummary", 2, 2), StringComparison.Ordinal)
                && FeedbackBar.Message.Contains(_app.Localization.Format("MapCaptureProgress", 4, 4), StringComparison.Ordinal)
                && !FeedbackBar.Message.Contains("Unselected", StringComparison.Ordinal)
                && !Directory.Exists(entries[2].Cache),
                $"The map preview batch reports all four completed maps from only the two selected mods ({FeedbackBar.IsOpen}, {FeedbackBar.Title}, {FeedbackBar.Message})");
            var original = File.ReadAllBytes(preview);
            check(entries.Take(2).All(item => MapPreviewCapture.ImageFiles(item.Cache).Count == 2
                && MapPreviewCapture.ImageFiles(item.Cache).All(file => File.ReadAllBytes(file).SequenceEqual(original)))
                && (await library.LoadGameAsync(entries[1].Id)).IwadId == iwadId,
                "Generating a batch keeps cached previews and the selected mods' launch settings");
        }
        finally
        {
            _activeThemedDialog?.Hide();
            FeedbackBar.IsOpen = false;
            foreach (var entry in entries) await library.DeleteGameAsync(entry.Id, deletePhysicalFiles: true);
            await ViewModel.RefreshAsync();
            ViewModel.SelectGame(originalSelection);
            SyncSelection();
        }
    }
}
