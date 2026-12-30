using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using BloxCode.Core;

namespace BloxCode.UI.Pages;

/// <summary>
/// "Your time in Roblox": total play time, sessions, games and the day streak, a bar per day and
/// the games played most, for the week, the month or everything, from the local history.
/// </summary>
public partial class StatsPage : UserControl
{
    private const double BarHeight = 120;

    private readonly MainWindow _window;
    private readonly List<PlayedGame> _history;

    public StatsPage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);
        _history = Store.Settings.RememberGames ? GameHistory.LoadAll() : new();
        Render();
    }

    private int? Days => PeriodWeek.IsChecked == true ? 7 : PeriodMonth.IsChecked == true ? 30 : null;

    private void OnPeriod(object sender, RoutedEventArgs e)
    {
        if (IsLoaded)
            Render();
    }

    private void Render()
    {
        bool empty = _history.Count == 0;
        EmptySection.Visibility = Show(empty);
        PeriodSection.Visibility = Show(!empty);
        if (empty)
        {
            TopSection.Visibility = Visibility.Collapsed;
            DrawNoDays();
            bool on = Store.Settings.RememberGames;
            EmptyTitle.Text = on ? L.T("Nothing here yet") : L.T("Your games aren't being remembered");
            EmptyText.Text = on
                ? L.T("Play a game through Blox Code and your time shows up here.")
                : L.T("Turn on \"Remember the games I play\" in Settings to see your play time here.");
            EmptyButton.Content = on ? L.T("Go to Home") : L.T("Open Settings");
            return;
        }

        var report = PlayStatsReport.Build(_history, Days, DateTime.UtcNow);
        bool played = report.Sessions > 0;
        Numbers.Visibility = DaysSection.Visibility = TopSection.Visibility = Show(played);
        NothingText.Visibility = Show(!played);

        Numbers.Children.Clear();
        Numbers.Children.Add(Number(report.Total < TimeSpan.FromMinutes(1) ? L.T("0m") : GameHistory.Duration(report.Total), L.T("played")));
        Numbers.Children.Add(Number(report.Sessions.ToString(), report.Sessions == 1 ? L.T("session") : L.T("sessions")));
        Numbers.Children.Add(Number(report.Games.ToString(), report.Games == 1 ? L.T("game") : L.T("games")));
        Numbers.Children.Add(Number(report.StreakDays.ToString(), report.StreakDays == 1 ? L.T("day in a row") : L.T("days in a row")));

        DrawDays(report);

        TopGames.Children.Clear();
        var top = report.TopGames.Take(8).ToList();
        foreach (var game in top)
            TopGames.Children.Add(GameRow(game, top[0].Time.TotalSeconds));
        Motion.Meters(TopGames);
    }

    private static Visibility Show(bool yes) => yes ? Visibility.Visible : Visibility.Collapsed;

    private void OnEmptyButton(object sender, RoutedEventArgs e) => _window.Navigate(Store.Settings.RememberGames ? "Home" : "Behaviour");

    private static UIElement Number(string value, string label)
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = value }.Styled("Text.Number"));
        panel.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 2, 0, 0) }.Styled("Text.Muted"));
        return panel;
    }

    /// <summary>Margins that leave the same gap between columns, none at the ends of the chart, and every column as wide as the next.</summary>
    private static Thickness Beside(int i, int count, double gap) => new(i * gap / count, 0, (count - 1 - i) * gap / count, 0);

    /// <summary>The week still to be played: seven empty places, with nothing written over them.</summary>
    private void DrawNoDays()
    {
        DayChart.Height = EmptyDay.Tall;
        for (int i = 0; i < 7; i++)
        {
            DayChart.ColumnDefinitions.Add(new ColumnDefinition());
            var place = new EmptyDay { Margin = Beside(i, 7, 12) };
            Grid.SetColumn(place, i);
            DayChart.Children.Add(place);
        }
        ChartStart.Text = DateTime.Now.AddDays(-6).ToString("d MMM");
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
        DayNames.Visibility = Show(named);
        ChartEnds.Visibility = Show(!named);
        double most = Math.Max(days.Count == 0 ? 0 : days.Max(d => d.Time.TotalMinutes), 1);
        int best = days.FindIndex(d => d.Time > TimeSpan.Zero && d.Time.TotalMinutes >= most);
        double gap = days.Count > 14 ? 4 : 12;
        for (int i = 0; i < days.Count; i++)
        {
            DayChart.ColumnDefinitions.Add(new ColumnDefinition());
            var (day, time) = days[i];
            bool played = time > TimeSpan.Zero;
            var bar = new Border { Height = played ? Math.Max(4, Math.Round(BarHeight * time.TotalMinutes / most)) : 2, MaxWidth = 56, VerticalAlignment = VerticalAlignment.Bottom };
            bar.SetResourceReference(Border.BackgroundProperty, played ? "Brush.AccentFill" : "Brush.Border");
            if (played)
                bar.SetResourceReference(Border.CornerRadiusProperty, "Progress.Corner");
            // The whole column answers the pointer: a day of ten minutes is a very low bar.
            var column = new Border { Child = bar, Background = Brushes.Transparent, Padding = Beside(i, days.Count, gap),
                ToolTip = $"{day:ddd d MMM}: {(played ? GameHistory.Duration(time) : L.T("no play"))}" };
            Grid.SetColumn(column, i);
            DayChart.Children.Add(column);
            if (named)
            {
                bool today = i == days.Count - 1;
                var name = new TextBlock { Text = today ? L.T("today") : day.ToString("ddd").TrimEnd('.'), HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.NoWrap }
                    .Styled(today ? "Text.H2" : "Text.Muted");
                var under = new Border { Child = name, Padding = column.Padding };
                Grid.SetColumn(under, i);
                DayNames.ColumnDefinitions.Add(new ColumnDefinition());
                DayNames.Children.Add(under);
            }
            if (i != best)
                continue;
            // Wider than its bar when there are thirty of them, and still inside the chart at both ends.
            var side = days.Count <= 14 ? HorizontalAlignment.Center : i < 3 ? HorizontalAlignment.Left : i > days.Count - 4 ? HorizontalAlignment.Right : HorizontalAlignment.Center;
            var label = new TextBlock { Text = GameHistory.Duration(time), TextWrapping = TextWrapping.NoWrap, HorizontalAlignment = side, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(side == HorizontalAlignment.Left ? 0 : -60, 0, side == HorizontalAlignment.Right ? 0 : -60, bar.Height + 4), IsHitTestVisible = false }.Styled("Text.H2");
            Grid.SetColumn(label, i);
            Panel.SetZIndex(label, 1);
            DayChart.Children.Add(label);
        }
        Motion.Build(DayChart.Children.OfType<Border>().Select(column => (FrameworkElement)column.Child));
        DaysSection.Title = Days is null ? L.T("The last 30 days") : L.T("Every day");
        ChartStart.Text = days.Count > 0 ? days[0].Day.ToString("d MMM") : "";
    }

    /// <summary>A game: its picture, name, time and how that compares with the first one. A click plays it.</summary>
    private UIElement GameRow(GameTime game, double most)
    {
        string plain = HomeGame.ShortName(game.Name);
        var known = new HomeGame(new PlayedGame { PlaceId = game.PlaceId, Name = game.Name, IconUrl = game.IconUrl }, Pinned: false);

        var letter = new TextBlock { Text = known.Letter, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }.Styled("Text.Group");
        letter.Margin = new Thickness();
        var back = new StyleBox { Child = letter };
        back.SetResourceReference(StyleBox.BackgroundProperty, "Brush.SurfaceAlt");
        var mark = new StyleBox { Width = 32, Height = 32, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        mark.SetResourceReference(StyleBox.BackgroundProperty, "Brush.AccentFill");
        var arrow = new System.Windows.Shapes.Polygon { Points = new PointCollection { new(0, 0), new(11, 7), new(0, 14) }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 0) };
        arrow.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Brush.OnAccent");
        mark.Child = arrow;
        var picture = new Grid { Width = 40, Height = 40, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        picture.Children.Add(back);
        if (known.Picture() is { } image)
            picture.Children.Add(new StyleBox { Background = image });
        picture.Children.Add(mark);
        DockPanel.SetDock(picture, Dock.Left);

        var time = new TextBlock { Text = GameHistory.Duration(game.Time), Margin = new Thickness(12, 0, 0, 0) }.Styled("Text.Muted");
        time.SetResourceReference(ForegroundProperty, "Brush.TextSecondary");
        DockPanel.SetDock(time, Dock.Right);
        var line = new DockPanel();
        line.Children.Add(time);
        line.Children.Add(new TextBlock { Text = plain, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap }.Styled("Text.H2"));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(line);
        text.Children.Add(new ProgressBar { Maximum = Math.Max(1, most), Value = game.Time.TotalSeconds, Height = 4, Margin = new Thickness(0, 6, 0, 0), Focusable = false }.Styled("Progress"));

        var button = new Button
        {
            Content = new DockPanel { Children = { picture, text } }, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(-8, -6, -8, -6), Padding = new Thickness(8, 6, 8, 6),
            ToolTip = game.Sessions == 1 ? L.F($"Play {game.Name} (1 session)") : L.F($"Play {game.Name} ({game.Sessions} sessions)"),
        }.Styled("Button.Ghost");
        System.Windows.Automation.AutomationProperties.SetName(button, L.F($"Play {plain}"));
        mark.SetBinding(VisibilityProperty, new Binding(nameof(IsMouseOver)) { Source = button, Converter = new BooleanToVisibilityConverter() });
        button.Click += (_, _) => _window.LaunchRoblox(GameShortcuts.LaunchLink(game.PlaceId));
        return button;
    }
}
