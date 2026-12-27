using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace BloxCode.Linux.UI;

/// <summary>A few words in another colour inside a row's own texts: a state after its description. And a path on one line.</summary>
public static class RowTexts
{
    public static SettingRow Status(this SettingRow row, string words, string brush)
    {
        row.TemplateApplied += (_, e) =>
        {
            if (e.NameScope.Find<TextBlock>("Under") is not { } block)
                return;
            var coloured = new Run(words);
            coloured[!TextElement.ForegroundProperty] = block.GetResourceObservable(brush).ToBinding();
            block.Text = null;
            block.Inlines = new InlineCollection { new Run(row.Description), new LineBreak(), coloured };
        };
        return row;
    }

    /// <summary>A path on one line: what doesn't fit goes from its middle, so its start and the folder itself stay in sight.</summary>
    public static void ShowPath(TextBlock block, string path)
    {
        ToolTip.SetTip(block, path);
        block.TextWrapping = TextWrapping.NoWrap;
        block.Text = path;
        void Fit(Control host)
        {
            var one = new FormattedText("0", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(block.FontFamily, block.FontStyle, block.FontWeight), block.FontSize, Brushes.Black);
            int room = Math.Max(12, (int)(host.Bounds.Width / Math.Ceiling(one.Width)));
            block.Text = path.Length <= room ? path : string.Concat(path.AsSpan(0, (room - 1) / 2), "…", path.AsSpan(path.Length - (room - 1 - (room - 1) / 2)));
        }
        block.Loaded += (_, _) =>
        {
            if (block.Parent is not Control host || block.Tag is not null)
                return;
            block.Tag = host;
            host.SizeChanged += (_, e) => { if (e.WidthChanged) Fit(host); };
            Fit(host);
        };
    }
}
