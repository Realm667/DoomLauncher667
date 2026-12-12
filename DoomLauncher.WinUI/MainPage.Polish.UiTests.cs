using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using DoomLauncher.WinUI.ViewModels;
using Microsoft.Data.Sqlite;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.UI;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async Task RunPolishUiChecksAsync(string root, Action<bool,string> check, Func<Task> layout)
    {
        var window = _app.MainWindow!;
        var originalSize = window.AppWindow.Size;
        var originalPosition = window.AppWindow.Position;
        var screenshots = Path.Combine(root,"visual-qa"); Directory.CreateDirectory(screenshots);
        var selection = ViewModel.CatalogItems.First(item => item.Category == "Mod").GameFileId;
        ShellNavigation.SelectedItem=ShellNavigation.MenuItems.OfType<NavigationViewItem>().First(item=>item.Tag?.ToString()=="Library");
        ViewModel.SetSection(LibrarySection.Library); ViewModel.Filter(""); ViewModel.SelectGame(selection); SyncSelection();
        var originalGame = await _app.NativeLibraryService.LoadGameAsync(selection);
        var originalSettings = await _app.NativeLibraryService.LoadSettingsAsync();
        try
        {
            var fresh = new MainViewModel(_app.LibraryCatalog,_app.LaunchOptionsCatalog,_app.LaunchService,
                _app.NativeLibraryService,_app.IdGamesService,_app.UserLibraryStateStore,_app.Localization,_app.LibraryFeatures);
            check(fresh.TotalEntriesValue == "…" && fresh.TotalMapsValue == "…" && !fresh.IsEmpty,
                "Initial loading never presents a zero-count or empty-library state");
            check(ThemeManager.Appearance.BodyFont.Source.Length > 0
                && ((Style)Application.Current.Resources["MetaTextStyle"]).Setters.OfType<Setter>().Any(s => Equals(s.Value,13d)),
                "Body and metadata typography use readable normal-weight native text");
            await VerifyTitleArtworkAsync(root, screenshots, selection, check, layout);

            var definitions = await _app.NativeLibraryService.LoadLauncherDefinitionsAsync();
            var port = definitions.SourcePorts.First(); var iwad = definitions.Iwads.First();
            await _app.NativeLibraryService.UpdateSettingsAsync(originalSettings with { DefaultSourcePortId=port.SourcePortId, DefaultIwadId=iwad.IwadId });
            await _app.NativeLibraryService.UpdateGameAsync(originalGame with { SourcePortId=null, IwadId=null });
            await ViewModel.RefreshAsync(); ViewModel.SelectGame(selection); await layout();
            check(ViewModel.SelectedGame.SourcePort.Contains(port.Name) && ViewModel.SelectedGame.SourcePort.Contains("Default")
                && ViewModel.SelectedGame.Iwad.Contains("Default") && !ViewModel.SelectedGame.NeedsSourcePort && !ViewModel.SelectedGame.NeedsIwad,
                "Automatic launch choices display their effective defaults without a missing-definition warning");
            var sourcePortValue = (TextBlock)LibraryDetailsPane.FindName("SourcePortValue");
            check(sourcePortValue.Inlines.OfType<Microsoft.UI.Xaml.Documents.Run>().Last() is { Text: " · Default", Foreground: SolidColorBrush }
                && ViewModel.SelectedGame.SourcePortDisplayName == port.Name,
                "The default source-port suffix is rendered as a separate inline");

            var footer = (Border)LibraryDetailsPane.FindName("LaunchFooter");
            var launchRow = (Grid)LibraryDetailsPane.FindName("PrimaryLaunchRow");
            var splitGroup = (Grid)LibraryDetailsPane.FindName("PlaySplitGroup");
            var detailsScroll = (ScrollViewer)LibraryDetailsPane.FindName("DetailsScroll");
            var play = (Button)LibraryDetailsPane.FindName("PrimaryPlayButton");
            var addMod = (Button)LibraryDetailsPane.FindName("FooterAddModButton");
            var launchOptions = (DropDownButton)LibraryDetailsPane.FindName("FooterLaunchOptionsButton");
            var tools = (DropDownButton)LibraryDetailsPane.FindName("FooterToolsButton");
            await layout();
            var footerY = footer.TransformToVisual(LibraryDetailsPane).TransformPoint(new Windows.Foundation.Point()).Y;
            detailsScroll.ChangeView(null,10000,null,true); await layout();
            var footerPosition = footer.TransformToVisual(LibraryDetailsPane).TransformPoint(new Windows.Foundation.Point()).Y;
            var onePixel = 1 / XamlRoot.RasterizationScale + 0.001;
            check(Grid.GetRow(footer) == 1 && Math.Abs(footerPosition - footerY) <= onePixel,
                $"The launch footer stays fixed while details scroll ({footerY:F2} → {footerPosition:F2} DIP)");
            check(footer.Background is SolidColorBrush footerBrush && footerBrush.Color == BrushColor("DoomInsetCardBrush")
                && footerBrush.Color != BrushColor("DoomSurfaceElevatedBrush"),
                "The fixed launch footer is visually separated by its own themed surface");
            check(play.ActualHeight >= 44 - onePixel
                && Math.Abs(play.ActualHeight - addMod.ActualHeight) <= onePixel
                && Math.Abs(play.ActualHeight - launchOptions.ActualHeight) <= onePixel
                && Math.Abs(play.ActualHeight - tools.ActualHeight) <= onePixel,
                "Play, Add mod, Launch Options and Tools have equal height");
            var addModLeft = addMod.TransformToVisual(splitGroup).TransformPoint(default).X;
            check(addMod.Content is FontIcon { Glyph: "\uE710" } && addMod.IsEnabled
                && Equals(ToolTipService.GetToolTip(addMod), Strings["AddMod"])
                && Math.Abs(addModLeft - play.ActualWidth) <= onePixel
                && Math.Abs(play.ActualWidth - splitGroup.ActualWidth * 0.75) <= onePixel
                && Math.Abs(addMod.ActualWidth - splitGroup.ActualWidth * 0.25) <= onePixel
                && Grid.GetColumn(launchOptions) == 1 && Grid.GetColumn(tools) == 2,
                "Play and the Add mod plus share one control in a 3:1 ratio with a localized tooltip");
            bool ShowsIconAndChevron(DropDownButton button)
            {
                if (button.Content is not FontIcon glyph || FindDescendant<FrameworkElement>(button, "ChevronIcon") is not { } chevron)
                    return false;
                var glyphLeft = glyph.TransformToVisual(button).TransformPoint(default).X;
                var chevronLeft = chevron.TransformToVisual(button).TransformPoint(default).X;
                return glyph.ActualWidth >= glyph.FontSize - onePixel && glyphLeft >= button.Padding.Left - onePixel
                    && glyphLeft + glyph.ActualWidth <= chevronLeft + onePixel
                    && chevron.ActualWidth >= 12 - onePixel
                    && button.ActualWidth - chevronLeft - chevron.ActualWidth >= button.Padding.Right - onePixel;
            }
            check(ShowsIconAndChevron(launchOptions) && ShowsIconAndChevron(tools),
                "Both sidebar dropdowns fit the complete glyph and chevron inside their padding");
            await CapturePolishAsync(Path.Combine(screenshots, "sidebar-launch-footer.png"), 1, footer);
            var addOn = ViewModel.CatalogItems.First(item => item.Category == "Mod" && item.GameFileId != selection);
            ViewModel.SetModLoadOrder(selection, [selection, addOn.GameFileId]);
            try
            {
                var (modDialog, modOrder) = CreateModLoadOrderDialog(ViewModel.SelectedGame);
                await layout();
                check(Equals(ToolTipService.GetToolTip(addMod), _app.Localization.Format("AddModCount", 1))
                    && modOrder.SequenceEqual(new[] { selection, addOn.GameFileId })
                    && modDialog.PrimaryButtonText == Strings["Apply"],
                    "Add mod shows the active count and reopens the existing order with Apply");
            }
            finally { ViewModel.SetModLoadOrder(selection, [selection]); }
            tools.Flyout.ShowAt(tools);
            await layout();
            var toolsItems = ((MenuFlyout)tools.Flyout).Items;
            var toolLabels = toolsItems.Select(item => (item as MenuFlyoutItem)?.Text);
            check(ToolTipService.GetToolTip(tools)?.ToString() == Strings["EntryTools"]
                && toolLabels.SequenceEqual(new[] { Strings["EditEntry"], Strings["UpdateMod"], Strings["RescrapeIdGames"],
                    Strings["MetadataHistory"], null, ViewModel.MapsActionText, Strings["MapCaptureAction"], null, Strings["SaveGames"] })
                && toolsItems[4] is MenuFlyoutSeparator && toolsItems[7] is MenuFlyoutSeparator,
                "The Tools menu groups entry and metadata, maps, and saves");
            check(launchOptions.Padding.Right >= 10 && tools.Padding.Right >= 10,
                "Both sidebar dropdown chevrons have an inset from the right edge");
            var toolsClosed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnToolsClosed(object? sender, object args) => toolsClosed.TrySetResult();
            tools.Flyout.Closed += OnToolsClosed;
            tools.Flyout.Hide();
            await toolsClosed.Task.WaitAsync(TimeSpan.FromSeconds(2));
            tools.Flyout.Closed -= OnToolsClosed;
            await layout();
            check(play.Focus(FocusState.Keyboard) && play.UseSystemFocusVisuals,
                "The primary action accepts keyboard focus and exposes a system focus outline");
            check(LibraryDetailsPane.FindName("PrimaryPlayLabel") is TextBlock { Foreground: SolidColorBrush playText }
                && playText.Color == Microsoft.UI.Colors.White, "The rendered Play button label is white");
            detailsScroll.ChangeView(null,0,null,true);
            ShowFeedback("Fixture", "Saved successfully"); await layout();
            check(FeedbackBar.IsOpen && _activeThemedDialog is null
                && VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).All(popup =>
                    popup.Child is not ContentDialog && FindDescendant<ContentDialog>(popup) is null)
                && ViewModel.SelectedGame.GameFileId == selection,
                "Routine completion feedback does not open a modal or change selection");
            var mapProgress = _app.Localization.Format("MapCaptureProgress", 36, 36);
            ShowMapPreviewFeedback($"The Ultimate Doom · {mapProgress}", complete: true);
            await layout();
            check(FeedbackBar.IsOpen && FeedbackBar.Severity == InfoBarSeverity.Informational
                && Descendants(FeedbackBar).OfType<FontIcon>().Any(icon => icon.Glyph == "\uE73E"
                    && icon.Foreground is SolidColorBrush brush && brush.Color == BrushColor("DoomControlAccentBrush")),
                "Completed map previews show a rendered checkmark in the launcher accent");
            await CapturePolishAsync(Path.Combine(screenshots, "map-previews-complete.png"), 1, FeedbackBar);
            ShowMapPreviewFeedback(_app.Localization.Format("MapCaptureProgress", 12, 36), complete: false);
            check(FeedbackBar.Severity == InfoBarSeverity.Informational && FeedbackBar.IconSource is null,
                "Incomplete map capture clears the success checkmark");
            FeedbackBar.IsOpen=false;
            var membershipBefore = await ViewModel.LoadSelectedCollectionsAsync();
            var collectionDialogTask = ShowManageCollectionsDialogAsync();
            for (var attempt = 0; attempt < 80 && _activeThemedDialog is null && !collectionDialogTask.IsCompleted; attempt++) await Task.Delay(25);
            var collectionDialog = _activeThemedDialog!;
            var collectionFilter = FindDescendant<TextBox>(collectionDialog, "CollectionNameFilter")!;
            const string newCollection = "Collection from empty search fixture";
            collectionFilter.Text = newCollection;
            await layout();
            check(collectionDialog.PrimaryButtonText == Strings["CreateAndAddCollection"], "A collection search without matches offers Create and add");
            ((IInvokeProvider)new ButtonAutomationPeer(FindDescendant<Button>(collectionDialog, "PrimaryButton")!).GetPattern(PatternInterface.Invoke)).Invoke();
            await collectionDialogTask.WaitAsync(TimeSpan.FromSeconds(10));
            var membershipAfter = await ViewModel.LoadSelectedCollectionsAsync();
            check(membershipAfter.Collections.Any(collection => collection.Name == newCollection && membershipAfter.SelectedTagIds.Contains(collection.TagId))
                && membershipBefore.SelectedTagIds.All(membershipAfter.SelectedTagIds.Contains) && ViewModel.SelectedGame.GameFileId == selection,
                "Creating the suggested collection assigns the current mod and preserves checked collections");
            var libraryTools = (MenuFlyout)LibraryToolsButton.Flyout;
            libraryTools.ShowAt(LibraryToolsButton);
            await layout();
            var urlMenuItem = LibraryImportMenu.Items.OfType<MenuFlyoutItem>().Last();
            check(libraryTools.Items.Contains(LibraryImportMenu) && LibraryImportMenu.Items.Count == 2
                && libraryTools.Items.Contains(LibraryPackageMenu) && LibraryPackageMenu.Items.Count == 2
                && libraryTools.Items.Contains(ScanModsMenuItem)
                && KeyboardAccelerators.Any(shortcut => shortcut.Key == Windows.System.VirtualKey.F5),
                "Library Tools groups file and URL imports, package operations and Scan Mods");
            check(libraryTools.Items.Count(item => item is MenuFlyoutSeparator) == 1
                && FindDescendant<FrameworkElement>(ScanModsMenuItem, "IconRoot") is { } menuIcon
                && menuIcon.TransformToVisual(ScanModsMenuItem).TransformPoint(default).X < 24,
                "Library Tools uses one group divider and a compact left icon inset");
            libraryTools.Hide();
            await layout();
            ImportUrlButton_Click(urlMenuItem, new RoutedEventArgs());
            for (var attempt = 0; attempt < 80 && _activeThemedDialog is null; attempt++) await Task.Delay(25);
            var urlDialog = _activeThemedDialog!;
            check(FindDescendant<TextBox>(urlDialog, "ArchiveUrlInput") is not null, "The URL action opens an archive address dialog");
            var urlDialogClosed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            urlDialog.Closed += (_, _) => urlDialogClosed.TrySetResult();
            urlDialog.Hide();
            await urlDialogClosed.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await layout();
            ViewModel.SetSortOrder(LibrarySortOrder.Author);UpdateSortHeaders();await layout();
            check(SortOrderBox.SelectedItem is ComboBoxItem { Tag: "Author" },"Header and sort dropdown always select the same current field");
            ViewModel.SetSortOrder(LibrarySortOrder.Title);UpdateSortHeaders();
            var wasList = _showList;
            if (!wasList) ViewModeButton_Click(this, new RoutedEventArgs());
            try { await VerifyLibraryTableAppearanceAsync(screenshots, check, layout); }
            finally { if (!wasList) ViewModeButton_Click(this, new RoutedEventArgs()); }
            if (wasList) ViewModeButton_Click(this, new RoutedEventArgs());
            try
            {
                var item = (LibraryItem)GameGrid.Items[0];
                GameGrid.ScrollIntoView(item);
                await layout();
                CheckModTile((FrameworkElement)GameGrid.ContainerFromItem(item), item, check, "Library");
                await CapturePolishAsync(Path.Combine(screenshots, "library-mod-tiles.png"), 1);
            }
            finally { if (wasList) ViewModeButton_Click(this, new RoutedEventArgs()); }
            ViewModel.Filter("__no_matching_fixture_title__"); await layout();
            check(ViewModel.IsEmpty && ViewModel.EmptyStateMessage==Strings["FilterNoMatches"],
                "Filtered-empty results are distinct from loading, failure and an empty library");
            EmptyStateAction_Click(this,new RoutedEventArgs()); await layout();
            check(ViewModel.Games.Count>0 && ViewModel.NavigationSearchText.Length==0,
                "The empty-state action restores visible entries without importing or deleting data");

            var themes = ThemeManager.GetAvailableThemes();
            var retroThemes = new Dictionary<string, (string Name, string Font, Color Background)>
            {
                ["windows-3.11"] = ("Windows 3.11", "Microsoft Sans Serif", Color.FromArgb(255, 255, 255, 255)),
                ["ms-dos"] = ("MS-DOS 6.22", "PxPlus IBM VGA 9x16", Color.FromArgb(255, 0, 0, 0)),
                ["masters-of-doom"] = ("Masters of Doom", "PxPlus IBM VGA 9x16", Color.FromArgb(255, 0, 0, 170)),
            };
            check(themes.Count >= 9 && retroThemes.All(expected =>
                themes.Any(theme => theme.Id == expected.Key && theme.Name == expected.Value.Name)),
                "The theme selector discovers all three bundled retro themes");
            foreach (var theme in themes)
            {
                ThemeManager.Apply(this,theme.Id); await layout();
                var background=BrushColor("DoomPageBackgroundBrush"); var surface=BrushColor("DoomSurfaceBrush");
                var primaryContrast = Contrast(BrushColor("TextFillColorPrimaryBrush"), background);
                var secondaryContrast = Contrast(BrushColor("TextFillColorSecondaryBrush"), surface);
                check(primaryContrast >= 4.49 && secondaryContrast >= 4.49,
                    $"Primary/secondary text contrast checked: {theme.Name} ({primaryContrast:F2}/{secondaryContrast:F2})");
                check(Contrast(BrushColor("FocusVisualPrimaryBrush"),background)>=4.49,
                    "Keyboard focus remains visible: "+theme.Name);
                check(HasSharedCardSurface(SidebarStatistics) && LibraryToolsButton.BorderThickness == new Thickness(0),
                    $"Cards and dropdown buttons have no outline in {theme.Name}");
                check(AchievementBadge.Background is SolidColorBrush badgeFill && badgeFill.Color == BrushColor("DoomControlAccentBrush")
                    && AchievementBadge.Foreground is SolidColorBrush badgeText && Contrast(badgeText.Color, badgeFill.Color) >= 4.49,
                    "Achievement count follows the active launcher accent and keeps readable text: " + theme.Name);
                if (retroThemes.TryGetValue(theme.Id, out var retro))
                {
                    check(background == retro.Background
                        && ShellNavigation.FontFamily.Source.Contains(retro.Font, StringComparison.Ordinal)
                        && PageHeading.Children.OfType<TextBlock>().First().FontFamily.Source.Contains(retro.Font, StringComparison.Ordinal)
                        && SidebarStatistics.CornerRadius.TopLeft == 0,
                        "Retro palette, typography and square cards update in place: " + theme.Name);
                }
                if (theme.Id is "Dark" or "Light" || retroThemes.ContainsKey(theme.Id))
                    await CapturePolishAsync(Path.Combine(screenshots,"theme-"+theme.Id+".png"),1);
                if (theme.Id == "Dark")
                {
                    var values = SidebarStatisticsTable.Children.OfType<TextBlock>()
                        .Where(value => Grid.GetColumn(value) == 1).OrderBy(value => Grid.GetRow(value)).ToArray();
                    var rightEdges = values.Select(value => value.TransformToVisual(SidebarStatisticsTable)
                        .TransformPoint(new Windows.Foundation.Point(value.ActualWidth, 0)).X).ToArray();
                    var rules = SidebarStatisticsTable.Children.OfType<Border>().Count(rule => Grid.GetColumnSpan(rule) == 2 && rule.ActualWidth > 0);
                    check(SidebarStatistics.Visibility == Visibility.Visible && values.Length == 6 && rules == 5,
                        $"Sidebar statistics render a compact six-row table with row separators ({SidebarStatistics.Visibility}, {values.Length} values, {rules} rules)");
                    check(values.All(value => value.TextAlignment == TextAlignment.Right && value.ActualWidth > 0 && value.Text.Length > 0)
                        && rightEdges.Max() - rightEdges.Min() < 1,
                        $"Sidebar statistics values share one right edge ({string.Join(", ", rightEdges.Select(edge => edge.ToString("0.00")))})");
                }
            }
            ThemeManager.Apply(this,"Dark");
            await layout();
            check(ShellNavigation.FontFamily.Source.Contains("Segoe UI", StringComparison.Ordinal)
                && SidebarStatistics.CornerRadius.TopLeft == 10,
                "Returning to a modern theme restores the typeface and rounded cards");
            // Release the fixed inline workflow surface before exercising real
            // window resizing and the responsive/compact layouts below.
            Width=double.NaN;Height=double.NaN;await layout();
            var mapInput=Path.Combine(root,"UIInputs","dialog-map.zip");
            using(var archive=System.IO.Compression.ZipFile.Open(mapInput,System.IO.Compression.ZipArchiveMode.Create))
            using(var writer=new BinaryWriter(archive.CreateEntry("dialog.wad").Open()))
            {
                var text=System.Text.Encoding.ASCII.GetBytes("namespace=\"zdoom\"; vertex{x=0;y=0;} vertex{x=128;y=128;} linedef{v1=0;v2=1;} sector{special=9;}");
                writer.Write(System.Text.Encoding.ASCII.GetBytes("PWAD"));writer.Write(6);writer.Write(12+2*text.Length);writer.Write(text);writer.Write(text);
                foreach(var lump in new[] { ("MAP01",12,0),("TEXTMAP",12,text.Length),("ENDMAP",12+text.Length,0),
                    ("MAP02",12+text.Length,0),("TEXTMAP",12+text.Length,text.Length),("ENDMAP",12+2*text.Length,0) })
                { writer.Write(lump.Item2);writer.Write(lump.Item3);writer.Write(System.Text.Encoding.ASCII.GetBytes(lump.Item1.PadRight(8,'\0'))); }
            }
            var mapEntry=await _app.NativeLibraryService.ImportAsync(mapInput);await ViewModel.RefreshAsync();
            var titleImage = Path.Combine(root, "map-fixture-title.png");
            var screenshot = Path.Combine(root, "map-fixture-screenshot.png");
            WriteArtwork(titleImage, 320, 200);
            WriteArtwork(screenshot, 640, 200);
            await _app.NativeLibraryService.SetTitleArtworkAsync(mapEntry.GameFileId, titleImage);
            await _app.NativeLibraryService.AddScreenshotsAsync(mapEntry.GameFileId, [screenshot]);
            await ViewModel.RefreshAsync();
            var mapPreviewDirectory = _app.LaunchService.GetMapPreviewDirectory(mapEntry.GameFileId, mapEntry.DestinationPath);
            Directory.CreateDirectory(mapPreviewDirectory);
            var previewPath = MapPreviewCapture.ImagePath(mapPreviewDirectory, "MAP01")!;
            using (var sample = new System.Drawing.Bitmap(96, 40))
            {
                using var graphics = System.Drawing.Graphics.FromImage(sample);
                graphics.Clear(System.Drawing.Color.DarkSlateBlue);
                graphics.FillRectangle(System.Drawing.Brushes.CadetBlue, 20, 0, 56, 40);
                sample.Save(previewPath, System.Drawing.Imaging.ImageFormat.Jpeg);
                sample.Save(Path.Combine(mapPreviewDirectory, "automap.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            ViewModel.SelectGame(ViewModel.CatalogItems.First(item => item.GameFileId != mapEntry.GameFileId).GameFileId);
            ViewModel.SelectGame(mapEntry.GameFileId);
            var gallery = ViewModel.SelectedGame;
            for (var attempt = 0; attempt < 80 && gallery.ImageCounter != "1 / 3"; attempt++) await Task.Delay(25);
            check(gallery.CurrentImageIsTitle && gallery.ImageCounter == "1 / 3", "The sidebar starts with the title picture and counts only photos");
            gallery.ShowNextImage();
            var galleryButton = (Button)LibraryDetailsPane.FindName("SidebarScreenshotButton");
            await layout();
            check(gallery.CanDeleteCurrentScreenshot && gallery.CurrentImage.UriSource == new Uri(gallery.ScreenshotPaths[0])
                && galleryButton.ContextFlyout is MenuFlyout && gallery.ImageCounter == "2 / 3", "Ingame screenshots follow the title and retain their menu");
            gallery.ShowNextImage();
            await layout();
            check(gallery.CurrentImageIsMapPreview && gallery.CurrentImage.UriSource == new Uri(previewPath)
                && galleryButton.Visibility == Visibility.Visible && galleryButton.ContextFlyout is MenuFlyout && gallery.ImageCounter == "3 / 3",
                "Saved player views follow ingame screenshots and expose the screenshot delete menu");
            gallery.ShowNextImage();
            check(gallery.CurrentImageIsTitle && gallery.ImageCounter == "1 / 3", "The gallery returns to the title without showing the automap");

            async Task<ContentDialog> WaitForPackageDialogAsync(string titleKey)
            {
                for (var attempt = 0; attempt < 80; attempt++)
                {
                    if (_activeThemedDialog is { Title: Grid header } dialog
                        && header.Children.OfType<Border>().Any(border => border.Child is TextBlock text && text.Text == Strings[titleKey]))
                    {
                        await layout();
                        return dialog;
                    }
                    await Task.Delay(25);
                }
                throw new InvalidOperationException("Package dialog did not open: " + titleKey);
            }

            ExportBundleButton_Click(this, new RoutedEventArgs());
            var exportSelection = await WaitForPackageDialogAsync("ExportPackageSelection");
            ((IInvokeProvider)new ButtonAutomationPeer(FindDescendant<Button>(exportSelection, "PrimaryButton")!).GetPattern(PatternInterface.Invoke)).Invoke();
            var exportOptions = await WaitForPackageDialogAsync("ExportPackageContents");
            var exportPreviews = FindDescendant<CheckBox>(exportOptions, "ExportMapPreviews");
            var exportScreenshots = VisualDescendants<CheckBox>(exportOptions).Single(box => Equals(box.Content, Strings["ExportScreenshots"]));
            check(exportPreviews is { IsChecked: true, IsEnabled: true }
                && Equals(exportPreviews.Content, Strings["PackageMapPreviews"]),
                "Package export shows a separate, localized checkbox for generated map previews");
            await CapturePolishAsync(Path.Combine(screenshots, "package-map-preview-export.png"), 1, exportOptions);
            exportPreviews!.IsChecked = false;
            check(exportScreenshots.IsChecked == true, "Turning off generated previews keeps regular screenshot export selected");
            exportOptions.Hide();
            await layout();

            var previewPackage = Path.Combine(root, "map-previews.dl667pack");
            await ViewModel.ExportPortableBundleAsync([mapEntry.GameFileId], previewPackage,
                includeGeneralMetadata: false, includePersonalMetadata: false, includeScreenshots: false,
                includeTitleArtwork: false, includeCollections: false, includeMapPreviews: true);
            var packageImport = ImportBundleFromPathAsync(previewPackage);
            var importOptions = await WaitForPackageDialogAsync("ImportPackageOptions");
            var importPreviews = FindDescendant<CheckBox>(importOptions, "ImportMapPreviews");
            var importScreenshots = VisualDescendants<CheckBox>(importOptions).Single(box => Equals(box.Content, Strings["ImportScreenshots"]));
            check(importPreviews is { IsChecked: true, IsEnabled: true } && !importScreenshots.IsEnabled,
                "Package import offers the previews in the package independently of regular screenshots");
            check(importPreviews is not null && UsesSecondaryAccent(importPreviews),
                "Checked package import options use the theme's secondary accent");
            importOptions.Hide();
            await packageImport;
            var conflicts = new ImportConflictBatch();
            var firstConflict = AskImportConflictResolutionAsync("first.zip", conflicts);
            var conflictDialog = await WaitForPackageDialogAsync("ImportFileConflictTitle");
            check(Equals(conflictDialog.CloseButtonText, Strings["Skip"]) &&
                  Equals(conflictDialog.SecondaryButtonText, Strings["SkipAll"]),
                "Batch file conflicts offer separate Skip and Skip all actions");
            ((IInvokeProvider)new ButtonAutomationPeer(FindDescendant<Button>(conflictDialog, "SecondaryButton")!)
                .GetPattern(PatternInterface.Invoke)).Invoke();
            check(await firstConflict == ImportFileConflictResolution.Skip &&
                  await AskImportConflictResolutionAsync("second.zip", conflicts).WaitAsync(TimeSpan.FromSeconds(2)) == ImportFileConflictResolution.Skip,
                "Skip all skips the current conflict and subsequent conflicts in the same import");
            var nextBatch = new ImportConflictBatch();
            var nextConflict = AskImportConflictResolutionAsync("next-batch.zip", nextBatch);
            (await WaitForPackageDialogAsync("ImportFileConflictTitle")).Hide();
            check(await nextConflict == ImportFileConflictResolution.Skip && nextBatch.Remaining is null,
                "A new import asks again and ordinary Skip only applies to one conflict");
            check(!await OfferMapPreviewsAsync([mapEntry.GameFileId], importedPreviewCounts:
                    new Dictionary<int, int> { [mapEntry.GameFileId] = gallery.MapCount }),
                "A package with previews for every map does not offer a second capture");

            var uzdoomDirectory = Path.Combine(root, "fixture-uzdoom");
            await _app.NativeLibraryService.SaveSourcePortAsync(new(null, "Map preview fixture", uzdoomDirectory, "uzdoom.exe", ".wad,.pk3", "-file", ""));
            var missing = OfferMapPreviewsAsync([mapEntry.GameFileId]);
            for (var attempt = 0; attempt < 80 && _activeThemedDialog?.Title?.ToString() != Strings["MapCaptureAction"] && !missing.IsCompleted; attempt++)
                await Task.Delay(25);
            var missingDialog = _activeThemedDialog;
            check(missingDialog?.PrimaryButtonText == Strings["LauncherDefinitions"]
                && missingDialog.Content is TextBlock missingText && missingText.Text == Strings["MapCaptureMissingUZDoom"],
                "A missing UZDoom executable opens a localized Setup fallback while stored previews remain visible");
            missingDialog!.Hide(); await missing;
            Directory.CreateDirectory(uzdoomDirectory);
            await File.WriteAllBytesAsync(Path.Combine(uzdoomDirectory, "uzdoom.exe"), [0]);
            var offer = OfferMapPreviewsAsync([mapEntry.GameFileId]);
            for (var attempt = 0; attempt < 80 && _activeThemedDialog?.Title?.ToString() != Strings["MapCaptureAction"] && !offer.IsCompleted; attempt++)
                await Task.Delay(25);
            var mapOffer = _activeThemedDialog;
            check(mapOffer?.PrimaryButtonText == Strings["MapCaptureAction"] && mapOffer.CloseButtonText == Strings["MapCaptureLater"],
                "A newly imported mod with maps offers optional background preview capture");
            mapOffer!.Hide(); await offer;
            File.Delete(Path.Combine(uzdoomDirectory, "uzdoom.exe"));
            var placeholderSettings = await _app.NativeLibraryService.LoadSettingsAsync();
            var expectedPlaceholder = new Uri(SqliteLibraryCatalog.ResolvePlaceholderArtwork(
                root, gallery.Iwad, gallery.Title, placeholderSettings.PlaceholderArtworkStyle));
            foreach(var width in new[] { 800,1440 })
            {
                var factor=XamlRoot.RasterizationScale;
                window.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(width*factor),(int)(720*factor)));
                await layout();ApplyResponsiveLayout();ViewModel.SelectGame(mapEntry.GameFileId);
                var showing=ShowMapsAsync();
                for(var attempt=0;attempt<200 && (_activeThemedDialog?.PrimaryButtonText!=Strings["LaunchSelectedMap"]) && !showing.IsCompleted;attempt++)
                    await Task.Delay(50);
                if(showing.IsFaulted) await showing;
                var mapDialog=_activeThemedDialog;
                check(mapDialog is not null && mapDialog.PrimaryButtonText==Strings["LaunchSelectedMap"],"Native Maps dialog opens without launching a game");
                await layout();
                check(mapDialog!.ActualWidth<=XamlRoot.Size.Width && mapDialog.ActualHeight<=XamlRoot.Size.Height,
                    "Map dialog stays inside the viewport at "+width);
                var mapContent = (DependencyObject)mapDialog.Content;
                var automap = FindDescendant<Image>(mapContent, "AutomapPreview")!;
                var start = FindDescendant<ArtworkViewport>(mapContent, "PlayerStartPreview")!;
                var automapTile = FindDescendant<Grid>(mapContent, "AutomapTile")!;
                var startTile = FindDescendant<Grid>(mapContent, "PlayerStartTile")!;
                var information = FindDescendant<TextBlock>(mapContent, "MapCountsInformation")!;
                var mapTitle = FindDescendant<TextBlock>(mapContent, "MapTitle")!;
                for (var attempt = 0; attempt < 80 && (automap.Source is null || start.Source is not BitmapImage { PixelWidth: > 0 }); attempt++)
                    await Task.Delay(25);
                check(start.Source is BitmapImage { PixelWidth: 96 }, "Maps loads the saved player start preview for the selected map");
                await layout();
                await CapturePolishAsync(Path.Combine(screenshots,"maps-preview-pair-"+width+".png"),1,mapDialog);
                var photo = (Image)start.Children[0];
                var photoCenter = photo.TransformToVisual(start).TransformPoint(default).X + photo.ActualWidth / 2;
                var mapPixel = 1 / start.XamlRoot.RasterizationScale + 0.001;
                check(Grid.GetColumn(automapTile) == 0 && Grid.GetColumn(startTile) == 1
                    && Math.Abs(automapTile.ActualWidth - startTile.ActualWidth) <= mapPixel
                    && Math.Abs(automapTile.ActualHeight - startTile.ActualHeight) <= mapPixel
                    && Math.Abs(startTile.ActualWidth * 9 / 16 - startTile.ActualHeight) <= mapPixel,
                    $"Maps places equal 16:9 tiles side by side at {width} ({automapTile.ActualWidth:F2}×{automapTile.ActualHeight:F2}, {startTile.ActualWidth:F2}×{startTile.ActualHeight:F2} DIP)");
                check(automap.Stretch == Stretch.Uniform && photo.ActualWidth > start.ActualWidth
                    && Math.Abs(photoCenter - start.ActualWidth / 2) <= mapPixel
                    && automapTile.Background is SolidColorBrush fill && fill.Color == Windows.UI.Color.FromArgb(255, 22, 24, 26),
                    $"Maps fits the automap and centers the cropped player view at {width} (image {photo.ActualWidth:F2} DIP, center {photoCenter:F2} of {start.ActualWidth:F2} DIP)");
                check(information.Parent is Border informationCard && Grid.GetColumn(informationCard) == 1
                    && FindDescendant<StackPanel>(mapContent, "MapGeometryMetrics")?.Children.OfType<Grid>().Single().RowDefinitions.Count == 3,
                    "Maps renders the statistics as rows and places the information in the right column at " + width);
                check(automap.Source is Microsoft.UI.Xaml.Media.Imaging.BitmapImage { PixelWidth: > 0 } && mapTitle.Text.StartsWith("MAP01")
                    && FindDescendant<CheckBox>(mapContent) is null
                    && FindDescendant<StackPanel>(mapContent, "MapGeometryMetrics") is not null
                    && FindDescendant<StackPanel>(mapContent, "MapObjectMetrics") is not null,
                    "Maps shows its organized metrics and renders the initial automap without a checkbox at " + width);
                var mapList = FindDescendant<ListView>(mapContent, "MapList")!;
                var selectionBeforePreview = mapList.SelectedItem;
                var tileWidth = automapTile.ActualWidth;
                foreach (var (buttonName, image, screenshotName) in new (string, ImageSource?, string)[]
                {
                    ("OpenAutomapImage", automap.Source, "automap"),
                    ("OpenPlayerStartImage", start.Source, "player-start"),
                })
                {
                    var opener = FindDescendant<Button>(mapContent, buttonName)!;
                    check(opener.Visibility == Visibility.Visible && opener.IsTabStop, $"The {screenshotName} tile is keyboard actionable at {width}");
                    ((IInvokeProvider)new ButtonAutomationPeer(opener).GetPattern(PatternInterface.Invoke)).Invoke();
                    await layout();
                    var fullView = FindDescendant<ScrollViewer>(mapContent, "MapFullImageView")!;
                    var fullImage = FindDescendant<Image>(fullView, "MapFullImage")!;
                    var imageOrigin = fullImage.TransformToVisual(fullView).TransformPoint(default);
                    check(fullView.Visibility == Visibility.Visible && fullView.ZoomMode == ZoomMode.Enabled
                        && fullImage.ActualWidth > tileWidth && fullImage.Stretch == Stretch.Uniform
                        && imageOrigin.X >= -1 && imageOrigin.Y >= -1
                        && imageOrigin.X + fullImage.ActualWidth <= fullView.ViewportWidth + 1
                        && imageOrigin.Y + fullImage.ActualHeight <= fullView.ViewportHeight + 1
                        && ReferenceEquals(fullImage.Source, image) && mapDialog.PrimaryButtonText.Length == 0
                        && mapDialog.CloseButtonText == Strings["MapPreviewBack"],
                        $"The {screenshotName} tile opens a larger, uncropped, zoomable view at {width} " +
                        $"({imageOrigin.X:F0}, {imageOrigin.Y:F0}; {fullImage.ActualWidth:F0}×{fullImage.ActualHeight:F0} in {fullView.ViewportWidth:F0}×{fullView.ViewportHeight:F0})");
                    if (width == 1440)
                        await CapturePolishAsync(Path.Combine(screenshots, $"maps-full-{screenshotName}.png"), 1, mapDialog);
                    var back = FindDescendant<Button>(mapDialog, "CloseButton")!;
                    ((IInvokeProvider)new ButtonAutomationPeer(back).GetPattern(PatternInterface.Invoke)).Invoke();
                    await layout();
                    check(fullView.Visibility == Visibility.Collapsed && ReferenceEquals(_activeThemedDialog, mapDialog)
                        && ReferenceEquals(mapList.SelectedItem, selectionBeforePreview) && mapDialog.PrimaryButtonText == Strings["LaunchSelectedMap"],
                        $"Closing the enlarged {screenshotName} returns to the same map at {width}");
                }
                var firstMapImage = automap.Source;
                mapList.SelectedIndex = 1;
                for (var attempt = 0; attempt < 80 && (automap.Source is null || ReferenceEquals(automap.Source, firstMapImage)); attempt++) await Task.Delay(25);
                check(automap.Source is Microsoft.UI.Xaml.Media.Imaging.BitmapImage { PixelWidth: > 0 }
                    && !ReferenceEquals(automap.Source, firstMapImage) && mapTitle.Text.StartsWith("MAP02"),
                    "Selecting another map replaces the visible automap automatically at " + width);
                for (var attempt = 0; attempt < 80 && start.Source is not BitmapImage { PixelWidth: > 0 }; attempt++) await Task.Delay(25);
                await CapturePolishAsync(Path.Combine(screenshots,"maps-"+width+".png"),1,mapDialog);
                check(start.Source is BitmapImage { PixelWidth: > 0, UriSource: { } placeholderUri }
                    && placeholderUri == expectedPlaceholder && !start.UseFixedFrame
                    && FindDescendant<Button>(mapContent, "OpenPlayerStartImage")?.Visibility == Visibility.Collapsed,
                    $"A missing start view displays the standard placeholder in the right tile at {width} ({start.Source?.UriSource}, {start.Source?.PixelWidth}px, cover={start.UseFixedFrame})");
                mapDialog.Hide();await showing;
            }
            var otherPreviewPath = MapPreviewCapture.ImagePath(mapPreviewDirectory, "MAP02")!;
            File.Copy(previewPath, otherPreviewPath);
            await RefreshSidebarMapPreviewsAsync(gallery);
            gallery.ShowNextImage();
            gallery.ShowNextImage();
            await layout();
            var previewMenu = (MenuFlyout)galleryButton.ContextFlyout;
            previewMenu.ShowAt(galleryButton);
            await layout();
            var deletePreview = previewMenu.Items.OfType<MenuFlyoutItem>().Single(item => item.Text == Strings["DeleteScreenshot"]);
            check(deletePreview.IsEnabled, "A map preview can be deleted from the sidebar context menu");
            ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(deletePreview).GetPattern(PatternInterface.Invoke)).Invoke();
            for (var attempt = 0; attempt < 80 && _activeThemedDialog?.PrimaryButtonText != Strings["DeleteScreenshot"]; attempt++) await Task.Delay(25);
            await layout();
            var confirmPreviewDelete = FindDescendant<Button>(_activeThemedDialog!, "PrimaryButton")!;
            ((IInvokeProvider)new ButtonAutomationPeer(confirmPreviewDelete).GetPattern(PatternInterface.Invoke)).Invoke();
            for (var attempt = 0; attempt < 80 && gallery.ImageCounter != "3 / 3"; attempt++) await Task.Delay(25);
            var galleryMedia = await _app.NativeLibraryService.LoadGameMediaAsync(mapEntry.GameFileId);
            check(!File.Exists(previewPath) && File.Exists(otherPreviewPath) && galleryMedia.Screenshots.Count == 1
                && galleryMedia.TitleArtwork is not null && gallery.CurrentImage.UriSource == new Uri(otherPreviewPath)
                && ReferenceEquals(ViewModel.SelectedGame, gallery), "Deleting a map preview removes only its file and advances to the remaining image for the selected mod");
            previewMenu.ShowAt(galleryButton);
            await layout();
            var deleteGallery = previewMenu.Items.OfType<MenuFlyoutItem>().Single(item => item.Text == Strings["DeleteMultipleScreenshots"]);
            ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(deleteGallery).GetPattern(PatternInterface.Invoke)).Invoke();
            for (var attempt = 0; attempt < 80 && _activeThemedDialog?.Title as string != Strings["DeleteMultipleScreenshots"]; attempt++)
                await Task.Delay(25);
            var galleryDialog = _activeThemedDialog!;
            await layout();
            var galleryGrid = FindDescendant<GridView>(galleryDialog, "ScreenshotDeletionGrid")!;
            var galleryChoices = galleryGrid.Items.OfType<ScreenshotDeletionChoice>().ToArray();
            check(galleryChoices.Length == 2 && galleryChoices.Any(item => item.FileId == galleryMedia.Screenshots[0].FileId)
                && galleryChoices.Any(item => item.FileId is null && item.Uri == new Uri(otherPreviewPath)),
                "The screenshot gallery includes generated map previews alongside regular captures");
            galleryGrid.SelectAll();
            galleryDialog.Hide();
            await layout();
            check(File.Exists(galleryMedia.Screenshots[0].FullPath) && File.Exists(otherPreviewPath)
                && (await _app.NativeLibraryService.LoadGameMediaAsync(mapEntry.GameFileId)).Screenshots.Count == 1,
                "Cancelling a selected screenshot batch leaves its files and library entries intact");
            var fixtureEngine = Path.Combine(uzdoomDirectory, "uzdoom.exe");
            await File.WriteAllBytesAsync(fixtureEngine, [0]);
            try
            {
                await VerifyBulkMapPreviewsAsync(root, mapInput, otherPreviewPath,
                    iwad.IwadId ?? throw new InvalidOperationException("The bulk-preview fixture requires an installed game."), check, layout);
            }
            finally { File.Delete(fixtureEngine); }
            var generatedFolder = Path.Combine(root, "Data", "Mods", "Generated");
            Directory.CreateDirectory(generatedFolder);
            var generatedPath = Path.Combine(generatedFolder, "ui-generated.wad");
            File.Copy(mapInput, generatedPath);
            var generated = await _app.NativeLibraryService.ImportAsync(generatedPath);
            await _app.NativeLibraryService.UpdateGeneratedMetadataAsync(generated.GameFileId,
                generated.DestinationPath, "Obsidian Level Maker", "Generated fixture", DateTime.Now);
            await ViewModel.RefreshAsync();
            ViewModel.SetSection(LibrarySection.Generate);
            RestoreActiveNavigationSelection();
            await layout();
            await RefreshObsidianDetectionAsync();
            check(ObsidianStatusIcon.Glyph == "\uE7BA", "Generate shows a warning when Obsidian is missing");
            var obsidianFixture = Path.Combine(_app.ObsidianService.InstallDirectory, "obsidian.exe");
            File.Copy(Path.Combine(root, "DoomLauncher667.exe"), obsidianFixture);
            try
            {
                await RefreshObsidianDetectionAsync();
                check(GenerateObsidianButton.IsEnabled && ObsidianStatusIcon.Glyph == "\uE73E"
                    && ObsidianStatusIcon.Foreground is SolidColorBrush status && status.Color == BrushColor("DoomSuccessBrush"),
                    "Generate shows a themed checkmark when Obsidian is ready");
            }
            finally
            {
                File.Delete(obsidianFixture);
                await RefreshObsidianDetectionAsync();
            }
            GenerateScrollViewer.ChangeView(null, 10000, null, true);
            await layout();
            check(GeneratedModsList.Items.OfType<LibraryItem>().Any(item => item.GameFileId == generated.GameFileId)
                && !GeneratedModsList.Items.OfType<LibraryItem>().Any(item => item.GameFileId == mapEntry.GameFileId)
                && GeneratedModsHeaders.ColumnDefinitions.Count == 5 && GeneratedModsList.IsItemClickEnabled,
                "Generate shows earlier generated mods in the shared table style with Library navigation");
            var generatedRow = FindDescendants<Grid>(GeneratedModsList, "").First(grid => TableRowHover.GetIsEnabled(grid));
            check(UsesButtonCorners(GeneratedModsHeaders, generatedRow),
                "Generated mods use button corners for the table header and row highlights");
            void CheckGeneratedEdges(Grid row, string state)
            {
                var origin = row.TransformToVisual(GeneratedModsHeaderSurface).TransformPoint(default).X;
                var pixel = 1 / XamlRoot.RasterizationScale + 0.05;
                check(Math.Abs(origin) <= pixel && Math.Abs(origin + row.ActualWidth - GeneratedModsHeaderSurface.ActualWidth) <= pixel,
                    $"Generate table header and row highlights share both outer edges {state} ({origin:F2}, {row.ActualWidth:F2}/{GeneratedModsHeaderSurface.ActualWidth:F2} DIP)");
            }
            CheckGeneratedEdges(generatedRow, "with a short history");
            await CapturePolishAsync(Path.Combine(screenshots, "generate-history.png"), 1);
            var generatedSource = GeneratedModsList.ItemsSource;
            try
            {
                GeneratedModsList.ItemsSource = Enumerable.Repeat(GeneratedModsList.Items[0], 14).ToArray();
                await layout();
                check(FindDescendant<ScrollViewer>(GeneratedModsList) is { ScrollableHeight: > 0 },
                    "Generate keeps longer histories vertically scrollable");
                CheckGeneratedEdges(FindDescendants<Grid>(GeneratedModsList, "").First(grid => TableRowHover.GetIsEnabled(grid)),
                    "with a vertical scrollbar");
            }
            finally
            {
                GeneratedModsList.ItemsSource = generatedSource;
            }

            var generatedName = ObsidianService.GeneratedCollectionName;
            await _app.NativeLibraryService.CreateCollectionAsync(generatedName);
            await _app.NativeLibraryService.AddGamesToCollectionAsync(generatedName, new HashSet<int> { generated.GameFileId });
            await ViewModel.RefreshAsync();
            ViewModel.SetSection(LibrarySection.Collections);
            RestoreActiveNavigationSelection();
            await layout();
            var collectionGrid = FindDescendant<GridView>(CollectionOverviewHost)!;
            var generatedGroup = ViewModel.CollectionGroups.Single(group => group.Title == generatedName);
            collectionGrid.ScrollIntoView(generatedGroup);
            await layout();
            var generatedCard = (FrameworkElement)collectionGrid.ContainerFromItem(generatedGroup);
            for (var attempt = 0; attempt < 80 && generatedGroup.DefaultArtwork.PixelWidth == 0; attempt++)
                await Task.Delay(25);
            check(generatedGroup.DefaultArtwork.PixelWidth > 0 && !generatedGroup.HasCustomArtwork
                && VisualDescendants<Image>(generatedCard).Any(image => ReferenceEquals(image.Source, generatedGroup.DefaultArtwork))
                && generatedGroup.DefaultArtwork.UriSource.AbsolutePath.EndsWith("/collection_generated.png", StringComparison.Ordinal)
                && ViewModel.CollectionGroups.Single(group => group.Title == newCollection).DefaultArtwork.UriSource.AbsolutePath
                    .EndsWith("/collection_placeholder.jpg", StringComparison.Ordinal),
                "The portable Collections grid renders the bundled Generated cover and keeps the shared default for other collections");
            await CapturePolishAsync(Path.Combine(screenshots, "generated-collection-cover.png"), 1, generatedCard);
            var collectionSurface = FindDescendant<Border>(generatedCard, "CollectionTileCard");
            var cover = FindDescendant<Border>(generatedCard, "CollectionTileCover");
            check(HasSharedCardSurface(collectionSurface) && cover is not null,
                "The collection tile uses the shared borderless card surface");
            var coverInset = cover!.TransformToVisual(collectionSurface).TransformPoint(default);
            var rounding = 1 / XamlRoot.RasterizationScale;
            check(cover.CornerRadius.TopLeft == collectionSurface!.CornerRadius.TopLeft
                && Math.Abs(coverInset.X) <= rounding && Math.Abs(coverInset.Y) <= rounding
                && Math.Abs(collectionSurface.ActualWidth - coverInset.X - cover.ActualWidth) <= rounding,
                "Collection artwork fills the card to its rounded edges");
            await SaveCollectionArtworkAsync(generatedName, screenshot);
            var customizedGroup = ViewModel.CollectionGroups.Single(group => group.Title == generatedName);
            check(customizedGroup.HasCustomArtwork && ReferenceEquals(customizedGroup.Artwork, customizedGroup.CustomArtwork)
                && ReferenceEquals(customizedGroup.DefaultArtwork, generatedGroup.DefaultArtwork),
                "Custom Generated artwork takes precedence over its bundled cover");
            await RemoveCollectionArtworkAsync(generatedName);
            var restoredGroup = ViewModel.CollectionGroups.Single(group => group.Title == generatedName);
            check(!restoredGroup.HasCustomArtwork && ReferenceEquals(restoredGroup.Artwork, generatedGroup.DefaultArtwork),
                "Removing custom Generated artwork restores its bundled cover");

            ViewModel.SetSection(LibrarySection.Library);
            RestoreActiveNavigationSelection();
            await layout();
            var sizes=new[] { (800,600),(1024,768),(1280,720),(1440,900),(1920,1080) };
            foreach(var culture in new[] { "en-US","de-DE","fr-FR","es-ES" })
            {
                _app.Localization.SetLanguage(culture); await ViewModel.RefreshLocalizationAsync(); DataContext=null; DataContext=Strings;
                ApplyGeneratorLocalization();
                var unsetPort = CreateChoiceBox(Strings.SourcePort, originalSettings.SourcePorts, null);
                check(unsetPort.SelectedItem is NativeChoice { Id: null } automatic && automatic.Name == Strings["NotSet"],
                    "Unassigned choices use the current language: " + culture);
                RestoreViewControls();UpdateSortHeaders();ViewModel.DismissLaunchStatus();
                var libraryNavigation=ShellNavigation.MenuItems.OfType<NavigationViewItem>().First(item=>item.Tag?.ToString()=="Library");
                await layout();
                check(Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(libraryNavigation)==Strings["Library"],"Navigation accessibility names follow the active language: "+culture);
                check(ObsidianOutputNameBox.PlaceholderText == Strings.ObsidianOutputPlaceholder
                    && _generatorChoiceKeys.All(choice => choice.Key.Content is string label && label == Strings[choice.Value]
                        && label != choice.Value), "Generator placeholder and option labels follow the active language: " + culture);
                foreach(var size in sizes)
                {
                    var rasterization = XamlRoot.RasterizationScale;
                    window.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(size.Item1*rasterization),(int)(size.Item2*rasterization)));
                    await layout(); ApplyResponsiveLayout(); await layout();
                    var profile=CurrentLayoutProfile!;
                    check((CompactDetailsButton.Visibility==Visibility.Visible)==!profile.InlineDetails
                        && SearchBox.ActualWidth>80 && PageHeader.ActualWidth<=ContentLayout.ActualWidth+1,
                        $"Native layout bounds and compact details: {culture} {size.Item1}x{size.Item2}");
                    var left=SearchBox.TransformToVisual(PageHeader).TransformPoint(new Windows.Foundation.Point()).X;
                    check(SearchBox.Visibility == Visibility.Visible && left>=-1 && left+SearchBox.ActualWidth<=PageHeader.ActualWidth+1,
                        "Search stays inside the header at "+culture+" "+size.Item1);
                    check(CompactDetailsButton.Content?.ToString()==Strings["Details"]
                        && (profile.InlineDetails || SidebarStatistics.Visibility==Visibility.Collapsed),
                        "Compact details is labeled and collapsed navigation hides its statistics");
                    check(((ComboBoxItem)SortOrderBox.SelectedItem).Content.ToString()!.StartsWith(Strings[ViewModel.SortOrder.ToString()]),
                        "Current sort description follows the active locale");
                    var compactDetails = new GameDetailsPane { ViewModel=ViewModel,DataContext=Strings,Width=330,Height=Math.Max(300,ActualHeight-100) };
                    // Detail pane used in the compact flyout is identical to the
                    // shared inline control; static footer is tested above.
                    check(compactDetails.FindName("PrimaryLaunchRow") is Grid && compactDetails.FindName("FooterToolsButton") is DropDownButton,
                        "Compact detail presentation retains all existing workflows");
                    if(culture=="de-DE" || size.Item1==1440)
                        await CapturePolishAsync(Path.Combine(screenshots,$"library-{culture}-{size.Item1}.png"),1);
                    if (culture == "de-DE" && size.Item1 == 800)
                    {
                        var settingsTask = ShowSettingsDialogAsync();
                        for (var attempt = 0; attempt < 200 && _activeThemedDialog is null && !settingsTask.IsCompleted; attempt++)
                            await Task.Delay(50);
                        var settingsDialog = _activeThemedDialog ?? throw new InvalidOperationException("Settings did not open.");
                        await layout();
                        check(settingsDialog.ActualWidth <= XamlRoot.Size.Width && settingsDialog.ActualHeight <= XamlRoot.Size.Height
                            && settingsDialog.Content is Grid grid && grid.ActualWidth <= XamlRoot.Size.Width,
                            "German settings fit the narrow native window");
                        await CapturePolishAsync(Path.Combine(screenshots,"settings-de-DE-800.png"),1,settingsDialog);
                        var directory = FindDescendant<TextBox>(settingsDialog, "SettingsDirectory")!;
                        var sizeBox = FindDescendant<NumberBox>(settingsDialog)!;
                        var previousSize = sizeBox.Value;
                        var save = FindDescendant<Button>(settingsDialog, "PrimaryButton")!;
                        var invoke = (IInvokeProvider)new ButtonAutomationPeer(save).GetPattern(PatternInterface.Invoke);
                        var error = FindDescendant<TextBlock>(settingsDialog, "SettingsValidation")!;
                        async Task WaitForValidationAsync()
                        {
                            for (var attempt = 0; attempt < 80 && !settingsTask.IsCompleted && error.Visibility != Visibility.Visible; attempt++)
                                await Task.Delay(25);
                            await layout();
                        }
                        directory.Text = " ";
                        invoke.Invoke();
                        await WaitForValidationAsync();
                        check(!settingsTask.IsCompleted && ReferenceEquals(_activeThemedDialog, settingsDialog)
                            && error.Visibility == Visibility.Visible && error.Text.Contains(Strings["GameDirectory"]),
                            "Blank settings directory keeps the dialog open with a correction message");
                        directory.Text = "Data";
                        await layout();
                        check(error.Visibility == Visibility.Collapsed, "Fixing the directory clears the warning");
                        sizeBox.Value = double.NaN;
                        invoke.Invoke();
                        await WaitForValidationAsync();
                        check(!settingsTask.IsCompleted && directory.Text == "Data" && double.IsNaN(sizeBox.Value)
                            && error.Visibility == Visibility.Visible && error.Text.Contains(sizeBox.Header.ToString()!),
                            "A cleared number keeps unrelated settings edits available");
                        sizeBox.Value = previousSize;
                        directory.Text = "UnsavedDraft";
                        ((IInvokeProvider)new ButtonAutomationPeer(FindDescendant<Button>(settingsDialog, "SecondaryButton")!)
                            .GetPattern(PatternInterface.Invoke)).Invoke();
                        await layout();
                        check(settingsDialog.Content is TextBlock { Name: "MaintenancePrompt" }, "Maintenance confirms unsaved settings");
                        ((IInvokeProvider)new ButtonAutomationPeer(FindDescendant<Button>(settingsDialog, "CloseButton")!)
                            .GetPattern(PatternInterface.Invoke)).Invoke();
                        await layout();
                        check(!settingsTask.IsCompleted && FindDescendant<TextBox>(settingsDialog, "SettingsDirectory")?.Text == "UnsavedDraft",
                            "Keep editing preserves the pending path");
                        var warnings = WarningReport(Enumerable.Range(1, 8).Select(i => $"File-{i}").ToArray());
                        check(warnings.Content is StackPanel report && report.Children.Last() is ScrollViewer
                            { Content: TextBlock { IsTextSelectionEnabled: true } list } && list.Text.Contains("8. File-8"),
                            "Full selectable scan report includes warnings beyond the first five");
                        settingsDialog.Hide();
                        await settingsTask;
                        await layout();
                        var localPrompt = ShowLocalArchiveRefreshDialogAsync(Strings["LocalArchiveRefreshIntro"], true);
                        for (var attempt = 0; attempt < 200 && _activeThemedDialog is null && !localPrompt.IsCompleted; attempt++) await Task.Delay(50);
                        var localDialog = _activeThemedDialog ?? throw new InvalidOperationException("Local refresh dialog did not open.");
                        await layout();
                        check(localDialog.ActualWidth <= XamlRoot.Size.Width && localDialog.ActualHeight <= XamlRoot.Size.Height,
                            "German local archive refresh dialog fits a narrow native window");
                        await CapturePolishAsync(Path.Combine(screenshots,"local-refresh-de-DE-800.png"),1,localDialog);
                        localDialog.Hide(); await localPrompt;
                    }
                }
            }
            _app.Localization.SetLanguage("en-US"); ViewModel.NotifyLocalizationChanged(); DataContext=null;DataContext=Strings;
            ApplyGeneratorLocalization();
            window.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(1440*XamlRoot.RasterizationScale),(int)(900*XamlRoot.RasterizationScale)));await layout();ApplyResponsiveLayout();
            // Populate the documentation view from synthetic fixture entries,
            // never from a private user library or downloaded game data.
            await using(var demo=new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder{DataSource=Path.Combine(root,"DoomLauncher.sqlite"),Pooling=false}.ToString()))
            {
                await demo.OpenAsync();
                await using (var metadata = demo.CreateCommand())
                {
                    metadata.CommandText = """
                        UPDATE GameFiles SET ReleaseDate = CASE Title
                            WHEN 'Seed 000' THEN '1995-02-07'
                            WHEN 'Seed 001' THEN '1994-12-10'
                            WHEN 'Seed 002' THEN '1995-02-10'
                            ELSE $date END, MapCount = $maps
                        WHERE Title GLOB 'Seed *';
                        """;
                    metadata.Parameters.AddWithValue("$date", new DateTime(2023, 9, 27));
                    metadata.Parameters.AddWithValue("$maps", 12);
                    await metadata.ExecuteNonQueryAsync();
                }
                foreach(var title in new[]{"Classic campaigns","Community maps","Weekend picks"})
                {
                    await using var insert=demo.CreateCommand();
                    insert.CommandText="INSERT INTO Tags(Name,HasTab) VALUES($name,0); INSERT INTO TagMapping(FileID,TagID) SELECT GameFileID,(SELECT TagID FROM Tags WHERE Name=$name LIMIT 1) FROM GameFiles WHERE GameFileID NOT IN (SELECT GameFileID FROM IWads) ORDER BY GameFileID LIMIT 18;";
                    insert.Parameters.AddWithValue("$name",title);await insert.ExecuteNonQueryAsync();
                }
            }
            await ViewModel.RefreshAsync();_showCollectionList=false;UpdateCollectionsViewControls();
            ViewModel.SetSortOrder(LibrarySortOrder.Title);
            var sampleDates = new[] { "1994/12/10", "1995/02/07", "1995/02/10" };
            IEnumerable<string> VisibleSampleDates() => ViewModel.Games
                .Where(game => game.Title is "Seed 000" or "Seed 001" or "Seed 002").Select(game => game.ReleaseDate);
            ColumnHeader_Click(ReleaseDateHeader, new RoutedEventArgs());
            await layout();
            check(VisibleSampleDates().SequenceEqual(sampleDates), "Release Date sorts zero-padded dates chronologically across years and days");
            await CapturePolishAsync(Path.Combine(screenshots, "library-release-date-sort.png"), 1);
            ColumnHeader_Click(ReleaseDateHeader, new RoutedEventArgs());
            await layout();
            check(VisibleSampleDates().SequenceEqual(sampleDates.Reverse()), "Release Date reverses the chronological order on a second click");
            ViewModel.SetSortOrder(LibrarySortOrder.Title); UpdateSortHeaders();
            await VerifySharedTableLayoutsAsync(screenshots, check, layout);
            await VerifyFittedTileRowsAsync(screenshots, check, layout);
            await VerifyAdaptiveSectionsAsync(screenshots, check, layout);
            foreach(var section in new[] { LibrarySection.Home,LibrarySection.Collections,LibrarySection.Generate,LibrarySection.Achievements })
            {
                ShellNavigation.SelectedItem=ShellNavigation.MenuItems.OfType<NavigationViewItem>().First(item=>item.Tag?.ToString()==section.ToString());
                ViewModel.SetSection(section);await layout();ApplyResponsiveLayout();await layout();
                await CapturePolishAsync(Path.Combine(screenshots,section+".png"),1);
                check(ContentLayout.ActualWidth>0 && ContentLayout.ActualHeight>0,"Native section rendering: "+section);
            }
            ViewModel.SetSection(LibrarySection.Library);await layout();
            foreach(var scale in new[] { 1d,1.25,1.5,2d })
            {
                var file=Path.Combine(screenshots,$"raster-{scale:0.00}.png");await CapturePolishAsync(file,scale,preserveNativePixels:false);
                check(File.Exists(file) && new FileInfo(file).Length>1000,"Native XAML raster output at "+scale.ToString("P0"));
            }
            check(KeyboardAccelerators.Any(a=>a.Key==Windows.System.VirtualKey.D)
                && BlockingOperationOverlay.IsHitTestVisible,
                "Compact-details keyboard access is registered and metadata locking is retained");
            _isRescraping=true;
            try { check(!CanUseLibraryShortcuts,"Metadata refresh also blocks import/play/navigation keyboard shortcuts"); }
            finally { _isRescraping=false; }
            var displayEvidence=new List<object>();
            var displays=Microsoft.UI.Windowing.DisplayArea.FindAll();
            for(var displayIndex=0;displayIndex<displays.Count;displayIndex++)
            {
                var display=displays[displayIndex];
                window.AppWindow.Move(new Windows.Graphics.PointInt32(display.WorkArea.X+16,display.WorkArea.Y+16));
                await Task.Delay(150);await layout();ApplyResponsiveLayout();
                check(ActualWidth>0 && ActualHeight>0 && XamlRoot.RasterizationScale>0,
                    "Native display-area move retains a valid responsive layout: "+display.DisplayId.Value);
                displayEvidence.Add(new { Id=display.DisplayId.Value, Scale=XamlRoot.RasterizationScale, Width=ActualWidth, Height=ActualHeight });
            }
            await File.WriteAllTextAsync(Path.Combine(screenshots,"matrix.json"),System.Text.Json.JsonSerializer.Serialize(new {
                Languages=new[]{"en-US","de-DE","fr-FR","es-ES"}, Viewports=sizes.Select(s=>new{Width=s.Item1,Height=s.Item2}),
                RasterScales=new[]{1d,1.25,1.5,2d}, NativeDisplays=displayEvidence,
                Note="Raster scales are native offscreen XAML exports; Windows display settings are not modified." }));
        }
        finally
        {
            await _app.NativeLibraryService.UpdateGameAsync(originalGame);
            await _app.NativeLibraryService.UpdateSettingsAsync(originalSettings);
            _app.Localization.SetLanguage("en-US");ThemeManager.Apply(this,"Dark");
            DataContext=null;DataContext=Strings;window.AppWindow.Move(originalPosition);window.AppWindow.Resize(originalSize);
        }
    }

    private async Task VerifyFittedTileRowsAsync(string screenshots, Action<bool, string> check, Func<Task> layout)
    {
        var oldWidth = Width;
        var wasList = _showList;
        var group = ViewModel.CollectionGroups.OrderByDescending(item => item.Items.Count).First();
        async Task VerifyAsync(GridView grid, Slider slider, TileLayout tiles, string label)
        {
            var oldSize = slider.Value;
            try
            {
                foreach (var size in new[] { 152d, 248d })
                {
                    slider.Value = size;
                    grid.ScrollIntoView(grid.Items[0]);
                    await layout();
                    grid.UpdateLayout();
                    var panel = (ItemsWrapGrid)grid.ItemsPanelRoot;
                    var expected = Math.Max(1, (int)Math.Floor(grid.ActualWidth / (size + TileLayout.GridSpacing)));
                    var tolerance = 1 / XamlRoot.RasterizationScale;
                    var first = (GridViewItem?)grid.ContainerFromIndex(0);
                    var last = (GridViewItem?)grid.ContainerFromIndex(Math.Min(expected, grid.Items.Count) - 1);
                    var firstPosition = first?.TransformToVisual(panel).TransformPoint(default) ?? default;
                    var lastPosition = last?.TransformToVisual(panel).TransformPoint(default) ?? default;
                    var occupied = lastPosition.X + (last?.ActualWidth ?? 0) + (last?.Margin.Right ?? 0);
                    check(first is not null && last is not null && slider.Value == tiles.CardWidth
                        && Math.Abs(occupied - Math.Min(expected, grid.Items.Count) * panel.ItemWidth) < 2 * tolerance
                        && Math.Abs(firstPosition.Y - lastPosition.Y) < tolerance
                        && grid.ActualWidth - expected * panel.ItemWidth < (expected + 1) * tolerance,
                        $"{label} fits {expected} equal tile slots across the viewport at {Width:F0} DIP and size {size:F0} (occupied {occupied:F2}, width {grid.ActualWidth:F2}, slot {panel.ItemWidth:F2})");
                }
            }
            finally { slider.Value = oldSize; }
        }

        try
        {
            foreach (var width in new[] { 900d, 1370d })
            {
                Width = width;
                ViewModel.SetSection(LibrarySection.Library);
                if (_showList) ViewModeButton_Click(this, new RoutedEventArgs());
                await layout(); ApplyResponsiveLayout(); await layout();
                await VerifyAsync(GameGrid, LibraryTileSizeSlider, TileLayout, "Library");
                if (width > 1000) await CapturePolishAsync(Path.Combine(screenshots, "library-fitted-tiles.png"), 1, GameGrid);

                ViewModel.SetSection(LibrarySection.Collections);
                CollectionBackButton_Click(this, new RoutedEventArgs());
                await layout(); ApplyResponsiveLayout(); await layout();
                await VerifyAsync(CollectionOverviewGrid, CollectionTileSizeSlider, CollectionTileLayout, "Collections overview");
                OpenCollectionGroup(group);
                await layout(); ApplyResponsiveLayout(); await layout();
                await VerifyAsync(CollectionDetailGameGrid, CollectionDetailTileSizeSlider, CollectionDetailTileLayout, "Collection details");
                if (width > 1000) await CapturePolishAsync(Path.Combine(screenshots, "collection-fitted-tiles.png"), 1, CollectionDetailGameGrid);
            }
        }
        finally
        {
            CollectionBackButton_Click(this, new RoutedEventArgs());
            ViewModel.SetSection(LibrarySection.Library);
            if (_showList != wasList) ViewModeButton_Click(this, new RoutedEventArgs());
            Width = oldWidth;
            await layout(); ApplyResponsiveLayout(); await layout();
        }
    }

    private async Task VerifyAdaptiveSectionsAsync(string screenshots, Action<bool,string> check, Func<Task> layout)
    {
        var originalSection = ViewModel.ActiveSection;
        var originalWidth = Width;
        var originalScrollBarVisibility = HomeScrollViewer.VerticalScrollBarVisibility;
        var window = _app.MainWindow!.AppWindow;
        var originalWindowSize = window.Size;
        var items = ViewModel.DiscoverItems.ToArray();
        var library = _app.NativeLibraryService;
        var recentEntries = ViewModel.CatalogItems.Where(item => item.Category == "Mod").Take(4).ToArray();
        var originalLastPlayed = new Dictionary<int, object?>();
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(Path.GetDirectoryName(screenshots)!, "DoomLauncher.sqlite"),
        }.ToString());
        await connection.OpenAsync();

        async Task SetLastPlayedAsync(int gameId, object? value)
        {
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE GameFiles SET LastPlayed = $date WHERE GameFileID = $id;";
            command.Parameters.AddWithValue("$date", value ?? DBNull.Value);
            command.Parameters.AddWithValue("$id", gameId);
            await command.ExecuteNonQueryAsync();
        }

        var originalScreenshots = new Dictionary<int, HashSet<int>>();
        var sampleScreenshots = Enumerable.Range(1, 4).Select(index =>
            Path.Combine(Path.GetDirectoryName(screenshots)!, $"home-preview-{index}.png")).ToArray();
        for (var index = 0; index < sampleScreenshots.Length; index++)
            if (!File.Exists(sampleScreenshots[index]))
                WriteArtwork(sampleScreenshots[index], 640, 360 + index * 40);
        for (var index = 0; index < 9; index++)
            ViewModel.DiscoverItems.Add(new IdGamesItem
            {
                Id = index + 1, Title = $"Community map pack {index + 1}", Author = "Fixture author",
                FileName = $"community-map-pack-{index + 1}.zip", Directory = "levels/doom2/",
                Description = "A collection of community maps with varied combat, exploration and secret areas.",
                ReleaseDate = new DateTime(2026, 1, 5), Rating = 4, SizeBytes = 1_572_864, ActionText = Strings["Download"],
            });
        check(ViewModel.DiscoverItems.All(item => item.ReleaseDateText == "2026/01/05"),
            "Discover uses the same zero-padded year-first release date");

        async Task ShowAsync(LibrarySection section, int width)
        {
            var pixelWidth = (int)Math.Ceiling(width * XamlRoot.RasterizationScale);
            if (window.Size.Width != pixelWidth)
                window.Resize(new Windows.Graphics.SizeInt32(pixelWidth, originalWindowSize.Height));
            Width = width;
            ViewModel.SetSection(section);
            if (section == LibrarySection.Home)
                RestoreActiveNavigationSelection();
            UpdateLayout();
            ApplyResponsiveLayout();
            await layout();
            UpdateLayout();
        }

        void CheckHomeChrome(int width)
        {
            var sliderLeft = HomeTileSizeSlider.TransformToVisual(PageHeader).TransformPoint(default).X;
            var searchLeft = SearchBox.TransformToVisual(PageHeader).TransformPoint(default).X;
            var toolsLeft = PageTools.TransformToVisual(PageHeader).TransformPoint(default).X;
            var searchRight = searchLeft + SearchBox.ActualWidth;
            check(HomeTileSizeControls.Visibility == Visibility.Visible && SearchBox.ActualWidth >= 100
                && sliderLeft >= 0 && sliderLeft + HomeTileSizeSlider.ActualWidth < searchLeft
                && searchRight <= PageHeader.ActualWidth + 1
                && (Grid.GetRow(PageSearchControls) != Grid.GetRow(PageTools) || searchRight <= toolsLeft),
                $"Home keeps the tile size slider left of search and clear of toolbar actions at {width} DIP");

            var nestedBars = FindDescendants<Microsoft.UI.Xaml.Controls.Primitives.ScrollBar>(HomeBoard, "VerticalScrollBar").ToHashSet();
            var verticalBar = FindDescendants<Microsoft.UI.Xaml.Controls.Primitives.ScrollBar>(HomeScrollViewer, "VerticalScrollBar")
                .FirstOrDefault(bar => !nestedBars.Contains(bar));
            var homeRight = HomeBoard.TransformToVisual(HomeScrollViewer).TransformPoint(default).X + HomeBoard.ActualWidth;
            check(verticalBar is { ActualWidth: > 0, Visibility: Visibility.Visible }
                && homeRight <= verticalBar.TransformToVisual(HomeScrollViewer).TransformPoint(default).X + 1,
                $"The visible vertical scrollbar has its own gutter at {width} DIP");
        }

        Windows.Foundation.Rect FeaturedFrame(FrameworkElement element)
        {
            var origin = element.TransformToVisual(HomeFeaturedCard).TransformPoint(default);
            return new Windows.Foundation.Rect(origin.X, origin.Y, element.ActualWidth, element.ActualHeight);
        }

        try
        {
            HomeScrollViewer.VerticalScrollBarVisibility = ScrollBarVisibility.Visible;
            for (var index = 0; index < recentEntries.Length; index++)
            {
                var id = recentEntries[index].GameFileId;
                using var command = connection.CreateCommand();
                command.CommandText = "SELECT LastPlayed FROM GameFiles WHERE GameFileID = $id;";
                command.Parameters.AddWithValue("$id", id);
                originalLastPlayed.Add(id, await command.ExecuteScalarAsync());
                await SetLastPlayedAsync(id, DateTime.UtcNow.AddDays(1).AddMinutes(-index));
            }
            await ViewModel.RefreshAsync();

            foreach (var (width, columns) in new[] { (1920, 3), (1000, 2), (670, 1) })
            {
                await ShowAsync(LibrarySection.Home, width);
                check(HasSharedCardSurface(HomeFeaturedSurface)
                    && FindDescendant<Border>(HomeBoard, "ModTileCard") is { } homeTile && HasSharedCardSurface(homeTile),
                    $"Featured and mod cards use the shared card surface at {width} DIP");
                check(HomeRecommendedTab.BorderThickness == new Thickness(0),
                    $"Home toggle buttons have no outline at {width} DIP");
                var heroId = ViewModel.HomeHero.GameFileId;
                if (!originalScreenshots.ContainsKey(heroId))
                {
                    var media = await library.LoadGameMediaAsync(heroId);
                    originalScreenshots.Add(heroId, media.Screenshots.Select(item => item.FileId).ToHashSet());
                    await library.AddScreenshotsAsync(heroId, width == 1920 ? sampleScreenshots[..3] : sampleScreenshots);
                    if (width == 1920 && media.Screenshots.Count == 0)
                    {
                        await ViewModel.RefreshAsync();
                        await layout();
                        check(HomeScreenshotThree.Visibility == Visibility.Visible && HomeScreenshotThreeBrush.ImageSource is not null
                            && HomeScreenshotFour.Visibility == Visibility.Collapsed && HomeScreenshotFourBrush.ImageSource is null,
                            "Wide Featured shows a third screenshot when no fourth screenshot exists");
                    }
                    if (width == 1920)
                        await library.AddScreenshotsAsync(heroId, sampleScreenshots[3..]);
                    await ViewModel.RefreshAsync();
                    await layout();
                }
                var homeLeft = HomeShowcase.TransformToVisual(ContentLayout).TransformPoint(default).X;
                var homeRight = ContentLayout.ActualWidth - homeLeft - HomeShowcase.ActualWidth;
                check(Math.Abs(homeLeft - ContentLayout.Padding.Left) < 2
                    && Math.Abs(homeRight - Math.Max(ContentLayout.Padding.Right, HomeScrollbarGutter)) < 2,
                    $"Home uses the shared content edges and the scrollbar gutter at {width} DIP");
                CheckHomeChrome(width);
                var recentCards = VisualDescendants<Button>(HomeRecentCards).Where(button => button.Tag is LibraryItem).ToArray();
                var recent = recentCards.FirstOrDefault();
                var sidePanel = Grid.GetColumn(HomeRecentPanel) == 1;
                check(recentCards.Length == 4 && recent is { Tag: LibraryItem latest } && latest.GameFileId == recentEntries[0].GameFileId
                    && sidePanel == (width == 1920)
                    && Grid.GetRow(HomeFeaturedHost) == (sidePanel ? 0 : 1)
                    && ViewModel.HomeRecent.Select(item => item.GameFileId).SequenceEqual(recentEntries.Select(item => item.GameFileId)),
                    $"Home shows the latest four mods in order at {width} DIP");
                if (sidePanel)
                {
                    var positions = recentCards.Select(card => card.TransformToVisual(HomeRecentPanel).TransformPoint(default)).ToArray();
                    var content = (FrameworkElement)HomeRecentPanel.Child;
                    var expectedBottom = content.TransformToVisual(HomeRecentPanel)
                        .TransformPoint(new Windows.Foundation.Point(0, content.ActualHeight)).Y;
                    var actualBottom = positions[^1].Y + recentCards[^1].ActualHeight;
                    var heightSpread = recentCards.Max(card => card.ActualHeight) - recentCards.Min(card => card.ActualHeight);
                    var nativePixel = 1 / XamlRoot.RasterizationScale + .1;
                    check(positions.Select(point => point.Y).Distinct().Count() == 4
                        && positions.All(point => Math.Abs(point.X - positions[0].X) <= nativePixel)
                        && heightSpread <= nativePixel && Math.Abs(actualBottom - expectedBottom) <= 2 * nativePixel,
                        $"Home Recently played fills the side panel with four equal-height rows ({heightSpread:F2} DIP height spread, bottom {actualBottom:F2}/{expectedBottom:F2} DIP)");
                }
                check(HomeFeaturedArtwork.Clip is RectangleGeometry featuredFrame
                    && FindDescendant<ArtworkViewport>(recent!)?.Clip is RectangleGeometry recentFrame
                    && HomeFeaturedArtwork.IsTitleArtwork == ViewModel.HomeHero.FeaturedArtworkIsTitle
                    && IsFourByThree(featuredFrame.Rect) && IsFourByThree(recentFrame.Rect)
                    && Math.Abs(featuredFrame.Rect.Width - HomeTitleFrame.ActualWidth) < 2
                    && Math.Abs(featuredFrame.Rect.Height - HomeTitleFrame.ActualHeight) < 2,
                    $"Home fills the entire featured image frame and preserves 4:3 title artwork at {width} DIP");
                check(HomeFeaturedHover.OpacityTransition?.Duration == TimeSpan.FromMilliseconds(300)
                    && !HomeFeaturedHover.IsHitTestVisible && ReferenceEquals(HomeFeaturedHover.Parent, HomeFeaturedHost),
                    "Featured card uses one 300 ms hover transition for the entire surface");
                for (var attempt = 0; attempt < 40 && (HomeScreenshotOneBrush.ImageSource is BitmapImage { PixelWidth: 0 }
                    || HomeScreenshotTwoBrush.ImageSource is BitmapImage { PixelWidth: 0 }
                    || HomeScreenshotThreeBrush.ImageSource is BitmapImage { PixelWidth: 0 }
                    || HomeScreenshotFourBrush.ImageSource is BitmapImage { PixelWidth: 0 }); attempt++)
                    await Task.Delay(25);
                await layout();
                var mediaLeft = HomeHeroMedia.TransformToVisual(HomeHeroLayout).TransformPoint(default).X;
                var rightEdge = HomeHeroLayout.ActualWidth - HomeHeroLayout.Padding.Right;
                check(Math.Abs(mediaLeft + HomeHeroMedia.ActualWidth - rightEdge) < 2
                    && (Grid.GetColumn(HomeHeroMedia) == 0 || Math.Abs(HomeHeroText.ActualWidth + HomeHeroLayout.Padding.Left
                        + HomeHeroLayout.ColumnSpacing - mediaLeft) < 2),
                    $"Featured media reaches the right inset and text fills the remaining width at {width} DIP");
                await CapturePolishAsync(Path.Combine(screenshots, $"home-responsive-{width}.png"), 1);
                check(width == 1920
                    ? HomeScreenshotThree.Visibility == Visibility.Visible && HomeScreenshotFour.Visibility == Visibility.Visible
                    : HomeScreenshotThree.Visibility == Visibility.Collapsed && HomeScreenshotFour.Visibility == Visibility.Collapsed
                        && HomeScreenshotThreeBrush.ImageSource is null && HomeScreenshotFourBrush.ImageSource is null,
                    $"Featured only loads and shows the second screenshot column when there is room at {width} DIP");
                if (HomeScreenshotShelf.Visibility == Visibility.Visible)
                {
                    var art = FeaturedFrame(HomeFeaturedArtwork);
                    var firstFrame = FeaturedFrame(HomeScreenshotOne);
                    var secondFrame = FeaturedFrame(HomeScreenshotTwo);
                    // WinUI rounds the width and height independently to device pixels.
                    var aspectTolerance = (1 + ArtworkViewport.DoomAspectRatio) / (2 * XamlRoot.RasterizationScale) + 0.01;
                    check(HomeScreenshotOneBrush.ImageSource is BitmapImage { PixelWidth: > 0 } firstImage
                        && HomeScreenshotTwoBrush.ImageSource is BitmapImage { PixelWidth: > 0 } secondImage
                        && firstImage.PixelWidth * secondImage.PixelHeight != secondImage.PixelWidth * firstImage.PixelHeight
                        && HomeScreenshotOne.CornerRadius.TopRight > 0 && HomeScreenshotTwo.CornerRadius.BottomRight > 0
                        && HomeScreenshotOneBrush.Stretch == Stretch.UniformToFill && HomeScreenshotTwoBrush.Stretch == Stretch.UniformToFill
                        && IsFourByThree(firstFrame, aspectTolerance) && IsFourByThree(secondFrame, aspectTolerance)
                        && Math.Abs(firstFrame.Width - secondFrame.Width) < 2 && Math.Abs(firstFrame.Height - secondFrame.Height) < 2
                        && firstFrame.X > art.X && Math.Abs(firstFrame.Right - secondFrame.Right) < 2
                        && secondFrame.Y > firstFrame.Bottom - 1,
                        $"Featured crops different screenshot formats into equal rounded 4:3 frames with the same right edge at {width} DIP "
                        + $"({firstFrame.Width:F2}×{firstFrame.Height:F2} and {secondFrame.Width:F2}×{secondFrame.Height:F2} DIP)");
                    if (width == 1920)
                    {
                        var thirdFrame = FeaturedFrame(HomeScreenshotThree);
                        var fourthFrame = FeaturedFrame(HomeScreenshotFour);
                        check(HomeScreenshotThreeBrush.ImageSource is BitmapImage { PixelWidth: > 0 } thirdImage
                            && HomeScreenshotFourBrush.ImageSource is BitmapImage { PixelWidth: > 0 } fourthImage
                            && new[] { HomeScreenshotOneBrush.ImageSource, HomeScreenshotTwoBrush.ImageSource, thirdImage, fourthImage }
                                .OfType<BitmapImage>().Select(image => image.UriSource).Distinct().Count() == 4
                            && HomeScreenshotThree.CornerRadius.TopRight > 0 && HomeScreenshotFour.CornerRadius.BottomRight > 0
                            && HomeScreenshotThreeBrush.Stretch == Stretch.UniformToFill && HomeScreenshotFourBrush.Stretch == Stretch.UniformToFill
                            && IsFourByThree(thirdFrame, aspectTolerance) && IsFourByThree(fourthFrame, aspectTolerance)
                            && Math.Abs(thirdFrame.Width - firstFrame.Width) < 2 && Math.Abs(fourthFrame.Width - secondFrame.Width) < 2
                            && Math.Abs(thirdFrame.Y - firstFrame.Y) < 2 && Math.Abs(fourthFrame.Y - secondFrame.Y) < 2
                            && thirdFrame.X > firstFrame.Right && Math.Abs(thirdFrame.Right - fourthFrame.Right) < 2
                            && Math.Abs(thirdFrame.Right - FeaturedFrame(HomeHeroMedia).Right) < 2 && HomeHeroText.ActualWidth >= 339,
                            "Wide Featured fits four distinct, equal 4:3 screenshots aligned in two columns beside readable text");
                    }
                }
                if (width == 670)
                {
                    var galleryY = HomeGallery.TransformToVisual(HomeBoard).TransformPoint(default).Y;
                    HomeScrollViewer.ChangeView(null, Math.Max(0, galleryY - 120), null, true);
                    await layout();
                    var recommendation = ViewModel.HomeBrowse.Recommendations.First();
                    var firstCard = HomeGallery.TryGetElement(0) as Button;
                    var thirdCard = HomeGallery.TryGetElement(2) as Button;
                    check(HomeRecommendedTab.IsChecked == true && firstCard?.Tag is LibraryItem displayed
                        && displayed.GameFileId == recommendation.GameFileId && thirdCard is not null
                        && Math.Abs(thirdCard.TransformToVisual(HomeGallery).TransformPoint(default).Y
                            - firstCard.TransformToVisual(HomeGallery).TransformPoint(default).Y) < 1
                        && HomeScrollViewer.ScrollableWidth <= 1,
                        $"Home fits three recommendation cards at 670 DIP without horizontal scrolling (gallery {HomeGallery.ActualWidth:F2} DIP, columns {HomeGalleryLayout.MaximumRowsOrColumns})");
                    CheckModTile(firstCard!, recommendation, check, "Home");
                    await CapturePolishAsync(Path.Combine(screenshots, "home-mod-gallery.png"), 1);

                    HomeBrowseTab_Click(HomeNewestTab, new RoutedEventArgs());
                    check(HomeNewestTab.IsChecked == true && ReferenceEquals(HomeGallery.ItemsSource, ViewModel.HomeBrowse.Newest),
                        "Home Newest shows its own dated entries");
                    HomeBrowseTab_Click(HomeFavoritesTab, new RoutedEventArgs());
                    check(ReferenceEquals(HomeGallery.ItemsSource, ViewModel.HomeBrowse.Favorites)
                        && (HomeBrowseEmpty.Visibility == Visibility.Visible) == (ViewModel.HomeBrowse.Favorites.Count == 0),
                        "Home Favorites shows its entries or a dedicated empty state");
                    HomeBrowseTab_Click(HomeGameTab, new RoutedEventArgs());
                    check(HomeGamePicker.Visibility == Visibility.Visible && HomeGamePicker.SelectedItem is LibraryGroup game
                        && ReferenceEquals(HomeGallery.ItemsSource, game.Items)
                        && game.Items.Any(item => item.BaseIwadFileName == game.Title
                            && item.Iwad == _app.Localization.Format("DefaultLaunchChoice", game.Title)),
                        "Home By game groups mods using the default IWAD with their actual base game");
                    check(HomeGamePicker.DisplayMemberPath == nameof(LibraryGroup.DisplayTitle)
                        && ViewModel.HomeBrowse.Games.All(group => group.DisplayTitle == group.Title.ToUpperInvariant()),
                        "Home By game shows every archive name in uppercase in the list and selected item");
                    HomeBrowseTab_Click(HomeRecommendedTab, new RoutedEventArgs());
                    HomeScrollViewer.ChangeView(null, 0, null, true);
                    OverviewButton_Click(recent!, new RoutedEventArgs());
                    await layout();
                    check(ViewModel.ActiveSection == LibrarySection.Library
                        && ViewModel.SelectedGame.GameFileId == recentEntries[0].GameFileId,
                        "Opening a recent card reveals that exact mod in Library");
                    await ShowAsync(LibrarySection.Home, width);
                    HomeRecentMore_Click(HomeRecentMore, new RoutedEventArgs());
                    await layout();
                    check(ViewModel.ActiveSection == LibrarySection.Recent,
                        "Home opens the existing Recently played view");
                }

                await ShowAsync(LibrarySection.Discover, width);
                check(HomeTileSizeControls.Visibility == Visibility.Collapsed, "The Home tile size control only appears on Home");
                var first = (FrameworkElement)DiscoverCards.TryGetElement(0);
                var firstY = first.TransformToVisual(DiscoverCards).TransformPoint(default).Y;
                var firstRow = Enumerable.Range(0, 4).Select(DiscoverCards.TryGetElement).OfType<FrameworkElement>()
                    .Count(element => Math.Abs(element.TransformToVisual(DiscoverCards).TransformPoint(default).Y - firstY) < 1);
                var paneWidth = DiscoverCollectionsPane.ActualWidth;
                var resultsWidth = DiscoverScrollViewer.ActualWidth;
                var gridLayout = (UniformGridLayout)DiscoverCards.Layout;
                var resultColumns = Math.Clamp((int)((DiscoverCards.ActualWidth + gridLayout.MinColumnSpacing) /
                    (gridLayout.MinItemWidth + gridLayout.MinColumnSpacing)), 1, 3);
                var paneOrigin = DiscoverCollectionSection.TransformToVisual(DiscoverScrollViewer).TransformPoint(default);
                var stacked = width < 760;
                var paneFits = stacked
                    ? Grid.GetRow(DiscoverCollectionSection) == 2 && paneOrigin.Y >= DiscoverScrollViewer.ActualHeight
                        && Math.Abs(paneWidth - resultsWidth) <= 1
                    : paneOrigin.X >= resultsWidth && Math.Abs(paneWidth - Math.Min(CurrentLayoutProfile!.DetailsWidth,
                        (DiscoverHost.ActualWidth - DiscoverHost.ColumnSpacing) * 4 / 9)) <= 1;
                check(paneFits && paneWidth > 0
                    && firstRow == resultColumns
                    && VisualDescendants<Button>(first).Any(button => button.Tag is IdGamesItem { Id: 1 } && button.IsEnabled),
                    $"Discover places collections {(stacked ? "below" : "to the right of")} {resultColumns} archive columns at {width} DIP");
                check(HasSharedCardSurface((Border)first) && HasSharedCardSurface(DiscoverCollectionsPane),
                    $"Discover results and collection downloads use the shared card surface at {width} DIP");
                await CapturePolishAsync(Path.Combine(screenshots, $"discover-responsive-{width}.png"), 1);

                await ShowAsync(LibrarySection.Generate, width);
                var formLeft = ObsidianOptionsGrid.TransformToVisual(GenerateScrollViewer).TransformPoint(default).X;
                check(formLeft < 2 && ObsidianOptionsGrid.ActualWidth > GenerateScrollViewer.ActualWidth - 42
                    && Grid.GetColumn(ObsidianCombatCard) == (columns == 3 ? 2 : 0)
                    && Grid.GetRow(ObsidianCombatCard) == (columns == 3 ? 0 : columns == 2 ? 1 : 2),
                    $"Generate starts at the left edge and fits {columns} card columns at {width} DIP");
                var toggle = FindDescendant<Microsoft.UI.Xaml.Shapes.Rectangle>(ObsidianSkySwitch, "SwitchKnobBounds");
                check(toggle?.Fill is SolidColorBrush brush && brush.Color == BrushColor("DoomControlAccentBrush"),
                    "Generate's enabled module switch draws the active launcher accent");
                check(ObsidianSkySwitch.OnContent?.ToString() == Strings["SwitchOn"]
                    && ObsidianMusicSwitch.OffContent?.ToString() == Strings["SwitchOff"],
                    "Generate module states use the launcher language");
                check(new[] { ObsidianBasicsCard, ObsidianArchitectureCard, ObsidianCombatCard }.All(HasSharedCardSurface)
                    && BrushColor("DoomSurfaceElevatedBrush") != BrushColor("DoomPageBackgroundBrush"),
                    "Generate uses the shared borderless card surface");
                check(RandomizeObsidianButton.BorderThickness == new Thickness(0)
                    && FindDescendant<ContentPresenter>(GenerateObsidianButton, "ContentPresenter") is { } generateButtonChrome
                    && (generateButtonChrome.BorderThickness == new Thickness(0)
                        || generateButtonChrome.BorderBrush is SolidColorBrush { Color.A: 0 }),
                    "Regular and accent buttons in Generate have no outline");
                if (columns != 2) await CapturePolishAsync(Path.Combine(screenshots, $"generate-responsive-{width}.png"), 1);
            }
            await ShowAsync(LibrarySection.Home, 520);
            CheckHomeChrome(520);
            check(Grid.GetRow(PageSearchControls) != Grid.GetRow(PageTools),
                "Narrow Home puts search and tile size together below the toolbar actions");
            await CapturePolishAsync(Path.Combine(screenshots, "home-responsive-520.png"), 2, preserveNativePixels: false);
        }
        finally
        {
            HomeScrollViewer.VerticalScrollBarVisibility = originalScrollBarVisibility;
            foreach (var (gameId, value) in originalLastPlayed)
                await SetLastPlayedAsync(gameId, value);
            foreach (var (heroId, originalIds) in originalScreenshots)
            {
                var currentHeroMedia = await library.LoadGameMediaAsync(heroId);
                foreach (var added in currentHeroMedia.Screenshots.Where(item => !originalIds.Contains(item.FileId)))
                    await library.RemoveScreenshotAsync(heroId, added.FileId);
            }
            Width = originalWidth;
            window.Resize(originalWindowSize);
            ViewModel.DiscoverItems.Clear();
            foreach (var item in items) ViewModel.DiscoverItems.Add(item);
            ViewModel.SetSection(originalSection);
            RestoreActiveNavigationSelection();
            UpdateLayout();
            ApplyResponsiveLayout();
            await layout();
        }
    }


    private static bool IsFourByThree(Windows.Foundation.Rect frame, double tolerance = 1) =>
        frame.Height > 0 && Math.Abs(frame.Width - frame.Height * ArtworkViewport.DoomAspectRatio) < tolerance;

    private async Task VerifyTitleArtworkAsync(string root, string screenshots, int gameId, Action<bool,string> check, Func<Task> layout)
    {
        var library = _app.NativeLibraryService;
        var original = await library.LoadGameMediaAsync(gameId);
        var originalEntry = await library.LoadGameAsync(gameId);
        var originalFinished = ViewModel.SelectedGame.IsFinished;
        var longDescription = string.Join(Environment.NewLine, Enumerable.Range(1, 7)
            .Select(number => $"Description line {number}.\tThis line is long enough to wrap naturally in the compact sidebar."));
        var titleFile = Path.Combine(root, "wide-title-fixture.png");
        var screenshotFile = Path.Combine(root, "wide-screenshot-fixture.png");
        var vgaFile = Path.Combine(root, "vga-title-fixture.png");
        var portraitFile = Path.Combine(root, "portrait-title-fixture.png");
        WriteArtwork(titleFile, 640, 200);
        WriteArtwork(vgaFile, 320, 200);
        WriteArtwork(portraitFile, 200, 320);
        File.Copy(titleFile, screenshotFile);
        var artworkFrame = (Border)LibraryDetailsPane.FindName("ArtworkFrame");
        var viewport = (ArtworkViewport)LibraryDetailsPane.FindName("DetailsArtworkViewport");
        var image = (Image)viewport.Children[0];
        bool WithinDisplayPixel(double actual, double expected) =>
            Math.Abs(actual - expected) <= 1 / viewport.XamlRoot.RasterizationScale + 1e-6;

        async Task SelectFixtureAsync()
        {
            await ViewModel.RefreshAsync();
            ViewModel.SelectGame(gameId);
            SyncSelection();
            ((ScrollViewer)LibraryDetailsPane.FindName("DetailsScroll")).ChangeView(null, 0, null, true);
            await layout();
        }
        async Task<string> CaptureArtworkAsync(string name)
        {
            var expected = ViewModel.SelectedGame.CurrentImage.UriSource;
            for (var attempt = 0; attempt < 80 && (viewport.Source is not { PixelWidth: > 0 } ready || ready.UriSource != expected); attempt++)
                await Task.Delay(25);
            await layout();
            var path = Path.Combine(screenshots, name + ".png");
            await CapturePolishAsync(path, 1, artworkFrame);
            return path;
        }

        async Task VerifyWideArtworkAsync(string name)
        {
            var path = await CaptureArtworkAsync(name);
            var left = image.TransformToVisual(viewport).TransformPoint(default).X;
            var frame = ((RectangleGeometry)viewport.Clip).Rect;
            check(viewport.IsTitleArtwork && IsFourByThree(frame) && image.ActualWidth > frame.Width && left < frame.X
                && WithinDisplayPixel(left + image.ActualWidth / 2, frame.X + frame.Width / 2)
                && WithinDisplayPixel(image.ActualHeight, frame.Height),
                "Wide title artwork fills a centered 4:3 frame and clips equally on both sides");

            using var screenshot = new System.Drawing.Bitmap(path);
            var centerRow = screenshot.Height / 2;
            var marker = System.Drawing.Color.Beige.ToArgb();
            var croppedEdge = System.Drawing.Color.IndianRed.ToArgb();
            var firstMarker = -1;
            var lastMarker = -1;
            var edgeVisible = false;
            for (var x = 0; x < screenshot.Width; x++)
            {
                var pixel = screenshot.GetPixel(x, centerRow).ToArgb();
                if (pixel == croppedEdge) edgeVisible = true;
                if (pixel != marker) continue;
                if (firstMarker < 0) firstMarker = x;
                lastMarker = x;
            }
            // The compositor can round the image and snapshot bounds independently at high DPI.
            // The geometry check above still constrains layout to one physical pixel.
            var rasterOffset = Math.Abs((firstMarker + lastMarker) / 2.0 - (screenshot.Width - 1) / 2.0);
            check(firstMarker >= 0 && lastMarker > firstMarker && !edgeVisible && rasterOffset <= 2,
                $"The rendered crop centers its marker within two raster pixels ({rasterOffset:F1}) and removes both colored edges");
        }

        try
        {
            await library.UpdateGameAsync(originalEntry with { Description = longDescription });
            await library.SetTitleArtworkAsync(gameId, titleFile);
            await library.AddScreenshotsAsync(gameId, [screenshotFile]);
            await SelectFixtureAsync();
            var description = (TextBlock)LibraryDetailsPane.FindName("DetailDescription");
            var readMore = (Button)LibraryDetailsPane.FindName("ReadMoreButton");
            check(description.MaxLines == 4 && description.IsTextTrimmed && readMore.Visibility == Visibility.Visible,
                "A long description is truncated at four rendered lines and offers Read more");
            check(description.Text.IndexOfAny(['\r', '\n', '\t']) < 0 && readMore.Padding.Left >= 10 && readMore.Padding.Right >= 10,
                "The description preview collapses whitespace and Read more has horizontal padding");
            check(readMore.Content is TextBlock { Foreground: SolidColorBrush readMoreText }
                && readMoreText.Color == Microsoft.UI.Colors.White && readMore.Background is SolidColorBrush readMoreBackground
                && readMoreBackground.Color.A > 0,
                "Read more uses a filled button with a white label");
            ReadMoreButton_Click(readMore, new RoutedEventArgs());
            for (var attempt = 0; attempt < 40 && _activeThemedDialog is null; attempt++) await Task.Delay(25);
            var lightbox = _activeThemedDialog;
            check(lightbox?.Content is ScrollViewer { Content: TextBlock { Text: var fullDescription } }
                && fullDescription == DatabaseTextSanitizer.Multiline(longDescription) && fullDescription.Contains(Environment.NewLine),
                "Read more displays the full description in a scrollable lightbox");
            lightbox!.Hide();
            await layout();
            if (!originalFinished) await ViewModel.SetFinishedAsync(gameId, true);
            await layout();
            var finishedFill = (Border)LibraryDetailsPane.FindName("FinishedActionFill");
            var finishedGlyph = (Microsoft.UI.Xaml.Shapes.Path)LibraryDetailsPane.FindName("FinishedActionGlyph");
            check(finishedFill.Visibility == Visibility.Visible && finishedFill.Opacity == 1
                && (finishedFill.Background as SolidColorBrush)?.Color == BrushColor("DoomFinishedBrush")
                && (finishedGlyph.Stroke as SolidColorBrush)?.Color == Microsoft.UI.Colors.White,
                "The active sidebar Finished button uses the shared green and white glyph");
            await VerifyWideArtworkAsync("title-artwork-height-crop");
            var leftEdge = artworkFrame.TransformToVisual(LibraryDetailsPane).TransformPoint(default).X;
            var rightEdge = LibraryDetailsPane.ActualWidth - leftEdge - artworkFrame.ActualWidth;
            var frameWidth = ((RectangleGeometry)viewport.Clip).Rect.Width;
            check(WithinDisplayPixel(LibraryDetailsPane.ActualWidth, 360) && leftEdge <= 2 && rightEdge <= 2
                && WithinDisplayPixel(frameWidth, artworkFrame.ActualWidth),
                    $"The fixed detail pane has edge-to-edge title artwork ({LibraryDetailsPane.ActualWidth:F2} DIP, edges {leftEdge:F2}/{rightEdge:F2} DIP, artwork {frameWidth:F2}/{artworkFrame.ActualWidth:F2} DIP)");
            var meta = (Grid)LibraryDetailsPane.FindName("DetailsCardMetadata");
            var collection = (TextBlock)LibraryDetailsPane.FindName("DetailsCollections");
            check(meta.Children.Count == 4 && collection.Text == ViewModel.SelectedGame.TagsText
                && ((TextBlock)LibraryDetailsPane.FindName("DetailsReleaseDate")).Text == ViewModel.SelectedGame.ReleaseDate
                && ((TextBlock)LibraryDetailsPane.FindName("DetailsLevelCount")).Text == ViewModel.SelectedGame.TileMapCount,
                "The details card places category, date, collections and level count in one metadata row");
            await CapturePolishAsync(Path.Combine(screenshots, "detail-sidebar.png"), 1, LibraryDetailsPane);
            var originalWidth = artworkFrame.Width;
            var originalHeight = artworkFrame.Height;
            try
            {
                // The hosted Windows runner exposed rounding at this odd pixel height.
                artworkFrame.Width = 296;
                artworkFrame.Height = 161;
                await VerifyWideArtworkAsync("title-artwork-height-crop-runner-size");
            }
            finally
            {
                artworkFrame.Width = originalWidth;
                artworkFrame.Height = originalHeight;
            }

            ViewModel.SelectedGame.ShowNextImage();
            await CaptureArtworkAsync("sidebar-screenshot-4x3");
            var screenshotFrame = ((RectangleGeometry)viewport.Clip).Rect;
            var screenshotLeft = image.TransformToVisual(viewport).TransformPoint(default).X;
            check(!viewport.IsTitleArtwork && IsFourByThree(screenshotFrame) && image.ActualWidth > screenshotFrame.Width
                && WithinDisplayPixel(image.ActualHeight, screenshotFrame.Height)
                && WithinDisplayPixel(image.ActualHeight, image.ActualWidth * 200 / 640)
                && WithinDisplayPixel(screenshotLeft + image.ActualWidth / 2, screenshotFrame.X + screenshotFrame.Width / 2),
                "Sidebar screenshots fill the fixed 4:3 frame with a centered crop and no pixel-aspect correction");
            var screenshotButton = (Button)LibraryDetailsPane.FindName("SidebarScreenshotButton");
            check(screenshotButton.Visibility == Visibility.Visible, "The sidebar screenshot exposes a clickable lightbox and a context flyout");
            ((IInvokeProvider)new ButtonAutomationPeer(screenshotButton).GetPattern(PatternInterface.Invoke)).Invoke();
            for (var attempt = 0; attempt < 80 && _activeThemedDialog is null; attempt++) await Task.Delay(25);
            var screenshotDialog = _activeThemedDialog!;
            check(screenshotDialog.Content is Image { Stretch: Stretch.Uniform, Source: BitmapImage screenshotBitmap }
                && screenshotBitmap.UriSource == viewport.Source?.UriSource,
                "The screenshot lightbox shows the current full image without sidebar cropping");
            await CapturePolishAsync(Path.Combine(screenshots, "sidebar-screenshot-lightbox.png"), 1, screenshotDialog);
            screenshotDialog.Hide();
            await layout();
            var screenshotMenu = (MenuFlyout)screenshotButton.ContextFlyout;
            screenshotMenu.ShowAt(screenshotButton);
            await layout();
            var deleteScreenshot = screenshotMenu.Items.OfType<MenuFlyoutItem>().Single(item => item.Text == Strings["DeleteScreenshot"]);
            check(deleteScreenshot.IsEnabled, "The screenshot context menu offers Delete screenshot");
            ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(deleteScreenshot).GetPattern(PatternInterface.Invoke)).Invoke();
            for (var attempt = 0; attempt < 80 && _activeThemedDialog?.PrimaryButtonText != Strings["DeleteScreenshot"]; attempt++) await Task.Delay(25);
            var deleteDialog = _activeThemedDialog!;
            await layout();
            ((IInvokeProvider)new ButtonAutomationPeer(FindDescendant<Button>(deleteDialog, "PrimaryButton")!).GetPattern(PatternInterface.Invoke)).Invoke();
            for (var attempt = 0; attempt < 80 && ViewModel.SelectedGame.ScreenshotPaths.Count > original.Screenshots.Count; attempt++) await Task.Delay(25);
            check((await library.LoadGameMediaAsync(gameId)).Screenshots.Select(screenshot => screenshot.FileId)
                    .SequenceEqual(original.Screenshots.Select(screenshot => screenshot.FileId)) && ViewModel.SelectedGame.GameFileId == gameId,
                "Confirming screenshot deletion removes only the displayed capture and keeps the mod selected");

            await library.AddScreenshotsAsync(gameId, [screenshotFile, vgaFile, portraitFile]);
            var screenshotsWithBatch = (await library.LoadGameMediaAsync(gameId)).Screenshots;
            var removed = screenshotsWithBatch.Skip(original.Screenshots.Count).Take(2).ToArray();
            var kept = screenshotsWithBatch.Where(item => !removed.Contains(item)).ToArray();
            await SelectFixtureAsync();
            ViewModel.SelectedGame.ShowNextImage();
            await layout();
            screenshotMenu.ShowAt(screenshotButton);
            await layout();
            var deleteMultiple = screenshotMenu.Items.OfType<MenuFlyoutItem>().Single(item => item.Text == Strings["DeleteMultipleScreenshots"]);
            check(deleteMultiple.IsEnabled, "The screenshot context menu opens a multi-selection gallery");
            ((IInvokeProvider)new MenuFlyoutItemAutomationPeer(deleteMultiple).GetPattern(PatternInterface.Invoke)).Invoke();
            for (var attempt = 0; attempt < 80 && _activeThemedDialog?.Title as string != Strings["DeleteMultipleScreenshots"]; attempt++)
                await Task.Delay(25);
            var batchDialog = _activeThemedDialog!;
            await layout();
            var thumbnails = FindDescendant<GridView>(batchDialog, "ScreenshotDeletionGrid")!;
            for (var attempt = 0; attempt < 80 && !VisualDescendants<Image>(thumbnails).Any(photo => photo.Source is BitmapImage { PixelWidth: > 0 }); attempt++)
                await Task.Delay(25);
            check(!batchDialog.IsPrimaryButtonEnabled && thumbnails.SelectionMode == ListViewSelectionMode.Multiple
                && thumbnails.Items.Count == screenshotsWithBatch.Count
                && VisualDescendants<Image>(thumbnails).Any(photo => photo.Source is BitmapImage { PixelWidth: > 0 }),
                "The screenshot gallery loads thumbnails, excludes title artwork and requires a selection");
            var removedIds = removed.Select(item => item.FileId).ToHashSet();
            foreach (var choice in thumbnails.Items.OfType<ScreenshotDeletionChoice>().Where(item => item.FileId is { } id && removedIds.Contains(id)))
                thumbnails.SelectedItems.Add(choice);
            await layout();
            check(batchDialog.IsPrimaryButtonEnabled && batchDialog.PrimaryButtonText == _app.Localization.Format("DeleteScreenshotSelectionCount", 2),
                "The screenshot gallery counts both selected captures");
            await CapturePolishAsync(Path.Combine(screenshots, "sidebar-screenshot-selection.png"), 1, batchDialog);
            ((IInvokeProvider)new ButtonAutomationPeer(FindDescendant<Button>(batchDialog, "PrimaryButton")!).GetPattern(PatternInterface.Invoke)).Invoke();
            var deletionWait = System.Diagnostics.Stopwatch.StartNew();
            while (ViewModel.SelectedGame.ScreenshotPaths.Count != kept.Length && deletionWait.Elapsed < TimeSpan.FromSeconds(30))
                await Task.Delay(50);
            check(removed.Length == 2 && removed.All(item => !File.Exists(item.FullPath)) && kept.All(item => File.Exists(item.FullPath))
                && (await library.LoadGameMediaAsync(gameId)).Screenshots.Select(item => item.FileId).SequenceEqual(kept.Select(item => item.FileId))
                && ViewModel.SelectedGame.GameFileId == gameId && ViewModel.SelectedGame.ScreenshotPaths.Count == kept.Length,
                "Batch screenshot deletion removes only selected captures, preserves their neighbors and refreshes the same mod");

            await library.SetTitleArtworkAsync(gameId, vgaFile);
            await SelectFixtureAsync();
            await CaptureArtworkAsync("title-artwork-vga-aspect");
            var frame = ((RectangleGeometry)viewport.Clip).Rect;
            check(viewport.CorrectDoomPixels && viewport.IsTitleArtwork && IsFourByThree(frame)
                && WithinDisplayPixel(image.ActualWidth, frame.Width) && WithinDisplayPixel(image.ActualHeight, frame.Height),
                "Classic 320×200 title artwork receives the 320×240 VGA correction without cropping");

            await library.SetTitleArtworkAsync(gameId, portraitFile);
            await SelectFixtureAsync();
            await CaptureArtworkAsync("title-artwork-portrait-crop");
            frame = ((RectangleGeometry)viewport.Clip).Rect;
            var top = image.TransformToVisual(viewport).TransformPoint(default).Y;
            check(viewport.IsTitleArtwork && IsFourByThree(frame) && image.ActualHeight > frame.Height
                && WithinDisplayPixel(image.ActualWidth, frame.Width) && top < frame.Y
                && WithinDisplayPixel(top + image.ActualHeight / 2, frame.Y + frame.Height / 2),
                "Portrait title artwork fills the 4:3 frame without distortion and clips vertically");
        }
        finally
        {
            if (!originalFinished) await ViewModel.SetFinishedAsync(gameId, false);
            await library.UpdateGameAsync(originalEntry);
            var current = await library.LoadGameMediaAsync(gameId);
            var existingScreenshots = original.Screenshots.Select(screenshot => screenshot.FileId).ToHashSet();
            foreach (var screenshot in current.Screenshots.Where(screenshot => !existingScreenshots.Contains(screenshot.FileId)))
                await library.RemoveScreenshotAsync(gameId, screenshot.FileId);
            await library.RemoveTitleArtworkAsync(gameId);
            await SelectFixtureAsync();
        }
    }

    private static void WriteArtwork(string path, int width, int height)
    {
        using var bitmap = new System.Drawing.Bitmap(width, height);
        using var graphics = System.Drawing.Graphics.FromImage(bitmap);
        graphics.Clear(System.Drawing.Color.CadetBlue);
        graphics.FillRectangle(System.Drawing.Brushes.IndianRed, 0, 0, width / 5, height);
        graphics.FillRectangle(System.Drawing.Brushes.IndianRed, width * 4 / 5, 0, width / 5, height);
        graphics.FillEllipse(System.Drawing.Brushes.Beige, width / 2 - 60, 40, 120, 120);
        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }

    private async Task VerifySharedTableLayoutsAsync(string screenshots, Action<bool,string> check, Func<Task> layout)
    {
        var oldWidth = Width;
        var window = _app.MainWindow!.AppWindow;
        var oldWindowSize = window.Size;
        var oldSelection = ViewModel.SelectedGame.GameFileId;
        var oldCollectionList = _showCollectionDetailList;
        var oldLibraryList = _showList;
        if (!oldLibraryList) ViewModeButton_Click(this, new RoutedEventArgs());
        var collection = ViewModel.CollectionGroups.First(group => group.Title == "Classic campaigns");
        try
        {
            foreach (var (width, theme) in new[] { (760, "windows-3.11"), (1024, "Light"), (1600, "Dark") })
            {
                ThemeManager.Apply(this, theme);
                window.Resize(new Windows.Graphics.SizeInt32(
                    (int)Math.Ceiling(width * XamlRoot.RasterizationScale), oldWindowSize.Height));
                Width = width;
                ViewModel.SetSection(LibrarySection.Library);
                ApplyResponsiveLayout();
                await layout();
                var libraryRow = FindDescendants<Grid>(GameList, "").First(grid => grid.Tag is "LibraryColumnGrid");
                CheckColumns(LibraryHeaderColumns, libraryRow, "Library", width, theme);

                ViewModel.SetSection(LibrarySection.Collections);
                _showCollectionDetailList = false;
                OpenCollectionGroup(collection);
                ApplyResponsiveLayout();
                await layout();
                var leading = CollectionDetailHeading.TransformToVisual(CollectionToolbarHost).TransformPoint(default);
                var trailing = CollectionToolbarTrailing.TransformToVisual(CollectionToolbarHost).TransformPoint(default);
                var actions = CollectionActionToolbar.TransformToVisual(CollectionToolbarHost).TransformPoint(default);
                var view = CollectionsViewTools.TransformToVisual(CollectionToolbarHost).TransformPoint(default);
                var contentTop = CollectionDetailHost.TransformToVisual(CollectionToolbarHost).TransformPoint(default).Y;
                var stacked = CollectionToolbarHost.ActualWidth < 980;
                var splitGroups = CollectionToolbarHost.ActualWidth < 790;
                check(CollectionOverviewActions.Visibility == Visibility.Collapsed && CollectionActionToolbar.Visibility == Visibility.Visible
                    && CollectionSortOrderBox.Visibility == Visibility.Visible && CollectionDetailTileSizeSlider.Visibility == Visibility.Visible
                    && CollectionTileSizeSlider.Visibility == Visibility.Collapsed
                    && CollectionManagementButton.Flyout is MenuFlyout menu && menu.Items.Count == 4
                    && trailing.X >= -1 && trailing.X + CollectionToolbarTrailing.ActualWidth <= CollectionToolbarHost.ActualWidth + 1
                    && (stacked ? trailing.Y >= leading.Y + CollectionDetailHeading.ActualHeight
                        : trailing.X >= leading.X + CollectionDetailHeading.ActualWidth)
                    && (splitGroups ? view.Y >= actions.Y + CollectionActionToolbar.ActualHeight
                        : view.X >= actions.X + CollectionActionToolbar.ActualWidth)
                    && view.Y + CollectionsViewTools.ActualHeight < contentTop
                    && actions.Y + CollectionActionToolbar.ActualHeight < contentTop,
                    $"Collection actions and view controls stay grouped and inside the toolbar at {width} DIP");
                if (width == 760 || width == 1600)
                    await CapturePolishAsync(Path.Combine(screenshots, $"collection-toolbar-{width}.png"), 1);
                if (width == 1600)
                    await VerifyCollectionAddModAsync(CollectionGridDetailsPane, "tiles");
                _showCollectionDetailList = true;
                OpenCollectionGroup(collection);
                ApplyResponsiveLayout();
                await layout();
                var header = FindDescendants<Grid>(CollectionDetailListHost, "").First(grid =>
                    grid.Tag is "CollectionColumnGrid" && grid.Children.OfType<TextBlock>().Any(label => label.Text == Strings["Artwork"]));
                var row = FindDescendants<Grid>(CollectionDetailGameList, "").First(grid => grid.Tag is "CollectionColumnGrid");
                CheckColumns(header, row, "Collections", width, theme);
                if (width == 1600)
                    await VerifyCollectionAddModAsync(CollectionListDetailsPane, "list");
                await CapturePolishAsync(Path.Combine(screenshots, $"collections-table-{theme}-{width}.png"), 1);
            }
        }
        finally
        {
            _selectedCollectionGroup = null;
            _showCollectionDetailList = oldCollectionList;
            UpdateCollectionsViewControls();
            ThemeManager.Apply(this, "Dark");
            Width = oldWidth;
            window.Resize(oldWindowSize);
            ViewModel.SetSection(LibrarySection.Library);
            if (!oldLibraryList) ViewModeButton_Click(this, new RoutedEventArgs());
            ViewModel.SelectGame(oldSelection);
            SyncSelection();
            ApplyResponsiveLayout();
            await layout();
        }

        async Task VerifyCollectionAddModAsync(GameDetailsPane pane, string view)
        {
            var selection = ViewModel.SelectedGame.GameFileId;
            var button = (Button)pane.FindName("FooterAddModButton");
            ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
            for (var attempt = 0; attempt < 80 && _activeThemedDialog is null; attempt++)
                await Task.Delay(25);
            var dialog = _activeThemedDialog;
            try
            {
                var order = dialog is null ? null : FindDescendant<ListView>(dialog, "ModLoadOrderList");
                check(order?.Items.OfType<LaunchModRow>().Any(row => row.Id == selection) == true,
                    $"Add mod in collection {view} opens the selected mod's load order");
            }
            finally
            {
                dialog?.Hide();
                await layout();
            }
        }

        void CheckColumns(Grid header, Grid row, string section, int width, string theme)
        {
            var rowOrigin = row.TransformToVisual(header).TransformPoint(default).X;
            var tolerance = 1 / XamlRoot.RasterizationScale + .1;
            check(ReferenceEquals(TableColumns.GetLayout(header), TableColumns.GetLayout(row))
                && header.ColumnDefinitions.Count == row.ColumnDefinitions.Count
                && Math.Abs(rowOrigin + row.Padding.Left - header.Padding.Left) <= tolerance
                && header.ColumnDefinitions.Zip(row.ColumnDefinitions).All(columns =>
                    Math.Abs(columns.First.ActualWidth - columns.Second.ActualWidth) <= tolerance),
                $"{section} header and row share the same column boundaries at {width} DIP, {XamlRoot.RasterizationScale:P0}, {theme}");
            check((LibraryToolsButton.CornerRadius.TopLeft > 0) == (theme != "windows-3.11")
                && UsesButtonCorners(header, row),
                $"{section} uses button corners for the table header and row highlights in {theme}");
        }
    }

    private bool UsesButtonCorners(Grid header, Grid row)
    {
        var radius = LibraryToolsButton.CornerRadius;
        var surface = (header.Parent as Grid)?.Children.OfType<Border>().SingleOrDefault();
        for (var parent = VisualTreeHelper.GetParent(row); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is Microsoft.UI.Xaml.Controls.Primitives.ListViewItemPresenter presenter)
                return surface?.CornerRadius == radius && row.CornerRadius == radius
                    && presenter.CornerRadius == radius && TableRowHover.GetIsEnabled(row);
        }
        return false;
    }

    private async Task VerifyLibraryTableAppearanceAsync(string screenshots, Action<bool,string> check, Func<Task> layout)
    {
        await layout();
        var results = new List<(bool Passed, string Label)>();
        void Verify(bool passed, string label) => results.Add((passed, label));
        var header = LibraryHeaderColumns;
        var row = FindDescendants<Grid>(GameList, "").First(grid => grid.Tag is "LibraryColumnGrid");
        Verify(row.BackgroundTransition?.Duration == TimeSpan.FromMilliseconds(300),
            "Library table rows use the native 300 ms hover transition");
        Verify(header.ColumnDefinitions.Count == 10 && row.ColumnDefinitions.Count == 10
            && !ColumnLayout.VisibleColumns.Contains("Downloaded") && CollectionColumnLayout.AvailableColumns.Contains("Downloaded"),
            "Downloaded is removed from the Library table and retained in the independent Collections layout");

        double Left(FrameworkElement element) => element.TransformToVisual(this).TransformPoint(default).X;
        double Center(FrameworkElement element) => Left(element) + element.ActualWidth / 2;
        FrameworkElement Cell(int column) => row.Children.OfType<FrameworkElement>().First(element => Grid.GetColumn(element) == column);
        var artworkLabel = header.Children.OfType<TextBlock>().First();
        Verify(artworkLabel.TextAlignment == TextAlignment.Center && Math.Abs(Center(artworkLabel) - Center(Cell(0))) < 1,
            $"Artwork label and thumbnail share their column center ({Center(artworkLabel):F2} and {Center(Cell(0)):F2})");
        Verify(FindDescendant<ArtworkViewport>(Cell(0))?.Clip is RectangleGeometry artworkFrame && IsFourByThree(artworkFrame.Rect),
            "Library list renders its title artwork inside a 4:3 frame");
        var finished = (CheckBox)Cell(8);
        var box = FindDescendant<Microsoft.UI.Xaml.Shapes.Rectangle>(finished, "NormalRectangle")!;
        var centeredHeaders = new[] { MapsHeader, RatingHeader, PlaytimeHeader, FinishedHeader };
        var centerOffsets = centeredHeaders.Select(button => Center(button) - Center(button == FinishedHeader ? box : Cell(Grid.GetColumn(button)))).ToArray();
        Verify(centeredHeaders.All(button => button.HorizontalContentAlignment == HorizontalAlignment.Center)
            && centerOffsets.All(offset => Math.Abs(offset) < 1)
            && new[] { 4, 5, 7 }.All(column => Cell(column) is TextBlock { TextAlignment: TextAlignment.Center }),
            "Maps, Rating, Playtime and the actual Finished glyph are centered on their headers (" + string.Join(", ", centerOffsets) + ")");
        var leftOffsets = new[] { TitleHeader, AuthorHeader, ReleaseDateHeader, SourcePortHeader }.Select(button =>
            Left(FindDescendant<ContentPresenter>(button, "ContentPresenter")!) + button.Padding.Left - Left(Cell(Grid.GetColumn(button)))).ToArray();
        Verify(leftOffsets.All(offset => Math.Abs(offset) < 1),
            "Text headers start at the same position as the text below them (" + string.Join(", ", leftOffsets) + ")");

        var titlePresenter = FindDescendant<ContentPresenter>(TitleHeader, "ContentPresenter")!;
        var oldChecked = finished.IsChecked;
        var oldBadgeVisibility = AchievementBadge.Visibility;
        var oldBadgeValue = AchievementBadge.Value;
        var oldOffset = HeaderScrollViewer.HorizontalOffset;
        try
        {
            var normalTitleColor = (titlePresenter.Foreground as SolidColorBrush)?.Color;
            finished.IsChecked = true;
            await layout();
            Verify(box.Stroke is SolidColorBrush { Color.A: 0 }, "Checked Finished box uses no accent border");
            var headerHover = VisualStateManager.GoToState(TitleHeader, "PointerOver", false);
            var finishedHover = VisualStateManager.GoToState(finished, "CheckedPointerOver", false);
            AchievementBadge.Value = 3;
            AchievementBadge.Visibility = Visibility.Visible;
            await layout();
            Verify(headerHover && titlePresenter.Background is SolidColorBrush { Color.A: 0 }
                && (titlePresenter.Foreground as SolidColorBrush)?.Color == normalTitleColor && TitleHeader.UseSystemFocusVisuals,
                "Native header hover leaves its background and text unchanged while preserving keyboard focus styling");
            Verify(finishedHover && box.Stroke is SolidColorBrush { Color.A: 0 }
                && box.Fill is SolidColorBrush fill && fill.Color == BrushColor("DoomFinishedBrush"),
                "Native Finished hover leaves the checkmark on a green fill without a blue border");
            Verify(new[] { "", "PointerOver", "Pressed" }.All(suffix =>
                    BrushColor("ToggleButtonForegroundChecked" + suffix) == Microsoft.UI.Colors.White
                    && BrushColor("AccentButtonForeground" + suffix) == Microsoft.UI.Colors.White),
                "Checked filters and filled accent buttons keep white text in all interactive states");
            await CapturePolishAsync(Path.Combine(screenshots, "library-table-and-achievements.png"), 1);
            if (HeaderScrollViewer.ScrollableWidth > 0)
            {
                HeaderScrollViewer.ChangeView(HeaderScrollViewer.ScrollableWidth, null, null, true);
                await layout();
                await CapturePolishAsync(Path.Combine(screenshots, "library-table-finished.png"), 1);
            }
        }
        finally
        {
            HeaderScrollViewer.ChangeView(oldOffset, null, null, true);
            VisualStateManager.GoToState(TitleHeader, "Normal", false);
            finished.IsChecked = oldChecked;
            AchievementBadge.Value = oldBadgeValue;
            AchievementBadge.Visibility = oldBadgeVisibility;
        }
        var window = _app.MainWindow!.AppWindow;
        var oldWindowSize = window.Size;
        var oldWidth = Width;
        var oldSelectedId = ViewModel.SelectedGame.GameFileId;
        try
        {
            async Task ResizeTableAsync(int width)
            {
                window.Resize(new Windows.Graphics.SizeInt32((int)Math.Ceiling(width * XamlRoot.RasterizationScale), oldWindowSize.Height));
                Width = width;
                UpdateLayout();
                ApplyResponsiveLayout();
                await layout();
            }

            await ResizeTableAsync(1920);
            var first = (LibraryItem)GameList.Items[0];
            GameList.ScrollIntoView(first, ScrollIntoViewAlignment.Leading);
            GameList.SelectedItem = first;
            await layout();
            Verify(HeaderScrollViewer.ScrollableWidth <= 1 && FindDescendant<ScrollViewer>(GameList)?.ScrollableWidth <= 1,
                "The full Library table fits a wide window without horizontal scrolling");
            var selectedRow = (FrameworkElement)GameList.ContainerFromItem(first);
            var path = Path.Combine(screenshots, "library-table-aligned.png");
            await CapturePolishAsync(path, 1, ListViewHost);
            using (var bitmap = new System.Drawing.Bitmap(path))
            {
                var scale = bitmap.Width / ListViewHost.ActualWidth;
                int LeftEdge(FrameworkElement element)
                {
                    var y = (int)Math.Round((element.TransformToVisual(ListViewHost).TransformPoint(default).Y + 7) * scale);
                    var inside = (int)Math.Round(12 * scale);
                    var fill = bitmap.GetPixel(inside, y);
                    var x = inside;
                    while (x > 0 && bitmap.GetPixel(x - 1, y) == fill) x--;
                    return x;
                }
                var headerEdge = LeftEdge(header);
                var rowEdge = LeftEdge(selectedRow);
                Verify(headerEdge > 0 && Math.Abs(headerEdge - rowEdge) <= 1,
                    $"The rendered header and selected row start on the same pixel ({headerEdge} and {rowEdge})");
            }
            await ResizeTableAsync(1024);
            Verify(HeaderScrollViewer.ScrollableWidth <= 1, "Compact columns fit the 1024 DIP Library window");
            await ResizeTableAsync(670);
            Verify(HeaderScrollViewer.ScrollableWidth > 1 && ReferenceEquals(GameList.SelectedItem, first),
                "A narrow Library keeps its readable column widths and selected entry");
        }
        finally
        {
            Width = oldWidth;
            window.Resize(oldWindowSize);
            ViewModel.SelectGame(oldSelectedId);
            SyncSelection();
            await layout();
        }
        var failures = results.Where(result => !result.Passed).Select(result => result.Label).ToArray();
        if (failures.Length > 0) check(false, string.Join(Environment.NewLine, failures));
        foreach (var result in results) check(result.Passed, result.Label);
    }

    private static void CheckModTile(FrameworkElement tile, LibraryItem item, Action<bool, string> check, string location)
    {
        var fields = new[] { "ModTileTitle", "ModTileAuthor", "ModTileYear", "ModTileMaps" }
            .Select(name => FindDescendant<TextBlock>(tile, name)).ToArray();
        check(fields.All(field => field is { ActualHeight: > 0 })
            && fields.Select(field => field!.Text).SequenceEqual(new[] { item.Title, item.Author, item.Year, item.TileMapCount })
            && fields[3]!.Parent is StackPanel levelFooter && levelFooter.Children.OfType<PathIcon>().Any()
            && fields[1]!.FontSize < fields[0]!.FontSize
            && fields[1]!.TransformToVisual(tile).TransformPoint(default).Y > fields[0]!.TransformToVisual(tile).TransformPoint(default).Y
            && Math.Abs(fields[2]!.TransformToVisual(tile).TransformPoint(default).Y
                - fields[3]!.TransformToVisual(tile).TransformPoint(default).Y) < 1,
            $"The {location} mod tile displays its title, smaller author and aligned year/map footer");
    }

    private async Task VerifyPackageUiAsync(string root, Action<bool, string> check, Func<Task> layout)
    {
        var screenshots = Path.Combine(root, "visual-qa");
        Directory.CreateDirectory(screenshots);
        var option = new CheckBox { Content = Strings["ExportScreenshots"], IsChecked = true };
        var previews = new CheckBox { Content = Strings["PackageMapPreviews"], IsChecked = true };
        var dialog = CreatePackageContentsDialog(Strings["ExportPackageContents"], Strings["PackageMapPreviews"], Strings["Continue"], option, previews);
        var opened = new TaskCompletionSource();
        dialog.Opened += (_, _) => opened.TrySetResult();
        var shown = dialog.ShowAsync();
        try
        {
            await opened.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await layout();
            check(UsesSecondaryAccent(option) && UsesSecondaryAccent(previews),
                "Checked package export options use the theme's secondary accent");
            await CapturePolishAsync(Path.Combine(screenshots, "package-option-accent.png"), 1, dialog);
            foreach (var state in new[] { "CheckedPointerOver", "CheckedPressed" })
            {
                var applied = VisualStateManager.GoToState(previews, state, false);
                await layout();
                check(applied && UsesSecondaryAccent(previews), $"Package options retain the secondary accent in {state}");
            }
        }
        finally
        {
            dialog.Hide();
            await shown;
        }

        var section = ViewModel.ActiveSection;
        ViewModel.SetSection(LibrarySection.Discover);
        await layout();
        try
        {
            var cover = Path.Combine(root, "package-cover-fixture.png");
            WriteArtwork(cover, 320, 240);
            await VerifyPackageSelectionArtworkAsync(cover, screenshots, check, layout);
        }
        finally
        {
            ViewModel.SetSection(section);
            RestoreActiveNavigationSelection();
            await layout();
        }
    }

    private static bool UsesSecondaryAccent(CheckBox checkBox) =>
        FindDescendant<Microsoft.UI.Xaml.Shapes.Rectangle>(checkBox, "NormalRectangle") is
            { Fill: SolidColorBrush fill, Stroke: SolidColorBrush stroke }
        && fill.Color == BrushColor("DoomAccentSecondaryBrush") && stroke.Color == fill.Color;

    private async Task VerifyPackageSelectionArtworkAsync(string coverPath, string screenshots, Action<bool, string> check, Func<Task> layout)
    {
        var oldItems = PackageSelector.ItemsSource;
        var oldSelection = PackageSelector.SelectedItem;
        const string collectionTitle = "Cacowards 2042";
        ViewModel.SetCollectionArtworkPaths(new Dictionary<string, string> { [collectionTitle] = coverPath });
        try
        {
            var catalog = DiscoverCatalogFeed.Parse(DiscoverCatalog.BuiltInFiles);
            var coveredCollection = catalog.First(item => item.Cover is not null && item.Entries.Length >= 2);
            var option = CreatePackageOption(new("fixture", collectionTitle, coveredCollection.Entries[..2]));
            var missing = CreatePackageOption(new("missing", "Missing", []));
            var catalogOption = CreatePackageOption(coveredCollection);
            check(string.Equals(option.Artwork.UriSource.LocalPath, Path.GetFullPath(coverPath), StringComparison.OrdinalIgnoreCase),
                $"Discover resolves the stored collection cover before rendering ({option.Artwork.UriSource})");
            check(missing.Artwork == LibraryGroup.CollectionPlaceholder,
                "Discover resolves the shared fallback when a package cover is missing");
            var years = catalog.Select(CreatePackageOption).ToArray();
            PackageSelector.ItemsSource = new[] { option, missing }.Concat(years).Append(catalogOption).ToArray();
            PackageSelector.SelectedItem = option;
            async Task<bool> WaitForLayoutAsync(Func<bool> ready)
            {
                for (var attempt = 0; attempt < 80; attempt++)
                {
                    DiscoverCollectionsPane.UpdateLayout();
                    await layout();
                    if (ready()) return true;
                    await Task.Delay(25);
                }
                return false;
            }

            bool HasSelectedArtwork(RepositoryPackageOption selected) =>
                PackageSelector.ContainerFromItem(selected) is ListViewItem container &&
                VisualDescendants<ArtworkViewport>(container).Any(image => image.Source == selected.Artwork);

            check(await WaitForLayoutAsync(() => HasSelectedArtwork(option)),
                "Discover shows the selected package cover before downloading");

            Border Marker(RepositoryPackageOption row) =>
                FindDescendant<Border>((ListViewItem)PackageSelector.ContainerFromItem(row), "PackageInstalledMarker")!;
            var accent = Marker(option);
            check(accent.Visibility == Visibility.Collapsed && Equals(RepositoryPackageAction.Content, Strings.ImportAction),
                "Discover retains Import while the archive count is unknown");
            option.UpdateInstalledCount(1, _app.Localization);
            missing.UpdateInstalledCount(0, _app.Localization);
            await layout();
            check(accent.Visibility == Visibility.Collapsed && Marker(missing).Visibility == Visibility.Collapsed
                && Equals(RepositoryPackageAction.Content, Strings["InstallMissingCollectionMods"]),
                "Discover offers Install missing mods for a partially installed collection");
            option.UpdateInstalledCount(2, _app.Localization);
            try
            {
                foreach (var theme in ThemeManager.GetAvailableThemes())
                {
                    ThemeManager.Apply(this, theme.Id);
                    await layout();
                    var symbol = (FontIcon)accent.Child;
                    check(accent.Visibility == Visibility.Visible
                        && accent.Background is SolidColorBrush fill && fill.Color == BrushColor("DoomControlAccentBrush")
                        && symbol.Foreground is SolidColorBrush glyph && Contrast(glyph.Color, fill.Color) >= 4.49
                        && accent.CornerRadius.TopLeft == (ThemeManager.Appearance.SquareCorners ? 0 : 11)
                        && ToolTipService.GetToolTip(accent) is string tooltip && tooltip == Strings.PackageFullyInstalled,
                        "Discover shows a localized, readable installed checkmark in " + theme.Name);
                }
            }
            finally { ThemeManager.Apply(this, _userState.Theme); }
            await layout();
            check(Equals(RepositoryPackageAction.Content, Strings["ShowInLibrary"]) && RepositoryPackageAction.IsEnabled,
                "Discover replaces Import with Show in library for a fully installed collection");
            await CapturePolishAsync(Path.Combine(screenshots, "discover-collection-installed.png"), 1, DiscoverCollectionsPane);
            option.UpdateInstalledCount(1, _app.Localization);
            await layout();
            check(accent.Visibility == Visibility.Collapsed && Equals(RepositoryPackageAction.Content, Strings["InstallMissingCollectionMods"]),
                "Discover restores Install missing mods when a local archive is no longer present");

            check(PackageSelector.ActualHeight > DiscoverCollectionsPane.ActualHeight / 2 &&
                  PackageSelector.ContainerFromIndex(4) is ListViewItem,
                "The collection list uses the available height and presents multiple rows without opening a picker");
            var archiveHeading = (FrameworkElement)DiscoverLoadingPanel.Parent;
            var headingMinimum = archiveHeading.MinHeight;
            var statusText = PackageListStatus.Text;
            double Top(FrameworkElement element) => element.TransformToVisual(DiscoverHost).TransformPoint(default).Y;
            var paneTop = Top(DiscoverCollectionsPane);
            var listHeight = PackageSelector.ActualHeight;
            var importBottom = Top(RepositoryPackageAction) + RepositoryPackageAction.ActualHeight;
            try
            {
                archiveHeading.MinHeight = archiveHeading.ActualHeight + 48;
                await layout();
                check(Math.Abs(Top(DiscoverCollectionsPane) - paneTop) < 1 && Math.Abs(PackageSelector.ActualHeight - listHeight) < 1,
                    "A taller archive heading leaves the collection sidebar in place");
                SetPackageListStatus("Checking installed archives…\nSecond line\nThird line");
                check(await WaitForLayoutAsync(() => PackageSelector.ActualHeight < listHeight
                    && Math.Abs(Top(RepositoryPackageAction) + RepositoryPackageAction.ActualHeight - importBottom) < 1),
                    "Wrapped status text takes space from the list while the import action stays pinned");
            }
            finally
            {
                archiveHeading.MinHeight = headingMinimum;
                SetPackageListStatus(statusText);
                await layout();
            }
            PackageSelector.SelectedItem = missing;
            check(await WaitForLayoutAsync(() => HasSelectedArtwork(missing))
                && RepositoryPackageAction.IsEnabled && Equals(RepositoryPackageAction.Content, Strings.ImportAction),
                "Changing the selected package updates the displayed cover and keeps import available");
            PackageSelector.SelectedItem = catalogOption;
            PackageSelector.ScrollIntoView(catalogOption);
            await LoadPackageCoverAsync(catalogOption, _loadCancellation.Token);
            check(await WaitForLayoutAsync(() => catalogOption.Artwork.PixelWidth > 0
                && catalogOption.Artwork.UriSource is null && HasSelectedArtwork(catalogOption)),
                "Discover decodes the published collection cover and updates the selected row");
            check(RepositoryPackageAction.ActualHeight > 0 && RepositoryPackageAction.IsEnabled,
                "The import action remains available at the end of the scrollable collection list");
            await CapturePolishAsync(Path.Combine(screenshots, "discover-package-covers.png"), 1, DiscoverCollectionsPane);
            await VerifyOpenInstalledCollectionAsync(check, layout);
        }
        finally
        {
            PackageSelector.ItemsSource = oldItems;
            PackageSelector.SelectedItem = oldSelection;
            ViewModel.SetCollectionArtworkPaths(_userState.CollectionArtworkPaths);
        }
    }

    private async Task VerifyOpenInstalledCollectionAsync(Action<bool, string> check, Func<Task> layout)
    {
        const string title = "Discover navigation fixture";
        var inputs = Path.Combine(GetPortableRoot(), "UIInputs");
        var source = Path.Combine(inputs, "discover-navigation-fixture.zip");
        File.Copy(Path.Combine(inputs, "ui-alpha.zip"), source);
        var imported = await _app.NativeLibraryService.ImportAsync(source);
        try
        {
            ViewModel.SetSection(LibrarySection.Collections);
            await ViewModel.RefreshAsync();
            var (_, archives) = await LoadPackageLibraryArchivesAsync(default);
            var archive = archives.Single(item => item.GameFileId == imported.GameFileId);
            var data = await File.ReadAllBytesAsync(archive.Path);
            var crc = new SharpCompress.Compressors.Deflate.CRC32();
            crc.SlurpBlock(data, 0, data.Length);
            var entry = new DiscoverEntry("Fixture", "", new(1, "fixture.zip", new string('0', 64), data.Length, unchecked((uint)crc.Crc32Result)));
            var option = CreatePackageOption(new("navigation-fixture", title, [entry]));
            ViewModel.SetSection(LibrarySection.Discover);
            var missing = entry with { Reference = entry.Reference with { Id = 2, ArchivePath = "missing.zip", Crc32 = entry.Reference.Crc32 ^ 1 } };
            var partial = CreatePackageOption(new("partial-install-fixture", title, [entry, missing]));
            PackageSelector.ItemsSource = new[] { partial };
            PackageSelector.SelectedItem = partial;
            _installedPackageFiles.Installed([archive.Path], new HashSet<long> { data.Length }, default);
            ApplyInstalledCounts([partial]);
            var install = ActivateRepositoryPackageAsync();
            for (var attempt = 0; attempt < 200 && _activeThemedDialog is null && !install.IsCompleted; attempt++)
                await Task.Delay(40);
            var preview = _activeThemedDialog ?? throw new InvalidOperationException("The missing-mod import dialog was not shown.");
            var expected = _app.Localization.Format("PackageIdGamesDownloads", 1);
            var listsOnlyMissing = preview.PrimaryButtonText == Strings["InstallMissingCollectionMods"]
                && preview.Content is ScrollViewer { Content: StackPanel options }
                && options.Children.OfType<TextBlock>().Any(label => label.Text.Contains(expected, StringComparison.Ordinal));
            preview.Hide();
            await install;
            check(listsOnlyMissing, "Discover passes only the missing archive to the package import dialog");

            PackageSelector.ItemsSource = new[] { option };
            PackageSelector.SelectedItem = option;
            _installedPackageFiles.Installed([archive.Path], new HashSet<long> { data.Length }, default);
            ApplyInstalledCounts([option]);
            check(Equals(RepositoryPackageAction.Content, Strings["ShowInLibrary"]),
                "Discover enables the library action using a verified fixture archive");
            await ActivateRepositoryPackageAsync();
            await layout();
            check(ViewModel.ActiveSection == LibrarySection.Collections && CollectionDetailHost.Visibility == Visibility.Visible
                && CollectionDetailTitle.Text == title && _selectedCollectionGroup!.Items.Single().GameFileId == archive.GameFileId
                && ShellNavigation.SelectedItem is NavigationViewItem { Tag: "Collections" },
                "Discover opens the corresponding Collection directly and links existing files when needed");
            var group = _selectedCollectionGroup;
            ViewModel.SetSection(LibrarySection.Discover);
            await ActivateRepositoryPackageAsync();
            await layout();
            check(ReferenceEquals(_selectedCollectionGroup, group) && ViewModel.ActiveSection == LibrarySection.Collections,
                "Discover opens an existing Collection without recreating it");
        }
        finally
        {
            ViewModel.SetSection(LibrarySection.Collections);
            CollectionBackButton_Click(this, new RoutedEventArgs());
            var existing = await _app.NativeLibraryService.LoadGameCollectionsAsync(imported.GameFileId);
            var tag = existing.Collections.FirstOrDefault(item => item.Name == title);
            if (tag is not null) await ViewModel.DeleteCollectionAsync(tag.TagId);
            await _app.NativeLibraryService.DeleteGameAsync(imported.GameFileId, deletePhysicalFiles: true);
            File.Delete(source);
            await ViewModel.RefreshAsync();
            _checkedArchiveRevision = null;
            ViewModel.SetSection(LibrarySection.Discover);
        }
    }

    private static Color BrushColor(string key) => ((SolidColorBrush)Application.Current.Resources[key]).Color;

    private static bool HasSharedCardSurface(Border? card) =>
        card is { Background: SolidColorBrush background }
        && background.Color == BrushColor("DoomSurfaceElevatedBrush")
        && card.BorderThickness == new Thickness(0);
    private static double Contrast(Color a,Color b)
    {
        double L(Color c) { double F(byte v) { var n=v/255d;return n<=.04045?n/12.92:Math.Pow((n+.055)/1.055,2.4); } return .2126*F(c.R)+.7152*F(c.G)+.0722*F(c.B); }
        var x=L(a);var y=L(b);return (Math.Max(x,y)+.05)/(Math.Min(x,y)+.05);
    }
    private async Task CapturePolishAsync(string file,double scale,FrameworkElement? target=null,bool preserveNativePixels=true)
    {
        target??=this;
        // Let theme/font and visual-state animations reach the compositor before
        // reading pixels; UpdateLayout alone does not wait for rendered frames.
        _app.MainWindow?.Activate();
        await Task.Delay(500);
        var bitmap=new RenderTargetBitmap();
        if(preserveNativePixels)await bitmap.RenderAsync(target);
        else await bitmap.RenderAsync(target,(int)Math.Round(target.ActualWidth*scale),(int)Math.Round(target.ActualHeight*scale));
        var buffer=await bitmap.GetPixelsAsync();var bytes=new byte[buffer.Length];
        using(var reader=DataReader.FromBuffer(buffer))reader.ReadBytes(bytes);
        using var stream=new InMemoryRandomAccessStream();
        var encoder=await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId,stream);
        var dpi=96*(preserveNativePixels?XamlRoot.RasterizationScale:scale);
        encoder.SetPixelData(BitmapPixelFormat.Bgra8,BitmapAlphaMode.Premultiplied,(uint)bitmap.PixelWidth,(uint)bitmap.PixelHeight,dpi,dpi,bytes);
        await encoder.FlushAsync();stream.Seek(0);var encoded=new byte[stream.Size];
        using(var reader=new DataReader(stream.GetInputStreamAt(0))){await reader.LoadAsync((uint)encoded.Length);reader.ReadBytes(encoded);}
        await File.WriteAllBytesAsync(file,encoded);
    }
}
