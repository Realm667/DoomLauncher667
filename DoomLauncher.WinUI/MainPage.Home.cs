using DoomLauncher.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private const double HomeSectionGap = 14;
    // Allow the native vertical scrollbar to expand within the shell's right padding.
    private const double HomeScrollbarGutter = 18;

    private void HomeShowcase_SizeChanged(object sender, SizeChangedEventArgs args) => UpdateHomeShowcase();

    private void UpdateHomeShowcase()
    {
        if (HomeShowcase?.ActualWidth is not > 0)
            return;

        var width = HomeShowcase.ActualWidth;
        var hasRecent = ViewModel.HomeRecent.Count > 0;
        var useSidePanel = hasRecent && width >= 1040;
        HomeShowcase.ColumnSpacing = useSidePanel ? HomeSectionGap : 0;
        HomeShowcase.RowSpacing = hasRecent && !useSidePanel ? HomeSectionGap : 0;
        HomeRecentColumn.Width = new GridLength(useSidePanel ? Math.Clamp(width * 0.24, 290, 365) : 0);
        Grid.SetColumn(HomeRecentPanel, useSidePanel ? 1 : 0);
        Grid.SetRow(HomeFeaturedCard, useSidePanel || !hasRecent ? 0 : 1);
        HomeRecentLayout.MaximumRowsOrColumns = useSidePanel ? 1 : 3;
    }

    private void HomeHeroLayout_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        var width = args.NewSize.Width;
        var columns = width >= 650;
        HomeHeroLayout.RowSpacing = columns ? 0 : HomeSectionGap;
        HomeHeroLayout.ColumnSpacing = columns ? 16 : 0;
        HomeHeroMediaColumn.Width = columns ? new GridLength(1.65, GridUnitType.Star) : new GridLength(0);
        HomeHeroTextRow.Height = columns ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        Grid.SetColumn(HomeHeroMedia, columns ? 1 : 0);
        Grid.SetRow(HomeHeroMedia, columns ? 0 : 1);
        HomeHeroMedia.Height = columns ? 264 : Math.Round(Math.Clamp(width * 0.32, 145, 225));
    }

    private void HomeHeroMedia_SizeChanged(object sender, SizeChangedEventArgs args)
    {
        var width = args.NewSize.Width;
        HomeScreenshotShelf.Width = width >= 315 ? Math.Round(width * 0.41) : 0;
    }

    private void HomeRecentMore_Click(object sender, RoutedEventArgs args)
    {
        ShellNavigation.SelectedItem = ShellNavigation.MenuItems.OfType<NavigationViewItem>()
            .First(item => item.Tag as string == nameof(LibrarySection.Recent));
    }

    private void HomeRail_Loaded(object sender, RoutedEventArgs args)
    {
        if (sender is not GridView { Parent: Grid panel } rail)
            return;
        rail.ApplyTemplate();
        if (FindDescendant<ScrollViewer>(rail) is not { } scroll
            || panel.FindName("HomeRailNavigation") is not StackPanel navigation
            || panel.FindName("HomeRailPrevious") is not Button previous
            || panel.FindName("HomeRailNext") is not Button next)
            return;

        previous.Tag = rail;
        next.Tag = rail;
        AutomationProperties.SetName(previous, Strings.HomePreviousCards);
        AutomationProperties.SetName(next, Strings.HomeNextCards);
        ToolTipService.SetToolTip(previous, Strings.HomePreviousCards);
        ToolTipService.SetToolTip(next, Strings.HomeNextCards);

        void UpdateNavigation()
        {
            navigation.Visibility = scroll.ScrollableWidth > 1 ? Visibility.Visible : Visibility.Collapsed;
            previous.IsEnabled = scroll.HorizontalOffset > 1;
            next.IsEnabled = scroll.ScrollableWidth - scroll.HorizontalOffset > 1;
        }

        void OnViewChanged(object? source, ScrollViewerViewChangedEventArgs eventArgs) => UpdateNavigation();
        var widthCallback = scroll.RegisterPropertyChangedCallback(ScrollViewer.ScrollableWidthProperty, (_, _) => UpdateNavigation());
        scroll.ViewChanged += OnViewChanged;
        rail.Unloaded += OnUnloaded;
        UpdateNavigation();

        void OnUnloaded(object source, RoutedEventArgs eventArgs)
        {
            scroll.UnregisterPropertyChangedCallback(ScrollViewer.ScrollableWidthProperty, widthCallback);
            scroll.ViewChanged -= OnViewChanged;
            rail.Unloaded -= OnUnloaded;
        }
    }

    private void HomeRailPage_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: GridView rail } button
            || FindDescendant<ScrollViewer>(rail) is not { } scroll)
            return;

        var tileWidth = TileWidth + 12;
        var pageSize = Math.Max(1, Math.Floor(scroll.ViewportWidth / tileWidth)) * tileWidth;
        var direction = button.Name == "HomeRailPrevious" ? -1 : 1;
        var offset = Math.Clamp(scroll.HorizontalOffset + direction * pageSize, 0, scroll.ScrollableWidth);
        scroll.ChangeView(offset, null, null);
    }
}
