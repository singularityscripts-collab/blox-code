namespace BloxCode.Core;

/// <summary>What a firework opens into.</summary>
public enum Burst { Ring, Willow, Flower, Heart, Star, Gamepad, Bit }

/// <summary>
/// What moves, and what can be clicked, in the sky of the New Year's Eve style: fireworks, the moon and its twelve
/// grapes, the seven waves, the bottle and midnight itself. It knows nothing about windows: each system's element calls
/// <see cref="Step"/> on its timer, passes the clicks on and paints the rectangles it is given.
/// Sizes are in pixels of the interface, always in steps of 4.
/// </summary>
public sealed class NewYearSky
{
    /// <summary>Milliseconds between two steps.</summary>
    public const int Pace = 80;
    public const int Waves = 7, Grapes = 12;
    private const double Cell = 4;

    /// <summary>The colours of <see cref="Paint"/>, over a night sky and over the sunrise. The last two are Bit's screen and the grapes.</summary>
    public static readonly string[] Night = { "#FFD24A", "#FFF7E0", "#FF7BA5", "#5FE3D0", "#B79CFF", "#FF9A4D", "#9BE36A", "#1A1918", "#A45CFF" };
    public static readonly string[] Sunrise = { "#C77700", "#FFFFFF", "#D92B6A", "#0B7F79", "#7A3FD1", "#D9481A", "#4A8420", "#1A1918", "#7A2BC4" };
    private const int Gold = 0, White = 1, Teal = 3, Green = 6, Grape = 8;

    private readonly Random _random;
    private readonly List<Rocket> _rockets = new();
    private readonly List<(double X, int Age)> _waves = new();
    private int _frame, _quiet = 12, _clicks, _eaten, _jumped, _bottleGone, _wish;
    private DateTime? _midnight;   // When the count now on screen reaches zero.
    private int _counted = -1;
    private int _grand;            // Steps that the big show still has.
    private static int _greeted;   // The year whose real midnight was already celebrated by this program.

    public NewYearSky(int? seed = null)
    {
        _random = seed is { } s ? new Random(s) : new Random();
        _wish = _random.Next(NewYear.Wishes.Length);
    }

    public double Width { get; set; }
    /// <summary>Where the promenade is, from the top.</summary>
    public double Ground { get; set; }
    public double MoonX { get; set; }
    public double MoonY { get; set; }
    /// <summary>Home: fireworks of its own now and then, the bottle, the moon and midnight. Without it, only what is launched.</summary>
    public bool Home { get; set; }
    /// <summary>Nothing may move: what would is left out, and the rest still answers.</summary>
    public bool Still { get; set; }

    /// <summary>Bit has something to say.</summary>
    public event Action<string>? Said;
    /// <summary>The year turned, for real or in a rehearsal.</summary>
    public event Action? Turned;

    /// <summary>The count and the big show go over everything else on the page.</summary>
    public bool Grand => _grand > 0 || _midnight is not null;
    /// <summary>There is something to move.</summary>
    public bool Alive => !Still && (Home || _rockets.Count > 0 || _waves.Count > 0);
    public int Eaten => _eaten;
    public int Jumped => _jumped;
    public int InTheAir => _rockets.Count;

    // ===== Time =====

    public void Step()
    {
        if (Still)
            return;
        _frame++;
        foreach (var rocket in _rockets)
            rocket.Age++;
        _rockets.RemoveAll(r => r.IsOver);
        for (int i = _waves.Count - 1; i >= 0; i--)
            if (_waves[i].Age >= WaveSteps - 1)
                _waves.RemoveAt(i);
            else
                _waves[i] = (_waves[i].X, _waves[i].Age + 1);
        if (_grand > 0)
            _grand--;
        if (!Home)
            return;
        if (_bottleGone > 0)
            _bottleGone--;
        CountDown(NewYear.Now());
        if (!Grand && --_quiet <= 0 && Width > 200 && Ground > 160)
        {
            // Now and then, never in a hurry: it goes on while somebody reads.
            _quiet = _random.Next(22, 48);
            Launch(40 + _random.NextDouble() * (Width - 80), 36 + _random.NextDouble() * Math.Max(8, Ground * .4 - 36), Any());
        }
    }

    /// <summary>Nobody is looking: what was in the air is gone, instead of standing still there until they come back.</summary>
    public void Rest()
    {
        _rockets.Clear();
        _waves.Clear();
        (_grand, _midnight) = (0, null);
    }

