using System.Windows;
using System.Windows.Shell;

namespace BloxCode.Core;

/// <summary>
/// The menu behind a right click on Blox Code in the taskbar: play, Studio, and the pinned and
/// recent games. Only the installed copy has one, since its entries start that copy.
/// </summary>
public static class JumpLists
{
    public const int MaxGames = 6;

    public static void Refresh()
    {
        if (!Paths.IsRunningInstalled || Application.Current is not { } app)
            return;
        try
        {
            var items = Build(Store.Settings, Store.Settings.RememberGames ? GameHistory.Load() : new(), Paths.Application);
            JumpList.SetJumpList(app, new JumpList(items, showFrequent: false, showRecent: false));
        }
        catch (Exception ex)
        {
            // A nicety: Windows refusing it must never get in the way.
            Logger.Warn("JumpLists::Refresh", ex.Message);
        }
    }

    /// <summary>Pinned games first, then the latest played, then what the Start menu shortcuts do.</summary>
    public static List<JumpItem> Build(Settings settings, List<PlayedGame> history, string exe)
    {
        var universes = GameHistory.Universes(history);
        var games = settings.PinnedGames.Select(p => (p.PlaceId, p.Name, Game: GameHistory.GameOf(p.PlaceId, p.UniverseId, universes)))
            .Concat(GameHistory.Recent(MaxGames, history).Select(g => (PlaceId: GameHistory.EntryPlace(g, history), g.Name, Game: GameHistory.GameOf(g.PlaceId, g.UniverseId, universes))))
            .Where(g => g.PlaceId > 0 && g.Name.Length > 0)
            .DistinctBy(g => g.Game)
            .Take(MaxGames);

        var items = new List<JumpItem>();
        foreach (var (placeId, name, _) in games)
            items.Add(Entry(GameHistory.PlainName(name), $"-player \"{GameShortcuts.LaunchLink(placeId)}\"", L.T("Games"), exe));
        items.Add(Entry(L.T("Play Roblox"), "-player", null, exe));
        items.Add(Entry(L.T("Open Studio"), "-studio", null, exe));
        items.Add(Entry(L.T("Settings"), "-menu", null, exe));
        return items;
    }

    private static JumpTask Entry(string title, string arguments, string? category, string exe) => new()
    {
        Title = title,
        Arguments = arguments,
        CustomCategory = category,
        ApplicationPath = exe,
        IconResourcePath = exe,
        WorkingDirectory = Path.GetDirectoryName(exe),
    };
}
