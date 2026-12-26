using System.Windows;
using System.Windows.Media;

namespace BloxCode.UI;

/// <summary>What a style's XAML hands to the shared control templates in Styles.xaml: the colours for each state and the button's lip.</summary>
public static class Look
{
    private static DependencyProperty Attach<T>(string name, T? value = default) =>
        DependencyProperty.RegisterAttached(name, typeof(T), typeof(Look), new FrameworkPropertyMetadata(value));

    /// <summary>Fill under the pointer.</summary>
    public static readonly DependencyProperty HoverProperty = Attach<Brush>("Hover");
    /// <summary>Fill while pressed.</summary>
    public static readonly DependencyProperty PressedProperty = Attach<Brush>("Pressed");
    /// <summary>The strip along the bottom of a button in the pixel level.</summary>
    public static readonly DependencyProperty LipProperty = Attach("Lip", 0.0);
    public static readonly DependencyProperty LipBrushProperty = Attach<Brush>("LipBrush");
    /// <summary>Width of a control's outline (BorderThickness is per side; a <see cref="StyleBox"/> has one).</summary>
    public static readonly DependencyProperty LineProperty = Attach("Line", 0.0);

    /// <summary>An input holds something wrong; say what under it.</summary>
    public static readonly DependencyProperty ErrorProperty = Attach("Error", false);
    /// <summary>Visible when an input shows its focus outside its box (the level) instead of on its edge (the manual).</summary>
    public static readonly DependencyProperty OutsideProperty = Attach("Outside", Visibility.Collapsed);

    public static Brush? GetHover(DependencyObject o) => (Brush?)o.GetValue(HoverProperty);
    public static void SetHover(DependencyObject o, Brush? value) => o.SetValue(HoverProperty, value);
    public static Brush? GetPressed(DependencyObject o) => (Brush?)o.GetValue(PressedProperty);
    public static void SetPressed(DependencyObject o, Brush? value) => o.SetValue(PressedProperty, value);
    public static double GetLip(DependencyObject o) => (double)o.GetValue(LipProperty);
    public static void SetLip(DependencyObject o, double value) => o.SetValue(LipProperty, value);
    public static Brush? GetLipBrush(DependencyObject o) => (Brush?)o.GetValue(LipBrushProperty);
    public static void SetLipBrush(DependencyObject o, Brush? value) => o.SetValue(LipBrushProperty, value);
    public static double GetLine(DependencyObject o) => (double)o.GetValue(LineProperty);
    public static void SetLine(DependencyObject o, double value) => o.SetValue(LineProperty, value);
    public static bool GetError(DependencyObject o) => (bool)o.GetValue(ErrorProperty);
    public static void SetError(DependencyObject o, bool value) => o.SetValue(ErrorProperty, value);
    public static Visibility GetOutside(DependencyObject o) => (Visibility)o.GetValue(OutsideProperty);
    public static void SetOutside(DependencyObject o, Visibility value) => o.SetValue(OutsideProperty, value);
}
