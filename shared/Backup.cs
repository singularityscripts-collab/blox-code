using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace BloxCode.Core;

/// <summary>What a restored backup brought back.</summary>
public sealed record BackupResult(int Settings, int Flags, int SkippedFlags, int Mods, int SkippedMods, int Visits = 0, int Notes = 0);

/// <summary>
/// Saves the settings, Fast Flags, profiles, pinned games and mods to one zip, and brings them back
/// on this PC or another one. A backup may come from someone else, so whatever could run a program
/// or point outside Blox Code's folders is neither saved nor restored. The games played, the notes
/// and the timers are about the person: they go only when asked for.
/// </summary>
public static class Backup
{
    public const string SettingsEntry = "Settings.json", ModsFolder = "mods/", HistoryEntry = "History.json", ToolsEntry = "Tools.json", NotesFolder = "notes/";
    private const long MaxSettings = 4L << 20, MaxHistory = 64L << 20, MaxNote = 1L << 20;
    /// <summary>Of the mods. Held to when saving too: what is saved can always be brought back.</summary>
    public static long MaxTotal { get; set; } = 20L << 30;
    public static int MaxFiles { get; set; } = 200_000;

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

    /// <param name="personal">Also the games played, the notes and what the Tools page keeps.</param>
    /// <exception cref="InvalidDataException">There are more mods than a backup holds.</exception>
    public static Task WriteAsync(string path, bool personal = true) => Task.Run(() =>
    {
        var mods = !Directory.Exists(Paths.Modifications) ? new() : new DirectoryInfo(Paths.Modifications)
            .EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).Where(f => !Runnable.Contains(f.Extension)).ToList();
        if (mods.Count > MaxFiles || mods.Sum(f => f.Length) > MaxTotal)
            throw new InvalidDataException(L.F($"There are too many mods for one file ({mods.Count:N0} files). Take out the ones you don't use, on the Mods page, and try again."));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temp = path + ".tmp";
        try
        {
            File.Delete(temp);
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(zip.CreateEntry(SettingsEntry).Open()))
                    writer.Write(Portable(Store.ToJson(Store.Settings)).ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
                foreach (var file in mods)
                    zip.CreateEntryFromFile(file.FullName, ModsFolder + Path.GetRelativePath(Paths.Modifications, file.FullName).Replace('\\', '/'));
                if (personal)
                    WritePersonal(zip);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(temp); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    });

