using System.Windows;
using System.Windows.Controls;
using BloxCode.Core;
using BloxCode.UI.Pages;

namespace BloxCode.UI;

/// <summary>
/// What this PC is made of, at the top of the Optimize page: the manual's list of parts with their
/// drawings, or the processor's name over a line with the rest in the level.
/// </summary>
public sealed partial class PartsStrip : Decorator
{
    public PartsStrip()
    {
        var pc = PcProfile.Current;
        string cpu = PcInspector.ProcessorName is { Length: > 0 } name ? name : L.T("This PC");
        string memory = L.F($"{Math.Round(pc.RamBytes / (double)(1L << 30))} GB");
        string? card = pc.Gpu is { } gpu ? Plain(gpu.Describe()) : null;

        if (ThemeManager.Style == AppStyle.Fase)
        {
            var lines = new StackPanel();
            lines.Children.Add(new TextBlock { Text = cpu, FontSize = 28, Margin = new Thickness(), TextWrapping = TextWrapping.Wrap }.Styled("Text.Group"));
            lines.Children.Add(new TextBlock { Text = L.F($"{pc.Threads} threads, {memory} of memory, {card ?? L.T("graphics card not recognised")}") }.Styled("Text.Muted"));
            Child = lines;
            return;
        }

        var parts = new Grid();
        void Add(string drawing, string title, string about)
        {
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap }.Styled("Text.H2"));
            var under = new TextBlock { Text = about }.Styled("Text.Muted");
            under.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextSecondary");
            text.Children.Add(under);
            var picture = new Picture { Kind = drawing, Size = 54, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(picture, Dock.Left);
            var part = new DockPanel { Children = { picture, text }, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(3, 0, 3, 0) };
            Grid.SetColumn(part, parts.ColumnDefinitions.Count);
            parts.ColumnDefinitions.Add(new ColumnDefinition { Width = drawing == "ram" ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
            parts.Children.Add(part);
        }
        Add("cpu", cpu, L.F($"Processor, {pc.Threads} threads"));
        Add("ram", memory, L.T("Memory"));
        Add("gpu", card ?? L.T("Not recognised"), L.T("Graphics card"));

        var strip = new StyleBox { Child = parts, Padding = new Thickness(12, 8, 12, 8), MinHeight = 78 };
        strip.SetResourceReference(StyleBox.BackgroundProperty, "Brush.AccentSoft");
        Child = strip;
    }

    /// <summary>The drawing beside a row, every one as wide as the next so the texts line up; null when there is none.</summary>
    public static UIElement? RowPicture(string name) => Picture.Draw(name, name switch { "ram" => 26, "gpu" => 27, "cpu" => 32, "disk" => 35, _ => 38 }) is { } picture
        ? new Decorator { Width = 40, Child = picture }
        : null;

    /// <summary>A part's name as people say it, without the trademark signs its driver puts in it.</summary>
    public static string Plain(string name) => Signs().Replace(name, "").Trim();

    [System.Text.RegularExpressions.GeneratedRegex(@"\((R|TM|C)\)|[®™]", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex Signs();
}
