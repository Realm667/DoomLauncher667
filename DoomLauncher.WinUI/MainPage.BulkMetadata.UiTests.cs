using System.IO.Compression;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async Task VerifyBulkMetadataDialogAsync(string root, Action<bool, string> check, Func<Task> layout)
    {
        var source = Path.Combine(root, "bulk-metadata-ui.pk3");
        using (var zip = ZipFile.Open(source, ZipArchiveMode.Create))
        {
            using (var readme = new StreamWriter(zip.CreateEntry("readme.txt").Open()))
                readme.Write("Title: Bulk metadata test\nAuthor: Archive author\nGame: Doom II\nRequired files: helper-ui.pk3\n");
            zip.CreateEntryFromFile(Path.Combine(AppContext.BaseDirectory, "Assets", "Library", "grayscale", "doom2.png"), "graphics/TITLEPIC.png");
        }
        var entry = await _app.NativeLibraryService.ImportAsync(source);
        await using (var db = await _app.LibraryFeatures.OpenAsync())
        {
            await using var command = db.CreateCommand();
            command.CommandText = "UPDATE GameFiles SET Title='Bulk UI display title', Author=NULL WHERE GameFileID=$id; DELETE FROM Files WHERE GameFileID=$id AND FileTypeID IN (4,6);";
            command.Parameters.AddWithValue("$id", entry.GameFileId);
            await command.ExecuteNonQueryAsync();
        }
        var oldSearch = SearchBox.Text;
        try
        {
            await ViewModel.RefreshAsync();
            SearchBox.Text = "Bulk UI display title";
            ViewModel.Filter(SearchBox.Text);
            var workflow = ShowBulkMetadataAsync();
            async Task<ContentDialog> WaitFor(string title, string? action = null, string? close = null)
            {
                for (var attempt = 0; attempt < 160 && !workflow.IsCompleted; attempt++)
                {
                    if (_activeThemedDialog is { } dialog && dialog.Title is Grid heading
                        && heading.Children.OfType<Border>().FirstOrDefault()?.Child is TextBlock headingText && headingText.Text == title
                        && (action is null || dialog.PrimaryButtonText == action) && (close is null || dialog.CloseButtonText == close) && dialog.IsLoaded)
                    {
                        await layout();
                        return dialog;
                    }
                    await Task.Delay(25);
                }
                if (workflow.IsFaulted) await workflow;
                throw new InvalidOperationException("Bulk metadata dialog did not open: " + title);
            }
            static void ClickPrimary(ContentDialog dialog) => ((IInvokeProvider)new ButtonAutomationPeer(
                FindDescendant<Button>(dialog, "PrimaryButton")!).GetPattern(PatternInterface.Invoke)).Invoke();
            var setup = await WaitFor(Strings["BulkMetadataTitle"], Strings["BulkMetadataPreview"]);
            var dependencies = FindDescendant<CheckBox>(setup, "BulkMetadataDependencies")!;
            var applyDependencies = FindDescendant<CheckBox>(setup, "BulkMetadataApplyDependencies")!;
            check(dependencies.Content is TextBlock dependencyLabel && dependencyLabel.Text == Strings["BulkMetadataDependencies"]
                && applyDependencies.IsEnabled && applyDependencies.IsChecked == false,
                "The dependencies label spells out what is inspected and applying it is opt-in");
            applyDependencies.IsChecked = true;
            dependencies.IsChecked = false;
            check(!applyDependencies.IsEnabled && applyDependencies.IsChecked == false,
                "Switching dependency reporting off clears and disables automatic assignment");
            dependencies.IsChecked = true;
            var scope = FindDescendant<ComboBox>(setup, "BulkMetadataScope")!;
            scope.SelectedIndex = 1;
            check(Equals(scope.SelectedItem, Strings["BulkMetadataCurrentView"]), "Bulk metadata can target the current library filter");
            ClickPrimary(setup);
            var preview = await WaitFor(Strings["BulkMetadataPreview"], Strings["Apply"]);
            var list = FindDescendant<ListView>(preview, "BulkMetadataRows")!;
            var details = FindDescendant<TextBlock>(preview, "BulkMetadataDetails")!;
            var include = FindDescendant<CheckBox>(preview, "BulkMetadataInclude")!;
            check(list.Items.Count == 1 && details.Text.Contains("Archive author", StringComparison.Ordinal)
                && details.Text.Contains("helper-ui.pk3", StringComparison.Ordinal) && include.IsChecked == true
                && (await _app.NativeLibraryService.LoadGameAsync(entry.GameFileId)).Author.Length == 0,
                "Native bulk preview shows scoped metadata and dependency evidence before writing");
            include.IsChecked = false;
            check(!preview.IsPrimaryButtonEnabled, "Deselecting the final bulk proposal disables Apply");
            include.IsChecked = true;
            var image = FindDescendant<Image>(preview, "BulkMetadataArtworkPreview")!;
            for (var attempt = 0; attempt < 40 && image.Source is null; attempt++) await Task.Delay(25);
            check(image.Source is not null, "The bulk preview renders the extracted title picture before writing it");
            await CapturePolishAsync(Path.Combine(root, "visual-qa", "bulk-metadata-preview.png"), 1, preview);
            ClickPrimary(preview);
            var report = await WaitFor(Strings["BulkMetadataTitle"], string.Empty, Strings["Close"]);
            var updated = await _app.NativeLibraryService.LoadGameAsync(entry.GameFileId);
            var media = await _app.NativeLibraryService.LoadGameMediaAsync(entry.GameFileId);
            check(updated is { Title: "Bulk UI display title", Author: "Archive author", IwadId: null, SourcePortId: null }
                && media.TitleArtwork is not null && SearchBox.Text == "Bulk UI display title",
                "Confirmed bulk action adds the title art and empty author while preserving title, launch options and filter");
            report.Hide();
            await workflow;
        }
        finally
        {
            _activeThemedDialog?.Hide();
            SearchBox.Text = oldSearch;
            ViewModel.Filter(oldSearch);
            await _app.NativeLibraryService.DeleteGameAsync(entry.GameFileId, deletePhysicalFiles: true);
            await ViewModel.RefreshAsync();
        }
    }
}
