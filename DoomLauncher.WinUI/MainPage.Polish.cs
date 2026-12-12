using DoomLauncher.WinUI.Services;
using DoomLauncher.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private readonly DispatcherTimer _feedbackTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    private bool _arrangingResponsiveLayout;
    internal UiLayoutProfile? CurrentLayoutProfile { get; private set; }
    private ContentDialog? _activeThemedDialog;

    private void ResponsiveLayout_SizeChanged(object sender, SizeChangedEventArgs args) => ApplyResponsiveLayout();

    private async void EmptyStateAction_Click(object sender, RoutedEventArgs args)
    {
        switch (ViewModel.EmptyStateActionKey)
        {
            case "ImportAction":
                ImportButton_Click(sender, args);
                break;
            case "ShowTrash":
                await ApplyTrashChangeAsync(() => ViewModel.SetHideTrashAsync(false, _loadCancellation.Token));
                break;
            case "Library":
                ShellNavigation.SelectedItem = LibraryNavigationItem;
                break;
            case "ClearFilters":
                ClearLibraryFilters();
                SyncSelection();
                break;
        }
    }

    private void ClearLibraryFilters()
    {
        _searchCancellation?.Cancel();
        SearchBox.Text = string.Empty;
        ViewModel.ClearLibraryFilters();
        RestoreFilterButtons();
    }

    private async void LibraryErrorDetails_Click(object sender, RoutedEventArgs args) =>
        await ShowErrorAsync(Strings["LibraryLoadFailed"], ViewModel.ErrorMessage);

    internal void ApplyResponsiveLayout(double? testWidth = null, double? testHeight = null)
    {
        if (_arrangingResponsiveLayout || ContentLayout is null || ActualWidth <= 0) return;
        _arrangingResponsiveLayout = true;
        try
        {
            var profile = UiLayoutPolicy.ForViewport(testWidth ?? ActualWidth, testHeight ?? ActualHeight);
            if(CurrentLayoutProfile?.CompactNavigation!=profile.CompactNavigation)
            {
                ShellNavigation.PaneDisplayMode = profile.CompactNavigation ? NavigationViewPaneDisplayMode.LeftCompact : NavigationViewPaneDisplayMode.Left;
                ShellNavigation.IsPaneOpen = !profile.CompactNavigation;
            }
            CurrentLayoutProfile = profile;
            ((DoomLauncher.WinUI.Models.AccordionDensityLayout)Resources["AccordionDensityLayout"]).FitViewport(testHeight ?? ActualHeight);
            NavigationBrand.Visibility = ShellNavigation.IsPaneOpen ? Visibility.Visible : Visibility.Collapsed;
            SidebarStatistics.Visibility = NavigationBrand.Visibility;
            ShellNavigation.IsPaneToggleButtonVisible = profile.CompactNavigation;
            ContentLayout.Padding = new Thickness(profile.Padding, 14, profile.Padding, 16);
            ApplyHeaderLayout(profile);
            HomeScrollViewer.Margin = new Thickness(0, 0, -Math.Min(profile.Padding, HomeScrollbarGutter), 0);
            Grid.SetRow(LibraryViewTools, profile.StackedTools ? 1 : 0);
            Grid.SetColumn(LibraryViewTools, profile.StackedTools ? 0 : 1);
            Grid.SetColumnSpan(LibraryViewTools, profile.StackedTools ? 2 : 1);
            LibraryViewTools.Margin = new Thickness(0, profile.StackedTools ? 8 : 0, 0, 0);
            LibraryDetailsColumn.Width = new GridLength(profile.InlineDetails ? profile.DetailsWidth : 0);
            LibraryDetailsPane.Visibility = profile.InlineDetails ? Visibility.Visible : Visibility.Collapsed;
            CompactDetailsButton.Visibility = profile.InlineDetails ? Visibility.Collapsed : Visibility.Visible;
            CompactDetailsButton.IsEnabled = !ViewModel.SelectedGame.IsPlaceholder;
            if (CollectionWorkspace is not null)
            {
                CollectionGridDetailsColumn.Width = LibraryDetailsColumn.Width;
                CollectionListDetailsColumn.Width = LibraryDetailsColumn.Width;
                CompactCollectionDetailsButton.Visibility = CompactDetailsButton.Visibility;
                CompactCollectionDetailsButton.IsEnabled = CompactDetailsButton.IsEnabled;
            }
        }
        finally { _arrangingResponsiveLayout = false; }
    }

    private void CollectionToolbarHost_SizeChanged(object sender, SizeChangedEventArgs args) =>
        LayoutCollectionToolbar(args.NewSize.Width);

    private void LayoutCollectionToolbar(double width)
    {
        if (width <= 0 || CollectionToolbarTrailing is null || CollectionsViewTools is null) return;
        var showingDetail = _selectedCollectionGroup is not null;
        var stacked = width < (showingDetail ? 980 : 720);
        Grid.SetRow(CollectionToolbarTrailing, stacked ? 1 : 0);
        Grid.SetColumn(CollectionToolbarTrailing, stacked ? 0 : 1);
        Grid.SetColumnSpan(CollectionToolbarTrailing, stacked ? 2 : 1);
        CollectionToolbarTrailing.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        CollectionToolbarTrailing.MaxWidth = width;
        var splitGroups = showingDetail && width < 790;
        Grid.SetRow(CollectionsViewTools, splitGroups ? 1 : 0);
        Grid.SetColumn(CollectionsViewTools, showingDetail && !splitGroups ? 1 : 0);
        CollectionToolbarTrailing.ColumnSpacing = showingDetail && !splitGroups ? 12 : 0;
    }

    private void LibraryTable_SizeChanged(object sender, SizeChangedEventArgs args) =>
        ColumnLayout.SetAvailableWidth(TableColumns.ContentWidth(args.NewSize.Width));

    private void CollectionTable_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        if (args.NewSize.Width > 0)
            CollectionColumnLayout.SetAvailableWidth(TableColumns.ContentWidth(args.NewSize.Width));
    }

    private void GeneratedTable_SizeChanged(object sender, SizeChangedEventArgs args) =>
        ((Models.ListColumnLayout)Resources["GeneratedTableColumnLayout"])
            .SetAvailableWidth(TableColumns.ContentWidth(args.NewSize.Width));

    private void DiscoverHost_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        var (width, height) = (args.NewSize.Width, args.NewSize.Height);
        if (width <= 0 || height <= 0) return;
        var stacked = UiLayoutPolicy.StackDiscoverSections(width);
        DiscoverHost.ColumnSpacing = stacked ? 0 : 14;
        DiscoverSecondaryColumn.Width = stacked ? new GridLength(0) : new GridLength(4, GridUnitType.Star);
        DiscoverSecondaryRow.Height = new GridLength(stacked ? UiLayoutPolicy.DiscoverCollectionsHeight(height) : 0);
        DiscoverCollectionSection.Margin = stacked ? new Thickness(0, 10, 0, 0) : new Thickness(0);
        Grid.SetRow(DiscoverCollectionSection, stacked ? 2 : 0);
        Grid.SetColumn(DiscoverCollectionSection, stacked ? 0 : 1);
        Grid.SetRowSpan(DiscoverCollectionSection, stacked ? 1 : 2);
        DiscoverScrollViewer.Padding = new Thickness(0, 0, stacked ? 0 : 14, 0);
        DiscoverScrollViewer.HorizontalScrollMode = ScrollMode.Disabled;
    }

    private void ApplyHeaderLayout(UiLayoutProfile profile)
    {
        var isHome = ViewModel.ActiveSection == LibrarySection.Home;
        var availableWidth = ContentLayout.ActualWidth - profile.Padding * 2;
        var separateSearchRow = isHome && availableWidth < 570;
        var stackedHeader = profile.StackedHeader || separateSearchRow;

        Grid.SetColumnSpan(PageHeading, separateSearchRow ? 2 : stackedHeader ? 3 : 1);
        Grid.SetRow(PageSearchControls, stackedHeader ? 1 : 0);
        Grid.SetColumn(PageSearchControls, stackedHeader ? 0 : 1);
        Grid.SetColumnSpan(PageSearchControls, separateSearchRow ? 3 : stackedHeader ? 2 : 1);
        Grid.SetRow(PageTools, stackedHeader && !separateSearchRow ? 1 : 0);
        SearchColumn.Width = new GridLength(stackedHeader ? 0 : isHome ? 540 : 300);

        if (isHome)
        {
            HomeTileSizeSlider.Width = availableWidth < 740 ? 92 : 136;
            HomeTileSizeLabel.Visibility = availableWidth < 440 ? Visibility.Collapsed : Visibility.Visible;
        }
    }

    private void ObsidianOptions_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        var width = args.NewSize.Width;
        if (width <= 0) return;
        var columns = UiLayoutPolicy.GeneratorColumns(width);
        ObsidianSetupColumn.Width = new GridLength(columns == 3 ? 1.15 : 1, GridUnitType.Star);
        ObsidianArchitectureColumn.Width = new GridLength(columns >= 2 ? 1 : 0, GridUnitType.Star);
        ObsidianCombatColumn.Width = new GridLength(columns == 3 ? 1.20 : 0, GridUnitType.Star);
        ObsidianOptionsGrid.ColumnSpacing = columns == 1 ? 0 : 16;
        Grid.SetRow(ObsidianArchitectureCard, columns == 1 ? 1 : 0);
        Grid.SetColumn(ObsidianArchitectureCard, columns == 1 ? 0 : 1);
        Grid.SetRow(ObsidianCombatCard, columns == 3 ? 0 : columns == 2 ? 1 : 2);
        Grid.SetColumn(ObsidianCombatCard, columns == 3 ? 2 : 0);
        Grid.SetColumnSpan(ObsidianCombatCard, columns == 2 ? 2 : 1);

        var combatColumns = columns == 2 ? 5 : width < 475 ? 2 : 3;
        for (var column = 0; column < ObsidianCombatFields.ColumnDefinitions.Count; column++)
            ObsidianCombatFields.ColumnDefinitions[column].Width = new GridLength(column < combatColumns ? 1 : 0, GridUnitType.Star);
        for (var index = 0; index < ObsidianCombatFields.Children.Count; index++)
        {
            var field = (FrameworkElement)ObsidianCombatFields.Children[index];
            Grid.SetRow(field, index / combatColumns);
            Grid.SetColumn(field, index % combatColumns);
        }
    }

    private async void CompactDetails_Click(object sender, RoutedEventArgs args)
    {
        if (ViewModel.SelectedGame.IsPlaceholder || HasOpenPopup()) return;
        var pane = new GameDetailsPane { ViewModel = ViewModel, DataContext = Strings,
            Width = UiLayoutPolicy.DialogWidth(XamlRoot.Size.Width, 440), Height = UiLayoutPolicy.DialogHeight(XamlRoot.Size.Height) - 40 };
        var flyout = new Flyout { Content = pane };
        pane.PlayRequested += (_,e) => { flyout.Hide(); PlayButton_Click(this,e); }; pane.LaunchOptionsRequested += LaunchOptionsButton_Click;
        pane.AddModRequested += async (_, _) =>
        {
            var game = ViewModel.SelectedGame;
            flyout.Hide();
            await ShowModLoadOrderAsync(game);
            if (ViewModel.SelectedGame.GameFileId == game.GameFileId && sender is FrameworkElement { IsLoaded: true } anchor)
                flyout.ShowAt(anchor);
        };
        pane.LaunchWithOptionsRequested += LaunchWithOptionsButton_Click;
        pane.FavoriteRequested += FavoriteButton_Click; pane.FinishedRequested += FinishedButton_Click;
        pane.TrashRequested += (_, e) => { if (ViewModel.HideTrash) flyout.Hide(); TrashButton_Click(pane, e); };
        pane.QueueRequested += PersonalQueue_Click;
        // Other workflows use ContentDialogs. Close the details flyout first to
        // avoid nesting dialogs and preserve the invoking control's focus.
        void OpenAfterClose(RoutedEventHandler action, object? source, RoutedEventArgs e) { flyout.Hide(); action(source ?? this, e); }
        pane.EditRequested += (s,e) => OpenAfterClose(EditButton_Click,s,e);
        pane.UpdateModRequested += (s,e) => OpenAfterClose(UpdateSelectedMod_Click,s,e);
        pane.RescrapeRequested += (s,e) => OpenAfterClose(RescrapeIdGamesButton_Click,s,e);
        pane.ManageCollectionsRequested += (s,e) => OpenAfterClose(ManageCollectionsButton_Click,s,e);
        pane.ReadMoreRequested += (s,e) => OpenAfterClose(ReadMoreButton_Click,s,e);
        pane.MapsRequested += (s,e) => OpenAfterClose(MapsProgress_Click,s,e);
        pane.MapCaptureRequested += (s,e) => OpenAfterClose(MapCapture_Click,s,e);
        pane.SavesRequested += (s,e) => OpenAfterClose(Saves_Click,s,e);
        pane.HistoryRequested += (s,e) => OpenAfterClose(MetadataHistory_Click,s,e);
        pane.ScreenshotOpenRequested += (s,e) => { flyout.Hide(); SidebarScreenshotOpen(s,e); };
        pane.ScreenshotDeleteRequested += (s,e) => { flyout.Hide(); SidebarScreenshotDelete(s,e); };
        pane.ScreenshotBatchDeleteRequested += (s,e) => { flyout.Hide(); SidebarScreenshotsDelete(s,e); };
        flyout.ShowAt((FrameworkElement)sender);
        await Task.CompletedTask;
    }

    private void ShowFeedback(string title, string message, InfoBarSeverity severity = InfoBarSeverity.Informational, IconSource? icon = null)
    {
        _feedbackTimer.Stop(); FeedbackBar.Title = title; FeedbackBar.Severity = severity;
        FeedbackBar.IconSource = icon;
        FeedbackBar.Message = message.Length > 350 ? message[..350] + "…" : message;
        FeedbackBar.ActionButton = null;
        if (message.Length > 350)
        {
            var details = new Button { Content = Strings["Details"] };
            details.Click += async (_,_) => await ShowMessageAsync(title, message);
            FeedbackBar.ActionButton = details;
        }
        FeedbackBar.IsOpen = true;
        if (message.Length <= 350 && severity != InfoBarSeverity.Error) _feedbackTimer.Start();
    }

    private void ConfigurePolish()
    {
        Loaded += (_,_) => ApplyResponsiveLayout();
        void RefreshNavigationChrome() { NavigationBrand.Visibility=ShellNavigation.IsPaneOpen?Visibility.Visible:Visibility.Collapsed;SidebarStatistics.Visibility=NavigationBrand.Visibility; }
        ShellNavigation.PaneOpened += (_,_) => RefreshNavigationChrome();
        ShellNavigation.PaneClosed += (_,_) => RefreshNavigationChrome();
        _feedbackTimer.Tick += (_,_) => { _feedbackTimer.Stop(); FeedbackBar.IsOpen = false; };
        Unloaded += (_,_) => _feedbackTimer.Stop();
        var details = new KeyboardAccelerator { Key = VirtualKey.D, Modifiers = VirtualKeyModifiers.Control };
        details.Invoked += (_,e) =>
        {
            var target=ViewModel.ActiveSection==LibrarySection.Collections?CompactCollectionDetailsButton:CompactDetailsButton;
            var visibleSection=ViewModel.LibraryVisibility==Visibility.Visible
                || ViewModel.ActiveSection==LibrarySection.Collections && CollectionDetailHost.Visibility==Visibility.Visible;
            if(CanUseLibraryShortcuts && visibleSection && target.Visibility==Visibility.Visible)
            { e.Handled=true;CompactDetails_Click(target,new RoutedEventArgs()); }
        };
        KeyboardAccelerators.Add(details);
        ConfigureListContextShortcut(GameList);
        ConfigureListContextShortcut(GameGrid);
        foreach (var nav in ShellNavigation.MenuItems.OfType<NavigationViewItem>())
        {
            nav.SetBinding(AutomationProperties.NameProperty,new Microsoft.UI.Xaml.Data.Binding { Source=nav,Path=new PropertyPath("Content") });
            nav.SetBinding(ToolTipService.ToolTipProperty,new Microsoft.UI.Xaml.Data.Binding { Source=nav,Path=new PropertyPath("Content") });
        }
    }

    private void ConfigureListContextShortcut(Control list)
    {
        list.UseSystemFocusVisuals = true;
        var menu = new KeyboardAccelerator { Key = VirtualKey.F10, Modifiers = VirtualKeyModifiers.Shift };
        menu.Invoked += (_, e) =>
        {
            if (!CanUseLibraryShortcuts || CreateLibraryItemContextMenu(list) is not { } flyout) return;
            e.Handled = true;
            flyout.ShowAt(list);
        };
        list.KeyboardAccelerators.Add(menu);
    }

    private void UpdateSortDescription()
    {
        var restoring=_restoringViewControls;
        _restoringViewControls=true;
        try
        {
        foreach(var selected in new[] { (SortOrderBox,ViewModel.SortOrder), (CollectionSortOrderBox,ViewModel.CollectionSortOrder) })
            if(!selected.Item1.Items.OfType<ComboBoxItem>().Any(item=>item.Tag?.ToString()==selected.Item2.ToString()))
                selected.Item1.Items.Add(new ComboBoxItem { Tag=selected.Item2.ToString(),Content=Strings[selected.Item2.ToString()] });
        foreach (var pair in new[] { (SortOrderBox, ViewModel.SortOrder, ViewModel.SortDescending),
            (CollectionSortOrderBox, ViewModel.CollectionSortOrder, ViewModel.CollectionSortDescending) })
            foreach (var item in pair.Item1.Items.OfType<ComboBoxItem>())
                if (item.Tag is string key)
                {
                    var active = key.Equals(pair.Item2.ToString(), StringComparison.OrdinalIgnoreCase);
                    var direction = key is "Title" or "Author" ? (pair.Item3 ? "Z–A" : "A–Z") : (pair.Item3 ? "↓" : "↑");
                    item.Content = Strings[key] + (active ? " · " + direction : "");
                    if (active) { ToolTipService.SetToolTip(pair.Item1, item.Content); AutomationProperties.SetHelpText(pair.Item1, item.Content.ToString()); }
                }
            // WinUI copies the selected item's content into SelectionBoxItem.
            // Refresh that copy after localization/direction changes, without
            // interpreting a visual update as a new sorting command.
            foreach(var selected in new[] { (SortOrderBox,ViewModel.SortOrder), (CollectionSortOrderBox,ViewModel.CollectionSortOrder) })
            {
                selected.Item1.SelectedItem=null;
                selected.Item1.SelectedItem=selected.Item1.Items.OfType<ComboBoxItem>().First(item=>item.Tag?.ToString()==selected.Item2.ToString());
            }
        }
        finally { _restoringViewControls=restoring; }
    }

    private static IEnumerable<T> VisualDescendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in VisualDescendants<T>(child)) yield return nested;
        }
    }

    private void FitDialogToViewport(ContentDialog dialog)
    {
        if (XamlRoot is null) return;
        var width = UiLayoutPolicy.DialogWidth(XamlRoot.Size.Width, 1080);
        var height = UiLayoutPolicy.DialogHeight(XamlRoot.Size.Height);
        dialog.Resources["ContentDialogMinWidth"] = Math.Min(420d, width);
        dialog.Resources["ContentDialogMaxWidth"] = width + 48;
        dialog.MaxWidth = XamlRoot.Size.Width - 16;
        dialog.MaxHeight = XamlRoot.Size.Height - 16;
        if (dialog.Content is FrameworkElement content)
        {
            content.MaxWidth = Math.Min(content.MaxWidth, width);
            content.MaxHeight = Math.Min(content.MaxHeight, height);
            if (!double.IsNaN(content.Width)) content.Width = Math.Min(content.Width, width);
            content.MinWidth = Math.Min(content.MinWidth, width);
            foreach (var element in VisualDescendants<FrameworkElement>(content))
            {
                element.MinWidth = Math.Min(element.MinWidth, width);
                if (!double.IsNaN(element.Width) && element.Width > width) element.Width = width;
                if (element is ScrollViewer) element.MaxHeight = Math.Min(element.MaxHeight, height);
            }
        }
    }
}
