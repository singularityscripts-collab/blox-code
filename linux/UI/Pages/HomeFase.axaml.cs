using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using BloxCode.Core;

namespace BloxCode.Linux.UI.Pages;

/// <summary>Home in "Fase do Bit": the start of a level.</summary>
public partial class HomeFase : HomePage
{
    private const double Header = 52;   // The shell's own strip of sky, over this page.
    private string _week = "";
    private HomeBanner? _banner;

    public HomeFase(MainWindow window) : base(window)
    {
        InitializeComponent();
        Localizer.Apply(this);
        SizeChanged += (_, _) => Fit();
        Under.SizeChanged += (_, _) => PlaceStones();
        Start();
        StartNewYear();
    }

    protected override TextBox LinkBox => LinkInput;
    protected override TextBlock LinkNote => LinkText;
    protected override Button PinLink => PinButton;
    protected override Control FirstFocus => PlayButton;

    // ===== The games =====

    // The sky holds eight: the others come with the button over them.
    private const int InSight = 8;
    private IReadOnlyList<HomeGame> _games = Array.Empty<HomeGame>();
    private int _part;

    protected override void ShowGames(IReadOnlyList<HomeGame> games, string week)
    {
        _week = week;
        // Pinned or unpinned just now, not only on another part.
        var flags = _games.Where(g => g.Pinned).Select(g => g.Info.PlaceId).ToList();
        _games = games;
        int parts = Math.Max(1, (games.Count + InSight - 1) / InSight);
        _part = Math.Min(_part, parts - 1);
        MoreGames.IsVisible = parts > 1;
        MoreGames.Content = L.F($"More games ({_part + 1} of {parts})");
        using var isles = Motion.Rebuilding(Isles, i => (i as GameIsle)?.Place, new Vector(0, 12), travels: true);
        Isles.Children.Clear();
        foreach (var game in games.Skip(_part * InSight).Take(InSight))
        {
            var isle = new GameIsle(game, IsLoaded && flags.Contains(game.Info.PlaceId) != game.Pinned) { ContextFlyout = MenuFor(game) };
            isle.Click += (_, _) => Play(game);
            Isles.Children.Add(isle);
        }
        if (games.Count == 0)
            Isles.Children.Add(new GameIsle(null) { IsHitTestVisible = false, Focusable = false });
        Fit();
    }

    private void OnMoreGames(object? sender, RoutedEventArgs e)
    {
        _part = (_part + 1) * InSight < _games.Count ? _part + 1 : 0;
        ShowGames(_games, _week);
    }

    private void OnPlay(object? sender, RoutedEventArgs e) => OpenRoblox();

    /// <summary>He hops while the pointer is on the sign; otherwise he stands, and nothing on the page moves.</summary>
    private void OnSignEnter(object? sender, PointerEventArgs e) => Bit.IsAnimated = Store.Settings.AnimateMascot;
    private void OnSignLeave(object? sender, PointerEventArgs e) => Bit.IsAnimated = false;

    // ===== Underground =====

    protected override void ShowLink() => LinkButton.IsEnabled = Link != LinkState.Wrong;

    protected override void OnLinkEnter() => PlayLink();
    private void OnOpenLink(object? sender, RoutedEventArgs e)
    {
        // With nothing pasted yet it shows where the link goes.
        if (Link == LinkState.Valid)
            PlayLink();
        else
            LinkBox.Focus();
    }

    protected override void ShowBanner(HomeBanner? banner, int more)
    {
        _banner = banner;
        Notice.IsVisible = banner is not null;
        if (banner is not null)
        {
            NoticeTitle.Text = banner.Title;
            NoticeText.Text = banner.Text;
            ToolTip.SetTip(NoticeText, banner.Text);
            NoticeAction.Content = banner.Action;
            NoticeAction.IsVisible = banner.Action is not null;
            NoticeCommand.Text = banner.Command;
            NoticeRun.IsVisible = banner.Command is not null;
            NoticeCopy.Content = L.T("Copy");
            NoticeNext.Content = L.F($"{more} more");
            NoticeNext.IsVisible = more > 0;
        }
        Fit();
    }

    private void OnNoticeAction(object? sender, RoutedEventArgs e) => _banner?.Act?.Invoke();
    private void OnNoticeNext(object? sender, RoutedEventArgs e) => NextBanner();
    private void OnNoticeCopy(object? sender, RoutedEventArgs e)
    {
        if (_banner?.Command is { } command)
            CopyCommand(NoticeCopy, command);
    }

