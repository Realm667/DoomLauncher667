using DoomLauncher.WinUI.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private sealed record LaunchModRow(int Id, string Label);

    private async void AddModButton_Click(object sender, RoutedEventArgs args) =>
        await ShowModLoadOrderAsync(ViewModel.SelectedGame);

    private async Task ShowModLoadOrderAsync(LibraryItem main)
    {
        if (!ViewModel.CanLaunch || main.Category != "Mod" || main.GameFileId != ViewModel.SelectedGame.GameFileId)
            return;

        var (dialog, order) = CreateModLoadOrderDialog(main);
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            ViewModel.SetModLoadOrder(main.GameFileId, order);
    }

    private (ContentDialog Dialog, List<int> Order) CreateModLoadOrderDialog(LibraryItem main)
    {
        var candidates = ViewModel.CatalogItems.Where(item => item.Category == "Mod" && !item.IsPlaceholder)
            .OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(item => item.FileName, StringComparer.OrdinalIgnoreCase).ToArray();
        var mods = candidates.ToDictionary(item => item.GameFileId);
        var order = ViewModel.GetModLoadOrder(main.GameFileId)?.ToList() ?? [main.GameFileId];
        var search = new TextBox { Name = "ModLoadOrderSearchBox", PlaceholderText = Strings["ModLoadOrderSearch"] };
        var ordered = new ListView { Name = "ModLoadOrderList", DisplayMemberPath = nameof(LaunchModRow.Label), MaxHeight = 155 };
        var available = new ListView { Name = "ModLoadOrderAvailable", DisplayMemberPath = nameof(LaunchModRow.Label),
            SelectionMode = ListViewSelectionMode.None, IsItemClickEnabled = true, MaxHeight = 180 };
        var noMatches = new TextBlock { Text = Strings["ModLoadOrderNoMatches"], TextWrapping = TextWrapping.Wrap };
        var up = ModOrderButton("ModLoadOrderUp", "MoveUp", "\uE74A");
        var down = ModOrderButton("ModLoadOrderDown", "MoveDown", "\uE74B");
        var remove = ModOrderButton("ModLoadOrderRemove", "ModLoadOrderRemove", "\uE74D");
        AutomationProperties.SetName(search, Strings["ModLoadOrderSearch"]);
        AutomationProperties.SetName(ordered, Strings["ModLoadOrder"]);
        AutomationProperties.SetName(available, Strings["AddMod"]);

        void UpdateAvailable()
        {
            var filter = search.Text.Trim();
            var rows = candidates.Where(mod => !order.Contains(mod.GameFileId) && (!ViewModel.HideTrash || !mod.IsTrash)
                && (mod.Title.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                    || mod.FileName.Contains(filter, StringComparison.OrdinalIgnoreCase)))
                .Select(mod => new LaunchModRow(mod.GameFileId, $"{mod.Title} · {Path.GetFileName(mod.FileName)}")).ToArray();
            available.ItemsSource = rows;
            noMatches.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void UpdateButtons()
        {
            var index = ordered.SelectedIndex;
            up.IsEnabled = index > 0;
            down.IsEnabled = index >= 0 && index < order.Count - 1;
            remove.IsEnabled = index >= 0 && index < order.Count && order[index] != main.GameFileId;
        }

        void UpdateOrder(int selection)
        {
            ordered.ItemsSource = order.Select((id, index) =>
            {
                var name = id == main.GameFileId ? _app.Localization.Format("ModLoadOrderMain", main.Title)
                    : mods.TryGetValue(id, out var mod) ? mod.Title : _app.Localization.Format("ModLoadOrderMissing", id);
                return new LaunchModRow(id, $"{index + 1}. {name}");
            }).ToArray();
            ordered.SelectedIndex = selection;
            if (ordered.IsLoaded && ordered.SelectedItem is { } item)
                ordered.ScrollIntoView(item);
            UpdateButtons();
        }

        void Move(int offset)
        {
            var index = ordered.SelectedIndex;
            var next = index + offset;
            if (index < 0 || next < 0 || next >= order.Count)
                return;
            (order[index], order[next]) = (order[next], order[index]);
            UpdateOrder(next);
        }

        search.TextChanged += (_, _) => UpdateAvailable();
        ordered.SelectionChanged += (_, _) => UpdateButtons();
        available.ItemClick += (_, args) =>
        {
            if (args.ClickedItem is not LaunchModRow row || order.Contains(row.Id))
                return;
            order.Add(row.Id);
            UpdateOrder(order.Count - 1);
            UpdateAvailable();
        };
        up.Click += (_, _) => Move(-1);
        down.Click += (_, _) => Move(1);
        remove.Click += (_, _) =>
        {
            var index = ordered.SelectedIndex;
            if (index < 0 || order[index] == main.GameFileId)
                return;
            order.RemoveAt(index);
            UpdateOrder(Math.Min(index, order.Count - 1));
            UpdateAvailable();
        };

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { up, down, remove } };
        var help = new TextBlock { Text = Strings["ModLoadOrderHelp"], TextWrapping = TextWrapping.Wrap };
        var panel = new StackPanel { Spacing = 8, Children = { help, ordered, actions, search, available, noMatches } };
        var dialog = FeatureDialog(Strings["ModLoadOrder"], new ScrollViewer
        {
            Content = panel,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            MaxHeight = Math.Max(170, XamlRoot.Size.Height - 200),
        }, Strings["Apply"]);
        dialog.CloseButtonText = Strings["Cancel"];
        UpdateOrder(0);
        UpdateAvailable();
        return (dialog, order);
    }

    private Button ModOrderButton(string name, string labelKey, string glyph)
    {
        var button = new Button { Name = name, Width = 38, Height = 34, Padding = new Thickness(0),
            Content = new FontIcon { Glyph = glyph, FontSize = 14 } };
        AutomationProperties.SetName(button, Strings[labelKey]);
        ToolTipService.SetToolTip(button, Strings[labelKey]);
        return button;
    }
}
