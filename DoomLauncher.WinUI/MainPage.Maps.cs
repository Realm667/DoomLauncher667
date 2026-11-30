using DoomLauncher.Modern.Core.Launch;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private static ListViewItem CreateMapProgressItem(MapDocument map, bool completed, bool trackingAvailable = true) => new()
    {
        Content = new TextBlock { Text = (trackingAvailable ? (completed ? "✓ " : "○ ") : "") + map.Label, TextWrapping = TextWrapping.Wrap, MaxWidth = 250 }, Tag = map,
    };
    private async Task ShowMapsAsync()
    {
        var game = ViewModel.SelectedGame; if (game.IsPlaceholder) return;
        var trackingAvailable = ViewModel.CanTrackSelectedGame;
        var title = ViewModel.MapsActionText;
        var path = await _app.NativeLibraryService.ResolveManagedGameFileAsync(game.GameFileId, _loadCancellation.Token);
        if (path is null || !File.Exists(path)) throw new FileNotFoundException(Strings["ArchiveMissing"], path);
        var doomGame = new[] { "doom", "plutonia", "tnt" }.Any(word => game.Iwad.Contains(word, StringComparison.OrdinalIgnoreCase));
        var scan = await RunProgressDialogAsync(title, game.Title, async progress =>
        {
            var result = await MapBrowserService.ReadWithDiagnosticsAsync(path, doomGame, _loadCancellation.Token);
            progress.Report(100);
            return result;
        });
        var maps = scan.Maps;
        if (maps.Count == 0) { await ShowActionMessageAsync(title, Strings["NoMaps"], Strings["Close"]); return; }
        var personal = (await _app.LibraryFeatures.LoadAsync(_loadCancellation.Token)).GetValueOrDefault(game.GameFileId) ?? PersonalModData.Empty(game.GameFileId);
        var completed = personal.CompletedMaps.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var narrow = XamlRoot.Size.Width < 960;
        var dialogWidth = UiLayoutPolicy.DialogWidth(XamlRoot.Size.Width, 1000);
        var previewHeight = Math.Clamp(XamlRoot.Size.Height * .32, 132, 320);
        var list = new ListView { Name = "MapList", Height = narrow ? 144 : Math.Min(440, UiLayoutPolicy.DialogHeight(XamlRoot.Size.Height) - 100), SelectionMode = ListViewSelectionMode.Single };
        var preview = new Image { Name = "AutomapPreview", Stretch = Stretch.Uniform, Height = previewHeight,
            Width = Math.Min(previewHeight * 1.4, narrow ? dialogWidth : (dialogWidth - 16) * .7) };
        AutomationProperties.SetName(preview, Strings["MapPreview"]);
        var imageScroll = new ScrollViewer { Content = preview, Height = previewHeight, HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center, ZoomMode = ZoomMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MinZoomFactor = .25f, MaxZoomFactor = 5 };
        var startImage = new Image { Name = "PlayerStartPreview", Height = previewHeight, Stretch = Stretch.Uniform };
        AutomationProperties.SetName(startImage, Strings["MapStartView"]);
        var startView = new StackPanel { Spacing = 6, Visibility = Visibility.Collapsed, Children =
            { new TextBlock { Text = Strings["MapStartView"], FontWeight = Microsoft.UI.Text.FontWeights.SemiBold }, startImage } };
        var startViewDirectory = _app.LaunchService.GetMapPreviewDirectory(game.GameFileId, path);
        var mapTitle = new TextBlock { Name = "MapTitle", FontSize = 21, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        var provenance = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Opacity = .8 };
        var status = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Opacity = .8, Visibility = Visibility.Collapsed };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var geometry = new StackPanel { Name = "MapGeometryMetrics" };
        var objects = new StackPanel { Name = "MapObjectMetrics" };
        var notice = new TextBlock { Text = Strings["MapCountsNotice"], FontSize = 12, Opacity = .8, TextWrapping = TextWrapping.Wrap };
        var stats = new Border
        {
            Background = (Brush)Application.Current.Resources["DoomSurfaceElevatedBrush"],
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12),
            Child = new StackPanel { Spacing = 12, Children = { geometry, objects } },
        };
        CancellationTokenSource? rendering = null;
        Task previewTask = Task.CompletedTask;
        foreach (var map in maps)
        {
            list.Items.Add(CreateMapProgressItem(map, completed.Contains(map.Name), trackingAvailable));
        }
        async Task ShowSelection()
        {
            rendering?.Cancel();
            rendering?.Dispose();
            rendering = CancellationTokenSource.CreateLinkedTokenSource(_loadCancellation.Token);
            var token = rendering.Token;
            if (list.SelectedItem is not ListViewItem { Tag: MapDocument map }) return;
            var startViewPath = MapPreviewCapture.ImagePath(startViewDirectory, map.Name);
            var hasStartView = File.Exists(startViewPath);
            startView.Visibility = hasStartView ? Visibility.Visible : Visibility.Collapsed;
            startImage.Source = hasStartView ? new BitmapImage(new Uri(startViewPath!)) : null;
            mapTitle.Text = map.Label;
            provenance.Text = $"{map.Format} · {map.ArchiveEntry}";
            SetMapMetrics(geometry, "MapGeometry", ("MapVertices", map.Vertices.Count), ("MapLines", map.Lines.Count), ("MapSectors", map.Sectors));
            SetMapMetrics(objects, "MapObjects", ("MapThings", map.Things), ("MapMonsters", map.StandardMonsters), ("MapItems", map.StandardItems), ("MapSecrets", map.Secrets));
            preview.Source = null;
            status.Text = Strings["MapPreviewLoading"];
            status.Visibility = Visibility.Visible;
            try
            {
                var png = await MapBrowserService.RenderPreviewAsync(map, token);
                token.ThrowIfCancellationRequested();
                using var stream = new MemoryStream(png, writable: false).AsRandomAccessStream();
                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(stream);
                token.ThrowIfCancellationRequested();
                preview.Source = bitmap;
                imageScroll.ChangeView(0, 0, 1, true);
                status.Visibility = Visibility.Collapsed;
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested) status.Text = error.Message;
            }
        }
        list.SelectionChanged += (_, _) => previewTask = ShowSelection();
        var right = new StackPanel { Spacing = 10, Children = { new StackPanel { Spacing = 3, Children = { mapTitle, provenance } }, startView, imageScroll, status, stats, notice } };
        var columns = new Grid { Width = dialogWidth, ColumnSpacing = 16, RowSpacing = 12 };
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(narrow ? 1 : .3, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = narrow ? new GridLength(0) : new GridLength(.7, GridUnitType.Star) });
        columns.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        columns.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(right, narrow ? 0 : 1); Grid.SetRow(right, narrow ? 1 : 0);
        columns.Children.Add(list); columns.Children.Add(right);
        var content = new StackPanel { Spacing = 10 };
        if (trackingAvailable) content.Children.Add(new TextBlock { Text = Strings["MapProgressNotice"], TextWrapping = TextWrapping.Wrap, MaxWidth = 950 });
        content.Children.Add(columns);
        if (scan.Warnings.Count > 0)
            content.Children.Add(new TextBlock { Text = string.Join("\n", scan.Warnings), TextWrapping = TextWrapping.Wrap });
        var dialog = FeatureDialog(title, new ScrollViewer { Content = content, MaxHeight = 720 }, Strings["LaunchSelectedMap"]);
        if (trackingAvailable) { dialog.SecondaryButtonText = Strings["LaunchNextMap"]; dialog.IsSecondaryButtonEnabled = maps.Any(map => !completed.Contains(map.Name)); }
        list.SelectedIndex = 0;
        ContentDialogResult result;
        try { result = await dialog.ShowAsync(); }
        finally
        {
            rendering?.Cancel();
            await previewTask;
            rendering?.Dispose();
        }
        var selected = result == ContentDialogResult.Primary ? (list.SelectedItem as ListViewItem)?.Tag as MapDocument
            : result == ContentDialogResult.Secondary ? maps.FirstOrDefault(map => !completed.Contains(map.Name)) : null;
        if (selected is not null)
            await ViewModel.LaunchFeatureRequestAsync(new GameLaunchRequest(game.GameFileId, game.Title, Map: selected.Name), _loadCancellation.Token);
    }

    private void SetMapMetrics(StackPanel section, string heading, params (string Label, int? Count)[] metrics)
    {
        section.Children.Clear();
        section.Spacing = 6;
        section.Children.Add(new TextBlock { Text = Strings[heading], FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        var row = new Grid { ColumnSpacing = 8 };
        for (var index = 0; index < metrics.Length; index++)
        {
            var metric = metrics[index];
            var label = new TextBlock { Text = Strings[metric.Label], FontSize = 12, Opacity = .8, TextWrapping = TextWrapping.Wrap };
            var value = new TextBlock { Text = metric.Count?.ToString("N0") ?? "—", FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
            var cell = new StackPanel { Spacing = 2, Children = { value, label } };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(cell, index);
            row.Children.Add(cell);
        }
        section.Children.Add(row);
    }
}
