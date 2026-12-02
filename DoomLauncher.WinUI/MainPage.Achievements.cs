using DoomLauncher.WinUI.Models;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace DoomLauncher.WinUI;

public sealed partial class MainPage
{
    private readonly Queue<AchievementItem> _achievementOverlays = new();
    private readonly DispatcherTimer _achievementOverlayTimer = new();
    private AchievementItem? _shownAchievement;
    private MediaPlayer? _achievementCue;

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
        UpdateAchievementNotificationIcon();
        AchievementNotificationBar.IsOpen = true;
        ScheduleAchievementOverlay(TimeSpan.FromSeconds(7));
        PlayAchievementCue();
    }

    private void PlayAchievementCue()
    {
        try
        {
            if (_achievementCue is null)
            {
                _achievementCue = new MediaPlayer { AudioCategory = MediaPlayerAudioCategory.SoundEffects };
                _achievementCue.CommandManager.IsEnabled = false;
                _achievementCue.MediaFailed += (_, error) => LogAchievementSoundFailure(error.ErrorMessage);
                var path = Path.Combine(AppContext.BaseDirectory, "Assets", "Audio", "Achievement.wav");
                _achievementCue.Source = MediaSource.CreateFromUri(new Uri(path));
            }
            else
            {
                _achievementCue.PlaybackSession.Position = TimeSpan.Zero;
            }
            _achievementCue.Play();
        }
        catch (Exception error)
        {
            LogAchievementSoundFailure(error.Message);
            _achievementCue?.Dispose();
            _achievementCue = null;
        }
    }

    private static void LogAchievementSoundFailure(string message) =>
        System.Diagnostics.Trace.TraceWarning("Achievement cue: {0}", message);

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
