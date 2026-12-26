using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>The strip across the top of a dialog: the app's name, the close button, and somewhere to drag the window by.</summary>
[TemplatePart(Name = "PART_Close", Type = typeof(Button))]
public sealed class DialogBar : Control
{
    /// <summary>The close button was pressed. Without a handler, the window closes (which answers a dialog with no).</summary>
    public event RoutedEventHandler? CloseClick;

    public DialogBar() => Focusable = false;

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_Close") is not Button close)
            return;
        AutomationProperties.SetName(close, L.T("Close"));
        close.Click += (_, e) =>
        {
            if (CloseClick is { } handler)
                handler(this, e);
            else
                Window.GetWindow(this)?.Close();
        };
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (e.ButtonState == MouseButtonState.Pressed)
            Window.GetWindow(this)?.DragMove();
    }
}
