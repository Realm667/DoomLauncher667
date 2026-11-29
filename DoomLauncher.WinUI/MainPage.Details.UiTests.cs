using DoomLauncher.WinUI.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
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
        var values = new FrameworkElement[]
        {
            Part<TextBlock>("PlaytimeValue"), Part<TextBlock>("LastPlayedValue"), Part<RatingControl>("PersonalRatingStars"),
        };
        var buttons = new[] { "FavoriteButton", "FinishedButton", "TrashButton", "PlayLaterButton", "AddToCollectionButton" }
            .Select(Part<Button>).ToArray();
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
            ViewModel.SelectedGame = new LibraryItem(original.CatalogEntry with { SourcePort = longPort, Iwad = longIwad },
                _app.Localization, isFinished: true, isFavorite: original.IsFavorite) { IsTrash = original.IsTrash };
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
