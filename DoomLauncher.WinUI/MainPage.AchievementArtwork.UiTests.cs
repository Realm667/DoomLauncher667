using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private async Task VerifyAchievementArtworkAsync(string root, Action<bool, string> check, Func<Task> layout)
    {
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
        await CapturePolishAsync(Path.Combine(root, "visual-qa", "achievement-artwork-hi-res.png"), 1, AchievementsScrollViewer);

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
        await CapturePolishAsync(Path.Combine(root, "visual-qa", "achievement-artwork-toolbar.png"), 1, PageHeader);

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
                File.Exists(Path.Combine(AppContext.BaseDirectory, "Assets", "Achievements", "Originals", name + ".png"))
                == (AchievementArtworkAssets.GetImage(name, useOriginal: true) is WriteableBitmap)),
            "The original style loads each local sprite and uses Hi-Res for absent sprites");
        await CapturePolishAsync(Path.Combine(root, "visual-qa", "achievement-artwork-low-res.png"), 1, AchievementsScrollViewer);
        await CapturePolishAsync(Path.Combine(root, "visual-qa", "achievement-artwork-toolbar-low-res.png"), 1, PageHeader);
        await SwitchStyleAsync(false);
    }
}
