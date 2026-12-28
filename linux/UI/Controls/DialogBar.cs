using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Metadata;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>The strip across the top of a dialog: the app's name, the close button, and somewhere to drag the window by.</summary>
[TemplatePart("PART_Close", typeof(Button))]
public sealed class DialogBar : TemplatedControl
{
    /// <summary>The close button was pressed. Without a handler, the window closes (which answers a dialog with no).</summary>
    public event EventHandler<RoutedEventArgs>? CloseClick;

    private bool _drags;

    public DialogBar() => Focusable = false;

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        if (e.NameScope.Find<Button>("PART_Close") is not { } close)
            return;
        AutomationProperties.SetName(close, L.T("Close"));
        close.Click += (_, args) =>
        {
            if (CloseClick is { } handler)
                handler(this, args);
            else
                (TopLevel.GetTopLevel(this) as Window)?.Close();
        };
        if (!_drags && TopLevel.GetTopLevel(this) is Window window)
        {
            _drags = true;
            Chrome.MakeDragArea(window, this, maximizeOnDoubleClick: false);
        }
    }
}
