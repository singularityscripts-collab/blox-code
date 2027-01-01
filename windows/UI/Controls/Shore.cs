using System.Windows.Media;

namespace BloxCode.UI;

/// <summary>
/// The level's scenery on New Year's Eve: the Sugarloaf with its cable car, the sea, a palm tree with lights wound
/// around it and the waves of Copacabana's promenade. Like <see cref="Scenery"/>, which it paints with: plain
/// rectangles in steps of 4, the same every time. What moves over it is <see cref="FireworkSky"/>.
/// </summary>
internal static class Shore
{
    private static readonly Brush[] Bulbs =
    {
        BitMascot.Frozen(Color.FromRgb(0xFF, 0xD2, 0x4A)), BitMascot.Frozen(Color.FromRgb(0xFF, 0x7B, 0xA5)),
        BitMascot.Frozen(Color.FromRgb(0x5F, 0xE3, 0xD0)), BitMascot.Frozen(Color.FromRgb(0xB7, 0x9C, 0xFF)),
    };

    private static readonly Brush[] NightLeaves = Leaves(0x2F7D5B, 0x1F5E4B, 0x153F3C), DayLeaves = Leaves(0x6FA64A, 0x4C8548, 0x35623F);

    private static Brush[] Leaves(params int[] colours) =>
        colours.Select(c => BitMascot.Frozen(Color.FromRgb((byte)(c >> 16), (byte)(c >> 8), (byte)c))).ToArray();

    private static double Step(double value) => Math.Floor(value / 4) * 4;

    public static void Home(Scenery s, double w, double h, double g, double sun)
    {
        double sea = g - 44;
        Sky(s, w, sea, g > 340 ? .4 : .3);
        s.Stars(w, 24, sea * .7);
        Moon(s, sun, Math.Min(68, g / 4));
        s.Hills(w, sea, Math.Min(72, g * .18), 1.2, 120, "Scene.Hill1");
        Sugarloaf(s, w * .8, sea, Math.Min(1, g / 420));
        Sea(s, 0, w, sea, 44, sun);
        Palm(s, 72, g, 1, g > 340 ? 48 : 16);
        for (double x = 528; x < w - 40; x += 212)
            Flowers(s, x, g);
        s.Fill(0, g, w, h - g, "Scene.Soil");
        Promenade(s, 0, g, w);
    }

    public static void Band(Scenery s, double w, double h, double words)
    {
        double sea = h - 20;
        Sky(s, w, sea, .35);
        s.Stars(w, 44, sea - 24, Math.Max(w * .5, words + 8));   // Not behind the title and its words.
        s.Hills(w, sea, 36, 2, 110, "Scene.Hill1");
        // Smaller in a low window, or it would stand behind the tabs; and none when the words need its place.
        double scale = h < 140 ? .26 : .42;
        if (words < w - 388 - 316 * scale)
            Sugarloaf(s, w - 380, sea, scale);
        Sea(s, 0, w, sea, 20, double.NaN);
        if (h >= 140)   // Lower than that its leaves would be behind the window's buttons.
            Palm(s, w - 60, h, .5, 0);
    }

    public static void Opening(Scenery s, double w, double h, double g, double grown)
    {
        double sea = g - 24;
        Sky(s, w, sea, .3);
        s.Stars(w, 40, 110);
        s.Hills(w, sea, 48, .4, 70, "Scene.Hill1");
        Sugarloaf(s, 330, sea, .6);
        Sea(s, 0, w, sea, 24, double.NaN);
        // The string of lights that comes on as Roblox arrives.
        Garland(s, 0, w, 44, Math.Min(w, grown));
        s.Fill(0, g, w, h - g, "Scene.Soil");
        s.Fill(0, g, w, 8, "Scene.SoilTop");
        Promenade(s, 0, g, Math.Min(w, grown));
    }

