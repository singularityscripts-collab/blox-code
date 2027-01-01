using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BloxCode.Core;

namespace BloxCode.Linux.UI.Pages;

/// <summary>
/// Home on New Year's Eve: the countdown in the sky, what Bit says, and everything there is to find. What happens in the
/// sky is <see cref="NewYearSky"/>'s; here it gets its place, the keys and Bit.
/// </summary>
public partial class HomeFase
{
    private readonly SecretWords _words = new();
    private readonly DispatcherTimer _quiet = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(1050) };
    private Window? _listening;

    private void StartNewYear()
    {
        if (!ThemeManager.IsNewYear)
            return;
        Fireworks.IsVisible = true;
        Fireworks.IsHitTestVisible = true;
        Fireworks.Sky.Home = true;
        Fireworks.Sky.Said += Say;
        Fireworks.Sky.Turned += RefreshClock;
        Fireworks.Sky.Turned += Hop;
        Fireworks.GrandChanged += grand =>
        {
            // Over the games and the sign, which still take the clicks.
            Fireworks.ZIndex = grand ? 1 : 0;
            Fireworks.IsHitTestVisible = !grand;
            Isles.Opacity = grand ? .25 : 1;
        };
        Bit.IsHitTestVisible = true;
        Bit.Cursor = new Cursor(StandardCursorType.Hand);
        Bit.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(Bit).Properties.IsLeftButtonPressed)
                return;
            e.Handled = true;
            Hop();
            Fireworks.Sky.Jump(Canvas.GetLeft(Bit) + 8 * Bit.Unit);
            Fireworks.Refresh();
        };
        if (NewYear.AwaitsFirstGame(NewYear.Now(), GameHistory.Load()))
            PlayNote.Text = L.F($"your first game of {NewYear.Now().Year}");

        _ = new Beat(this, 1000, RefreshClock, () => { }) { Wanted = true };
        _quiet.Tick += (_, _) => Hush();
        _settle.Tick += (_, _) => Settle();
        Loaded += (_, _) =>
        {
            RefreshClock();
            _listening = TopLevel.GetTopLevel(this) as Window;
            if (_listening is null)
                return;
            _listening.AddHandler(KeyDownEvent, OnSecretKey, RoutingStrategies.Tunnel);
            _listening.Activated += OnBack;
        };
        Unloaded += (_, _) =>
        {
            Hush();
            Settle();
            if (_listening is null)
                return;
            _listening.RemoveHandler(KeyDownEvent, OnSecretKey);
            _listening.Activated -= OnBack;
            _listening = null;
        };
    }

    /// <summary>The clock stood still while the window wasn't the one in use.</summary>
    private void OnBack(object? sender, EventArgs e) => RefreshClock();

    private void RefreshClock()
    {
        string? text = NewYear.Headline(NewYear.Now());
        Headline.Text = text ?? "";
        Headline.IsVisible = text is not null;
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
        Bit.IsAnimated = PlayButton.IsPointerOver && Store.Settings.AnimateMascot;
    }

    /// <summary>A balloon over Bit, for a few seconds.</summary>
    private void Say(string text)
    {
        BalloonText.Text = text;
        Balloon.IsVisible = true;
        Balloon.UpdateLayout();   // Its height says where it goes.
        PlaceBalloon();
        _quiet.Stop();
        _quiet.Start();
    }

    private void Hush()
    {
        _quiet.Stop();
        Balloon.IsVisible = false;
    }

    private void PlaceBalloon()
    {
        // His antenna is three cells under the top of what he is drawn in, and the hat goes a little over it.
        if (Balloon.IsVisible)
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
    private void OnSecretKey(object? sender, KeyEventArgs e)
    {
        if ((e.KeyModifiers & ~KeyModifiers.Shift) != 0)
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
        var found = _words.Type(key, NewYear.Now(), inBox: e.Source is TextBox || _listening?.FocusManager?.GetFocusedElement() is TextBox);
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
