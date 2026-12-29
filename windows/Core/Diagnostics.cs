using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace BloxCode.Core;

/// <summary>
/// "Save a report": one zip with versions, the PC, the settings and Blox Code's recent logs, to send
/// when something goes wrong on a PC nobody else can look at. It leaves out the Windows user name,
/// the games played, the programs added to Settings and Roblox's own logs, which name the account.
/// </summary>
public static class Diagnostics
{
    private const int MaxLogs = 10;

    public static string SuggestedName => $"BloxCode-report-{DateTime.Now:yyyyMMdd-HHmmss}.zip";

    public static async Task<string> ReportAsync()
    {
        var pc = await PcInspector.InspectAsync();
        var report = new StringBuilder();
        void Line(string key, string? value) => report.Append(key).Append(": ").AppendLine(value is { Length: > 0 } ? value : "(unknown)");
        static string? Gb(long? bytes) => bytes is { } b ? $"{b / 1073741824.0:0.0} GB" : null;

        Line("Blox Code", $"{Updater.Current} ({(Paths.IsRunningInstalled ? "installed" : "portable")})");
        Line("Windows", Environment.OSVersion.VersionString);
        Line("Processor", $"{PcInspector.ProcessorName} ({Environment.ProcessorCount} threads)");
        Line("Memory", $"{Gb(pc.RamTotal)}, {Gb(pc.RamAvailable)} free");
        Line("Graphics", $"{pc.Gpu?.Name}, driver from {pc.GpuDriverDate?.ToString("yyyy-MM-dd") ?? "(unknown)"}");
        Line("Disk free", Gb(pc.DiskFree));
        Line("Roblox", Store.State.VersionGuid ?? "not downloaded yet");
        Line("Channel", Store.Settings.Channel);
        Line("Pinned version", Store.Settings.PinnedVersion ?? "no");
        Line("Roblox running", $"{pc.RobloxWindows} with a window, {pc.HiddenRoblox} hidden");
        Line("Opens Roblox links", Installer.CurrentProtocolHandler() switch
        {
            null => "nothing",
            _ when Installer.IsDefaultLauncher => "Blox Code",
            { } command when Installer.IsRobloxsOwn(command) => "Roblox's own launcher",
            _ => "another program",
        });
        Line("Fast Flags", Store.Settings.FastFlags.Count.ToString());
        Line("Mods", Store.State.ModManifest.Count == 0 ? "none" : string.Join(", ", Store.State.ModManifest));
        return report.ToString();
    }

    public static async Task WriteAsync(string path)
    {
        string report = await ReportAsync();
        // Written beside the target first: a failure halfway leaves no broken zip behind.
        string temp = path + ".tmp";
        try
        {
            File.Delete(temp);   // Left by one that was cut short.
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                Add(zip, "report.txt", report);
                Add(zip, "Settings.json", ReportPrivacy.SettingsText());
                if (Directory.Exists(Paths.Logs))
                    foreach (string log in Directory.EnumerateFiles(Paths.Logs, "*.log").OrderByDescending(File.GetLastWriteTimeUtc).Take(MaxLogs))
                        if (ReadShared(log) is { } text)
                            Add(zip, "logs/" + Path.GetFileName(log), WithoutPrograms(text));
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
        Logger.Info("Diagnostics::Write", path);
    }

    public static string Mask(string text) => ReportPrivacy.Mask(text);

    /// <summary>Drops the log lines that name the person's other programs and the games they made shortcuts for.</summary>
    public static string WithoutPrograms(string log) =>
        Regex.Replace(log, @"(?m)^[^\r\n]*\[(?:Integrations::|GameShortcuts::|(?:Optimizer|PlaySession)::(?![^\r\n]*Roblox)[^\r\n]*\(PID )[^\r\n]*\r?\n?", "");

    private static void Add(ZipArchive zip, string name, string text)
    {
        using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
        writer.Write(Mask(text));
    }

    /// <summary>Today's log is still open for writing; share it instead of failing on it.</summary>
    private static string? ReadShared(string path)
    {
        try
        {
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn("Diagnostics::ReadShared", $"{path}: {ex.Message}");
            return null;
        }
    }
}
