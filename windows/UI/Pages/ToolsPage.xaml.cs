using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using BloxCode.Core;

namespace BloxCode.UI.Pages;

/// <summary>Small tools for while you play. What they do in the game itself is in ActivityWatcher.</summary>
public partial class ToolsPage : UserControl
{
    private readonly MainWindow _window;
    private readonly bool _ready;
    private readonly CancellationTokenSource _gone = new();
    private GameNote? _timerGame;
    private Audio.MicrophoneLevel? _mic;
    private DispatcherTimer? _micTimer, _volumeSave;

    public ToolsPage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);
        var data = Tools.Current;
        ExplainDrops.IsChecked = data.ExplainDrops;
        WarnFar.IsChecked = data.WarnFarServer;
        TimerSound.IsChecked = data.TimerSound;
        MuteAway.IsChecked = data.MuteInBackground;
        var bar = data.Bar;
        (BarOn.IsChecked, BarClock.IsChecked, BarSession.IsChecked, BarCpu.IsChecked, BarMemory.IsChecked, BarBattery.IsChecked) =
            (bar.On, bar.Clock, bar.Session, bar.Cpu, bar.Memory, bar.Battery);
        BarChoices.Visibility = bar.On ? Visibility.Visible : Visibility.Collapsed;
        BuildCorners(bar.Corner);
        ShowPrograms();
        RefreshTimers();
        RefreshNotes();
        RefreshWatched();
        RefreshFixed();
        RefreshSound(data);
        Unloaded += (_, _) =>
        {
            _gone.Cancel();
            StopMic();
            if (_volumeSave is { IsEnabled: true })
                SaveVolume();
        };
        // Back from a note: its first line is on the list.
        void Again(object? s, EventArgs e)
        {
            RefreshNotes();
            RefreshFixed();
            if (NextTimers() != _timersShown)
                RefreshTimers();
        }
        Loaded += (_, _) => _window.Activated += Again;
        Unloaded += (_, _) => _window.Activated -= Again;
        Loaded += async (_, _) => await CheckWatchedAsync(now: false);
        _ready = true;
    }

    // ---- The other programs ----------------------------------------------------------------------

    private void ShowPrograms()
    {
        foreach (var program in Companion.All)
        {
            var button = new Button { VerticalAlignment = VerticalAlignment.Center };
            var row = new SettingRow { Title = program.Name, Description = L.T(program.Description), Actions = button };
            void Refresh(string? news = null)
            {
                row.Description = news ?? program.Problem ?? L.T(program.Description);
                button.IsEnabled = program.Progress is null;
                AutomationProperties.SetName(button, program.IsInstalled ? L.F($"Open {program.Name}") : L.F($"Download {program.Name}"));
                if (program.Progress is { } percent)
                {
                    button.Content = percent switch { 0 => L.T("Downloading…"), < 100 => L.F($"Downloading {percent}%"), _ => L.T("Installing…") };
                    return;
                }
                button.Content = program.IsInstalled ? L.T("Open") : L.T("Download");
                button.SetResourceReference(StyleProperty, program.IsInstalled ? "Button.Primary" : "Button.Secondary");
            }
            // The download goes on while other pages are open, and this one shows it again when it comes back.
            void Changed(Companion moved)
            {
                if (moved == program)
                    Refresh();
            }
            void Again(object? s, EventArgs e) => Refresh();   // It may have been removed meanwhile.
            Loaded += (_, _) =>
            {
                Companion.Changed += Changed;
                _window.Activated += Again;
            };
            Unloaded += (_, _) =>
            {
                Companion.Changed -= Changed;
                _window.Activated -= Again;
            };
            button.Click += async (_, _) =>
            {
                if (program.IsInstalled)
                {
                    if (!program.Open())
                        Refresh(L.T("It didn't open. Try again."));
                    return;
                }
                if (program.Warning is { } warning && !MessageDialog.Ask(_window, L.F($"Download {program.Name}?"), L.T(warning), L.T("Download anyway"), L.T("Not now"), danger: true))
                    return;
                await program.GetAsync(App.Http);
            };
            Refresh();
            Programs.Children.Add(row);
        }
    }

    private void Change(Action<ToolsData> change)
    {
        if (!Tools.Update(change))
            MessageDialog.Show(_window, L.T("Couldn't save"), L.T("Another program is holding the file. Try again."));
    }

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        if (!_ready)
            return;
        Change(d => (d.ExplainDrops, d.WarnFarServer, d.TimerSound, d.MuteInBackground) =
            (ExplainDrops.IsChecked == true, WarnFar.IsChecked == true, TimerSound.IsChecked == true, MuteAway.IsChecked == true));
    }

    // ===== Is it the internet or is it Roblox? =====

    private async void OnCheck(object sender, RoutedEventArgs e)
    {
        using var busy = CheckButton.Busy();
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
            CheckNumbers.Visibility = CheckNumbers.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            CheckResult.Visibility = Visibility.Visible;
            Motion.Enter(CheckResult);
            CheckTitle.Announce();
            CheckAdvice.Announce();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            Logger.Error("ToolsPage::Check", ex);
            (CheckTitle.Text, CheckAdvice.Text) = (L.T("The test didn't finish"), SafeFile.Explain(ex));
            CheckNumbers.Children.Clear();
            CheckResult.Visibility = Visibility.Visible;
            CheckTitle.Announce();
        }
        finally { CheckButton.Content = L.T("Test again"); }
    }

    private static UIElement Number(string value, string label) => new StackPanel
    {
        Children = { new TextBlock { Text = value }.Styled("Text.Number"), new TextBlock { Text = label }.Styled("Text.Muted") },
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

        var menu = new ContextMenu { PlacementTarget = button, Placement = PlacementMode.Bottom, VerticalOffset = 6 };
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
        menu.IsOpen = true;
    }

    private async Task<GameNote?> ByLinkAsync()
    {
        if (MessageDialog.Prompt(_window, L.T("Which game?"), L.T("Paste the game's page address from roblox.com, or its number."), "", L.T("Use this game")) is not { } link)
            return null;
        if (RobloxLink.PlaceIdOf(link) is not { } place)
        {
            MessageDialog.Show(_window, L.T("That isn't a game link"), L.T("It looks like roblox.com/games/ followed by a number."));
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
        using var rows = Motion.Remake(TimerList);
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

    private void OnTimerGame(object sender, RoutedEventArgs e) => ChooseGame(TimerGame, game =>
    {
        _timerGame = game;
        TimerGame.Content = new TextBlock { Text = GameHistory.PlainName(game.Game), TextTrimming = TextTrimming.CharacterEllipsis };
        TimerName.Focus();
    });

    private void OnTimerKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
            return;
        e.Handled = true;
        OnAddTimer(sender, e);
    }

    private void OnAddTimer(object sender, RoutedEventArgs e)
    {
        string name = TimerName.Text.Trim();
        if (_timerGame is not { } game)
            Wrong(TimerGame, L.T("Choose the game first."));
        else if (name.Length == 0)
            Wrong(TimerName, L.T("Say what the timer is for."));
        else if (!int.TryParse(TimerMinutes.Text.Trim(), out int minutes) || minutes is < 1 or > Tools.MaxMinutes)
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
        Motion.Show(TimerProblem, at is not null, atOnce: true);
        TimerProblem.Announce();
        Look.SetError(TimerName, at == TimerName);
        Look.SetError(TimerMinutes, at == TimerMinutes);
        at?.Focus();
    }

    private void OnTimerTyped(object sender, TextChangedEventArgs e) => Look.SetError((TextBox)sender, false);

    // ===== Notes =====

    private void RefreshNotes()
    {
        using var rows = Motion.Remake(NoteList);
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

    private void OnNewNote(object sender, RoutedEventArgs e) => ChooseGame((Button)sender, game =>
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

    private void DeleteNote(GameNote note)
    {
        if (GameNotes.HasText(note.PlaceId) && !MessageDialog.Ask(_window, L.T("Delete these notes?"),
                L.F($"What you wrote about {GameHistory.PlainName(note.Game)} can't be brought back."), L.T("Delete"), L.T("Cancel"), danger: true))
            return;
        NoteWindow.Discard(note.PlaceId);
        try { GameNotes.Delete(note.PlaceId); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageDialog.Show(_window, L.T("Couldn't delete the notes"), SafeFile.Explain(ex));
            return;
        }
        Change(d => d.Notes.RemoveAll(n => n.PlaceId == note.PlaceId));
        RefreshNotes();
    }

    // ===== The bar over the game =====

    private void BuildCorners(BarCorner current)
    {
        foreach (var (label, corner) in new[] { (L.T("Top left"), BarCorner.TopLeft), (L.T("Top right"), BarCorner.TopRight), (L.T("Bottom left"), BarCorner.BottomLeft), (L.T("Bottom right"), BarCorner.BottomRight) })
        {
            var segment = new RadioButton { Content = label, GroupName = "corner" + GetHashCode(), IsChecked = corner == current };
            segment.SetResourceReference(StyleProperty, "Segment");
            segment.Checked += (_, _) => Change(d => d.Bar.Corner = corner);
            BarCorners.Children.Add(segment);
        }
    }

    private void OnBar(object sender, RoutedEventArgs e)
    {
        if (!_ready)
            return;
        Motion.Show(BarChoices, BarOn.IsChecked == true);
        Change(d => (d.Bar.On, d.Bar.Clock, d.Bar.Session, d.Bar.Cpu, d.Bar.Memory, d.Bar.Battery) = (BarOn.IsChecked == true, BarClock.IsChecked == true,
            BarSession.IsChecked == true, BarCpu.IsChecked == true, BarMemory.IsChecked == true, BarBattery.IsChecked == true));
    }

    // ===== My games changed =====

    private void RefreshWatched()
    {
        using var rows = Motion.Remake(WatchList);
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

    private void OnWatchGame(object sender, RoutedEventArgs e) => ChooseGame(WatchButton, async game =>
    {
        if (Tools.Current.Watched.Count >= GameWatch.Most)
        {
            MessageDialog.Show(_window, L.T("That is a lot of games"), L.F($"Blox Code follows up to {GameWatch.Most}. Remove one first."));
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
                ToastWindow.Show(new Notice(title, body));
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Logger.Warn("ToolsPage::Watched", ex.Message); }
    }

    // ===== Sound =====

    private void RefreshSound(ToolsData data)
    {
        RefreshMic();
        SpeakerRow.Description = Describe(Audio.Default(microphone: false), L.T("Windows finds no speakers or headphones."));
        Volume.Value = data.RobloxVolume ?? Math.Round((Audio.Volume(MultiInstance.PlayerIds())?.Volume ?? 1) * 100);
        VolumeText.Text = $"{Volume.Value:0}%";
    }

    private static string Describe(AudioDevice? device, string none) => device is null ? none
        : device.Muted ? L.F($"{device.Name}. It is muted in Windows.") : L.F($"{device.Name}, volume {device.Volume * 100:0}%");

    private async void OnMic(object sender, RoutedEventArgs e)
    {
        if (_mic is not null)
        {
            StopMic();
            return;
        }
        RefreshMic();
        try { _mic = new Audio.MicrophoneLevel(); }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Runtime.InteropServices.COMException or InvalidCastException)
        {
            Logger.Warn("ToolsPage::Mic", ex.Message);
            Say(ex is UnauthorizedAccessException ? L.T("Windows isn't letting programs use the microphone. Turn it on in Settings, Privacy, Microphone.")
                : L.T("The microphone didn't open. Check that it is plugged in and that no other program is holding it."));
            return;
        }
        MicButton.Content = L.T("Stop");
        MicLevel.Visibility = Visibility.Visible;
        Say(L.T(SpeakNow));
        var since = DateTime.UtcNow;
        float loudest = 0;
        _micTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
        _micTimer.Tick += (_, _) =>
        {
            float peak = _mic?.Peak ?? 0;
            loudest = Math.Max(loudest, peak);
            // By ear, twice as loud is ten times the signal; and it falls more slowly than it rises.
            double shown = peak <= 0.001 ? 0 : Math.Clamp((20 * Math.Log10(peak) + 60) / 60 * 100, 0, 100);
            MicLevel.Value = Math.Max(shown, MicLevel.Value - 6);
            var passed = DateTime.UtcNow - since;
            if (passed > TimeSpan.FromSeconds(6) && loudest < 0.01)
                Say(L.T("Nothing is coming in. See if it is muted, on the headset too, or choose another one in Windows."));
            else if (loudest >= 0.03)
                Say(L.T("It works. Nothing is recorded."));
            if (passed > TimeSpan.FromSeconds(45))
                StopMic();
        };
        _micTimer.Start();

        // What the last Roblox started with, when it isn't this one.
        string? used = await Task.Run(() => RobloxLog.NewestPlayerLog(DateTime.UnixEpoch.AddDays(1)) is { } log ? Audio.RobloxDevices(ReadShared(log)).Microphone : null);
        if (used is not null && _mic is not null && Audio.Default(microphone: true) is { } device && !device.Name.StartsWith(used, StringComparison.OrdinalIgnoreCase) && !used.StartsWith(device.Name, StringComparison.OrdinalIgnoreCase))
            MicRow.Description = L.F($"{device.Name}. The last Roblox started with another one: {used}.");
    }

    private static readonly string SpeakNow = L.K("Speak: the bar should move. Nothing is recorded.");

    private void Say(string text)
    {
        if (MicText.Text == text && MicText.Visibility == Visibility.Visible)
            return;   // Said again on every step of the bar.
        MicText.Text = text;
        MicText.Visibility = Visibility.Visible;
        MicText.Announce();
    }

    private void RefreshMic() => MicRow.Description = Describe(Audio.Default(microphone: true), L.T("Windows finds no microphone."));

    private static List<string> ReadShared(string path)
    {
        var lines = new List<string>();
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            // The devices are named as Roblox starts.
            while (lines.Count < 20_000 && reader.ReadLine() is { } line)
                lines.Add(line);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Logger.Warn("ToolsPage::ReadShared", ex.Message); }
        return lines;
    }

    private void StopMic()
    {
        _micTimer?.Stop();
        _mic?.Dispose();
        (_mic, _micTimer) = (null, null);
        MicButton.Content = L.T("Test the microphone");
        MicLevel.Visibility = Visibility.Collapsed;
        MicLevel.Value = 0;
        // Stopped before there was an answer: nobody is listening any more, and the bar is gone.
        if (MicText.Text == L.T(SpeakNow))
            MicText.Visibility = Visibility.Collapsed;
    }

    private async void OnSpeakers(object sender, RoutedEventArgs e)
    {
        using var busy = SpeakerButton.Busy();
        try
        {
            await Task.Run(() =>
            {
                using var player = new System.Media.SoundPlayer(new MemoryStream(Audio.LeftRightTone()));
                player.PlaySync();
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException) { Logger.Warn("ToolsPage::Speakers", ex.Message); }
    }

    private void OnVolume(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready)
            return;
        VolumeText.Text = $"{Volume.Value:0}%";
        Audio.SetVolume(MultiInstance.PlayerIds(), (float)(Volume.Value / 100));
        // Written once it stops moving.
        if (_volumeSave is null)
        {
            _volumeSave = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _volumeSave.Tick += (_, _) => SaveVolume();
        }
        _volumeSave.Stop();
        _volumeSave.Start();
    }

    private void SaveVolume()
    {
        _volumeSave?.Stop();
        int volume = (int)Math.Round(Volume.Value);
        Change(d => d.RobloxVolume = volume);
    }

    // ===== Window over the game =====

    private void RefreshFixed()
    {
        // Closed since: nothing to let go.
        if (Tools.Current.FixedWindows.Any(w => !FixedWindows.IsStill(w)))
            Tools.Update(d => d.FixedWindows.RemoveAll(w => !FixedWindows.IsStill(w)));
        using var rows = Motion.Remake(FixedList);
        FixedList.Children.Clear();
        foreach (var window in Tools.Current.FixedWindows)
        {
            var solid = new Flow { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            foreach (int percent in new[] { 100, 80, 60, 40 })
            {
                var segment = new RadioButton { Content = $"{percent}%", GroupName = "solid" + window.Handle, IsChecked = window.Opacity == percent, ToolTip = L.T("How solid it is: lower lets the game show through") };
                segment.SetResourceReference(StyleProperty, "Segment");
                AutomationProperties.SetName(segment, $"{window.Title}: {percent}%");
                segment.Checked += (_, _) =>
                {
                    bool done = false;
                    ChangeFixed(window, w =>
                    {
                        if (done = FixedWindows.SetOpacity(w, percent))
                            w.Opacity = percent;
                    });
                    // Some windows draw themselves and don't take it: the choice goes back.
                    if (!done)
                        Dispatcher.BeginInvoke(RefreshFixed);
                };
                solid.Children.Add(segment);
            }
            FixedList.Children.Add(Line(window.Title, L.T("Over the game"), null, "", null, () =>
            {
                ChangeFixed(window, FixedWindows.Release);
                Change(d => d.FixedWindows.RemoveAll(w => w.Handle == window.Handle));
                RefreshFixed();
            }, solid, removeText: L.T("Let go")));
        }
    }

    private void ChangeFixed(FixedWindow window, Action<FixedWindow> change) => Change(d =>
    {
        if (d.FixedWindows.FirstOrDefault(w => w.Handle == window.Handle) is { } mine)
            change(mine);
    });

    private void OnFixWindow(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = FixButton, Placement = PlacementMode.Bottom, VerticalOffset = 6 };
        var taken = Tools.Current.FixedWindows.Select(w => w.Handle).ToHashSet();
        foreach (var window in FixedWindows.List().Where(w => !taken.Contains(w.Handle)).Take(16))
        {
            var item = new MenuItem { Header = new TextBlock { Text = window.Title, MaxWidth = 420, TextTrimming = TextTrimming.CharacterEllipsis } };
            item.Click += (_, _) => FixWindow(window);
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0)
            menu.Items.Add(new MenuItem { Header = L.T("No other window is open"), IsEnabled = false });
        menu.IsOpen = true;
    }

    private void FixWindow(OpenWindow window)
    {
        var mine = new FixedWindow { Handle = window.Handle, Pid = window.Pid, Title = window.Title, WasOnTop = FixedWindows.IsOnTop(window.Handle) };
        if (!FixedWindows.Fix(mine))
        {
            MessageDialog.Show(_window, L.T("Windows didn't allow it"), L.T("That window belongs to a program opened as administrator, isn't answering, or was closed."));
            return;
        }
        Change(d => d.FixedWindows.Add(mine));
        RefreshFixed();
    }

    /// <summary>One line of a list: what it is, its switch if it has one, and "Remove".</summary>
    private static UIElement Line(string title, string details, bool? on, string switchName, Action<bool>? turn, Action removed, UIElement? extra = null, string? label = null, string? removeText = null)
    {
        var remove = new Button { Content = removeText ?? L.T("Remove"), Margin = new Thickness(4, 0, -16, 0), VerticalAlignment = VerticalAlignment.Center }.Styled("Button.Ghost");
        AutomationProperties.SetName(remove, removeText is null ? L.F($"Remove {title}") : $"{removeText}: {title}");
        remove.Click += (_, _) => removed();
        CheckBox? toggle = null;
        if (turn is not null)
        {
            toggle = new CheckBox { IsChecked = on, ToolTip = switchName, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            toggle.SetResourceReference(StyleProperty, "Toggle");
            AutomationProperties.SetName(toggle, switchName.Contains(title) ? switchName : $"{title}: {switchName}");   // The notes' switches all do the same.
            toggle.Checked += (_, _) => turn(true);
            toggle.Unchecked += (_, _) => turn(false);
        }

        var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12), Tag = title };
        var says = label is null ? null : new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20, 0, -4, 0) }.Styled("Text.Muted");
        foreach (var piece in new UIElement?[] { remove, toggle, says, extra })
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