    private void CountDown(DateTime now)
    {
        int year = NewYear.Year(now);
        if (_midnight is null && NewYear.Left(now) is { TotalSeconds: <= 10 } left)
            (_midnight, _counted) = (now + left, -1);
        else if (_midnight is null && NewYear.JustTurned(now) && _greeted != year)
            Turn(year);
        if (_midnight is not { } end)
            return;
        int seconds = (int)Math.Ceiling((end - now).TotalSeconds);
        if (seconds <= 0)
        {
            _midnight = null;
            Turn(year);
        }
        else if (seconds != _counted && seconds <= 10)
        {
            _counted = seconds;
            // Each one is there at once and gone before the next: a clock, not a rocket.
            _rockets.Add(new Rocket(Width / 2, Math.Max(80, Ground * .36), 0, Text($"{seconds}", seconds <= 3 ? Gold : White, 16), 0) { Hold = 3, Size = 16 });
        }
    }

    private void Turn(int year)
    {
        if (NewYear.JustTurned(NewYear.Now()))
            _greeted = year;
        Celebrate(year);
        Said?.Invoke(L.F($"Happy {year}!"));
        Turned?.Invoke();
    }

    /// <summary>Forgets that midnight was celebrated. For the tests.</summary>
    public static void ForgetMidnight() => _greeted = 0;

    /// <summary>Ten seconds, and the show: midnight for who can't wait.</summary>
    public void Rehearse()
    {
        if (Still)
            Said?.Invoke(L.F($"Happy {NewYear.Year(NewYear.Now())}!"));
        else if (!Grand)
            (_midnight, _counted) = (NewYear.Now() + TimeSpan.FromSeconds(10), -1);
    }

    /// <summary>The big show: the year written in the sky, and fireworks around it.</summary>
    public void Celebrate(int year)
    {
        if (Still)
            return;
        double middle = Width / 2, high = Math.Max(72, Ground * .45);   // Under the moon.
        _grand = 130;
        Add(middle, high, Text($"{year}", Gold, 20), 0, 20, hold: 64);
        // At most two at a time, and never where the year is: bright, but nothing that flashes.
        var shapes = new[] { Burst.Flower, Burst.Ring, Burst.Heart, Burst.Willow, Burst.Star, Burst.Flower, Burst.Bit, Burst.Gamepad, Burst.Ring, Burst.Heart, Burst.Willow, Burst.Flower };
        for (int i = 0; i < shapes.Length; i++)
        {
            double side = i % 2 == 0 ? .08 + .22 * _random.NextDouble() : .7 + .22 * _random.NextDouble();
            Launch(Width * side, 48 + _random.NextDouble() * Math.Max(8, Ground * .42 - 48), shapes[i], 6 + i * 8);
        }
    }

    // ===== Clicks =====

    /// <summary>Is there something there that answers in a way of its own? For the pointer.</summary>
    public bool IsThing(double x, double y) => Home && !Grand && (OnMoon(x, y) || OnBottle(x, y));

    /// <summary>A click somewhere in the sky.</summary>
    public void Click(double x, double y)
    {
        if (Grand)
            return;
        if (Home && OnBottle(x, y))
        {
            _bottleGone = 560;   // Another one comes in a while.
            Said?.Invoke(L.T(NewYear.Wishes[_wish++ % NewYear.Wishes.Length]));
        }
        else if (Home && OnMoon(x, y))
        {
            _eaten++;
            if (_eaten < Grapes)
                Said?.Invoke(L.F($"Grape {_eaten} of {Grapes}. Make a wish!"));
            else
            {
                _eaten = 0;
                if (!Still)
                    Said?.Invoke(L.T("Twelve grapes! Now count with me…"));
                Rehearse();
            }
        }
        else if (!Still && y < Ground - 24)
        {
            _clicks++;
            Launch(x, y, _clicks % 25 == 0 ? Burst.Bit : _clicks % 10 == 0 ? Burst.Gamepad : _clicks % 5 == 0 ? _clicks % 2 == 0 ? Burst.Star : Burst.Heart : Any());
        }
    }

    private bool OnMoon(double x, double y) => Math.Abs(x - MoonX) <= 44 && Math.Abs(y - MoonY) <= 44;

