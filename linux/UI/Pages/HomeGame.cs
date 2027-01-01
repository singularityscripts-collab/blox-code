using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using BloxCode.Core;

namespace BloxCode.Linux.UI.Pages;

/// <summary>A game on Home, with what is said about it.</summary>
public sealed record HomeGame(PlayedGame Info, bool Pinned)
{
    /// <summary>The place that opens it: the one that was pinned, or by which it was last entered. The last visit may have ended in another.</summary>
    public long Place { get; init; } = Info.PlaceId;

    public string Name { get; } = ShortName(Info.Name);

    /// <summary>Without emoji and without the news some games put before their name: "[UPDATE] Blox Fruits" is "Blox Fruits".</summary>
    public static string ShortName(string name)
    {
        string plain = GameHistory.PlainName(name);
        string rest = System.Text.RegularExpressions.Regex.Replace(plain, @"^\s*(\[[^\]]*\]\s*)+", "").Trim();
        return rest.Length > 0 ? rest : plain;
    }

    /// <summary>Shown while there is no picture.</summary>
    public string Letter => new System.Globalization.StringInfo(Name.Length > 0 ? Name : "?").SubstringByTextElements(0, 1).ToUpperInvariant();

    /// <summary>"2h ago, 35m", or "pinned" for one that was never played (or left the history).</summary>
    public string When
    {
        get
        {
            if (Info.JoinedAt == default)
                return L.T("pinned");
            string ago = GameHistory.Ago(Info.LeftAt ?? Info.JoinedAt);
            return Info.Played < TimeSpan.FromMinutes(1) ? ago : $"{ago}, {GameHistory.Duration(Info.Played)}";
        }
    }

    /// <summary>The full name and who made it.</summary>
    public string Details => Info.Name + (Info.Creator is { Length: > 0 } by ? L.F($" by {by}") : "");

    private static readonly Dictionary<string, Bitmap> Pictures = new();   // By address, while the app is open.

    /// <summary>Its picture, or null when it has none or it couldn't be loaded.</summary>
    public async Task<Bitmap?> PictureAsync()
    {
        if (Info.IconUrl is not { } url)
            return null;
        if (Pictures.TryGetValue(url, out var known))
            return known;
        try
        {
            byte[] data = await App.Http.GetByteArrayAsync(url);
            using var stream = new MemoryStream(data);
            return Pictures[url] = Bitmap.DecodeToWidth(stream, 256);
        }
        catch (Exception ex)
        {
            Logger.Warn("HomeGame::Picture", ex.Message);
            return null;
        }
    }

    public static IBrush Paint(Bitmap picture) => new ImageBrush(picture) { Stretch = Stretch.UniformToFill };

    /// <summary>The picture's average colour.</summary>
    public static Color Average(Bitmap picture)
    {
        const int side = 8;
        using var small = picture.CreateScaledBitmap(new PixelSize(side, side));
        var pixels = new byte[side * side * 4];
        var pinned = GCHandle.Alloc(pixels, GCHandleType.Pinned);
        try
        {
            small.CopyPixels(new PixelRect(0, 0, side, side), pinned.AddrOfPinnedObject(), pixels.Length, side * 4);
        }
        finally
        {
            pinned.Free();
        }
        int first = 0, g = 0, third = 0;
        for (int i = 0; i < pixels.Length; i += 4)
            (first, g, third) = (first + pixels[i], g + pixels[i + 1], third + pixels[i + 2]);
        int count = side * side;
        var (r, b) = small.Format == PixelFormat.Rgba8888 ? (first, third) : (third, first);
        return Color.FromRgb((byte)(r / count), (byte)(g / count), (byte)(b / count));
    }
}
