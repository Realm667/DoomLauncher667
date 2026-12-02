using System.ComponentModel;
using DoomLauncher.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DoomLauncher.WinUI;

public sealed partial class AchievementArtworkIcon : UserControl
{
    public AchievementArtworkIcon() => InitializeComponent();

    public static readonly DependencyProperty ArtworkProperty = DependencyProperty.Register(
        nameof(Artwork), typeof(string), typeof(AchievementArtworkIcon), new PropertyMetadata(null, OnIconChanged));
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(AchievementArtworkIcon), new PropertyMetadata(null, OnIconChanged));
    public static readonly DependencyProperty UseOriginalProperty = DependencyProperty.Register(
        nameof(UseOriginal), typeof(bool), typeof(AchievementArtworkIcon), new PropertyMetadata(false, OnIconChanged));

    public string? Artwork
    {
        get => (string?)GetValue(ArtworkProperty);
        set => SetValue(ArtworkProperty, value);
    }

    public string? Glyph
    {
        get => (string?)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public bool UseOriginal
    {
        get => (bool)GetValue(UseOriginalProperty);
        set => SetValue(UseOriginalProperty, value);
    }

    private static void OnIconChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((AchievementArtworkIcon)sender).UpdateIcon();

    private void UpdateIcon()
    {
        var image = AchievementArtworkAssets.GetImage(Artwork, UseOriginal);
        ArtworkImage.Source = image;
        ArtworkImage.Visibility = image is null ? Visibility.Collapsed : Visibility.Visible;
        FallbackIcon.Glyph = Glyph ?? string.Empty;
        FallbackIcon.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
    }
}

public sealed class AchievementArtworkAppearance : INotifyPropertyChanged
{
    public Visibility OriginalOptionVisibility { get; } =
        AchievementArtworkAssets.OriginalsAvailable ? Visibility.Visible : Visibility.Collapsed;
    public string Label => UseOriginal ? "Low Res Original" : "Hires Artwork";

    private bool _useOriginal;
    public bool UseOriginal
    {
        get => _useOriginal;
        set
        {
            var available = value && OriginalOptionVisibility == Visibility.Visible;
            if (_useOriginal == available)
                return;
            _useOriginal = available;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UseOriginal)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Label)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