    /// <summary>Bit jumps one of the seven waves, standing at <paramref name="x"/>.</summary>
    public void Jump(double x)
    {
        if (!Still)
            _waves.Add((x, 0));
        _jumped++;
        if (_jumped < Waves)
        {
            Said?.Invoke(L.F($"Wave {_jumped} of {Waves}"));
            return;
        }
        _jumped = 0;
        Said?.Invoke(L.F($"Seven waves, seven wishes. {NewYear.Year(NewYear.Now())} is all yours!"));
        for (int i = 0; i < Waves; i++)
            Launch(Width * (i + 1) / (Waves + 1), 60 + 28 * (i % 3), i % 2 == 0 ? Burst.Ring : Burst.Flower, i * 5);
    }

    // ===== Fireworks =====

    private Burst Any() => (Burst)_random.Next(3);

    /// <summary>A rocket goes up from the sea and opens at that point.</summary>
    public void Launch(double x, double y, Burst burst, int after = 0)
    {
        if (Still || _rockets.Count > 24)
            return;   // Somebody clicking like mad gets enough of them.
        Add(x, y, Shape(burst), after, (int)Cell, hold: burst is Burst.Heart or Burst.Star or Burst.Gamepad or Burst.Bit ? 10 : 2);
    }

    private void Add(double x, double y, (double, double, int)[] shape, int after, double size, int hold) =>
        _rockets.Add(new Rocket(x, y, Math.Clamp((int)((Ground - y) / 26), 4, 12), shape, after) { From = Ground, Hold = hold, Size = size });

    /// <summary>One firework: it waits, rises, opens, stays a moment, and falls apart.</summary>
    private sealed class Rocket(double x, double y, int rise, (double X, double Y, int Colour)[] sparks, int wait)
    {
        private static readonly double[] Opening = { .3, .55, .75, .88, .96, 1 };
        private const int Falling = 9;

        public int Age { get; set; } = -wait;
        public double From { get; init; }
        public int Hold { get; init; }
        public double Size { get; init; } = Cell;
        private int Opened => rise == 0 ? 0 : Opening.Length;   // A number of the count is just there.
        public bool IsOver => Age >= rise + Opened + Hold + Falling;

        public void Paint(Action<double, double, double, double, int> fill)
        {
            if (Age < 0)
                return;
            if (Age < rise)
            {
                double t = (Age + 1.0) / rise, up = From + (y - From) * (1 - (1 - t) * (1 - t));
                fill(Snap(x), Snap(up), Cell, Cell * 2, White);
                fill(Snap(x), Snap(up) + Cell * 2, Cell, Cell * (1 + Age % 2), Gold);
                return;
            }
            int age = Age - rise, falling = age - Opened - Hold;
            double wide = age < Opened ? Opening[age] : 1;
            for (int i = 0; i < sparks.Length; i++)
            {
                // They go out one after another, in an order that only looks random.
                if (falling >= 0 && (i * 7 + 3) % Falling <= falling)
                    continue;
                var (sx, sy, colour) = sparks[i];
                double size = falling > 4 && Size > Cell ? Size / 2 : Size;
                fill(Snap(x + sx * wide), Snap(y + sy * wide + (falling > 0 ? falling * falling * .7 : 0)), size, size, colour);
            }
        }
    }

    private static double Snap(double value) => Math.Floor(value / Cell) * Cell;

    private (double, double, int)[] Shape(Burst burst)
    {
        int colour = _random.Next(Green + 1), other = (colour + 1 + _random.Next(Green)) % (Green + 1);
        return burst switch
        {
            Burst.Ring => Circle(18, 52, colour).Concat(Circle(9, 26, other)).ToArray(),
            Burst.Flower => Circle(8, 56, colour).Concat(Circle(8, 40, colour)).Concat(Circle(8, 24, White)).Concat(Circle(16, 48, other, .2)).ToArray(),
            // Long arms that hang: the gold ones that close a show.
            Burst.Willow => Enumerable.Range(0, 11).SelectMany(i => Enumerable.Range(1, 5).Select(j =>
                ((i - 5) * 2.6 * j, -26 * Math.Cos((i - 5) * .22) + Math.Pow(Math.Abs(i - 5), .6) * j * 1.5 + j * j * 1.6, j < 2 ? White : Gold))).ToArray(),
            Burst.Heart => Picture(HeartRows, 8),
            Burst.Star => Picture(StarRows, 8),
            Burst.Gamepad => Picture(GamepadRows, 6),
            _ => Picture(BitRows, 6),
        };
    }

