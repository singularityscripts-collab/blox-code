using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace BloxCode.Linux.UI;

/// <summary>A day of the chart. How long was played shows under the pointer, and from the keyboard: Tab comes to the chart, the arrows go from day to day.</summary>
public sealed class DayColumn : Border
{
    public DayColumn(string says)
    {
        Background = Brushes.Transparent;
        Focusable = true;
        FocusAdorner = Res.Get<ITemplate<Control>>("Focus.Ring");
        ToolTip.SetTip(this, says);
        AutomationProperties.SetName(this, says);
    }

    protected override void OnGotFocus(GotFocusEventArgs e)
    {
        base.OnGotFocus(e);
        if (e.NavigationMethod is NavigationMethod.Tab or NavigationMethod.Directional)
            ToolTip.SetIsOpen(this, true);
    }

    protected override void OnLostFocus(Avalonia.Interactivity.RoutedEventArgs e)
    {
        base.OnLostFocus(e);
        ToolTip.SetIsOpen(this, false);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key is not (Key.Left or Key.Right or Key.Home or Key.End) || Parent is not Panel chart)
            return;
        var days = chart.Children.OfType<DayColumn>().ToList();
        int to = e.Key switch { Key.Left => days.IndexOf(this) - 1, Key.Right => days.IndexOf(this) + 1, Key.Home => 0, _ => days.Count - 1 };
        if (to >= 0 && to < days.Count)
            days[to].Focus(NavigationMethod.Directional);
        e.Handled = true;
    }

    /// <summary>A plain Border isn't told to screen readers.</summary>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(DayColumn day) : ControlAutomationPeer(day)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }
}
