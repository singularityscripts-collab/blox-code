using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace BloxCode.Core;

public enum AppTheme { System, Light, Dark }

/// <summary>
/// Windows: the look of the whole interface, light or dark either way. Manual is an assembly manual
/// (yellow frame, numbered steps), Fase a level of a pixel game, Virada that level by the sea on New Year's Eve.
/// </summary>
public enum AppStyle { Manual, Fase, Virada }

public enum AccentColor { Mint, Sky, Violet, Rose, Amber }

/// <summary>What shows through the window: nothing, the wallpaper (Mica) or what is behind it, blurred (Acrylic).</summary>
public enum WindowBackdrop { Off, Mica, Acrylic }

/// <summary>How the launch window looks: Bit walking the bar, just a title and a thin bar, or a text progress bar.</summary>
public enum LaunchTheme { Bit, Minimal, Terminal }

public sealed class Settings
{
    public const string DefaultChannel = "production";

    [JsonConverter(typeof(KnownOrDefault<AppTheme>))]
    public AppTheme Theme { get; set; } = AppTheme.System;
    /// <summary>Windows: the interface's style. A name this version doesn't know reads as the default.</summary>
    [JsonConverter(typeof(KnownOrDefault<AppStyle>))]
    public AppStyle Style { get; set; } = AppStyle.Manual;
    public string Channel { get; set; } = DefaultChannel;
    public bool AnimateMascot { get; set; } = true;
    /// <summary>Page transitions and the other small interface animations.</summary>
    public bool Animations { get; set; } = true;
    public bool CleanupOldVersions { get; set; } = true;
    /// <summary>Windows: while a game runs, fetch a newer Roblox version's packages so the next launch is quick (see Prefetch).</summary>
    public bool PrefetchUpdates { get; set; } = true;
    public bool ConfirmLaunches { get; set; }
    public bool AutoUpdate { get; set; } = true;
    /// <summary>The interface's language; System follows Windows, or the desktop on Linux.</summary>
    [JsonConverter(typeof(KnownOrDefault<AppLanguage>))]
    public AppLanguage Language { get; set; } = AppLanguage.System;
    /// <summary>Windows: show the game being played on the Discord profile.</summary>
    public bool DiscordRichPresence { get; set; } = true;
    /// <summary>Windows: let Discord friends join the same public server from that status.</summary>
    public bool DiscordJoinButton { get; set; }
    /// <summary>Windows: say roughly where the server is after joining a game.</summary>
    public bool ShowServerLocation { get; set; } = true;
    /// <summary>Keep the games played (History.json) for the Home page and the stats.</summary>
    public bool RememberGames { get; set; } = true;
    /// <summary>Windows: let several Roblox players run at once (see MultiInstance).</summary>
    public bool MultiInstance { get; set; }
    /// <summary>Windows: minutes of continuous play before a "time for a break?" notice; 0 = never.</summary>
    public int BreakReminderMinutes { get; set; }
    /// <summary>Windows: a Roblox version-… to stay on instead of the channel's latest; null follows the channel.</summary>
    public string? PinnedVersion { get; set; }
    /// <summary>The highlight colour across the app and the launch window.</summary>
    [JsonConverter(typeof(KnownOrDefault<AccentColor>))]
    public AccentColor Accent { get; set; } = AccentColor.Mint;
    /// <summary>Up to 1.15, on by default, so what is saved says nothing. Kept for going back to those versions; see <see cref="FrameBackdrop"/>.</summary>
    [JsonConverter(typeof(KnownOrDefault<WindowBackdrop>))]
    public WindowBackdrop Backdrop { get; set; } = WindowBackdrop.Acrylic;
    /// <summary>Windows: what shows through the window's frame, where the system supports it.</summary>
    [JsonConverter(typeof(KnownOrDefault<WindowBackdrop>))]
    public WindowBackdrop FrameBackdrop { get; set; } = WindowBackdrop.Off;
    /// <summary>Windows: the launch window's look.</summary>
    [JsonConverter(typeof(KnownOrDefault<LaunchTheme>))]
    public LaunchTheme LaunchTheme { get; set; } = LaunchTheme.Bit;
    /// <summary>Windows: an .ico for the Blox Code shortcuts and windows; null keeps Bit.</summary>
    public string? CustomIcon { get; set; }
    /// <summary>Saved sets of Fast Flags, by name, to switch between with one click.</summary>
    public Dictionary<string, Dictionary<string, string>> FastFlagProfiles { get; set; } = new();
    public Dictionary<string, string> FastFlags { get; set; } = new();
    /// <summary>Windows: programs that open together with Roblox (see Integrations).</summary>
    public List<Integration> Integrations { get; set; } = new();
    /// <summary>Games kept at the front of Home, whatever was played last (newest pin first).</summary>
    public List<PinnedGame> PinnedGames { get; set; } = new();
    /// <summary>Windows: graphics for one game, by place ID: "preset:Low" or "profile:&lt;name&gt;" (see GameProfiles).</summary>
    public Dictionary<long, string> GameProfiles { get; set; } = new();
    /// <summary>Windows: the Optimize page (see Optimizer).</summary>
    public OptimizerSettings Optimizer { get; set; } = new();
}