    // ===== Room =====

    /// <summary>Everything stands on the ground, a fixed height above the window's bottom, on steps of 4.</summary>
    private void Fit()
    {
        double width = Math.Floor(Bounds.Width), window = WindowHeight;
        if (width <= 0 || window <= 0)
            return;
        bool low = window < 620, tight = low || width < 1000;
        Week.Text = low ? WeekShort : _week;   // The whole of it would go over the moon.
        double ground = Step(window - Header - (low ? 188 : 224));
        Scene.Ground = ground;
        Scene.Sun = tight ? 400 : Isles.Children.Count > 2 ? 480 : 704;   // Never behind the games.

        // Bit and the sign.
        double unit = tight ? 6 : 8;
        Bit.Unit = unit;
        Put(Bit, 92, ground - 20 * unit);
        double x = tight ? 204 : 236, wide = tight ? 240 : 272, tall = tight ? 84 : 100;
        (PlayButton.Width, PlayButton.Height) = (wide, tall);
        PlayText.FontSize = tight ? 48 : 64;
        PlayText.LineHeight = tight ? 42 : 52;
        Put(PlayButton, x, ground - 48 - tall);
        Put(Post1, x + 16, ground - 56);
        Put(Post1Shade, x + 28, ground - 56);
        Put(Post2, x + wide - 32, ground - 56);
        Put(Post2Shade, x + wide - 20, ground - 56);

        FitNewYear(ground);
        PlaceIsles(tight ? 464 : 556, width - (tight ? 24 : 40), ground, low);
        MoreGames.Height = low ? 24 : 32;
        MoreGames.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Put(MoreGames, Step(width - (tight ? 24 : 40) - MoreGames.DesiredSize.Width), low ? 0 : 12);

        // Under the grass: the link, and the notice beside it.
        Under.Margin = new Thickness(40, ground + (low ? 18 : 40), 40, 0);
        bool notice = Notice.IsVisible;
        var columns = Under.ColumnDefinitions;
        columns[0].Width = notice ? new GridLength(width < 900 ? 320 : width < 1000 ? 380 : 456) : new GridLength(1, GridUnitType.Star);
        columns[0].MaxWidth = notice ? double.PositiveInfinity : 640;
        columns[1].Width = new GridLength(notice ? width < 1000 ? 40 : 80 : 0);
        Notice.MaxWidth = 640;
        Notice.HorizontalAlignment = width > 1300 ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        PlaceStones();
    }

    private void PlaceStones()
    {
        Scene.Free = Under.Margin.Top + Under.Bounds.Height + 8;
        Scene.FreeEnd = Bounds.Height - 4;
    }

    private sealed record Size3(double Side, double Wide, double Tall, double Text, double Low, double High, double Apart);

    // The smaller an island, the more of them fit: 1 or 2 games, up to 6, up to 8.
    private static readonly Size3[] Sizes =
    {
        new(136, 176, 44, 22, 116, 180, 56), new(88, 128, 36, 18, 92, 248, 56), new(72, 100, 32, 18, 68, 188, 36),
    };
    // The same, thicker, for names that take two lines.
    private static readonly Size3[] Thick =
    {
        new(136, 176, 60, 22, 116, 180, 56), new(88, 128, 52, 18, 92, 264, 56), new(64, 100, 48, 18, 72, 200, 36),
    };

