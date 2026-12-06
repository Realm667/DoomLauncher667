using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace DoomLauncher.WinUI;

public sealed class AchievementCardsPanel : Panel
{
    private const double Gap = 14;

    public double MinimumCardWidth { get; set; } = 285;
    public double MinimumCardHeight { get; set; } = 198;
    public bool CompleteRows { get; set; }

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0) return default;

        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : MinimumCardWidth;
        var columns = ColumnCount(width);
        var cardWidth = (width - (columns - 1) * Gap) / columns;
        foreach (var card in Children)
            card.Measure(new Size(cardWidth, double.PositiveInfinity));

        var rows = (Children.Count + columns - 1) / columns;
        return new Size(width, rows * RowHeight() + (rows - 1) * Gap);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0) return finalSize;

        var columns = ColumnCount(finalSize.Width);
        var width = (finalSize.Width - (columns - 1) * Gap) / columns;
        var height = RowHeight();
        for (var index = 0; index < Children.Count; index++)
        {
            var x = (index % columns) * (width + Gap);
            var y = (index / columns) * (height + Gap);
            Children[index].Arrange(new Rect(x, y, width, height));
        }
        return finalSize;
    }

    private double RowHeight() => Math.Max(MinimumCardHeight, Children.Max(card => card.DesiredSize.Height));

    private int ColumnCount(double width)
    {
        var fit = Math.Clamp((int)((width + Gap) / (MinimumCardWidth + Gap)), 1, Children.Count);
        // The six summary cards form complete rows of six, three, two or one.
        while (CompleteRows && Children.Count % fit != 0)
            fit--;
        return fit;
    }
}
