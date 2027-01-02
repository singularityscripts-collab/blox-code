using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace BloxCode.Core;

/// <summary>Answers to a handful of pings: how many were sent, how many came back, and how long they took.</summary>
public sealed record PingResult(int Sent, int Received, double Best, double Average, double Jitter)
{
    public static readonly PingResult None = new(0, 0, 0, 0, 0);

    public bool Answered => Received > 0;
    public double Lost => Sent == 0 ? 0 : 1 - (double)Received / Sent;

    public static PingResult From(int sent, IReadOnlyList<double> times) => times.Count == 0
        ? new(sent, 0, 0, 0, 0)
        : new(sent, times.Count, times.Min(), times.Average(), times.Count < 2 ? 0 : times.Zip(times.Skip(1), (a, b) => Math.Abs(a - b)).Average());
}

public enum ConnectionVerdict { NoNetwork, HomeNetwork, HomeUnstable, Internet, InternetUnstable, Roblox, RobloxBlocked, RobloxReports, WayToRoblox, AllGood }

/// <summary>What was measured. A null router: there is none to ask, or it doesn't answer pings (many don't).</summary>
public sealed record ConnectionReport(bool HasNetwork, PingResult? Router, PingResult Internet, bool InternetWorks,
    PingResult Edge, bool RobloxWorks, RobloxStatusReport? Status)
{
    /// <summary>The place of Roblox's that Edge was measured to.</summary>
    public RobloxRegion? Region { get; init; }

    /// <summary>This PC is on a cable: advice about the Wi-Fi would be no use.</summary>
    public bool Wired { get; init; }

    private const double SomeLost = 0.15;

    public ConnectionVerdict Verdict
    {
        get
        {
            if (!HasNetwork)
                return ConnectionVerdict.NoNetwork;
            if (!InternetWorks && !RobloxWorks)
                return Router is null ? ConnectionVerdict.HomeNetwork : ConnectionVerdict.Internet;
            bool shakyHome = Router is { } router && (router.Lost >= SomeLost || router.Average > 40 || router.Jitter > 25);
            bool shaky = Internet.Answered && (Internet.Lost >= SomeLost || Internet.Jitter > 40 || Internet.Average > 200);
            if (!RobloxWorks)   // Its status page is on another address, and answers where Roblox itself is blocked.
                return Status is { AllGood: true } ? ConnectionVerdict.RobloxBlocked : ConnectionVerdict.Roblox;
            if (shaky)
                return shakyHome ? ConnectionVerdict.HomeUnstable : ConnectionVerdict.InternetUnstable;
            if (Status is { AllGood: false })
                return ConnectionVerdict.RobloxReports;
            // Only against an internet that answered cleanly can the rest be blamed on the way to Roblox.
            if (Internet.Answered && Edge.Answered && (Edge.Lost >= 2 * SomeLost || Edge.Jitter > 60))
                return ConnectionVerdict.WayToRoblox;
            return shakyHome ? ConnectionVerdict.HomeUnstable : ConnectionVerdict.AllGood;
        }
    }

    /// <summary>The answer, and what to do about it.</summary>
    public (string Title, string Advice) Explain() => Verdict switch
    {
        ConnectionVerdict.NoNetwork => (L.T("It's your connection: this PC has no network"), L.T("Connect to the Wi-Fi or plug the cable in.")),
        ConnectionVerdict.HomeNetwork when Wired => (L.T("It's your internet, probably at home"), L.T("Neither the router nor any site answers. Restart the router and check the cable.")),
        ConnectionVerdict.HomeNetwork => (L.T("It's your internet, probably at home"), L.T("Neither the router nor any site answers. Restart the router and check the Wi-Fi.")),
        ConnectionVerdict.HomeUnstable when Wired => (L.T("It's the way from this PC to the router"), L.T("It is failing even with the cable. Restart the router, and try another cable.")),
        ConnectionVerdict.HomeUnstable => (L.T("It's your Wi-Fi"), L.T("The way from this PC to the router is failing. Get closer to it, or use a cable.")),
        ConnectionVerdict.Internet => (L.T("It's your internet"), L.T("The router answers, but nothing beyond it does. Restart it; if it goes on, call your provider.")),
        ConnectionVerdict.InternetUnstable => (L.T("It's your internet: it is unstable"), L.T("Close downloads and videos, on the other devices too. If it goes on, call your provider.")),
        ConnectionVerdict.Roblox => (L.T("It's Roblox"), L.T("Your internet works and Roblox doesn't answer. All there is to do is wait.")),
        ConnectionVerdict.RobloxBlocked => (L.T("Roblox is up, but it doesn't open on this network"), L.T("A school or work network, a VPN or a filter may be blocking Roblox. Try another network.")),
        ConnectionVerdict.RobloxReports => (L.T("It's Roblox: it reports a problem"), Status!.Problems.Count > 0 ? string.Join("; ", Status.Problems.Take(2)) : Status.Summary),
        ConnectionVerdict.WayToRoblox => (L.T("It's the way from your internet to Roblox"), L.T("Other sites answer well and Roblox fails. It usually passes; if it doesn't, call your provider.")),
        _ => (L.T("All good right now"), L.T("If the game still lags, it is that game's server. Try another one.")),
    };
}

