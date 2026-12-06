using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace DoomLauncher.WinUI;

public enum CheckBoxRole
{
    Default,
    Selection,
    SecondarySelection,
    Finished,
}

public sealed class CheckBoxAppearance : DependencyObject
{
    private static readonly string[] CheckedStates = ["", "PointerOver", "Pressed"];
    private static readonly Brush White = new SolidColorBrush(Microsoft.UI.Colors.White);
    private static readonly Brush Clear = new SolidColorBrush(Microsoft.UI.Colors.Transparent);

    public static readonly DependencyProperty RoleProperty = DependencyProperty.RegisterAttached(
        "Role", typeof(CheckBoxRole), typeof(CheckBoxAppearance), new PropertyMetadata(CheckBoxRole.Default, RoleChanged));

    public static CheckBoxRole GetRole(DependencyObject target) => (CheckBoxRole)target.GetValue(RoleProperty);
    public static void SetRole(DependencyObject target, CheckBoxRole value) => target.SetValue(RoleProperty, value);

    private static void RoleChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        if (target is not CheckBox box) return;
        var resources = Application.Current.Resources;
        var (fill, glyph, stroke) = (CheckBoxRole)args.NewValue switch
        {
            CheckBoxRole.Finished => ((Brush)resources["DoomFinishedBrush"], White, Clear),
            CheckBoxRole.SecondarySelection => ((Brush)resources["DoomAccentSecondaryBrush"],
                (Brush)resources["DoomAccentSecondaryForegroundBrush"], (Brush)resources["DoomAccentSecondaryBrush"]),
            CheckBoxRole.Selection => ((Brush)resources["DoomControlAccentBrush"],
                (Brush)resources["DoomControlAccentForegroundBrush"], Clear),
            _ => ((Brush?)null, null, null),
        };

        foreach (var state in CheckedStates)
        {
            Update(box.Resources, "CheckBoxCheckBackgroundFillChecked" + state, fill);
            Update(box.Resources, "CheckBoxCheckGlyphForegroundChecked" + state, glyph);
            Update(box.Resources, "CheckBoxCheckBackgroundStrokeChecked" + state, stroke);
        }
    }

    private static void Update(ResourceDictionary resources, string key, Brush? brush)
    {
        if (brush is null) resources.Remove(key);
        else resources[key] = brush;
    }
}
