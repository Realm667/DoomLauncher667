using System.Runtime.CompilerServices;
using DoomLauncher.WinUI.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DoomLauncher.WinUI;

public sealed class TableColumns : DependencyObject
{
    internal static Thickness HorizontalPadding => (Thickness)Application.Current.Resources["DataTableHorizontalPadding"];
    private static readonly ConditionalWeakTable<Grid, Subscription> Subscriptions = new();

    public static readonly DependencyProperty LayoutProperty = DependencyProperty.RegisterAttached(
        "Layout", typeof(ListColumnLayout), typeof(TableColumns), new PropertyMetadata(null, LayoutChanged));

    public static ListColumnLayout? GetLayout(DependencyObject target) =>
        (ListColumnLayout?)target.GetValue(LayoutProperty);

    public static void SetLayout(DependencyObject target, ListColumnLayout? layout) =>
        target.SetValue(LayoutProperty, layout);

    private static void LayoutChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not Grid grid) return;
        if (Subscriptions.TryGetValue(grid, out var previous))
        {
            previous.Detach();
            Subscriptions.Remove(grid);
        }
        if (args.NewValue is ListColumnLayout layout)
            Subscriptions.Add(grid, new Subscription(grid, layout));
    }

    internal static void Apply(Grid grid, IReadOnlyList<GridLength> widths)
    {
        while (grid.ColumnDefinitions.Count > widths.Count)
            grid.ColumnDefinitions.RemoveAt(grid.ColumnDefinitions.Count - 1);
        for (var index = 0; index < widths.Count; index++)
        {
            if (index == grid.ColumnDefinitions.Count)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = widths[index] });
            else if (!grid.ColumnDefinitions[index].Width.Equals(widths[index]))
                grid.ColumnDefinitions[index].Width = widths[index];
        }

        foreach (var cell in grid.Children.OfType<FrameworkElement>())
        {
            var index = Grid.GetColumn(cell);
            var visible = index < widths.Count && widths[index].Value > 0
                && (cell is not Button { Tag: LibraryItem item } || item.IsVersionGroup);
            var visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            if (cell.Visibility != visibility)
                cell.Visibility = visibility;
        }
    }

    internal static double ContentWidth(double viewportWidth)
    {
        var padding = HorizontalPadding;
        const double roundingGutter = 1;
        return Math.Max(0, viewportWidth - padding.Left - padding.Right - roundingGutter);
    }

    private sealed class Subscription
    {
        private readonly Grid _grid;
        private readonly ListColumnLayout _layout;

        internal Subscription(Grid grid, ListColumnLayout layout)
        {
            _grid = grid;
            _layout = layout;
            _grid.Loaded += Loaded;
            _grid.Unloaded += Unloaded;
            Apply(_grid, _layout.GetWidths());
            if (_grid.IsLoaded) Subscribe();
        }

        private void Subscribe()
        {
            _layout.PropertyChanged -= ColumnsChanged;
            _layout.PropertyChanged += ColumnsChanged;
            Apply(_grid, _layout.GetWidths());
        }

        private void Loaded(object sender, RoutedEventArgs args) => Subscribe();
        private void Unloaded(object sender, RoutedEventArgs args) => _layout.PropertyChanged -= ColumnsChanged;
        private void ColumnsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args) =>
            Apply(_grid, _layout.GetWidths());

        internal void Detach()
        {
            _grid.Loaded -= Loaded;
            _grid.Unloaded -= Unloaded;
            _layout.PropertyChanged -= ColumnsChanged;
        }
    }
}
