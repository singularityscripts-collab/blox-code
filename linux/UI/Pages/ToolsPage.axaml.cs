using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using BloxCode.Core;

namespace BloxCode.Linux.UI.Pages;

/// <summary>Small tools for while you play. What they do in the game itself is in SoberActivity.</summary>
public partial class ToolsPage : UserControl
{
    private readonly MainWindow _window;
    private readonly bool _ready;
    private readonly CancellationTokenSource _gone = new();
    private GameNote? _timerGame;

    public ToolsPage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);
        var data = Tools.Current;
        ExplainDrops.IsChecked = data.ExplainDrops;
        WarnFar.IsChecked = data.WarnFarServer;
        TimerSound.IsChecked = data.TimerSound;
        RefreshTimers();
        RefreshNotes();
        RefreshWatched();
        DetachedFromVisualTree += (_, _) => _gone.Cancel();
        // Back from a note: its first line is on the list.
        void Again(object? s, EventArgs e)
        {
            RefreshNotes();
            if (NextTimers() != _timersShown)
                RefreshTimers();
        }
        AttachedToVisualTree += (_, _) => _window.Activated += Again;
        DetachedFromVisualTree += (_, _) => _window.Activated -= Again;
        AttachedToVisualTree += async (_, _) => await CheckWatchedAsync(now: false);
        _ready = true;
    }

    private void Change(Action<ToolsData> change)
    {
        if (!Tools.Update(change))
            _ = MessageDialog.ShowAsync(_window, L.T("Couldn't save"), L.T("Another program is holding the file. Try again."));
    }

    private void OnToggle(object? sender, RoutedEventArgs e)
    {
        if (!_ready)
            return;
        Change(d => (d.ExplainDrops, d.WarnFarServer, d.TimerSound) = (ExplainDrops.IsChecked == true, WarnFar.IsChecked == true, TimerSound.IsChecked == true));
    }

    // ===== Is it the internet or is it Roblox? =====

    private async void OnCheck(object? sender, RoutedEventArgs e)
    {
        CheckButton.IsEnabled = false;
        CheckButton.Content = L.T("Testing…");
        try
        {
            var report = await ConnectionCheck.RunAsync(App.Http, _gone.Token);
            (CheckTitle.Text, CheckAdvice.Text) = report.Explain();
            CheckNumbers.Children.Clear();
            void Add(PingResult? ping, string label)
            {
                if (ping is { Answered: true })
                    CheckNumbers.Children.Add(Number(L.F($"{ping.Average:0} ms"), ping.Lost > 0 ? L.F($"{label}, {ping.Lost * 100:0}% lost") : label));
            }
            Add(report.Router, L.T("router"));
            Add(report.Internet, L.T("internet"));
            Add(report.Edge, report.Region is { } region ? L.F($"Roblox in {L.T(region.City)}") : "Roblox");
            CheckNumbers.IsVisible = CheckNumbers.Children.Count > 0;
            CheckResult.IsVisible = true;
            Motion.Slide(CheckResult, new Vector(0, 8));
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Logger.Error("ToolsPage::Check", ex);
            (CheckTitle.Text, CheckAdvice.Text) = (L.T("The test didn't finish"), SafeFile.Explain(ex));
            CheckNumbers.Children.Clear();
            CheckResult.IsVisible = true;
        }
        finally
        {
            CheckButton.IsEnabled = true;
            CheckButton.Content = L.T("Test again");
        }
    }

    private static Control Number(string value, string label) => new StackPanel
    {
        Children = { new TextBlock { Text = value }.Styled("Text.DialogTitle"), new TextBlock { Text = label }.Styled("Text.Muted") },
    };

    // ===== Choosing a game =====

    /// <summary>The games played lately, under the button, and a way to bring any other one.</summary>
    private void ChooseGame(Button button, Action<GameNote> chosen)
    {
        var history = GameHistory.Load();
        var universes = GameHistory.Universes(history);
        long? Known(long place, long? universe) => universe ?? (universes.TryGetValue(place, out long known) ? known : null);
        var games = Store.Settings.PinnedGames.Select(p => new GameNote { PlaceId = p.PlaceId, UniverseId = Known(p.PlaceId, p.UniverseId), Game = p.Name })
            .Concat(GameHistory.Recent(12, history).Select(g => new GameNote { PlaceId = g.PlaceId, UniverseId = Known(g.PlaceId, g.UniverseId), Game = g.Name }))
            .GroupBy(g => GameHistory.GameOf(g.PlaceId, g.UniverseId, universes)).Select(g => g.First()).Take(14).ToList();

        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft, VerticalOffset = 6 };
        foreach (var game in games)
        {
            // In a TextBlock, or an underscore in the name would become a shortcut key.
            var item = new MenuItem { Header = new TextBlock { Text = GameHistory.PlainName(game.Game) } };
            item.Click += (_, _) => chosen(game);
            menu.Items.Add(item);
        }
        if (games.Count > 0)
            menu.Items.Add(new Separator());
        var other = new MenuItem { Header = L.T("Another game, by its link…") };
        other.Click += async (_, _) =>
        {
            if (await ByLinkAsync() is { } game)
                chosen(game);
        };
        menu.Items.Add(other);
        menu.ShowAt(button);
    }

    private async Task<GameNote?> ByLinkAsync()
    {
        if (await MessageDialog.PromptAsync(_window, L.T("Which game?"), L.T("Paste the game's page address from roblox.com, or its number."), "", L.T("Use this game")) is not { } link)
            return null;
        if (RobloxLink.PlaceIdOf(link) is not { } place)
        {
            await MessageDialog.ShowAsync(_window, L.T("That isn't a game link"), L.T("It looks like roblox.com/games/ followed by a number."));
            return null;
        }
        try
        {
            var info = await RobloxGames.GetAsync(App.Http, place, null, _gone.Token);
            return new GameNote { PlaceId = place, UniverseId = info?.UniverseId, Game = info?.Name is { Length: > 0 } name ? name : $"Place {place}" };
        }
        catch (OperationCanceledException) { return null; }
    }

    // ===== Timers =====

    private string _timersShown = "";

    /// <summary>When each timer that follows the clock rings next: what the list says goes stale as time passes.</summary>
    private static string NextTimers() =>
        string.Join(';', Tools.Current.Timers.Where(t => t.OnTheClock).Select(t => TimerClock.NextOnTheClock(t.Minutes, DateTime.Now).ToString("HH:mm")));

    private void RefreshTimers()
    {
        _timersShown = NextTimers();
        using var rows = Motion.Rebuilding(TimerList, row => row.Tag, new Vector(12, 0));
        TimerList.Children.Clear();
        foreach (var timer in Tools.Current.Timers)
        {
            string every = timer.Minutes == 1 ? L.T("every minute") : L.F($"every {timer.Minutes} min");
            string details = L.F($"{GameHistory.PlainName(timer.Game)}, {every}")
                + (timer.OnTheClock ? L.F($", next at {TimerClock.NextOnTheClock(timer.Minutes, DateTime.Now).ToString("HH:mm")}") : L.T(", from when you join"));
            TimerList.Children.Add(Line(timer.Name, details, timer.On, L.F($"Timer {timer.Name}"),
                on => Change(d => Find(d, timer).ForEach(t => t.On = on)),
                () =>
                {
                    Change(d => Find(d, timer).ForEach(t => d.Timers.Remove(t)));
                    RefreshTimers();
                }));
        }
    }

    private static List<GameTimer> Find(ToolsData data, GameTimer timer) =>
        data.Timers.Where(t => (t.PlaceId, t.Name, t.Minutes, t.OnTheClock) == (timer.PlaceId, timer.Name, timer.Minutes, timer.OnTheClock)).ToList();

    private void OnTimerGame(object? sender, RoutedEventArgs e) => ChooseGame(TimerGame, game =>
    {
        _timerGame = game;
        TimerGame.Content = new TextBlock { Text = GameHistory.PlainName(game.Game), TextTrimming = TextTrimming.CharacterEllipsis };
        TimerName.Focus();
    });

    private void OnTimerKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        OnAddTimer(sender, e);
    }

    private void OnAddTimer(object? sender, RoutedEventArgs e)
    {
        string name = (TimerName.Text ?? "").Trim();   // An empty box may say null here, not "".
        if (_timerGame is not { } game)
            Wrong(TimerGame, L.T("Choose the game first."));
        else if (name.Length == 0)
            Wrong(TimerName, L.T("Say what the timer is for."));
        else if (!int.TryParse((TimerMinutes.Text ?? "").Trim(), out int minutes) || minutes is < 1 or > Tools.MaxMinutes)
            Wrong(TimerMinutes, L.T("Write the minutes, from 1 to 1440."));
        else
        {
            var timer = new GameTimer
            {
                PlaceId = game.PlaceId, UniverseId = game.UniverseId, Game = game.Game, Name = name,
                Minutes = minutes, OnTheClock = CountsOnClock.IsChecked == true,
            };
            if (Find(Tools.Current, timer).Count > 0)
            {
                Wrong(TimerName, L.T("This timer is on the list already."));
                return;
            }
            Change(d =>
            {
                if (Find(d, timer).Count == 0)
                    d.Timers.Add(timer);
            });
            Wrong(null, "");
            TimerName.Text = TimerMinutes.Text = "";
            TimerName.Focus();   // For the next one.
            RefreshTimers();
        }
    }

    /// <summary>What keeps the timer from being added, with the keyboard on what has to change.</summary>
    private void Wrong(Control? at, string problem)
    {
        TimerProblem.Text = problem;
        TimerProblem.IsVisible = at is not null;
        Look.SetError(TimerName, at == TimerName);
        Look.SetError(TimerMinutes, at == TimerMinutes);
        at?.Focus();
    }

    private void OnTimerTyped(object? sender, TextChangedEventArgs e) => Look.SetError((TextBox)sender!, false);

    // ===== Notes =====

    private void RefreshNotes()
    {
        using var rows = Motion.Rebuilding(NoteList, row => row.Tag, new Vector(12, 0));
        NoteList.Children.Clear();
        foreach (var note in Tools.Current.Notes)
        {
            string first = GameNotes.FirstLine(note.PlaceId);
            var open = new Button { Content = L.T("Open"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) }.Styled("Button.Secondary");
            AutomationProperties.SetName(open, L.F($"Open the notes of {GameHistory.PlainName(note.Game)}"));
            open.Click += (_, _) => NoteWindow.Show(note);
            NoteList.Children.Add(Line(GameHistory.PlainName(note.Game), first.Length > 0 ? first : L.T("Nothing written yet"), note.OpenOnJoin,
                L.T("Open by itself, over the game, when you join"),
                on => Change(d => d.Notes.Where(n => n.PlaceId == note.PlaceId).ToList().ForEach(n => n.OpenOnJoin = on)),
                () => DeleteNote(note), open, L.T("opens with the game")));
        }
    }

    private void OnNewNote(object? sender, RoutedEventArgs e) => ChooseGame((Button)sender!, game =>
    {
        // Another place of a game that has notes opens the ones it has.
        var note = Tools.Current.Notes.FirstOrDefault(n => n.PlaceId == game.PlaceId) ?? Tools.Current.Notes.FirstOrDefault(n => n.IsFor(game.PlaceId, game.UniverseId));
        if (note is null)
            Change(d =>
            {
                if (d.Notes.All(n => n.PlaceId != game.PlaceId))
                    d.Notes.Insert(0, game);
            });
        RefreshNotes();
        NoteWindow.Show(note ?? game);
    });

    private async void DeleteNote(GameNote note)
    {
        if (GameNotes.HasText(note.PlaceId) && !await MessageDialog.AskAsync(_window, L.T("Delete these notes?"),
                L.F($"What you wrote about {GameHistory.PlainName(note.Game)} can't be brought back."), L.T("Delete"), L.T("Cancel"), danger: true))
            return;
        NoteWindow.Discard(note.PlaceId);
        try { GameNotes.Delete(note.PlaceId); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await MessageDialog.ShowAsync(_window, L.T("Couldn't delete the notes"), SafeFile.Explain(ex));
            return;
        }
        Change(d => d.Notes.RemoveAll(n => n.PlaceId == note.PlaceId));
        RefreshNotes();
    }

    // ===== My games changed =====

    private void RefreshWatched()
    {
        using var rows = Motion.Rebuilding(WatchList, row => row.Tag, new Vector(12, 0));
        WatchList.Children.Clear();
        foreach (var game in Tools.Current.Watched)
            WatchList.Children.Add(Line(GameHistory.PlainName(game.Game),
                game.Updated is { } when ? L.F($"changed {GameHistory.Ago(when)}") : L.T("Roblox hasn't said yet when it changed"), null, "", null,
                () =>
                {
                    Change(d => d.Watched.RemoveAll(w => w.PlaceId == game.PlaceId));
                    RefreshWatched();
                }));
    }

    private void OnWatchGame(object? sender, RoutedEventArgs e) => ChooseGame(WatchButton, async game =>
    {
        if (Tools.Current.Watched.Count >= GameWatch.Most)
        {
            await MessageDialog.ShowAsync(_window, L.T("That is a lot of games"), L.F($"Blox Code follows up to {GameWatch.Most}. Remove one first."));
            return;
        }
        Change(d =>
        {
            if (!d.Watched.Any(w => w.IsFor(game.PlaceId, game.UniverseId)))
                d.Watched.Insert(0, new WatchedGame { PlaceId = game.PlaceId, UniverseId = game.UniverseId, Game = game.Game });
        });
        RefreshWatched();
        await CheckWatchedAsync(now: true);
    });

    private async Task CheckWatchedAsync(bool now)
    {
        try
        {
            var fresh = await GameWatch.CheckAsync(App.Http, now, _gone.Token);
            RefreshWatched();
            if (fresh.Count > 0)
            {
                var (title, body) = GameWatch.Describe(fresh);
                Runtime.SoberActivity.Notify(title, body, false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Logger.Warn("ToolsPage::Watched", ex.Message); }
    }

    /// <summary>One line of a list: what it is, its switch if it has one, and "Remove".</summary>
    private static Control Line(string title, string details, bool? on, string switchName, Action<bool>? turn, Action removed, Control? extra = null, string? label = null)
    {
        var remove = new Button { Content = L.T("Remove"), Margin = new Thickness(4, 0, -16, 0), VerticalAlignment = VerticalAlignment.Center }.Styled("Button.Ghost");
        AutomationProperties.SetName(remove, L.F($"Remove {title}"));
        remove.Click += (_, _) => removed();
        CheckBox? toggle = null;
        if (turn is not null)
        {
            toggle = new CheckBox { IsChecked = on, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            toggle.Theme = Res.Theme("Toggle");
            AutomationProperties.SetName(toggle, switchName.Contains(title) ? switchName : $"{title}: {switchName}");   // The notes' switches all do the same.
            ToolTip.SetTip(toggle, switchName);
            toggle.IsCheckedChanged += (_, _) => turn(toggle.IsChecked == true);
        }

        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12), Tag = title };
        var says = label is null ? null : new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, -4, 0) }.Styled("Text.Muted");
        foreach (var piece in new Control?[] { remove, toggle, says, extra })
            if (piece is not null)
            {
                DockPanel.SetDock(piece, Dock.Right);
                row.Children.Add(piece);
            }
        row.Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = title, TextTrimming = TextTrimming.CharacterEllipsis }.Styled("Text.H2"),
                new TextBlock { Text = details, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis }.Styled("Text.Muted"),
            },
        });
        return row;
    }
}

internal static class Styling
{
    /// <summary>The same piece, with one of the style's looks.</summary>
    public static T Styled<T>(this T control, string theme) where T : Avalonia.Controls.Primitives.TemplatedControl
    {
        control.Theme = Res.Theme(theme);
        return control;
    }

    public static TextBlock Styled(this TextBlock text, string theme)
    {
        text.Theme = Res.Theme(theme);
        return text;
    }
}
