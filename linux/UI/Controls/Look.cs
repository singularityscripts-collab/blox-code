using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace BloxCode.Linux.UI;

/// <summary>What a style's XAML hands to the shared control templates in Controls.axaml: the colours for each state and the button's lip.</summary>
public sealed class Look
{
    private Look() { }

    /// <summary>Fill under the pointer.</summary>
    public static readonly AttachedProperty<IBrush?> HoverProperty = AvaloniaProperty.RegisterAttached<Look, Control, IBrush?>("Hover");
    /// <summary>Fill while pressed.</summary>
    public static readonly AttachedProperty<IBrush?> PressedProperty = AvaloniaProperty.RegisterAttached<Look, Control, IBrush?>("Pressed");
    /// <summary>The strip along the bottom of a button in the pixel level.</summary>
    public static readonly AttachedProperty<double> LipProperty = AvaloniaProperty.RegisterAttached<Look, Control, double>("Lip", 0.0);
    public static readonly AttachedProperty<IBrush?> LipBrushProperty = AvaloniaProperty.RegisterAttached<Look, Control, IBrush?>("LipBrush");
    /// <summary>Width of a control's outline (BorderThickness is per side; a <see cref="StyleBox"/> has one).</summary>
    public static readonly AttachedProperty<double> LineProperty = AvaloniaProperty.RegisterAttached<Look, Control, double>("Line", 0.0);
    /// <summary>An input holds something wrong; say what under it.</summary>
    public static readonly AttachedProperty<bool> ErrorProperty = AvaloniaProperty.RegisterAttached<Look, Control, bool>("Error", false);
    /// <summary>An input shows its focus outside its box (the level) instead of on its edge (the manual).</summary>
    public static readonly AttachedProperty<bool> OutsideProperty = AvaloniaProperty.RegisterAttached<Look, Control, bool>("Outside", false);

    public static IBrush? GetHover(Control o) => o.GetValue(HoverProperty);
    public static void SetHover(Control o, IBrush? value) => o.SetValue(HoverProperty, value);
    public static IBrush? GetPressed(Control o) => o.GetValue(PressedProperty);
    public static void SetPressed(Control o, IBrush? value) => o.SetValue(PressedProperty, value);
    public static double GetLip(Control o) => o.GetValue(LipProperty);
    public static void SetLip(Control o, double value) => o.SetValue(LipProperty, value);
    public static IBrush? GetLipBrush(Control o) => o.GetValue(LipBrushProperty);
    public static void SetLipBrush(Control o, IBrush? value) => o.SetValue(LipBrushProperty, value);
    public static double GetLine(Control o) => o.GetValue(LineProperty);
    public static void SetLine(Control o, double value) => o.SetValue(LineProperty, value);
    public static bool GetError(Control o) => o.GetValue(ErrorProperty);
    public static void SetError(Control o, bool value) => o.SetValue(ErrorProperty, value);
    public static bool GetOutside(Control o) => o.GetValue(OutsideProperty);
    public static void SetOutside(Control o, bool value) => o.SetValue(OutsideProperty, value);
}
