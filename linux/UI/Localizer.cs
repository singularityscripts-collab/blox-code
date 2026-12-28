using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>
/// Puts the texts written in the XAML into the interface's language: called right after
/// InitializeComponent, it walks the window or page and swaps each English text for its translation.
/// It can't reach into templates; there, <see cref="Tr"/> does it.
/// </summary>
public static partial class Localizer
{
    public static void Apply(ILogical root)
    {
        if (!L.IsPortuguese)
            return;
        if (root is Control control)
            Translate(control);
        foreach (var child in root.LogicalChildren.ToList())
            Apply(child);
    }

    private static void Translate(Control control)
    {
        switch (control)
        {
            case Window: Swap(control, Window.TitleProperty); break;
            case TextBlock { Inlines: null or { Count: 0 } }: Swap(control, TextBlock.TextProperty); break;
            case TextBox: Swap(control, TextBox.WatermarkProperty); break;
            case Block:
                Swap(control, Block.TitleProperty);
                Swap(control, Block.DescriptionProperty);
                break;
        }
        if (control is ContentControl)
            Swap(control, ContentControl.ContentProperty);
        Swap(control, ToolTip.TipProperty);
        Swap(control, AutomationProperties.NameProperty);
    }

    private static void Swap(Control control, AvaloniaProperty property)
    {
        if (control.GetValue(property) is not string { Length: > 1 } text)
            return;
        // As XAML reads it, a text split over lines has its breaks and indents folded into one space.
        if ((L.Find(text) ?? L.Find(Spaces().Replace(text, " ").Trim())) is { } translated)
            control.SetCurrentValue(property, translated);
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

/// <summary>A translated text inside a template, which <see cref="Localizer.Apply"/> can't reach: {ui:Tr 'Delete'}.</summary>
public sealed class Tr(string text)
{
    public string ProvideValue(IServiceProvider services) => L.T(text);
}
