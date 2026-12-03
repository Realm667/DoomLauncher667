using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async void ContextGroupMod_Click(object sender, RoutedEventArgs args)
    {
        if (sender is MenuFlyoutItem { Tag: LibraryItem item })
            await ShowManualModGroupingAsync(item);
    }

    private async Task ShowManualModGroupingAsync(LibraryItem item)
    {
        var candidates = ViewModel.CatalogItems
            .Where(mod => mod.Category == "Mod" && mod.GameFileId != item.GameFileId)
            .OrderBy(mod => mod.Title, StringComparer.CurrentCultureIgnoreCase)
            .Select(mod => new ModGroupingChoice(mod.GameFileId, $"{mod.Title} · {Path.GetFileName(mod.FileName)}"))
            .ToArray();
        var search = new TextBox { PlaceholderText = Strings["FilterMods"] };
        var matches = new ListView { Name = "ModGroupingList", ItemsSource = candidates, Height = 240,
            DisplayMemberPath = nameof(ModGroupingChoice.Label), SelectionMode = ListViewSelectionMode.Single };
        var body = new StackPanel { Width = UiLayoutPolicy.DialogWidth(XamlRoot.Size.Width, 500), Spacing = 10 };
        body.Children.Add(new TextBlock { Text = item.Title, TextWrapping = TextWrapping.Wrap, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        body.Children.Add(new TextBlock { Text = Strings["GroupModHelp"], TextWrapping = TextWrapping.Wrap });
        body.Children.Add(search);
        body.Children.Add(matches);
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, Title = Strings["GroupMod"], Content = body,
            PrimaryButtonText = Strings["Save"], CloseButtonText = Strings["Cancel"], IsPrimaryButtonEnabled = false,
        };
        search.TextChanged += (_, _) => matches.ItemsSource = string.IsNullOrWhiteSpace(search.Text) ? candidates
            : candidates.Where(candidate => candidate.Label.Contains(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase)).ToArray();
        matches.SelectionChanged += (_, _) => dialog.IsPrimaryButtonEnabled = matches.SelectedItem is ModGroupingChoice;
        ApplyDialogTheme(dialog);
        FitDialogToViewport(dialog);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary && matches.SelectedItem is ModGroupingChoice older)
            await ChangeModGroupingAsync(item, older.Id);
    }

    private async void ContextUngroupMod_Click(object sender, RoutedEventArgs args)
    {
        if (sender is MenuFlyoutItem { Tag: LibraryItem item })
            await ChangeModGroupingAsync(item, null);
    }

    private async Task ChangeModGroupingAsync(LibraryItem item, int? olderId)
    {
        try
        {
            await ViewModel.SetManualModGroupAsync(item.GameFileId, olderId, _loadCancellation.Token);
            if (olderId.HasValue && !_showList) ViewModeButton_Click(this, new RoutedEventArgs());
            SyncSelection();
        }
        catch (OperationCanceledException) when (_loadCancellation.IsCancellationRequested) { }
        catch (Exception error) { await ShowErrorAsync(Strings[olderId.HasValue ? "GroupMod" : "UngroupMod"], error.Message); }
    }

    private sealed record ModGroupingChoice(int Id, string Label);

    private async void ContextUpdateMod_Click(object sender, RoutedEventArgs args)
    {
        if (sender is MenuFlyoutItem { Tag: LibraryItem item })
            await PickModUpdateAsync(item.VersionGroupTarget ?? item);
    }

    private async void UpdateSelectedMod_Click(object sender, RoutedEventArgs args) =>
        await PickModUpdateAsync(ViewModel.SelectedGame);

    private async Task PickModUpdateAsync(LibraryItem game)
    {
        if (_isImporting || _isRescraping || ViewModel.IsLoading || ViewModel.IsLaunching || ViewModel.IsGameRunning
            || game.Category != "Mod" || CreateModFilePicker() is not { } picker)
            return;
        _isImporting = true;
        try
        {
            if (await picker.PickSingleFileAsync() is { } source)
                await ShowModUpdateAsync(game, source.Path);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { await ShowErrorAsync(Strings["UpdateModTitle"], error.Message); }
        finally { _isImporting = false; }
    }

    private async Task ShowModUpdateAsync(LibraryItem game, string path)
    {
        var title = Strings["UpdateModTitle"];
        var content = new StackPanel { Width = UiLayoutPolicy.DialogWidth(XamlRoot.Size.Width, 500), Spacing = 10 };
        content.Children.Add(new TextBlock { Text = game.Title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock { Text = Path.GetFileName(path), TextWrapping = TextWrapping.Wrap });
        content.Children.Add(new TextBlock { Text = Strings["ModUpdateChoice"], TextWrapping = TextWrapping.Wrap });
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            Content = content,
            PrimaryButtonText = Strings["ModUpdateKeep"],
            SecondaryButtonText = Strings["ModUpdateReplace"],
            CloseButtonText = Strings["Cancel"],
            DefaultButton = ContentDialogButton.Primary,
        };
        ApplyDialogTheme(dialog);
        FitDialogToViewport(dialog);
        var choice = await dialog.ShowAsync();
        if (choice == ContentDialogResult.None) return;

        var keep = choice == ContentDialogResult.Primary;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(_loadCancellation.Token);
        var updated = await RunProgressDialogAsync(title, game.Title, progress => ViewModel.UpdateModArchiveAsync(
            game.GameFileId, path, keep, new Progress<double>(value => progress.Report(100 * value)), cancellation.Token), cancellation: cancellation);
        if (updated is null)
        {
            ShowFeedback(title, Strings["ModUpdateRefreshNeeded"], InfoBarSeverity.Warning);
            return;
        }

        if (keep && !_showList) ViewModeButton_Click(this, new RoutedEventArgs());
        OpenOverviewGame(updated);
        ShowFeedback(title, Strings[keep ? "ModUpdateKept" : "ModUpdateReplaced"], InfoBarSeverity.Success);
    }
}
