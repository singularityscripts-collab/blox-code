using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BloxCode.Core;

namespace BloxCode.UI.Pages;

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
    public string Letter => new System.Globalization.StringInfo(Name.Length > 0 ? Name : "?").SubstringByTextElements(0, 1).ToUpper();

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

    /// <summary>The full name, who made it and the graphics it starts with.</summary>
    public string Details => Info.Name + (Info.Creator is { Length: > 0 } by ? L.F($" by {by}") : "")
        + (GameProfiles.Describe(GameProfiles.ChoiceFor(Info.PlaceId)) is { } graphics ? L.F($"\nGraphics: {graphics}") : "");

    /// <summary>Its picture; nothing is painted until it has loaded. Null when it has none.</summary>
    public ImageBrush? Picture()
    {
        if (Info.IconUrl is not { } url || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = uri;
            image.DecodePixelWidth = 256;
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            return new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        }
        catch (Exception ex)
        {
            Logger.Warn("HomeGame::Picture", ex.Message);
            return null;
        }
    }

    /// <summary>Calls back with the picture's average colour, now or as soon as it has loaded.</summary>
    public static void WhenLoaded(ImageBrush picture, Action<Color> then)
    {
        if (picture.ImageSource is not BitmapImage image)
            return;
        void Tell()
        {
            try
            {
                then(Average(image));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or InvalidOperationException or OverflowException)
            {
                Logger.Warn("HomeGame::Average", ex.Message);
            }
        }
        if (image.IsDownloading)
            image.DownloadCompleted += (_, _) => Tell();
        else
            Tell();
    }

    private static Color Average(BitmapSource image)
    {
        var small = new FormatConvertedBitmap(new TransformedBitmap(image, new ScaleTransform(8.0 / image.PixelWidth, 8.0 / image.PixelHeight)), PixelFormats.Bgr32, null, 0);
        int width = small.PixelWidth, count = width * small.PixelHeight;
        var pixels = new byte[count * 4];
        small.CopyPixels(pixels, width * 4, 0);
        int b = 0, g = 0, r = 0;
        for (int i = 0; i < pixels.Length; i += 4)
            (b, g, r) = (b + pixels[i], g + pixels[i + 1], r + pixels[i + 2]);
        return Color.FromRgb((byte)(r / count), (byte)(g / count), (byte)(b / count));
    }
}
