using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using BloxCode.Core;

namespace BloxCode.UI.Pages;

/// <summary>Home in "Manual de montar": step 1, choose the game; step 2, play it.</summary>
public partial class HomeManual : HomePage
{
    private HomeGame? _chosen;   // What step 2 plays when there is no link.
    private string _week = "";

    public HomeManual(MainWindow window) : base(window)
    {
        InitializeComponent();
        StripAction.Style = ThemeManager.IsDark ? (Style)FindResource("Button.Primary") : (Style)Resources["StripButton"];
        Start();
    }

    protected override TextBox LinkBox => LinkInput;
    protected override TextBlock LinkNote => LinkText;
    protected override Button PinLink => PinButton;
    protected override UIElement FirstFocus => Games.Items.Count > 0 ? PlayButton : LinkInput;

    // ===== Step 1 =====

    protected override void ShowGames(IReadOnlyList<HomeGame> games, string week)
    {
        _week = week;
        using var tiles = Motion.Remake(Games, whole: true);
        Games.Items.Clear();
        foreach (var game in games)
        {
            var tile = new GameTile(game) { ContextMenu = MenuFor(game), Tag = game.Info.PlaceId };
            tile.Play += (_, _) => Play(game);
            Games.Items.Add(tile);
        }
        bool none = games.Count == 0;
        Games.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        NoGames.Visibility = none ? Visibility.Visible : Visibility.Collapsed;
        LinkLabel.Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        ChooseTitle.Text = none ? L.T("Paste the game's link") : L.T("Choose the game");
        // The one that was chosen stays so; at first, the first one.
        _chosen = games.FirstOrDefault(g => g.Info.PlaceId == _chosen?.Info.PlaceId) ?? games.FirstOrDefault();
        ShowLink();
        Fit();
    }

    private void OnSelect(object sender, SelectionChangedEventArgs e)
    {
        if (Games.SelectedItem is not GameTile tile || ReferenceEquals(tile.Game, _chosen))
            return;
        _chosen = tile.Game;
        if (Link != LinkState.Empty)
            LinkInput.Clear();   // It says one thing or the other.
        else
            ShowStep2();
    }

    protected override void ShowLink()
    {
        if (Link == LinkState.Empty)
            Games.SelectedItem = Games.Items.OfType<GameTile>().FirstOrDefault(t => ReferenceEquals(t.Game, _chosen));
        else
            Games.SelectedItem = null;
        ShowStep2();
    }

    // ===== Step 2 =====

    private void ShowStep2()
    {
        bool link = Link == LinkState.Valid;
        var game = Link == LinkState.Empty ? _chosen : null;
        PlayButton.IsEnabled = Link != LinkState.Wrong;
        OnlyRoblox.Visibility = Link == LinkState.Empty && _chosen is null ? Visibility.Collapsed : Visibility.Visible;
        string text = link ? L.T("Play this link") : game is not null ? L.F($"Play {game.Name}") : Link == LinkState.Wrong ? L.T("Play") : L.T("Open Roblox");
        PlayButton.Content = PlayContent(text, game?.Name);
        AutomationProperties.SetName(PlayButton, text);
        PlayButton.ToolTip = game?.Info.Name;
        Block(link, game);
    }