    private void PlaceIsles(double left, double right, double ground, bool low)
    {
        int count = Isles.Children.Count;
        int size = count <= 2 ? 0 : low || count > 6 ? 2 : 1;
        if (right > 1260 && size > 0 && Fits(size - 1))
            size--;
        var s = Of(size);
        bool rows = Rows(size) > 1;
        // Two large islands stand one higher than the other; anything else is in rows.
        double first = low && size == 0 ? 68 : s.Low, second = size == 0 && rows ? s.Low + s.Side + s.Tall + 44 : low && size == 0 ? 116 : s.High;
        int across = Across(size);
        double step = across == 1 ? 0 : Math.Min(s.Wide + s.Apart, Step((right - left - s.Wide) / (across - 1)));
        double x0 = Step(left + (right - left - step * (across - 1) - s.Wide) / 2);
        for (int i = 0; i < count; i++)
        {
            int column = i % across, row = i / across;
            double up = size == 0 && !rows ? column % 2 == 0 ? first : second
                : (rows ? row == 0 ? second : first : (first + second) / 2) + (column % 2 == 1 ? 8 : 0);
            var isle = (GameIsle)Isles.Children[i];
            isle.Lay(s.Side, s.Wide, s.Tall, s.Text, (uint)(3 + i * 5));
            Put(isle, x0 + column * step, Step(ground - up) - s.Side);
        }

        int Across(int of) => count <= 2 ? count : of == 2 ? count <= 6 ? Math.Min(3, count) : 4 : of == 1 && count > 6 ? 4 : Math.Min(3, count);
        Size3 Of(int which)
        {
            var z = Wider(Sizes[which]);
            return Isles.Children.OfType<GameIsle>().Any(i => i.IsLong(z.Wide, z.Text)) ? Wider(Thick[which]) : z;
        }
        // Three to a line have the room of four.
        Size3 Wider(Size3 z) => count <= 6 && z.Wide < 128 ? z with { Wide = 128, Apart = 20 } : z;
        int Rows(int of) => (count + Across(of) - 1) / Across(of);
        bool Fits(int of)
        {
            var z = Of(of);
            int n = Across(of);
            double top = of == 0 && Rows(of) > 1 ? z.Low + z.Side + z.Tall + 44 : z.High;
            return Rows(of) <= 2 && n * z.Wide + (n - 1) * 20 <= right - left && ground - top - z.Side - 8 >= 20;
        }
    }

    private static double Step(double value) => Math.Floor(value / 4) * 4;

    private static void Put(Control element, double x, double y)
    {
        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
    }
}

/// <summary>A game standing on a piece of ground in the air; one click plays it. Without a game, the place where one will be.</summary>
public sealed class GameIsle : Button
{
    private readonly HomeGame? _game;
    private readonly bool _flag;
    private Isle? _parts;
    private (double Side, double Wide, double Tall, double Text, uint Seed) _size = (88, 128, 36, 18, 3);

    /// <param name="flag">It was just pinned or unpinned: its flag goes up or down.</param>
    public GameIsle(HomeGame? game, bool flag = false)
    {
        (_game, _flag) = (game, flag);
        if (game is null)
            return;
        ToolTip.SetTip(this, $"{game.Details}\n{game.When}");
        AutomationProperties.SetName(this, L.F($"Play {game.Name}"));
    }

    public long? Place => _game?.Info.PlaceId;
    public bool Pinned => _game?.Pinned == true;

    /// <summary>The picture's side, the island's width and height, and how large its name is.</summary>
    public void Lay(double side, double wide, double tall, double text, uint seed)
    {
        // "Your games show up here" is longer than a name.
        _size = _game is null ? (side, 256, tall, 20, seed) : (side, wide, tall, text, seed);
        Width = _size.Wide;
        Height = side + tall + 16;
        if (_game is null)
            Margin = new Thickness((wide - _size.Wide) / 2, 0, 0, 0);
        Arrange();
    }

    /// <summary>Its name doesn't fit in one line of an island that wide.</summary>
    public bool IsLong(double wide, double text)
    {
        if (_game is null)
            return false;
        var line = new TextBlock { Text = _game.Name, FontFamily = (FontFamily)Application.Current!.FindResource("Font.Label")!, FontSize = text };
        line.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return line.DesiredSize.Width > wide - 12;
    }

    protected override Type StyleKeyOverride => typeof(GameIsle);

