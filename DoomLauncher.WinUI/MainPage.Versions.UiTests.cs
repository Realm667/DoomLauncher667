using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Media;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async Task VerifyVersionGroupsAsync(string root, Action<bool,string> check, Func<Task> layout)
    {
        var added = new List<int>();
        var original = ViewModel.SelectedGame;
        var state = await _app.UserLibraryStateStore.LoadAsync();
        try
        {
            // Synthetic metadata fixtures, not checksum validation of commercial data.
            foreach (var (value, version, md5) in new[] { ((byte)17,"1.666","54978d12de87f162b9bcc011676cb3c0"), ((byte)18,"1.8","11e1cd216801ea2657723abc86ecb01f") })
            {
                var input = Path.Combine(root,"version-group-" + value + ".wad");
                using (var memory=new MemoryStream())
                {
                    using var writer=new BinaryWriter(memory,System.Text.Encoding.ASCII,true);
                    writer.Write(System.Text.Encoding.ASCII.GetBytes("IWAD"));writer.Write(1);writer.Write(13);writer.Write(value);
                    writer.Write(12);writer.Write(1);writer.Write(System.Text.Encoding.ASCII.GetBytes("TESTDATA"));
                    await File.WriteAllBytesAsync(input,memory.ToArray());
                }
                var imported=await _app.NativeLibraryService.ImportIwadAsync(input);
                var definition=(await _app.NativeLibraryService.LoadLauncherDefinitionsAsync()).Iwads.Single(i=>i.ArchiveFileName==imported.FileName);
                added.Add(definition.IwadId!.Value);
                await _app.NativeLibraryService.SaveIwadAsync(definition with {Name="Custom " + version,Version=version,Md5=md5,FileSize=11159840});
            }
            await ViewModel.RefreshAsync();
            await ViewModel.SetVersionGroupingAsync(false); SyncSelection(); await layout();
            await Task.Delay(100);
            await layout();
            await CapturePolishAsync(Path.Combine(root,"visual-qa","version-groups-before.png"),1);
            await ViewModel.SetVersionGroupingAsync(true); SyncSelection(); await layout();
            var phpbbFixture = Path.Combine(ThemeManager.GetThemeDirectory(), "group-button-phpbb-fixture.xml");
            await File.WriteAllTextAsync(phpbbFixture, """
                <DoomLauncherTheme id="group-button-phpbb-fixture" name="phpBB test" baseMode="Light">
                  <Colors>
                    <Background>#C2AD99</Background>
                    <Surface>#D1C2B4</Surface>
                    <ElevatedSurface>#E8DBCF</ElevatedSurface>
                    <Sidebar>#C2AD99</Sidebar>
                    <PrimaryText>#2E2E2E</PrimaryText>
                    <SecondaryText>#B82E2E2E</SecondaryText>
                    <Accent>#5A7D87</Accent>
                    <SecondaryAccent>#660000</SecondaryAccent>
                    <ControlAccent>#660000</ControlAccent>
                    <Border>#4AC2AD99</Border>
                    <Success>#D1C3B5</Success>
                    <Warning>#D8BCC1</Warning>
                  </Colors>
                </DoomLauncherTheme>
                """);
            try
            {
                foreach (var (theme, name, accent) in new[] {
                    ("group-button-phpbb-fixture", "phpBB", Windows.UI.Color.FromArgb(255, 102, 0, 0)),
                    ("windows-3.11", "Windows-3.11", Windows.UI.Color.FromArgb(255, 0, 0, 128)) })
                {
                    ThemeManager.Apply(this, theme);
                    await layout();
                    check(BrushColor("DoomControlAccentBrush") == accent
                        && GroupVersionsButton.IsChecked == true && GroupVersionsIcon.Stroke is SolidColorBrush active
                        && active.Color == Microsoft.UI.Colors.White, $"The active grouping icon is white in {name}");
                    await CapturePolishAsync(Path.Combine(root, "visual-qa", $"grouping-button-{name}.png"), 1, GroupVersionsButton);
                    await ViewModel.SetVersionGroupingAsync(false);
                    await layout();
                    check(GroupVersionsIcon.Stroke is SolidColorBrush inactive && inactive.Color == BrushColor("TextFillColorPrimaryBrush"),
                        $"The inactive grouping icon uses the text color in {name}");
                    await ViewModel.SetVersionGroupingAsync(true);
                }
            }
            finally
            {
                File.Delete(phpbbFixture);
                ThemeManager.Apply(this, state.Theme);
                SyncSelection();
                await layout();
            }
            check(ViewModel.Games.Count==3 && ViewModel.ListRows.Count==1,"Three concrete IWADs collapse to one row without merging library entries");
            check(GameList.KeyboardAccelerators.Any(key=>key.Key==Windows.System.VirtualKey.Left)
                && GameList.KeyboardAccelerators.Any(key=>key.Key==Windows.System.VirtualKey.Right),"Version arrow keys are registered in the native list keyboard scope");
            var header=ViewModel.ListRows.Single();
            check(header.Title=="Doom (Registered)" && header.Version=="1.9" && header.VersionMembers.Select(g=>g.Version).SequenceEqual(new[]{"1.9","1.8","1.666"}),
                "Group heading uses canonical edition and latest verified release; children follow curated chronology");
            await CapturePolishAsync(Path.Combine(root,"visual-qa","version-groups-collapsed.png"),1);
            await ViewModel.ToggleVersionGroupAsync(header,true); SyncSelection(); await layout();
            check(ViewModel.ListRows.Count==4 && ViewModel.ListRows.Skip(1).All(g=>!g.IsVersionGroup),"Expanded versions remain flat virtualized ListView rows");
            var older=header.VersionMembers.Single(g=>g.Version=="1.666");
            ViewModel.SelectedGame=older;SyncSelection();await layout();
            var targetBefore=ViewModel.SelectedGame;
            var scroll=FindDescendant<ScrollViewer>(GameList);var horizontal=scroll?.HorizontalOffset??0;
            await CapturePolishAsync(Path.Combine(root,"visual-qa","version-groups-expanded.png"),1);
            var treeRoot = FindDescendants<Grid>(GameList, "VersionTreeRoot").Single();
            var branches = ViewModel.ListRows.Skip(1).Select(GameList.ContainerFromItem)
                .Select(container => FindDescendant<Grid>(container, "VersionTreeBranch")!).ToArray();
            var spans = branches.Prepend(treeRoot).Select(element =>
            {
                var top = element.TransformToVisual(GameList).TransformPoint(new Windows.Foundation.Point()).Y;
                return (Top: top, Bottom: top + element.ActualHeight);
            }).ToArray();
            check(spans.Zip(spans.Skip(1)).All(pair => Math.Abs(pair.First.Bottom - pair.Second.Top) < 1),
                "Version branches join across row spacing");
            check(branches.Select(branch => branch.Children.OfType<Border>().Single(element => element.Tag is "VersionTreeContinuation").Visibility)
                .SequenceEqual(new[] { Visibility.Visible, Visibility.Visible, Visibility.Collapsed }),
                "The neutral tree line ends at the last version instead of extending past the group");
            ThemeManager.Apply(this, "Light"); await layout();
            await CapturePolishAsync(Path.Combine(root,"visual-qa","version-groups-expanded-light.png"),1);
            ThemeManager.Apply(this, state.Theme); await layout();
            var titlePositions = ViewModel.ListRows.Select(GameList.ContainerFromItem)
                .OfType<DependencyObject>().SelectMany(Descendants).OfType<TextBlock>()
                .Where(block => block.Tag is "LibraryRowTitle")
                .Select(block => block.TransformToVisual(GameList).TransformPoint(new Windows.Foundation.Point()).X).ToArray();
            check(titlePositions.Length >= 2 && titlePositions.Max() - titlePositions.Min() < 1,
                "Grouped rows and individual versions share the same title position (" + string.Join(", ", titlePositions) + ")");
            var versionButtons=FindDescendants<Button>(GameList,"VersionToggle").ToArray();
            check(versionButtons.Count(button=>button.Visibility==Visibility.Visible && button.Tag is LibraryItem {IsVersionGroup:true})==1
                && versionButtons.All(button=>button.Tag is LibraryItem {IsVersionGroup:true}),
                "Only the group header exposes an expand/collapse button, including after column layout: " + string.Join("; ",versionButtons.Select(b=>$"{b.Visibility}/{b.Tag?.GetType().Name ?? "null"}")));
            var toggle=versionButtons.Single(button=>ReferenceEquals(button.Tag,header));
            var peer=FrameworkElementAutomationPeer.CreatePeerForElement(toggle) ?? new ButtonAutomationPeer(toggle);
            ((IInvokeProvider)peer.GetPattern(PatternInterface.Invoke)).Invoke();
            await layout(); await Task.Delay(100); await layout();
            check(!header.VersionsExpanded && ReferenceEquals(ViewModel.SelectedGame,targetBefore) && ReferenceEquals(GameList.SelectedItem,header),
                "Collapsing through the real chevron preserves the older launch target and highlights its group");
            check(!FindDescendants<Grid>(GameList, "VersionTreeRoot").Any() && !FindDescendants<Grid>(GameList, "VersionTreeBranch").Any(),
                "Collapsed groups remove all branch decorations");
            check(header.SelectedVersionLabel.Contains("1.666") && ViewModel.LaunchButtonText.EndsWith("1.666"),"Collapsed older selection and Play action explicitly name the retained version");
            check(Math.Abs((scroll?.HorizontalOffset??0)-horizontal)<1,"Collapsing retains the horizontal viewport");
            await CapturePolishAsync(Path.Combine(root,"visual-qa","version-groups-selected-older.png"),1);
            ViewModel.Filter("1.8");SyncSelection();await layout();
            check(ViewModel.ListRows.Count==2 && header.VersionsExpanded && ViewModel.ListRows[1].Version=="1.8"
                && ReferenceEquals(ViewModel.SelectedGame,older) && header.VersionGroupSummary.Contains("1/3"),"Version search temporarily reveals matching children, reports match count and preserves launch target");
            ViewModel.Filter("");SyncSelection();await layout();
            check(!header.VersionsExpanded && ViewModel.ListRows.Count==1 && ReferenceEquals(ViewModel.SelectedGame,older),"Clearing search restores collapsed state and selected concrete version");
            await ViewModel.ToggleVersionGroupAsync(header,true);SyncSelection();await layout();
            check((await _app.UserLibraryStateStore.LoadAsync()).ExpandedIwadVersionGroups!.Contains("Doom Registered"),"Expanded group keys are persisted in portable user state");
            await ViewModel.RefreshAsync();SyncSelection();await layout();
            check(ViewModel.ListRows.Count==4 && ViewModel.SelectedGame.GameFileId==older.GameFileId,"Catalog refresh retains group expansion and the selected entry ID");
            header=ViewModel.ListRows.First();
            ViewModel.SelectedGame=header;SyncSelection();await layout();
            check(ReferenceEquals(ViewModel.SelectedGame,header.VersionGroupTarget) && ViewModel.SelectedGame.Version=="1.9","Selecting the group explicitly selects its concrete latest entry");
            CategoryFilter_Click(AllFilterButton, new RoutedEventArgs()); await layout();
            check(GroupVersionsButton.Visibility == Visibility.Visible
                && ViewModel.ListRows.Single(row => row.IsVersionGroup).VersionMembers.Count == 3
                && ViewModel.Games.Where(game => game.Category == "Mod").All(ViewModel.ListRows.Contains),
                "All groups IWAD versions and keeps mods as individual rows");
            var mod = ViewModel.Games.First(game => game.Category == "Mod");
            ViewModel.Filter(mod.FileName); SyncSelection(); await layout();
            check(ViewModel.SelectedGame.Category == "Mod" && ViewModel.ListRows.All(row => !row.IsVersionGroup),
                "A mod-only search in All clears the hidden IWAD launch target");
            ViewModel.Filter(""); SyncSelection(); await layout();
            await using (var connection = new Microsoft.Data.Sqlite.SqliteConnection(
                new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = new DoomLauncherDatabaseLocator().FindDatabase() }.ToString()))
            {
                await connection.OpenAsync();
                await using var markPlayed = connection.CreateCommand();
                markPlayed.CommandText = "UPDATE GameFiles SET MinutesPlayed=1 WHERE GameFileID=$id";
                markPlayed.Parameters.AddWithValue("$id", older.GameFileId);
                await markPlayed.ExecuteNonQueryAsync();
            }
            await ViewModel.RefreshAsync();
            ViewModel.SelectGame(older.GameFileId);
            CategoryFilter_Click(UnplayedFilterButton, new RoutedEventArgs()); await layout();
            check(GroupVersionsButton.Visibility == Visibility.Visible
                && ViewModel.ListRows.Single(row => row.IsVersionGroup).VersionMembers.Count == 2
                && ViewModel.ListRows.All(row => row.GameFileId != older.GameFileId)
                && ViewModel.SelectedGame.GameFileId != older.GameFileId,
                "Unplayed groups only eligible versions and clears the played launch target");
            CategoryFilter_Click(ModsFilterButton,new RoutedEventArgs());await layout();
            CategoryFilter_Click(IwadFilterButton,new RoutedEventArgs());await layout();
            check(ViewModel.ListRows.Count==4,"Returning from Mods restores the expanded IWAD groups");
            var editorItem = ViewModel.Games.Single(game => game.GameFileId == older.GameFileId);
            var edit = EditIwadGroupingAsync(editorItem);
            for (var attempt = 0; attempt < 40 && _activeThemedDialog is null && !edit.IsCompleted; attempt++)
            {
                await layout();
                await Task.Delay(25);
            }
            var groupDialog = _activeThemedDialog ?? throw new InvalidOperationException("Grouping editor did not open.");
            var mode = FindDescendant<ComboBox>(groupDialog, "IwadGroupingMode")!;
            mode.SelectedIndex = 1;
            await layout();
            var groupName = FindDescendant<AutoSuggestBox>(groupDialog, "IwadGroupName")!;
            var displayVersion = FindDescendant<TextBox>(groupDialog, "IwadGroupVersion")!;
            groupName.Text = "Test variants";
            displayVersion.Text = "Special build";
            await layout();
            await CapturePolishAsync(Path.Combine(root,"visual-qa","iwad-grouping-editor.png"),1,groupDialog);
            var save = FindDescendant<Button>(groupDialog, "PrimaryButton")!;
            var savePeer = FrameworkElementAutomationPeer.CreatePeerForElement(save) ?? new ButtonAutomationPeer(save);
            ((IInvokeProvider)savePeer.GetPattern(PatternInterface.Invoke)).Invoke();
            await edit.WaitAsync(TimeSpan.FromSeconds(10));
            await layout();
            check(ViewModel.SelectedGame.GameFileId == older.GameFileId
                && ViewModel.ListRows.Any(row => row.GameFileId == older.GameFileId && row.InlineVersion.Contains("Special build"))
                && (await _app.UserLibraryStateStore.LoadAsync()).IwadGroupingOverrides?[older.GameFileId] == new IwadGroupingOverride("Test variants", "Special build"),
                "The grouping editor applies and persists the chosen group and label for the same concrete entry");
            await ViewModel.SaveIwadGroupingAsync(older.GameFileId, new(""));
            await layout();
            check(ViewModel.ListRows.Any(row => row.GameFileId == older.GameFileId && !row.IsVersionGroup),
                "A standalone override keeps the entry outside the default group");
            await ViewModel.SaveIwadGroupingAsync(older.GameFileId, null);
            await layout();
            check(ViewModel.ListRows.First().VersionMembers.Any(member => member.GameFileId == older.GameFileId)
                && !(await _app.UserLibraryStateStore.LoadAsync()).IwadGroupingOverrides!.ContainsKey(older.GameFileId),
                "Resetting the override restores the catalog grouping and clears the saved override");
            _app.Localization.SetLanguage("de-DE"); await ViewModel.RefreshLocalizationAsync(); DataContext=null;DataContext=Strings;SyncSelection();
            Width=800;ApplyResponsiveLayout();await layout();
            await CapturePolishAsync(Path.Combine(root,"visual-qa","version-groups-de-DE-narrow.png"),1);
            check(GroupVersionsButton.ActualWidth<=40 && GroupVersionsButton.Visibility==Visibility.Visible,"Grouping control fits narrow windows with German accessibility labels");
            check(Microsoft.UI.Xaml.Automation.AutomationProperties.GetName(GroupVersionsButton)=="Versionen gruppieren",
                "Grouping toggle exposes its translated accessibility name");
            Width=1440;ApplyResponsiveLayout();await layout();
            var groupIwadIds = ViewModel.ListRows.Single(row => row.IsVersionGroup).VersionMembers
                .Select(member => member.CatalogEntry.OwnIwadId!.Value).ToArray();
            check(groupIwadIds.Length == 3, "Launch choices are checked against the three versions in the current group");
            var assignmentMod = ViewModel.CatalogItems.First(item => item.Category == "Mod");
            var originalMod = await _app.NativeLibraryService.LoadGameAsync(assignmentMod.GameFileId);
            var latestIwad = groupIwadIds[0];
            var olderIwad = groupIwadIds[^1];
            var editChoices = ViewModel.ModIwadChoices(originalMod.Iwads, null);
            check(editChoices.Where(choice => choice.Id is { } id && groupIwadIds.Contains(id)).Select(choice => choice.Id)
                    .SequenceEqual(new int?[] { latestIwad }),
                "New mod IWAD assignments offer the first version in each Library group");
            try
            {
                await _app.NativeLibraryService.UpdateGameAsync(originalMod with { IwadId = olderIwad });
                ViewModel.SetCategoryFilter(ViewModels.LibraryCategoryFilter.Mods);
                ViewModel.SelectedGame = assignmentMod;
                SyncSelection();
                await layout();
                await ViewModel.LoadLaunchOptionsAsync();
                check(ViewModel.SelectedIwadOption is { } saved && saved.Id == olderIwad && saved.Name == Strings["KeepExisting"]
                    && ViewModel.IwadOptions[0] == saved && ViewModel.IwadOptions[1].Id is null
                    && ViewModel.IwadOptions.Any(choice => choice.Id == latestIwad)
                    && !ViewModel.IwadOptions.Any(choice => choice.Id == groupIwadIds[1]),
                    "Sidebar Launch Options offers the group leader and preserves the existing older assignment " +
                    $"(group {string.Join(',', groupIwadIds)}, game {ViewModel.SelectedGame.GameFileId}, selected {ViewModel.SelectedIwadOption}, " +
                    $"expected label {Strings["KeepExisting"]}, list {string.Join("; ", ViewModel.IwadOptions.Select(choice => $"{choice.Id}:{choice.Name}"))})");
                await ViewModel.SaveLaunchDefinitionsAsync();
                check((await _app.NativeLibraryService.LoadGameAsync(assignmentMod.GameFileId)).IwadId == olderIwad,
                    "Saving untouched Launch Options retains the previously assigned older IWAD");
            }
            finally
            {
                await _app.NativeLibraryService.UpdateGameAsync(originalMod);
            }
        }
        finally
        {
            _app.Localization.SetLanguage(state.Language); await ViewModel.RefreshLocalizationAsync(); DataContext=null;DataContext=Strings;
            ViewModel.Filter("");
            foreach(var id in added)await _app.NativeLibraryService.DeleteIwadAsync(id,deletePhysicalFiles:true);
            await ViewModel.RefreshAsync();
            await ViewModel.SetVersionGroupingAsync(state.GroupIwadVersions);
            await _app.UserLibraryStateStore.SaveAsync(state);
            ViewModel.SelectGame(original.GameFileId);SyncSelection();await layout();
        }
    }
}