/// <summary>
/// An enum kept as text whose unknown names read as its first value: a file written by a newer
/// version, or by hand, must not cost the user every other setting.
/// </summary>
public sealed class KnownOrDefault<T> : JsonConverter<T> where T : struct, Enum
{
    public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.String)
            return Enum.TryParse(reader.GetString(), ignoreCase: true, out T value) && Enum.IsDefined(value) ? value : default;
        reader.Skip();
        return default;
    }

    public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString());
}

/// <summary>A program that opens with Roblox.</summary>
public sealed class Integration
{
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";
    public string? Arguments { get; set; }
    public bool CloseWithRoblox { get; set; } = true;
}

/// <summary>A program Blox Code started for a launch, to close it once Roblox is closed.</summary>
public sealed class StartedIntegration
{
    public int Pid { get; set; }
    public DateTime StartedAt { get; set; }
    public string Path { get; set; } = "";
}

/// <summary>A game pinned to Home; its name and icon are kept so it stays after leaving the history.</summary>
public sealed class PinnedGame
{
    public long PlaceId { get; set; }
    public string Name { get; set; } = "";
    public string? IconUrl { get; set; }
}

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum SettingsLoss { None, Copy, Defaults }

public sealed class State
{
    public string? VersionGuid { get; set; }
    public string? Channel { get; set; }
    public Dictionary<string, string> PackageHashes { get; set; } = new();
    /// <summary>
    /// Relative paths currently overwritten by a mod: inside the version folder on Windows, inside
    /// Sober's asset_overlay on Linux.
    /// </summary>
    public List<string> ModManifest { get; set; } = new();
    public bool ForceReinstall { get; set; }
    /// <summary>Set by the upgrade step so the next menu can say "updated to vX" once.</summary>
    public string? JustUpdatedTo { get; set; }
    /// <summary>Settings.json was damaged, and what was used instead; until the person says they saw it.</summary>
    public SettingsLoss SettingsLost { get; set; }
    /// <summary>The version of the installed copy, noted by itself (see Updater.OlderInstalledCopy).</summary>
    public string? InstalledVersion { get; set; }
    /// <summary>Linux: Sober's own fflags were pulled into FastFlags once, so the first sync can't drop them.</summary>
    public bool SoberFlagsImported { get; set; }
    /// <summary>Windows: the "import from Bloxstrap/Fishstrap" banner was used or dismissed, so Home doesn't offer it again.</summary>
    public bool ImportOffered { get; set; }
    /// <summary>Windows: programs started with Roblox that close with it.</summary>
    public List<StartedIntegration> IntegrationProcesses { get; set; } = new();
    /// <summary>
    /// Windows: a fixed graphics quality was just removed, so Roblox's per-game quality cache
    /// (frm.cfg, filled at that fixed level while it was on) is cleared before the next launch.
    /// </summary>
    public bool ResetQualityCache { get; set; }
    /// <summary>Windows: the Roblox Studio version installed next to the player, and its package hashes.</summary>
    public string? StudioVersionGuid { get; set; }
    public Dictionary<string, string> StudioPackageHashes { get; set; } = new();
    // Windows: what the Optimize page changed and has to put back, saved before each change is made
    // so a crash can't lose it (see Optimizer). Empty when there is nothing to undo.
    /// <summary>The power plan switched while Roblox runs.</summary>
    public PowerPlanUndo? PowerPlan { get; set; }
    /// <summary>Running programs, Roblox included, whose priorities were changed.</summary>
    public List<TunedProcess> TunedProcesses { get; set; } = new();
    /// <summary>Per-app graphics card choices written for Roblox, by .exe path.</summary>
    public Dictionary<string, ValueUndo> GpuPreferences { get; set; } = new();
    /// <summary>The registry key for those choices didn't exist before, so it goes when they do.</summary>
    public bool CreatedGpuPreferencesKey { get; set; }
    /// <summary>Windows' power mode (the "Best performance" choice in its settings), switched on PCs without a high performance plan.</summary>
    public PowerPlanUndo? PowerMode { get; set; }
    /// <summary>The screen runs at the resolution chosen for playing. Windows itself remembers the normal one.</summary>
    public bool LowResolution { get; set; }
    /// <summary>Roblox's frame rate limit, set by "Optimize for this PC".</summary>
    public ValueUndo? FrameCap { get; set; }
    /// <summary>That limit has to go back, but Roblox was open: done at the next start.</summary>
    public bool FrameCapUndoWaits { get; set; }
    /// <summary>The last FPS measurements, the newest first.</summary>
    public List<FrameReading> FrameReadings { get; set; } = new();
    /// <summary>How the PC did during the last game.</summary>
    public SessionReport? LastSession { get; set; }
    /// <summary>Fast Flags set by "Optimize for this PC".</summary>
    public Dictionary<string, ValueUndo> OptimizedFlags { get; set; } = new();
    /// <summary>Flags left by an earlier version's graphics presets were already brought up to date.</summary>
    public bool PresetsUpgraded { get; set; }
    /// <summary>The texture quality flags Roblox removed were already taken out.</summary>
    public bool RetiredFlagsRemoved { get; set; }
}

