using System.Text.Json;
using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using DoomLauncher.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    // Opt-in native integration checks, executable only against an explicitly marked isolated fixture.
    private async Task RunNativeUiChecksAsync()
    {
        if (!Environment.GetCommandLineArgs().Contains("--ui-smoke-test")) return;
        var root = Environment.GetEnvironmentVariable("DOOMLAUNCHER_UI_TEST_ROOT");
        if (root is null || !File.Exists(Path.Combine(root, ".ui-test-instance"))
            || !Path.GetFullPath(GetPortableRoot()).TrimEnd('\\').Equals(Path.GetFullPath(root).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Native UI tests require an isolated marked installation.");
        var checks = new List<string>(); string? failure = null;
        void Check(bool condition, string label) { if (!condition) throw new InvalidOperationException(label); checks.Add(label); }
        var scenario = Environment.GetEnvironmentVariable("DOOMLAUNCHER_UI_TEST_SCENARIO");
        if (scenario is "discover-browser" or "maintenance")
        {
            try
            {
                if (scenario == "maintenance")
                    await CheckMaintenanceAsync(root, Check);
                else
                    for (var attempt = 0; attempt < 10; attempt++)
                        await CheckIdGamesBrowserAsync(root, Check);
            }
            catch (Exception error) { failure = error.ToString(); }
            await FinishNativeUiChecksAsync(root, checks, failure);
            return;
        }
        async Task Layout()
        {
            for (var index = 0; index < 3; index++)
            {
                var tick = new TaskCompletionSource();
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
                { GameList.UpdateLayout(); GameGrid.UpdateLayout(); tick.SetResult(); });
                await tick.Task;
            }
        }
        async Task Navigate(LibrarySection section)
        {
            ShellNavigation.SelectedItem = ShellNavigation.MenuItems.OfType<NavigationViewItem>()
                .Single(item => item.Tag?.ToString() == section.ToString());
            await Layout();
        }
        try
        {
            var appWindow = _app.MainWindow!.AppWindow;
            var display = Microsoft.UI.Windowing.DisplayArea.GetFromWindowId(
                appWindow.Id, Microsoft.UI.Windowing.DisplayAreaFallback.Primary);
            var workArea = display.WorkArea;
            Check(Math.Abs(appWindow.Position.X - display.OuterBounds.X - workArea.X - (workArea.Width - appWindow.Size.Width) / 2) <= 1
                && Math.Abs(appWindow.Position.Y - display.OuterBounds.Y - workArea.Y - (workArea.Height - appWindow.Size.Height) / 2) <= 1,
                "The first launcher window is centered in the active display work area");
            await CheckMaintenanceAsync(root, Check);
            var nativeTestScale = XamlRoot.RasterizationScale;
            _app.MainWindow!.AppWindow.Resize(new Windows.Graphics.SizeInt32((int)(1440*nativeTestScale),(int)(950*nativeTestScale)));
            await Layout();
            ApplyResponsiveLayout(); await Layout();
            // The workflow checks below exercise the shared inline details pane.
            // Hosted runners can constrain the native window below the requested
            // width; use an explicit fixture surface until the responsive matrix.
            Width = 1440; Height = 900;
            await Layout(); ApplyResponsiveLayout(); await Layout();
            Check(GameList.IsLoaded && LibraryDetailsPane.IsLoaded, "Native list and shared details are loaded");
            await VerifyAchievementOverlaysAsync(root, Check, Layout);
            await Navigate(LibrarySection.Achievements);
            await VerifyAchievementArtworkAsync(root, Check, Layout);
            await VerifyPackageUiAsync(root, Check, Layout);
            await Navigate(LibrarySection.Collections);
            Check(CollectionOverviewHost.Visibility == Visibility.Visible && CollectionGridHost.Visibility == Visibility.Visible
                && CollectionListHost.Visibility == Visibility.Collapsed, "Collections open in the grid view by default");
            Check(CollectionOverviewActions.Visibility == Visibility.Visible && CollectionActionToolbar.Visibility == Visibility.Collapsed
                && CollectionSortOrderBox.Visibility == Visibility.Collapsed && CollectionTileSizeSlider.Visibility == Visibility.Visible
                && CollectionDetailTileSizeSlider.Visibility == Visibility.Collapsed,
                "The collection overview shows creation and its own display controls");
            await Navigate(LibrarySection.Library);
            await Navigate(LibrarySection.Favorites);
            Check(ViewModel.IsEmpty && Equals(EmptyLibraryAction.Content, Strings["Library"]),
                "Empty favorites offer the library instead of clearing nonexistent filters");
            EmptyStateAction_Click(this, new RoutedEventArgs());
            await Layout();
            Check(ViewModel.ActiveSection == LibrarySection.Library && ViewModel.Games.Count > 0,
                "The empty favorites action returns to the populated library");
            await ViewModel.SetHideTrashAsync(true);
            ViewModel.Filter("nonexistent-audit-entry");
            await Layout();
            Check(ViewModel.IsEmpty && Equals(EmptyLibraryAction.Content, Strings["ClearFilters"]),
                "A search with no results offers to clear the filters");
            EmptyStateAction_Click(this, new RoutedEventArgs());
            await Layout();
            Check(ViewModel.HideTrash && !ViewModel.IsEmpty && AllFilterButton.IsChecked == true,
                "Clearing a search preserves the persistent trash preference");
            await ViewModel.SetHideTrashAsync(false);
            var originalTileWidths = (Library: TileWidth, Home: HomeTileWidth, Collections: CollectionTileWidth, CollectionDetail: CollectionDetailTileWidth);
            var savedTileWidths = _app.InitialUserState;
            Check((savedTileWidths.HomeTileWidth ?? savedTileWidths.TileWidth) is not { } homeWidth || HomeTileSizeSlider.Value == homeWidth,
                "Home restores its recorded tile size with the legacy size as fallback");
            Check(CollectionDetailTileSizeSlider.Value == (savedTileWidths.CollectionDetailTileWidth ?? CollectionTileWidth),
                "Collection details restore their own tile size or inherit the previous collection size");
            HomeTileSizeSlider.Value = 232;
            LibraryTileSizeSlider.Value = 216;
            CollectionTileSizeSlider.Value = 248;
            CollectionDetailTileSizeSlider.Value = 192;
            Check(TileWidth == 216 && HomeTileWidth == 232 && CollectionTileWidth == 248 && CollectionDetailTileWidth == 192
                && LibraryTileSizeSlider.Value == TileWidth && HomeTileSizeSlider.Value == HomeTileWidth
                && CollectionTileSizeSlider.Value == CollectionTileWidth && CollectionDetailTileSizeSlider.Value == CollectionDetailTileWidth,
                "Collection overview and detail sliders retain independent tile widths");
            HomeTileSizeSlider.Value = originalTileWidths.Home;
            LibraryTileSizeSlider.Value = originalTileWidths.Library;
            CollectionTileSizeSlider.Value = originalTileWidths.Collections;
            CollectionDetailTileSizeSlider.Value = originalTileWidths.CollectionDetail;
            var originalVersionTestSection = ViewModel.ActiveSection;
            var originalVersionTestSelection = ViewModel.SelectedGame.GameFileId;
            var iwadInput = Path.Combine(root, "ui-version-iwad.wad");
            using (var memory = new MemoryStream())
            {
                using var writer = new BinaryWriter(memory, System.Text.Encoding.ASCII, leaveOpen: true);
                writer.Write(System.Text.Encoding.ASCII.GetBytes("IWAD")); writer.Write(1); writer.Write(13);
                writer.Write((byte)1); writer.Write(12); writer.Write(1); writer.Write(System.Text.Encoding.ASCII.GetBytes("TESTDATA"));
                await File.WriteAllBytesAsync(iwadInput, memory.ToArray());
            }
            await _app.NativeLibraryService.ImportIwadAsync(iwadInput);
            var iwadDefinitions = await _app.NativeLibraryService.LoadLauncherDefinitionsAsync();
            var versionTestIwad = iwadDefinitions.Iwads.Single();
            await _app.NativeLibraryService.SaveIwadAsync(versionTestIwad with { Version = "1.6" });
            await ViewModel.RefreshAsync();
            await Navigate(LibrarySection.Library);
            CategoryFilter_Click(IwadFilterButton, new RoutedEventArgs()); await Layout();
            Check(ViewModel.Games.All(item => item.Category == "IWAD") && ViewModel.Games.Any(item => item.Version == "1.6"),
                "IWAD rows show their own persisted version");
            Check(LibraryDetailsPane.FindName("DetailsCategory") is TextBlock { Text: "Game" }
                && LibraryDetailsPane.FindName("IwadButton") is Button gameButton
                && Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(gameButton) == "Game",
                "The details badge and base-game field both show Game");
            var versionLibraryItem = ViewModel.Games.Single();
            var versionRow = FindDescendants<Grid>(GameList, "").FirstOrDefault(grid => grid.Tag as string == "LibraryColumnGrid");
            var versionTitle = versionRow?.Children.OfType<TextBlock>().SingleOrDefault(text => text.Tag as string == "LibraryRowTitle");
            Check(versionRow?.Children.OfType<TextBlock>().Single(text => Grid.GetColumn(text) == 2).Text == "—",
                "Realized Author cell shows a dash for unknown credits, never the archive filename");
            var versionRun = versionTitle?.Inlines.OfType<Microsoft.UI.Xaml.Documents.Run>().SingleOrDefault(run => run.Text.Trim() == "1.6");
            Check(versionRow?.ColumnDefinitions.Count == 10 && versionRun is not null && versionLibraryItem.InlineVersion == "  1.6",
                "Realized IWAD title contains the inline version without adding a table column");
            Check(versionRun!.FontSize == 11 && versionRun.FontSize < versionTitle!.FontSize
                && versionRun.Foreground is Microsoft.UI.Xaml.Media.SolidColorBrush gray && gray.Color.A > 0
                && gray.Color.R == gray.Color.G && gray.Color.G == gray.Color.B,
                "IWAD version uses smaller neutral-gray text directly after the title");
            Directory.CreateDirectory(Path.Combine(root, "visual-qa"));
            await CapturePolishAsync(Path.Combine(root, "visual-qa", "iwad-version-inline.png"), 1);
            var previousLanguage = _app.Localization.Language;
            _app.Localization.SetLanguage("de-DE");
            DataContext = null;
            DataContext = Strings;
            await Layout();
            const string gamesHint = "Eigenständige Basisspiele (IWAD oder IPK3)";
            Check(Equals(IwadFilterButton.Content, "Games") && Equals(ToolTipService.GetToolTip(IwadFilterButton), gamesHint)
                && Microsoft.UI.Xaml.Automation.AutomationProperties.GetHelpText(IwadFilterButton) == gamesHint,
                "Games explains the standalone game filter in its tooltip and accessibility help text");
            var updateDialog = CreateLauncherUpdateDialog(new LauncherRelease("1.1.0", new Uri(LauncherUpdateService.Repository + "/releases/download/v1.1.0/test.zip"), new string('0', 64), null, LauncherUpdateService.Repository));
            Check(updateDialog.PrimaryButtonText == "Jetzt aktualisieren" && updateDialog.SecondaryButtonText == "Version überspringen"
                && updateDialog.CloseButtonText == "Später erinnern" && updateDialog.DefaultButton == ContentDialogButton.Close,
                "Update offers now, next-start reminder and exact-version skip; dismissing defaults to later");
            var updateShown = updateDialog.ShowAsync(); await Layout();
            await CapturePolishAsync(Path.Combine(root, "visual-qa", "github-update-de-DE.png"), 1, updateDialog);
            updateDialog.Hide(); await updateShown;
            _app.Localization.SetLanguage(previousLanguage);
            DataContext = null;
            DataContext = Strings;
            CategoryFilter_Click(ModsFilterButton, new RoutedEventArgs()); await Layout();
            Check(versionLibraryItem.InlineVersion.Length == 0 && versionRow!.ColumnDefinitions.Count == 10,
                "Mod filter hides the inline IWAD version without changing table columns");
            CategoryFilter_Click(IwadFilterButton, new RoutedEventArgs()); await Layout();
            Check(versionLibraryItem.InlineVersion == "  1.6" && versionLibraryItem.LibraryTitleToolTip.EndsWith("  1.6"),
                "Returning to IWADs restores the inline version and full title tooltip");
            CategoryFilter_Click(ModsFilterButton, new RoutedEventArgs()); await Layout();
            // Synthetic metadata fixture: exercises display binding, not checksum validation of this test WAD.
            await _app.NativeLibraryService.SaveIwadAsync(versionTestIwad with { Name = "My Doom", Version = "1.9", Md5 = "1cd63c5ddff1bf8ce844237f580e9cf3", FileSize = 11159840 });
            await ViewModel.RefreshAsync(); CategoryFilter_Click(IwadFilterButton, new RoutedEventArgs()); await Layout();
            var editionItem = ViewModel.Games.Single();
            Check(editionItem.InlineVersion == "  Doom (Registered) 1.9", "Library disambiguates the detected edition after a custom title");
            var editionRow = FindDescendants<Grid>(GameList, "").First(grid => grid.Tag as string == "LibraryColumnGrid");
            Check(editionItem.Author == "id Software" && editionRow.Children.OfType<TextBlock>().Single(text => Grid.GetColumn(text) == 2).Text == "id Software",
                "Realized IWAD Author cell displays researched catalog credits after refresh");
            var releaseCell = editionRow.Children.OfType<TextBlock>().Single(text => Grid.GetColumn(text) == 3);
            var mapsCell = editionRow.Children.OfType<TextBlock>().Single(text => Grid.GetColumn(text) == 4);
            Check(editionItem.ReleaseDateAt == new DateTime(1995, 2, 7) && releaseCell.Text == "1995/02/07"
                && editionItem.MapCount == 27 && mapsCell.Text == "27",
                "Realized IWAD columns display the verified release date and map count");
            var launchChoices = await _app.LaunchOptionsCatalog.LoadAsync(editionItem.GameFileId);
            Check(launchChoices.Iwads.Any(choice => choice.Id == versionTestIwad.IwadId && choice.Name == "My Doom · Doom (Registered) 1.9"),
                "Game selection preserves the IWAD ID and custom alias while displaying exact edition and version");
            var editChoices = await _app.NativeLibraryService.LoadGameAsync(editionItem.GameFileId);
            var unsetIwad = CreateChoiceBox(Strings.Iwad, editChoices.Iwads, null);
            Check(unsetIwad.SelectedItem is NativeChoice { Id: null } unset && unset.Name == Strings["NotSet"],
                "Opening the editor with no game assignment never selects the first installed IWAD");
            var missingPort = CreateChoiceBox(Strings.SourcePort, editChoices.SourcePorts, int.MaxValue);
            Check(missingPort.SelectedItem is NativeChoice { Id: int.MaxValue } kept && kept.Name == Strings["KeepExisting"],
                "An unavailable source port assignment survives unrelated edits");
            var missingPanel = new StackPanel();
            AddDefinitionChoice(missingPanel, missingPort);
            Check(missingPanel.Children.Last() is TextBlock hint && hint.Text.Contains(int.MaxValue.ToString())
                && hint.Text.Contains(Strings.SourcePort), "Missing port guidance includes the original ID");
            missingPort.SelectedIndex = 0;
            Check(missingPanel.Children.Last().Visibility == Visibility.Collapsed, "Replacing a missing reference clears its warning");
            Check(editChoices.Iwads.Any(choice => choice.Id == versionTestIwad.IwadId && choice.Name == "My Doom · Doom (Registered) 1.9"),
                "Edit Entry uses the same exact edition labels and stable IWAD IDs");
            ViewModel.SelectGame(editionItem.GameFileId);
            var editRelease = ShowEditDialogAsync();
            for (var attempt = 0; attempt < 40 && _activeThemedDialog is null && !editRelease.IsCompleted; attempt++)
            {
                await Layout();
                await Task.Delay(25);
            }
            var releaseDialog = _activeThemedDialog ?? throw new InvalidOperationException("Entry editor did not open.");
            var dateBox = FindDescendant<TextBox>(releaseDialog, "EditPublicationDate")!;
            var saveDateButton = FindDescendant<Button>(releaseDialog, "PrimaryButton")!;
            var saveDatePeer = FrameworkElementAutomationPeer.CreatePeerForElement(saveDateButton) ?? new ButtonAutomationPeer(saveDateButton);
            var invokeSave = (IInvokeProvider)saveDatePeer.GetPattern(PatternInterface.Invoke);
            dateBox.Text = "2014/13";
            invokeSave.Invoke();
            await Layout();
            Check(!editRelease.IsCompleted && ReferenceEquals(_activeThemedDialog, releaseDialog),
                "Edit Entry keeps the dialog open for an invalid publication month");
            dateBox.Text = "2014/06";
            invokeSave.Invoke();
            await editRelease.WaitAsync(TimeSpan.FromSeconds(10));
            await Layout();
            Check((await _app.NativeLibraryService.LoadGameAsync(editionItem.GameFileId)).ReleaseDate == "2014-06"
                && ViewModel.Games.Single().ReleaseDate == "2014/06",
                "Edit Entry saves month and year and renders the date without a day");
            await _app.NativeLibraryService.UpdateGameAsync(editChoices);
            await ViewModel.RefreshAsync();
            await Layout();
            await CapturePolishAsync(Path.Combine(root, "visual-qa", "iwad-edition-inline.png"), 1);
            await VerifyVersionGroupsAsync(root, Check, Layout);
            await VerifyModUpdateUiAsync(root, Check, Layout);
            CategoryFilter_Click(ModsFilterButton, new RoutedEventArgs()); await Layout();
            await _app.NativeLibraryService.DeleteIwadAsync(versionTestIwad.IwadId!.Value, deletePhysicalFiles: true);
            await ViewModel.RefreshAsync();
            CategoryFilter_Click(AllFilterButton, new RoutedEventArgs()); await Layout();
            await Navigate(originalVersionTestSection);
            ViewModel.SelectGame(originalVersionTestSelection); SyncSelection();
            await Layout();
            var iconWindow = WinRT.Interop.WindowNative.GetWindowHandle(_app.MainWindow!);
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "DoomLauncher.ico");
            Check(WindowIconMatchesAsset(iconWindow, 0, iconPath) && WindowIconMatchesAsset(iconWindow, 1, iconPath),
                "Native small and large window icons match the shipped launcher artwork");
            var navigationItems = ShellNavigation.MenuItems.ToList();
            var multiplayerIndex = navigationItems.FindIndex(item => item is NavigationViewItem { Tag: "Multiplayer" });
            Check(multiplayerIndex >= 0 && navigationItems[multiplayerIndex + 1] is NavigationViewItemSeparator
                && navigationItems[multiplayerIndex + 2] is NavigationViewItem { Tag: "Achievements" }
                && navigationItems[multiplayerIndex - 1] is NavigationViewItemSeparator
                && navigationItems[multiplayerIndex - 2] is NavigationViewItem { Tag: "Downloads" },
                "Multiplayer is separated from both Latest and Achievements");
            await VerifySidebarLayoutAsync(root, Check, Layout);
            Check(KeyboardAccelerators.Any(item => item.Key == Windows.System.VirtualKey.I)
                && KeyboardAccelerators.Any(item => item.Key == Windows.System.VirtualKey.Escape), "Import/search/back keyboard navigation is registered");
            ViewModel.Filter("Seed"); SearchBox.Text = "Seed";
            await Layout();
            Check(await VerifyLibraryRowsWhileScrollingAsync(Layout),
                "Filtering during a scroll publishes all rows in a single notification on the same native source");
            ViewModel.Filter("Seed");
            ViewModel.SetSortOrder(LibrarySortOrder.Title, toggleDirection: true);
            await Layout();
            var selection = ViewModel.Games[3].GameFileId; ViewModel.SelectGame(selection); SyncSelection();
            await Layout();
            double LibraryOffset() => FindDescendant<ScrollViewer>(GameList)?.VerticalOffset ?? 0;
            async Task<bool> WaitForLibraryOffsetAsync(double expected, bool requestScroll = false)
            {
                for (var attempt = 0; attempt < 40 && Math.Abs(LibraryOffset() - expected) >= 5; attempt++)
                {
                    // Sorting can lay out the native viewport after the first ChangeView request.
                    if (requestScroll && FindDescendant<ScrollViewer>(GameList) is { } viewer && viewer.ScrollableHeight >= expected)
                        viewer.ChangeView(null, expected, null, true);
                    await Task.Delay(25);
                    await Layout();
                }
                return Math.Abs(LibraryOffset() - expected) < 5;
            }
            Check(await WaitForLibraryOffsetAsync(220, requestScroll: true),
                $"The library scroll reaches the requested position before navigating ({LibraryOffset():F1} of 220 DIP)");
            var offset = LibraryOffset();
            await Navigate(LibrarySection.Favorites); await Navigate(LibrarySection.Library);
            Check(SearchBox.Text == "Seed" && ViewModel.SortDescending && ViewModel.SelectedGame.GameFileId == selection,
                "Navigation restores search, sort and selected item");
            Check(await WaitForLibraryOffsetAsync(offset),
                $"Navigation restores list scroll position ({LibraryOffset():F1} of {offset:F1} DIP, saved {_sectionScrollOffsets.GetValueOrDefault(LibrarySection.Library):F1} DIP)");
            var result = await ViewModel.ImportFilesAsync(new[] {
                new ModImportRequest(Path.Combine(root, "UIInputs", "ui-alpha.zip"), ImportFileConflictResolution.Fail),
                new ModImportRequest(Path.Combine(root, "UIInputs", "ui-beta.zip"), ImportFileConflictResolution.Fail) }, null, default,
                collection: "Batch import fixture");
            await Layout();
            Check(result.Imported == 2 && ViewModel.ActiveSection == LibrarySection.Downloads && SearchBox.Text.Length == 0,
                "Batch import reveals Latest and clears hiding filters");
            Check(ViewModel.CollectionGroups.Single(group => group.Title == "Batch import fixture")
                .Items.Select(item => item.GameFileId).ToHashSet().SetEquals(result.NewModIds),
                "Both mods in a batch can be assigned to one collection during import");
            Check(ViewModel.Games[0].Title == "UI Beta" && ViewModel.SelectedGame.GameFileId == ViewModel.Games[0].GameFileId
                && (FindDescendant<ScrollViewer>(GameList)?.VerticalOffset ?? 0) < 1, "Latest selects newest entry and scrolls to top");
            Check(ViewModel.Games[0].NewBadgeVisibility == Visibility.Visible && ViewModel.Games[0].ImportedOnText.Length > 0,
                "New badge and import-date tooltip are available");
            await VerifyNewImportBadgesAsync(root, Check, Layout);
            var contextTarget = ViewModel.SelectedGame;
            GameList.ScrollIntoView(contextTarget); await Layout();
            var contextRow = (ListViewItem)GameList.ContainerFromItem(contextTarget);
            var contextGrid = FindDescendants<Grid>(contextRow, "").First(grid => grid.Tag is "LibraryColumnGrid");
            var menu = CreateLibraryItemContextMenu(contextGrid)!;
            var entryActions = menu.Items.OfType<MenuFlyoutItem>().ToArray();
            menu.ShowAt(contextGrid); await Layout();
            Check(entryActions.Length > 0 && entryActions.All(item => !string.IsNullOrWhiteSpace(item.Text)), "Context menu labels populate without restart");
            var editIndex = Array.FindIndex(entryActions, action => action.Text == Strings["EditEntry"]);
            Check(editIndex >= 0 && editIndex + 1 < entryActions.Length
                && entryActions[editIndex + 1].Text == Strings["ShowInExplorer"]
                && entryActions.Single(action => action.Text == Strings["EditIwadGrouping"]).Visibility == Visibility.Collapsed
                && entryActions[editIndex + 1].Tag is LibraryItem contextItem
                && contextItem.GameFileId == contextTarget.GameFileId,
                "Show in Explorer follows Edit Entry and targets the context row (" +
                string.Join(", ", entryActions.Select(item => $"{item.Text}/{item.Visibility}/{(item.Tag as LibraryItem)?.GameFileId}")) + ")");
            menu.Hide();
            var localRefreshPrompt = ShowIdGamesMetadataDialogAsync();
            for (var attempt = 0; attempt < 200 && _activeThemedDialog is null && !localRefreshPrompt.IsCompleted; attempt++)
                await Task.Delay(50);
            await Layout();
            Check(_activeThemedDialog is { } localDialog
                && localDialog.PrimaryButtonText == Strings["RefreshLocalArchive"]
                && localDialog.SecondaryButtonText == Strings["FindIdGamesEntry"],
                "Unlinked mod offers an offline local refresh before any /idgames lookup");
            _activeThemedDialog!.Hide();
            await localRefreshPrompt;
            Check(BlockingOperationOverlay.Visibility == Visibility.Collapsed && ShellNavigation.IsEnabled,
                "Cancelling local refresh does not leave the library blocked");
            var localGameId = ViewModel.SelectedGame.GameFileId;
            var changedArchive = await _app.NativeLibraryService.ResolveManagedGameFileAsync(localGameId)
                ?? throw new InvalidOperationException("Local UI fixture archive missing.");
            File.Delete(changedArchive);
            using (var changed = System.IO.Compression.ZipFile.Open(changedArchive, System.IO.Compression.ZipArchiveMode.Create))
            {
                changed.CreateEntry("maps/MAP01.wad");
                changed.CreateEntry("maps/MAP02.wad");
            }
            var changedBytes = File.ReadAllBytes(changedArchive);
            var applyingLocalRefresh = ShowIdGamesMetadataDialogAsync();
            for (var attempt = 0; attempt < 200 && _activeThemedDialog is null && !applyingLocalRefresh.IsCompleted; attempt++) await Task.Delay(50);
            var applyLocalButton = VisualDescendants<Button>(_activeThemedDialog ?? throw new InvalidOperationException("Local refresh confirmation missing."))
                .Single(button => button.Name == "PrimaryButton");
            ((IInvokeProvider)new ButtonAutomationPeer(applyLocalButton).GetPattern(PatternInterface.Invoke)).Invoke();
            await applyingLocalRefresh; await Layout();
            Check(ViewModel.SelectedGame.GameFileId == localGameId && ViewModel.SelectedGame.MapCount == 2
                && changedBytes.SequenceEqual(File.ReadAllBytes(changedArchive)) && ShellNavigation.IsEnabled,
                "Native local refresh applies a same-name ZIP update offline without changing its bytes or selection");
            ViewModeButton_Click(this, new RoutedEventArgs());
            await Layout();
            Check(GameGrid.Items.Count == ViewModel.Games.Count && GameGrid.ContainerFromIndex(0) is not null, "Tile view renders imported entries");
            await ViewModel.LoadLaunchOptionsAsync();
            Check(ViewModel.SourcePortOptions.Count > 0 && ViewModel.IwadOptions.Count > 0, "Launch choices populate in the shared details workflow");
            await ViewModel.LaunchSelectedAsync();
            Check(ViewModel.LaunchErrorMessage == Strings["MissingSourcePortAction"], "Missing launch definition has localized actionable error");
            var portDirectory = Path.Combine(root, "Data", "Sourceports", "UI-test-port");
            Directory.CreateDirectory(portDirectory);
            await File.WriteAllTextAsync(Path.Combine(portDirectory, "ui-test.exe"), "test fixture; never executed");
            await _app.NativeLibraryService.SaveSourcePortAsync(new NativeSourcePortDefinition(null, "UI test port",
                portDirectory, "ui-test.exe", ".wad", "-file", string.Empty));
            await ViewModel.RefreshAsync(); await ViewModel.LoadLaunchOptionsAsync();
            ViewModel.SelectedSourcePortOption = ViewModel.SourcePortOptions.First(choice => choice.Id.HasValue);
            var chosenPort = ViewModel.SelectedSourcePortOption.Id;
            var chosenGame = ViewModel.SelectedGame.GameFileId;
            await ViewModel.SaveLaunchDefinitionsAsync();
            Check((await _app.NativeLibraryService.LoadGameAsync(chosenGame)).SourcePortId == chosenPort,
                "Details launch assignment persists without altering mod metadata");
            await _app.NativeLibraryService.ImportIwadAsync(iwadInput);
            var sidebarGame = (await _app.NativeLibraryService.LoadLauncherDefinitionsAsync()).Iwads.Single();
            await ViewModel.RefreshAsync();
            foreach (var (buttonName, label, editGame) in new[]
            {
                ("SourcePortButton", Strings.SourcePort, false), ("IwadButton", Strings.Iwad, true),
            })
            {
                var before = await _app.NativeLibraryService.LoadGameAsync(chosenGame);
                var pickerButton = (Button)LibraryDetailsPane.FindName(buttonName);
                ((IInvokeProvider)new ButtonAutomationPeer(pickerButton).GetPattern(PatternInterface.Invoke)).Invoke();
                ContentDialog? picker = null;
                for (var attempt = 0; attempt < 100 && picker is null; attempt++)
                {
                    await Task.Delay(20);
                    picker = VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot)
                        .Select(popup => popup.Child as ContentDialog ?? FindDescendant<ContentDialog>(popup))
                        .FirstOrDefault(dialog => dialog?.Title?.ToString() == label);
                }
                Check(picker?.Content is ComboBox, $"Sidebar {label} opens a single-field picker");
                if (picker?.Content is not ComboBox choices)
                    throw new InvalidOperationException($"Sidebar picker for {label} did not open.");
                await CapturePolishAsync(Path.Combine(root, "visual-qa", $"sidebar-launch-{buttonName}.png"), 1, picker);
                var assigned = (LaunchOptionChoice)choices.SelectedItem;
                var alternative = choices.Items.OfType<LaunchOptionChoice>().First(option => option.Id != assigned.Id);
                choices.SelectedItem = alternative;
                var save = VisualDescendants<Button>(picker).Single(button => button.Name == "PrimaryButton");
                ((IInvokeProvider)new ButtonAutomationPeer(save).GetPattern(PatternInterface.Invoke)).Invoke();
                for (var attempt = 0; attempt < 100 && !pickerButton.IsEnabled; attempt++) await Task.Delay(20);
                var after = await _app.NativeLibraryService.LoadGameAsync(chosenGame);
                Check(after.SourcePortId == (editGame ? before.SourcePortId : alternative.Id)
                    && after.IwadId == (editGame ? alternative.Id : before.IwadId), $"Sidebar {label} saves only its own field");
                await ViewModel.SaveSidebarLaunchChoiceAsync(chosenGame, editGame, assigned.Id);
            }
            await _app.NativeLibraryService.DeleteIwadAsync(sidebarGame.IwadId!.Value, deletePhysicalFiles: true);
            await ViewModel.RefreshAsync();
            await ViewModel.SetPersonalRatingAsync(chosenGame, 4); await Layout();
            Check(ViewModel.PersonalRatingValue == 4 && FindDescendant<RatingControl>(LibraryDetailsPane)?.Value == 4,
                "Personal stars persist and bind to the native details control");
            await ViewModel.ToggleQueueAsync(); await Navigate(LibrarySection.Queue);
            Check(ViewModel.Games.Any(game => game.GameFileId == chosenGame), "Play later sidebar displays queued entries");
            await _app.LibraryFeatures.RecordValidatedMapsAsync(chosenGame, new HashSet<string> { "MAP01" }); await ViewModel.ReloadPersonalDataAsync();
            // PropertyChanged queues native binding work; await the dispatcher before inspecting controls.
            await Layout();
            var toolsItems = ((MenuFlyout)((DropDownButton)LibraryDetailsPane.FindName("FooterToolsButton")).Flyout).Items.OfType<MenuFlyoutItem>().ToArray();
            var mapsTool = toolsItems.Single(item => item.Name == "MapsProgressButton");
            Check(ViewModel.SelectedPersonalData.CompletedMaps.Contains("MAP01"), "Map progress reloads into shared details");
            Check(!ViewModel.CanTrackSelectedGame && LibraryDetailsPane.FindName("MapProgressSummary") is TextBlock { Visibility: Visibility.Collapsed }
                && mapsTool.Text == Strings["Maps"], "Unsupported source port hides progress and retains the Maps tool");
            var apiPath = Path.Combine(portDirectory, "ui-test.pk3");
            using (var zip = System.IO.Compression.ZipFile.Open(apiPath, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(zip.CreateEntry("zscript/doombase.zs").Open())) writer.Write("LevelInfo info int clusterflags");
                using (var writer = new StreamWriter(zip.CreateEntry("zscript/events.zs").Open())) writer.Write("UiTick() NextMap OnEngineInitialize()");
            }
            await ViewModel.RefreshAsync(); await Layout();
            Check(ViewModel.CanTrackSelectedGame && LibraryDetailsPane.FindName("MapProgressSummary") is TextBlock { Visibility: Visibility.Visible }
                && mapsTool.Text == Strings["MapsAndProgress"],
                "Compatible engine API reveals progress without restarting the application");
            File.Delete(apiPath); await ViewModel.RefreshAsync(); await Layout();
            Check(!ViewModel.CanTrackSelectedGame && ViewModel.SelectedPersonalData.CompletedMaps.Contains("MAP01")
                && LibraryDetailsPane.FindName("MapProgressSummary") is TextBlock { Visibility: Visibility.Collapsed },
                "Lost compatibility hides tracking immediately but preserves recorded completions");
            Check(CreateMapProgressItem(new MapDocument("MAP01", "Test", "fixture.wad", "UDMF", [], [], 0, 0, null, null, null), true, false).Content is TextBlock { Text: "MAP01 · Test" },
                "Unsupported map browser omits completion symbols");
            var mapRow = new MapDocument("MAP01", "Test", "fixture.wad", "UDMF", [], [], 0, 0, null, null, null);
            Check(CreateMapProgressItem(mapRow, false).Content is TextBlock
                { Text: "MAP01 · Test", TextWrapping: TextWrapping.NoWrap, TextTrimming: TextTrimming.Clip, MaxLines: 1 }
                && CreateMapProgressItem(mapRow, true).Content is TextBlock { Text: "✓ MAP01 · Test" },
                "Map rows clip to one line, omit empty circles and keep completed checks");
            Check(typeof(LibraryFeatureStore).GetMethod("SetMapFinishedAsync") is null,
                "Map progress has read-only status rows and no manual completion API");
            await Navigate(LibrarySection.Library); await Layout();
            LibraryToolsButton.Flyout.ShowAt(LibraryToolsButton); await Layout();
            Check(LibraryToolsButton.IsLoaded && ((MenuFlyout)LibraryToolsButton.Flyout).Items.OfType<MenuFlyoutItem>().All(item => !string.IsNullOrWhiteSpace(item.Text)),
                "Library tools are visible and all feature actions are labeled");
            LibraryToolsButton.Flyout.Hide();
            Check(((MenuFlyout)LibraryToolsButton.Flyout).Items.OfType<MenuFlyoutItem>().Select(item => item.Tag?.ToString())
                .OfType<string>().ToHashSet(StringComparer.Ordinal).SetEquals(new[] { "HideTrash", "RandomMod", "BulkEdit", "PlayLater", "FullEntry" })
                && typeof(MainPage).Assembly.GetType("DoomLauncher.WinUI.Services.PersonalSyncService") is null,
                "Retired synchronization is absent from native tools and compiled application");
            Check(Strings["ImportBatchTitle"] != "ImportBatchTitle" && Strings["Maintenance"] != "Maintenance", "New workflow labels resolve");
            await VerifyBulkMetadataDialogAsync(root, Check, Layout);
            await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                { DataSource = Path.Combine(root, "DoomLauncher.sqlite"), Pooling = false }.ToString()))
            {
                await connection.OpenAsync(); await using var command = connection.CreateCommand();
                command.CommandText = "INSERT INTO IWads(Name,FileName,GameFileID) VALUES('UI IWAD','DOOM.WAD',$game); INSERT INTO WinUI_IdGamesMetadata(GameFileID,IdGamesID,ArchiveDirectory,ScrapedAt) VALUES($game,16276,'levels/doom/','2026-07-29');";
                command.Parameters.AddWithValue("$game", chosenGame); await command.ExecuteNonQueryAsync();
            }
            await ViewModel.RefreshAsync(); await Navigate(LibrarySection.Library);
            ViewModel.Filter(string.Empty); ViewModel.SelectGame(chosenGame); SyncSelection(); await Layout();
            Check(!ViewModel.CanRefreshModMetadata && !toolsItems.Single(item => item.Name == "RefreshModMetadataButton").IsEnabled,
                "IWAD details disable mod metadata refresh");
            var iwadMenu = CreateLibraryItemContextMenu(GameList)!;
            var iwadActions = iwadMenu.Items.OfType<MenuFlyoutItem>().ToArray();
            iwadMenu.ShowAt(GameList); await Layout();
            Check(iwadActions.Single(action => action.Text == Strings["ShowInExplorer"]).Visibility == Visibility.Visible
                && iwadActions.Single(action => action.Text == Strings["EditIwadGrouping"]).Visibility == Visibility.Visible
                && iwadActions.Single(action => action.Text == Strings["DeleteMod"]).Visibility == Visibility.Collapsed,
                "IWAD context menu offers Explorer and grouping while hiding deletion");
            iwadMenu.Hide();
            try { await ViewModel.FindSelectedIdGamesMatchesAsync(); throw new Exception("IWAD search was allowed"); }
            catch (InvalidOperationException error) { Check(error.Message == Strings["IwadMetadataProtected"], "IWAD metadata search is blocked with localized guidance"); }
            var bulk = await ViewModel.RefreshLinkedIdGamesMetadataAsync();
            Check(bulk.Total == 0, "Bulk mod refresh excludes linked IWADs before network requests");
            var featuredFavorites = ViewModel.CatalogItems.Where(game => game.Category == "Mod").Take(3).ToArray();
            foreach (var favorite in featuredFavorites)
            {
                ViewModel.SelectGame(favorite.GameFileId);
                if (!favorite.IsFavorite) await ViewModel.ToggleSelectedFavoriteAsync();
            }
            await Navigate(LibrarySection.Home);
            Check(featuredFavorites.Any(game => game.GameFileId == ViewModel.HomeHero.GameFileId), "Home Featured selects a favorite");
            var beforeShuffle = ViewModel.HomeHero.GameFileId;
            var selectedBeforeShuffle = ViewModel.SelectedGame.GameFileId;
            Check(HomeFeaturedShuffle.IsEnabled
                && Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(HomeFeaturedShuffle) == Strings["HomeShuffleFeatured"],
                "Home exposes a localized and accessible Featured shuffle button");
            ((IInvokeProvider)new ButtonAutomationPeer(HomeFeaturedShuffle).GetPattern(PatternInterface.Invoke)).Invoke();
            await Layout();
            Check(ViewModel.ActiveSection == LibrarySection.Home && ViewModel.SelectedGame.GameFileId == selectedBeforeShuffle
                && ViewModel.HomeHero.GameFileId != beforeShuffle && featuredFavorites.Contains(ViewModel.HomeHero)
                && ReferenceEquals(HomeFeaturedCard.Tag, ViewModel.HomeHero)
                && ViewModel.HomeBrowse.Recommendations.All(game => game.GameFileId != ViewModel.HomeHero.GameFileId),
                "Featured shuffle changes the card to another favorite in place and updates its details target");
            var previousFeatured = ViewModel.HomeHero.GameFileId;
            for (var index = 0; index < 6; index++)
            {
                await Navigate(LibrarySection.Library); await Navigate(LibrarySection.Home);
                Check(ViewModel.HomeHero.GameFileId != previousFeatured
                    && featuredFavorites.Any(game => game.GameFileId == ViewModel.HomeHero.GameFileId),
                    $"Home return {index + 1} rotates Featured to another favorite");
                previousFeatured = ViewModel.HomeHero.GameFileId;
            }
            ViewModel.SetSection(LibrarySection.Discover);
            ViewModel.DiscoverItems.Add(new IdGamesItem
            {
                Id = 1, Title = "UAC Weapons Laboratory", Author = "BeamBrain",
                Description = "Explore an abandoned weapons laboratory and uncover what happened to its research team.",
                FileName = "wplab.zip", Directory = "levels/doom2/", ReleaseDate = new DateTime(2026, 12, 3),
                Rating = 4.5, SizeBytes = 314573, ActionText = Strings["Download"],
            });
            ViewModel.DiscoverItems.Add(new IdGamesItem
            {
                Id = 2, Title = "The Nameless Research Station Beyond the Outer Rim", Author = "North Observatory",
                Description = "A research station lost contact with Earth. Find an alternative way through the maintenance tunnels.",
                FileName = "the-nameless-research-station-beyond-the-outer-rim.zip", Directory = "levels/doom2/",
                ReleaseDate = new DateTime(2026, 12, 1), SizeBytes = 8356280, ActionText = Strings["OpenInLibrary"], IsDownloaded = true,
            });
            await Layout();
            var discoverFirst = DiscoverCards.TryGetElement(0);
            var discoverSecond = DiscoverCards.TryGetElement(1);
            Check(DiscoverLoadingPanel.Visibility == Visibility.Collapsed
                && FindDescendant<Button>(discoverFirst!, "DiscoverCardAction") is { IsEnabled: true }
                && FindDescendant<Button>(discoverSecond!, "DiscoverCardAction") is { IsEnabled: true },
                "Discover keeps download and library actions available in the tile footer");
            Check(Descendants(discoverFirst!).OfType<TextBlock>().Any(label => label.Text == ViewModel.DiscoverItems[0].RatingText)
                && !Descendants(discoverSecond!).OfType<TextBlock>().Any(label => label.Text == "0/5" && label.ActualWidth > 0),
                "Discover shows meaningful ratings and omits the unrated value");
            await CapturePolishAsync(Path.Combine(root, "visual-qa", "discover-cards.png"), 1, DiscoverCards);
            ViewModel.DiscoverItems.Clear();

            await Navigate(LibrarySection.Multiplayer);
            await InitializeMultiplayerAsync(); await Layout();
            var table = _multiplayerTable!;
            var multiplayerPageScroll = (ScrollViewer)MultiplayerHost.Content;
            var tableRight = table.TransformToVisual(multiplayerPageScroll).TransformPoint(new Windows.Foundation.Point(table.ActualWidth, 0)).X;
            Check(multiplayerPageScroll.ActualWidth - tableRight >= 14, "Multiplayer keeps the server and page scrollbars apart");
            var fixtureServers = new[] {
                new MultiplayerServer(new(System.Net.IPAddress.Loopback, 10666), "Alpha", "MAP01", "Cooperative", "doom2.wad", "3.2", 2, 8, false, 15, []),
                new MultiplayerServer(new(System.Net.IPAddress.Loopback, 10667), "Beta", "MAP02", "Deathmatch", "doom2.wad", "3.2", 0, 16, true, 100, []) };
            table.SetSearching(true);
            table.SetServers([fixtureServers[0]]); await Layout();
            table.SelectAddress(fixtureServers[0].AddressText);
            var sourceBeforeStream = table.Rows.ItemsSource;
            table.SetServers(fixtureServers); await Layout();
            table.SetSearching(false);
            Check(ReferenceEquals(sourceBeforeStream, table.Rows.ItemsSource) && table.SelectedServer?.Name == "Alpha",
                "Multiplayer can append streamed servers while keeping the selected row and collection");
            Check(FindDescendant<Microsoft.UI.Xaml.Controls.Primitives.ToggleButton>(MultiplayerHost, "AutoUpdateServers") is { IsChecked: false },
                "Multiplayer exposes an opt-in Auto-update toggle");
            Check(((TextBox)table.FindName("Search")).PlaceholderText == Strings["ServerFilter"]
                && ((CheckBox)table.FindName("PopulatedOnly")).Content?.ToString() == Strings["PopulatedServers"]
                && ((CheckBox)table.FindName("HideFull")).Content?.ToString() == Strings["HideFullServers"],
                "Native server search and occupancy filters display translated labels");
            Check(table.HeaderButtons.Count == 9 && table.Rows.Items.Count == 2
                && table.Rows.ContainerFromIndex(0) is not null, "Native multiplayer table renders nine labeled columns and server rows");
            var serverRow = FindDescendants<Grid>(table.Rows, "").First(grid => TableRowHover.GetIsEnabled(grid));
            Check(UsesButtonCorners((Grid)table.FindName("Headers"), serverRow),
                "Multiplayer uses button corners for the table header and row highlights");
            table.SelectAddress(fixtureServers[0].AddressText); table.SortBy(ServerSortColumn.Ping); await Layout();
            Check(((MultiplayerServer)table.Rows.Items[0]).Ping == 15 && table.SelectedServer?.Name == "Alpha",
                "Server table sorts ping numerically and retains selection");
            table.FilterText = "BETA map02"; await Layout();
            Check(table.Rows.Items.Count == 1 && table.SelectedServer is null,
                "Server filter matches multiple terms and clears hidden selection");
            table.FilterText = ""; table.SelectAddress(fixtureServers[1].AddressText);
            var tableState = table.CaptureState();
            table.Configure(Strings, tableState); table.SetServers(fixtureServers, tableState.SelectedAddress); await Layout();
            Check(table.SelectedServer?.Name == "Beta" && Strings["ServerName"] != "ServerName"
                && Strings["HostAndDirectConnect"] != "HostAndDirectConnect", "Server selection and translated table settings restore without network requests");
            var detailsCard = FindDescendant<Border>(MultiplayerHost, "MultiplayerServerDetails")!;
            var joinedServerText = FindDescendant<TextBlock>(detailsCard, "AutomaticServerLaunchConfiguration");
            Check(Grid.GetColumn(detailsCard) == 1 && joinedServerText?.Text.Contains("Zandronum", StringComparison.Ordinal) == true,
                "At a wide viewport Multiplayer shows the selected server and automatic launch settings beside the results");
            Width = 900;
            await Layout();
            var detailRow = Grid.GetRow(detailsCard);
            Check(detailRow == 1 && detailsCard.TransformToVisual(table).TransformPoint(default).Y >= table.ActualHeight - 1,
                $"At compact width the server details sit below the table (row {detailRow}, table width {table.ActualWidth:F1})");
            Check(table.SelectedServer?.Name == "Beta"
                && table.HeaderButtons.Single(button => Equals(button.Tag, ServerSortColumn.Address)).Visibility == Visibility.Collapsed
                && table.HeaderButtons.Where(button => button.Tag is ServerSortColumn.Players or ServerSortColumn.Ping)
                    .All(button => button.Visibility == Visibility.Visible),
                "The compact server table keeps the selected server, players and ping");
            // The compact page scrolls vertically. Bring the card into view before measuring its bounds.
            detailsCard.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false, VerticalAlignmentRatio = 1 });
            await Layout();
            var detailsBottom = detailsCard.TransformToVisual(multiplayerPageScroll)
                .TransformPoint(new Windows.Foundation.Point(0, detailsCard.ActualHeight)).Y;
            Check(detailsBottom > 0 && detailsBottom <= multiplayerPageScroll.ActualHeight + 1,
                $"Server details are reachable in the compact viewport (bottom {detailsBottom:F1}, viewport {multiplayerPageScroll.ActualHeight:F1})");
            await CapturePolishAsync(Path.Combine(root, "visual-qa", "multiplayer-compact.png"), 1, MultiplayerHost);
            Width = 1440;
            await Layout();
            var samplePorts = new[]
            {
                new NativeSourcePortDefinition(1, "UZDoom", "", "uzdoom.exe", ".wad", "-file", "", "5.0.3"),
                new NativeSourcePortDefinition(2, "Zandronum", "", "zandronum.exe", ".wad", "-file", "", "3.2"),
                new NativeSourcePortDefinition(3, "Zandronum", "", "zandronum.exe", ".wad", "-file", "", "3.3"),
            };
            var sampleIwads = new[]
            {
                new NativeIwadDefinition(1, "Doom", "doom.zip", "doom.wad"),
                new NativeIwadDefinition(2, "Doom II", "doom2.zip", "DOOM2.WAD"),
            };
            var launch = ResolveServerConfiguration(new(samplePorts, sampleIwads), 1, fixtureServers[0] with { Version = "3.2-r1" });
            Check(launch.Port?.SourcePortId == 2 && launch.Iwad?.IwadId == 2,
                "Server launch resolves the advertised Zandronum version and required IWAD independently of the configured defaults");
            var latencyFixtures = new long[] { 30, 65, 110, 165, 230 }.Select((ping, index) => fixtureServers[index == 0 ? 1 : 0] with
            { Name = $"Sample {index + 1}", Endpoint = new(System.Net.IPAddress.Loopback, 10670 + index), Ping = ping }).ToArray();
            await CheckServerLatencyColorsAsync(table, latencyFixtures, Check, Layout);
            table.SelectAddress(latencyFixtures[0].AddressText);
            await CapturePolishAsync(Path.Combine(root, "visual-qa", "multiplayer-latency.png"), 1);
            await CheckExternalDefinitionSaveAsync(root, Check, Layout);
            await RunPolishUiChecksAsync(root, Check, Layout);
            await RunTrashUiChecksAsync(root, Check, Layout);
            await CheckIdGamesBrowserAsync(root, Check);
        }
        catch (Exception error) { failure = error.ToString(); }
        await FinishNativeUiChecksAsync(root, checks, failure);
    }

    private async Task FinishNativeUiChecksAsync(string root, List<string> checks, string? failure)
    {
        var report = Path.Combine(root, "ui-test-report.json");
        await File.WriteAllTextAsync(report + ".tmp", JsonSerializer.Serialize(new { Passed = failure is null, Checks = checks, Error = failure }));
        File.Move(report + ".tmp", report);
        _app.MainWindow!.Close();
    }

    private async Task VerifyAchievementOverlaysAsync(string root, Action<bool, string> check, Func<Task> layout)
    {
        check(File.Exists(Path.Combine(AppContext.BaseDirectory, "Assets", "Audio", "Achievement.wav")),
            "The portable launcher includes its achievement cue");
        async Task ExpectOverlayAsync(string key, string label)
        {
            for (var attempt = 0; attempt < 100 && !AchievementNotificationBar.IsOpen; attempt++) await Task.Delay(50);
            check(AchievementNotificationBar.IsOpen && _shownAchievement?.Key == key, label);
        }

        async Task ExpectSavedQueueAsync(params string[] keys)
        {
            for (var attempt = 0; attempt < 100; attempt++)
            {
                var state = await _app.UserLibraryStateStore.LoadAsync();
                if (state.PendingAchievementPopups?.SequenceEqual(keys) == true) return;
                await Task.Delay(50);
            }
            check(false, $"The saved achievement queue is [{string.Join(", ", keys)}]");
        }

        await ExpectOverlayAsync("library.1", "Startup renders a pending achievement carried across an app restart");
        check(AchievementNotificationBar.IconSource is ImageIconSource { ImageSource: BitmapImage },
            "The achievement notification uses the awarded achievement artwork");
        await layout();
        var artworkBox = FindDescendant<Viewbox>(AchievementNotificationBar, "UserIconBox");
        var message = FindDescendant<TextBlock>(AchievementNotificationBar, "Message");
        var close = FindDescendant<Button>(AchievementNotificationBar, "CloseButton");
        double NotificationX(FrameworkElement element) => element.TransformToVisual(AchievementNotificationBar).TransformPoint(default).X;
        check(artworkBox is { ActualWidth: >= 39, ActualHeight: >= 39 } && message is { ActualWidth: > 0 }
            && close is { ActualWidth: > 0 } && NotificationX(artworkBox) + artworkBox.ActualWidth <= NotificationX(message)
            && NotificationX(message) + message.ActualWidth <= NotificationX(close),
            $"The achievement notification fits 40-DIP artwork beside its message and close button ({artworkBox?.ActualWidth:F1} × {artworkBox?.ActualHeight:F1} DIP)");
        await ExpectSavedQueueAsync("library.1", "library.2");
        Directory.CreateDirectory(Path.Combine(root, "visual-qa"));
        await CapturePolishAsync(Path.Combine(root, "visual-qa", "achievement-overlay.png"), 1, AchievementNotificationBar);
        AchievementNotificationBar.IsOpen = false;
        await ExpectOverlayAsync("library.2", "A newly earned startup achievement follows the restored entry in queue order");
        await ExpectSavedQueueAsync("library.2");
        AchievementNotificationBar.IsOpen = false;
        await ExpectSavedQueueAsync();

        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection(
            new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = Path.Combine(root, "DoomLauncher.sqlite") }.ToString());
        await connection.OpenAsync();
        await using var minutes = connection.CreateCommand();
        minutes.CommandText = "UPDATE GameFiles SET MinutesPlayed=$minutes WHERE Title='Seed 000'";
        var value = minutes.Parameters.AddWithValue("$minutes", 0);
        try
        {
            var verifyAudio = Environment.GetEnvironmentVariable("DOOMLAUNCHER_UI_TEST_AUDIO") == "1";
            var played = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (verifyAudio)
            {
                // Allow the previous cue to finish before observing the refresh popup.
                await Task.Delay(500);
                var player = _achievementCue ?? throw new InvalidOperationException("The achievement audio player was not created.");
                player.MediaEnded += (_, _) => played.TrySetResult();
            }
            value.Value = 1;
            await minutes.ExecuteNonQueryAsync();
            await ViewModel.RefreshAsync();
            await ExpectOverlayAsync("exploration.1", "A real catalog refresh immediately delivers a newly unlocked achievement");
            if (verifyAudio)
            {
                await played.Task.WaitAsync(TimeSpan.FromSeconds(5));
                check(true, "The achievement cue plays to completion again when a new popup appears");
            }
            AchievementNotificationBar.IsOpen = false;
            await ExpectSavedQueueAsync();

            var update = CreateLauncherUpdateDialog(new LauncherRelease("1.9.9",
                new Uri(LauncherUpdateService.Repository + "/releases/download/v1.9.9/test.zip"),
                new string('0', 64), null, LauncherUpdateService.Repository));
            var showing = update.ShowAsync();
            try
            {
                await layout();
                value.Value = 600;
                await minutes.ExecuteNonQueryAsync();
                await ViewModel.RefreshAsync();
                await ExpectSavedQueueAsync("exploration.4");
                await Task.Delay(1200);
                check(HasOpenPopup() && !AchievementNotificationBar.IsOpen,
                    "During a launcher update prompt, the earned achievement stays in the saved queue");
            }
            finally { update.Hide(); await showing; }
            await ExpectOverlayAsync("exploration.4", "The deferred achievement is rendered when the update prompt closes");
            AchievementNotificationBar.IsOpen = false;
            await ExpectSavedQueueAsync();
            await ViewModel.RefreshAsync();
            await Task.Delay(850);
            check(!AchievementNotificationBar.IsOpen, "Another refresh does not replay acknowledged achievements");
        }
        finally
        {
            value.Value = 0;
            await minutes.ExecuteNonQueryAsync();
            await ViewModel.RefreshAsync();
        }
    }

    private static async Task CheckServerLatencyColorsAsync(MultiplayerServerTable table,
        IReadOnlyList<MultiplayerServer> servers, Action<bool, string> check, Func<Task> layout)
    {
        var rows = table.Rows;
        var highContrast = new Windows.UI.ViewManagement.AccessibilitySettings().HighContrast;
        var colors = new HashSet<Windows.UI.Color>();
        // With the active ping sort, these rows separate the first probe from the later bands.
        var otherServers = Enumerable.Range(0, 60).Select(index => servers[0] with
        {
            Name = $"Background server {index + 1}",
            Endpoint = new(System.Net.IPAddress.Loopback, 10700 + index),
            Ping = 50,
        });
        table.SetServers(servers.Concat(otherServers).ToArray());
        await layout();
        foreach (var server in servers)
        {
            rows.ScrollIntoView(server, ScrollIntoViewAlignment.Leading);
            var timeout = System.Diagnostics.Stopwatch.StartNew();
            while (true)
            {
                await layout();
                rows.UpdateLayout();
                var cell = rows.ContainerFromItem(server) is DependencyObject row
                    ? FindDescendant<TextBlock>(row, "LatencyText") : null;
                if (cell is { IsLoaded: true } && ReferenceEquals(cell.DataContext, server) && cell.Text == server.PingText)
                {
                    var foreground = cell.ReadLocalValue(TextBlock.ForegroundProperty);
                    if (foreground is SolidColorBrush brush && !highContrast)
                    {
                        colors.Add(brush.Color);
                        break;
                    }
                    if (highContrast && ReferenceEquals(foreground, DependencyProperty.UnsetValue)) break;
                }
                if (timeout.Elapsed >= TimeSpan.FromSeconds(2))
                    throw new InvalidOperationException($"Native server row '{server.Name}' did not render the expected foreground for {server.PingText}.");
                await Task.Delay(25);
            }
            if (ReferenceEquals(server, servers[0]))
                check(rows.ContainerFromItem(servers[^1]) is null, "The latency fixture includes a row outside the realized viewport");
        }
        if (highContrast)
            check(true, "Native server latency cells inherit the system foreground in high contrast");
        else
            check(colors.Count == servers.Count, "Native server rows render distinct colors for all five latency bands");

        table.SetServers(servers);
        await layout();
        rows.ScrollIntoView(servers[0], ScrollIntoViewAlignment.Leading);
        await layout();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint ReadWindowIcon(nint window, uint message, nint kind, nint parameter);

    private static bool WindowIconMatchesAsset(nint window, int kind, string path)
    {
        var handle = ReadWindowIcon(window, 0x007F, kind, 0); // WM_GETICON; ICON_SMALL/ICON_BIG
        if (handle == 0) return false;
        using var borrowed = System.Drawing.Icon.FromHandle(handle); // Does not own the native HICON.
        using var expected = new System.Drawing.Icon(path, borrowed.Size);
        using var actualBitmap = borrowed.ToBitmap();
        using var expectedBitmap = expected.ToBitmap();
        if (actualBitmap.Size != expectedBitmap.Size) return false;
        for (var y = 0; y < actualBitmap.Height; y++)
            for (var x = 0; x < actualBitmap.Width; x++)
            {
                var actual = actualBitmap.GetPixel(x, y); var target = expectedBitmap.GetPixel(x, y);
                if (actual.A != target.A || (actual.A != 0 && actual.ToArgb() != target.ToArgb())) return false;
            }
        return true;
    }
}