/// <summary>
/// "Is it the internet or is it Roblox?": asks the router, a neutral address and Roblox, and Roblox's
/// status page. The game's own server doesn't answer pings, so Roblox means its nearest entrance.
/// </summary>
public static class ConnectionCheck
{
    private const int Pings = 12;

    public static async Task<ConnectionReport> RunAsync(HttpClient http, CancellationToken ct)
    {
        if (!NetworkInterface.GetIsNetworkAvailable())
            return new(false, null, PingResult.None, false, PingResult.None, false, null);

        // At the same time: a hiccup shows in all of them, and it takes three seconds instead of twelve.
        var (gateway, wired) = await Task.Run(Router, ct);   // Windows takes a tenth of a second to list the networks: not on the window's thread.
        var router = gateway is not null ? PingAsync(gateway, Pings, ct) : Task.FromResult(PingResult.None);
        var internet = PingAsync(IPAddress.Parse("1.1.1.1"), Pings, ct);
        var internetWorks = AnswersAsync("one.one.one.one", ct);
        var robloxWorks = AnswersAsync("www.roblox.com", ct);
        var edge = NearestAsync(ct);
        var status = RobloxStatus.GetAsync(http, ct);

        var nearest = await edge;
        var toRoblox = nearest is { } region ? await PingAsync(region.Region.Address, Pings, ct) : PingResult.None;
        var home = await router;
        return new(true, home.Answered ? home : null, await internet, await internetWorks || (await internet).Answered,
            toRoblox, await robloxWorks || toRoblox.Answered, await status) { Region = nearest?.Region, Wired = wired };
    }