public static class Store
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    // The bootstrapper saves state from a worker thread while the UI may save settings.
    private static readonly object Sync = new();

    public static Settings Settings { get; private set; } = new();
    public static State State { get; private set; } = new();

    /// <summary>Raised after the settings reach the disk; the Linux app pushes Fast Flags to Sober from here.</summary>
    public static event Action? SettingsSaved;

    /// <summary>Raised when they couldn't be written: what was changed is lost once the program closes, unless a later save works.</summary>
    public static event Action? SettingsNotSaved;

    public static void Load()
    {
        var savedSettings = Read<Settings>(Paths.SettingsFile, out bool damaged);
        var copy = damaged ? ReadCopy() : null;
        Settings = savedSettings ?? copy ?? new Settings();
        bool newState = !File.Exists(Paths.StateFile);
        var savedState = Read<State>(Paths.StateFile);
        State = savedState ?? new State();

        // Hand-edited or older files can carry explicit nulls; never let them reach the rest of the app.
        Settings.FastFlags = WithoutNulls(Settings.FastFlags);
        Settings.FastFlagProfiles ??= new();
        Settings.GameProfiles ??= new();
        Settings.Integrations = (Settings.Integrations ?? new()).Where(i => i is not null && !string.IsNullOrWhiteSpace(i.Path)).ToList();
        State.IntegrationProcesses = (State.IntegrationProcesses ?? new()).Where(p => p is not null).ToList();
        Settings.PinnedGames = (Settings.PinnedGames ?? new()).Where(g => g is not null && g.PlaceId > 0).GroupBy(g => g.PlaceId).Select(g => g.First()).ToList();
        foreach (var pinned in Settings.PinnedGames)
            pinned.Name ??= "";
        Settings.Optimizer ??= new();
        Clean(Settings.Optimizer);
        foreach (string profile in Settings.FastFlagProfiles.Keys.ToList())
            Settings.FastFlagProfiles[profile] = WithoutNulls(Settings.FastFlagProfiles[profile]);
        Settings.PinnedVersion = string.IsNullOrWhiteSpace(Settings.PinnedVersion) ? null : Settings.PinnedVersion.Trim();
        Settings.Channel = string.IsNullOrWhiteSpace(Settings.Channel) ? Settings.DefaultChannel : Settings.Channel.Trim();
        State.PackageHashes ??= new();
        State.ModManifest ??= new();
        Clean(State);
        lock (Sync)
        {
            _stateBase = Snapshot(State);
            _settingsOnDisk = savedSettings is null ? null : JsonSerializer.Serialize(Settings, Options);
            _settingsWritten = File.GetLastWriteTimeUtc(Paths.SettingsFile);
        }
        if (savedSettings is not null)
            KeepCopy();
        else if (damaged && (newState || savedState is not null))
        {
            Logger.Warn("Store::Load", $"Settings.json was damaged: {(copy is null ? "back to the defaults" : "its copy is in use")}");
            State.SettingsLost = copy is null ? SettingsLoss.Defaults : SettingsLoss.Copy;
            SaveSettings();
            SaveState();
        }

        // Once per person: the same flags chosen by hand later (Medium, with Medium textures) are a
        // choice, and undoing them at every start made it impossible to keep.
        if (!State.PresetsUpgraded || !State.RetiredFlagsRemoved)
        {
            bool changed = !State.PresetsUpgraded && FastFlagPresets.UpgradeBlurryPresets();
            if (!State.RetiredFlagsRemoved)
                changed |= FastFlagPresets.RemoveRetired();
            if (changed)
                SaveSettings();
            State.PresetsUpgraded = State.RetiredFlagsRemoved = true;
            foreach (string flag in FastFlagPresets.Retired)
                State.OptimizedFlags.Remove(flag);
            // A state file that couldn't be read just now isn't written over for this.
            if (newState || savedState is not null)
                SaveState();
        }
    }

    private static string SettingsCopy => Paths.SettingsFile + ".bak";

    /// <summary>The settings as they were the last time they could be read.</summary>
    private static Settings? ReadCopy()
    {
        try { return File.Exists(SettingsCopy) ? JsonSerializer.Deserialize<Settings>(SafeFile.ReadText(SettingsCopy), Options) : null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Logger.Warn("Store::ReadCopy", ex.Message);
            return null;
        }
    }

    private static void KeepCopy()
    {
        try
        {
            string now = SafeFile.ReadText(Paths.SettingsFile);
            if (!File.Exists(SettingsCopy) || SafeFile.ReadText(SettingsCopy) != now)
                SafeFile.WriteText(SettingsCopy, now);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Logger.Warn("Store::KeepCopy", ex.Message); }
    }

    private static DateTime _followed;

    /// <summary>
    /// For the process that watches the game: takes what the menu changed meanwhile and counts while
    /// playing, so it works in the game that is already open. Asked every couple of seconds.
    /// </summary>
    /// <returns>Whether anything may have changed.</returns>
    public static bool FollowSettings()
    {
        var written = File.GetLastWriteTimeUtc(Paths.SettingsFile);
        if (written == _followed)
            return false;
        // Saved by this very process (the menu the game was opened from): it has them, and its pages are using them.
        lock (Sync)
            if (written == _settingsWritten)
            {
                _followed = written;
                return true;
            }
        if (Read<Settings>(Paths.SettingsFile) is not { } fresh)
            return false;
        _followed = written;
        Clean(fresh.Optimizer ??= new());
        lock (Sync)
        {
            Settings.Optimizer = fresh.Optimizer;
            Settings.RememberGames = fresh.RememberGames;
            Settings.ShowServerLocation = fresh.ShowServerLocation;
            Settings.DiscordRichPresence = fresh.DiscordRichPresence;
            Settings.DiscordJoinButton = fresh.DiscordJoinButton;
            Settings.BreakReminderMinutes = fresh.BreakReminderMinutes;
            Settings.PrefetchUpdates = fresh.PrefetchUpdates;
        }
        return true;
    }

    private static void Clean(OptimizerSettings optimizer) =>
        optimizer.BackgroundApps = (optimizer.BackgroundApps ?? new()).Where(a => a is not null && !string.IsNullOrWhiteSpace(a.Path)).ToList();

    private static void Clean(State state)
    {
        static Dictionary<string, ValueUndo> Known(Dictionary<string, ValueUndo>? values) =>
            (values ?? new()).Where(v => v.Value is not null).ToDictionary(v => v.Key, v => v.Value);
        state.TunedProcesses = (state.TunedProcesses ?? new()).Where(p => p is not null && !string.IsNullOrEmpty(p.Name)).ToList();
        state.GpuPreferences = Known(state.GpuPreferences);
        state.OptimizedFlags = Known(state.OptimizedFlags);
        state.FrameReadings = (state.FrameReadings ?? new()).Where(r => r is not null).Take(FrameStats.Keep).ToList();
    }

    /// <summary>The state as this process last read or wrote it: what it changed since is what it saves.</summary>
    private static JsonObject? _stateBase;

    private static JsonObject Snapshot(State state) => JsonSerializer.SerializeToNode(state, Options)!.AsObject();

    /// <summary>A flag set without "Name": null entries (a hand-edited file); the code after this assumes every value is text.</summary>
    private static Dictionary<string, string> WithoutNulls(Dictionary<string, string>? flags) =>
        flags is null ? new() : flags.Where(f => f.Value is not null).ToDictionary(f => f.Key, f => f.Value);

    public static JsonObject ToJson(Settings settings) => JsonSerializer.SerializeToNode(settings, Options)!.AsObject();

    public static Settings? FromJson(JsonObject json) => json.Deserialize<Settings>(Options);

    /// <summary>Uses these settings from now on, and saves them.</summary>
    public static void ReplaceSettings(Settings settings)
    {
        if (!Write(Paths.SettingsFile, settings))
            throw new IOException("The settings file couldn't be written.");
        Load();
        SettingsSaved?.Invoke();
    }

    public static void SaveSettings()
    {
        bool saved = true;
        lock (Sync)
        {
            string json = JsonSerializer.Serialize(Settings, Options);
            // Asked for on every change of page: with nothing new there is nothing to write.
            if (json != _settingsOnDisk || File.GetLastWriteTimeUtc(Paths.SettingsFile) != _settingsWritten)
            {
                if (saved = Write(Paths.SettingsFile, json))
                    (_settingsOnDisk, _settingsWritten) = (json, File.GetLastWriteTimeUtc(Paths.SettingsFile));
            }
        }
        if (saved)
            SettingsSaved?.Invoke();
        else if (!Uninstalled)
            SettingsNotSaved?.Invoke();
    }

    /// <summary>What Settings.json says, as this process last read or wrote it, and when that was.</summary>
    private static string? _settingsOnDisk;
    private static DateTime _settingsWritten;

    /// <summary>
    /// Saves the state without undoing other Blox Code processes. The one watching Roblox lives for
    /// hours while the settings window or a new launch save their own changes (a reinstall, a new
    /// Roblox version, the import banner); writing this process's whole, older copy would put all of
    /// that back. So only what this process changed since it last read or wrote the file goes over
    /// what is on disk, and what the others saved comes back into memory.
    /// </summary>
    /// <returns>False when it couldn't be written.</returns>
    public static bool SaveState()
    {
        lock (Sync)
        {
            using var _ = CrossProcessLock("BloxCode-State");
            var mine = Snapshot(State);
            var merged = mine;
            JsonObject? disk;
            try { disk = ReadObject(Paths.StateFile); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Written without seeing it, what the others saved would be gone.
                Logger.Error("Store::SaveState", ex);
                return false;
            }
            if (_stateBase is { } baseline && disk is not null)
            {
                merged = disk;
                foreach (var (name, value) in mine)
                    if (!disk.ContainsKey(name) || !JsonNode.DeepEquals(value, baseline[name]))
                        merged[name] = value?.DeepClone();
            }
            State? fresh = null;
            if (!ReferenceEquals(merged, mine))
            {
                try { fresh = merged.Deserialize<State>(Options); }
                catch (JsonException ex)
                {
                    // Something in the file is of another kind (edited by hand, damaged): with it, no state would ever be saved again.
                    Logger.Warn("Store::SaveState", $"State.json can't be used, written anew: {ex.Message}");
                    merged = mine;
                }
            }
            if (!Write(Paths.StateFile, merged.ToJsonString(Options)))
                return false;
            _stateBase = (JsonObject)merged.DeepClone();
            if (fresh is not null)
            {
                Clean(fresh);
                foreach (var property in typeof(State).GetProperties().Where(p => p.CanRead && p.CanWrite))
                    property.SetValue(State, property.GetValue(fresh));
            }
            return true;
        }
    }

    private static JsonObject? ReadObject(string path)
    {
        try
        {
            // The same name twice is damage too; left in, it would only come out later, as another kind of error.
            return File.Exists(path) ? JsonNode.Parse(SafeFile.ReadText(path), documentOptions: new JsonDocumentOptions { AllowDuplicateProperties = false }) as JsonObject : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A named lock shared by every Blox Code process; best effort, never blocks for long.</summary>
    public static IDisposable? CrossProcessLock(string name, int seconds = 2)
    {
        try
        {
            var mutex = OpenMutex(name);
            bool owned;
            try { owned = mutex.WaitOne(TimeSpan.FromSeconds(seconds)); }
            catch (AbandonedMutexException) { owned = true; }
            return new Releaser(mutex, owned);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WaitHandleCannotBeOpenedException or PlatformNotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// A mutex this person's Blox Code processes share. On Linux a plain name counts only inside one
    /// session of the system's, and desktops give each program they open its own: Blox Code from the
    /// menu and from a link would each hold a lock of its own.
    /// </summary>
    private static Mutex OpenMutex(string name) => OperatingSystem.IsWindows()
        ? new Mutex(false, name)
        : new Mutex(false, name, new NamedWaitHandleOptions { CurrentUserOnly = true, CurrentSessionOnly = false });

    private sealed class Releaser(Mutex mutex, bool owned) : IDisposable
    {
        public void Dispose()
        {
            if (owned)
                mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }

    private static T? Read<T>(string path) where T : class => Read<T>(path, out _);

    /// <param name="damaged">It is there and makes no sense, which waiting won't change.</param>
    private static T? Read<T>(string path, out bool damaged) where T : class
    {
        damaged = false;
        if (!File.Exists(path))
            return null;
        try
        {
            var value = JsonSerializer.Deserialize<T>(SafeFile.ReadText(path), Options);
            lock (Sync)
                Unread.Remove(path);
            return value;
        }
        catch (Exception ex)
        {
            // Keep the broken file for the user instead of silently overwriting it with defaults.
            Logger.Error("Store::Read", ex);
            damaged = ex is JsonException;
            lock (Sync)
            {
                Unread.Add(path);
                KeepUnread(path);
            }
            return null;
        }
    }

    /// <summary>Files that are there and couldn't be read: a copy is kept before anything is written over them.</summary>
    private static readonly HashSet<string> Unread = new();

    private static bool KeepUnread(string path)
    {
        if (!Unread.Contains(path) || !File.Exists(path))
            return true;
        try
        {
            File.Copy(path, path + ".corrupt", overwrite: true);
            Unread.Remove(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn("Store::KeepUnread", ex.Message);
            return false;
        }
    }

    private static bool Write<T>(string path, T value) => Write(path, JsonSerializer.Serialize(value, Options));

    /// <summary>
    /// Blox Code was uninstalled and its files are gone. The window it was done from still saves as it
    /// closes, which would leave the settings behind.
    /// </summary>
    public static bool Uninstalled { get; set; }

    private static bool Write(string path, string json)
    {
        lock (Sync)
        {
            if (Uninstalled)
                return false;
            try
            {
                if (!KeepUnread(path))
                    return false;
                SafeFile.WriteText(path, json);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error("Store::Write", ex);
                return false;
            }
        }
    }
}
