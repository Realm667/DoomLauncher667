using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace DoomLauncher.WinUI;

public sealed class TableRowHover : DependencyObject
{
    private static readonly Brush Transparent = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(TableRowHover), new PropertyMetadata(false, Configure));

    public static bool GetIsEnabled(DependencyObject target) => (bool)target.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(DependencyObject target, bool value) => target.SetValue(IsEnabledProperty, value);

    private static void Configure(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not Grid row) return;
        if (args.NewValue is true)
        {
            row.Background = Transparent;
            row.BackgroundTransition = (BrushTransition)Application.Current.Resources["LauncherHoverBrushTransition"];
            row.PointerEntered += Enter;
            row.PointerExited += Exit;
        }
        else
        {
            row.PointerEntered -= Enter;
            row.PointerExited -= Exit;
            row.ClearValue(Panel.BackgroundProperty);
            row.BackgroundTransition = null;
        }
    }

    private static void Enter(object sender, PointerRoutedEventArgs args)
    {
        var row = (Grid)sender;
        var key = "ListViewItemBackgroundPointerOver";
        for (var parent = VisualTreeHelper.GetParent(row); parent is not null; parent = VisualTreeHelper.GetParent(parent))
        {
            if (parent is not ListViewItem item) continue;
            if (item.IsSelected) key = "ListViewItemBackgroundSelectedPointerOver";
            break;
        }
        if (Application.Current.Resources.TryGetValue(key, out var value) && value is Brush brush)
            row.Background = brush;
        else
            row.Background = (Brush)Application.Current.Resources["DoomSubtleStrokeBrush"];
    }

    private static void Exit(object sender, PointerRoutedEventArgs args) => ((Grid)sender).Background = Transparent;
}
