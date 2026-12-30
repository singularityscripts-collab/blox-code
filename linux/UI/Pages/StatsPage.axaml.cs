using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using BloxCode.Core;

namespace BloxCode.Linux.UI.Pages;

/// <summary>
/// "Your time in Roblox": total play time, sessions, games and the day streak, a bar per day and
/// the games played most, for the week, the month or everything, from the local history.
/// </summary>
public partial class StatsPage : UserControl
{
    private const double BarHeight = 120;

    private readonly MainWindow _window;
    private readonly List<PlayedGame> _history;
    private readonly bool _ready;

    public StatsPage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);
        _history = Store.Settings.RememberGames ? GameHistory.LoadAll() : new();
        Render();
        _ready = true;
    }

    private int? Days => PeriodWeek.IsChecked == true ? 7 : PeriodMonth.IsChecked == true ? 30 : null;

    private void OnPeriod(object? sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not RadioButton { IsChecked: true })
            return;
        // Avalonia says that one was chosen before it lets go of the one before: with both checked, "Month" showed the week.
        foreach (var choice in new[] { PeriodWeek, PeriodMonth, PeriodAll })
            choice.IsChecked = choice == sender;
        Render();
    }

    private void Render()
    {
        bool empty = _history.Count == 0;
        EmptySection.IsVisible = empty;
        PeriodSection.IsVisible = !empty;
        if (empty)
        {
            TopSection.IsVisible = false;
            DrawNoDays();
            bool on = Store.Settings.RememberGames;
            EmptyTitle.Text = on ? L.T("Nothing here yet") : L.T("Your games aren't being remembered");
            EmptyText.Text = on
                ? L.T("Play a game through Blox Code and your time shows up here.")
                : L.T("Turn on \"Remember the games I play\" in Settings to see your play time here.");
            EmptyButton.Content = on ? L.T("Go to Home") : L.T("Open Settings");
            return;
        }

        using var numbers = Motion.Rebuilding(Numbers, c => Numbers.Children.IndexOf(c), default);
        using var top = Motion.Rebuilding(TopGames, AutomationProperties.GetName, new Vector(12, 0), enters: true);
        var report = PlayStatsReport.Build(_history, Days, DateTime.UtcNow);
        bool played = report.Sessions > 0;
        Numbers.IsVisible = DaysSection.IsVisible = TopSection.IsVisible = played;
        NothingText.IsVisible = !played;

        Numbers.Children.Clear();
        Numbers.Children.Add(Number(report.Total < TimeSpan.FromMinutes(1) ? L.T("0m") : GameHistory.Duration(report.Total), L.T("played")));
        Numbers.Children.Add(Number(report.Sessions.ToString(), report.Sessions == 1 ? L.T("session") : L.T("sessions")));
        Numbers.Children.Add(Number(report.Games.ToString(), report.Games == 1 ? L.T("game") : L.T("games")));
        Numbers.Children.Add(Number(report.StreakDays.ToString(), report.StreakDays == 1 ? L.T("day in a row") : L.T("days in a row")));

        DrawDays(report);

        TopGames.Children.Clear();
        var games = report.TopGames.Take(8).ToList();
        foreach (var game in games)
            TopGames.Children.Add(GameRow(game, games[0].Time.TotalSeconds));
    }

    private void OnEmptyButton(object? sender, RoutedEventArgs e) => _window.Navigate(Store.Settings.RememberGames ? "Home" : "Behaviour");

    private static Control Number(string value, string label) => new StackPanel
    {
        Children =
        {
            new TightText { Text = value, Theme = Res.Theme("Text.Display"), FontSize = ThemeManager.Style == AppStyle.Fase ? 48 : 40, LineHeight = 40 },
            new TextBlock { Text = label, Theme = Res.Theme("Text.Muted"), Margin = new Thickness(0, 2, 0, 0) },
        },
    };

    /// <summary>Margins that leave the same gap between columns, none at the ends of the chart, and every column as wide as the next.</summary>
    private static Thickness Beside(int i, int count, double gap) => new(i * gap / count, 0, (count - 1 - i) * gap / count, 0);

    /// <summary>The week still to be played: seven empty places, with nothing written over them.</summary>
    private void DrawNoDays()
    {
        DayChart.Height = EmptyDay.Tall;
        for (int i = 0; i < 7; i++)
        {
            DayChart.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            var place = new EmptyDay { Margin = Beside(i, 7, 12) };
            Grid.SetColumn(place, i);
            DayChart.Children.Add(place);
        }
        ChartStart.Text = DateTime.Now.AddDays(-6).ToString("d MMM");
        Motion.Raise(DayChart);
    }

    /// <summary>One bar per day (the last 30 for "All time"), its height the time played that day; the tallest says how much that was.</summary>
    private void DrawDays(PlayReport report)
    {
        var days = report.Days.TakeLast(30).ToList();
        DayChart.Children.Clear();
        DayChart.ColumnDefinitions.Clear();
        DayNames.Children.Clear();
        DayNames.ColumnDefinitions.Clear();
        bool named = days.Count <= 7;   // Room for each day's name; otherwise only the first and the last say which they are.
        DayNames.IsVisible = named;
        ChartEnds.IsVisible = !named;
        double most = Math.Max(days.Count == 0 ? 0 : days.Max(d => d.Time.TotalMinutes), 1);
        int best = days.FindIndex(d => d.Time > TimeSpan.Zero && d.Time.TotalMinutes >= most);
        double gap = days.Count > 14 ? 4 : 12;
        for (int i = 0; i < days.Count; i++)
        {
            DayChart.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
            var (day, time) = days[i];
            bool played = time > TimeSpan.Zero;
            var bar = new Border { Height = played ? Math.Max(4, Math.Round(BarHeight * time.TotalMinutes / most)) : 2, MaxWidth = 56, VerticalAlignment = VerticalAlignment.Bottom,
                CornerRadius = new CornerRadius(played && ThemeManager.Style == AppStyle.Manual ? 2 : 0) };
            Res.BindBrush(bar, Border.BackgroundProperty, played ? "Brush.AccentFill" : "Brush.Border");
            // The whole column answers the pointer: a day of ten minutes is a very low bar.
            var column = new Border { Child = bar, Background = Brushes.Transparent, Padding = Beside(i, days.Count, gap) };
            ToolTip.SetTip(column, $"{day:ddd d MMM}: {(played ? GameHistory.Duration(time) : L.T("no play"))}");
            Grid.SetColumn(column, i);
            DayChart.Children.Add(column);
            if (named)
            {
                bool today = i == days.Count - 1;
                var name = new TextBlock { Text = today ? L.T("today") : day.ToString("ddd"), Theme = Res.Theme(today ? "Text.H2" : "Text.Muted"),
                    HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.NoWrap };
                var under = new Border { Child = name, Padding = column.Padding };
                Grid.SetColumn(under, i);
                DayNames.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
                DayNames.Children.Add(under);
            }
            if (i != best)
                continue;
            // Wider than its bar when there are thirty of them: it takes the columns beside it, and stays inside the chart at both ends.
            int around = days.Count <= 14 ? 0 : 3;
            var side = i < around ? HorizontalAlignment.Left : i > days.Count - 1 - around ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            var label = new TextBlock { Text = GameHistory.Duration(time), Theme = Res.Theme("Text.H2"), TextWrapping = TextWrapping.NoWrap, HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, bar.Height + 4), IsHitTestVisible = false, ZIndex = 1 };
            Grid.SetColumn(label, side == HorizontalAlignment.Left ? i : side == HorizontalAlignment.Right ? i - 2 * around : i - around);
            Grid.SetColumnSpan(label, 2 * around + 1);
            DayChart.Children.Add(label);
        }
        DaysSection.Title = Days is null ? L.T("The last 30 days") : L.T("Every day");
        ChartStart.Text = days.Count > 0 ? days[0].Day.ToString("d MMM") : "";
        Motion.Raise(DayChart);
    }

    /// <summary>A game: its picture, name, time and how that compares with the first one. A click plays it.</summary>
    private Control GameRow(GameTime game, double most)
    {
        var known = new HomeGame(new PlayedGame { PlaceId = game.PlaceId, Name = game.Name, IconUrl = game.IconUrl }, Pinned: false);

        var back = new StyleBox { Child = new TextBlock { Text = known.Letter, Theme = Res.Theme("Text.Group"), Margin = new Thickness(), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        Res.BindBrush(back, StyleBox.BackgroundProperty, "Brush.SurfaceAlt");
        var art = new StyleBox();
        var arrow = new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse("M0,0 L11,7 L0,14 Z"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
        Res.BindBrush(arrow, Avalonia.Controls.Shapes.Shape.FillProperty, "Brush.OnAccent");
        var mark = new StyleBox { Child = arrow, Width = 32, Height = 32, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Res.BindBrush(mark, StyleBox.BackgroundProperty, "Brush.AccentFill");
        var picture = new Panel { Width = 40, Height = 40, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center, Children = { back, art, mark } };
        DockPanel.SetDock(picture, Dock.Left);

        var time = new TextBlock { Text = GameHistory.Duration(game.Time), Theme = Res.Theme("Text.Muted"), Margin = new Thickness(12, 0, 0, 0) };
        Res.BindBrush(time, TextBlock.ForegroundProperty, "Brush.TextSecondary");
        DockPanel.SetDock(time, Dock.Right);
        var line = new DockPanel { Children = { time, new TextBlock { Text = known.Name, Theme = Res.Theme("Text.H2"), TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap } } };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { line, new Meter(game.Time.TotalSeconds / Math.Max(1, most)) { Margin = new Thickness(0, 6, 0, 0) } } };

        var button = new Button
        {
            Content = new DockPanel { Children = { picture, text } }, Theme = Res.Theme("Button.Ghost"), HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(-8, -6), Padding = new Thickness(8, 6),
        };
        ToolTip.SetTip(button, game.Sessions == 1 ? L.F($"Play {game.Name} (1 session)") : L.F($"Play {game.Name} ({game.Sessions} sessions)"));
        AutomationProperties.SetName(button, L.F($"Play {known.Name}"));
        mark[!IsVisibleProperty] = button[!IsPointerOverProperty];
        Motion.Pop(mark, new Vector(-8, 0));
        button.Click += (_, _) => _window.LaunchRoblox($"roblox://experiences/start?placeId={game.PlaceId}");
        ShowPicture(known, art);
        return button;
    }

    private static async void ShowPicture(HomeGame game, StyleBox art)
    {
        if (await game.PictureAsync() is { } picture)
            art.Background = HomeGame.Paint(picture);
    }
}
