using DoomLauncher.WinUI.ViewModels;
using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private bool CanUseLibraryShortcuts => !_isImporting && !_isRescraping && !ViewModel.IsLoading && !HasOpenPopup();
    private readonly Stack<LibrarySection> _navigationHistory = new();
    private bool _navigatingBack;
    private bool _restoringViewControls;

    private ScrollViewer? SectionScrollViewer(LibrarySection section) => section switch
    {
        LibrarySection.Home => HomeScrollViewer,
        LibrarySection.Generate => GenerateScrollViewer,
        LibrarySection.Achievements => AchievementsScrollViewer,
        LibrarySection.Discover => DiscoverScrollViewer,
        LibrarySection.Collections when CollectionDetailHost.Visibility != Visibility.Visible && _showCollectionList
            => CollectionListHost,
        LibrarySection.Collections => FindDescendant<ScrollViewer>(
            CollectionDetailHost.Visibility == Visibility.Visible
                ? (_showCollectionDetailList ? CollectionDetailGameList : CollectionDetailGameGrid)
                : CollectionOverviewHost),
        _ => FindDescendant<ScrollViewer>(_showList ? GameList : GameGrid),
    };

    private async Task RestoreSectionScrollAsync(LibrarySection section, int revision)
    {
        var offset = _sectionScrollOffsets.GetValueOrDefault(section);
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (revision != _sectionScrollRevision || ViewModel.ActiveSection != section || _loadCancellation.IsCancellationRequested)
                return;

            if (SectionScrollViewer(section) is { } viewer)
            {
                viewer.UpdateLayout();
                var availableOffset = Math.Min(offset, viewer.ScrollableHeight);
                if (Math.Abs(viewer.VerticalOffset - availableOffset) >= 1)
                    viewer.ChangeView(null, availableOffset, null, true);
                else if (availableOffset == offset)
                    return;
            }
            // The recycled list can still be measuring its new rows on the first frame.
            await Task.Delay(30);
        }
    }

    private void RestoreViewControls()
    {
        _restoringViewControls = true;
        try
        {
            SortOrderBox.SelectedItem = SortOrderBox.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(item => item.Tag?.ToString() == ViewModel.SortOrder.ToString());
            RestoreFilterButtons();
        }
        finally { _restoringViewControls = false; }
        UpdateSortDescription();
    }

    private void RestoreFilterButtons()
    {
        var category = ViewModel.CurrentCategoryFilter;
        var collection = ViewModel.CurrentCollectionFilter;
        AllFilterButton.IsChecked = collection is null && category == LibraryCategoryFilter.All;
        IwadFilterButton.IsChecked = collection is null && category == LibraryCategoryFilter.Iwads;
        ModsFilterButton.IsChecked = collection is null && category == LibraryCategoryFilter.Mods;
        UnplayedFilterButton.IsChecked = collection is null && category == LibraryCategoryFilter.Unplayed;
        foreach (var button in _collectionFilterButtons)
            button.IsChecked = string.Equals(button.Tag?.ToString(), collection, StringComparison.OrdinalIgnoreCase);
    }

    private void ConfigureKeyboardNavigation()
    {
        var details = new KeyboardAccelerator { Key = VirtualKey.D, Modifiers = VirtualKeyModifiers.Control };
        details.Invoked += async (_, args) =>
        {
            if (_isImporting || _isRescraping || ViewModel.IsLoading || _activeThemedDialog is not null ||
                (ViewModel.LibraryVisibility != Visibility.Visible && ViewModel.ActiveSection != LibrarySection.Collections)) return;
            var entry = ViewModel.SelectedGame;
            for (var element = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
                 element is not null; element = VisualTreeHelper.GetParent(element))
            {
                if (element is TextBox or RichEditBox or ComboBox) return;
                if (element is ListViewItem { Content: LibraryItem focused })
                {
                    entry = focused;
                    break;
                }
            }
            if (entry.IsPlaceholder) return;
            args.Handled = true;
            await ShowFullEntryAsync(entry);
        };
        KeyboardAccelerators.Add(details);
        var import = new KeyboardAccelerator { Key = VirtualKey.I, Modifiers = VirtualKeyModifiers.Control };
        import.Invoked += (_, args) =>
        {
            if (!CanUseLibraryShortcuts) return;
            args.Handled = true;
            ImportButton_Click(this, new RoutedEventArgs());
        };
        KeyboardAccelerators.Add(import);
        var refresh = new KeyboardAccelerator { Key = VirtualKey.F5 };
        refresh.Invoked += (_, args) =>
        {
            if (!CanUseLibraryShortcuts || ViewModel.StandardToolbarVisibility != Visibility.Visible) return;
            args.Handled = true;
            RefreshButton_Click(this, new RoutedEventArgs());
        };
        KeyboardAccelerators.Add(refresh);
        var back = new KeyboardAccelerator { Key = VirtualKey.Left, Modifiers = VirtualKeyModifiers.Menu };
        back.Invoked += (_, args) => { if (CanUseLibraryShortcuts) args.Handled = GoBack(); };
        KeyboardAccelerators.Add(back);
        var escape = new KeyboardAccelerator { Key = VirtualKey.Escape };
        escape.Invoked += async (_, args) =>
        {
            if (!CanUseLibraryShortcuts) return;
            if (SearchBox.Text.Length > 0)
            {
                _searchCancellation?.Cancel(); SearchBox.Text = string.Empty;
                args.Handled = true;
                if (ViewModel.ActiveSection == LibrarySection.Discover)
                    await ViewModel.SearchDiscoverAsync(string.Empty, _loadCancellation.Token);
                else ViewModel.Filter(string.Empty);
            }
            else args.Handled = GoBack();
        };
        KeyboardAccelerators.Add(escape);
        foreach (var list in new Control[] { GameList, GameGrid })
        {
            list.UseSystemFocusVisuals = true;
            var play = new KeyboardAccelerator { Key = VirtualKey.Enter };
            play.Invoked += async (_, args) =>
            {
                if (!CanUseLibraryShortcuts) return;
                var focused = FocusManager.GetFocusedElement(XamlRoot);
                if (focused is not ListViewItem and not GridViewItem && !ReferenceEquals(focused, GameList) && !ReferenceEquals(focused, GameGrid)) return;
                args.Handled = true;
                await ViewModel.LaunchSelectedAsync(_loadCancellation.Token);
            };
            list.KeyboardAccelerators.Add(play);
        }
    }

    private bool HasOpenPopup() => XamlRoot is not null
        && VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).Count > 0;

    private void RememberNavigation(LibrarySection previous, LibrarySection next)
    {
        if (_navigatingBack) { _navigatingBack = false; return; }
        if (previous != next) _navigationHistory.Push(previous);
    }

    private bool GoBack()
    {
        if (!_navigationHistory.TryPop(out var previous)) return false;
        var item = ShellNavigation.MenuItems.OfType<NavigationViewItem>()
            .FirstOrDefault(item => string.Equals(item.Tag?.ToString(), previous.ToString(), StringComparison.OrdinalIgnoreCase));
        if (item is null) return false;
        _navigatingBack = true;
        ShellNavigation.SelectedItem = item;
        return true;
    }

    private async void FullEntry_Click(object sender, RoutedEventArgs args) => await ShowFullEntryAsync(ViewModel.SelectedGame);

    private async Task ShowFullEntryAsync(LibraryItem entry)
    {
        await FeatureDialog(Strings["FullEntry"], new ScrollViewer
        {
            MaxHeight = UiLayoutPolicy.DialogHeight(XamlRoot.Size.Height),
            Content = new TextBlock { Width = UiLayoutPolicy.DialogWidth(XamlRoot.Size.Width, 480),
                Text = entry.FullEntryText, IsTextSelectionEnabled = true, TextWrapping = TextWrapping.Wrap },
        }).ShowAsync();
    }
}
