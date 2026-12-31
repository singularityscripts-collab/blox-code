using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace BloxCode.Core;

public sealed class ClientVersion
{
    [JsonPropertyName("version")] public string Version { get; set; } = "";
    [JsonPropertyName("clientVersionUpload")] public string VersionGuid { get; set; } = "";
    [JsonPropertyName("bootstrapperVersion")] public string BootstrapperVersion { get; set; } = "";
}

public sealed class InvalidChannelException(string channel, HttpStatusCode? status)
    : Exception($"Channel '{channel}' is not available ({status?.ToString() ?? "no response"})");

/// <summary>The version pinned in Settings is no longer on Roblox's servers.</summary>
public sealed class PinnedVersionGoneException(string version, Exception inner)
    : Exception($"Roblox no longer offers {version}, the version pinned in Settings → Roblox version. Clear that box to get the latest Roblox.", inner);

/// <summary>
/// Talks to Roblox's deployment infrastructure. Endpoints and the mirror probe were
/// recovered from Bloxstrap.RobloxInterfaces.Deployment (see docs/REVERSE_ENGINEERING.md).
/// </summary>
public static partial class Deployment
{
    public const string DefaultChannel = Settings.DefaultChannel;
    public const string BinaryType = "WindowsPlayer";
    public const string StudioBinaryType = "WindowsStudio64";

    // Best first for big downloads (measured Nov 2026: Akamai 5.7 MB/s, Roblox's CDN 4.0-4.6, S3 3.3).
    // cachefly is gone: it still answers /versionStudio but returns 404 for every package.
    private static readonly string[] Mirrors =
    {
        "https://setup-ak.rbxcdn.com",
        "https://setup.rbxcdn.com",
        "https://setup-aws.rbxcdn.com",
        "https://s3.amazonaws.com/setup.roblox.com",
    };

    // How long a better-ranked mirror may trail the first one to answer and still be picked.
    private static readonly TimeSpan PreferenceGrace = TimeSpan.FromMilliseconds(750);

    // /versionStudio on every mirror returns this frozen value, which makes it a cheap health probe.
    private const string VersionStudioProbe = "version-012732894899482c";

    // The shared HttpClient allows 10 minutes for big downloads; these small calls must fail fast.
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan InfoTimeout = TimeSpan.FromSeconds(15);

    public static string BaseUrl { get; private set; } = Mirrors[0];

    public static string GetLocation(string resource) => $"{BaseUrl}/channel/common{resource}";

    [System.Text.RegularExpressions.GeneratedRegex(@"^version-[0-9a-f]{16}$")]
    private static partial System.Text.RegularExpressions.Regex VersionGuidRegex();

    /// <summary>
    /// A Roblox version name as Roblox writes them (version- and 16 hex digits). It becomes a folder
    /// name that gets deleted and recreated, so nothing else is ever accepted.
    /// </summary>
    public static bool IsValidVersionGuid(string? guid) => guid is not null && VersionGuidRegex().IsMatch(guid);

    /// <summary>The folder of a Roblox version under Versions; throws for a name that isn't a version.</summary>
    public static string VersionFolder(string guid)
    {
        if (!IsValidVersionGuid(guid))
            throw new InvalidDataException($"'{guid}' isn't a Roblox version name");
        string root = Path.GetFullPath(Paths.Versions);
        string folder = Path.GetFullPath(Path.Combine(root, guid));
        if (!folder.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"'{guid}' points outside the Versions folder");
        return folder;
    }

    public static async Task InitializeConnectivity(HttpClient http, CancellationToken ct)
    {
        const string ident = "Deployment::InitializeConnectivity";
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var pending = Mirrors.Select(m => TestConnection(http, m, cts.Token)).ToList();
        var errors = new List<Exception>();

        // Losing probes keep running after we pick a winner; observe their faults so they aren't left unobserved.
        foreach (var probe in pending)
            _ = probe.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);

        var probes = pending.ToArray();
        while (pending.Count > 0)
        {
            var finished = await Task.WhenAny(pending);
            pending.Remove(finished);
            try
            {
                string first = await finished;

                // Answering a tiny probe first says little about download speed: S3 often wins the
                // race and then downloads slowest. Better-ranked mirrors get a short moment to catch up.
                int rank = Array.IndexOf(probes, finished);
                if (rank > 0)
                {
                    var better = Task.WhenAll(probes.Take(rank).Select(p => p.ContinueWith(_ => { }, TaskScheduler.Default)));
                    await Task.WhenAny(better, Task.Delay(PreferenceGrace, ct));
                }
                BaseUrl = probes.FirstOrDefault(p => p.IsCompletedSuccessfully)?.Result ?? first;

                Logger.Info(ident, BaseUrl == first ? $"Using mirror {BaseUrl}" : $"Using mirror {BaseUrl} (answered after {first})");
                cts.Cancel();
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                errors.Add(ex);
            }
        }