    private static void WritePersonal(ZipArchive zip)
    {
        void Add(string name, string text)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open());
            writer.Write(text);
        }
        if (GameHistory.LoadAll() is { Count: > 0 } visits)
            Add(HistoryEntry, GameHistory.ToJson(visits));
        Add(ToolsEntry, Tools.ToPortableJson());
        if (Directory.Exists(GameNotes.Folder))
            foreach (string file in Directory.EnumerateFiles(GameNotes.Folder, "*.txt"))
                if (long.TryParse(Path.GetFileNameWithoutExtension(file), out long place) && GameNotes.Read(place).Text is { Length: > 0 } text)
                    Add($"{NotesFolder}{place}.txt", text);
    }

    /// <summary>The person's part of a backup, or nothing where it has none (or it is damaged: the rest is still worth having).</summary>
    private static (List<PlayedGame> Visits, ToolsData? Tools, Dictionary<long, string> Notes) ReadPersonal(ZipArchive zip)
    {
        static string? Text(ZipArchiveEntry? entry, long max)
        {
            if (entry is null || entry.Length > max)
                return null;
            using var reader = new StreamReader(entry.Open());
            return reader.ReadToEnd();
        }
        List<PlayedGame> visits = new();
        ToolsData? tools = null;
        try
        {
            if (Text(zip.GetEntry(HistoryEntry), MaxHistory) is { } history)
                visits = GameHistory.Parse(history).Where(g => g.PlaceId > 0 && g.JoinedAt > DateTime.UnixEpoch && g.JoinedAt < DateTime.UtcNow.AddDays(1)).ToList();
            foreach (var game in visits)
                game.IconUrl = PictureOf(game.IconUrl);
            if (Text(zip.GetEntry(ToolsEntry), MaxSettings) is { } saved)
                tools = Tools.Parse(saved);
        }
        catch (Exception ex) when (ex is JsonException or InvalidDataException) { Logger.Warn("Backup::ReadPersonal", ex.Message); }

        var notes = new Dictionary<long, string>();
        foreach (var entry in zip.Entries.Where(e => e.FullName.StartsWith(NotesFolder, StringComparison.Ordinal) && e.FullName.EndsWith(".txt", StringComparison.Ordinal)).Take(MaxFiles))
            try
            {
                if (long.TryParse(entry.FullName[NotesFolder.Length..^4], System.Globalization.NumberStyles.None, null, out long place) && place > 0 && Text(entry, MaxNote) is { Length: > 0 } text)
                    notes[place] = text.Length > GameNotes.MaxLength ? text[..GameNotes.MaxLength] : text;
            }
            catch (InvalidDataException ex) { Logger.Warn("Backup::ReadPersonal", ex.Message); }
        return (visits, tools, notes);
    }

    /// <summary>Only Roblox's own pictures: an address from someone else's file could tell them who opened it.</summary>
    private static string? PictureOf(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host.EndsWith(".rbxcdn.com", StringComparison.OrdinalIgnoreCase) ? url : null;

    /// <summary>Room for what is about to be unpacked: running out halfway would leave half of it.</summary>
    private static void CheckRoom(long needed)
    {
        long free;
        try { free = new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(Path.GetFullPath(Paths.Base))! : Paths.Base).AvailableFreeSpace; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return; }   // It can't be known.
        if (needed + (100L << 20) > free)
            throw new IOException(L.F($"There isn't enough room on the disk: this backup needs {Math.Ceiling(needed / 1e9 * 10) / 10:0.0} GB."));
    }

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
    /// with the same name and the others stay. Its games played, notes and timers join the ones here.
    /// What was there is kept in <see cref="BeforeRestore"/>.
    /// </summary>
    /// <exception cref="InvalidDataException">It isn't a Blox Code backup, or it's damaged.</exception>
    public static async Task<BackupResult> RestoreAsync(string path)
    {
        using var zip = Open(path);
        var (settings, count, flags, skipped) = ReadSettings(zip);
        var (visits, tools, notes) = ReadPersonal(zip);
        var saved = zip.GetEntry(SettingsEntry)!.LastWriteTime.Date;
        // Checked before anything changes, so a bad file can't leave half a restore behind.
        var mods = zip.Entries.Where(e => e.FullName.Replace('\\', '/').StartsWith(ModsFolder, StringComparison.OrdinalIgnoreCase) && !e.FullName.EndsWith('/') && !e.FullName.EndsWith('\\')).ToList();
        if (mods.Count > MaxFiles || mods.Sum(e => e.Length) > MaxTotal)
            throw new InvalidDataException(L.T("This backup is too big to be one of Blox Code's."));

        // Restoring the safety copy itself must not write over it first.
        if (!string.Equals(Path.GetFullPath(path), Path.GetFullPath(BeforeRestore), Paths.PathComparison))
            await WriteAsync(BeforeRestore);

        return await Task.Run(() =>
        {
            CheckRoom(mods.Sum(e => e.Length));
            int copied = 0, left = 0;
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Paths.Modifications)) + Path.DirectorySeparatorChar;
            foreach (var entry in mods)
            {
                string relative = entry.FullName.Replace('\\', '/')[ModsFolder.Length..];
                // A name Linux takes and Windows doesn't ("b?.txt"): only that file is left out.
                if (relative.Split('/').Any(part => part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                {
                    left++;
                    continue;
                }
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
            foreach (var (place, text) in notes)
                JoinNote(place, text, saved);
            if (tools is not null)
                Tools.Merge(tools);
            int played = visits.Count > 0 ? GameHistory.Merge(visits) : 0;
            Store.ReplaceSettings(settings);
            Logger.Info("Backup::Restore", $"{count} settings, {flags} flags ({skipped} skipped), {copied} mod files ({left} left out), {played} visits, {notes.Count} notes");
            return new BackupResult(count, flags, skipped, copied, left, played, notes.Count);
        });
    }

    /// <summary>A note of a backup, which may be older than the one here: nothing written here is lost, and restoring again adds nothing.</summary>
    private static void JoinNote(long place, string text, DateTime saved)
    {
        static string Plain(string note) => note.ReplaceLineEndings("\n").Trim();
        try
        {
            string here = GameNotes.Read(place).Text;
            if (Plain(here).Contains(Plain(text), StringComparison.Ordinal))
                return;
            if (!Plain(text).Contains(Plain(here), StringComparison.Ordinal))
            {
                string above = $"{here.TrimEnd()}\r\n\r\n{L.F($"From the backup of {saved:yyyy-MM-dd}:")}\r\n";
                if (above.Length >= GameNotes.MaxLength)
                    return;   // No room left, and what is here comes first.
                text = above + (text.Length > GameNotes.MaxLength - above.Length ? text[..(GameNotes.MaxLength - above.Length)] : text);
            }
            GameNotes.Write(place, text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn("Backup::JoinNote", ex.Message);   // The one here can't be read or changed now: it stays as it is, and the rest still comes back.
        }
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
            foreach (var game in settings.PinnedGames)
                game.IconUrl = PictureOf(game.IconUrl);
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
