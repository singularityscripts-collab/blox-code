using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;

namespace BloxCode.UI;

/// <summary>A day of the chart: the whole column answers the pointer and the arrow keys, and says what it is worth to who can't see it.</summary>
public sealed class DayColumn : Border
{
    /// <param name="tip">The day in short, for the eyes.</param>
    /// <param name="said">The same in whole words, for a screen reader.</param>
    public DayColumn(string tip, string said)
    {
        Background = Brushes.Transparent;   // A day of ten minutes is a very low bar.
        Focusable = true;
        ToolTip = tip;   // Windows shows it for the keyboard too.
        AutomationProperties.SetName(this, said);
        SetResourceReference(FocusVisualStyleProperty, "Focus.Ring");
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(DayColumn owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;
        protected override string GetClassNameCore() => nameof(DayColumn);
    }
}
