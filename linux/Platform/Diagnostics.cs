using System.IO.Compression;
using System.Text;
using BloxCode.Core;
using BloxCode.Linux.Runtime;

namespace BloxCode.Linux.Platform;

/// <summary>
/// "Export diagnostics": one zip with versions, the Sober setup and recent logs, to send when
/// something goes wrong on a machine nobody else can look at. It leaves out the user
/// name, the games played and the Roblox account; see <see cref="ReportPrivacy"/>.
/// </summary>
public static class Diagnostics
{
    public static async Task<string> ReportAsync(CancellationToken ct = default)
    {
        var report = new StringBuilder();
        void Line(string key, string? value) => report.Append(key).Append(": ").AppendLine(value ?? "(none)");
        // Flatpak stuck or broken is just when a report is wanted: that line tells it, and the rest still comes.
        async Task Ask(string key, Func<Task<string?>> ask)
        {
            try { Line(key, await ask()); }
            catch (Exception ex) when (!ct.IsCancellationRequested) { Line(key, $"error: {ex.Message}"); }
        }

        Line("Blox Code", $"{Updater.Current} ({(Paths.IsAppImage ? "AppImage" : "not an AppImage")}, {(DesktopIntegration.IsInstalled ? "installed" : "not installed")})");
        Line("Running from", Paths.Process);
        Line("Distro", $"{Distro.Current.Name} (id {Distro.Current.Id}, like {string.Join(' ', Distro.Current.IdLike)}, family {Distro.Current.Family})");
        Line("Session", Distro.Session);
        Line("Kernel", ReadFirstLine("/proc/version"));
        Line("Link handler", await SafeAsync(DesktopIntegration.CurrentHandlerAsync()));

        if (Sober.Flatpak is { } flatpak)
        {
            Line("Flatpak", (await Proc.TryRunAsync(flatpak.File, flatpak.Prefix.Append("--version"), TimeSpan.FromSeconds(10), ct))?.Output.Trim());
            await Ask("Sober", async () =>
            {
                var status = await Sober.DetectAsync(ct);
                return $"{status.State} {status.Version} {status.Installation}".Trim();
            });
            Line("Remotes", (await Proc.TryRunAsync(flatpak.File, flatpak.Prefix.Concat(new[] { "remotes", "--columns=name,options" }), TimeSpan.FromSeconds(10), ct))?.Output.Trim().Replace('\n', ';'));
            await Ask("NVIDIA GL extensions", async () => string.Join(", ", await Sober.NvidiaGlExtensionsAsync(ct)));
        }
        else
        {
            Line("Flatpak", "not found on PATH");
        }

        Line("NVIDIA driver", Sober.NvidiaDriver());
        await Ask("NVIDIA check", async () => await Sober.CheckNvidiaAsync(ct) ?? "ok");
        Line("Sober running", Sober.IsRunning.ToString());
        Line("Fast Flags", Store.Settings.FastFlags.Count.ToString());
        Line("Mods", $"{ModSync.ListMods().Count} in Modifications, {Store.State.ModManifest.Count} in Sober's overlay");
        Line("Roblox APK", ApkAssets.FindApk());
        return report.ToString();
    }

    /// <summary>Writes the zip into the home folder and returns its path.</summary>
    public static async Task<string> ExportAsync(CancellationToken ct = default)
    {
        string path = Path.Combine(Paths.Home, $"BloxCode-diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.zip");
        string report = await ReportAsync(ct);

        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("report.txt");
            await using (var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                await writer.WriteAsync(ReportPrivacy.Mask(report));
            await using (var writer = new StreamWriter(zip.CreateEntry("bloxcode/Settings.json").Open(), new UTF8Encoding(false)))
                await writer.WriteAsync(ReportPrivacy.Mask(ReportPrivacy.SettingsText()));

            AddFile(zip, Sober.ConfigFile, "sober/config.json");
            AddFile(zip, Sober.SoberLog, "logs/sober.log");
            AddFile(zip, "/etc/os-release", "system/os-release");

            if (Directory.Exists(Paths.Logs))
            {
                foreach (string log in Directory.EnumerateFiles(Paths.Logs, "*.log")
                             .Where(f => !f.EndsWith("sober.log", StringComparison.Ordinal))
                             .OrderByDescending(File.GetLastWriteTimeUtc).Take(10))
                    AddFile(zip, log, "logs/" + Path.GetFileName(log));
            }
        }

        Logger.Info("Diagnostics::Export", path);
        return path;
    }

    public static void AddFile(ZipArchive zip, string path, string name)
    {
        try
        {
            if (!File.Exists(path))
                return;
            // Logs are still open for writing; share the file instead of failing on it.
            using var source = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            using var target = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            // Sober's log may hold the link it was opened with, and with it the ticket that signs in to the account.
            while (source.ReadLine() is { } line)
                target.WriteLine(ReportPrivacy.Mask(line));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn("Diagnostics::AddFile", $"{path}: {ex.Message}");
        }
    }

    private static string? ReadFirstLine(string path)
    {
        try { return File.Exists(path) ? File.ReadLines(path).FirstOrDefault()?.Trim() : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    private static async Task<string?> SafeAsync(Task<string?> task)
    {
        try { return await task; }
        catch (Exception ex) { return $"error: {ex.Message}"; }
    }
}
