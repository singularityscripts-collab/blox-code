using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text.Json;

namespace BloxCode.Core;

/// <summary>A newer release: where this platform's file is and what it must hash to.</summary>
public sealed record UpdateInfo(Version Version, string Tag, string DownloadUrl, long Size, string Sha256);

/// <summary>
/// Keeps Blox Code itself current, following the flow recovered from Bloxstrap: find the latest
/// release, download its exe into Temp\Updates, start it with -upgrade, and let that new process
/// copy itself over the installed exe once the old one has exited.
///
/// Releases come from the project's GitHub page. Asking which one is the latest costs a redirect,
/// which GitHub doesn't ration; its API, which allows 60 questions an hour per address (shared by a
/// whole school or mobile network), is only asked when there is something to download. The file only
/// runs if its size and SHA-256 are the ones GitHub recorded when the release was published.
/// </summary>
public static partial class Updater
{
    private const string MutexName = "BloxCode-AutoUpdater";

    private static string? Metadata(string key) => typeof(Updater).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(a => a.Key == key)?.Value is { Length: > 0 } value ? value.Trim() : null;

    /// <summary>The GitHub repository whose releases are followed, "owner/name" (UpdateRepository in Directory.Build.props).</summary>
    public static string? Repository { get; } = Metadata("UpdateRepository") is { } name && RepositoryName().IsMatch(name) ? name : null;

    /// <summary>
    /// BLOXCODE_UPDATE_SERVER stands in for GitHub in tests. Only a server on this same PC is
    /// accepted, so the variable can't be used to feed Blox Code a program from somewhere else.
    /// </summary>
    private static string? TestServer =>
        Uri.TryCreate(Environment.GetEnvironmentVariable("BLOXCODE_UPDATE_SERVER"), UriKind.Absolute, out var server) && server.IsLoopback
            ? server.GetLeftPart(UriPartial.Authority) : null;

    /// <summary>Where the "Source code" buttons go, or null to hide them.</summary>
    public static string? Homepage { get; } = Metadata("HomepageUrl");

    /// <summary>The Discord application for Rich Presence (DiscordAppId in Directory.Build.props; BLOXCODE_DISCORD_APP overrides it for testing).</summary>
    public static string? DiscordAppId { get; } =
        Environment.GetEnvironmentVariable("BLOXCODE_DISCORD_APP") is { Length: > 0 } test ? test.Trim() : Metadata("DiscordAppId");

    public static bool IsConfigured => Repository is not null;

    public static Version Current { get; } = Trim(typeof(Updater).Assembly.GetName().Version ?? new Version(1, 0, 0));

    // Linux keeps downloads out of /tmp, which some systems mount noexec (the update has to run from there).
    public static string UpdatesFolder => Path.Combine(Paths.Cache, Paths.IsXdg ? "updates" : "Updates");

    /// <summary>The release asset this platform runs: the WPF exe on Windows, the AppImage on Linux.</summary>
    public static string AssetName => OperatingSystem.IsWindows() ? "BloxCode.exe" : "BloxCode-x86_64.AppImage";

    private static string AssetExtension => Path.GetExtension(AssetName);

    /// <summary>Platform work after the installed copy was replaced (Windows: the Apps &amp; Features entry).</summary>
    public static Action? AfterUpgrade { get; set; }

    /// <summary>
    /// Returns the newer release, or null when already current (or when it has no file for this
    /// system). <paramref name="patience"/> is how long the first question may take, as every start
    /// waits for it; once there is a newer version, its details get longer.
    /// </summary>
    public static async Task<UpdateInfo?> CheckAsync(HttpClient http, TimeSpan patience, CancellationToken ct)
    {
        return Repository is { } repository ? await LatestAsync(http, repository, AssetName, patience, Current, ct) : null;
    }

