using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BloxCode.Core;

/// <summary>What a restored backup brought back.</summary>
public sealed record BackupResult(int Settings, int Flags, int SkippedFlags, int Mods, int SkippedMods);

/// <summary>
/// Saves the settings, Fast Flags, profiles, pinned games and mods to one zip, and brings them back
/// on this PC or another one. A backup may come from someone else, so whatever could run a program
/// or point outside Blox Code's folders is neither saved nor restored.
/// </summary>
public static class Backup
{
    public const string SettingsEntry = "Settings.json", ModsFolder = "mods/";
    private const long MaxSettings = 4L << 20, MaxTotal = 1L << 30;
    private const int MaxFiles = 20_000;

    /// <summary>Programs and files of this PC, and choices that belong to its Roblox: they stay as they are here.</summary>
    private static readonly string[] StaysHere =
    {
        nameof(Settings.Integrations), nameof(Settings.CustomIcon), nameof(Settings.PinnedVersion), nameof(Settings.Channel),
    };

    /// <summary>Files Windows could run or load as code: a mod is pictures, sounds, fonts and the like.</summary>
    private static readonly HashSet<string> Runnable = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".dll", ".sys", ".ocx", ".cpl", ".drv", ".com", ".scr", ".pif", ".msi", ".msix", ".bat", ".cmd", ".ps1", ".psm1",
        ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".lnk", ".url", ".reg", ".jar", ".asi", ".addon", ".addon64", ".so", ".sh",
    };

    public static string SuggestedName => L.F($"Blox Code backup {DateTime.Now:yyyy-MM-dd}.zip");

    /// <summary>The setup as it was just before the last restore.</summary>
    public static string BeforeRestore => Path.Combine(Paths.StateDir, "Before restore.zip");

    public static Task WriteAsync(string path) => Task.Run(() =>
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp = path + ".tmp";
        try
        {
            File.Delete(temp);
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(zip.CreateEntry(SettingsEntry).Open()))
                    writer.Write(Portable(Store.ToJson(Store.Settings)).ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                if (Directory.Exists(Paths.Modifications))
                    foreach (string file in Directory.EnumerateFiles(Paths.Modifications, "*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
                        if (!Runnable.Contains(Path.GetExtension(file)))
                            zip.CreateEntryFromFile(file, ModsFolder + Path.GetRelativePath(Paths.Modifications, file).Replace('\\', '/'));
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    });

    private static JsonObject Portable(JsonObject settings)
    {
        foreach (string name in StaysHere)
            settings.Remove(name);
        // Programs and screen sizes belong to this PC.
        (settings[nameof(Settings.Optimizer)] as JsonObject)?.Remove(nameof(OptimizerSettings.BackgroundApps));
        (settings[nameof(Settings.Optimizer)] as JsonObject)?.Remove(nameof(OptimizerSettings.PlayResolution));
        return settings;
    }

    /// <summary>
    /// Brings a backup back: its settings replace the current ones, its mod files replace the ones
    /// with the same name and the others stay. What was there is kept in <see cref="BeforeRestore"/>.
    /// </summary>
    /// <exception cref="InvalidDataException">It isn't a Blox Code backup, or it's damaged.</exception>
    public static async Task<BackupResult> RestoreAsync(string path)
    {
        using var zip = Open(path);
        var (settings, count, flags, skipped) = ReadSettings(zip);
        // Checked before anything changes, so a bad file can't leave half a restore behind.
        var mods = zip.Entries.Where(e => e.FullName.Replace('\\', '/').StartsWith(ModsFolder, StringComparison.OrdinalIgnoreCase) && !e.FullName.EndsWith('/') && !e.FullName.EndsWith('\\')).ToList();
        if (mods.Count > MaxFiles || mods.Sum(e => e.Length) > MaxTotal)
            throw new InvalidDataException(L.T("This backup is too big to be one of Blox Code's."));

        // Restoring the safety copy itself must not write over it first.
        if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(BeforeRestore), Paths.PathComparison))
            await WriteAsync(BeforeRestore);

        return await Task.Run(() =>
        {
            int copied = 0, left = 0;
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Paths.Modifications)) + Path.DirectorySeparatorChar;
            foreach (var entry in mods)
            {
                string relative = entry.FullName.Replace('\\', '/')[ModsFolder.Length..];
                string target = Path.GetFullPath(Path.Combine(root, relative));
                if (!target.StartsWith(root, Paths.PathComparison) || relative.Contains(':')
                    || Runnable.Contains(Path.GetExtension(relative.TrimEnd('.', ' '))))
                {
                    left++;
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                SafeFile.AllowChanges(target);
                entry.ExtractToFile(target, overwrite: true);
                copied++;
            }
            Store.ReplaceSettings(settings);
            Logger.Info("Backup::Restore", $"{count} settings, {flags} flags ({skipped} skipped), {copied} mod files ({left} left out)");
            return new BackupResult(count, flags, skipped, copied, left);
        });
    }

    private static ZipArchive Open(string path)
    {
        try { return ZipFile.OpenRead(path); }
        catch (InvalidDataException) { throw new InvalidDataException(L.T("That file isn't a zip, or it's damaged.")); }
    }

    /// <summary>The settings to use: the ones here, with the backup's on top.</summary>
    private static (Settings Settings, int Count, int Flags, int Skipped) ReadSettings(ZipArchive zip)
    {
        var entry = zip.GetEntry(SettingsEntry);
        if (entry is null || entry.Length > MaxSettings)
            throw new InvalidDataException(L.T("That zip isn't a Blox Code backup."));
        try
        {
            using var reader = new StreamReader(entry.Open());
            if (JsonNode.Parse(reader.ReadToEnd()) is not JsonObject saved)
                throw new JsonException("not an object");
            Portable(saved);

            var merged = Store.ToJson(Store.Settings);
            int count = 0;
            foreach (var (name, value) in saved)
            {
                if (value is null || !merged.ContainsKey(name))
                    continue;   // From a newer version, or nothing to bring back.
                merged[name] = value.DeepClone();
                count++;
            }
            if (merged[nameof(Settings.Optimizer)] is JsonObject optimizer)
            {
                optimizer[nameof(OptimizerSettings.BackgroundApps)] = JsonSerializer.SerializeToNode(Store.Settings.Optimizer.BackgroundApps);
                optimizer[nameof(OptimizerSettings.PlayResolution)] = Store.Settings.Optimizer.PlayResolution;
            }

            var settings = Store.FromJson(merged) ?? throw new JsonException("no settings");
            (settings.FastFlags, int skipped) = FastFlagValidator.ValidOnly(settings.FastFlags);
            foreach (string profile in settings.FastFlagProfiles.Keys.ToList())
                settings.FastFlagProfiles[profile] = FastFlagValidator.ValidOnly(settings.FastFlagProfiles[profile]).Valid;
            return (settings, count, settings.FastFlags.Count, skipped);
        }
        catch (Exception ex) when (ex is JsonException or NullReferenceException or ArgumentException or InvalidOperationException)
        {
            Logger.Warn("Backup::Read", ex.Message);
            throw new InvalidDataException(L.T("The settings in this backup are damaged."));
        }
    }
}
