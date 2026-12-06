using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace DoomLauncher.WinUI;

public sealed class HomeRecentCardsPanel : Panel
{
    private const double MinCardWidth = 205;
    private const double MinRowHeight = 50;
    private const double ColumnGap = 8;
    private const double RowGap = 7;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0) return default;

        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : MinCardWidth;
        var columns = ColumnCount(width);
        var rowHeight = MinRowHeight;
        foreach (var child in Children)
        {
            child.Measure(new Size(CardWidth(width, columns), double.PositiveInfinity));
            rowHeight = Math.Max(rowHeight, child.DesiredSize.Height);
        }
        var rows = RowCount(columns);
        return new Size(width, rows * rowHeight + (rows - 1) * RowGap);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0) return finalSize;

        var columns = ColumnCount(finalSize.Width);
        var rows = RowCount(columns);
        var width = CardWidth(finalSize.Width, columns);
        var height = Math.Max(0, (finalSize.Height - (rows - 1) * RowGap) / rows);
        if (Children.Count < 4)
            height = Math.Min(height, Math.Max(MinRowHeight, Children.Max(child => child.DesiredSize.Height)));
        var scale = XamlRoot?.RasterizationScale ?? 1;
        double Snap(double position) => Math.Round(position * scale) / scale;
        for (var index = 0; index < Children.Count; index++)
        {
            var x = (index % columns) * (width + ColumnGap);
            var y = (index / columns) * (height + RowGap);
            var top = Snap(y);
            Children[index].Arrange(new Rect(x, top, width, Snap(y + height) - top));
        }
        return finalSize;
    }

    private int ColumnCount(double width)
    {
        var fit = Math.Max(1, (int)((width + ColumnGap) / (MinCardWidth + ColumnGap)));
        // Avoid leaving a single card on a second row when four cards can form a 2×2 grid.
        return Children.Count == 4 && fit == 3 ? 2 : Math.Min(fit, Children.Count);
    }

    private int RowCount(int columns) => (Children.Count + columns - 1) / columns;
    private static double CardWidth(double width, int columns) => (width - (columns - 1) * ColumnGap) / columns;
}
