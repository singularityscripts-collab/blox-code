using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace BloxCode.UI;

/// <summary>A few words in another colour inside a row's own texts: a warning before its title, a state after its description.</summary>
public static class RowTexts
{
    public static SettingRow Mark(this SettingRow row, string words, string brush)
    {
        Write(row, "Heading", () => row.Title, text => text.InsertBefore(text.FirstInline, Coloured(words, brush)));
        return row;
    }

    public static SettingRow Status(this SettingRow row, string words, string brush)
    {
        Write(row, "Under", () => row.Description, text =>
        {
            text.Add(new LineBreak());
            text.Add(Coloured(words, brush));
        });
        return row;
    }

    private static void Write(SettingRow row, string part, Func<string> text, Action<InlineCollection> add) =>
        row.Loaded += (_, _) =>
        {
            if (row.Template?.FindName(part, row) is not TextBlock block)
                return;
            block.Inlines.Clear();
            block.Inlines.Add(new Run(text()));
            add(block.Inlines);
        };

    private static Run Coloured(string words, string brush)
    {
        var run = new Run(words);
        run.SetResourceReference(TextElement.ForegroundProperty, brush);
        return run;
    }

    /// <summary>A path on one line: what doesn't fit goes from its middle, so the drive and the folder itself stay in sight.</summary>
    public static void ShowPath(TextBlock block, string path)
    {
        block.ToolTip = path;
        block.TextWrapping = TextWrapping.NoWrap;
        void Fit(FrameworkElement host)
        {
            var one = new FormattedText("0", System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(block.FontFamily, block.FontStyle, block.FontWeight, block.FontStretch), block.FontSize, Brushes.Black, 1);
            int room = Math.Max(12, (int)(host.ActualWidth / Math.Ceiling(one.Width)));
            block.Text = path.Length <= room ? path : string.Concat(path.AsSpan(0, (room - 1) / 2), "…", path.AsSpan(path.Length - (room - 1 - (room - 1) / 2)));
        }
        block.Text = path;
        block.Loaded += (_, _) =>
        {
            if (block.Parent is not FrameworkElement host || block.Tag is not null)
                return;
            block.Tag = host;
            host.SizeChanged += (_, e) => { if (e.WidthChanged) Fit(host); };
            Fit(host);
        };
    }
}
