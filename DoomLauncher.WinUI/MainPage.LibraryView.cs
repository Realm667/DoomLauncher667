using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private void ConfigureLibraryReconciliation()
    {
        ViewModel.VersionPreferencesChanged += () => _userState = ViewModel.WithVersionPreferences(_userState);
        ConfigureVersionKeyboard();
        ConfigureLibraryReconciliation((ReconciledCollection<LibraryItem>)ViewModel.Games, false);
        ConfigureLibraryReconciliation((ReconciledCollection<LibraryItem>)ViewModel.ListRows, true);
    }

    private void ConfigureLibraryReconciliation(ReconciledCollection<LibraryItem> items, bool isList)
    {
        var nativeView = isList ? (ListViewBase)GameList : GameGrid;
        if (isList)
            nativeView.ItemsSource = items.ToArray();

        double vertical = 0, horizontal = 0;
        bool restoreFocus = false;
        DependencyObject? focusBeforeUpdate = null;
        var generation = 0;
        static bool IsInside(DependencyObject? element, DependencyObject ancestor)
        {
            for (; element is not null; element = VisualTreeHelper.GetParent(element))
                if (ReferenceEquals(element, ancestor)) return true;
            return false;
        }
        items.Updating += () =>
        {
            if (isList) _updatingVersionRows = true;
            if (_showList != isList) return;
            var scroll = FindDescendant<ScrollViewer>(nativeView);
            vertical = scroll?.VerticalOffset ?? 0;
            horizontal = scroll?.HorizontalOffset ?? 0;
            focusBeforeUpdate = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
            restoreFocus = IsInside(focusBeforeUpdate, nativeView);
        };
        items.Updated += () =>
        {
            if (isList)
            {
                try
                {
                    // Publish the completed rows once. Updating WinUI's live source during
                    // a scroll lets recycling and collection changes compete over item indices.
                    nativeView.ItemsSource = items.ToArray();
                }
                finally
                {
                    _updatingVersionRows = false;
                }
            }
            if (_showList != isList) return;
            var current = ++generation;
            var savedVertical = vertical; var savedHorizontal = horizontal; var savedFocus = restoreFocus;
            var savedFocusElement = focusBeforeUpdate;
            var focusAfterPublishing = isList && savedFocus
                ? FocusManager.GetFocusedElement(XamlRoot) as DependencyObject
                : null;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                if (current != generation || _loadCancellation.IsCancellationRequested || _showList != isList) return;
                var focusBeforeLayout = isList && savedFocus
                    ? FocusManager.GetFocusedElement(XamlRoot) as DependencyObject
                    : null;
                // ApplyFilter has now restored the final selection. Navigation
                // and Latest enqueue their explicit target viewport afterward.
                SyncSelection();
                var list = _showList ? (ListViewBase)GameList : GameGrid;
                list.UpdateLayout();
                var focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
                var focusSurvived = ReferenceEquals(focused, savedFocusElement)
                    && focused is FrameworkElement { IsLoaded: true };
                var stillInList = IsInside(focused, list);
                // Replacing ItemsSource can move focus to another control automatically.
                // Restore it if nothing has taken focus since the replacement.
                var restoreAfterPublishing = isList
                    && (ReferenceEquals(focusBeforeLayout, savedFocusElement)
                        || ReferenceEquals(focusBeforeLayout, focusAfterPublishing));
                if (savedFocus && !focusSurvived
                    && (restoreAfterPublishing || focused is null or FrameworkElement { IsLoaded: false } || stillInList))
                {
                    // Leave a surviving focus alone. Refocusing a ListView can
                    // initiate another scroll; a new focus outside it belongs
                    // to the user's next action or an open dialog.
                    if (list.ContainerFromItem(isList ? ViewModel.SelectedListRow : ViewModel.SelectedGame) is Control selected)
                        selected.Focus(FocusState.Programmatic);
                    else if (!stillInList)
                        list.Focus(FocusState.Programmatic);
                }
                FindDescendant<ScrollViewer>(list)?.ChangeView(savedHorizontal, savedVertical, null, true);
            });
        };
    }
}
