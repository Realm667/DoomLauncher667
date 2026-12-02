using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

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

    private void HomeHeroLayout_SizeChanged(object sender, SizeChangedEventArgs args) => UpdateHomeHeroLayout();

    private void HomeHeroImageOpened(object sender, RoutedEventArgs args) => UpdateHomeHeroLayout();

    private void UpdateHomeHeroLayout()
    {
        if (HomeHeroLayout?.ActualWidth is not > 0) return;

        const double titleRatio = 4d / 3;
        const double screenshotRatio = 16d / 9;
        const double imageGap = 8;
        const double textGap = 16;
        const double minimumTextWidth = 270;
        var padding = HomeHeroLayout.Padding;
        var width = Math.Max(0, HomeHeroLayout.ActualWidth - padding.Left - padding.Right);
        var columns = width >= 660;
        var mediaBudget = columns ? width - minimumTextWidth - textGap : width;
        var hero = ViewModel.HomeHero;
        var showShelf = mediaBudget >= 315 && hero.FeaturedScreenshotsVisibility == Visibility.Visible;
        var hasTwoScreenshots = hero.FeaturedSecondScreenshotVisibility == Visibility.Visible;
        var mainRatio = hero.FeaturedArtworkIsTitle ? titleRatio : DecodedAspect(HomeFeaturedArtwork.Source, titleRatio);
        var firstRatio = DecodedAspect(HomeScreenshotOneBrush.ImageSource, screenshotRatio);
        var secondRatio = DecodedAspect(HomeScreenshotTwoBrush.ImageSource, screenshotRatio);
        var shelfRatio = showShelf ? hasTwoScreenshots ? Math.Max(firstRatio, secondRatio) : firstRatio : 0;
        var shelfRows = hasTwoScreenshots ? 2 : 1;
        var rowGap = hasTwoScreenshots ? imageGap : 0;
        var columnGap = showShelf ? imageGap : 0;
        var preferredHeight = columns ? 264 : Math.Clamp(width * 0.32, 145, 225);
        var fitHeight = (mediaBudget - columnGap + shelfRatio * rowGap / shelfRows) / (mainRatio + shelfRatio / shelfRows);
        var height = Math.Max(0, Math.Floor(Math.Min(preferredHeight, fitHeight)));
        var screenshotHeight = Math.Max(0, (height - rowGap) / shelfRows);

        HomeHeroLayout.RowSpacing = columns ? 0 : HomeSectionGap;
        HomeHeroLayout.ColumnSpacing = columns ? textGap : 0;
        HomeHeroMediaColumn.Width = columns ? GridLength.Auto : new GridLength(0);
        HomeHeroTextRow.Height = columns ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        Grid.SetColumn(HomeHeroMedia, columns ? 1 : 0);
        Grid.SetRow(HomeHeroMedia, columns ? 0 : 1);
        HomeHeroMedia.Height = height;
        HomeTitleFrame.Width = height * mainRatio;
        HomeScreenshotShelf.Visibility = showShelf ? Visibility.Visible : Visibility.Collapsed;
        HomeScreenshotShelf.Margin = new Thickness(columnGap, 0, 0, 0);
        HomeScreenshotShelf.Width = screenshotHeight * shelfRatio;
        HomeScreenshotOne.Width = screenshotHeight * firstRatio;
        HomeScreenshotTwo.Width = screenshotHeight * secondRatio;
    }

    private static double DecodedAspect(ImageSource? source, double fallback) =>
        source is BitmapImage { PixelWidth: > 0, PixelHeight: > 0 } bitmap ? (double)bitmap.PixelWidth / bitmap.PixelHeight : fallback;

    private void HomeRecentMore_Click(object sender, RoutedEventArgs args)
    {
        ShellNavigation.SelectedItem = ShellNavigation.MenuItems.OfType<NavigationViewItem>()
            .First(item => item.Tag as string == nameof(LibrarySection.Recent));
    }


    private enum HomeBrowseSection { Recommended, Newest, Favorites, Game }
    private HomeBrowseSection _homeBrowseSection;
    private string? _selectedHomeGame;
    private bool _updatingHomeBrowse;

    private void HomeBrowseTab_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not ToggleButton { Tag: string tag } || !Enum.TryParse<HomeBrowseSection>(tag, out var section))
            return;

        _homeBrowseSection = section;
        UpdateHomeBrowse();
    }

    private void HomeGamePicker_SelectionChanged(object sender, SelectionChangedEventArgs args)
    {
        if (_updatingHomeBrowse || HomeGamePicker.SelectedItem is not LibraryGroup group)
            return;

        _selectedHomeGame = group.Title;
        UpdateHomeBrowse();
    }

    private void UpdateHomeBrowse()
    {
        if (_updatingHomeBrowse)
            return;

        _updatingHomeBrowse = true;
        try
        {
            foreach (var button in HomeBrowseTabs.Children.OfType<ToggleButton>())
                button.IsChecked = button.Tag as string == _homeBrowseSection.ToString();

            var data = ViewModel.HomeBrowse;
            var isByGame = _homeBrowseSection == HomeBrowseSection.Game;
            HomeGamePicker.Visibility = isByGame && data.Games.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            if (isByGame && !ReferenceEquals(HomeGamePicker.ItemsSource, data.Games))
            {
                HomeGamePicker.ItemsSource = data.Games;
                HomeGamePicker.SelectedItem = data.Games.FirstOrDefault(group => group.Title == _selectedHomeGame)
                    ?? data.Games.FirstOrDefault();
                _selectedHomeGame = (HomeGamePicker.SelectedItem as LibraryGroup)?.Title;
            }

            var (items, emptyMessage) = _homeBrowseSection switch
            {
                HomeBrowseSection.Newest => (data.Newest, "HomeNoDatedMods"),
                HomeBrowseSection.Favorites => (data.Favorites, "HomeNoFavorites"),
                HomeBrowseSection.Game => ((HomeGamePicker.SelectedItem as LibraryGroup)?.Items ?? [], "HomeNoGameMods"),
                _ => (data.Recommendations, "HomeNoRecommendations"),
            };
            if (!ReferenceEquals(HomeGallery.ItemsSource, items))
                HomeGallery.ItemsSource = items;
            HomeBrowseEmpty.Text = Strings[emptyMessage];
            HomeBrowseEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _updatingHomeBrowse = false;
        }
    }

    private void HomeGallery_SizeChanged(object sender, SizeChangedEventArgs args) => UpdateHomeGalleryLayout();

    private void UpdateHomeGalleryLayout()
    {
        if (HomeGallery?.ActualWidth is not > 0)
            return;

        const double gap = 12;
        var width = HomeGallery.ActualWidth;
        var columns = Math.Max(1, (int)Math.Floor((width + gap) / (HomeTileWidth + gap)));
        var cardWidth = (width - gap * (columns - 1)) / columns;
        HomeGalleryLayout.MaximumRowsOrColumns = columns;
        HomeGalleryLayout.MinItemWidth = Math.Min(HomeTileWidth, width);
        HomeGalleryLayout.MinItemHeight = TileLayout.HeightAtWidth(cardWidth);
    }
}