    /// <summary>From the colour over everything to the one at the horizon, in strips that run into each other.</summary>
    private static void Sky(Scenery s, double w, double bottom, double plain)
    {
        const int strips = 5;
        Color high = s.Colour("Scene.Sky1"), low = s.Colour("Scene.Sky2");
        s.Fill(0, 0, w, bottom, "Scene.Sky1");
        double from = Step(bottom * plain), tall = Math.Max(8, Step((bottom - from) / strips));
        for (int i = 0; i < strips; i++)
        {
            var shade = BitMascot.Frozen(BitMascot.Mix(high, low, (i + 1.0) / strips));
            double y = from + i * tall;
            s.Fill(0, y, w, (i == strips - 1 ? bottom : y + tall) - y, shade);
            for (double x = i % 2 * 8; x < w; x += 16)
                s.Fill(x, y - 4, 8, 4, shade);
        }
    }

    private static void Moon(Scenery s, double x, double y)
    {
        // A halo that lights the sky a little, and the seas of the moon.
        s.Blob(x, y, 56, 56, 8, BitMascot.Frozen(BitMascot.Mix(s.Colour("Scene.Sky1"), s.Colour("Scene.Sun"), .14)));
        s.Blob(x, y, 40, 40, 8, "Scene.Sun");
        if (!ThemeManager.IsDark)
            return;
        var shade = BitMascot.Frozen(BitMascot.Mix(s.Colour("Scene.Sun"), s.Colour("Scene.Sky2"), .18));
        s.Fill(x - 16, y - 16, 16, 8, shade);
        s.Fill(x - 24, y - 8, 16, 8, shade);
        s.Fill(x + 8, y + 8, 16, 8, shade);
        s.Fill(x + 12, y - 20, 8, 8, shade);
        s.Fill(x - 8, y + 20, 8, 4, shade);
    }

    /// <summary>The Sugarloaf and the Urca hill, with the cable car between them and the lights of the city at their feet.</summary>
    private static void Sugarloaf(Scenery s, double x, double sea, double scale)
    {
        x = Step(x);
        double tall = Step(168 * scale), wide = Step(76 * scale), low = Step(72 * scale), broad = Step(104 * scale), urca = x - Step(212 * scale);
        double u = scale < .7 ? 4 : 8;
        s.Blob(urca, sea, broad, low, u, "Scene.Hill2");
        s.Blob(x, sea, wide, tall, u, "Scene.Hill2");
        var wire = BitMascot.Frozen(BitMascot.Mix(s.Colour("Scene.Hill2"), s.Colour("Scene.Sun"), .35));
        double x1 = urca + 8, y1 = sea - low, x2 = x - 8, y2 = sea - tall;
        int steps = (int)((x2 - x1) / 8);
        for (int i = 0; i < steps; i++)
        {
            double t = (double)i / steps, sag = 20 * scale * t * (1 - t);
            s.Fill(x1 + i * 8, Step(y1 + (y2 - y1) * t + sag), 8, scale < .7 ? 2 : 4, wire);
            if (i == steps / 2)
                s.Fill(x1 + i * 8, Step(y1 + (y2 - y1) * t + sag) + 4, scale < .7 ? 8 : 16, scale < .7 ? 4 : 8, Bulbs[0]);
        }
        if (!ThemeManager.IsDark)
            return;
        for (double at = urca - broad, i = 0; at < x + wide; at += 20, i++)
            s.Fill(Step(at), sea - 4 - 4 * (i * 7 % 3), 4, 4, Bulbs[i % 4 == 3 ? 1 : 0]);
    }

    private static void Sea(Scenery s, double x, double w, double top, double tall, double moon)
    {
        s.Fill(x, top, w, tall, "Scene.SoilTop");
        var glint = BitMascot.Frozen(BitMascot.Mix(s.Colour("Scene.SoilTop"), Colors.White, .2));
        for (double y = top + 4, row = 0; y < top + tall - 4; y += 8, row++)
            for (double at = x + row * 52 % 90; at < x + w; at += 92 + 24 * (row % 3))
                s.Fill(Step(at), y, 20, 4, glint);
        if (double.IsNaN(moon))
            return;
        var path = BitMascot.Frozen(BitMascot.Mix(s.Colour("Scene.SoilTop"), s.Colour("Scene.Sun"), .6));
        for (double y = top, row = 0; y < top + tall; y += 8, row++)
            s.Fill(moon - 28 + 8 * (row % 2), y, 48 - 8 * (row % 3), 4, path);
    }

