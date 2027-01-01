using System.Net.Http;

namespace BloxCode.Core;

/// <summary>
/// While you play, fetches the packages of a newer Roblox version (if one came out) into the
/// download cache, like Fishstrap's background updates. The next launch then finds them there and
/// only has to unpack, instead of downloading 100+ MB while you wait. Nothing is installed or
/// replaced while Roblox runs: the cache is the same one launches use, each file is checked against
/// its MD5 before it counts, and what was left halfway is where the next launch goes on from.
/// </summary>
public static class Prefetch
{
    /// <summary>How long a game has to be running before the check, so a quick launch costs nothing.</summary>
    public static readonly TimeSpan Delay = TimeSpan.FromMinutes(2);

    /// <summary>Bytes a second during a game, which shares the line: 4 Mbps, so a new Roblox takes some six minutes.</summary>
    public static long Pace { get; set; } = 512 << 10;

    /// <summary>How long Roblox's servers get to say what there is: Wi-Fi that dropped would hold it until the game ends.</summary>
    public static TimeSpan StallTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Turned on, and following a channel: a pinned version has no newer one to fetch.</summary>
    public static bool IsWanted => Store.Settings.PrefetchUpdates && Store.Settings.PinnedVersion is null;

    /// <summary>Downloads what the newer version needs; returns how many packages were fetched (0 when already current).</summary>
    /// <param name="limit">Only the first (smallest) packages: for tests, which shouldn't download all of Roblox.</param>
    /// <param name="whilePlaying">At the gentle <see cref="Pace"/>.</param>
    public static async Task<int> RunAsync(HttpClient http, CancellationToken ct, int limit = int.MaxValue, bool whilePlaying = false)
    {
        const string ident = "Prefetch::Run";
        if (!IsWanted || Store.State.VersionGuid is null)
            return 0;
        if (await NewerAsync(http, ct) is not var (version, packages))
            return 0;

        Directory.CreateDirectory(Paths.Downloads);
        Logger.Info(ident, $"Roblox {version} is out; fetching its {packages.Count} packages in the background");
        int fetched = 0;
        using var off = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try
        {
            foreach (var package in packages.OrderBy(p => p.PackedSize).Take(limit))
            {
                bool had = File.Exists(package.DownloadPath);
                await Bootstrapper.DownloadPackage(http, version, package, _ =>
                {
                    if (!IsWanted)
                        off.Cancel();   // Turned off in the middle of the game.
                }, _ => { }, off.Token, whilePlaying ? Pace : null);
                if (!had)
                    fetched++;
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Logger.Info(ident, "Turned off; leaving the rest");
            return fetched;
        }
        Logger.Info(ident, $"Roblox {version} is ready to install ({fetched} packages fetched)");
        return fetched;
    }

    /// <summary>The newest version and its packages; null when it is the one here.</summary>
    private static async Task<(string Version, List<Package> Packages)?> NewerAsync(HttpClient http, CancellationToken ct)
    {
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(ct);
        patience.CancelAfter(2 * StallTimeout);
        try
        {
            await Deployment.InitializeConnectivity(http, patience.Token);
            var (_, info) = await Deployment.GetLatest(http, Store.Settings.Channel, patience.Token);
            if (info.VersionGuid == Store.State.VersionGuid)
            {
                Logger.Info("Prefetch::Newer", $"Roblox is current ({info.VersionGuid})");
                return null;
            }
            string manifest = await http.GetStringAsync(Deployment.GetLocation($"/{info.VersionGuid}-rbxPkgManifest.txt"), patience.Token);
            return (info.VersionGuid, PackageManifest.Parse(manifest).Where(p => PackageManifest.PlayerDirectoryMap.ContainsKey(p.Name)).ToList());
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException("Roblox's servers went quiet; trying again next time", ex);
        }
    }
}
