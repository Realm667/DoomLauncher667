using System.ComponentModel;
using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Data;
using Microsoft.UI.Xaml.Media;

namespace DoomLauncher.WinUI.Services;

internal enum ThemeAppearance
{
    Modern,
    WindowsClassic,
    TextMode,
}

public sealed class LauncherThemeAppearance : INotifyPropertyChanged
{
    private static readonly FontFamily ModernBody = new("Segoe UI Variable Text, Segoe UI");
    private static readonly FontFamily ModernHeadline = new("ms-appx:///Assets/Fonts/TitilliumWeb-SemiBold.ttf#Titillium Web");
    private static readonly FontFamily WindowsClassic = new("Microsoft Sans Serif");
    private static readonly FontFamily Vga = new("ms-appx:///Assets/Fonts/PxPlus_IBM_VGA_9x16.ttf#PxPlus IBM VGA 9x16");
    private ThemeAppearance _current;

    public FontFamily BodyFont => _current switch
    {
        ThemeAppearance.WindowsClassic => WindowsClassic,
        ThemeAppearance.TextMode => Vga,
        _ => ModernBody,
    };

    public FontFamily HeadlineFont => _current == ThemeAppearance.Modern ? ModernHeadline : BodyFont;
    public bool SquareCorners => _current != ThemeAppearance.Modern;

    public event PropertyChangedEventHandler? PropertyChanged;

    internal bool Apply(ThemeAppearance appearance)
    {
        if (_current == appearance)
            return false;

        _current = appearance;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(BodyFont)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HeadlineFont)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SquareCorners)));
        return true;
    }
}

public sealed class ThemeCornerRadiusConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is true)
            return new CornerRadius(0);

        var radii = ((string)parameter).Split(',');
        var topLeft = double.Parse(radii[0], CultureInfo.InvariantCulture);
        return radii.Length == 1
            ? new CornerRadius(topLeft)
            : new CornerRadius(
                topLeft,
                double.Parse(radii[1], CultureInfo.InvariantCulture),
                double.Parse(radii[2], CultureInfo.InvariantCulture),
                double.Parse(radii[3], CultureInfo.InvariantCulture));
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) =>
        throw new NotSupportedException();
}
