using System.Runtime.InteropServices.WindowsRuntime;
using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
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
        check(artwork.Length == 14 && artwork.All(name => File.Exists(
                Path.Combine(AppContext.BaseDirectory, "Assets", "Achievements", "HiRes", name + ".png"))),
            "All 14 assigned achievement illustrations are included in the portable application");
        check(AchievementArtworkAssets.GetImage(AchievementArtworkAssets.ThemeExplorer, useOriginal: true) is WriteableBitmap
            && AchievementArtworkAssets.GetImage(AchievementArtworkAssets.ThemeExplorer, useOriginal: false) is BitmapImage,
            "Theme Explorer provides the packaged low-resolution and high-resolution artwork");
        var tiers = new Dictionary<string, int[]>
        {
            ["exploration.hours"] = [250, 500, 1000],
            ["progress.finished"] = [250, 500, 1000],
            ["combat.kills"] = [25000, 50000, 100000],
            ["combat.items"] = [25000, 50000, 100000],
            ["library.mods"] = [250, 500, 1000],
            ["library.downloads"] = [250, 500, 1000],
        };
        var byKey = ViewModel.Achievements.ToDictionary(item => item.Key);
        check(byKey.Count == 49 && tiers.All(series => series.Value.All(goal =>
                byKey.TryGetValue($"{series.Key}.{goal}", out var item) && item.Goal == goal))
            && byKey["exploration.4"].Goal == 10 && byKey["combat.5"].Artwork == AchievementArtworkAssets.PickupFlask
            && byKey["library.5"].Artwork == AchievementArtworkAssets.TeleportFog && byKey["progress.4"].Goal == 5,
            "All 18 additional milestones have unique stable keys and preserve the existing achievement keys");
        await VerifyGameMenuLogosAsync(root, check, layout);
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
            var peer = FrameworkElementAutomationPeer.CreatePeerForElement(AchievementArtworkStyleButton);
            ((IToggleProvider)peer.GetPattern(PatternInterface.Toggle)).Toggle();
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
        check(Cards().Any(card => card.Artwork == AchievementArtworkAssets.AccessCard && ArtImage(card)?.Source is WriteableBitmap),
            "The artwork toggle displays a local original from the portable Data directory");
        check(artwork.All(name =>
                AchievementArtworkAssets.HasOriginal(name)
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
        check(Cards().Where(card => card.Artwork == AchievementArtworkAssets.AccessCard)
                .All(card => ArtImage(card)?.Source is BitmapImage),
            "The same artwork switches back to Hi-Res without restarting");
    }

    private async Task VerifyGameMenuLogosAsync(string root, Action<bool, string> check, Func<Task> layout)
    {
        var imagePath = Path.Combine(root, "UIInputs", "sample-menu-logo.png");
        WriteArtwork(imagePath, 64, 24);
        var png = File.ReadAllBytes(imagePath);
        var wadPath = Path.Combine(root, "UIInputs", "logo-test.wad");
        using (var writer = new BinaryWriter(File.Create(wadPath)))
        {
            writer.Write("IWAD"u8);
            writer.Write(1);
            writer.Write(12 + png.Length);
            writer.Write(png);
            writer.Write(12);
            writer.Write(png.Length);
            writer.Write("M_DOOM\0\0"u8);
        }
        var packagePath = Path.Combine(root, "UIInputs", "logo-test.ipk3");
        using (var archive = System.IO.Compression.ZipFile.Open(packagePath, System.IO.Compression.ZipArchiveMode.Create))
        using (var entry = archive.CreateEntry("graphics/M_DOOM.png").Open())
            entry.Write(png);
        foreach (var path in new[] { wadPath, packagePath })
        {
            var pair = await GameMenuLogoAssets.GetAsync(path, Path.GetFileName(path));
            check(pair is not null, $"The game menu logo is decoded from a local {Path.GetExtension(path)} file");
            using var originalStream = new MemoryStream(pair!.Original);
            using var stylizedStream = new MemoryStream(pair.Stylized);
            using var original = new System.Drawing.Bitmap(originalStream);
            using var stylized = new System.Drawing.Bitmap(stylizedStream);
            check(original.Width == 64 && original.Height == 24 && stylized.Width > original.Width
                && Math.Abs((double)stylized.Width / stylized.Height - 64d / 24) < .02
                && original.GetPixel(10, 10).ToArgb() != stylized.GetPixel(40, 35).ToArgb(),
                "The statistics logo has native pixels and a distinct high-resolution launcher palette");
        }
        var view = new GameMenuLogo { Game = new IwadLibraryStatistic("Fixture game", 1, 1, wadPath, "logo-test.wad") };
        AchievementBoard.Children.Add(view);
        try
        {
            var image = FindDescendant<Image>(view)!;
            foreach (var original in new[] { false, true })
            {
                view.UseOriginal = original;
                bool ShowsRequestedAsset() => view.Visibility == Visibility.Visible
                    && image.Source is BitmapImage { PixelWidth: > 0 } source
                    && (source.PixelWidth == 64) == original;
                for (var attempt = 0; attempt < 40 && !ShowsRequestedAsset(); attempt++)
                {
                    await Task.Delay(25);
                    await layout();
                }
                check(ShowsRequestedAsset(), $"Game statistics shows the {(original ? "original" : "stylized")} logo in its artwork mode");
            }
        }
        finally
        {
            AchievementBoard.Children.Remove(view);
        }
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
