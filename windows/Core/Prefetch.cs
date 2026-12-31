using System.Net.Http;
using System.Security.Cryptography;

namespace BloxCode.Core;

/// <summary>
/// While you play, fetches the packages of a newer Roblox version (if one came out) into the
/// download cache, like Fishstrap's background updates. The next launch then finds them there and
/// only has to unpack, instead of downloading 100+ MB while you wait. Nothing is installed or
/// replaced while Roblox runs: the cache is the same one launches use, each file is checked against
/// its MD5 before it counts, and an unfinished file never takes the real name.
/// </summary>
public static class Prefetch
{
    /// <summary>How long a game has to be running before the check, so a quick launch costs nothing.</summary>
    public static readonly TimeSpan Delay = TimeSpan.FromMinutes(2);

    /// <summary>How long the download may go without a single byte: Wi-Fi that dropped would hold it until the game ends.</summary>
    public static TimeSpan StallTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Turned on, and following a channel: a pinned version has no newer one to fetch.</summary>
    public static bool IsWanted => Store.Settings.PrefetchUpdates && Store.Settings.PinnedVersion is null;

    /// <summary>Downloads what the newer version needs; returns how many packages were fetched (0 when already current).</summary>
    /// <param name="limit">Only the first (smallest) packages: for tests, which shouldn't download all of Roblox.</param>
    public static async Task<int> RunAsync(HttpClient http, CancellationToken ct, int limit = int.MaxValue)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        try { return await FetchAsync(http, stall, limit); }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested) { throw new TimeoutException("Roblox's servers went quiet; trying again next time", ex); }
    }

    private static async Task<int> FetchAsync(HttpClient http, CancellationTokenSource stall, int limit)
    {
        var ct = stall.Token;
        const string ident = "Prefetch::Run";
        if (!IsWanted || Store.State.VersionGuid is null)
            return 0;

        stall.CancelAfter(2 * StallTimeout);
        await Deployment.InitializeConnectivity(http, ct);
        var (_, info) = await Deployment.GetLatest(http, Store.Settings.Channel, ct);
        if (info.VersionGuid == Store.State.VersionGuid)
        {
            Logger.Info(ident, $"Roblox is current ({info.VersionGuid})");
            return 0;
        }

        string manifest = await http.GetStringAsync(Deployment.GetLocation($"/{info.VersionGuid}-rbxPkgManifest.txt"), ct);
        var packages = PackageManifest.Parse(manifest).Where(p => PackageManifest.PlayerDirectoryMap.ContainsKey(p.Name)).ToList();
        Directory.CreateDirectory(Paths.Downloads);
        Logger.Info(ident, $"Roblox {info.VersionGuid} is out; fetching its {packages.Count} packages in the background");

        int fetched = 0;
        foreach (var package in packages.OrderBy(p => p.PackedSize).Take(limit))
        {
            ct.ThrowIfCancellationRequested();
            if (File.Exists(package.DownloadPath) && Md5(package.DownloadPath) == package.Signature)
                continue;

            string partial = package.DownloadPath + ".prefetch";
            try
            {
                stall.CancelAfter(StallTimeout);
                using (var response = await http.GetAsync(Deployment.GetLocation($"/{info.VersionGuid}-{package.Name}"), HttpCompletionOption.ResponseHeadersRead, ct))
                {
                    response.EnsureSuccessStatusCode();
                    await using var source = await response.Content.ReadAsStreamAsync(ct);
                    await using var file = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true);
                    var buffer = new byte[1 << 16];
                    int read;
                    while ((read = await source.ReadAsync(buffer, ct)) > 0)
                    {
                        stall.CancelAfter(StallTimeout);
                        await file.WriteAsync(buffer.AsMemory(0, read), ct);
                    }
                }
                if (Md5(partial) != package.Signature)
                    throw new InvalidDataException($"{package.Name} failed its checksum");
                File.Move(partial, package.DownloadPath, overwrite: true);
                fetched++;
            }
            finally
            {
                try { File.Delete(partial); } catch { }
            }
        }
        Logger.Info(ident, $"Roblox {info.VersionGuid} is ready to install ({fetched} packages fetched)");
        return fetched;
    }

    private static string Md5(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(MD5.HashData(stream));
    }
}