    /// <summary>The triangle and the words, on one line if they fit; otherwise the name goes under them, cut where it must.</summary>
    private object PlayContent(string text, string? name)
    {
        var triangle = new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0 L16,9 L0,18 Z"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0) };
        triangle.SetBinding(System.Windows.Shapes.Shape.FillProperty, new System.Windows.Data.Binding(nameof(Foreground)) { Source = PlayButton });
        double room = Second.Width.Value - PlayButton.Padding.Left - PlayButton.Padding.Right - 30;
        var line = new TextBlock { Text = text, FontFamily = PlayButton.FontFamily, FontSize = PlayButton.FontSize, FontWeight = PlayButton.FontWeight, VerticalAlignment = VerticalAlignment.Center };
        line.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        UIElement words = line;
        if (line.DesiredSize.Width > room)
        {
            line.Text = L.T("Play");
            line.LineHeight = 25;
            words = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children = { line, new TextBlock { Text = name, FontSize = 15, FontWeight = FontWeights.SemiBold, LineHeight = 19, MaxWidth = room, TextTrimming = TextTrimming.CharacterEllipsis } },
            };
        }
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { triangle, words } };
    }

    /// <summary>What the block beside Bit shows: the game's picture or letter, or a chain for a link.</summary>
    private void Block(bool link, HomeGame? game)
    {
        var plain = (FindResource("Brush.SurfaceAlt") as SolidColorBrush)?.Color ?? Colors.LightGray;
        Model.BlockColor = plain;
        if (link)
            Model.BlockFace = Face(plain, dc =>
            {
                var ink = new Pen((Brush)FindResource("Brush.Ink"), 17);
                var metal = new Pen((Brush)FindResource("Draw.Metal"), 12);
                foreach (var at in new[] { new Point(38, 62), new Point(62, 38) })
                    foreach (var pen in new[] { ink, metal })
                    {
                        dc.PushTransform(new RotateTransform(-45, at.X, at.Y));
                        dc.DrawRoundedRectangle(null, pen, new Rect(at.X - 23, at.Y - 13, 46, 26), 13, 13);
                        dc.Pop();
                    }
            });
        else if (game is null)
            Model.BlockFace = null;
        else
        {
            var letter = Face(plain, dc => dc.DrawText(new FormattedText(game.Letter, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface((FontFamily)FindResource("Font.Display"), FontStyles.Normal, FontWeights.Black, FontStretches.Normal), 60, (Brush)FindResource("Brush.Text"), 1),
                new Point(14, 6)));
            Model.BlockFace = letter;
            if (game.Picture() is { } picture)
                HomeGame.WhenLoaded(picture, color =>
                {
                    if (!ReferenceEquals(Model.BlockFace, letter))
                        return;   // Something else was chosen while it loaded.
                    Model.BlockColor = color;
                    Model.BlockFace = picture;
                });
        }
    }

    /// <summary>A side of the block, drawn on a 100 x 100 square.</summary>
    private static Brush Face(Color back, Action<DrawingContext> draw)
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            var square = new Rect(0, 0, 100, 100);
            dc.PushClip(new RectangleGeometry(square));
            dc.DrawRectangle(new SolidColorBrush(back), null, square);
            draw(dc);
        }
        return new DrawingBrush(drawing) { Stretch = Stretch.Fill };
    }

    protected override void OnLinkEnter()
    {
        if (PlayButton.IsEnabled)
            OnPlay(this, new RoutedEventArgs());
    }

    private void OnPlay(object sender, RoutedEventArgs e)
    {
        if (Link == LinkState.Valid)
            PlayLink();
        else if (_chosen is { } game)
            Play(game);
        else
            OpenRoblox();
    }

    private void OnOnlyRoblox(object sender, RoutedEventArgs e) => OpenRoblox();

    // ===== The notice =====

    protected override void ShowBanner(HomeBanner? banner)
    {
        // Only what is on it moves: it goes from edge to edge.
        if (banner is not null && Strip.Visibility != Visibility.Visible)
            Motion.Arrive((FrameworkElement)Strip.Child);
        Strip.Visibility = banner is null ? Visibility.Collapsed : Visibility.Visible;
        if (banner is not null)
        {
            StripTitle.Text = banner.Title;
            StripText.Text = banner.Text;
            StripAction.Content = banner.Action;
            IconCheck.Visibility = banner.AsksIcon ? Visibility.Visible : Visibility.Collapsed;
            StripLater.Visibility = banner.CanWait ? Visibility.Visible : Visibility.Collapsed;
        }
        Fit();
    }

    private void OnStripAction(object sender, RoutedEventArgs e) => AcceptBanner(IconCheck.IsChecked == true);
    private void OnStripLater(object sender, RoutedEventArgs e) => DismissBanner();

    // ===== Room =====

    // Under the tiles of step 1: the link with its label and message.
    private const double Below = 20 + 27 + 44 + 24;

    /// <summary>The smallest picture, for the lowest window.</summary>
    public const double Tiny = 64;
    private const double Word = 92;

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => Fit();

    /// <summary>The largest tiles that leave every game in sight, and the model in what is left of its column.</summary>
    private void Fit()
    {
        double width = ActualWidth, height = ActualHeight;
        if (width <= 0 || height <= 0)
            return;
        bool low = height < 524, narrow = width < 776;
        Strip.Height = low ? 64 : 88;
        StripText.Visibility = low ? Visibility.Collapsed : Visibility.Visible;
        StripTitle.ToolTip = low ? StripText.Text : null;
        if (Strip.Visibility == Visibility.Visible)
            height -= Strip.Height;

        double second = narrow ? 300 : 332;
        if (Second.Width.Value != second)
        {
            Second.Width = new GridLength(second);
            ShowStep2();
        }
        double first = width - 64 - 60 - second;
        ChooseTitle.FontSize = first < 330 ? 24 : 30;
        Week.Text = _week;
        Week.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        if (Week.DesiredSize.Width > first - 62)
            Week.Text = WeekShort;

        int count = Games.Items.Count;
        Top.Height = new GridLength(low ? 72 : 80);
        double room = height - 32 - Top.Height.Value - Below;
        foreach (var (side, least, line) in new[] { (220.0, 20.0, 264.0), (158, 16, 202), (116, 16, 160), (86, 12, 130), (Tiny, 12, 98) })
        {
            double gap = least, pitch = line;
            int across = Math.Max(1, (int)((first + gap + .5) / (side + gap)));
            // The smallest ones leave no room for names: up to 6 games, three to a line, give them more.
            if (side <= 86 && count <= 6 && across >= 3)
                (across, gap) = (3, Math.Floor((first + gap) / 3) - side);
            // More of them: as many to a line as leave room for a word like "Brookhaven", or it would be cut in two.
            else if (side == Tiny && first >= Word)
            {
                across = Math.Min(across, (int)(first / Word));
                gap = Math.Max(least, Math.Floor((first + least) / across) - side);
            }
            // A second line of a name takes its room from the rows.
            if (Games.Items.OfType<GameTile>().Any(t => t.IsLong(side + gap - 10, side < 100)))
                pitch += side < 100 ? side > Tiny ? 4 : 14 : 20;
            // When not all of them fit, their bar has a place of its own.
            if (side == Tiny && Math.Ceiling(count / (double)across) * pitch > room + 1)
                gap = Math.Max(least, Math.Floor((first - 2) / across) - side);
            double tall = Math.Ceiling(count / (double)across) * pitch;
            if (tall > room + 1 && side > Tiny)
                continue;
            foreach (GameTile tile in Games.Items)
                tile.Lay(side, gap, pitch);
            // The ring of a chosen tile needs 8 around the picture, the gap may give less.
            Games.Margin = new Thickness(-8, 0, -8, 0);
            Games.Padding = new Thickness(2, 0, 14 - least, 0);
            Games.Height = Math.Min(tall, Math.Max(room, pitch));
            break;
        }

        double free = height - 32 - 68 + 14 - 20 - 64 - 40 - 24;
        double scale = Math.Min(Math.Min(1, free / 256), (second + 24) / 344);
        Model.Visibility = scale * 256 < 120 ? Visibility.Collapsed : Visibility.Visible;
        if (scale > 0)
            Model.Unit = 10 * scale;
        PlayButton.Margin = new Thickness(0, Model.Visibility == Visibility.Visible ? 0 : 12, 0, 0);
    }
}

