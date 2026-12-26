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

        var parts = new PartsLine();
        void Add(string drawing, string title, string about)
        {
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap }.Styled("Text.H2"));
            var under = new TextBlock { Text = about }.Styled("Text.Muted");
            under.SetResourceReference(TextBlock.ForegroundProperty, "Brush.TextSecondary");
            text.Children.Add(under);
            var picture = new Picture { Kind = drawing, Size = 54, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(picture, Dock.Left);
            var part = new DockPanel { Children = { picture, text } };
            parts.Children.Add(part);
        }
        Add("cpu", cpu, L.F($"Processor, {pc.Threads} threads"));
        Add("ram", memory, L.T("Memory"));
        Add("gpu", card ?? L.T("Not recognised"), L.T("Graphics card"));

        var strip = new StyleBox { Child = parts, Padding = new Thickness(24, 8, 24, 8), MinHeight = 78 };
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

    /// <summary>The parts at their own width, with the same space between each two. A long name takes two lines before the parts touch.</summary>
    private sealed class PartsLine : Panel
    {
        private const double Closest = 16;

        protected override Size MeasureOverride(Size available)
        {
            var parts = InternalChildren.Cast<UIElement>().ToList();
            foreach (var part in parts)
                part.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var widths = parts.Select(p => p.DesiredSize.Width).ToList();
            double room = available.Width - Closest * (parts.Count - 1);
            // The widest gives way first, down to the next one, and so on.
            while (widths.Sum() - room is > 0.5 and var over && widths.Max() is > 60 and var widest)
            {
                double next = widths.Where(w => w < widest - 0.5).DefaultIfEmpty(0).Max();
                int many = widths.Count(w => w >= widest - 0.5);
                double less = Math.Min(widest - next, over / many);
                widths = widths.Select(w => w >= widest - 0.5 ? widest - less : w).ToList();
            }
            for (int i = 0; i < parts.Count; i++)
                parts[i].Measure(new Size(Math.Ceiling(widths[i]), double.PositiveInfinity));
            return new Size(double.IsInfinity(available.Width) ? widths.Sum() + Closest * (parts.Count - 1) : available.Width, parts.Max(p => p.DesiredSize.Height));
        }

        protected override Size ArrangeOverride(Size size)
        {
            var parts = InternalChildren.Cast<UIElement>().ToList();
            double gap = Math.Max(0, size.Width - parts.Sum(p => p.DesiredSize.Width)) / Math.Max(1, parts.Count - 1), x = 0;
            foreach (var part in parts)
            {
                part.Arrange(new Rect(x, 0, part.DesiredSize.Width, size.Height));
                x += part.DesiredSize.Width + gap;
            }
            return size;
        }
    }
}