    private static IEnumerable<(double, double, int)> Circle(int count, double radius, int colour, double turned = 0) =>
        Enumerable.Range(0, count).Select(i => (i * Math.Tau / count + turned) is var a ? (Math.Cos(a) * radius, Math.Sin(a) * radius, colour) : default);

    private static (double, double, int)[] Picture(string[] rows, double apart) =>
        rows.SelectMany((row, y) => row.Select((c, x) => ((x - (row.Length - 1) / 2.0) * apart, (y - (rows.Length - 1) / 2.0) * apart, c - '0')))
            .Where(p => p.Item3 >= 0).ToArray();   // A dot, which is nothing, comes before '0'.

    private static readonly string[] HeartRows = { ".22.22.", "2112222", "2122222", "2222222", ".22222.", "..222..", "...2..." };
    private static readonly string[] StarRows = { "....0....", "....0....", "...010...", "000111000", ".0011100.", "..01110..", "..00.00..", ".00...00." };
    private static readonly string[] GamepadRows = { "..444444444..", ".44444444444.", "4441444442444", "4411144434544", "4441444446444", "4444444444444", "444.......444", ".4.........4." };
    private static readonly string[] BitRows =
    {
        ".....00.....", ".....55.....", ".5555555555.", "555555555555", "557777777755", "557117711755", "557117711755", "557777777755", "557771177755",
        "555555555555", ".5555555555.", "..55....55..",
    };

    /// <summary>Digits 3 wide and 5 tall.</summary>
    private static readonly string[] Digits =
    {
        "111101101101111", "010110010010111", "111001111100111", "111001111001111", "101101111001001",
        "111100111001111", "111100111101111", "111001001010010", "111101111101111", "111101111001111",
    };

    internal static (double, double, int)[] Text(string digits, int colour, double size) =>
        digits.SelectMany((c, n) => Digits[c - '0'].Select((on, i) => (On: on == '1',
                X: (n * 4 + i % 3 - (digits.Length * 4 - 1) / 2.0) * size, Y: (i / 3 - 2.5) * size)))
            .Where(p => p.On).Select(p => (p.X, p.Y, colour)).ToArray();

    // ===== The sea =====

    private const int WaveSteps = 14;
    private const double BottleWide = 28, BottleTall = 12;

    /// <summary>It comes from the right, a step at a time, and begins again before the sign.</summary>
    private (double X, double Y) Bottle
    {
        get
        {
            double from = Width - 72, way = Math.Max(1, from - 560);
            return (Snap(from - (way * .3 + _frame / 4) % way), Ground - 28 + (_frame / 8 % 2) * Cell);
        }
    }

    private bool HasBottle => Home && _bottleGone == 0 && Width > 700;
    private bool OnBottle(double x, double y) =>
        HasBottle && Bottle is var b && x >= b.X - 8 && x <= b.X + BottleWide + 8 && y >= b.Y - 10 && y <= b.Y + BottleTall + 10;

    /// <summary>Everything that isn't part of the still scene, as rectangles: x, y, width, height and which colour.</summary>
    public void Paint(Action<double, double, double, double, int> fill)
    {
        if (HasBottle)
        {
            var (x, y) = Bottle;
            fill(x, y + 4, 20, 8, Teal);
            fill(x + 4, y, 12, 4, Teal);
            fill(x + 4, y + 4, 8, 4, White);   // The message.
            fill(x + 20, y + 4, 4, 4, Teal);
            fill(x + 24, y + 4, 4, 4, Gold);   // The cork.
        }
        foreach (var (x, age) in _waves)
        {
            // It comes from the right, passes under him and breaks on the left.
            double at = Snap(x + 150 - age * 24), tall = age < 3 ? age * 4 + 4 : age > WaveSteps - 4 ? (WaveSteps - age) * 4 : 16;
            fill(at, Ground - tall, 56, tall, Teal);
            fill(at + 8, Ground - tall - 4, 32, 4, White);
            fill(at - 4, Ground - tall, 12, 4, White);
        }
        if (Home)
            for (int i = 0; i < _eaten; i++)
            {
                // Around the moon like the hours of a clock, from twelve on.
                double a = i * Math.Tau / Grapes - Math.PI / 2, gx = Snap(MoonX + Math.Cos(a) * 60 - 4), gy = Snap(MoonY + Math.Sin(a) * 60 - 4);
                fill(gx, gy, 8, 8, Grape);
                fill(gx + 4, gy, 4, 4, White);
            }
        foreach (var rocket in _rockets)
            rocket.Paint(fill);
    }
}