/// <summary>A game of step 1. A click chooses it; its play mark, a double click or Enter plays it.</summary>
public sealed class GameTile : ListBoxItem
{
    private static DependencyProperty Register<T>(string name, T value) => DependencyProperty.Register(name, typeof(T), typeof(GameTile), new FrameworkPropertyMetadata(value));

    public static readonly DependencyProperty SideProperty = Register("Side", 116.0);
    public static readonly DependencyProperty MarkProperty = Register("Mark", 36.0);
    public static readonly DependencyProperty IsSmallProperty = Register("IsSmall", false);
    public static readonly DependencyProperty ArtProperty = Register<Brush?>("Art", null);
    public static readonly DependencyProperty LetterProperty = Register("Letter", "");
    public static readonly DependencyProperty GameNameProperty = Register("GameName", "");

    public double Side => (double)GetValue(SideProperty);
    public double Mark => (double)GetValue(MarkProperty);
    public bool IsSmall => (bool)GetValue(IsSmallProperty);
    public Brush? Art => (Brush?)GetValue(ArtProperty);
    public string Letter => (string)GetValue(LetterProperty);
    public string GameName => (string)GetValue(GameNameProperty);

    public HomeGame Game { get; }
    public event EventHandler? Play;

    public GameTile(HomeGame game)
    {
        Game = game;
        SetValue(LetterProperty, game.Letter);
        SetValue(GameNameProperty, game.Name);
        SetValue(ArtProperty, game.Picture());
        ToolTip = $"{game.Details}\n{game.When}";
        AutomationProperties.SetName(this, $"{game.Name}, {game.When}");
    }

    /// <summary>Its name takes more than a line that wide.</summary>
    public bool IsLong(double wide, bool small)
    {
        var line = new TextBlock { Text = Game.Name }.Styled("Text.H2");
        if (small)
            line.FontSize = 13.5;
        line.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return line.DesiredSize.Width > wide - (small ? 0 : 28);   // The mark of the chosen one goes beside it.
    }

    /// <summary>Picture's side, distance to the next one (the name goes over it, but for the last 10), and height of a row.</summary>
    public void Lay(double side, double gap, double pitch)
    {
        SetValue(SideProperty, side);
        SetValue(MarkProperty, side > 150 ? 44.0 : side > 100 ? 36.0 : side > HomeManual.Tiny ? 32.0 : 28.0);
        SetValue(IsSmallProperty, side < 100);
        // 6 before the picture, which its ring goes into, and the rest after it.
        Padding = new Thickness(6, 8, 4, 0);
        (Width, Height) = (side + gap, pitch);
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_Play") is Button play)
        {
            play.ToolTip = L.F($"Play {Game.Name}");
            AutomationProperties.SetName(play, L.F($"Play {Game.Name}"));
            play.Click += (_, _) => Play?.Invoke(this, EventArgs.Empty);
        }
        if (GetTemplateChild("PART_More") is Button more)
        {
            more.ToolTip = L.T("More options");
            AutomationProperties.SetName(more, $"{Game.Name}: {L.T("More options")}");
            more.Click += (_, _) =>
            {
                if (ContextMenu is not { } menu)
                    return;
                (menu.PlacementTarget, menu.Placement) = (more, System.Windows.Controls.Primitives.PlacementMode.Bottom);
                menu.IsOpen = true;
            };
        }
    }

    protected override void OnMouseDoubleClick(MouseButtonEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        // The buttons on it act on their own first click.
        for (var at = e.OriginalSource as DependencyObject; at is not null and not GameTile; at = at is Visual ? VisualTreeHelper.GetParent(at) : null)
            if (at is Button)
                return;
        if (e.ChangedButton == MouseButton.Left)
            Play?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Play?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }
}
