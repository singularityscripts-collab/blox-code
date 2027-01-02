using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace BloxCode.UI;

/// <summary>For who goes by keyboard, or hears the screen instead of seeing it.</summary>
public static class Access
{
    /// <summary>Has a screen reader, if one is on, say what this text says now: words away from where the keyboard is aren't read by themselves.</summary>
    public static void Announce(this TextBlock text)
    {
        if (text.Text.Length == 0 || !AutomationPeer.ListenerExists(AutomationEvents.LiveRegionChanged))
            return;
        AutomationProperties.SetLiveSetting(text, AutomationLiveSetting.Polite);
        // Once it is laid out: a text that was hidden isn't there to be read yet.
        text.Dispatcher.InvokeAsync(() => UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged),
            DispatcherPriority.Loaded);
    }

    /// <summary>The controls of this kind inside an element, in the order they come.</summary>
    public static IEnumerable<T> Inside<T>(DependencyObject element) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
        {
            var child = VisualTreeHelper.GetChild(element, i);
            if (child is T match)
                yield return match;
            foreach (var deeper in Inside<T>(child))
                yield return deeper;
        }
    }

    /// <summary>
    /// Disabled until disposed, while what it started is going on. Disabling the button the keyboard is on sends the keyboard
    /// to the top of the window, so it comes back here at the end, unless it was taken somewhere else meanwhile.
    /// </summary>
    public static IDisposable Busy(this Control control) => new Working(control);

    private sealed class Working : IDisposable
    {
        private readonly Control _control;
        private readonly bool _had;

        public Working(Control control)
        {
            (_control, _had) = (control, control.IsKeyboardFocusWithin);
            control.IsEnabled = false;
        }

        public void Dispose()
        {
            _control.IsEnabled = true;
            if (_had && _control.IsVisible && Keyboard.FocusedElement is null or Window)
                _control.Focus();
        }
    }
}

/// <summary>
/// For a part of a page whose controls are made again after each change: the one the keyboard was on is gone with the
/// others, and the next Tab would start from the top of the window. This puts it on the one that took its place.
/// </summary>
public sealed class KeyboardPlace(FrameworkElement part)
{
    private sealed record Spot(Type Kind, string Name, int Nth, int Index);

    // Its control came back disabled (a download is going on): it returns there the next time.
    private Spot? _waiting;

    public void Keep(Action remake)
    {
        var spot = part.IsKeyboardFocusWithin && Keyboard.FocusedElement is Control on ? SpotOf(on)
            : Keyboard.FocusedElement is null or Window ? _waiting : null;
        _waiting = null;
        remake();
        if (spot is null)
            return;
        part.UpdateLayout();   // Until then the new controls aren't in their rows.
        var all = Controls();
        var same = all.Where(c => c.GetType() == spot.Kind && NameOf(c) == spot.Name).ToList();
        if (same.Count == 0)   // Gone, like a Reset that was used: the one before it is of the same row.
            all.Take(Math.Max(1, spot.Index)).LastOrDefault(c => c.IsEnabled)?.Focus();
        else if (same[Math.Min(spot.Nth, same.Count - 1)] is var control && !control.Focus() && !control.IsEnabled)
            _waiting = spot;
    }

    private Spot SpotOf(Control on)
    {
        var all = Controls();
        string name = NameOf(on);
        return new(on.GetType(), name, all.Where(c => c.GetType() == on.GetType() && NameOf(c) == name).TakeWhile(c => c != on).Count(), all.IndexOf(on));
    }

    private List<Control> Controls() => Access.Inside<Control>(part).Where(c => c.Focusable && c.IsTabStop && c.IsVisible).ToList();

    private static string NameOf(Control control) =>
        AutomationProperties.GetName(control) is { Length: > 0 } name ? name : (control as ContentControl)?.Content as string ?? "";
}
