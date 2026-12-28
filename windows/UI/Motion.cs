using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>
/// The interface's entrance animations: a page's top-level blocks rise into place, one a little after
/// another. Nothing fades in: hiding a page to show it again is an empty white sheet for a moment, a flash. Off when the user turned animations off in Appearance, or Windows' own
/// "Animation effects" setting is off.
/// </summary>
public static class Motion
{
    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    public static bool Enabled => Store.Settings.Animations && SystemParameters.ClientAreaAnimation;

    /// <summary>Animates a page that was just put on screen.</summary>
    public static void EnterPage(FrameworkElement page)
    {
        if (!Enabled)
            return;
        if (Blocks(page) is { } blocks)
        {
            int i = 0;
            foreach (var block in blocks.Children.OfType<FrameworkElement>().Take(8))
                Rise(block, distance: 8 + 3 * i++);
        }
        else
            Rise(page, distance: 8);
    }

    /// <summary>The panel holding a page's cards: the first panel inside its scroll viewer.</summary>
    private static Panel? Blocks(FrameworkElement page)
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

    /// <summary>Slides one element up into its place.</summary>
    private static void Rise(FrameworkElement element, double distance)
    {
        // Only elements without a transform of their own.
        if (element.RenderTransform is not null && element.RenderTransform != Transform.Identity)
            return;
        var shift = new TranslateTransform();
        element.RenderTransform = shift;
        var slide = new DoubleAnimation(distance, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = Ease };
        slide.Completed += (_, _) => element.RenderTransform = Transform.Identity;
        shift.BeginAnimation(TranslateTransform.YProperty, slide);
    }
}
