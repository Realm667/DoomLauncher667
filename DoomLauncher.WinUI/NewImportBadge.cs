using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Windows.UI.ViewManagement;

namespace DoomLauncher.WinUI;

public sealed class NewImportBadge : Grid
{
    private static readonly UISettings MotionSettings = new();
    private Visual? _animatedVisual;
    private bool _watchingMotionSettings;

    public NewImportBadge()
    {
        Loaded += (_, _) => UpdatePulse();
        Unloaded += (_, _) =>
        {
            WatchMotionSettings(false);
            StopPulse();
        };
        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => UpdatePulse());
    }

    internal bool IsPulsing => _animatedVisual is not null;

    private void UpdatePulse()
    {
        var visible = IsLoaded && Visibility == Visibility.Visible;
        WatchMotionSettings(visible);
        if (!visible || !MotionSettings.AnimationsEnabled)
        {
            StopPulse();
            return;
        }
        if (_animatedVisual is not null) return;

        var visual = ElementCompositionPreview.GetElementVisual(this);
        var compositor = visual.Compositor;
        var easing = compositor.CreateCubicBezierEasingFunction(new Vector2(0.42f, 0), new Vector2(0.58f, 1));
        var animation = compositor.CreateScalarKeyFrameAnimation();
        animation.Duration = TimeSpan.FromSeconds(4);
        animation.IterationBehavior = AnimationIterationBehavior.Forever;
        animation.InsertKeyFrame(0, 1);
        animation.InsertKeyFrame(0.5f, 0.5f, easing);
        animation.InsertKeyFrame(1, 1, easing);
        visual.StartAnimation(nameof(Visual.Opacity), animation);
        _animatedVisual = visual;
    }

    private void StopPulse()
    {
        if (_animatedVisual is not { } visual) return;
        visual.StopAnimation(nameof(Visual.Opacity));
        visual.Opacity = 1;
        _animatedVisual = null;
    }

    private void WatchMotionSettings(bool watch)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041) || _watchingMotionSettings == watch) return;
        _watchingMotionSettings = watch;
        if (watch)
            MotionSettings.AnimationsEnabledChanged += MotionSettings_Changed;
        else
            MotionSettings.AnimationsEnabledChanged -= MotionSettings_Changed;
    }

    private void MotionSettings_Changed(UISettings sender, UISettingsAnimationsEnabledChangedEventArgs args) =>
        DispatcherQueue.TryEnqueue(UpdatePulse);
}
