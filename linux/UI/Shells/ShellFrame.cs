using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>
/// What goes around the pages in <see cref="MainWindow"/>: the window's frame, the menu and the status.
/// Each style has its own (<see cref="ManualShell"/>, <see cref="FaseShell"/>); the window makes one when
/// it is built and only talks to it through this class.
/// </summary>
public abstract class ShellFrame : UserControl
{
    private readonly MainWindow _window;

    protected ShellFrame(MainWindow window)
    {
        _window = window;
        Focusable = false;
    }

    /// <summary>Where the open page goes.</summary>
    public abstract ContentControl PageHost { get; }

    /// <summary>Bit in the frame.</summary>
    protected abstract BitMascot Mascot { get; }

    /// <summary>The menu, in order: radio buttons whose Tag is the page's key.</summary>
    public IReadOnlyList<RadioButton> Tabs => _tabs ??= Find(this).ToList();
    private List<RadioButton>? _tabs;

    private IEnumerable<RadioButton> Find(ILogical root) =>
        ReferenceEquals(root, PageHost) ? Array.Empty<RadioButton>()
        : root.LogicalChildren.SelectMany(child => child is RadioButton { Tag: string } tab ? new[] { tab } : Find(child));

    /// <summary>How Blox Code is installed and where it runs, in a sentence or two, and its version.</summary>
    public abstract void SetStatus(string text, string version);

    /// <summary>Puts a page on screen.</summary>
    public virtual void Show(Control page)
    {
        ShowBand(null);   // The page brings its own when it has one.
        PageHost.Content = page;
    }

    /// <summary>The open page's heading, for a style that shows it in the frame. Null while a page without one is open.</summary>
    public virtual void ShowBand(PageBand? band) { }

    /// <summary>The window was maximised or restored.</summary>
    public abstract void SetMaximized(bool maximized);

    protected static void SetMaximized(Button button, IconView icon, bool maximized)
    {
        icon.Data = Res.Get<Avalonia.Media.Geometry>(maximized ? "Icon.Restore" : "Icon.Maximize");
        ToolTip.SetTip(button, maximized ? L.T("Restore") : L.T("Maximize"));
    }

    public void RefreshMascot() => Mascot.IsAnimated = Store.Settings.AnimateMascot;

    /// <summary>The first sentence, for a narrow window.</summary>
    protected static string Short(string text) => text.IndexOf(". ", StringComparison.Ordinal) is >= 0 and var end ? text[..(end + 1)] : text;

    protected void OnNavigate(object? sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { IsChecked: true, Tag: string page })
            _window.Open(page);
    }

    protected void OnMinimize(object? sender, RoutedEventArgs e) => _window.WindowState = WindowState.Minimized;
    protected void OnMaximize(object? sender, RoutedEventArgs e) =>
        _window.WindowState = _window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    protected void OnClose(object? sender, RoutedEventArgs e) => _window.Close();
}