    /// <summary>
    /// A repository's latest release with a file of that name, or null when there is none or it isn't newer than
    /// <paramref name="current"/>. Null there means that whatever is out is wanted.
    /// </summary>
    public static async Task<UpdateInfo?> LatestAsync(HttpClient http, string repository, string assetName, TimeSpan patience, Version? current, CancellationToken ct)
    {
        const string ident = "Updater::Check";
        string? tag = await WithinAsync(patience, token => LatestTagAsync(http, repository, token), ct);
        if (tag is null || !TryParseTag(tag, out var latest))
        {
            Logger.Warn(ident, $"{repository} has no release to compare with ({tag ?? "none"})");
            return null;
        }
        if (latest <= current)
        {
            Logger.Info(ident, $"Up to date ({current}, latest {latest})");
            return null;
        }

        byte[] release = await WithinAsync(TimeSpan.FromSeconds(15), token => GetReleaseAsync(http, repository, tag, token), ct);
        var info = ReadRelease(release, tag, assetName, $"{TestServer ?? "https://github.com"}/{repository}/releases/download/");
        if (info is null)
            Logger.Warn(ident, $"{tag} has no {assetName}");
        else
            Logger.Info(ident, $"{repository}: {current?.ToString() ?? "nothing"} -> {info.Version}");
        return info;
    }

    private static async Task<T> WithinAsync<T>(TimeSpan limit, Func<CancellationToken, Task<T>> work, CancellationToken ct)
    {
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(limit);
        try { return await work(timer.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("GitHub took too long to answer."); }
    }

    /// <summary>The tag /releases/latest leads to. Drafts and pre-releases never show up there.</summary>
    private static async Task<string?> LatestTagAsync(HttpClient http, string repository, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, $"{TestServer ?? "https://github.com"}/{repository}/releases/latest");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        const string marker = "/releases/tag/";
        string path = response.RequestMessage?.RequestUri?.AbsolutePath ?? "";
        int at = path.IndexOf(marker, StringComparison.Ordinal);
        return at < 0 ? null : Uri.UnescapeDataString(path[(at + marker.Length)..]);
    }

    private static async Task<byte[]> GetReleaseAsync(HttpClient http, string repository, string tag, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"{TestServer ?? "https://api.github.com"}/repos/{repository}/releases/tags/{Uri.EscapeDataString(tag)}");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        if (http.DefaultRequestHeaders.UserAgent.Count == 0)
            request.Headers.UserAgent.ParseAdd($"BloxCode/{Current}");   // The API refuses requests without one.
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    /// <summary>
    /// Reads one release as GitHub's API describes it; null when it isn't a finished release or has
    /// no such file. Throws when the file is there without a usable size or checksum.
    /// </summary>
    public static UpdateInfo? ReadRelease(byte[] json, string tag, string assetName, string downloads)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.GetProperty("tag_name").GetString() != tag || !TryParseTag(tag, out var version))
            throw new InvalidDataException($"GitHub answered about another release than {tag}.");
        if (root.GetProperty("draft").GetBoolean() || root.GetProperty("prerelease").GetBoolean())
            return null;

        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (asset.GetProperty("name").GetString() != assetName || asset.GetProperty("state").GetString() != "uploaded")
                continue;
            string digest = asset.TryGetProperty("digest", out var value) ? value.GetString() ?? "" : "";
            string sha256 = digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..].ToLowerInvariant() : "";
            long size = asset.GetProperty("size").GetInt64();
            if (size <= 0 || sha256.Length != 64 || !sha256.All(Uri.IsHexDigit))
                throw new InvalidDataException($"GitHub gave no checksum for {assetName} in {tag}.");
            return new UpdateInfo(version, tag, $"{downloads}{Uri.EscapeDataString(tag)}/{assetName}", size, sha256);
        }
        return null;
    }

    /// <summary>"v1.15.0" or "1.15.0"; anything else isn't a version of Blox Code.</summary>
    public static bool TryParseTag(string tag, out Version version)
    {
        version = new Version(0, 0, 0);
        if (!VersionTag().IsMatch(tag) || !Version.TryParse(tag.TrimStart('v'), out var parsed))
            return false;
        version = Trim(parsed);
        return true;
    }

    /// <summary>What went wrong with a check or a download, in words for the person at the screen.</summary>
    public static string Explain(Exception ex) => ex switch
    {
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests }
            => L.T("GitHub asked for a pause. Try again in a while."),
        HttpRequestException { StatusCode: { } status } => L.F($"GitHub answered with an error ({(int)status})."),
        HttpRequestException or TimeoutException or OperationCanceledException => L.T("GitHub didn't answer. Check your internet connection."),
        InvalidDataException or JsonException => L.T("What arrived doesn't match the release on GitHub, so it was thrown away."),
        // The connection fell in the middle of the file.
        HttpIOException or IOException { InnerException: System.Net.Sockets.SocketException } => L.T("The connection dropped halfway. Check your internet connection."),
        _ => SafeFile.Explain(ex),
    };

    [GeneratedRegex(@"^v?\d{1,5}(\.\d{1,5}){1,2}$")]
    private static partial Regex VersionTag();

    [GeneratedRegex(@"^[A-Za-z0-9-]+/[A-Za-z0-9._-]+$")]
    private static partial Regex RepositoryName();

    public static async Task<string> DownloadAsync(HttpClient http, UpdateInfo info, IProgress<(long Done, long Total)> progress, CancellationToken ct, string? name = null)
    {
        Directory.CreateDirectory(UpdatesFolder);
        // A name of its own per download: two links opened together each fetch the update without
        // tripping over the other's half-written (or already running) file. Leftovers go on a later start.
        string path = Path.Combine(UpdatesFolder, $"{name ?? "BloxCode"}-{info.Version}-{Guid.NewGuid().ToString("N")[..8]}{AssetExtension}");

        for (int attempt = 1; ; attempt++)
        {
            try
            {
                await DownloadFileAsync(http, info.DownloadUrl, path, info, progress, ct);
                Paths.MakeExecutable(path);
                Logger.Info("Updater::Download", $"Downloaded {info.Tag} from {info.DownloadUrl} to {path}");
                return path;
            }
            catch (Exception ex)
            {
                try { File.Delete(path); } catch { }
                if (ct.IsCancellationRequested || attempt == 3)
                    throw;
                Logger.Warn("Updater::Download", $"Attempt {attempt} failed: {ex.Message}");
                await Task.Delay(TimeSpan.FromSeconds(attempt), ct);
            }
        }
    }

    private static async Task DownloadFileAsync(HttpClient http, string url, string path, UpdateInfo info, IProgress<(long Done, long Total)> progress, CancellationToken ct)
    {
        // Same idle watchdog as package downloads: HttpClient.Timeout doesn't cover the body.
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stall.CancelAfter(TimeSpan.FromSeconds(30));

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long read = 0;
        using (var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stall.Token))
        {
            response.EnsureSuccessStatusCode();

            await using var source = await response.Content.ReadAsStreamAsync(stall.Token);
            await using var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true);

            var buffer = new byte[1 << 16];
            long reported = 0;
            int n;
            while ((n = await source.ReadAsync(buffer, stall.Token)) > 0)
            {
                stall.CancelAfter(TimeSpan.FromSeconds(30));
                read += n;
                if (read > info.Size)
                    throw new InvalidDataException("The update download is larger than the release says.");
                hash.AppendData(buffer, 0, n);
                await file.WriteAsync(buffer.AsMemory(0, n), ct);
                if (read - reported >= 1 << 18)
                {
                    progress.Report((read, info.Size));
                    reported = read;
                }
            }
            progress.Report((read, info.Size));
        }

        if (read != info.Size)
            throw new InvalidDataException("The update download was cut short.");

        string actual = Convert.ToHexStringLower(hash.GetHashAndReset());
        if (actual != info.Sha256)
            throw new InvalidDataException($"The downloaded update failed its checksum (expected {info.Sha256}, got {actual}).");
    }

    /// <summary>Starts the downloaded exe in upgrade mode, forwarding the original launch arguments.</summary>
    public static void LaunchUpgrade(string exe, IEnumerable<string> forwardArgs)
    {
        var psi = StartInfo(exe);
        psi.ArgumentList.Add("-upgrade");
        foreach (string arg in forwardArgs)
            psi.ArgumentList.Add(arg);
        Process.Start(psi)?.Dispose();
    }

    /// <summary>
    /// How to start a copy of Blox Code. An AppImage that had to be unpacked (no FUSE) passes that
    /// on, otherwise the next copy would fail to open.
    /// </summary>
    public static ProcessStartInfo StartInfo(string exe)
    {
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false };
        if (Paths.IsExtractedAppImage)
            psi.Environment["APPIMAGE_EXTRACT_AND_RUN"] = "1";
        return psi;
    }

    /// <summary>
    /// Runs inside the freshly downloaded exe: replace the installed copy, refresh the install
    /// metadata, then hand over to the installed exe. Returns false if the copy couldn't be made.
    /// </summary>
    public static bool ApplyUpgrade(IEnumerable<string> forwardArgs)
    {
        const string ident = "Updater::ApplyUpgrade";
        using var mutex = new Mutex(false, MutexName);
        bool owned = false;

        try
        {
            try { owned = mutex.WaitOne(TimeSpan.FromSeconds(10)); }
            catch (AbandonedMutexException) { owned = true; }
            if (!owned)
            {
                Logger.Warn(ident, "Failed to update! (Could not obtain the updater mutex)");
                return false;
            }

            // The old process may still be closing; wait for it to let go of the file.
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    Paths.InstallExecutable(Paths.Process, Paths.Application);
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 10)
                {
                    Logger.Info(ident, "Waiting for write permissions to update");
                    Thread.Sleep(500);
                }
            }

            // The new copy is in place; a shortcut or registry hiccup must not turn that into a failure.
            try { AfterUpgrade?.Invoke(); }
            catch (Exception ex) { Logger.Error(ident, ex); }

            Store.State.JustUpdatedTo = Current.ToString();
            Store.State.InstalledVersion = Current.ToString();
            Store.SaveState();
            Logger.Info(ident, $"Upgraded installed copy to {Current}");
        }
        catch (Exception ex)
        {
            Logger.Error(ident, ex);
            return false;
        }
        finally
        {
            if (owned)
                mutex.ReleaseMutex();
        }

        RunInstalled(forwardArgs);
        return true;
    }

    /// <summary>
    /// The version of the installed copy when this one, opened from somewhere else (a file just
    /// downloaded), is newer; null otherwise. Without offering to replace it, opening the new file
    /// would change nothing: links and shortcuts would go on starting the old one.
    /// </summary>
    public static Version? OlderInstalledCopy()
    {
        // Only a file that is the whole program can take its place: a build folder's can't.
        bool wholeProgram = OperatingSystem.IsWindows() ? typeof(Updater).Assembly.Location.Length == 0 : Paths.IsAppImage;
        if (!wholeProgram || Paths.IsRunningInstalled || !File.Exists(Paths.Application))
            return null;
        // An AppImage doesn't carry its version where it can be read: the installed one notes it down.
        // One from before that (up to 1.15.0) left no note, and is older for sure.
        string? text = OperatingSystem.IsWindows() ? FileVersionInfo.GetVersionInfo(Paths.Application).FileVersion : Store.State.InstalledVersion ?? "1.0.0";
        return Version.TryParse(text, out var installed) && Trim(installed) < Current ? Trim(installed) : null;
    }

    /// <summary>Notes which version is installed, for <see cref="OlderInstalledCopy"/>; called when the installed copy starts.</summary>
    public static void NoteInstalledVersion()
    {
        if (!Paths.IsRunningInstalled || Store.State.InstalledVersion == Current.ToString())
            return;
        Store.State.InstalledVersion = Current.ToString();
        Store.SaveState();
    }

    /// <summary>Starts the installed copy with the original arguments, skipping its update check.</summary>
    public static bool RunInstalled(IEnumerable<string> forwardArgs) => RunCopy(Paths.Application, forwardArgs);

    /// <summary>Starts a copy of Blox Code with -noupdate and the given arguments; false (logged) if it can't.</summary>
    public static bool RunCopy(string exe, IEnumerable<string> forwardArgs)
    {
        if (!File.Exists(exe))
            return false;
        try
        {
            var psi = StartInfo(exe);
            psi.WorkingDirectory = Path.GetDirectoryName(exe)!;
            psi.ArgumentList.Add("-noupdate");
            foreach (string arg in forwardArgs)
                psi.ArgumentList.Add(arg);
            Process.Start(psi)?.Dispose();
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Logger.Error("Updater::RunCopy", ex);
            return false;
        }
    }

    /// <summary>Deletes leftover downloads once we're no longer running from that folder.</summary>
    public static void CleanupUpdatesFolder()
    {
        // Copies of Blox Code an update moved aside while they were still running.
        if (OperatingSystem.IsWindows())
            Paths.DeleteOldExecutables(Paths.Application);

        if (!Directory.Exists(UpdatesFolder) || Paths.Process.StartsWith(UpdatesFolder, Paths.PathComparison))
            return;
        foreach (string file in Directory.EnumerateFiles(UpdatesFolder))
        {
            try
            {
                // Written to just now: another Blox Code is downloading it, or about to start it.
                if (DateTime.UtcNow - File.GetLastWriteTimeUtc(file) > TimeSpan.FromMinutes(2))
                    File.Delete(file);
            }
            catch { }
        }
    }

    private static Version Trim(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));
}
