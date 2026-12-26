using System.Windows;
using System.Windows.Controls;
using BloxCode.Core;

namespace BloxCode.UI;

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

    private IEnumerable<RadioButton> Find(DependencyObject root)
    {
        if (ReferenceEquals(root, PageHost))
            yield break;
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is RadioButton { GroupName: "Nav" } tab)
                yield return tab;
            else
                foreach (var inner in Find(child))
                    yield return inner;
        }
    }

    /// <summary>Roblox's state in a sentence or two, and what else there is to say about it (its version) for the tooltip.</summary>
    public abstract void SetStatus(string text, string? details);

    /// <summary>Puts a page on screen.</summary>
    public virtual void Show(UserControl page)
    {
        ShowBand(null);   // The page brings its own when it has one.
        PageHost.Content = page;
    }

    /// <summary>The open page's heading, for a style that shows it in the frame. Null while a page without one is open.</summary>
    public virtual void ShowBand(PageBand? band) { }

    /// <summary>The window was maximised or restored.</summary>
    public abstract void SetMaximized(bool maximized);

    public void RefreshMascot() => Mascot.IsAnimated = Store.Settings.AnimateMascot;

    /// <summary>The first sentence, for a narrow window.</summary>
    protected static string Short(string text) => text.IndexOf(". ", StringComparison.Ordinal) is >= 0 and var end ? text[..(end + 1)] : text;

    protected void OnNavigate(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string page })
            _window.Open(page);
    }

    protected void OnStudio(object sender, RoutedEventArgs e) => _window.LaunchStudio();
    protected void OnReinstall(object sender, RoutedEventArgs e) => _window.ReinstallRoblox();
    protected void OnMinimize(object sender, RoutedEventArgs e) => _window.WindowState = WindowState.Minimized;
    protected void OnMaximize(object sender, RoutedEventArgs e) =>
        _window.WindowState = _window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    protected void OnClose(object sender, RoutedEventArgs e) => _window.Close();
}
