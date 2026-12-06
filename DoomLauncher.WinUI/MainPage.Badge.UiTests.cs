using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async Task VerifyNewImportBadgesAsync(string root, Action<bool, string> check, Func<Task> layout)
    {
        var originalLanguage = _app.Localization.Language;
        var gameId = ViewModel.SelectedGame.GameFileId;
        var screenshots = Path.Combine(root, "visual-qa", "import-badges");
        Directory.CreateDirectory(screenshots);

        async Task<NewImportBadge> SelectedFlagAsync()
        {
            ViewModel.SelectGame(gameId);
            SyncSelection();
            GameList.ScrollIntoView(ViewModel.SelectedGame);
            await layout();
            var row = (ListViewItem)GameList.ContainerFromItem(ViewModel.SelectedGame);
            var flag = FindDescendant<NewImportBadge>(row, "NewImportFlag")!;
            var artwork = FindDescendant<ArtworkViewport>(row)!;
            var origin = flag.TransformToVisual(artwork).TransformPoint(default);
            check(Math.Abs(origin.X) <= 0.5 && Math.Abs(origin.Y) <= 0.5,
                "The New badge sits flush with the top-left corner of the table artwork");
            return flag;
        }

        void CheckFlag(NewImportBadge flag, string expectedLabel, string context)
        {
            var path = (Microsoft.UI.Xaml.Shapes.Path)flag.Children[0];
            var label = (TextBlock)((Viewbox)flag.Children[1]).Child;
            var right = label.TransformToVisual(flag).TransformPoint(new Point(label.ActualWidth, 0)).X;
            var fill = ((SolidColorBrush)path.Fill).Color;
            var ink = ((SolidColorBrush)label.Foreground).Color;
            check(flag.Visibility == Visibility.Visible && label.Text == expectedLabel
                && Equals(ToolTipService.GetToolTip(flag), ViewModel.SelectedGame.ImportedOnText)
                && path.Data is not null && path.Stretch == Stretch.Fill
                && fill == BrushColor("DoomControlAccentBrush") && Contrast(fill, ink) >= 4.5,
                $"Import flag {context}: {expectedLabel}, #{fill.R:X2}{fill.G:X2}{fill.B:X2}, contrast {Contrast(fill, ink):F2}");
            check(label.ActualWidth > 0 && right <= flag.ActualWidth - 5
                && flag.ActualWidth <= Math.Min(45, ListDensity.ArtworkWidth) + 0.1 && flag.ActualHeight == 16,
                $"Import flag {context}: complete label before the sloped edge ({right:F1} of {flag.ActualWidth:F1} DIPs)");
        }

        async Task SetLanguageAsync(string language)
        {
            _app.Localization.SetLanguage(language);
            DataContext = null;
            DataContext = Strings;
            await ViewModel.RefreshLocalizationAsync();
        }

        try
        {
            ListDensity.Apply("UltraCompact");
            var motion = new Windows.UI.ViewManagement.UISettings();
            foreach (var theme in ThemeManager.GetAvailableThemes())
            {
                ThemeManager.Apply(this, theme.Id);
                var flag = await SelectedFlagAsync();
                CheckFlag(flag, Strings["NewImportBadge"], theme.Name);
                check(flag.IsPulsing == motion.AnimationsEnabled,
                    $"The New badge follows the Windows animation setting in {theme.Name}");
                await CapturePolishAsync(Path.Combine(screenshots, theme.Id + ".png"), 2, flag);
            }

            ThemeManager.Apply(this, "ms-dos");
            foreach (var (language, badge) in new[] { ("en-US", "NEW"), ("de-DE", "NEU"), ("fr-FR", "NOUV."), ("es-ES", "NUEVO") })
            {
                await SetLanguageAsync(language);
                var flag = await SelectedFlagAsync();
                CheckFlag(flag, badge, language);
                await CapturePolishAsync(Path.Combine(screenshots, "language-" + language + ".png"), 2, flag);
            }
            ThemeManager.Apply(this, "Dark");
            var wasList = _showList;
            if (wasList) ViewModeButton_Click(this, new RoutedEventArgs());
            try
            {
                await layout();
                GameGrid.ScrollIntoView(ViewModel.SelectedGame);
                await layout();
                var tile = (GridViewItem)GameGrid.ContainerFromItem(ViewModel.SelectedGame);
                var surface = FindDescendant<Border>(tile, "ModTileCard")!;
                var badge = FindDescendant<NewImportBadge>(tile, "NewImportFlag")!;
                var origin = badge.TransformToVisual(surface).TransformPoint(default);
                check(badge.Visibility == Visibility.Visible && Math.Abs(origin.X) <= .5 && Math.Abs(origin.Y) <= .5,
                    "The New badge sits flush with the top-left corner of the artwork tile");
                await CapturePolishAsync(Path.Combine(screenshots, "artwork-tile.png"), 1, surface);
            }
            finally
            {
                if (wasList) ViewModeButton_Click(this, new RoutedEventArgs());
            }
        }
        finally
        {
            await SetLanguageAsync(originalLanguage);
            ThemeManager.Apply(this, _userState.Theme);
            ListDensity.Apply(_userState.ListDensity);
            await SelectedFlagAsync();
        }
    }
}
