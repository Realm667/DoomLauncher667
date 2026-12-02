using DoomLauncher.WinUI.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private readonly Queue<AchievementItem> _achievementOverlays = new();
    private readonly DispatcherTimer _achievementOverlayTimer = new();
    private AchievementItem? _shownAchievement;

    private void QueueAchievementOverlay(AchievementItem achievement)
    {
        if (_shownAchievement?.Key == achievement.Key || _achievementOverlays.Any(item => item.Key == achievement.Key))
            return;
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
        if (HasOpenPopup() || ViewModel.IsLoading || ViewModel.IsLaunching || ViewModel.IsGameRunning || _isRescraping || _isImporting)
        {
            ScheduleAchievementOverlay(TimeSpan.FromSeconds(1));
            return;
        }

        _shownAchievement = _achievementOverlays.Dequeue();
        AchievementNotificationBar.Title = Strings["AchievementUnlockedNotification"];
        AchievementNotificationBar.Message = $"{_shownAchievement.Title} — {_shownAchievement.Description}";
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
