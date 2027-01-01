using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using BloxCode.Core;

namespace BloxCode.UI.Pages;

/// <summary>
/// Home on New Year's Eve: the countdown in the sky, what Bit says, and everything there is to find. What happens in the
/// sky is <see cref="NewYearSky"/>'s; here it gets its place, the keys and Bit.
/// </summary>
public partial class HomeFase
{
    private readonly SecretWords _words = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _quiet = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(1050) };
    private Window? _listening;

    private void StartNewYear()
    {
        if (!ThemeManager.IsNewYear)
            return;
        Fireworks.Visibility = Visibility.Visible;
        Fireworks.IsHitTestVisible = true;
        Fireworks.Sky.Home = true;
        Fireworks.Sky.Said += Say;
        Fireworks.Sky.Turned += RefreshClock;
        Fireworks.Sky.Turned += Hop;
        Fireworks.GrandChanged += grand =>
        {
            // Over the games and the sign, which still take the clicks.
            Panel.SetZIndex(Fireworks, grand ? 1 : 0);
            Fireworks.IsHitTestVisible = !grand;
            Isles.Opacity = grand ? .25 : 1;
        };
        Bit.IsHitTestVisible = true;
        Bit.Cursor = Cursors.Hand;
        Bit.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            Hop();
            Fireworks.Sky.Jump(Canvas.GetLeft(Bit) + 8 * Bit.Unit);
            Fireworks.Refresh();
        };
        // With nothing remembered, every game of January would be the first.
        if (Store.Settings.RememberGames && NewYear.AwaitsFirstGame(NewYear.Now(), GameHistory.Load()))
            PlayNote.Text = L.F($"your first game of {NewYear.Now().Year}");

        _clock.Tick += (_, _) => RefreshClock();
        _quiet.Tick += (_, _) => Hush();
        _settle.Tick += (_, _) => Settle();
        Loaded += (_, _) =>
        {
            RefreshClock();
            _clock.Start();
            _listening = Window.GetWindow(this);
            if (_listening is not null)
                _listening.PreviewKeyDown += OnSecretKey;
        };
        Unloaded += (_, _) =>
        {
            _clock.Stop();
            Hush();
            Settle();
            if (_listening is not null)
                _listening.PreviewKeyDown -= OnSecretKey;
            _listening = null;
        };
    }

    private void RefreshClock()
    {
        string? text = NewYear.Headline(NewYear.Now());
        Headline.Text = text ?? "";
        Headline.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Hop()
    {
        if (!Store.Settings.AnimateMascot)
            return;
        Bit.IsAnimated = true;
        Bit.Celebrate();
        _settle.Stop();
        _settle.Start();
    }

    private void Settle()
    {
        _settle.Stop();
        Bit.IsAnimated = PlayButton.IsMouseOver && Store.Settings.AnimateMascot;
    }

    /// <summary>A balloon over Bit, for a few seconds.</summary>
    private void Say(string text)
    {
        BalloonText.Text = text;
        Balloon.Visibility = Visibility.Visible;
        PlaceBalloon();
        _quiet.Stop();
        _quiet.Start();
        (UIElementAutomationPeer.FromElement(BalloonText) ?? UIElementAutomationPeer.CreatePeerForElement(BalloonText))?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void Hush()
    {
        _quiet.Stop();
        Balloon.Visibility = Visibility.Collapsed;
    }

    private void PlaceBalloon()
    {
        if (Balloon.Visibility != Visibility.Visible)
            return;
        Balloon.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        // His antenna is three cells under the top of what he is drawn in, and the hat goes a little over it.
        Put(Balloon, Canvas.GetLeft(Bit), Step(Math.Max(4, Canvas.GetTop(Bit) + Bit.Unit - Balloon.DesiredSize.Height - 4)));
    }

    private void FitNewYear(double ground)
    {
        if (!ThemeManager.IsNewYear)
            return;
        (Fireworks.Sky.Ground, Fireworks.Sky.MoonX, Fireworks.Sky.MoonY) = (ground, Scene.Sun, Math.Min(68, ground / 4));
        Fireworks.Refresh();
        PlaceBalloon();
    }

    /// <summary>The words that do something, typed anywhere but in a box, and the code of the arrows, from anywhere.</summary>
    private void OnSecretKey(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ~ModifierKeys.Shift) != 0 || e.IsRepeat)
            return;
        char key = e.Key switch
        {
            >= Key.A and <= Key.Z => (char)('a' + (e.Key - Key.A)),
            >= Key.D0 and <= Key.D9 => (char)('0' + (e.Key - Key.D0)),
            >= Key.NumPad0 and <= Key.NumPad9 => (char)('0' + (e.Key - Key.NumPad0)),
            Key.Up => SecretWords.Up,
            Key.Down => SecretWords.Down,
            Key.Left => SecretWords.Left,
            Key.Right => SecretWords.Right,
            _ => '\0',
        };
        if (key == '\0')
            return;
        int year = NewYear.Year(NewYear.Now());
        var found = _words.Type(key, NewYear.Now(), inBox: Keyboard.FocusedElement is TextBox);
        e.Handled = _words.IsInCode;
        switch (found)
        {
            case Secret.Fireworks or Secret.Year when !Fireworks.Sky.Grand:
                Say(L.F($"Happy {year}!"));
                Hop();
                Fireworks.Sky.Celebrate(year);
                break;
            case Secret.LastYear:
                Say(L.F($"{year - 1} has had its turn. Eyes on {year}!"));
                break;
            case Secret.Midnight when !Fireworks.Sky.Grand:
                Say(L.T("Count with me…"));
                Fireworks.Sky.Rehearse();
                break;
            case Secret.Gold:
                ThemeManager.Gild();
                Say(L.T("A golden Bit, for a golden year!"));
                Hop();
                break;
        }
        Fireworks.Refresh();
    }
}
