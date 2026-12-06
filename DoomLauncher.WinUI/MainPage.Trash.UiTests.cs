using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using DoomLauncher.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async Task RunTrashUiChecksAsync(string root, Action<bool, string> check, Func<Task> layout)
    {
        ViewModel.SetSection(LibrarySection.Library);
        RestoreActiveNavigationSelection();
        ViewModel.Filter("");
        ViewModel.SetCategoryFilter(LibraryCategoryFilter.All);
        if (!_showList)
            ViewModeButton_Click(this, new RoutedEventArgs());
        var group = ViewModel.CollectionGroups.First(collection => collection.Title == "Classic campaigns");
        var item = group.Items.First(game => game.Category == "Mod");
        var survivor = group.Items.First(game => game.Category == "Mod" && game.GameFileId != item.GameFileId);
        ViewModel.SelectGame(item.GameFileId);
        SyncSelection();
        GameList.ScrollIntoView(item, ScrollIntoViewAlignment.Leading);
        await layout();

        async Task WaitForAsync(Func<bool> predicate, string label)
        {
            for (var attempt = 0; attempt < 50 && !predicate(); attempt++)
                await Task.Delay(30);
            check(predicate(), label);
            await layout();
        }

        if (!item.IsFavorite)
            await ViewModel.ToggleSelectedFavoriteAsync();
        var button = (Button)LibraryDetailsPane.FindName("TrashButton");
        button.StartBringIntoView();
        await layout();
        check(button.IsEnabled && AutomationProperties.GetName(button) == Strings["MarkTrash"],
            "The native details pane offers Mark as trash");
        await CapturePolishAsync(Path.Combine(root, "visual-qa", "library-trash-before.png"), 1);
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)).Invoke();
        await WaitForAsync(() => item.IsTrash && !item.IsFavorite, "Mark as trash removes the opposite favorite mark");
        var row = FindDescendants<Grid>((DependencyObject)GameList.ContainerFromItem(item), "")
            .FirstOrDefault(grid => grid.Tag is "LibraryColumnGrid");
        check(row?.Opacity == 0.25,
            "The native Library row renders marked entries with 75 percent transparency");
        check(AutomationProperties.GetName(button) == Strings["RemoveTrash"], "Details switch to Remove trash mark");
        await CapturePolishAsync(Path.Combine(root, "visual-qa", "library-trash.png"), 1);

        ViewModel.SelectGame(survivor.GameFileId);
        SyncSelection();
        LibraryTools_Opening(LibraryToolsButton.Flyout!, new object());
        check(HideTrashMenuItem.Text == Strings["HideTrash"],
            "The shared Library tools menu offers Hide trash");
        HideTrash_Click(HideTrashMenuItem, new RoutedEventArgs());
        await WaitForAsync(() => ViewModel.HideTrash && !ViewModel.Games.Contains(item)
            && HideTrashMenuItem.Text == Strings["ShowTrash"],
            "Hide trash removes the marked row and offers Show trash afterwards");
        check(ViewModel.SelectedGame.GameFileId == survivor.GameFileId
            && ViewModel.CollectionGroups.Single(collection => collection.Title == group.Title).Items.All(game => game.GameFileId != item.GameFileId),
            "Filtering preserves an unmarked selection and hides the item in Collections");
        ViewModel.SetSection(LibrarySection.Home);
        var home = ViewModel.HomeBrowse;
        check(ViewModel.HomeHero.GameFileId != item.GameFileId && !ViewModel.HomeRecent.Contains(item)
            && home.Recommendations.Concat(home.Newest).Concat(home.Favorites).Concat(home.Games.SelectMany(game => game.Items)).All(game => game.GameFileId != item.GameFileId),
            "Hidden trash is also excluded from Home sections");
        var saved = await new JsonUserLibraryStateStore().LoadAsync();
        check(saved.HideTrash && saved.TrashGameFileIds?.Contains(item.GameFileId) == true
            && !saved.FavoriteGameFileIds.Contains(item.GameFileId), "Trash and its filter are both persisted");
        ViewModel.SetSection(LibrarySection.Library);
        await ViewModel.RefreshAsync();
        check(ViewModel.HideTrash && ViewModel.Games.All(game => game.GameFileId != item.GameFileId),
            "Catalog refresh retains the saved filter");
        await ApplyTrashChangeAsync(() => ViewModel.SetHideTrashAsync(false));
        var restored = ViewModel.Games.FirstOrDefault(game => game.GameFileId == item.GameFileId)
            ?? throw new InvalidOperationException("Disabling Hide trash did not restore the marked entry.");
        check(restored.IsTrash, "Disabling the filter restores the same marked entry");
        GameList.ScrollIntoView(restored, ScrollIntoViewAlignment.Leading);
        await layout();
        Grid? contextRow = null;
        await WaitForAsync(() =>
        {
            if (GameList.ContainerFromItem(restored) is not ListViewItem container)
                return false;
            contextRow = FindDescendants<Grid>(container, "").FirstOrDefault(grid => grid.Tag is "LibraryColumnGrid"
                && grid.DataContext is LibraryItem row && row.GameFileId == restored.GameFileId && row.IsTrash);
            return contextRow is not null;
        }, "The recycled row is rebound to the restored marked entry");
        var menu = CreateLibraryItemContextMenu(contextRow!)!;
        var remove = menu.Items.OfType<MenuFlyoutItem>().Single(action => action.Text == Strings["RemoveTrash"]);
        ContextTrash_Click(remove, new RoutedEventArgs());
        await WaitForAsync(() => !restored.IsTrash, "The context menu removes the mark from its own row");
        check(ViewModel.SelectedGame.GameFileId == survivor.GameFileId,
            "Marking a context row leaves another selected item selected");
        ViewModel.SelectGame(restored.GameFileId);
        await ViewModel.ToggleTrashAsync(restored.GameFileId);
        await ViewModel.ToggleSelectedFavoriteAsync();
        check(restored.IsFavorite && !restored.IsTrash, "Adding a favorite clears an existing trash mark");
    }
}
