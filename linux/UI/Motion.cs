using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>
/// The interface's entrance animations: a page's top-level blocks rise into place, one a little after
/// another. Nothing fades in: hiding a page to show it again is an empty sheet for a moment, a flash. Off when the user turned animations off in Appearance.
/// </summary>
public static class Motion
{
    private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(220);

    public static bool Enabled => Store.Settings.Animations;

    /// <summary>Animates a page that was just put on screen.</summary>
    public static void EnterPage(Control page)
    {
        if (!Enabled)
            return;

        var moving = Blocks(page) is { } blocks
            ? blocks.Children.Take(8).Select((c, i) => (Control: c, Distance: 8 + 3 * i)).ToList()
            : new List<(Control Control, int Distance)> { (page, 8) };

        // Controls with transitions or transforms of their own are left alone.
        moving.RemoveAll(m => m.Control.Transitions is { Count: > 0 } || m.Control.RenderTransform is not null);

        foreach (var (control, distance) in moving)
            control.RenderTransform = TransformOperations.Parse($"translateY({distance}px)");

        // Once on screen, give them transitions and let them move to where they belong.
        Dispatcher.UIThread.Post(() =>
        {
            foreach (var (control, _) in moving)
            {
                control.Transitions = new Transitions
                {
                    new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = Duration, Easing = new CubicEaseOut() },
                };
                control.RenderTransform = TransformOperations.Parse("translateY(0px)");
            }

            // Then hand the controls back untouched, so later changes don't animate by surprise.
            DispatcherTimer.RunOnce(() =>
            {
                foreach (var (control, _) in moving)
                {
                    control.Transitions = null;
                    control.RenderTransform = null;
                }
            }, TimeSpan.FromMilliseconds(400));
        }, DispatcherPriority.Loaded);
    }

    /// <summary>The panel holding a page's sections: the first panel inside its scroll viewer.</summary>
    private static Panel? Blocks(Control page)
    {
        object? content = page is UserControl { Content: ScrollViewer scroll } ? scroll.Content : (page as UserControl)?.Content;
        for (int depth = 0; depth < 3 && content is not null; depth++)
        {
            if (content is Panel { Children.Count: > 1 } panel and not Grid)
                return panel;
            content = content switch
            {
                Grid grid => grid.Children.OfType<StackPanel>().FirstOrDefault(p => p.Children.Count > 1),
                Decorator decorator => decorator.Child,
                _ => null,
            };
        }
        return content as Panel;
    }
}