    /// <summary>A coconut palm. <paramref name="k"/> is its scale, <paramref name="up"/> what its trunk is taller by.</summary>
    private static void Palm(Scenery s, double x, double ground, double k, double up)
    {
        double tall = Step(150 * k + up), u = k < 1 ? 4 : 8;
        var leaves = ThemeManager.IsDark ? NightLeaves : DayLeaves;
        double Lean(double t) => Step(28 * k * t * t);   // It leans towards the sea, more and more.
        for (double y = 0; y < tall; y += u)
        {
            double at = x + Lean(y / tall), wide = k < 1 ? 8 : y < 16 ? 20 : 12;
            s.Fill(at - wide / 2, ground - y - u, wide, u, "Scene.Trunk");
            s.Fill(at + wide / 2 - 4, ground - y - u, 4, u, "Scene.TrunkShade");
        }
        // Lights wound around it.
        for (double y = 20 * k, i = 0; y < tall - 8; y += 16 * k, i++)
            s.Fill(Step(x + Lean(y / tall) - 6 * k + i % 3 * 4 * k), Step(ground - y), 4, 4, Bulbs[(int)i % Bulbs.Length]);

        double cx = x + Lean(1), cy = ground - tall;
        foreach (var (dx, rise, drop, length, shade) in Fronds)
            for (int i = 0; i < length; i++)
            {
                double at = Step(cx + dx * i * 8 * k), y = Step(cy + (-rise * i + drop * i * i) * k);
                s.Fill(at - u / 2, y, u + 4 * k, u, leaves[shade]);
                if (i > 1)   // The leaflets hang from it, shorter towards the tip.
                    s.Fill(at - u / 2 + (i % 2) * 4 * k, y + u, 4, Math.Max(4, Step((length - i + 4) * 2 * k)), leaves[Math.Min(2, shade + 1)]);
            }
        s.Fill(cx - 8 * k, cy + 4 * k, 8 * k, 8 * k, "Scene.TrunkShade");
        s.Fill(cx + 4 * k, cy + 8 * k, 8 * k, 8 * k, "Scene.Trunk");
    }

    // Which way, how steeply it starts, how fast it bends down, how many pieces, which green.
    private static readonly (double, double, double, int, int)[] Fronds =
    {
        (-1, 3, 1.1, 10, 2), (1, 3, 1.1, 10, 2), (-.8, 8, 1, 11, 1), (.8, 8, 1, 11, 1), (-1, 6, .7, 12, 0), (1, 6, .7, 12, 0), (.25, 9, .9, 8, 1), (-.3, 9, .9, 8, 0),
    };

    /// <summary>White flowers, for the sea.</summary>
    private static void Flowers(Scenery s, double x, double ground)
    {
        var leaves = ThemeManager.IsDark ? NightLeaves : DayLeaves;
        foreach (var (dx, tall) in new[] { (0, 12), (8, 20), (16, 12) })
        {
            s.Fill(x + dx, ground - tall, 4, tall, leaves[0]);
            s.Fill(x + dx - 4, ground - tall - 4, 12, 4, "Scene.Flower2");
            s.Fill(x + dx, ground - tall - 8, 4, 12, "Scene.Flower2");
            s.Fill(x + dx, ground - tall - 4, 4, 4, "Scene.Petal");
        }
    }

