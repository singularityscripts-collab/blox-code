using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using BloxCode.Core;

namespace BloxCode.UI;

public partial class MessageDialog : Window
{
    private MessageDialog(Window? owner, string title, string message, string primary, string? secondary, bool danger)
    {
        InitializeComponent();
        Localizer.Apply(this);
        ThemeManager.ApplyChrome(this);

        if (owner is { IsVisible: true })
        {
            Owner = owner;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }

        TitleText.Text = title;
        MessageText.Text = message;
        PrimaryButton.Content = primary;
        Mascot.Mood = danger ? MascotMood.Sad : MascotMood.Idle;
        if (danger)
        {
            PrimaryButton.SetResourceReference(StyleProperty, "Button.Danger");
            PrimaryButton.IsDefault = false;   // Enter must not be enough to lose something.
        }

        if (secondary is null)
        {
            SecondaryButton.Visibility = Visibility.Collapsed;
            PrimaryButton.IsCancel = true;   // Esc closes it too.
        }
        else
            SecondaryButton.Content = secondary;

        // What a screen reader says when the window opens; "Blox Code" alone wouldn't say what is being asked.
        AutomationProperties.SetName(this, $"{title}\n{message}");
        // The keyboard starts on the answer that Enter gives. On something that can't be undone, that is the way out.
        Loaded += (_, _) => (danger && secondary is not null ? SecondaryButton : PrimaryButton).Focus();
        PreviewKeyDown += OnKey;
    }

    /// <summary>A long text (release notes) scrolls with the keys too; the keyboard is on the buttons under it.</summary>
    private void OnKey(object sender, KeyEventArgs e)
    {
        if (MessageScroll.ScrollableHeight <= 0 || InputBox.IsVisible)
            return;
        switch (e.Key)
        {
            case Key.Down: MessageScroll.LineDown(); break;
            case Key.Up: MessageScroll.LineUp(); break;
            case Key.PageDown: MessageScroll.PageDown(); break;
            case Key.PageUp: MessageScroll.PageUp(); break;
            default: return;
        }
        e.Handled = true;
    }

    public static void Show(Window? owner, string title, string message) =>
        new MessageDialog(owner, title, message, "OK", null, false).ShowDialog();

    /// <summary>What changed in a version. The notes are compiled in from CHANGELOG.md, so this needs no website.</summary>
    public static void ShowNotes(Window? owner, Version version)
    {
        var notes = ReleaseNotes.For(version);
        Show(owner, L.F($"What's new in v{version}") + (notes is { Title.Length: > 0 } n ? $": {n.Title}" : ""), notes?.Body ?? L.T("This build has no notes."));
    }

    public static bool Ask(Window? owner, string title, string message, string yes, string no, bool danger = false) =>
        new MessageDialog(owner, title, message, yes, no, danger).ShowDialog() == true;

    /// <summary>The same question, answered with no by itself after some seconds: for changes that may leave the screen unreadable.</summary>
    public static bool AskBriefly(Window? owner, string title, string message, string yes, string no, int seconds)
    {
        var dialog = new MessageDialog(owner, title, message, yes, $"{no} ({seconds})", false);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) =>
        {
            dialog.SecondaryButton.Content = $"{no} ({--seconds})";
            if (seconds <= 0)
                dialog.DialogResult = false;
        };
        dialog.Loaded += (_, _) => timer.Start();
        dialog.Closed += (_, _) => timer.Stop();
        return dialog.ShowDialog() == true;
    }

    /// <summary>Asks for a short piece of text (a name); null when cancelled or left empty.</summary>
    public static string? Prompt(Window? owner, string title, string message, string initial, string yes)
    {
        var dialog = new MessageDialog(owner, title, message, yes, L.T("Cancel"), false);
        dialog.InputBox.Visibility = Visibility.Visible;
        dialog.InputBox.Text = initial;
        AutomationProperties.SetName(dialog.InputBox, title);
        // Nothing written would close it as if it had been cancelled.
        void Ready() => dialog.PrimaryButton.IsEnabled = dialog.InputBox.Text.Trim().Length > 0;
        dialog.InputBox.TextChanged += (_, _) => Ready();
        Ready();
        dialog.Loaded += (_, _) => { dialog.InputBox.Focus(); dialog.InputBox.SelectAll(); };
        return dialog.ShowDialog() == true && dialog.InputBox.Text.Trim() is { Length: > 0 } text ? text : null;
    }

    private void OnPrimary(object sender, RoutedEventArgs e) => DialogResult = true;
    private void OnSecondary(object sender, RoutedEventArgs e) => DialogResult = false;
}
