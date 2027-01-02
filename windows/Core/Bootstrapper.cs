using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace BloxCode.Core;

/// <summary>
/// Keeps the Roblox player up to date and launches it. The flow mirrors what was recovered from
/// Bloxstrap.Bootstrapper: pick a mirror, resolve the channel's latest version, download packages
/// into an MD5-keyed cache, extract them through the package map, apply mods + FastFlags, start.
/// </summary>
public sealed partial class Bootstrapper(HttpClient http, LaunchSettings launch, IProgress<BootstrapProgress> progress)
{
    private const string PlayerExecutable = "RobloxPlayerBeta.exe";
    private const string StudioExecutable = "RobloxStudioBeta.exe";

    /// <summary>Roblox Studio rather than the player: its own version, packages and executable.</summary>
    private bool Studio => launch.Mode == LaunchMode.Studio;
    private string Executable => Studio ? StudioExecutable : PlayerExecutable;
    private string AppName => Studio ? "Roblox Studio" : "Roblox";
    private IReadOnlyDictionary<string, string> DirectoryMap => Studio ? PackageManifest.StudioDirectoryMap : PackageManifest.PlayerDirectoryMap;
    private const string WebView2ClientKey = @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
    private const string OriginalsFolder = ".bloxcode-originals";

    // A download that delivers nothing for this long is treated as dead and retried.
    private static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(30);

    // One stream already fills a typical home connection; three keep it busy while others hash or unpack.
    private const int ParallelDownloads = 3;

    private const string AppSettingsXml =
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n" +
        "<Settings>\r\n" +
        "\t<ContentFolder>content</ContentFolder>\r\n" +
        "\t<BaseUrl>http://www.roblox.com</BaseUrl>\r\n" +
        "</Settings>\r\n";

