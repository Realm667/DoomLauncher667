using System.Text;
using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async Task VerifyModUpdateUiAsync(string root, Action<bool, string> check, Func<Task> layout)
    {
        var source = Path.Combine(root, "versioned-ui-mod.wad");
        void WriteMod(string map)
        {
            using var wad = new BinaryWriter(File.Create(source));
            wad.Write("PWAD"u8);
            wad.Write(1);
            wad.Write(12);
            wad.Write(12);
            wad.Write(0);
            wad.Write(Encoding.ASCII.GetBytes(map.PadRight(8, '\0')));
        }

        WriteMod("MAP01");
        var old = await _app.NativeLibraryService.ImportAsync(source);
        var listMode = _showList;
        var keepId = 0;
        try
        {
            await ViewModel.RefreshAsync();
            ViewModel.SetSection(LibrarySection.Library);
            ViewModel.SetCategoryFilter(LibraryCategoryFilter.Mods);
            ViewModel.Filter("");
            var oldItem = ViewModel.CatalogItems.Single(item => item.GameFileId == old.GameFileId);
            var menu = CreateLibraryItemContextMenu(new Button { Tag = oldItem })!;
            check(menu.Items.OfType<MenuFlyoutItem>().Any(item => item.Text == Strings["UpdateMod"] && item.Visibility == Visibility.Visible),
                "A mod offers Update mod in its Library context menu");
            WriteMod("MAP02");
            var update = ShowModUpdateAsync(oldItem, source);
            for (var attempt = 0; attempt < 80 && _activeThemedDialog is null && !update.IsCompleted; attempt++) await Task.Delay(25);
            await layout();
            var dialog = _activeThemedDialog!;
            check(dialog is not null && dialog.PrimaryButtonText == Strings["ModUpdateKeep"] && dialog.SecondaryButtonText == Strings["ModUpdateReplace"],
                "Update mod offers both preservation and replacement in its confirmation dialog");
            await CapturePolishAsync(Path.Combine(root, "visual-qa", "mod-update-dialog.png"), 1, dialog);
            var keep = FindDescendant<Button>(dialog!, "PrimaryButton")!;
            ((IInvokeProvider)new ButtonAutomationPeer(keep).GetPattern(PatternInterface.Invoke)).Invoke();
            await update.WaitAsync(TimeSpan.FromSeconds(30));
            await layout();
            var group = ViewModel.ListRows.Single(row => row.IsVersionGroup && row.VersionMembers.Any(item => item.GameFileId == old.GameFileId));
            keepId = group.VersionMembers[0].GameFileId;
            check(keepId != old.GameFileId && group.VersionGroupTarget?.GameFileId == keepId
                && ViewModel.SelectedGame.GameFileId == keepId && !group.VersionsExpanded,
                "Keeping an update selects the newest version on the collapsed group row");
            await ViewModel.ToggleVersionGroupAsync(group, true);
            SyncSelection();
            var older = group.VersionMembers[1];
            var rowIndex = ViewModel.ListRows.IndexOf(group);
            ViewModel.SelectGame(older.GameFileId);
            SyncSelection();
            GameList.ScrollIntoView(group, ScrollIntoViewAlignment.Leading);
            await layout();
            check(ViewModel.ListRows[rowIndex + 1].GameFileId == keepId
                && ViewModel.ListRows[rowIndex + 2].GameFileId == old.GameFileId
                && ViewModel.SelectedGame.GameFileId == old.GameFileId && ViewModel.CanLaunch,
                "Expanding the group shows the new version first and lets the old version use its own launch entry");
            await CapturePolishAsync(Path.Combine(root, "visual-qa", "mod-update-versions.png"), 1);
            await ViewModel.ToggleVersionGroupAsync(group, false);
        }
        finally
        {
            if (keepId > 0) await _app.NativeLibraryService.DeleteGameAsync(keepId, deletePhysicalFiles: true);
            await _app.NativeLibraryService.DeleteGameAsync(old.GameFileId, deletePhysicalFiles: true);
            if (listMode != _showList) ViewModeButton_Click(this, new RoutedEventArgs());
            await ViewModel.RefreshAsync();
        }
    }
}
