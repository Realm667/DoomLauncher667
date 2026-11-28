using System.ComponentModel;

namespace DoomLauncher.WinUI.Models;

public sealed class TileLayout : INotifyPropertyChanged
{
    private double _cardWidth = 184;
    public const double CardDetailsHeight = 96;

    public event PropertyChangedEventHandler? PropertyChanged;

    public double CardWidth => _cardWidth;
    public double CardHeight => HeightAtWidth(CardWidth);
    public double PanelItemWidth => CardWidth + 16;
    public double PanelItemHeight => CardHeight + 16;

    public static double HeightAtWidth(double width) => Math.Round((width - 2) * 0.75) + CardDetailsHeight + 2;

    public void SetWidth(double width)
    {
        width = Math.Clamp(width, 144, 280);
        if (Math.Abs(_cardWidth - width) < 0.5)
            return;

        _cardWidth = width;
        foreach (var property in new[]
                 {
                     nameof(CardWidth), nameof(CardHeight),
                     nameof(PanelItemWidth), nameof(PanelItemHeight),
                 })
        {
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(property));
        }
    }
}
