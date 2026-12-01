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
    private bool _syncingVersionSelection;
    private bool _updatingVersionRows;

    private async void ContextEditIwadGrouping_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not MenuFlyoutItem { Tag: LibraryItem row } || row.Category != "IWAD") return;
        var item = row.VersionGroupTarget ?? row;
        try { await EditIwadGroupingAsync(item); }
        catch (Exception error) { await ShowErrorAsync(Strings["EditIwadGrouping"], error.Message); }
    }

    private async Task EditIwadGroupingAsync(LibraryItem item)
    {
        var current = ViewModel.GetIwadGroupingOverride(item.GameFileId);
        var mode = new ComboBox
        {
            Name = "IwadGroupingMode",
            Header = Strings["IwadGroupingMode"],
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = new[] { Strings["IwadCatalogGrouping"], Strings["IwadCustomGrouping"], Strings["IwadStandalone"] },
            SelectedIndex = current is null ? 0 : current.Group.Length == 0 ? 2 : 1
        };
        var groupNames = ViewModel.GetIwadGroupNames();
        var group = new AutoSuggestBox
        {
            Name = "IwadGroupName",
            Header = Strings["IwadGroupName"],
            Text = current?.Group ?? item.VersionGroupKey,
            MaxSuggestionListHeight = 180,
            PlaceholderText = Strings["IwadGroupPlaceholder"]
        };
        group.TextChanged += (box, args) =>
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput)
                box.ItemsSource = groupNames.Where(name => name.Contains(box.Text, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        };
        var version = new TextBox { Name = "IwadGroupVersion", Header = Strings["IwadGroupVersion"], Text = current?.VersionLabel ?? "", MaxLength = 120 };
        var fields = new StackPanel { Spacing = 10, Children = { group, version } };
        void UpdateMode() => fields.Visibility = mode.SelectedIndex == 1 ? Visibility.Visible : Visibility.Collapsed;
        mode.SelectionChanged += (_, _) => UpdateMode();
        UpdateMode();
        var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = Strings["EditIwadGrouping"],
            Content = new StackPanel { Spacing = 12, Children = {
                new TextBlock { Text = item.Title + (item.DisplayVersion.Length > 0 ? " · " + item.DisplayVersion : ""), TextWrapping = TextWrapping.Wrap },
                mode, fields, error } },
            PrimaryButtonText = Strings["IwadGroupingSave"],
            CloseButtonText = Strings["Cancel"],
            DefaultButton = ContentDialogButton.Primary
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            var name = DatabaseTextSanitizer.SingleLine(group.Text);
            args.Cancel = mode.SelectedIndex == 1 && (name.Length == 0 || name.Length > 120);
            error.Text = args.Cancel ? Strings["IwadGroupInvalidName"] : "";
            error.Visibility = args.Cancel ? Visibility.Visible : Visibility.Collapsed;
        };
        ApplyDialogTheme(dialog);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var typedName = DatabaseTextSanitizer.SingleLine(group.Text);
        var groupName = groupNames.FirstOrDefault(name => StringComparer.OrdinalIgnoreCase.Equals(name, typedName)) ?? typedName;
        var placement = mode.SelectedIndex switch
        {
            1 => new IwadGroupingOverride(groupName, DatabaseTextSanitizer.SingleLine(version.Text)),
            2 => new IwadGroupingOverride(""),
            _ => null
        };
        await ViewModel.SaveIwadGroupingAsync(item.GameFileId, placement);
        SyncSelection();
    }

    private void VersionRow_ItemClick(object sender, ItemClickEventArgs args)
    {
        if (!_syncingVersionSelection && !_updatingVersionRows && args.ClickedItem is LibraryItem row)
            ViewModel.SelectedGame = row;
    }

    private Brush GroupVersionsIconBrush(bool isChecked) => (Brush)Application.Current.Resources[
        isChecked ? "DoomFilledButtonTextBrush" : "TextFillColorPrimaryBrush"];

    private async void GroupVersions_Click(object sender, RoutedEventArgs args)
    {
        try { await ViewModel.SetVersionGroupingAsync(GroupVersionsButton.IsChecked == true); SyncSelection(); }
        catch (Exception error) { await ShowMessageAsync(_app.Localization.Get("NotAvailable"), error.Message); }
    }

    private void VersionToggle_PointerPressed(object sender, PointerRoutedEventArgs args) => args.Handled = true;

    private async void VersionToggle_Click(object sender, RoutedEventArgs args)
    {
        if (sender is not Button { Tag: LibraryItem row }) return;
        try
        {
            // Expanding can recycle the chevron's container while the selected
            // older child becomes visible. Keep focus in the list during that update.
            GameList.Focus(FocusState.Programmatic);
            await ViewModel.ToggleVersionGroupAsync(row); SyncSelection();
            // Retain keyboard focus on the same group chevron across reconciliation.
            if (sender is Control { IsLoaded: true } button) button.Focus(FocusState.Programmatic);
        }
        catch (Exception error) { await ShowMessageAsync(_app.Localization.Get("NotAvailable"), error.Message); }
    }

    private void ConfigureVersionKeyboard()
    {
        foreach (var key in new[] {VirtualKey.Left,VirtualKey.Right})
        {
            var accelerator = new KeyboardAccelerator {Key=key};
            accelerator.Invoked += async (_,args) =>
            {
                // Scoped to this list, including its chevrons. A tooltip must not
                // block arrow keys; dialogs and menu popups have a separate scope.
                if (_isImporting || _isRescraping || ViewModel.IsLoading || !ViewModel.VersionGroupingActive) return;
                var focused = FocusManager.GetFocusedElement(XamlRoot) as DependencyObject;
                var insideList = false;
                for (var element = focused; element is not null; element = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(element))
                    if (ReferenceEquals(element, GameList)) { insideList = true; break; }
                if (!insideList) return;
                var selected = GameList.SelectedItem as LibraryItem;
                var header = selected?.IsVersionGroup == true ? selected : ViewModel.ListRows.FirstOrDefault(row => row.VersionMembers.Contains(selected!));
                if (header is null) return;
                args.Handled = true;
                try { await ViewModel.ToggleVersionGroupAsync(header, key == VirtualKey.Right); SyncSelection(); }
                catch (Exception error) { await ShowMessageAsync(_app.Localization.Get("NotAvailable"), error.Message); }
            };
            GameList.KeyboardAccelerators.Add(accelerator);
        }
    }
}