    private sealed record Isle(IsleArt Art, Rectangle Picture, TextBlock Letter, TextBlock Name, Button More);

    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _parts = new Isle(e.NameScope.Get<IsleArt>("PART_Art"), e.NameScope.Get<Rectangle>("PART_Picture"), e.NameScope.Get<TextBlock>("PART_Letter"), e.NameScope.Get<TextBlock>("PART_Name"),
            e.NameScope.Get<Button>("PART_More"));
        ToolTip.SetTip(_parts.More, L.T("More options"));
        AutomationProperties.SetName(_parts.More, L.T("More options"));
        _parts.More.Click += (sender, args) =>
        {
            args.Handled = true;   // Or it would be a click on the island too, and play.
            ContextFlyout?.ShowAt((Control)sender!);
        };
        Motion.Pop(_parts.More, new Vector(0, -8));
        Arrange();
        if (_flag)
            _parts.Art.MoveFlag();
        ShowPicture(_parts.Picture);
    }

    private async void ShowPicture(Rectangle picture)
    {
        if (_game is not null && await _game.PictureAsync() is { } bitmap)
            picture.Fill = HomeGame.Paint(bitmap);
    }

    private void Arrange()
    {
        if (_parts is not var (art, picture, letter, name, more))
            return;
        var (side, wide, tall, text, seed) = _size;
        art.Set(side, tall, seed, Pinned, empty: _game is null);
        picture.Width = picture.Height = side - 8;
        picture.Margin = new Thickness(0, 4, 0, 0);
        letter.Text = _game?.Letter ?? "";
        letter.FontSize = side > 100 ? 72 : side > 80 ? 48 : 40;
        letter.Height = letter.LineHeight = letter.FontSize;
        letter.Margin = new Thickness(0, Math.Round((side - letter.FontSize) / 2), 0, 0);
        name.Text = _game?.Name ?? L.T("Your games show up here");
        name.FontSize = text;
        // A long one goes on under itself, and is cut only after that.
        bool two = IsLong(wide, text);
        name.TextWrapping = two ? TextWrapping.Wrap : TextWrapping.NoWrap;
        name.LineHeight = two ? text : text + 2;
        double lines = two ? 2 * name.LineHeight : name.LineHeight;
        name.MaxHeight = lines;
        name.Margin = new Thickness(6, side + (tall + 8 - lines) / 2 - 1, 6, 0);
        more.Margin = new Thickness(side - 8 - 32 - 8, 8, 0, 0);
    }
}

/// <summary>The island of a <see cref="GameIsle"/> and the frame its picture is in.</summary>
public sealed class IsleArt : ThemedElement
{
    public static readonly StyledProperty<bool> IsLitProperty = AvaloniaProperty.Register<IsleArt, bool>(nameof(IsLit));

    static IsleArt() => AffectsRender<IsleArt>(IsLitProperty);

    private double _side, _tall;
    private uint _seed;
    private bool _pinned, _empty;
    private bool _moving;   // Its flag, and how far below the top of the pole that is.
    private double _low;

    public IsleArt() => RenderOptions.SetEdgeMode(this, EdgeMode.Aliased);

    /// <summary>The pointer is on it.</summary>
    public bool IsLit { get => GetValue(IsLitProperty); set => SetValue(IsLitProperty, value); }

    public void Set(double side, double tall, uint seed, bool pinned, bool empty)
    {
        (_side, _tall, _seed, _pinned, _empty) = (side, tall, seed, pinned, empty);
        InvalidateVisual();
    }

    /// <summary>The flag goes up its pole, or down and away with it.</summary>
    public void MoveFlag() => Motion.Run(this, 0, 200, t =>
    {
        _moving = t < 1;
        _low = _moving ? Motion.Step(12 * (_pinned ? 1 - t : t)) : 0;
        InvalidateVisual();
    });

    public override void Render(DrawingContext dc)
    {
        double w = Bounds.Width, x = Math.Floor((w - _side) / 2);
        var s = new Scenery(dc, Paint);
        s.Isle(0, _side, w, _tall, _seed);
        if (_empty)
        {
            // A frame of dashes where the first picture goes.
            for (double i = 0; i < _side; i += 16)
            {
                double dash = Math.Min(8, _side - i);
                s.Fill(x + i, 0, dash, 4, "Brush.Ink");
                s.Fill(x + i, _side - 4, dash, 4, "Brush.Ink");
                s.Fill(x, i, 4, dash, "Brush.Ink");
                s.Fill(x + _side - 4, i, 4, dash, "Brush.Ink");
            }
            return;
        }
        string frame = IsLit ? "Scene.Petal" : "Brush.Ink";
        s.Fill(x + 4, 0, _side - 8, _side, frame);
        s.Fill(x, 4, _side, _side - 4, frame);
        s.Fill(x + 4, 4, _side - 8, _side - 8, "Brush.SurfaceAlt");
        if (_pinned || _moving)
        {
            // A little flag in the grass, beside the picture.
            s.Fill(4, _side - 20, 4, 20, "Brush.Ink");
            s.Fill(8, _side - 20 + _low, 8, 8, "Scene.Petal");
        }
    }
}
