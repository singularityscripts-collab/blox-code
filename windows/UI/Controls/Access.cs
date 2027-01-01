using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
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
