using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>
/// A shell command the user runs themselves, with a copy button. Blox Code never runs sudo: when
/// something needs it (installing Flatpak), it shows the right command for the distro instead.
/// </summary>
public static class CommandRow
{
    public static Control Create(string command)
    {
        var copy = new Button { Content = L.T("Copy"), Theme = Res.Theme("Button.Ghost"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        copy.Click += async (_, _) =>
            copy.Content = await Shell.CopyAsync(TopLevel.GetTopLevel(copy) as Window, command) ? L.T("Copied") : L.T("Copy failed");

        var text = new SelectableTextBlock
        {
            Text = command,
            FontFamily = Res.Mono,
            FontSize = 12.5,
            FontWeight = FontWeight.Normal,
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        Res.BindBrush(text, TextBlock.ForegroundProperty, "Brush.Text");

        DockPanel.SetDock(copy, Dock.Right);
        var box = new StyleBox { Padding = new Thickness(12, 4, 4, 4), Margin = new Thickness(0, 8, 0, 0), Child = new DockPanel { Children = { copy, text } } };
        box[!StyleBox.BackgroundProperty] = box.GetResourceObservable("Brush.SurfaceAlt").ToBinding();
        return box;
    }
}
