using System.Runtime.InteropServices.WindowsRuntime;
using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async Task VerifyAchievementArtworkAsync(string root, Action<bool, string> check, Func<Task> layout)
    {
        var screenshots = Path.Combine(root, "visual-qa");
        Directory.CreateDirectory(screenshots);
        var artwork = ViewModel.Achievements.Select(item => item.Artwork)
            .OfType<string>().Distinct().ToArray();
        check(artwork.Length == 13 && artwork.All(name => File.Exists(
                Path.Combine(AppContext.BaseDirectory, "Assets", "Achievements", "HiRes", name + ".png"))),
            "All 13 assigned achievement illustrations are included in the portable application");
        check(ViewModel.AchievementSummary.Select(card => card.Artwork).SequenceEqual(new[]
            {
                AchievementArtworkAssets.AccessCard, AchievementArtworkAssets.Hourglass, AchievementArtworkAssets.ExitSign,
                AchievementArtworkAssets.DefeatedEnemy, AchievementArtworkAssets.PickupFlask, AchievementArtworkAssets.SecretEye,
            }), "Statistics use the six assigned achievement illustrations");

        IEnumerable<AchievementArtworkIcon> Cards() => FindDescendants<AchievementArtworkIcon>(AchievementsScrollViewer, "");
        Image? ArtImage(AchievementArtworkIcon card) => FindDescendant<Image>(card, "ArtworkImage");
        bool HasDecodedArtwork<T>() => Cards().Any(card => card.DataContext is T
            && ArtImage(card)?.Source is BitmapImage { PixelWidth: > 0 });
        for (var attempt = 0; attempt < 40
            && (!HasDecodedArtwork<StatisticCardItem>() || !HasDecodedArtwork<AchievementItem>()); attempt++)
        {
            await Task.Delay(25);
            await layout();
        }
        check(HasDecodedArtwork<StatisticCardItem>() && HasDecodedArtwork<AchievementItem>(),
            "Native achievement cards and statistics display the Hi-Res images");
        await CapturePolishAsync(Path.Combine(screenshots, "achievement-artwork-hi-res.png"), 1, AchievementsScrollViewer);
        var achievementSurfaces = FindDescendants<Border>(AchievementsScrollViewer, "AchievementSuccessSurface").ToArray();
        check(achievementSurfaces.Any(card => card.Visibility == Visibility.Visible)
            && achievementSurfaces.Any(card => card.Visibility == Visibility.Collapsed)
            && achievementSurfaces.All(card => card.DataContext is AchievementItem item
                && card.Visibility == item.UnlockedVisibility
                && card.Background is SolidColorBrush fill && fill.Color == BrushColor("DoomSuccessLowBrush")),
            "Completed achievements use the same success green as the summary icons");
        await VerifyAchievementCardWidthsAsync(screenshots, check, layout);

        if (!AchievementArtworkAssets.OriginalsAvailable)
        {
            check(AchievementArtworkStyleButton.Visibility == Visibility.Collapsed,
                "The portable launcher uses Hi-Res when no local original sprites are available");
            return;
        }

        bool HasStyleTooltip(string label) => Equals(ToolTipService.GetToolTip(AchievementArtworkStyleButton), label)
            && AutomationProperties.GetName(AchievementArtworkStyleButton) == label;
        check(PageTools.Children.IndexOf(AchievementArtworkStyleButton) == 0
            && PageTools.Children.IndexOf(LibraryToolsButton) == 1
            && AchievementArtworkStyleButton is { Visibility: Visibility.Visible, IsChecked: false, Content: FontIcon { Glyph: "\uE91B" } }
            && HasStyleTooltip("Hires Artwork"),
            "The icon-only Hires Artwork button shows its tooltip directly before Library Tools");
        await CapturePolishAsync(Path.Combine(screenshots, "achievement-artwork-toolbar.png"), 1, PageHeader);

        async Task SwitchStyleAsync(bool useOriginal)
        {
            AchievementArtworkStyleButton.IsChecked = useOriginal;
            for (var attempt = 0; attempt < 60 && AchievementArtworkStyle.UseOriginal != useOriginal; attempt++)
                await Task.Delay(25);
            await layout();
            var state = await _app.UserLibraryStateStore.LoadAsync();
            check(AchievementArtworkStyle.UseOriginal == useOriginal && state.UseOriginalAchievementArtwork == useOriginal,
                $"The achievement artwork style switches and persists: {useOriginal}");
            check(AchievementArtworkStyleButton.IsChecked == useOriginal
                && HasStyleTooltip(useOriginal ? "Low Res Original" : "Hires Artwork"),
                $"The artwork icon tooltip and accessible name show the active style: {useOriginal}");
        }

        await SwitchStyleAsync(true);
        check(Cards().Any(card => ArtImage(card)?.Source is WriteableBitmap { PixelWidth: 144, PixelHeight: 144 })
            && Cards().Where(card => card.Artwork is not null).All(card => card.UseOriginal),
            "The existing achievement views switch to the recolored pixel sprites");
        check(artwork.All(name =>
                File.Exists(Path.Combine(PortableInstallation.ProgramDirectory, "Assets", "Achievements", "Originals", name + ".png"))
                == (AchievementArtworkAssets.GetImage(name, useOriginal: true) is WriteableBitmap)),
            "The original style loads each local sprite and uses Hi-Res for absent sprites");
        foreach (var name in new[] { AchievementArtworkAssets.ExitSign, AchievementArtworkAssets.MapMonitor })
        {
            if (AchievementArtworkAssets.GetImage(name, useOriginal: true) is not WriteableBitmap sprite)
                continue;
            var pixels = new byte[sprite.PixelWidth * sprite.PixelHeight * 4];
            using var buffer = sprite.PixelBuffer.AsStream();
            buffer.ReadExactly(pixels);
            var opaqueLevels = new List<double>();
            for (var offset = 0; offset < pixels.Length; offset += 4)
                if (pixels[offset + 3] == 255)
                    opaqueLevels.Add(0.0722 * pixels[offset] + 0.7152 * pixels[offset + 1] + 0.2126 * pixels[offset + 2]);
            opaqueLevels.Sort();
            check(pixels[3] == 0 && opaqueLevels.Count > 0
                && opaqueLevels[(int)((opaqueLevels.Count - 1) * 0.05)] <= 50
                && opaqueLevels[(int)((opaqueLevels.Count - 1) * 0.95)] >= 155,
                $"Low Res {name} has deep shadows, bright highlights and a transparent background");
        }
        await CapturePolishAsync(Path.Combine(screenshots, "achievement-artwork-low-res.png"), 1, AchievementsScrollViewer);
        await CapturePolishAsync(Path.Combine(screenshots, "achievement-artwork-toolbar-low-res.png"), 1, PageHeader);
        await SwitchStyleAsync(false);
    }

    private async Task VerifyAchievementCardWidthsAsync(string screenshots, Action<bool, string> check, Func<Task> layout)
    {
        var window = _app.MainWindow!.AppWindow;
        var originalSize = window.Size;
        var originalWidth = Width;
        var scale = XamlRoot.RasterizationScale;
        try
        {
            foreach (var (width, columns) in new[] { (1920, 6), (1000, 3), (670, 3), (520, 2) })
            {
                window.Resize(new Windows.Graphics.SizeInt32((int)Math.Ceiling(width * scale), originalSize.Height));
                Width = width;
                await layout();
                ApplyResponsiveLayout();
                await layout();
                var cards = FindDescendants<Border>(AchievementSummaryCards, "AchievementSummaryCard").ToArray();
                var rows = cards.GroupBy(card => Math.Round(
                    card.TransformToVisual(AchievementSummaryCards).TransformPoint(default).Y)).ToArray();
                var rightEdges = rows.Select(row => row.Max(card =>
                    card.TransformToVisual(AchievementSummaryCards).TransformPoint(default).X + card.ActualWidth)).ToArray();
                await CapturePolishAsync(Path.Combine(screenshots, $"achievement-cards-{width}.png"), 1, AchievementSummaryCards);
                check(cards.Length == 6 && cards.All(HasSharedCardSurface)
                    && rows.All(row => row.Count() == columns
                        && row.Max(card => card.ActualWidth) - row.Min(card => card.ActualWidth) <= 1 / scale + 0.1)
                    && rightEdges.All(right => Math.Abs(right - AchievementSummaryCards.ActualWidth) <= 1 / scale + 0.1),
                    $"Achievement summary cards fill every row at {width} DIP ({string.Join(", ", rows.Select(row => row.Count()))} columns; "
                    + $"right edges {string.Join(", ", rightEdges.Select(right => $"{right:F1}"))} of {AchievementSummaryCards.ActualWidth:F1} DIP)");
            }
        }
        finally
        {
            Width = originalWidth;
            window.Resize(originalSize);
            await layout();
            ApplyResponsiveLayout();
            await layout();
        }
    }
}
