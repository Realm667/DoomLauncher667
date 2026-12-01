using DoomLauncher.WinUI.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using ShapePath = Microsoft.UI.Xaml.Shapes.Path;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async Task VerifySidebarLayoutAsync(string root, Action<bool, string> check, Func<Task> layout)
    {
        var pane = LibraryDetailsPane;
        T Part<T>(string name) where T : FrameworkElement => (T)pane.FindName(name);
        var activity = Part<Grid>("PlayActivityRow");
        var actionRow = Part<Grid>("DetailActionsRow");
        var labels = new[] { Part<TextBlock>("PlaytimeLabel"), Part<TextBlock>("LastPlayedLabel"), Part<TextBlock>("PersonalRatingLabel") };
        var rating = Part<RatingControl>("PersonalRatingControl");
        var values = new FrameworkElement[]
        {
            Part<TextBlock>("PlaytimeValue"), Part<TextBlock>("LastPlayedValue"), rating,
        };
        var buttons = new[] { "FavoriteButton", "FinishedButton", "TrashButton", "PlayLaterButton", "AddToCollectionButton" }
            .Select(Part<Button>).ToArray();
        check(rating.ItemInfo is RatingItemFontInfo { Glyph: "\uE000", UnsetGlyph: "\uE000" }
            && rating.FontFamily.Source.Contains("DoomLauncherIcons.ttf", StringComparison.Ordinal)
            && FindDescendant<ShapePath>(buttons[2]) is { Name: "TrashBarrelGlyph", Data: not null },
            "The native details pane uses the helmet rating and barrel trash icons");
        var launchButtons = new[] { Part<Button>("SourcePortButton"), Part<Button>("IwadButton") };
        var launchValues = new[] { Part<TextBlock>("SourcePortValue"), Part<TextBlock>("IwadValue") };
        var original = ViewModel.SelectedGame;
        var originalWidth = pane.Width;
        var scroll = Part<ScrollViewer>("DetailsScroll");
        var originalOffset = scroll.VerticalOffset;
        var longPort = "Source port with a deliberately long version and configuration name";
        var longIwad = "DOOM2.WAD with a deliberately long edition and revision name";

        try
        {
            var preview = new LibraryItem(original.CatalogEntry with { SourcePort = longPort, Iwad = longIwad },
                _app.Localization, isFinished: true, isFavorite: original.IsFavorite) { IsTrash = original.IsTrash };
            ViewModel.SelectedGame = preview;
            scroll.ChangeView(null, 0, null, true);
            foreach (var width in new[] { 360, 250 })
            {
                pane.Width = width;
                await layout();

                double Top(FrameworkElement element, FrameworkElement row) => element.TransformToVisual(row).TransformPoint(default).Y;
                double Midpoint(FrameworkElement element) => Top(element, activity) + element.ActualHeight / 2;
                check(labels.Select(Grid.GetColumn).SequenceEqual(new[] { 0, 1, 2 })
                    && labels.All(label => Math.Abs(Top(label, activity) - Top(labels[0], activity)) < 1)
                    && values.All(value => Grid.GetRow(value) == 1 && value.ActualWidth > 0 && Math.Abs(Midpoint(value) - Midpoint(values[0])) < 1),
                    $"Playtime, Last played and My rating line up at {width} DIP");

                var tooltips = new[]
                {
                    ViewModel.FavoriteButtonText, ViewModel.FinishedButtonText, ViewModel.TrashButtonText,
                    ViewModel.QueueActionText, Strings["ManageCollections"],
                };
                check(actionRow.ColumnDefinitions.Count == 5 && buttons.Select(Grid.GetColumn).SequenceEqual(Enumerable.Range(0, 5))
                    && buttons.All(button => button.ActualWidth >= 36 && button.ActualHeight >= 40 && button.UseSystemFocusVisuals
                        && Math.Abs(Top(button, actionRow) - Top(buttons[0], actionRow)) < 1)
                    && buttons.Select(button => ToolTipService.GetToolTip(button)?.ToString()).SequenceEqual(tooltips)
                    && buttons.Select(AutomationProperties.GetName).SequenceEqual(tooltips)
                    && buttons.Select(button => FindDescendant<ShapePath>(button)?.Data).Distinct().Count() == 5,
                    $"Five distinct keyboard-accessible icons with action tooltips share one row at {width} DIP");

                check(launchValues.All(value => value is { TextWrapping: TextWrapping.NoWrap, MaxLines: 1,
                        TextTrimming: TextTrimming.CharacterEllipsis, IsTextTrimmed: true })
                    && launchButtons.Select(button => ToolTipService.GetToolTip(button)?.ToString()).SequenceEqual(new[] { longPort, longIwad })
                    && Math.Abs(launchButtons[0].ActualHeight - launchButtons[1].ActualHeight) < 1,
                    $"Both launch definitions truncate in one line and expose their full names at {width} DIP");
            }

            pane.Width = 360;
            await layout();
            await CapturePolishAsync(System.IO.Path.Combine(root, "visual-qa", "detail-action-row.png"), 1, pane);
            var fills = buttons[..4].Select(button => ((Grid)button.Content).Children.OfType<Border>().Single()).ToArray();
            check(!((Grid)buttons[4].Content).Children.OfType<Border>().Any(),
                "Collection has no status fill");
            preview.IsFavorite = false;
            preview.IsFinished = false;
            preview.IsTrash = false;
            await layout();
            check(fills.Take(3).All(fill => fill.Visibility == Visibility.Collapsed),
                "Inactive favorite, completion and trash actions use the neutral button");

            var wasQueued = ViewModel.SelectedPersonalData.QueuePosition.HasValue;
            try
            {
                preview.IsFavorite = true;
                preview.IsFinished = true;
                if (!wasQueued)
                    await ViewModel.ToggleQueueAsync();
                await layout();
                check(new[] { 0, 1, 3 }.All(index => fills[index].Visibility == Visibility.Visible
                        && fills[index].ActualWidth >= buttons[index].ActualWidth - 4
                        && fills[index].ActualHeight >= buttons[index].ActualHeight - 4)
                    && fills[3].Background is SolidColorBrush queueFill && queueFill.Color == BrushColor("DoomControlAccentBrush"),
                    "Active favorite, completion and Play later fill their buttons; Play later uses the launcher accent");
                check(VisualStateManager.GoToState(buttons[0], "PointerOver", false)
                    && fills[0].Visibility == Visibility.Visible && buttons[0].UseSystemFocusVisuals,
                    "Active color remains visible on hover and the standard keyboard focus is retained");
                VisualStateManager.GoToState(buttons[0], "Normal", false);
                await CapturePolishAsync(System.IO.Path.Combine(root, "visual-qa", "detail-actions-active.png"), 1, pane);

                preview.IsFavorite = false;
                preview.IsTrash = true;
                await layout();
                check(fills[0].Visibility == Visibility.Collapsed && fills[2].Visibility == Visibility.Visible
                    && fills[2].ActualWidth >= buttons[2].ActualWidth - 4,
                    "Trash fills the button in place of the favorite status");
                await CapturePolishAsync(System.IO.Path.Combine(root, "visual-qa", "detail-actions-trash.png"), 1, pane);
            }
            finally
            {
                if (!wasQueued && ViewModel.SelectedPersonalData.QueuePosition.HasValue)
                    await ViewModel.ToggleQueueAsync();
            }
        }
        finally
        {
            pane.Width = originalWidth;
            ViewModel.SelectedGame = original;
            SyncSelection();
            scroll.ChangeView(null, originalOffset, null, true);
            await layout();
        }
    }
}