    [GeneratedRegex("channel:([a-zA-Z0-9-_]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ChannelArgRegex();


    public string? VersionGuid { get; private set; }

    /// <summary>When Roblox was started (UTC); null when nothing was launched.</summary>
    public DateTime? LaunchedAt { get; private set; }

    /// <summary>Roblox is being opened: cancelling from now on changes nothing.</summary>
    public bool PastStopping => _pastStopping;
    private volatile bool _pastStopping;

    public async Task RunAsync(CancellationToken ct)
    {
        const string ident = "Bootstrapper::Run";
        Logger.Info(ident, $"Starting (args: '{launch.RobloxArgs}')");

        Report(BootstrapPhase.Checking, L.T("Checking for updates"));
        var (channel, info) = await ResolveVersion(ct);
        VersionGuid = info.VersionGuid;

        // The state was read when this Blox Code started. One that waited behind another launch, or a settings
        // window left open, would install again (or ask to close) the Roblox that was just put there.
        Store.SaveState();
        var state = Store.State;
        string versionDir = Deployment.VersionFolder(info.VersionGuid);
        string? installed = Studio ? state.StudioVersionGuid : state.VersionGuid;
        bool upToDate = installed == info.VersionGuid
                        && File.Exists(Path.Combine(versionDir, Executable))
                        && !(state.ForceReinstall && !Studio) && !launch.Force;

        if (!upToDate)
        {
            // Only now: a Roblox that is up to date opens without the download servers.
            await Deployment.InitializeConnectivity(http, ct);
            await InstallVersion(info.VersionGuid, versionDir, ct);
            if (Studio)
            {
                state.StudioVersionGuid = info.VersionGuid;
            }
            else
            {
                state.VersionGuid = info.VersionGuid;
                state.Channel = channel;
                state.ForceReinstall = false;
            }
            Store.SaveState();
        }

        Report(BootstrapPhase.Installing, L.T("Applying your tweaks"));
        // Mods replace player files (cursor, sounds, font); Studio gets the Fast Flags only.
        if (!Studio)
            ApplyModifications(versionDir);
        // A game with graphics of its own (Home → right-click → Graphics for this game) gets them for this launch only.
        string? perGame = null;
        var flags = Studio ? Store.Settings.FastFlags : GameProfiles.FlagsForLaunch(launch.RobloxArgs, out perGame);
        if (perGame is not null)
            Logger.Info(ident, $"Using the {perGame} for place {GameProfiles.PlaceIdOf(launch.RobloxArgs)}");
        WriteFastFlags(versionDir, flags);
        if (!Studio)
            ResetQualityCacheIfAsked();
        Store.SaveState();

        if (!upToDate && Store.Settings.CleanupOldVersions)
            CleanupOldVersions(state.VersionGuid, state.StudioVersionGuid, Store.Settings.PinnedVersion);

        Logger.Info(ident, $"{info.VersionGuid} ready ({(upToDate ? "already up to date" : "freshly installed")})");

        if (launch.NoLaunch)
        {
            Report(BootstrapPhase.Done, L.F($"{AppName} is up to date"), 1);
            return;
        }

        Report(BootstrapPhase.Launching, L.F($"Starting {AppName}"), 1);
        // Installing or updating Roblox can hand roblox:// links back to Roblox itself; take them back.
        Installer.ReclaimLinksFromRoblox();
        // Before the player starts: it must find the singleton name already taken.
        if (MultiInstance.IsWanted && !Studio && MultiInstance.Acquire() == MultiInstance.Outcome.Failed && MultiInstance.ThisLaunch)
            throw new NoRoomBesideException();
        // In this order: whoever cancels looks at it after cancelling, so one of the two always sees the other.
        _pastStopping = true;
        Interlocked.MemoryBarrier();
        if (ct.IsCancellationRequested)
        {
            _pastStopping = false;
            ct.ThrowIfCancellationRequested();
        }
        StartRoblox(versionDir);
        Report(BootstrapPhase.Done, L.F($"{AppName} is running"), 1);
    }

    private async Task<(string Channel, ClientVersion Info)> ResolveVersion(CancellationToken ct)
    {
        string channel = Deployment.ChannelName(launch.Channel ?? ChannelFromArgs() ?? Store.Settings.Channel);
        if (Studio)
            return await Deployment.GetLatest(http, channel, ct, Deployment.StudioBinaryType);

        // A pinned version skips the channel lookup: the packages are fetched by their version-… name.
        if (Store.Settings.PinnedVersion is { } pinned)
        {
            if (PinnedVersionRegex().IsMatch(pinned))
            {
                Logger.Info("Bootstrapper::ResolveVersion", $"Staying on pinned {pinned}");
                return (channel, new ClientVersion { VersionGuid = pinned, Version = pinned });
            }
            Logger.Warn("Bootstrapper::ResolveVersion", $"Ignoring invalid pinned version '{pinned}'");
        }

        return await Deployment.GetLatest(http, channel, ct);
    }

    [GeneratedRegex(@"^version-[0-9a-f]{16}$")]
    public static partial Regex PinnedVersionRegex();

    private string? ChannelFromArgs()
    {
        var match = ChannelArgRegex().Match(launch.RobloxArgs);
        return match.Success && match.Groups[1].Value.Length > 0 ? match.Groups[1].Value : null;
    }

    /// <summary>How long Roblox's servers get to hand over the list of packages.</summary>
    public static TimeSpan ManifestTimeout { get; set; } = TimeSpan.FromSeconds(30);

    private async Task InstallVersion(string versionGuid, string versionDir, CancellationToken ct)
    {
        const string ident = "Bootstrapper::InstallVersion";
        Report(BootstrapPhase.Checking, L.T("Reading package manifest"));

        string manifestText;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeout.CancelAfter(ManifestTimeout);
            try
            {
                manifestText = await http.GetStringAsync(Deployment.GetLocation($"/{versionGuid}-rbxPkgManifest.txt"), timeout.Token);
            }
            catch (HttpRequestException ex) when (ex.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.NotFound
                                                  && !Studio && Store.Settings.PinnedVersion == versionGuid)
            {
                // Otherwise it reads as a network error, and Roblox won't start until the pin is cleared.
                throw new PinnedVersionGoneException(versionGuid, ex);
            }
            catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
            {
                // Nobody cancelled: passed on as it is, the launch window would close without a word.
                throw new TimeoutException(L.T("Roblox's servers took too long to answer. Check your connection and try again."), ex);
            }
        }
        var packages = PackageManifest.Parse(manifestText)
            .Where(p => DirectoryMap.ContainsKey(p.Name))
            .ToList();
        string main = Studio ? "RobloxStudio.zip" : "RobloxApp.zip";
        if (!packages.Any(p => p.Name == main))
            throw new InvalidDataException($"The package manifest for {versionGuid} has no {main}");
        Logger.Info(ident, $"{packages.Count} packages for {versionGuid}");

        if (Directory.Exists(versionDir))
        {
            // Wiping a folder Roblox is running from fails halfway and leaves a broken install.
            if (IsVersionInUse(versionDir))
                throw new RobloxOpenException(AppName);
            // From here on it isn't installed any more. Stopped halfway (cancelled, no internet, the PC
            // off), the next launch would find the .exe there and open a Roblox with files missing.
            if (Studio && Store.State.StudioVersionGuid == versionGuid)
                Store.State.StudioVersionGuid = null;
            else if (!Studio && Store.State.VersionGuid == versionGuid)
                Store.State.VersionGuid = null;
            Store.SaveState();
            SafeFile.DeleteFolder(versionDir);
        }
        Directory.CreateDirectory(versionDir);

        // A few packages download at once, biggest first, and each is unpacked as soon as it lands,
        // so checksums and unpacking overlap with the downloads still running.
        long total = Math.Max(1, packages.Sum(p => p.PackedSize));
        Directory.CreateDirectory(Paths.Downloads);
        var received = new long[packages.Count];
        var rate = new DownloadRate();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        long reported = 0;
        var progressLock = new object();
        using var downloads = new SemaphoreSlim(ParallelDownloads);
        using var unpacking = new SemaphoreSlim(1);
        using var failed = CancellationTokenSource.CreateLinkedTokenSource(ct);

        void Progress(int index, long bytes, string status)
        {
            Interlocked.Exchange(ref received[index], bytes);
            long sum = received.Sum();
            lock (progressLock)
            {
                // Downloads finish out of order; never let the bar step back.
                if (sum < reported)
                    return;
                reported = sum;
            }
            string speed = rate.Describe(total - sum);
            Report(BootstrapPhase.Downloading, status, (double)sum / total, L.F($"{sum / 1048576.0:0.0} MB of {total / 1048576.0:0} MB") + (speed.Length > 0 && sum < total ? $", {speed}" : ""));
        }

        // Two packages with the same MD5 share one cache file: download it once, the other waits.
        var fetches = new Dictionary<string, Task>(StringComparer.OrdinalIgnoreCase);
        var fetchLock = new object();

        async Task Fetch(int index)
        {
            var package = packages[index];
            await downloads.WaitAsync(failed.Token);
            try
            {
                await DownloadPackage(http, versionGuid, package, bytes => Progress(index, bytes, L.F($"Downloading {package.Name}")),
                    bytes => rate.Add(bytes, clock.Elapsed), failed.Token);
            }
            finally
            {
                downloads.Release();
            }
        }

        async Task Install(int index)
        {
            var package = packages[index];
            Task fetch;
            lock (fetchLock)
            {
                if (!fetches.TryGetValue(package.Signature, out fetch!))
                    fetches[package.Signature] = fetch = Fetch(index);
            }
            await fetch;
            Progress(index, package.PackedSize, L.F($"Downloading {package.Name}"));

            await unpacking.WaitAsync(failed.Token);
            try
            {
                Progress(index, package.PackedSize, L.F($"Unpacking {package.Name}"));
                await Task.Run(() => ExtractPackage(package, versionDir, DirectoryMap), failed.Token);
            }
            finally
            {
                unpacking.Release();
            }
        }

        var work = Enumerable.Range(0, packages.Count)
            .OrderByDescending(i => packages[i].PackedSize)
            // Task.Run: checking a cached package's MD5 is synchronous and shouldn't hold up the others.
            .Select(i => Task.Run(async () =>
            {
                try { await Install(i); }
                catch when (!failed.IsCancellationRequested) { failed.Cancel(); throw; }
            }))
            .ToList();
        try
        {
            await Task.WhenAll(work);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Another package failed and cancelled this one; surface that failure, not the cancellation.
            throw work.Select(t => t.Exception?.InnerException).FirstOrDefault(e => e is not null and not OperationCanceledException)
                  ?? new IOException("Installing Roblox failed");
        }

        File.WriteAllText(Path.Combine(versionDir, "AppSettings.xml"), AppSettingsXml);
        var hashes = packages.ToDictionary(p => p.Name, p => p.Signature);
        if (Studio)
        {
            Store.State.StudioPackageHashes = hashes;
        }
        else
        {
            Store.State.PackageHashes = hashes;
            Store.State.ModManifest.Clear();
        }

        await EnsureWebView2(versionDir, ct);
        // Keep the other app's cached packages: they're what a repair would need.
        CleanupDownloadCache(Store.State.PackageHashes.Values.Concat(Store.State.StudioPackageHashes.Values));
    }

    /// <summary>A connection that drops all the time still gets there, as long as each try brings this much.</summary>
    private const long WorthGoingOn = 256 << 10;
    private const int MostFailures = 4;
    /// <summary>The wait after the first failure; twice that after the second, and so on. The tests don't wait.</summary>
    public static TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>One package into the download cache, whole and checked.</summary>
    /// <param name="onBytes">How much of the package is here so far.</param>
    /// <param name="onNetwork">How much just came over the network.</param>
    /// <param name="pace">At most this many bytes a second; null for as fast as it comes.</param>
    public static async Task DownloadPackage(HttpClient http, string versionGuid, Package package, Action<long> onBytes, Action<long> onNetwork, CancellationToken ct, long? pace = null)
    {
        const string ident = "Bootstrapper::DownloadPackage";

        if (IsIntact(package.DownloadPath, package))
        {
            Logger.Info(ident, $"{package.Name} found in cache");
            onBytes(package.PackedSize);
            return;
        }

        // Bloxstrap keys its cache by the same MD5, so a verified copy from it saves the download.
        foreach (string launcher in new[] { "Corestrap", "Bloxstrap" })
        {
            string bloxstrapCopy = Path.Combine(Paths.LocalAppData, launcher, "Downloads", package.Signature);
            if (!IsIntact(bloxstrapCopy, package))
                continue;
            try { File.Copy(bloxstrapCopy, package.DownloadPath, overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.Warn(ident, $"{package.Name} from {launcher}'s cache: {ex.Message}");
                continue;
            }
            Logger.Info(ident, $"{package.Name} reused from {launcher}'s cache");
            onBytes(package.PackedSize);
            return;
        }

        string url = Deployment.GetLocation($"/{versionGuid}-{package.Name}");
        // What came before a connection dropped stays, even for the next launch: the rest is asked for from there.
        string part = package.DownloadPath + ".part";
        int failures = 0;   // In a row, without getting any further than ever.
        long best = 0;
        while (true)
        {
            long had = 0, read = 0;
            try
            {
                had = read = File.Exists(part) ? new FileInfo(part).Length : 0;
                if (had >= package.PackedSize)
                {
                    // All of it came the last time, and something held the file it goes to.
                    if (IsIntact(part, package))
                    {
                        File.Move(part, package.DownloadPath, overwrite: true);
                        onBytes(package.PackedSize);
                        return;
                    }
                    File.Delete(part);
                    had = read = 0;
                }
                // HttpClient.Timeout stops counting once headers arrive, so a body that stalls would
                // hang forever; this token is pushed forward on every chunk and fires on silence.
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
                stall.CancelAfter(StallTimeout);

                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                best = Math.Max(best, had);
                if (had > 0)
                    request.Headers.Range = new(had, null);
                using (var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token))
                {
                    if (response.StatusCode == System.Net.HttpStatusCode.RequestedRangeNotSatisfiable)
                        TryDelete(part);
                    response.EnsureSuccessStatusCode();
                    // A server that sends all of it again is taken at its word.
                    bool goesOn = had > 0 && response.StatusCode == System.Net.HttpStatusCode.PartialContent && response.Content.Headers.ContentRange?.From == had;
                    if (!goesOn)
                        had = read = 0;
                    else
                        Logger.Info(ident, $"{package.Name} goes on from {had:N0} of {package.PackedSize:N0} bytes");
                    await using var source = await response.Content.ReadAsStreamAsync(stall.Token);
                    await using var file = new FileStream(part, goesOn ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true);

                    var buffer = new byte[1 << 16];
                    long reported = read;
                    var clock = Stopwatch.StartNew();
                    int n;
                    while ((n = await source.ReadAsync(buffer, stall.Token)) > 0)
                    {
                        stall.CancelAfter(StallTimeout);
                        await file.WriteAsync(buffer.AsMemory(0, n), ct);
                        read += n;
                        // Every chunk would flood the dispatcher; a quarter megabyte is smooth enough.
                        if (read - reported >= 1 << 18)
                        {
                            onNetwork(read - reported);
                            onBytes(read);
                            reported = read;
                        }
                        // Left unread, the rest waits at Roblox's servers, and the line is free for the game.
                        if (pace is { } most && TimeSpan.FromSeconds((double)(read - had) / most) - clock.Elapsed is { Ticks: > 0 } early)
                        {
                            await Task.Delay(early, ct);
                            stall.CancelAfter(StallTimeout);
                        }
                    }
                    onBytes(read);
                }

                if (read < package.PackedSize)
                    throw new IOException($"only {read:N0} of {package.PackedSize:N0} bytes came");
                string hash = Md5Of(part);
                if (hash != package.Signature)
                    throw new DamagedDownloadException($"Checksum mismatch for {package.Name}: expected {package.Signature}, got {hash}");
                File.Move(part, package.DownloadPath, overwrite: true);

                Logger.Info(ident, $"Downloaded {package.Name}");
                return;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                if (ex is DamagedDownloadException)
                    TryDelete(part);   // There's no telling which piece of it is wrong.
                // Than ever, not than this try started: a server that always sends it from the beginning would go on for good.
                bool further = ex is not DamagedDownloadException && read - best >= WorthGoingOn;
                best = Math.Max(best, read);
                failures = further ? 1 : failures + 1;
                string reason = ex is OperationCanceledException ? $"no data for {StallTimeout.TotalSeconds:0}s" : ex.Message;
                if (failures >= MostFailures)
                    throw new HttpRequestException($"Couldn't download {package.Name} after {MostFailures} attempts without getting any further ({reason})", ex);

                Logger.Warn(ident, $"{package.Name} stopped at {read:N0} bytes ({failures} in a row): {reason}");
                await Task.Delay(failures * RetryDelay, ct);
            }
        }
    }

    /// <summary>
    /// It is there and whole. One that can't be read (an antivirus has it open, say) counts as not: it is
    /// downloaded, and that tries more than once.
    /// </summary>
    private static bool IsIntact(string path, Package package)
    {
        try
        {
            return File.Exists(path) && Md5Of(path) == package.Signature;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn("Bootstrapper::IsIntact", $"{package.Name}: {ex.Message}");
            return false;
        }
    }

    private static void ExtractPackage(Package package, string versionDir, IReadOnlyDictionary<string, string> map)
    {
        // Trailing separator so "...\version-ab" can't be matched by a sibling like "...\version-abc".
        string root = Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(Path.Combine(versionDir, map[package.Name]))) + Path.DirectorySeparatorChar;
        using var zip = ZipFile.OpenRead(package.DownloadPath);

        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
                continue;

            string dest = Path.GetFullPath(Path.Combine(root, entry.FullName.Replace('/', '\\')));
            if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Refusing to extract '{entry.FullName}' outside the version folder");

            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            entry.ExtractToFile(dest, overwrite: true);
        }
    }

    private async Task EnsureWebView2(string versionDir, CancellationToken ct)
    {
        const string ident = "Bootstrapper::EnsureWebView2";
        if (IsWebView2Installed())
            return;

        string installer = Path.Combine(versionDir, "WebView2RuntimeInstaller", "MicrosoftEdgeWebview2Setup.exe");
        if (!File.Exists(installer))
        {
            Logger.Warn(ident, "WebView2 runtime missing and this Roblox version ships no installer");
            return;
        }

        Report(BootstrapPhase.Installing, L.T("Installing WebView2 runtime"));
        Process? started = null;
        try
        {
            started = Process.Start(new ProcessStartInfo(installer, "/silent /install") { UseShellExecute = false });
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            // Blocked by an antivirus or by the PC's rules. Roblox itself is ready: failing here, it would be installed all over at every launch.
            Logger.Warn(ident, $"WebView2 installer didn't start: {ex.Message}");
        }
        using var process = started;
        if (process is null)
            return;

        // A stuck installer must not hold the launch hostage; Roblox can still start without it.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Logger.Warn(ident, "WebView2 installer didn't finish within 3 minutes; continuing without waiting");
        }
    }

    private static bool IsWebView2Installed()
    {
        static bool Has(RegistryKey hive, string key)
        {
            using var k = hive.OpenSubKey(key);
            return k?.GetValue("pv") is string pv && pv.Length > 0 && pv != "0.0.0.0";
        }

        return Has(Registry.LocalMachine, WebView2ClientKey.Replace(@"SOFTWARE\", @"SOFTWARE\WOW6432Node\"))
               || Has(Registry.LocalMachine, WebView2ClientKey)
               || Has(Registry.CurrentUser, WebView2ClientKey);
    }

    /// <summary>
    /// Copies everything in the Modifications folder over the version folder. Files that get
    /// overwritten are backed up so removing a mod restores the original.
    /// </summary>
    private static void ApplyModifications(string versionDir)
    {
        const string ident = "Bootstrapper::ApplyModifications";
        var state = Store.State;
        string originals = Path.Combine(versionDir, OriginalsFolder);

        RefreshCustomFont(versionDir, originals);

        // A subfolder that can't be read is skipped rather than stopping Roblox from launching.
        var mods = Directory.Exists(Paths.Modifications)
            ? Directory.EnumerateFiles(Paths.Modifications, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                .Select(f => Path.GetRelativePath(Paths.Modifications, f))
                .Where(r => !r.Equals("README.txt", StringComparison.OrdinalIgnoreCase))
                .ToList()
            : new List<string>();

        // A mod that can't be written (say, Roblox has the file open) is skipped and retried next
        // launch instead of failing the whole launch. The manifest only records what really happened.
        var applied = new List<string>();
        var earlier = state.ModManifest.ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (string rel in state.ModManifest.Except(mods, StringComparer.OrdinalIgnoreCase).ToList())
        {
            string target = Path.Combine(versionDir, rel), backup = Path.Combine(originals, rel);
            try
            {
                if (File.Exists(backup))
                {
                    SafeFile.Copy(backup, target);
                    SafeFile.Delete(backup);
                }
                else if (File.Exists(target))
                {
                    SafeFile.Delete(target);
                }
                Logger.Info(ident, $"Removed mod {rel}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.Warn(ident, $"Couldn't remove mod {rel}, will retry: {ex.Message}");
                applied.Add(rel);
            }
        }

        // Roblox's own files are set aside first, and what will be there is noted down before any of it is: if this
        // launch stops halfway, the next one must not take a mod for Roblox's file, nor the other way round.
        var ready = new List<string>();
        foreach (string rel in mods)
        {
            string target = Path.Combine(versionDir, rel), backup = Path.Combine(originals, rel);
            try
            {
                if (File.Exists(target) && !File.Exists(backup) && !earlier.Contains(rel))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                    File.Copy(target, backup);
                }
                ready.Add(rel);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.Warn(ident, $"Couldn't keep Roblox's own {rel}, its mod will be retried: {ex.Message}");
            }
        }
        NoteMods(applied.Concat(ready).ToList());

        foreach (string rel in ready)
        {
            string source = Path.Combine(Paths.Modifications, rel);
            string target = Path.Combine(versionDir, rel);
            try
            {
                if (!FileStamp.IsCopy(source, target))
                {
                    if (!File.Exists(target) || new FileInfo(target).Length != new FileInfo(source).Length || Md5Of(target) != Md5Of(source))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        SafeFile.Copy(source, target);
                        Logger.Info(ident, $"Applied mod {rel}");
                    }
                    FileStamp.Give(source, target);   // The next launch sees at a glance that it is there.
                }
                applied.Add(rel);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Logger.Warn(ident, $"Couldn't apply mod {rel}, will retry: {ex.Message}");
                // Keep it tracked if an earlier launch did apply it, so removal still restores the original.
                if (earlier.Contains(rel))
                    applied.Add(rel);
            }
        }

        NoteMods(applied);
    }

    /// <summary>Which of Roblox's files are ours, on the disk at once. Nearly every launch finds them as they were.</summary>
    private static void NoteMods(List<string> manifest)
    {
        if (manifest.SequenceEqual(Store.State.ModManifest))
            return;
        Store.State.ModManifest = manifest;
        Store.SaveState();
    }

    /// <summary>
    /// Points every font family at the custom game font (or drops those rewrites when it's gone),
    /// reading Roblox's own family files: the backed-up original when a mod already replaced one.
    /// </summary>
    private static void RefreshCustomFont(string versionDir, string originals)
    {
        try
        {
            // No custom font: only the rewritten families (if any) need removing, nothing to read.
            if (ModCatalog.CurrentFile(ModCatalog.Font) is null)
            {
                ModCatalog.RebuildFontFamilies(Array.Empty<(string, string)>());
                return;
            }
            string families = Path.Combine(versionDir, ModCatalog.FamiliesFolder.Replace('/', '\\'));
            var files = Directory.Exists(families)
                ? Directory.EnumerateFiles(families, "*.json").Select(file =>
                {
                    string name = Path.GetFileName(file);
                    string backup = Path.Combine(originals, ModCatalog.FamiliesFolder.Replace('/', '\\'), name);
                    return (name, File.ReadAllText(File.Exists(backup) ? backup : file));
                }).ToList()
                : new List<(string, string)>();
            ModCatalog.RebuildFontFamilies(files);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn("Bootstrapper::RefreshCustomFont", ex.Message);
        }
    }

    /// <summary>
    /// Roblox keeps its automatic graphics level per game in %LocalAppData%\Roblox\frm.cfg. After a
    /// pinned quality is removed, every game would start from that pinned level (quality 1 looks
    /// blurry), so the file goes and Roblox rebuilds it. Retried next launch if Roblox holds it.
    /// </summary>
    private static void ResetQualityCacheIfAsked()
    {
        if (!Store.State.ResetQualityCache)
            return;
        string cache = Path.Combine(Paths.LocalAppData, "Roblox", "frm.cfg");
        try
        {
            if (File.Exists(cache))
                File.Delete(cache);
            Store.State.ResetQualityCache = false;
            Logger.Info("Bootstrapper::ResetQualityCache", "Cleared Roblox's per-game graphics level cache");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn("Bootstrapper::ResetQualityCache", ex.Message);
        }
    }

    private static void WriteFastFlags(string versionDir, IReadOnlyDictionary<string, string> flags)
    {
        string dir = Path.Combine(versionDir, "ClientSettings");
        Directory.CreateDirectory(dir);
        string file = Path.Combine(dir, "ClientAppSettings.json");
        SafeFile.AllowChanges(file);   // Some people lock it by hand, to keep their flags.
        SafeFile.WriteText(file, JsonSerializer.Serialize(flags, new JsonSerializerOptions { WriteIndented = true }));
    }

    private void StartRoblox(string versionDir)
    {
        // Multi-instance: a window already open from this folder would take this launch over
        // (Roblox's NoReload), so the new one starts from a folder of its own.
        bool multi = MultiInstance.IsWanted && !Studio;
        string folder = multi ? MultiInstance.PlayerFolder(versionDir) : versionDir;
        var psi = new ProcessStartInfo(Path.Combine(folder, Executable))
        {
            WorkingDirectory = folder,
            UseShellExecute = false,
        };
        // One argument, quoted if needed: a link with a space or quote can't split into several.
        if (launch.RobloxArgs.Length > 0)
            psi.ArgumentList.Add(launch.RobloxArgs);

        if (!Studio)
            Optimizer.BeforeLaunch(psi.FileName, Path.Combine(versionDir, Executable));
        // Only the player is followed afterwards (Discord, server notice, history); Studio isn't.
        if (!Studio)
            LaunchedAt = DateTime.UtcNow;
        using var process = Process.Start(psi) ?? throw new InvalidOperationException($"{AppName} did not start");
        Logger.Info("Bootstrapper::StartRoblox", $"Started {AppName} (PID {process.Id}){(string.Equals(Path.GetFullPath(folder), Path.GetFullPath(versionDir), StringComparison.OrdinalIgnoreCase) ? "" : $" from {folder}")}");
        // Until the player has claimed its folder, a launch right after this one would pick the same.
        if (multi)
            MultiInstance.WaitUntilRegistered(folder, TimeSpan.FromSeconds(10));
        // Programs set to open with Roblox (Settings → Open with Roblox); never with Studio.
        if (!Studio)
            Integrations.StartAll();
    }

    /// <summary>
    /// Roblox (or Studio) is running from this version folder, directly or through one of the
    /// multi-instance junctions: its files must not be deleted or replaced.
    /// </summary>
    public static bool IsVersionInUse(string versionDir) =>
        IsRunningFrom(versionDir, PlayerExecutable) || IsRunningFrom(versionDir, StudioExecutable);

    private static bool IsRunningFrom(string versionDir, string executable)
    {
        static string Folder(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) + Path.DirectorySeparatorChar;
        string target = Folder(versionDir);
        var dirs = new List<string> { target };
        // An extra window runs from Instances\N, a junction to the version folder: its path doesn't say which version.
        try
        {
            if (Directory.Exists(MultiInstance.InstancesFolder))
                foreach (var junction in new DirectoryInfo(MultiInstance.InstancesFolder).EnumerateDirectories())
                    if (junction.LinkTarget is { } link && string.Equals(Folder(link), target, StringComparison.OrdinalIgnoreCase))
                        dirs.Add(Folder(junction.FullName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        // Not Process.MainModule: that looks inside the process, which a protected Roblox refuses, and it would pass for closed.
        var windows = new WindowsOptimizerSystem();
        return windows.Processes(Path.GetFileNameWithoutExtension(executable))
            .Any(p => windows.PathOf(p) is { } file && dirs.Any(d => file.StartsWith(d, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Deletes every version folder but the player's, Studio's and a pinned one.</summary>
    private static void CleanupOldVersions(params string?[] keep)
    {
        foreach (string dir in Directory.EnumerateDirectories(Paths.Versions))
        {
            if (keep.Any(k => k is not null && Path.GetFileName(dir).Equals(k, StringComparison.OrdinalIgnoreCase)))
                continue;
            // A window still open on the old version (multi-instance) keeps it until it closes.
            if (IsVersionInUse(dir))
            {
                Logger.Info("Bootstrapper::CleanupOldVersions", $"Keeping {dir} for now: Roblox is still running from it");
                continue;
            }
            try
            {
                SafeFile.DeleteFolder(dir);
                Logger.Info("Bootstrapper::CleanupOldVersions", $"Deleted {dir}");
            }
            catch (Exception ex)
            {
                Logger.Warn("Bootstrapper::CleanupOldVersions", $"Failed to delete {dir}: {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Drops cached packages no install uses. Fresh ones stay: they are the next Roblox version,
    /// fetched in the background while a game ran (Prefetch), which installing Studio must not throw away.
    /// </summary>
    private static void CleanupDownloadCache(IEnumerable<string> keepSignatures)
    {
        var wanted = keepSignatures.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (string file in Directory.EnumerateFiles(Paths.Downloads))
            if (!wanted.Contains(Path.GetFileName(file)) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > FreshDownload)
                TryDelete(file);
    }

    private static readonly TimeSpan FreshDownload = TimeSpan.FromDays(2);

    private static string Md5Of(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(MD5.HashData(stream));
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }


    private void Report(BootstrapPhase phase, string status, double? fraction = null, string? detail = null) =>
        progress.Report(new BootstrapProgress(phase, status, fraction, detail));
}
