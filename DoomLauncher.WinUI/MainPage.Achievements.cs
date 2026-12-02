using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private readonly Queue<AchievementItem> _achievementOverlays = new();
    private readonly DispatcherTimer _achievementOverlayTimer = new();
    private AchievementItem? _shownAchievement;

    private AchievementArtworkAppearance AchievementArtworkStyle =>
        (AchievementArtworkAppearance)Resources["AchievementArtworkAppearance"];

    private async void AchievementArtworkStyle_Toggled(object sender, RoutedEventArgs args)
    {
        var toggle = (ToggleButton)sender;
        var useOriginal = toggle.IsChecked == true;
        if (AchievementArtworkStyle.UseOriginal == useOriginal
            || AchievementArtworkStyle.OriginalOptionVisibility != Visibility.Visible)
            return;

        toggle.IsEnabled = false;
        try
        {
            _userState = await _app.UserLibraryStateStore.UpdateAsync(
                current => current with { UseOriginalAchievementArtwork = useOriginal }, _loadCancellation.Token);
            AchievementArtworkStyle.UseOriginal = useOriginal;
            UpdateAchievementNotificationIcon();
        }
        catch (OperationCanceledException) when (_loadCancellation.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            toggle.IsChecked = AchievementArtworkStyle.UseOriginal;
            await ShowErrorAsync(Strings["AchievementArtworkSaveFailed"], error.Message);
        }
        finally
        {
            toggle.IsEnabled = true;
        }
    }

    private void UpdateAchievementNotificationIcon()
    {
        var image = AchievementArtworkAssets.GetImage(_shownAchievement?.Artwork, AchievementArtworkStyle.UseOriginal);
        AchievementNotificationBar.IconSource = image is null ? null : new ImageIconSource { ImageSource = image };
    }

    private void QueueAchievementOverlay(AchievementItem achievement)
    {
        _achievementOverlays.Enqueue(achievement);
        if (!_achievementOverlayTimer.IsEnabled && _shownAchievement is null)
            ScheduleAchievementOverlay(TimeSpan.FromMilliseconds(700));
    }

    private void ScheduleAchievementOverlay(TimeSpan delay)
    {
        _achievementOverlayTimer.Stop();
        _achievementOverlayTimer.Interval = delay;
        _achievementOverlayTimer.Start();
    }

    private void AchievementOverlayTimer_Tick(object? sender, object args)
    {
        _achievementOverlayTimer.Stop();
        if (_shownAchievement is not null)
        {
            AchievementNotificationBar.IsOpen = false;
            return;
        }
        if (_achievementOverlays.Count == 0 || _loadCancellation.IsCancellationRequested) return;
        if (HasOpenPopup() || _isRescraping || _isImporting)
        {
            ScheduleAchievementOverlay(TimeSpan.FromSeconds(1));
            return;
        }

        _shownAchievement = _achievementOverlays.Dequeue();
        AchievementNotificationBar.Title = Strings["AchievementUnlockedNotification"];
        AchievementNotificationBar.Message = $"{_shownAchievement.Title} — {_shownAchievement.Description}";
        UpdateAchievementNotificationIcon();
        AchievementNotificationBar.IsOpen = true;
        ElementSoundPlayer.Play(ElementSoundKind.Show);
        ScheduleAchievementOverlay(TimeSpan.FromSeconds(7));
    }

    private void AchievementNotificationBar_Closed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        _achievementOverlayTimer.Stop();
        var shown = _shownAchievement;
        _shownAchievement = null;
        if (shown is null || _loadCancellation.IsCancellationRequested) return;
        _ = ViewModel.AcknowledgeAchievementOverlayAsync(shown.Key);
        if (_achievementOverlays.Count > 0)
            ScheduleAchievementOverlay(TimeSpan.FromMilliseconds(700));
    }
}
