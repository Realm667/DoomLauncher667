using System.ComponentModel;

namespace DoomLauncher.WinUI.Models;

public sealed class TileLayout : INotifyPropertyChanged
{
    private double _cardWidth = 184;
    private double _viewportWidth;
    private double _rasterizationScale = 1;
    private double _panelItemWidth = 184 + GridSpacing;
    public const double GridSpacing = 12;
    public const double CardDetailsHeight = 96;

    public event PropertyChangedEventHandler? PropertyChanged;

    public double CardWidth => _cardWidth;
    public double FittedCardWidth => PanelItemWidth - GridSpacing;
    public double CardHeight => HeightAtWidth(FittedCardWidth);
    public double PanelItemWidth => _panelItemWidth;
    public double PanelItemHeight => CardHeight + GridSpacing;

    public static double HeightAtWidth(double width) => Math.Round((width - 2) * 0.75) + CardDetailsHeight + 2;

    public static int ColumnsAtWidth(double width, double preferredCardWidth) =>
        Math.Max(1, (int)Math.Floor((width + GridSpacing) / (preferredCardWidth + GridSpacing)));

    public void SetViewport(double width, double rasterizationScale)
    {
        if (width <= GridSpacing) return;
        _viewportWidth = width;
        _rasterizationScale = rasterizationScale;
        FitPanel();
    }

    public void SetWidth(double width)
    {
        width = Math.Clamp(width, 144, 280);
        if (Math.Abs(_cardWidth - width) < 0.5)
            return;

        _cardWidth = width;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CardWidth)));
        FitPanel();
    }

    private void FitPanel()
    {
        var itemWidth = CardWidth + GridSpacing;
        if (_viewportWidth > GridSpacing)
        {
            // Each slot includes half a gutter on either side. Leave one physical pixel for WinUI's layout rounding.
            var columns = ColumnsAtWidth(_viewportWidth - GridSpacing, CardWidth);
            itemWidth = Math.Max(1 / _rasterizationScale,
                Math.Floor((_viewportWidth * _rasterizationScale - 1) / columns) / _rasterizationScale);
        }
        if (_panelItemWidth == itemWidth) return;
        _panelItemWidth = itemWidth;
        foreach (var property in new[]
                 {
                     nameof(FittedCardWidth), nameof(CardHeight),
                     nameof(PanelItemWidth), nameof(PanelItemHeight),
                 })
        {
            PropertyChanged?.Invoke(
                this,
                new PropertyChangedEventArgs(property));
        }
    }
}