        ct.ThrowIfCancellationRequested();
        throw new AggregateException("Could not reach any Roblox deployment mirror", errors);
    }

    private static async Task<string> TestConnection(HttpClient http, string mirror, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(ProbeTimeout);
        string body;
        try
        {
            body = await http.GetStringAsync($"{mirror}/versionStudio", timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new TimeoutException($"{mirror} did not answer within {ProbeTimeout.TotalSeconds:0}s");
        }
        if (body.Trim() != VersionStudioProbe)
            throw new InvalidDataException($"{mirror}/versionStudio returned an unexpected body");
        return mirror;
    }

    [System.Text.RegularExpressions.GeneratedRegex("^[a-z0-9_-]{1,64}$")]
    private static partial System.Text.RegularExpressions.Regex ValidChannelRegex();

    /// <summary>The channel as it goes into a URL. Anything but a plain name (spaces, slashes) is a typo, and means the default one.</summary>
    public static string ChannelName(string? typed)
    {
        string channel = (typed ?? "").Trim().ToLowerInvariant();
        if (ValidChannelRegex().IsMatch(channel))
            return channel;
        if (channel.Length > 0)
            Logger.Warn("Deployment::ChannelName", $"Ignoring invalid channel '{channel}'");
        return DefaultChannel;
    }

    /// <summary>The latest version in a channel, or in the default one when that channel doesn't exist.</summary>
    public static async Task<(string Channel, ClientVersion Info)> GetLatest(HttpClient http, string? typed, CancellationToken ct, string binaryType = BinaryType)
    {
        string channel = ChannelName(typed);
        try
        {
            return (channel, await GetInfo(http, channel, ct, binaryType));
        }
        catch (InvalidChannelException ex) when (channel != DefaultChannel)
        {
            Logger.Warn("Deployment::GetLatest", $"{ex.Message} - using {DefaultChannel}");
            return (DefaultChannel, await GetInfo(http, DefaultChannel, ct, binaryType));
        }
    }

    public static async Task<ClientVersion> GetInfo(HttpClient http, string channel, CancellationToken ct, string binaryType = BinaryType)
    {
        const string ident = "Deployment::GetInfo";
        // Production has no channel segment; ".../channel/production" answers 401 like an unknown channel.
        string path = channel == DefaultChannel
            ? $"/v2/client-version/{binaryType}"
            : $"/v2/client-version/{binaryType}/channel/{channel}";
        HttpStatusCode? lastStatus = null;
        Exception? lastError = null;

        foreach (var host in new[] { "https://clientsettingscdn.roblox.com", "https://clientsettings.roblox.com" })
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(InfoTimeout);
                using var response = await http.GetAsync(host + path, timeout.Token);
                lastStatus = response.StatusCode;
                // The default one always exists: there it is the network that refuses, and the other address may still answer.
                if (channel != DefaultChannel && response.StatusCode is (HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound))
                    throw new InvalidChannelException(channel, response.StatusCode);
                response.EnsureSuccessStatusCode();

                var info = await response.Content.ReadFromJsonAsync<ClientVersion>(timeout.Token);
                if (info is null || !IsValidVersionGuid(info.VersionGuid))
                    throw new InvalidDataException("Unexpected client-version response");
                Logger.Info(ident, $"{channel}: {info.Version} ({info.VersionGuid}) via {host}");
                return info;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or InvalidDataException
                                       && !ct.IsCancellationRequested)
            {
                lastError = ex;
                Logger.Warn(ident, $"{host} failed: {ex.Message}");
            }
        }

        // A channel that doesn't exist was told above. Anything else is Roblox in trouble or asking to wait, or a
        // network that answers in its place (a Wi-Fi's login page): the channel the person chose isn't the problem.
        if (channel == DefaultChannel || lastStatus is not HttpStatusCode.BadRequest)
            throw new HttpRequestException($"Couldn't get the latest Roblox version ({lastError?.Message ?? "no response"})", lastError);
        throw new InvalidChannelException(channel, lastStatus);
    }
}
