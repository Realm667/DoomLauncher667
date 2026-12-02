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
    private static ListViewItem CreateMapProgressItem(MapDocument map, bool completed, bool trackingAvailable = true)
    {
        var label = new TextBlock
        {
            Text = (trackingAvailable && completed ? "✓ " : string.Empty) + map.Label,
            TextWrapping = TextWrapping.NoWrap,
            MaxLines = 1,
            TextTrimming = TextTrimming.Clip,
        };
        ToolTipService.SetToolTip(label, map.Label);
        return new ListViewItem { Content = label, Tag = map, HorizontalContentAlignment = HorizontalAlignment.Stretch };
    }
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
        var settings = await _app.NativeLibraryService.LoadSettingsAsync(_loadCancellation.Token);
        var placeholderSource = new BitmapImage(new Uri(SqliteLibraryCatalog.ResolvePlaceholderArtwork(
            GetPortableRoot(), game.Iwad, game.Title, settings.PlaceholderArtworkStyle)));
        var narrow = XamlRoot.Size.Width < 960;
        var dialogWidth = UiLayoutPolicy.DialogWidth(XamlRoot.Size.Width, 1000);
        var list = new ListView { Name = "MapList", Height = narrow ? 144 : Math.Min(440, UiLayoutPolicy.DialogHeight(XamlRoot.Size.Height) - 100), SelectionMode = ListViewSelectionMode.Single };
        ScrollViewer.SetHorizontalScrollMode(list, ScrollMode.Disabled);
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        var preview = new Image { Name = "AutomapPreview", Stretch = Stretch.Uniform };
        AutomationProperties.SetName(preview, Strings["MapPreview"]);
        var background = MapBrowserService.PreviewBackground;
        var automapBrush = new SolidColorBrush(Windows.UI.Color.FromArgb(background.A, background.R, background.G, background.B));
        var automapViewport = new ScrollViewer { Content = preview, IsTabStop = false, Background = automapBrush };
        const double tileAspect = 16d / 9;
        var startImage = new ArtworkViewport { Name = "PlayerStartPreview", IsTitleArtwork = false,
            UseFixedFrame = true, FixedFrameAspectRatio = tileAspect };
        AutomationProperties.SetName(startImage, Strings["MapStartView"]);
        var status = MapTileNote(string.Empty);
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var openAutomap = CreateMapImageButton("OpenAutomapImage", Strings["MapPreview"]);
        var openStart = CreateMapImageButton("OpenPlayerStartImage", Strings["MapStartView"]);
        var automapTile = new Grid { Name = "AutomapTile", Background = automapBrush, Children = { automapViewport, status, openAutomap } };
        var startTile = new Grid { Name = "PlayerStartTile", Background = (Brush)Application.Current.Resources["DoomSurfaceElevatedBrush"], Children = { startImage, openStart } };
        void SetStartView(BitmapImage source, bool hasScreenshot)
        {
            startImage.UseFixedFrame = hasScreenshot;
            startImage.Source = source;
            openStart.Visibility = hasScreenshot ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(startImage, Strings[hasScreenshot ? "MapStartView" : "MapStartViewMissing"]);
        }
        startImage.ImageFailed += (_, _) =>
        {
            if (!ReferenceEquals(startImage.Source, placeholderSource)) SetStartView(placeholderSource, false);
        };
        var visuals = MapTwoColumns(MapHeading("MapPreview"), MapHeading("MapStartView"));
        visuals.Name = "MapPreviewColumns";
        visuals.RowSpacing = 6;
        visuals.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        visuals.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(automapTile, 1);
        Grid.SetRow(startTile, 1);
        Grid.SetColumn(startTile, 1);
        visuals.Children.Add(automapTile);
        visuals.Children.Add(startTile);
        visuals.SizeChanged += (_, args) =>
        {
            if (args.NewSize.Width <= visuals.ColumnSpacing || args.NewSize.Width == args.PreviousSize.Width) return;
            var width = (args.NewSize.Width - visuals.ColumnSpacing) / 2;
            var height = width / tileAspect;
            automapTile.Height = startTile.Height = preview.Height = height;
            preview.Width = width;
        };
        var startViewDirectory = _app.LaunchService.GetMapPreviewDirectory(game.GameFileId, path);
        var mapTitle = new TextBlock { Name = "MapTitle", FontSize = 21, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
        var provenance = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Opacity = .8 };
        var geometry = new StackPanel { Name = "MapGeometryMetrics" };
        var objects = new StackPanel { Name = "MapObjectMetrics" };
        var notice = new TextBlock { Name = "MapCountsInformation", Text = Strings["MapCountsNotice"], FontSize = 13, Opacity = .8, TextWrapping = TextWrapping.Wrap };
        var stats = new Border
        {
            Background = (Brush)Application.Current.Resources["DoomSurfaceElevatedBrush"],
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(12),
            Child = new StackPanel { Spacing = 12, Children = { geometry, objects } },
        };
        var information = new Border { Padding = new Thickness(12), Child = notice };
        var details = MapTwoColumns(stats, information);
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
            SetStartView(hasStartView ? new BitmapImage(new Uri(startViewPath!)) : placeholderSource, hasStartView);
            mapTitle.Text = map.Label;
            provenance.Text = $"{map.Format} · {map.ArchiveEntry}";
            SetMapMetrics(geometry, "MapGeometry", ("MapVertices", map.Vertices.Count), ("MapLines", map.Lines.Count), ("MapSectors", map.Sectors));
            SetMapMetrics(objects, "MapObjects", ("MapThings", map.Things), ("MapMonsters", map.StandardMonsters), ("MapItems", map.StandardItems), ("MapSecrets", map.Secrets));
            preview.Source = null;
            openAutomap.Visibility = Visibility.Collapsed;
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
                openAutomap.Visibility = Visibility.Visible;
                status.Visibility = Visibility.Collapsed;
            }
            catch (OperationCanceledException) { }
            catch (Exception error)
            {
                if (!token.IsCancellationRequested) status.Text = error.Message;
            }
        }
        list.SelectionChanged += (_, _) => previewTask = ShowSelection();
        var right = new StackPanel { Spacing = 12, Children = { new StackPanel { Spacing = 3, Children = { mapTitle, provenance } }, visuals, details } };
        var columns = new Grid { ColumnSpacing = 16, RowSpacing = 12 };
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(narrow ? 1 : .3, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = narrow ? new GridLength(0) : new GridLength(.7, GridUnitType.Star) });
        columns.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        columns.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetColumn(right, narrow ? 0 : 1); Grid.SetRow(right, narrow ? 1 : 0);
        columns.Children.Add(list); columns.Children.Add(right);
        var content = new StackPanel { Width = dialogWidth, Padding = new Thickness(0, 0, 12, 0), Spacing = 10 };
        if (trackingAvailable) content.Children.Add(new TextBlock { Text = Strings["MapProgressNotice"], TextWrapping = TextWrapping.Wrap, MaxWidth = 950 });
        content.Children.Add(columns);
        if (scan.Warnings.Count > 0)
            content.Children.Add(new TextBlock { Text = string.Join("\n", scan.Warnings), TextWrapping = TextWrapping.Wrap });
        var mapsView = new ScrollViewer { Content = content, MaxHeight = 720 };
        var largeImage = new Image
        {
            Name = "MapFullImage", Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        };
        var largeImageFrame = new Grid { Children = { largeImage } };
        var largeView = new ScrollViewer
        {
            Name = "MapFullImageView", Content = largeImageFrame, Visibility = Visibility.Collapsed,
            ZoomMode = ZoomMode.Enabled, MinZoomFactor = 1, MaxZoomFactor = 5,
            HorizontalScrollMode = ScrollMode.Enabled, VerticalScrollMode = ScrollMode.Enabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        largeView.SizeChanged += (_, args) =>
        {
            largeImageFrame.Width = args.NewSize.Width;
            largeImageFrame.Height = args.NewSize.Height;
        };
        var dialogBody = new Grid { Width = dialogWidth, Children = { mapsView, largeView } };
        var dialog = FeatureDialog(title, dialogBody, Strings["LaunchSelectedMap"]);
        if (trackingAvailable) { dialog.SecondaryButtonText = Strings["LaunchNextMap"]; dialog.IsSecondaryButtonEnabled = maps.Any(map => !completed.Contains(map.Name)); }
        var mapsTitle = dialog.Title;
        var secondary = dialog.SecondaryButtonText;
        Button? imageOpener = null;
        double mapsOffset = 0;
        void OpenImage(Button opener, ImageSource? source, string imageLabel, Brush fill)
        {
            if (source is null || list.SelectedItem is not ListViewItem { Tag: MapDocument map }) return;
            imageOpener = opener;
            mapsOffset = mapsView.VerticalOffset;
            largeImage.Source = source;
            AutomationProperties.SetName(largeImage, imageLabel);
            largeView.Background = fill;
            // Reserve room for the native dialog's content padding and footer.
            largeView.Height = UiLayoutPolicy.DialogHeight(XamlRoot.Size.Height) - 28;
            largeView.Visibility = Visibility.Visible;
            mapsView.Visibility = Visibility.Collapsed;
            var imageTitle = CreateDraggableDialogTitle($"{map.Name} · {imageLabel}");
            imageTitle.MinWidth = Math.Min(imageTitle.MinWidth, dialogWidth);
            dialog.Title = imageTitle;
            dialog.PrimaryButtonText = dialog.SecondaryButtonText = string.Empty;
            dialog.CloseButtonText = Strings["MapPreviewBack"];
            largeView.ChangeView(0, 0, 1, true);
            largeView.Focus(FocusState.Programmatic);
        }
        openAutomap.Click += (_, _) => OpenImage(openAutomap, preview.Source, Strings["MapPreview"], automapBrush);
        openStart.Click += (_, _) => OpenImage(openStart, startImage.Source, Strings["MapStartView"], startTile.Background);
        dialog.Closing += (_, args) =>
        {
            if (imageOpener is not { } opener || _loadCancellation.IsCancellationRequested) return;
            args.Cancel = true;
            imageOpener = null;
            largeView.ChangeView(0, 0, 1, true);
            largeView.Visibility = Visibility.Collapsed;
            largeImage.Source = null;
            mapsView.Visibility = Visibility.Visible;
            dialog.Title = mapsTitle;
            dialog.PrimaryButtonText = Strings["LaunchSelectedMap"];
            dialog.SecondaryButtonText = secondary;
            dialog.CloseButtonText = Strings["Close"];
            var offset = mapsOffset;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (imageOpener is not null) return;
                opener.Focus(FocusState.Programmatic);
                mapsView.ChangeView(null, offset, null, true);
            });
        };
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

    private Button CreateMapImageButton(string name, string label)
    {
        var resources = Application.Current.Resources;
        var button = new Button
        {
            Name = name, Visibility = Visibility.Collapsed, Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Right, VerticalContentAlignment = VerticalAlignment.Bottom,
            Padding = new Thickness(8), BorderThickness = new Thickness(0), UseSystemFocusVisuals = true,
            Content = new Border
            {
                Padding = new Thickness(7), CornerRadius = new CornerRadius(4),
                Background = (Brush)resources["DoomSurfaceElevatedBrush"],
                Child = new FontIcon { Glyph = "\uE740", FontSize = 14 },
            },
        };
        button.Resources["ButtonBackgroundPointerOver"] = resources["DoomControlAccentLowBrush"];
        button.Resources["ButtonBackgroundPressed"] = resources["DoomControlAccentLowBrush"];
        var description = _app.Localization.Format("MapPreviewEnlarge", label);
        ToolTipService.SetToolTip(button, description);
        AutomationProperties.SetName(button, description);
        return button;
    }

    private static Grid MapTwoColumns(FrameworkElement left, FrameworkElement right)
    {
        var grid = new Grid { ColumnSpacing = 12, Children = { left, right } };
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(right, 1);
        return grid;
    }

    private TextBlock MapHeading(string key) => new()
    {
        Text = Strings[key], FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
    };

    private static TextBlock MapTileNote(string text) => new()
    {
        Text = text, FontSize = 12, Opacity = .8, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center,
        Margin = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false,
    };

    private void SetMapMetrics(StackPanel section, string heading, params (string Label, int? Count)[] metrics)
    {
        section.Children.Clear();
        section.Spacing = 4;
        section.Children.Add(MapHeading(heading));
        var rows = new Grid { ColumnSpacing = 8, RowSpacing = 3 };
        rows.ColumnDefinitions.Add(new ColumnDefinition());
        rows.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var index = 0; index < metrics.Length; index++)
        {
            var metric = metrics[index];
            var label = new TextBlock { Text = Strings[metric.Label], FontSize = 12, Opacity = .8, TextWrapping = TextWrapping.Wrap };
            var value = new TextBlock { Text = metric.Count?.ToString("N0") ?? "—", FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextAlignment = TextAlignment.Right };
            rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetColumn(value, 1);
            Grid.SetRow(label, index);
            Grid.SetRow(value, index);
            rows.Children.Add(label);
            rows.Children.Add(value);
        }
        section.Children.Add(rows);
    }
}