    private static (IPAddress? Address, bool Wired) Router()
    {
        try
        {
            // The network the internet goes through comes first: Hamachi and virtual machines add others, with "routers" nobody goes by.
            var mine = AddressTowards(IPAddress.Parse("1.1.1.1"));
            var (network, address) = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel))
                .OrderByDescending(n => mine is not null && n.GetIPProperties().UnicastAddresses.Any(a => a.Address.Equals(mine)))
                .SelectMany(n => n.GetIPProperties().GatewayAddresses, (n, g) => (Network: n, g.Address))
                .FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any));
            // To .NET on Linux a Wi-Fi card is an Ethernet one; the system's own folder tells them apart.
            return (address, network?.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet
                && !(OperatingSystem.IsLinux() && Directory.Exists($"/sys/class/net/{network.Name}/wireless")));
        }
        catch (Exception ex) when (ex is NetworkInformationException or PlatformNotSupportedException or IOException)
        {
            Logger.Warn("ConnectionCheck::Router", ex.Message);
            return (null, false);
        }
    }

    /// <summary>This PC's own address on the way to another; asks the system's routes, sends nothing.</summary>
    public static IPAddress? AddressTowards(IPAddress target)
    {
        try
        {
            using var socket = new Socket(target.AddressFamily, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect(target, 53);
            return (socket.LocalEndPoint as IPEndPoint)?.Address;
        }
        catch (SocketException) { return null; }   // No way there: no network.
    }

    /// <summary>A few pings, a quarter of a second apart.</summary>
    public static async Task<PingResult> PingAsync(IPAddress address, int count, CancellationToken ct)
    {
        var sent = new List<Task<double?>>();
        for (int i = 0; i < count; i++)
        {
            if (i > 0)
                await Task.Delay(250, ct);
            sent.Add(OneAsync(address));
        }
        var times = await Task.WhenAll(sent);
        return PingResult.From(count, times.OfType<double>().ToList());

        static async Task<double?> OneAsync(IPAddress address)
        {
            try
            {
                using var ping = new Ping();
                var reply = await ping.SendPingAsync(address, 1500);
                return reply.Status == IPStatus.Success ? reply.RoundtripTime : null;
            }
            // Without a network, or on a Linux without the ping command.
            catch (Exception ex) when (ex is PingException or SocketException or PlatformNotSupportedException or InvalidOperationException) { return null; }
        }
    }

    /// <summary>The site takes a connection: works where pings are blocked, and tests the name lookup too.</summary>
    private static async Task<bool> AnswersAsync(string host, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, 443, timeout.Token);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            ct.ThrowIfCancellationRequested();
            return false;
        }
    }

    /// <summary>The Roblox region that answers fastest here.</summary>
    public static async Task<(RobloxRegion Region, PingResult Ping)?> NearestAsync(CancellationToken ct)
    {
        var answers = await Task.WhenAll(RobloxRegion.All.Select(async r => (Region: r, Ping: await PingAsync(r.Address, 3, ct))));
        var nearest = answers.Where(a => a.Ping.Answered).OrderBy(a => a.Ping.Best).FirstOrDefault();
        return nearest.Region is null ? null : nearest;
    }
}

/// <summary>
/// A place Roblox has servers in, by its block of addresses. A game server doesn't answer pings; the
/// entrance of its block (.3) does, and it is in the same city, so the time to it is a fair estimate.
/// Found by looking, not documented by Roblox: a block that stops answering is just left out.
/// </summary>
public sealed record RobloxRegion(int Block, string City)
{
    public IPAddress Address => new(new byte[] { 128, 116, (byte)Block, 3 });

    public static readonly IReadOnlyList<RobloxRegion> All = new RobloxRegion[]
    {
        new(86, "São Paulo"), new(45, "Miami"), new(102, "Ashburn"), new(32, "New York"), new(48, "Chicago"), new(95, "Dallas"),
        new(63, "Los Angeles"), new(115, "Seattle"), new(21, "Amsterdam"), new(31, L.K("London")), new(44, "Frankfurt"),
        new(120, L.K("Tokyo")), new(50, L.K("Singapore")), new(33, "Manila"), new(51, "Sydney"),
    };

    /// <summary>The entrance of the block a server is in; null outside Roblox's own addresses.</summary>
    public static IPAddress? EntranceFor(string server) =>
        IPAddress.TryParse(server, out var ip) && ip.GetAddressBytes() is [128, 116, var block, _] ? new(new byte[] { 128, 116, block, 3 }) : null;
}

/// <summary>How far the server is, against the nearest place Roblox has.</summary>
public sealed record ServerDistance(double Server, double Nearest, string NearestCity)
{
    /// <summary>Slow enough to feel, and with a lot to gain elsewhere.</summary>
    public bool IsFar => Server >= 90 && Server - Nearest >= 50;

    /// <summary>Null when either didn't answer: nothing is said then.</summary>
    public static async Task<ServerDistance?> MeasureAsync(string server, CancellationToken ct)
    {
        if (RobloxRegion.EntranceFor(server) is not { } entrance)
            return null;
        var toServer = ConnectionCheck.PingAsync(entrance, 5, ct);
        var nearest = await ConnectionCheck.NearestAsync(ct);
        var ping = await toServer;
        return ping.Answered && nearest is { } best ? new(ping.Best, Math.Min(best.Ping.Best, ping.Best), L.T(best.Region.City)) : null;
    }
}
