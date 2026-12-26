using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Markup;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>
/// Puts the texts written in the XAML into the interface's language: called right after
/// InitializeComponent, it walks the window or page and swaps each English text for its translation.
/// Texts with a binding are left alone, and Tag only counts on a TextBox, where it is the hint.
/// </summary>
public static partial class Localizer
{
    public static void Apply(DependencyObject root)
    {
        if (!L.IsPortuguese)
            return;
        Translate(root);
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>().ToList())
            Apply(child);
    }

    private static void Translate(DependencyObject element)
    {
        switch (element)
        {
            case Window: Swap(element, Window.TitleProperty); break;
            // Its only Run is the Text itself; with more pieces, each Run is translated on its own.
            case TextBlock { Inlines.Count: <= 1 } block when block.Inlines.FirstInline is null or Run: Swap(element, TextBlock.TextProperty); break;
            case Run { Parent: not TextBlock { Inlines.Count: 1 } }: Swap(element, Run.TextProperty); break;
            case TextBox: Swap(element, FrameworkElement.TagProperty); break;
            case Block:
                Swap(element, Block.TitleProperty);
                Swap(element, Block.DescriptionProperty);
                break;
            case HeaderedContentControl: Swap(element, HeaderedContentControl.HeaderProperty); break;
            case HeaderedItemsControl: Swap(element, HeaderedItemsControl.HeaderProperty); break;
        }
        if (element is ContentControl)
            Swap(element, ContentControl.ContentProperty);
        if (element is FrameworkElement)
        {
            Swap(element, FrameworkElement.ToolTipProperty);
            Swap(element, AutomationProperties.NameProperty);
        }
    }

    private static void Swap(DependencyObject element, DependencyProperty property)
    {
        if (element.GetValue(property) is not string { Length: > 1 } text || BindingOperations.IsDataBound(element, property))
            return;
        // As XAML reads it, a text split over lines has its breaks and indents folded into one space.
        string key = Spaces().Replace(text, " ").Trim();
        if (key.Length == 0 || (L.Find(text) ?? L.Find(key)) is not { } translated)
            return;
        element.SetCurrentValue(property, L.Find(text) is not null ? translated
            : (char.IsWhiteSpace(text[0]) ? " " : "") + translated + (char.IsWhiteSpace(text[^1]) ? " " : ""));
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
}

/// <summary>A translated text inside a DataTemplate, which <see cref="Localizer.Apply"/> can't reach.</summary>
public sealed class Tr : MarkupExtension
{
    public string Text { get; set; } = "";

    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(Text);
}
