using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using DoomLauncher.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async void BulkMetadata_Click(object sender, RoutedEventArgs args) => await FeatureActionAsync(ShowBulkMetadataAsync);

    private async Task ShowBulkMetadataAsync()
    {
        var title = Strings["BulkMetadataTitle"];
        var section = ViewModel.ActiveSection;
        var scopes = new List<(string Label, IEnumerable<LibraryItem> Entries)>()
        {
            (Strings["BulkMetadataLibrary"], ViewModel.CatalogItems),
        };
        if (section == LibrarySection.Collections && _selectedCollectionGroup is { } collection)
            scopes.Add((Strings["Collections"] + " · " + collection.Title,
                ViewModel.CatalogItems.Where(item => item.Tags.Contains(collection.Title, StringComparer.OrdinalIgnoreCase))));
        if (ViewModel.LibraryVisibility == Visibility.Visible || section == LibrarySection.Collections && _selectedCollectionGroup is not null)
            scopes.Add((Strings["BulkMetadataCurrentView"], section == LibrarySection.Collections ? _selectedCollectionGroup!.Items : ViewModel.Games));

        var scope = new ComboBox { Name = "BulkMetadataScope", Header = Strings["BulkMetadataScope"],
            ItemsSource = scopes.Select(item => item.Label).ToArray(), SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
        CheckBox Option(string key) => new() { Content = Strings[key], IsChecked = true };
        var artwork = Option("BulkMetadataArtwork");
        var metadata = Option("BulkMetadataFields");
        var author = Option("Author");
        var description = Option("Description");
        var date = Option("ReleaseDate");
        var maps = Option("Maps");
        var dependencies = Option("BulkMetadataDependencies");
        dependencies.Name = "BulkMetadataDependencies";
        dependencies.Content = new TextBlock { Text = Strings["BulkMetadataDependencies"], TextWrapping = TextWrapping.Wrap };
        var applyDependencies = new CheckBox { Name = "BulkMetadataApplyDependencies", IsChecked = false,
            Content = new TextBlock { Text = Strings["BulkMetadataApplyDependencies"], TextWrapping = TextWrapping.Wrap },
            Margin = new Thickness(22, 0, 0, 0) };
        var fieldChoices = new StackPanel { Children = { author, description, date, maps } };
        fieldChoices.Margin = new Thickness(22, 0, 0, 0);
        var setup = new StackPanel { Width = UiLayoutPolicy.DialogWidth(XamlRoot.Size.Width, 500), Spacing = 8,
            Children = { scope, new TextBlock { Text = Strings["BulkMetadataRules"], TextWrapping = TextWrapping.Wrap },
                artwork, metadata, fieldChoices, dependencies, applyDependencies } };
        var input = FeatureDialog(title, new ScrollViewer { MaxHeight = Math.Max(220, XamlRoot.Size.Height - 170), Content = setup }, Strings["BulkMetadataPreview"]);
        input.CloseButtonText = Strings["Cancel"];
        var metadataFields = new[] { author, description, date, maps };
        foreach (var option in new[] { artwork, metadata, author, description, date, maps, dependencies })
            option.RegisterPropertyChangedCallback(CheckBox.IsCheckedProperty, (_, _) =>
            {
                fieldChoices.Visibility = metadata.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
                applyDependencies.IsEnabled = dependencies.IsChecked == true;
                if (!applyDependencies.IsEnabled) applyDependencies.IsChecked = false;
                input.IsPrimaryButtonEnabled = artwork.IsChecked == true || dependencies.IsChecked == true
                    || (metadata.IsChecked == true && metadataFields.Any(field => field.IsChecked == true));
            });
        _isRescraping = true;
        try
        {
            if (await input.ShowAsync() != ContentDialogResult.Primary) return;
            var ids = scopes[scope.SelectedIndex].Entries.Where(item => item.Category != "IWAD" && !item.IsPlaceholder)
                .Select(item => item.GameFileId).ToHashSet();
            var fillMetadata = metadata.IsChecked == true;
            var options = new BulkMetadataOptions(artwork.IsChecked == true, fillMetadata && author.IsChecked == true,
                fillMetadata && description.IsChecked == true, fillMetadata && date.IsChecked == true,
                fillMetadata && maps.IsChecked == true, dependencies.IsChecked == true, applyDependencies.IsChecked == true);
            var service = _app.NativeLibraryService;
            var preview = await RunBulkMetadataProgressAsync(Strings["BulkMetadataPreview"], (progress, token) =>
                service.PreviewBulkMetadataAsync(ids, options, progress, token));
            var approved = await ReviewBulkMetadataAsync(preview);
            if (approved.Count == 0) return;
            var result = await RunBulkMetadataProgressAsync(title, (progress, token) => service.ApplyBulkMetadataAsync(approved, progress, token));
            if (result.Updated > 0)
            {
                await ViewModel.RefreshAsync(_loadCancellation.Token);
                RefreshSelectedCollectionGroup();
                SyncSelection();
            }
            var summary = _app.Localization.Format("BulkMetadataResult", result.Updated, result.Artwork, result.Skipped, result.Failed.Count);
            if (result.Cancelled) summary += "\n" + Strings["BulkMetadataStopped"];
            if (result.Failed.Count > 0)
                summary += "\n\n" + string.Join("\n", result.Failed.Select(failure => $"{failure.Title} · {failure.FileName}"));
            var report = FeatureDialog(title, new ScrollViewer { MaxHeight = 440,
                Content = new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true } });
            await report.ShowAsync();
        }
        finally { _isRescraping = false; }
    }

    private async Task<T> RunBulkMetadataProgressAsync<T>(string title,
        Func<IProgress<BulkMetadataProgress>, CancellationToken, Task<T>> operation)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_loadCancellation.Token);
        var status = Strings["CheckingArchives"];
        return await RunProgressDialogAsync(title, status, percent =>
        {
            var progress = new Progress<BulkMetadataProgress>(value =>
            {
                status = _app.Localization.Format("BulkMetadataProgress", value.Completed, value.Total, value.Title);
                percent.Report(value.Total == 0 ? 100 : 100d * value.Completed / value.Total);
            });
            return Task.Run(() => operation(progress, cancellation.Token));
        }, () => status, cancellation);
    }

    private async Task<IReadOnlyList<BulkMetadataRow>> ReviewBulkMetadataAsync(BulkMetadataPreview preview)
    {
        var proposed = preview.Rows.Where(row => row.HasChanges).ToArray();
        var approved = proposed.Select(row => row.Id).ToHashSet();
        var summary = _app.Localization.Format("BulkMetadataPreviewSummary", preview.Total, proposed.Length,
            proposed.Count(row => row.ArtworkDigest is not null), preview.Rows.Count(row => row.Notice is not null));
        var rows = preview.Rows.Select(row => new BulkReviewItem(row, $"{row.Title}  ·  {row.FileName}")).ToArray();
        var list = new ListView { Name = "BulkMetadataRows", ItemsSource = rows, Height = Math.Clamp(XamlRoot.Size.Height * .24, 96, 235),
            DisplayMemberPath = nameof(BulkReviewItem.Label), SelectionMode = ListViewSelectionMode.Single };
        var detail = new TextBlock { Name = "BulkMetadataDetails", TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        var image = new Image { Name = "BulkMetadataArtworkPreview", Width = 104, Height = 78, Stretch = Stretch.Uniform,
            Visibility = Visibility.Collapsed };
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(image, Strings["BulkMetadataArtwork"]);
        var include = new CheckBox { Name = "BulkMetadataInclude", Content = Strings["BulkMetadataInclude"] };
        var content = new StackPanel { Width = UiLayoutPolicy.DialogWidth(XamlRoot.Size.Width, 760), Spacing = 8,
            Children = { new TextBlock { Text = summary, TextWrapping = TextWrapping.Wrap } } };
        if (rows.Length > 0)
        {
            content.Children.Add(list);
            content.Children.Add(include);
            var detailRow = new Grid { ColumnSpacing = 12 };
            detailRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            detailRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new(1, GridUnitType.Star) });
            var detailScroll = new ScrollViewer { MaxHeight = Math.Clamp(XamlRoot.Size.Height * .25, 82, 205), Content = detail };
            Grid.SetColumn(detailScroll, 1);
            detailRow.Children.Add(image);
            detailRow.Children.Add(detailScroll);
            content.Children.Add(detailRow);
        }
        else content.Children.Add(new TextBlock { Text = Strings["BulkMetadataNothing"], TextWrapping = TextWrapping.Wrap });

        var dialog = FeatureDialog(Strings["BulkMetadataPreview"], content, proposed.Length == 0 ? null : Strings["Apply"]);
        var updatingSelection = false;
        void ChangeIncluded(bool value)
        {
            if (updatingSelection || list.SelectedItem is not BulkReviewItem { Row.HasChanges: true } item) return;
            if (value) approved.Add(item.Row.Id); else approved.Remove(item.Row.Id);
            dialog.IsPrimaryButtonEnabled = approved.Count > 0;
            include.Content = _app.Localization.Format("BulkMetadataIncludedCount", approved.Count);
        }
        include.Checked += (_, _) => ChangeIncluded(true);
        include.Unchecked += (_, _) => ChangeIncluded(false);
        CancellationTokenSource? imageLoad = null;
        list.SelectionChanged += async (_, _) =>
        {
            imageLoad?.Cancel();
            imageLoad?.Dispose();
            imageLoad = null;
            image.Visibility = Visibility.Collapsed;
            image.Source = null;
            if (list.SelectedItem is not BulkReviewItem item) return;
            var row = item.Row;
            detail.Text = DescribeBulkMetadataRow(row);
            updatingSelection = true;
            include.Visibility = row.HasChanges ? Visibility.Visible : Visibility.Collapsed;
            include.Content = _app.Localization.Format("BulkMetadataIncludedCount", approved.Count);
            include.IsChecked = approved.Contains(row.Id);
            updatingSelection = false;
            if (row.ArtworkDigest is null) return;
            imageLoad = CancellationTokenSource.CreateLinkedTokenSource(_loadCancellation.Token);
            var token = imageLoad.Token;
            try
            {
                var png = await SqliteNativeLibraryService.ReadBulkPreviewArtworkAsync(row, token);
                if (png is null || token.IsCancellationRequested) return;
                using var buffer = new Windows.Storage.Streams.InMemoryRandomAccessStream();
                await buffer.WriteAsync(png.AsBuffer());
                buffer.Seek(0);
                var bitmap = new BitmapImage { DecodePixelWidth = 160 };
                await bitmap.SetSourceAsync(buffer);
                if (!token.IsCancellationRequested) { image.Source = bitmap; image.Visibility = Visibility.Visible; }
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { System.Diagnostics.Trace.TraceWarning("Bulk artwork preview: {0}", error.Message); }
        };
        if (rows.Length > 0) list.SelectedIndex = 0;
        try
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary ? proposed.Where(row => approved.Contains(row.Id)).ToArray() : [];
        }
        finally { imageLoad?.Cancel(); imageLoad?.Dispose(); }
    }

    private sealed record BulkReviewItem(BulkMetadataRow Row, string Label);

    private string DescribeBulkMetadataRow(BulkMetadataRow row)
    {
        var lines = new List<string>();
        if (row.Notice is not null) lines.Add(Strings[row.Notice]);
        if (row.ArtworkDigest is not null) lines.Add(Strings["BulkMetadataArtworkFound"]);
        void Field(string key, string? value) { if (value is not null) lines.Add($"{Strings[key]}: {value}"); }
        Field("Author", row.Fields.Author);
        Field("Description", row.Fields.Description);
        Field("ReleaseDate", PublicationDate.ParseStored(row.Fields.ReleaseDate)?.ToDisplay());
        Field("Maps", row.Fields.Maps);
        if (row.Dependencies.Count > 0)
        {
            if (lines.Count > 0) lines.Add(string.Empty);
            lines.Add(Strings["BulkMetadataDependencies"]);
            foreach (var entry in row.Dependencies)
            {
                var evidence = entry.Match is not null ? _app.Localization.Format(
                        entry.TargetId.HasValue ? "BulkMetadataDependencyWillApply" : "BulkMetadataDependencyMatch", entry.Match)
                    : Strings[entry.ExactMatches > 1 ? "BulkMetadataDependencyAmbiguous" : "BulkMetadataDependencyUnknown"];
                lines.Add($"{Strings[entry.Field]}: {entry.Requirement} · {evidence}");
            }
        }
        return string.Join("\n", lines);
    }
}