    /// <summary>The promenade's edge: white stone with the black wave of Copacabana, 16 tall.</summary>
    public static void Promenade(Scenery s, double x, double y, double width)
    {
        s.Fill(x, y, width, 16, "Scene.Grass1");
        double from = 0;
        int last = Crest(0);
        for (double at = 4; ; at += 4)
        {
            int crest = at < width ? Crest((int)(at / 4)) : int.MinValue;
            if (crest == last)
                continue;
            s.Fill(x + from, y + 8 + 4 * last, Math.Min(at, width) - from, 4, "Scene.Grass2");
            (from, last) = (at, crest);
            if (at >= width)
                return;
        }
    }

    private static int Crest(int column) => (int)Math.Round(1.2 * Math.Sin(column * Math.Tau / 14));

    /// <summary>A string of lights across; only what is before <paramref name="lit"/> is on.</summary>
    private static void Garland(Scenery s, double x, double w, double y, double lit)
    {
        const double swag = 120;
        var off = BitMascot.Frozen(BitMascot.Mix(s.Colour("Scene.Sky1"), s.Colour("Brush.OnFrame"), .3));
        for (double at = 0; at < w; at += 8)
        {
            double t = at % swag / swag, sag = Step(y + 56 * t * (1 - t));
            s.Fill(x + at, sag, 8, 4, "Brush.Ink");
            if (at % 24 == 8)
                s.Fill(x + at, sag + 4, 8, 8, at < lit ? Bulbs[(int)(at / 24) % Bulbs.Length] : off);
        }
    }

    /// <summary>A piece of the promenade in the air, with lights hanging from it.</summary>
    public static void Isle(Scenery s, double x, double y, double width, double tall)
    {
        double inset = width >= 150 ? 12 : 8;
        // At night a little lighter than the sea, or it would be lost in the sky.
        var body = BitMascot.Frozen(BitMascot.Mix(s.Colour("Scene.Soil"), s.Colour("Scene.SoilTop"), ThemeManager.IsDark ? .9 : 0));
        s.Fill(x, y, width, tall, body);
        s.Fill(x, y + tall - 4, width, 4, "Scene.SoilShade");
        s.Fill(x + inset, y + tall, width - 2 * inset, 8, body);
        s.Fill(x, y, width, 8, "Scene.Grass1");
        for (double at = 0; at < width; at += 4)
            if ((int)(at / 4) % 8 is 2 or 3 or 4)
                s.Fill(x + at, y + 4, 4, 4, "Scene.Grass2");
        int i = 0;
        for (double at = inset; at < width - 4; at += 20, i++)
            s.Fill(x + Step(at), y + 8, 4, 4, Bulbs[i % Bulbs.Length]);
    }

    /// <summary>Where one layer of the sea starts: crests over the layer above, edged with foam.</summary>
    public static void Swell(Scenery s, double w, int index, Brush water, Brush foam)
    {
        for (double x = 0; x < w; x += 8)
        {
            double t = (x + index * 36) % 96 / 96, tall = Step(12 * Math.Pow(Math.Sin(t * Math.PI), 2) + 1);
            double wide = Math.Min(8, w - x);
            s.Fill(x, -tall, wide, tall, water);
            s.Fill(x, -tall, wide, 4, foam);
        }
    }

    public static void Bubbles(Scenery s, double x, double y, double width, double height, int count, uint seed, Brush brush)
    {
        if (width < 16 || height < 24)
            return;
        for (int i = 0; i < count; i++)
        {
            double bx = x + 4 * Scenery.Next(ref seed, (int)(width - 12) / 4), by = y + 4 * Scenery.Next(ref seed, (int)(height - 16) / 4);
            // A ring of four, and a small one that got away.
            s.Fill(bx + 4, by, 4, 4, brush);
            s.Fill(bx, by + 4, 4, 4, brush);
            s.Fill(bx + 8, by + 4, 4, 4, brush);
            s.Fill(bx + 4, by + 8, 4, 4, brush);
            if (i % 2 == 0)
                s.Fill(bx + 12, by - 8, 4, 4, brush);
        }
    }
}
