using System.IO.Compression;
using System.Text.Json.Nodes;
using BloxCode.Core;
using BloxCode.Linux.Platform;
using BloxCode.Linux.Runtime;

namespace BloxCode.Linux;

/// <summary>
/// `BloxCode --self-test`: headless checks of everything that touches files, run in a throwaway
/// home folder so the real Sober and Blox Code settings are never touched. CI runs it on every
/// supported distro; on a test PC it proves the AppImage itself works there.
/// </summary>
public static class SelfTest
{
    private static int _failures;

    /// <summary>
    /// Everything this process saves goes to a temporary folder from here on. Must happen before
    /// anything reads Paths: every location is derived from these.
    /// </summary>
    public static string UseThrowawayHome()
    {
        string sandbox = Path.Combine(Path.GetTempPath(), $"bloxcode-selftest-{Environment.ProcessId}");
        Directory.CreateDirectory(sandbox);

        // The display's own login file is found through HOME when nothing else says where it is.
        if (Environment.GetEnvironmentVariable("HOME") is { Length: > 0 } home && Environment.GetEnvironmentVariable("XAUTHORITY") is null
            && File.Exists(Path.Combine(home, ".Xauthority")))
            Environment.SetEnvironmentVariable("XAUTHORITY", Path.Combine(home, ".Xauthority"));

        Environment.SetEnvironmentVariable("HOME", sandbox);
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", null);
        Environment.SetEnvironmentVariable("BLOXCODE_LAYOUT", "xdg");
        foreach (string variable in new[] { "XDG_DATA_HOME", "XDG_STATE_HOME", "XDG_CACHE_HOME", "APPIMAGE", "APPDIR", "APPIMAGE_EXTRACT_AND_RUN" })
            Environment.SetEnvironmentVariable(variable, null);
        return sandbox;
    }

    public static int Run()
    {
        string sandbox = UseThrowawayHome();
        string configHome = Path.Combine(sandbox, "custom-config");
        Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", OperatingSystem.IsWindows() ? null : configHome);

        Console.WriteLine($"Blox Code {Updater.Current} self-test ({Distro.Current.Name}, {Environment.OSVersion})");
        try
        {
            Check("paths follow XDG inside HOME", () =>
            {
                Expect(Paths.IsXdg, "XDG layout");
                Expect(Paths.Base.StartsWith(sandbox), $"data dir {Paths.Base}");
                Expect(Paths.Application == Path.Combine(sandbox, ".local", "bin", "bloxcode"), $"app {Paths.Application}");
                if (!OperatingSystem.IsWindows())
                    Expect(Paths.Config == Path.Combine(configHome, "bloxcode"), $"XDG_CONFIG_HOME honoured ({Paths.Config})");
                Expect(Sober.ConfigFile.StartsWith(sandbox), "Sober config inside HOME");
                Paths.EnsureCreated();
                Logger.Initialize();
                Expect(Logger.FilePath is not null && File.Exists(Logger.FilePath), "log file");
            });

            Check("settings round trip", () =>
            {
                Store.Load();
                Store.Settings.FastFlags["FFlagSelfTest"] = "True";
                Store.SaveSettings();
                Store.Load();
                Expect(Store.Settings.FastFlags.GetValueOrDefault("FFlagSelfTest") == "True", "flag survived");
                Store.Settings.FastFlags.Clear();
                Store.SaveSettings();
            });

            Check("language: the desktop's, unless one was chosen", () =>
            {
                static bool Pt(string? language, string? all, string? lang) =>
                    SystemLanguage.IsPortuguese(v => v switch { "LANGUAGE" => language, "LC_ALL" => all, "LANG" => lang, _ => null });
                Expect(Pt(null, null, "pt_BR.UTF-8") && Pt("pt_BR:pt:en", null, "en_US.UTF-8") && Pt("", "", "pt_PT"), "Portuguese desktops");
                Expect(!Pt(null, null, "en_US.UTF-8") && !Pt("en:pt", null, "pt_BR.UTF-8") && !Pt(null, "C", "pt_BR.UTF-8") && !Pt("pt_BR", null, "C.UTF-8") && !Pt(null, null, null), "the others");
                SystemLanguage.Use(AppLanguage.Portuguese);
                Expect(L.T("Settings") == "Configurações", "translated");
                Expect($"{1234.5:N1} {new DateTime(2026, 12, 3):d MMM}" == "1.234,5 3 dez", "numbers and dates");
                SystemLanguage.Use(AppLanguage.English);
                Expect(L.T("Settings") == "Settings" && $"{1.5}" == "1.5", "back to English");
            });

            Check("interface style: the manual by default, and the choice is kept", () =>
            {
                Expect(new Settings().Style == AppStyle.Manual, "Manual de montar is the default");
                Store.Settings.Style = AppStyle.Fase;
                Store.Settings.Accent = AccentColor.Sky;
                Store.SaveSettings();
                Store.Load();
                Expect(Store.Settings.Style == AppStyle.Fase, "Fase do Bit survived");
                Expect(Store.Settings.Accent == AccentColor.Sky, "button colour survived");
                Store.Settings.Style = AppStyle.Virada;
                Store.SaveSettings();
                Store.Load();
                Expect(Store.Settings.Style == AppStyle.Virada, "Virada do Ano survived");
                Store.Settings.Style = AppStyle.Manual;
                Store.Settings.Accent = AccentColor.Mint;
                Store.SaveSettings();
            });

            Check("graphics presets use only allow-listed flags and read back", () =>
            {
                Store.Settings.FastFlags.Clear();
                Expect(FastFlagPresets.PresetFlags.All(FastFlagPresets.IsAllowlisted), "every preset flag is allow-listed");
                Expect(FastFlagPresets.CurrentGraphicsPreset == GraphicsPreset.Auto, "no flags is Auto");
                foreach (var preset in Enum.GetValues<GraphicsPreset>())
                {
                    FastFlagPresets.ApplyGraphicsPreset(preset);
                    Expect(FastFlagPresets.CurrentGraphicsPreset == preset, $"{preset} reads back");
                    Expect(Store.Settings.FastFlags.Keys.All(FastFlagPresets.IsAllowlisted), $"{preset} writes allow-listed flags");
                }
                FastFlagPresets.MsaaSamples = "2";
                Expect(FastFlagPresets.CurrentGraphicsPreset is null, "a hand-changed flag is Custom");
                FastFlagPresets.ApplyGraphicsPreset(GraphicsPreset.Auto);
                FastFlagPresets.MsaaSamples = null;
                Expect(Store.Settings.FastFlags.Count == 0, "Auto clears everything");

                FastFlagPresets.Renderer = RenderingMode.Vulkan;
                Expect(FastFlagPresets.Renderer == RenderingMode.Vulkan && Store.Settings.FastFlags.Count == 1, "one renderer at a time");
                FastFlagPresets.Renderer = RenderingMode.OpenGL;
                Expect(FastFlagPresets.Get("FFlagDebugGraphicsPreferOpenGL") == "True" && FastFlagPresets.Get("FFlagDebugGraphicsPreferVulkan") is null, "switching clears the old one");
                FastFlagPresets.Renderer = RenderingMode.Default;
                Expect(Store.Settings.FastFlags.Count == 0, "Default clears it");

                // 1.2.0's blurry Lowest (quality 1) is moved to the sharp one.
                FastFlagPresets.ApplyGraphicsPreset(GraphicsPreset.Lowest);
                FastFlagPresets.Set(FastFlagPresets.QualityLevel, "1");

                Expect(FastFlagPresets.UpgradeBlurryPresets() && FastFlagPresets.CurrentGraphicsPreset == GraphicsPreset.Lowest, "old Lowest upgraded");
                Expect(!FastFlagPresets.UpgradeBlurryPresets(), "upgrade runs once");
                // The Medium that forced textures is today's Medium once the flags Roblox dropped are gone.
                FastFlagPresets.ApplyGraphicsPreset(GraphicsPreset.Medium);
                foreach (string flag in FastFlagPresets.Retired)
                    FastFlagPresets.Set(flag, "2");
                Expect(FastFlagPresets.RemoveRetired() && !FastFlagPresets.RemoveRetired() && FastFlagPresets.CurrentGraphicsPreset == GraphicsPreset.Medium
                       && !Store.Settings.FastFlags.Keys.Any(FastFlagPresets.Retired.Contains), "retired flags removed");
                FastFlagPresets.ApplyGraphicsPreset(GraphicsPreset.Auto);

                // Suggestions from the graphics card.
                Expect(GraphicsAdvisor.Recommend(new GpuInfo("Intel(R) HD Graphics 5500", GpuVendor.Intel, null)) == GraphicsPreset.Lowest, "old Intel HD -> Lowest");
                Expect(GraphicsAdvisor.Recommend(new GpuInfo("Intel(R) Iris(R) Xe Graphics", GpuVendor.Intel, 128L << 20)) == GraphicsPreset.Low, "Iris Xe -> Low");
                Expect(GraphicsAdvisor.Recommend(new GpuInfo("Intel(R) Arc(TM) A750 Graphics", GpuVendor.Intel, 8L << 30)) == GraphicsPreset.High, "Arc A750 -> High");
                Expect(GraphicsAdvisor.Recommend(new GpuInfo("AMD Radeon(TM) Graphics", GpuVendor.Amd, 512L << 20)) == GraphicsPreset.Low, "AMD APU -> Low");
                Expect(GraphicsAdvisor.Recommend(new GpuInfo("NVIDIA GeForce GTX 1050", GpuVendor.Nvidia, 2L << 30)) == GraphicsPreset.Medium, "2 GB card -> Medium");
                Expect(GraphicsAdvisor.Recommend(new GpuInfo("AMD Radeon RX 6600", GpuVendor.Amd, 8L << 30)) == GraphicsPreset.High, "8 GB card -> High");
            });

            Check("graphics cards on Linux: an AMD card isn't taken for a built-in chip", () =>
            {
                string drm = Path.Combine(sandbox, "drm");
                GpuInfo Card(string vendor, long? vram)
                {
                    string device = Path.Combine(drm, "card1", "device");
                    Directory.CreateDirectory(device);
                    File.WriteAllText(Path.Combine(device, "vendor"), vendor + "\n");
                    if (vram is { } bytes)
                        File.WriteAllText(Path.Combine(device, "mem_info_vram_total"), bytes + "\n");
                    var found = GraphicsAdvisor.FromSysfs(drm).Single();
                    Directory.Delete(drm, recursive: true);
                    return found;
                }
                foreach (var language in new[] { AppLanguage.Portuguese, AppLanguage.English })
                {
                    SystemLanguage.Use(language);
                    var card = Card("0x1002", 8L << 30);
                    Expect(!card.IsIntegrated && GraphicsAdvisor.Recommend(card) == GraphicsPreset.High, $"8 GB AMD card -> High ({language}, {GraphicsAdvisor.Recommend(card)})");
                    var chip = Card("0x1002", 512L << 20);
                    Expect(chip.IsIntegrated && GraphicsAdvisor.Recommend(chip) == GraphicsPreset.Low, $"AMD built-in chip -> Low ({language})");
                    Expect(GraphicsAdvisor.Recommend(Card("0x1002", 2L << 30)) == GraphicsPreset.Medium, $"2 GB AMD card -> Medium ({language})");
                    Expect(Card("0x1002", null).IsIntegrated, $"not known: the careful answer ({language})");
                    Expect(Card("0x8086", null).IsIntegrated, $"Intel ({language})");
                }
            });

            Check("break reminder: the hours the PC slept with a game open aren't play", () =>
            {
                var reminder = new BreakReminder(TimeSpan.FromHours(1));
                var now = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);
                int said = 0;
                void Play(TimeSpan length)
                {
                    for (var end = now + length; now < end; now += TimeSpan.FromSeconds(2))
                        if (reminder.Tick(playing: true, now, out _))
                            said++;
                }
                Play(TimeSpan.FromMinutes(20));
                now += TimeSpan.FromHours(9);
                Play(TimeSpan.FromMinutes(1));
                Expect(said == 0, $"{said} reminders right after waking up");
                Play(TimeSpan.FromMinutes(60));
                Expect(said == 1, $"{said} reminders after an hour awake");
            });

            Check("the lock between two Blox Codes can be taken, and only by one", () =>
            {
                using (var mine = Store.CrossProcessLock("BloxCode-SelfTest"))
                {
                    Expect(mine is not null, "taken");
                    bool waited = false;
                    var other = new Thread(() =>
                    {
                        var clock = System.Diagnostics.Stopwatch.StartNew();
                        using var second = Store.CrossProcessLock("BloxCode-SelfTest", seconds: 1);
                        waited = clock.ElapsedMilliseconds > 800;
                    });
                    other.Start();
                    other.Join();
                    Expect(waited, "the second one waits");
                }
            });

            Check("a state file with a value of the wrong kind doesn't stop saving for good", () =>
            {
                File.WriteAllText(Paths.StateFile, "{ \"ModManifest\": \"oops\", \"FromTheFuture\": 1 }");
                Store.State.SoberFlagsImported = true;
                Expect(!Throws(() => Store.SaveState()) && Store.SaveState(), "saves");
                Store.Load();
                Expect(Store.State.SoberFlagsImported && Store.State.ModManifest.Count == 0, "and reads back");
                Store.State.SoberFlagsImported = false;
                Store.SaveState();
            });

            Check("read-only files among the mods don't stop a preset or a restored backup", () =>
            {
                string mods = Path.Combine(Paths.Cache, "read-only-test");
                const string rel = "content/sounds/action_jump.mp3";
                string jump = Path.Combine(mods, "content", "sounds", "action_jump.mp3");
                var sounds = ModPresets.OldCharacterSounds;
                void Own(string text)
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(jump)!);
                    SafeFile.AllowChanges(jump);
                    File.WriteAllText(jump, text);
                    new FileInfo(jump).IsReadOnly = true;
                }
                Own("first");
                ModPresets.Set(sounds, true, mods);
                Own("second");   // Swapped in while the preset had the first one set aside.
                ModPresets.Set(sounds, true, mods);
                Expect(ModPresets.OwnerOf(rel, mods) == sounds, "on over a read-only file, twice");
                ModPresets.Set(sounds, false, mods);
                Expect(File.ReadAllText(jump) == "second", "the user's own file came back");
                SafeFile.DeleteFolder(mods);

                string mod = Path.Combine(Paths.Modifications, "content", "sounds", "ouch.ogg"), zip = Path.Combine(sandbox, "backup.zip");
                Directory.CreateDirectory(Path.GetDirectoryName(mod)!);
                File.WriteAllText(mod, "saved");
                Backup.WriteAsync(zip).GetAwaiter().GetResult();
                File.WriteAllText(mod, "later");
                new FileInfo(mod).IsReadOnly = true;
                Backup.RestoreAsync(zip).GetAwaiter().GetResult();
                Expect(File.ReadAllText(mod) == "saved", "restored over a read-only file");
                SafeFile.DeleteFolder(Path.Combine(Paths.Modifications, "content"));
            });

            Check("damaged settings come back from their copy, and what the menu changes counts in the open game", () =>
            {
                Store.Settings.BreakReminderMinutes = 45;
                Store.SaveSettings();
                Store.Load();
                File.WriteAllText(Paths.SettingsFile, "{ \"Pinned");
                Store.Load();
                Expect(Store.Settings.BreakReminderMinutes == 45 && Store.State.SettingsLost == SettingsLoss.Copy, "from the copy, and noted: " + Store.State.SettingsLost);
                Store.State.SettingsLost = SettingsLoss.None;
                Store.Settings.BreakReminderMinutes = 0;
                Store.SaveSettings();
                Store.SaveState();
                Store.FollowSettings();
                bool before = Store.Settings.ShowServerLocation;
                File.WriteAllText(Paths.SettingsFile, File.ReadAllText(Paths.SettingsFile).Replace($"\"ShowServerLocation\": {(before ? "true" : "false")}", $"\"ShowServerLocation\": {(before ? "false" : "true")}"));
                File.SetLastWriteTimeUtc(Paths.SettingsFile, DateTime.UtcNow.AddSeconds(5));
                Expect(Store.FollowSettings() && Store.Settings.ShowServerLocation != before, "seen at once");
                Store.Settings.ShowServerLocation = before;
                Store.SaveSettings();
            });

            Check("pinned games come first on Home, once each, and stay within what fits", () =>
            {
                var now = DateTime.UtcNow;
                var played = Enumerable.Range(1, 10).Select(i => new PlayedGame { PlaceId = i, Name = "Game " + i, JoinedAt = now.AddHours(-i), LeftAt = now.AddHours(-i).AddMinutes(5) }).ToList();
                var pins = new[] { new PinnedGame { PlaceId = 9, Name = "Game 9" }, new PinnedGame { PlaceId = 77, Name = "Never played" } };
                var shown = UI.Pages.HomePage.GamesToShow(pins, played);
                Expect(shown.Select(g => g.Info.PlaceId).SequenceEqual(new long[] { 9, 77, 1, 2, 3, 4, 5, 6 }), "order: " + string.Join(",", shown.Select(g => g.Info.PlaceId)));
                Expect(shown[0].Pinned && shown[1].Pinned && !shown[2].Pinned, "which are pinned");
                Expect(shown[0].Info.JoinedAt != default && shown[1].When == L.T("pinned"), "a pinned game keeps when it was played");
                var many = Enumerable.Range(100, 12).Select(i => new PinnedGame { PlaceId = i, Name = "P" + i });
                var all = UI.Pages.HomePage.GamesToShow(many, played);
                Expect(all.Count(g => g.Pinned) == 12 && all.Count == 16, "twelve pinned games are all there, with the last four played after them");
            });

            Check("another launcher's settings that aren't settings don't stop the import", () =>
            {
                string other = Path.Combine(sandbox, "Fishstrap");
                Directory.CreateDirectory(other);
                File.WriteAllText(Path.Combine(other, "Settings.json"), "[]");
                Expect(!Throws(() => LauncherImport.Import(new ImportSource("Fishstrap", other, 0, 0, true))), "imports the rest");
            });

            Check("pick-a-file mods and the custom font", () =>
            {
                string mods = Path.Combine(Paths.Cache, "catalog-test");
                string picked = Path.Combine(Paths.Cache, "picked.ogg");
                Directory.CreateDirectory(Paths.Cache);
                File.WriteAllText(picked, "oof");
                var death = ModCatalog.Slots.Single(s => s.Id == "death");
                var cursor = ModCatalog.Slots.Single(s => s.Id == "cursor");
                var font = ModCatalog.Slots.Single(s => s.Kind == ModKind.Font);

                ModCatalog.Apply(death, picked, mods);
                Expect(ModCatalog.CurrentFile(death, mods) is { } f && File.ReadAllText(f) == "oof", "sound copied into place");
                Expect(ModSync.ListMods(mods).SequenceEqual(new[] { "content/sounds/ouch.ogg" }), "lands at Roblox's path");
                bool refused = false;
                try { ModCatalog.Apply(cursor, picked, mods); } catch (InvalidOperationException) { refused = true; }
                Expect(refused, "wrong file type refused");

                string png = Path.Combine(Paths.Cache, "cursor.png");
                File.WriteAllBytes(png, new byte[] { 0x89, 0x50, 0x4E, 0x47 });
                ModCatalog.Apply(cursor, png, mods);
                Expect(cursor.Targets.All(t => File.Exists(Path.Combine(mods, t))), "cursor fills both arrow files");

                string ttf = Path.Combine(Paths.Cache, "font.ttf");
                File.WriteAllText(ttf, "font");
                ModCatalog.Apply(font, ttf, mods);
                var families = new[] { ("Arimo.json", "{\"name\":\"Arimo\",\"faces\":[{\"name\":\"Regular\",\"assetId\":\"rbxasset://fonts/Arimo-Regular.ttf\"},{\"name\":\"Bold\",\"assetId\":\"rbxassetid://1\"}]}"), ("../evil.json", "{}") };
                Expect(ModCatalog.RebuildFontFamilies(families, mods) == 1, "families rewritten, unsafe names skipped");
                string arimo = File.ReadAllText(Path.Combine(mods, "content", "fonts", "families", "Arimo.json"));
                Expect(arimo.Split("rbxasset://fonts/CustomFont.ttf").Length == 3, "every face points at the custom font");

                ModCatalog.Reset(font, mods);
                Expect(!Directory.Exists(Path.Combine(mods, "content", "fonts")), "font reset removes the font and its families");
                ModCatalog.Reset(death, mods);
                ModCatalog.Reset(cursor, mods);
                Expect(!Directory.EnumerateFileSystemEntries(mods).Any(), "resets leave nothing behind");
            });

            Check("Bloxstrap-style mod presets", () =>
            {
                string mods = Path.Combine(Paths.Cache, "preset-test");
                Directory.CreateDirectory(mods);
                var sounds = ModPresets.OldCharacterSounds;
                Expect(sounds.Files.Values.All(r => ModPresets.Resource(r).Length > 0), "built-in files are in the build");
                Expect(!ModPresets.IsOn(sounds, mods), "off by default");

                ModPresets.Set(sounds, true, mods);
                Expect(ModPresets.IsOn(sounds, mods), "on once written");
                Expect(ModPresets.OwnerOf("content/sounds/action_jump.mp3", mods) == sounds, "files know their preset");

                // A file the user swapped in afterwards survives turning the preset off.
                string jump = Path.Combine(mods, "content", "sounds", "action_jump.mp3");
                File.WriteAllText(jump, "mine");
                Expect(!ModPresets.IsOn(sounds, mods) && ModPresets.OwnerOf("content/sounds/action_jump.mp3", mods) is null, "a changed file breaks the match");
                ModPresets.Set(sounds, false, mods);
                Expect(File.ReadAllText(jump) == "mine" && ModSync.ListMods(mods).SequenceEqual(new[] { "content/sounds/action_jump.mp3" }), "off removes only the preset's own files");
                File.Delete(jump);

                ModPresets.SetCursor(CursorStyle.From2006, mods);
                Expect(ModPresets.CurrentCursor(mods) == CursorStyle.From2006, "2006 cursor reads back");
                ModPresets.SetCursor(CursorStyle.From2013, mods);
                Expect(ModPresets.CurrentCursor(mods) == CursorStyle.From2013 && ModSync.ListMods(mods).Count == 2, "switching replaces the arrows");
                ModPresets.SetCursor(CursorStyle.Default, mods);
                Expect(ModPresets.CurrentCursor(mods) == CursorStyle.Default, "Default removes them");

                Expect(ModPresets.CurrentEmoji(mods) == EmojiStyle.Default, "no emoji font is Default");
                string emoji = Path.Combine(mods, "content", "fonts", "TwemojiMozilla.ttf");
                Directory.CreateDirectory(Path.GetDirectoryName(emoji)!);
                File.WriteAllText(emoji, "someone else's font");
                Expect(ModPresets.CurrentEmoji(mods) is null, "an unknown emoji font is the user's own");
                ModPresets.SetEmojiAsync(EmojiStyle.Default, new HttpClient(), CancellationToken.None, mods).GetAwaiter().GetResult();
                Expect(File.Exists(emoji), "Default leaves the user's own emoji font alone");
                Directory.Delete(Path.Combine(mods, "content"), recursive: true);

                Expect(!Directory.EnumerateFileSystemEntries(mods).Any(), "nothing left behind");
                Expect(ModPresets.Toggles.Contains(ModPresets.OldAvatarBackground) == OperatingSystem.IsWindows(), "avatar background is Windows-only");
            });

            Check("flag values become JSON types", () =>
            {
                Expect(SoberConfig.ToJson("FFlagX", "True").GetValueKind() == System.Text.Json.JsonValueKind.True, "bool");
                Expect(SoberConfig.ToJson("DFIntX", "144").ToJsonString() == "144", "int");
                Expect(SoberConfig.ToJson("FStringX", "true").ToJsonString() == "\"true\"", "string stays string");
                Expect(SoberConfig.ToJson("FFlagX_PlaceFilter", "True;1818").ToJsonString() == "\"True;1818\"", "filter stays string");
                Expect(SoberConfig.ToJson("FIntX", "abc").ToJsonString() == "\"abc\"", "bad int stays string");
                Expect(SoberConfig.FromJson("DFIntX", JsonValue.Create(60)) == "60", "number back to text");
                Expect(SoberConfig.FromJson("FFlagX", JsonValue.Create(false)) == "False", "bool back to text");
            });

            Check("Sober config: merge, import once, keep unknown keys, back up", () =>
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Sober.ConfigFile)!);
                File.WriteAllText(Sober.ConfigFile, """
                    {
                      // Sober writes plain JSON; comments and trailing commas must not break us
                      "use_opengl": false,
                      "some_future_key": { "nested": [1, 2] },
                      "fflags": { "DFIntTaskSchedulerTargetFps": 144, "FFlagMine": true, },
                    }
                    """);
                Store.State.SoberFlagsImported = false;
                Store.Settings.FastFlags = new() { ["FIntDebugForceMSAASamples"] = "4" };

                Expect(SoberConfig.ApplyFastFlags(), "first apply writes");
                var root = SoberConfig.Load();
                var fflags = root["fflags"]!.AsObject();
                Expect(fflags["DFIntTaskSchedulerTargetFps"]!.ToJsonString() == "144", "Sober's flag imported and kept as a number");
                Expect(fflags["FFlagMine"]!.GetValueKind() == System.Text.Json.JsonValueKind.True, "Sober's bool kept");
                Expect(fflags["FIntDebugForceMSAASamples"]!.ToJsonString() == "4", "Blox Code's flag written as a number");
                Expect(root["some_future_key"]?["nested"]?.AsArray().Count == 2, "unknown key preserved");
                Expect(Store.Settings.FastFlags.ContainsKey("FFlagMine"), "imported into settings");
                Expect(File.Exists(SoberConfig.BackupFile), "original backed up");
                Expect(!SoberConfig.ApplyFastFlags(), "second apply is a no-op");

                Store.Settings.FastFlags.Remove("FFlagMine");
                SoberConfig.ApplyFastFlags();
                Expect(SoberConfig.Load()["fflags"]!.AsObject().ContainsKey("FFlagMine") == false, "deleted flag leaves Sober (no re-import)");
            });

            Check("pasted flags: the same one twice is fine, in a whole Sober config too", () =>
            {
                var flags = UI.Pages.AddFlagDialog.Parse("{ \"DFIntA\": 1, \"DFIntA\": 2, \"FFlagB\": true }");
                Expect(flags.Count == 2 && flags["DFIntA"] == "2", "last one wins");
                Expect(UI.Pages.AddFlagDialog.Parse("{ \"use_opengl\": false, \"fflags\": { \"DFIntA\": 1, \"DFIntA\": 3 } }") is { Count: 1 } inside && inside["DFIntA"] == "3", "inside fflags");
                Expect(UI.Pages.AddFlagDialog.Parse("\"FFlagB\": true,")["FFlagB"] == "True", "loose lines");
            });

            Check("Sober config: a key written twice counts once, the last one", () =>
            {
                string twice = Path.Combine(Paths.Base, "twice.json");
                Directory.CreateDirectory(Paths.Base);
                File.WriteAllText(twice, "{ \"use_opengl\": false, \"use_opengl\": true }");
                Expect(SoberConfig.GetBool(SoberConfig.Load(twice), "use_opengl", false), "the last value");
                File.Delete(twice);
            });

            Check("Sober config: invalid JSON is reported and left alone", () =>
            {
                File.WriteAllText(Sober.ConfigFile, "{ \"fflags\": { oops ");
                bool threw = false;
                try { SoberConfig.ApplyFastFlags(); }
                catch (SoberConfigException) { threw = true; }
                Expect(threw, "SoberConfigException");
                Expect(File.ReadAllText(Sober.ConfigFile) == "{ \"fflags\": { oops ", "file untouched");
                SoberConfig.Reset();
                Expect(!File.Exists(Sober.ConfigFile), "reset deletes it");
                Expect(SoberConfig.ApplyFastFlags(), "writes defaults again");
                Expect(SoberConfig.GetString(SoberConfig.Load(), "graphics_optimization_mode", "") == "balanced", "defaults present");
            });

            Check("the diagnostics zip hides the login ticket of a link in Sober's log", () =>
            {
                string log = Path.Combine(Paths.Base, "ticket-sober.log"), zipped = Path.Combine(Paths.Base, "ticket.zip");
                Directory.CreateDirectory(Paths.Base);
                File.WriteAllText(log, "first line\nopening roblox-player:1+launchmode:play+gameinfo:SECRET123+launchtime:1\nopened /home/maria/x, Joined place 920587237\nlast line\n");
                using (var zip = System.IO.Compression.ZipFile.Open(zipped, System.IO.Compression.ZipArchiveMode.Create))
                    Diagnostics.AddFile(zip, log, "sober.log");
                using (var zip = System.IO.Compression.ZipFile.OpenRead(zipped))
                using (var reader = new StreamReader(zip.GetEntry("sober.log")!.Open()))
                {
                    string text = reader.ReadToEnd();
                    Expect(!text.Contains("SECRET123") && !text.Contains("maria") && !text.Contains("920587237") && text.Contains("first line") && text.Contains("last line"), text);
                }
                File.Delete(log);
                File.Delete(zipped);
            });

            Check("mods sync into the overlay and restore the user's own files", () =>
            {
                string rel = "content/textures/Cursors/KeyboardMouse/ArrowCursor.png";
                string mod = Path.Combine(Paths.Modifications, "content", "textures", "Cursors", "KeyboardMouse", "ArrowCursor.png");
                string overlay = Path.Combine(Sober.OverlayDir, "content", "textures", "Cursors", "KeyboardMouse", "ArrowCursor.png");
                string userOwn = Path.Combine(Sober.OverlayDir, "content", "sounds", "ouch.ogg");
                Directory.CreateDirectory(Path.GetDirectoryName(mod)!);
                Directory.CreateDirectory(Path.GetDirectoryName(overlay)!);
                Directory.CreateDirectory(Path.GetDirectoryName(userOwn)!);
                File.WriteAllText(mod, "mine");
                File.WriteAllText(overlay, "user's hand-placed cursor");
                File.WriteAllText(userOwn, "unrelated user file");
                File.WriteAllText(Path.Combine(Paths.Modifications, "README.txt"), "notes");
                Store.State.ModManifest.Clear();

                var first = ModSync.Sync();
                Expect(first.Applied == 1 && first.Failed.Count == 0, $"applied {first.Applied}");
                Expect(File.ReadAllText(overlay) == "mine", "mod in overlay");
                Expect(Store.State.ModManifest.SequenceEqual(new[] { rel }), "manifest tracks it");
                Expect(!File.Exists(Path.Combine(Sober.OverlayDir, "README.txt")), "README not copied");
                Expect(ModSync.Sync().Applied == 0, "unchanged mod isn't copied again");

                // State.json lost: the mod in the overlay is still ours, not a file of the user's.
                string kept = File.ReadAllText(Path.Combine(ModSync.BackupDir, "content", "textures", "Cursors", "KeyboardMouse", "ArrowCursor.png"));
                Store.State.ModManifest.Clear();
                File.Delete(Path.Combine(ModSync.BackupDir, "content", "textures", "Cursors", "KeyboardMouse", "ArrowCursor.png"));
                ModSync.Sync();
                Expect(!File.Exists(Path.Combine(ModSync.BackupDir, "content", "textures", "Cursors", "KeyboardMouse", "ArrowCursor.png")), "our own mod isn't set aside as the user's");
                File.WriteAllText(Path.Combine(ModSync.BackupDir, "content", "textures", "Cursors", "KeyboardMouse", "ArrowCursor.png"), kept);

                File.Delete(mod);
                var second = ModSync.Sync();
                Expect(second.Removed == 1, "removed");
                Expect(File.ReadAllText(overlay) == "user's hand-placed cursor", "user's file restored");
                Expect(File.ReadAllText(userOwn) == "unrelated user file", "other overlay files untouched");
                Expect(Store.State.ModManifest.Count == 0, "manifest empty");

                Expect(!ModSync.IsSafe("../evil") && !ModSync.IsSafe("/etc/passwd") && !ModSync.IsSafe("a//b") && ModSync.IsSafe("a/b.png"), "path safety");
            });

            Check("a mod that couldn't be copied doesn't lose the user's own file", () =>
            {
                string mods = Path.Combine(sandbox, "m"), overlay = Path.Combine(sandbox, "o"), kept = Path.Combine(sandbox, "k");
                foreach (string dir in new[] { mods, overlay })
                    Directory.CreateDirectory(Path.Combine(dir, "content"));
                string mod = Path.Combine(mods, "content", "a.png"), target = Path.Combine(overlay, "content", "a.png");
                File.WriteAllText(mod, "mod");
                File.WriteAllText(target, "the user's");
                // The copy fails: a folder is where it is prepared.
                string inTheWay = Path.Combine(overlay, "content", "a.png.bloxcode-tmp");
                Directory.CreateDirectory(inTheWay);
                Store.State.ModManifest.Clear();
                Expect(ModSync.Sync(mods, overlay, kept).Failed.Count == 1, "the copy failed");
                Directory.Delete(inTheWay);
                File.Delete(mod);
                ModSync.Sync(mods, overlay, kept);
                Expect(File.Exists(target) && File.ReadAllText(target) == "the user's", "their file is back");
                Expect(Store.State.ModManifest.Count == 0, "nothing left to undo");
                File.WriteAllText(Path.Combine(mods, "content", "b.png.bloxcode-tmp"), "half a copy");
                Expect(ModSync.ListMods(mods).Count == 0, "a copy cut short isn't a mod");
            });

            Check("a mod another Blox Code applied meanwhile isn't taken for the user's own file", () =>
            {
                string mods = Path.Combine(sandbox, "m2"), overlay = Path.Combine(sandbox, "o2"), kept = Path.Combine(sandbox, "k2");
                Directory.CreateDirectory(mods);
                string mod = Path.Combine(mods, "a.png"), target = Path.Combine(overlay, "a.png");
                Store.Load();
                Store.State.ModManifest.Clear();
                Store.SaveState();   // This is the menu, open and knowing of no mods.

                // A link opened from the browser meanwhile: another Blox Code applies the mod and notes it down.
                File.WriteAllText(mod, "first version");
                Directory.CreateDirectory(overlay);
                File.Copy(mod, target);
                File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(mod));
                var other = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Paths.StateFile))!.AsObject();
                other["ModManifest"] = new JsonArray("a.png");
                File.WriteAllText(Paths.StateFile, other.ToJsonString());

                // Back in the menu, the person changes the mod, and later takes it off.
                File.WriteAllText(mod, "the second version");
                ModSync.Sync(mods, overlay, kept);
                File.Delete(mod);
                ModSync.Sync(mods, overlay, kept);
                string? left = File.Exists(target) ? File.ReadAllText(target) : null;
                Store.State.ModManifest.Clear();
                Store.SaveState();
                Expect(left is null, $"the removed mod is still in Sober: '{left}'");
            });

            Check("Cancel once Sober is already starting doesn't leave its game unwatched", () =>
            {
                string link = "roblox://experiences/start?placeId=42";
                // Anything that goes on running, like Sober does, and answers `flatpak info`.
                bool windows = OperatingSystem.IsWindows();
                string fake = Path.Combine(sandbox, windows ? "flatpak.cmd" : "flatpak.sh"), up = Path.Combine(sandbox, "sober-is-up");
                File.WriteAllText(fake, windows
                    ? $"@if \"%1\"==\"info\" (echo Version: 1.0& exit /b 0)\r\n@echo up> \"{up}\"\r\n@ping -n 6 127.0.0.1 > nul\r\n"
                    : "[ \"$1\" = info ] && { echo Version: 1.0; exit 0; }\necho up > '" + up + "'\nsleep 5\n");
                Environment.SetEnvironmentVariable("BLOXCODE_FLATPAK", windows ? fake : "sh|" + fake);
                try
                {
                    using var cancel = new CancellationTokenSource();
                    var launcher = new SoberLauncher(LaunchSettings.Parse(new[] { link }), new Progress<BootstrapProgress>());
                    var launching = launcher.RunAsync(cancel.Token);
                    for (int i = 0; i < 100 && !File.Exists(up); i++)
                        Thread.Sleep(50);
                    Expect(File.Exists(up), "the stand-in for Sober didn't start");
                    cancel.Cancel();
                    bool gaveUp = false;
                    try { launching.GetAwaiter().GetResult(); } catch (OperationCanceledException) { gaveUp = true; }
                    Expect(!gaveUp, $"Sober was started at {launcher.LaunchedAt:HH:mm:ss} and is open, but the launch ends as cancelled: nobody watches the game");
                }
                finally { Environment.SetEnvironmentVariable("BLOXCODE_FLATPAK", null); }
            });

            Check("what is shown with a Copy button for the terminal is a command", () =>
            {
                foreach (string os in new[] { "ID=fedora\n", "ID=\"opensuse-tumbleweed\"\nID_LIKE=\"opensuse suse\"\n", "ID=nobara\nID_LIKE=\"rhel centos fedora\"\n" })
                    Expect(Distro.Load(os).InstallFlatpakCommand?.StartsWith("sudo ") == true, $"{os.Split('\n')[0]}: '{Distro.Load(os).InstallFlatpakCommand}'");
                Expect(Distro.Load("ID=void\n").InstallFlatpakCommand is null, "a command for a distro that isn't known");
            });

            Check("APK assets are listed safely", () =>
            {
                string apk = Path.Combine(Sober.PackagesDir, "x86_64", "com.roblox.client", "base.apk");
                Directory.CreateDirectory(Path.GetDirectoryName(apk)!);
                using (var zip = ZipFile.Open(apk, ZipArchiveMode.Create))
                {
                    foreach (string name in new[] { "assets/content/textures/Cursors/KeyboardMouse/ArrowCursor.png", "assets/content/sounds/ouch.ogg", "assets/../evil.txt", "lib/x86_64/libroblox.so", "assets/content/" })
                    {
                        using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                        writer.Write("data");
                    }
                }
                Expect(ApkAssets.FindApk() == apk, "found under packages/*/com.roblox.client");
                var assets = ApkAssets.List(apk);
                Expect(assets.Count == 2, $"{assets.Count} assets (only safe files under assets/)");
                Expect(assets.Any(a => a.Path == "content/sounds/ouch.ogg" && a.Name == "ouch.ogg" && a.Folder == "content/sounds"), "names and folders");
                string extracted = Path.Combine(sandbox, "out.ogg");
                ApkAssets.Extract(apk, "content/sounds/ouch.ogg", extracted);
                Expect(File.ReadAllText(extracted) == "data", "extract");
            });

            Check("desktop entry and mimeapps.list", () =>
            {
                Expect(DesktopIntegration.QuoteExec("/home/u/.local/bin/bloxcode") == "/home/u/.local/bin/bloxcode", "plain path unquoted");
                Expect(DesktopIntegration.QuoteExec("/home/my user/bin/blox$code") == "\"/home/my user/bin/blox\\\\$code\"", "quoted and escaped");
                string entry = DesktopIntegration.DesktopEntry("/home/u/.local/bin/bloxcode");
                Expect(entry.Contains("Exec=/home/u/.local/bin/bloxcode %u\n") && entry.Contains("MimeType=x-scheme-handler/roblox;x-scheme-handler/roblox-player;"), "Exec and MimeType");
                Expect(DesktopIntegration.DesktopEntry("/home/u/.local/bin/bloxcode", extractAndRun: true)
                    .Contains("Exec=env APPIMAGE_EXTRACT_AND_RUN=1 /home/u/.local/bin/bloxcode %u\n"), "no-FUSE entry unpacks the AppImage");

                string list = Path.Combine(sandbox, "mimeapps.list");
                File.WriteAllText(list, "[Added Associations]\ntext/html=firefox.desktop;\n\n[Default Applications]\nx-scheme-handler/roblox=org.vinegarhq.Sober.desktop;\ntext/plain=gedit.desktop;\n");
                MimeApps.SetDefaults(list, DesktopIntegration.Schemes, DesktopIntegration.DesktopId);
                var defaults = MimeApps.Read(list);
                Expect(defaults["x-scheme-handler/roblox"] == "bloxcode.desktop" && defaults["x-scheme-handler/roblox-player"] == "bloxcode.desktop", "set");
                Expect(defaults["text/plain"] == "gedit.desktop" && File.ReadAllText(list).Contains("text/html=firefox.desktop;"), "other entries kept");
                MimeApps.RemoveDefaults(list, DesktopIntegration.Schemes, DesktopIntegration.DesktopId);
                Expect(!MimeApps.Read(list).ContainsKey("x-scheme-handler/roblox"), "removed");
            });

            Check("distro families", () =>
            {
                Expect(Distro.Load("NAME=\"CachyOS Linux\"\nID=cachyos\nID_LIKE=arch\n").Family == DistroFamily.Arch, "CachyOS is Arch");
                Expect(Distro.Load("ID=arch\n").Family == DistroFamily.Arch, "Arch");
                Expect(Distro.Load("ID=linuxmint\nID_LIKE=\"ubuntu debian\"\n").Family == DistroFamily.Debian, "Mint is Debian");
                Expect(Distro.Load("ID=debian\nVERSION_ID=\"12\"\n").Family == DistroFamily.Debian, "Debian");
                Expect(Distro.Load("ID=fedora\n").Family == DistroFamily.Fedora, "Fedora");
                Expect(Distro.Load("PRETTY_NAME='Pop!_OS 22.04'\nID=pop\nID_LIKE=\"ubuntu debian\"").Name == "Pop!_OS 22.04", "quotes");
            });

            Check("flatpak output parsing", () =>
            {
                var info = Sober.ParseInfo("\nSober - Roblox on Linux\n\n          ID: org.vinegarhq.Sober\n     Version: 1.4.2\nInstallation: user\n");
                Expect(info["Version"] == "1.4.2" && info["Installation"] == "user", "flatpak info");
                var p = Sober.ParseProgress("Installing 2/3… ████████▌            45%  2.1 MB/s  00:12");
                Expect(p?.Fraction is > 0.48 and < 0.49, $"progress {p?.Fraction}");
                Expect(Sober.ParseProgress("Looking for matches…") is null, "no progress");
                Expect(Sober.NvidiaDriver("NVRM version: NVIDIA UNIX x86_64 Kernel Module  580.95.05  Thu Sep 25 2025") == "580.95.05", "driver version");
                Expect(Sober.NvidiaDriver("NVRM version: NVIDIA UNIX Open Kernel Module for x86_64  580.95.05  Release Build") == "580.95.05", "open module");
                Expect(Sober.ParseGlExtensions("org.gnome.Platform\norg.freedesktop.Platform.GL.nvidia-580-95-05\n").SequenceEqual(new[] { "580-95-05" }), "GL extension");
            });

            Check("launch arguments and links", () =>
            {
                var link = LaunchSettings.Parse(new[] { "roblox://experiences/start?placeId=1818" });
                Expect(link.Mode == LaunchMode.Player && link.RobloxArgs.EndsWith("1818"), "roblox:// opens the player");
                var upgrade = LaunchSettings.Parse(new[] { "-upgrade", "-player", "roblox-player:1+launchmode:play" });
                Expect(upgrade.Upgrade && upgrade.ForwardArgs.SequenceEqual(new[] { "-player", "roblox-player:1+launchmode:play" }), "upgrade forwards the rest");
                Expect(LaunchSettings.Parse(Array.Empty<string>()) is { Mode: LaunchMode.Menu, ExplicitMenu: false }, "a plain start shows the launch menu");
                Expect(LaunchSettings.Parse(new[] { "-menu" }).ExplicitMenu && LaunchSettings.Parse(new[] { "-settings" }).ExplicitMenu, "-menu goes straight to the settings");
                Expect(LaunchMenu.Summary().StartsWith("Quality: "), "launch menu summary");
                Expect(RobloxLink.ToLaunchArgs("https://www.roblox.com/games/920587237/Adopt-Me") == "roblox://experiences/start?placeId=920587237", "game URL");
                Expect(RobloxLink.ToLaunchArgs("not a game") is null && RobloxLink.ToLaunchArgs("") == "", "invalid and empty");
                Expect(Updater.AssetName == (OperatingSystem.IsWindows() ? "BloxCode.exe" : "BloxCode-x86_64.AppImage"), "update asset");
            });

            Check("game joins and leaves read from the Roblox log", () =>
            {
                const string job = "0a1b2c3d-4e5f-6a7b-8c9d-0e1f2a3b4c5d";
                var parser = new ActivityParser();
                var joined = new List<GameSession>();
                var left = new List<GameSession>();
                parser.Joined += joined.Add;
                parser.Left += left.Add;

                // Lines as a real 0.746 player log writes them.
                parser.Feed("2026-11-09T23:02:28.710Z,17.71,1c5c,6 [FLog::SingleSurfaceApp] leaveUGCGame: (stage:LuaApp) blocking=1.");
                parser.Feed($"2026-11-09T20:03:57.727Z,348.72,1b98,6 [FLog::Output] ! Joining game '{job}' place 2753915549 at 10.1.2.3");
                parser.Feed($"2026-11-09T20:03:57.727Z,348.72,1b98,6 [FLog::GameJoinLoadTime] Report game_join_loadtime: placeid:2753915549, join_time:1.29, universeid:994732206, referral_page:, sid:{job}");
                parser.Feed("2026-11-09T20:03:57.775Z,348.77,2fb0,7 [FLog::Network] UDMUX Address = 128.116.1.2, Port = 53260 | RCC Server Address = 10.1.2.3, Port = 53260");
                Expect(joined.Count == 0, "not joined before the server answers");
                parser.Feed("2026-11-09T20:03:59.049Z,350.04,1b98,7 [FLog::Network] serverId: 128.116.1.2|53260");
                Expect(joined.Count == 1, "joined once");
                var s = joined[0];
                Expect(s.PlaceId == 2753915549 && s.JobId == job && s.UniverseId == 994732206, "place, server and universe");
                Expect(s.Address == "128.116.1.2", "public (UDMUX) address, not the internal one");
                Expect(s.Kind == ServerKind.Public, "public server");
                parser.Feed("2026-11-09T21:18:05.715Z,4796.71,2d68,6 [FLog::SingleSurfaceApp] leaveUGCGameInternal");
                parser.Feed("2026-11-09T21:18:06.800Z,4797.80,2d68,7 [FLog::Network] Time to disconnect replication data: 195.33");
                Expect(left.Count == 1 && parser.Current is null, "left once");

                parser.Feed("[FLog::GameJoinUtil] GameJoinUtil::joinGamePostPrivateServer");
                parser.Feed($"[FLog::Output] ! Joining game '{job}' place 42 at 128.116.9.9");
                parser.Feed("[FLog::Network] serverId: 128.116.9.9|1234");
                Expect(joined.Count == 2 && joined[1].Kind == ServerKind.Private && joined[1].Address == "128.116.9.9", "private server");
                // A teleport: the next join leaves the previous game first.
                parser.Feed($"[FLog::Output] ! Joining game '{job}' place 43 at 128.116.9.10");
                Expect(left.Count == 2, "a new join leaves the old game");
                parser.Feed("[FLog::Network] serverId: 128.116.9.10|1234");
                Expect(joined.Count == 3 && joined[2].Kind == ServerKind.Public && joined[2].PlaceId == 43, "teleported game is public again");

                Expect(ServerLocation.Describe("São Paulo", "São Paulo", "BR") == "São Paulo, BR", "location without a repeated region");
                Expect(ServerLocation.Describe("Frankfurt am Main", "Hesse", "DE") == "Frankfurt am Main, Hesse, DE", "location with region");
                Expect(ServerLocation.Describe(null, "", null) is null, "no location");
                Expect(RobloxGames.JoinLink(s) == $"https://www.roblox.com/games/start?placeId=2753915549&gameInstanceId={job}", "join link");
            });

            Check("Studio links and play history", () =>
            {
                var studio = LaunchSettings.Parse(new[] { "roblox-studio:1+launchmode:edit+task:EditPlace+placeId:123" });
                Expect(studio.Mode == LaunchMode.Studio && studio.RobloxArgs.Contains("placeId:123"), "roblox-studio: opens Studio");
                Expect(LaunchSettings.Parse(new[] { "roblox-studio-auth:abc" }).Mode == LaunchMode.Studio, "roblox-studio-auth: opens Studio");
                Expect(LaunchSettings.Parse(new[] { "-studio" }) is { Mode: LaunchMode.Studio, RobloxArgs: "" }, "-studio");
                Expect(LaunchSettings.Parse(new[] { "roblox://placeId=1" }).Mode == LaunchMode.Player, "roblox:// still opens the player");

                var now = DateTime.UtcNow;
                var history = new List<PlayedGame>
                {
                    new() { PlaceId = 1, Name = "Obby", JoinedAt = now.AddMinutes(-50), LeftAt = now.AddMinutes(-20) },
                    new() { PlaceId = 2, Name = "Tycoon", JoinedAt = now.AddDays(-2), LeftAt = now.AddDays(-2).AddHours(2) },
                    new() { PlaceId = 1, Name = "Obby", JoinedAt = now.AddDays(-3), LeftAt = now.AddDays(-3).AddMinutes(10) },
                    new() { PlaceId = 3, Name = "Old", JoinedAt = now.AddDays(-20), LeftAt = now.AddDays(-20).AddHours(5) },
                };
                var week = GameHistory.Stats(TimeSpan.FromDays(7), history);
                Expect(week.Sessions == 3, $"3 visits this week ({week.Sessions})");
                Expect(Math.Abs(week.Total.TotalMinutes - 160) < 1, $"2h 40m this week ({week.Total})");
                Expect(week.TopGame == "Tycoon", $"most played ({week.TopGame})");
                var recent = GameHistory.Recent(4, history);
                Expect(recent.Select(g => g.PlaceId).SequenceEqual(new long[] { 1, 2, 3 }), "recent: one card per game, newest first");
                Expect(GameHistory.Duration(TimeSpan.FromMinutes(185)) == "3h 05m" && GameHistory.Duration(TimeSpan.FromMinutes(42)) == "42m", "durations");
                Expect(GameHistory.Ago(now.AddHours(-3)) == "3h ago" && GameHistory.Ago(now.AddDays(-1.5)) == "yesterday", "ages");
                Expect(GameHistory.PlainName("[🎃] Blox Fruits") == "Blox Fruits" && GameHistory.PlainName("[⚡] Adopt Me!") == "Adopt Me!"
                       && GameHistory.PlainName("Brookhaven 🏡RP") == "Brookhaven RP" && GameHistory.PlainName("🍁🍁") == "🍁🍁",
                    $"names without emoji ({GameHistory.PlainName("Brookhaven 🏡RP")})");
            });

            Check("a game of several places is one game: recents, most played, pins, and where Play goes", () =>
            {
                var now = DateTime.UtcNow;
                PlayedGame Visit(long place, long? universe, string name, double hoursAgo, double minutes) =>
                    new() { PlaceId = place, UniverseId = universe, Name = name, JobId = $"{place}-{hoursAgo}", JoinedAt = now.AddHours(-hoursAgo), LeftAt = now.AddHours(-hoursAgo).AddMinutes(minutes) };
                // Joined by its first place, taken on to the second and the third; the oldest visit is from before universes were noted.
                var history = new List<PlayedGame>
                {
                    Visit(12, 500, "Seas", 3, 40), Visit(11, 500, "Seas", 3.5, 29), Visit(10, 500, "Seas", 4, 29),
                    Visit(20, 600, "Obby", 20, 80), Visit(10, null, "Seas", 40, 30), Visit(30, null, "Old one", 60, 5),
                };
                var recent = GameHistory.Recent(9, history);
                Expect(recent.Select(g => g.PlaceId).SequenceEqual(new long[] { 12, 20, 30 }), "recent: " + string.Join(",", recent.Select(g => g.PlaceId)));
                var week = GameHistory.Stats(TimeSpan.FromDays(7), history);
                Expect(week.TopGame == "Seas" && Math.Abs(week.TopGameTime.TotalMinutes - 128) < 1, $"most played: {week.TopGame} {week.TopGameTime}");
                var report = PlayStatsReport.Build(history, null, now);
                Expect(report.Games == 3 && report.TopGames[0] is { Name: "Seas", Sessions: 4, PlaceId: 10 }, $"stats: {report.Games} games, first {report.TopGames[0]}");
                history[0].Hidden = true;
                Expect(GameHistory.Recent(9, history).All(g => g.Name != "Seas"), "taken off the recent ones, all its places go");
                history[0].Hidden = false;
                var shown = UI.Pages.HomePage.GamesToShow(new[] { new PinnedGame { PlaceId = 10, Name = "Seas" } }, history);
                Expect(shown.Select(g => (g.Name, g.Pinned)).SequenceEqual(new[] { ("Seas", true), ("Obby", false), ("Old one", false) }), "pinned: " + string.Join(",", shown.Select(g => g.Name)));
            });

            Check("a visit nobody watched any more isn't still going on", () =>
            {
                var lost = new PlayedGame { PlaceId = 1, Name = "x", JoinedAt = DateTime.UtcNow.AddHours(-30) };   // The PC went off in its first minute.
                Expect(lost.Played < TimeSpan.FromMinutes(5), $"{lost.Played}");
                var going = new PlayedGame { PlaceId = 1, Name = "x", JoinedAt = DateTime.UtcNow.AddMinutes(-2) };
                Expect(going.Played > TimeSpan.FromMinutes(1.9), $"{going.Played}");
            });

            Check("\"yesterday\" is the day before today, not up to two days ago", () =>
            {
                var evening = DateTime.Now.Date.AddDays(-2).AddHours(23).ToUniversalTime();
                if (DateTime.UtcNow - evening > TimeSpan.FromDays(1))
                    Expect(GameHistory.Ago(evening) == "2 days ago", GameHistory.Ago(evening));
                Expect(GameHistory.Ago(DateTime.Now.Date.AddDays(-5).AddHours(12).ToUniversalTime()) == "5 days ago", "five days ago");
            });

            Check("one visit that can't be read doesn't cost the others", () =>
            {
                GameHistory.Clear();
                File.WriteAllText(GameHistory.FilePath, "[ { \"PlaceId\": 1, \"Name\": \"One\", \"Kind\": \"Public\", \"JoinedAt\": \"2026-12-01T10:00:00Z\", \"LeftAt\": \"2026-12-01T11:00:00Z\" }, "
                    + "{ \"PlaceId\": 2, \"Name\": \"Newer\", \"Kind\": \"FromTheFuture\", \"JoinedAt\": \"2026-12-02T10:00:00Z\" }, { \"PlaceId\": \"oops\", \"Name\": [] } ]");
                Expect(GameHistory.Load().Select(g => g.PlaceId).SequenceEqual(new long[] { 1, 2 }), $"{GameHistory.Load().Count} read");
                GameHistory.CloseDangling(DateTime.UtcNow);
                Expect(GameHistory.Load().Count == 2, "still there after a change");
                GameHistory.Clear();
            });

            Check("after uninstalling, the process still watching the game leaves no file behind", () =>
            {
                File.Delete(GameHistory.FilePath);
                GameHistory.Seen(new[] { new GameSession(1, "a", "", ServerKind.Public, null, DateTime.UtcNow) }, DateTime.UtcNow);
                GameHistory.CloseDangling(DateTime.UtcNow);
                Expect(!File.Exists(GameHistory.FilePath), "no History.json");
            });

            Check("saving the settings keeps what another Blox Code saved meanwhile", () =>
            {
                Store.Load();
                Store.Settings.ConfirmLaunches = false;
                Store.Settings.FastFlags = new();
                Store.SaveSettings();
                // Another process brings Sober's flags in; this one only changes a switch after that.
                var other = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Paths.SettingsFile))!.AsObject();
                other["FastFlags"] = new JsonObject { ["FFlagFromSober"] = "True" };
                other["FromTheFuture"] = 7;
                File.WriteAllText(Paths.SettingsFile, other.ToJsonString());
                File.SetLastWriteTimeUtc(Paths.SettingsFile, DateTime.UtcNow.AddSeconds(3));
                Store.Settings.ConfirmLaunches = true;
                Store.SaveSettings();
                Expect(Store.Settings.FastFlags.ContainsKey("FFlagFromSober"), "here too");
                Store.Load();
                Expect(Store.Settings.ConfirmLaunches && Store.Settings.FastFlags.ContainsKey("FFlagFromSober") && File.ReadAllText(Paths.SettingsFile).Contains("FromTheFuture"), "both are in the file");
                Store.Settings.ConfirmLaunches = false;
                Store.Settings.FastFlags.Clear();
                Store.SaveSettings();
            });

            Check("settings held by another program at the start aren't replaced by the defaults", () =>
            {
                Store.Settings.BreakReminderMinutes = 45;
                Store.Settings.Accent = AccentColor.Rose;
                Store.SaveSettings();
                using (new FileStream(Paths.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.None))
                    Store.Load();
                Store.SaveSettings();   // As opening any page does.
                Store.Load();
                Expect(Store.Settings.BreakReminderMinutes == 45 && Store.Settings.Accent == AccentColor.Rose, $"{Store.Settings.BreakReminderMinutes} {Store.Settings.Accent}");
                Store.Settings.BreakReminderMinutes = 0;
                Store.Settings.Accent = AccentColor.Mint;
                Store.SaveSettings();
            });

            Check("January: \"your first game of the year\" isn't said where games aren't remembered", () =>
            {
                var january = new DateTime(2027, 1, 20, 12, 0, 0);
                Expect(NewYear.AwaitsFirstGame(january, Array.Empty<PlayedGame>()), "nothing played yet");
                Store.Settings.RememberGames = false;
                try { Expect(!NewYear.AwaitsFirstGame(january, Array.Empty<PlayedGame>()), "not known, so not said"); }
                finally { Store.Settings.RememberGames = true; }
            });

            Check("language: changed on one page, the dates and numbers of the next pages change too", () =>
            {
                SystemLanguage.Use(AppLanguage.Portuguese);
                // A click runs in a context of its own, and the page opened later in another.
                ExecutionContext.Run(ExecutionContext.Capture()!, _ => SystemLanguage.Use(AppLanguage.English), null);
                string later = $"{new DateTime(2027, 1, 1):ddd d MMM} {1.5}";
                SystemLanguage.Use(AppLanguage.English);
                Expect(later == "Fri 1 Jan 1.5", later);
            });

            Check("settings that can't be saved: said in plain words, and no more once they can", () =>
            {
                int told = 0;
                void Told() => told++;
                Store.SaveProblemChanged += Told;
                try
                {
                    Expect(Store.SaveProblem is null, "fine before");
                    File.SetAttributes(Paths.SettingsFile, FileAttributes.ReadOnly);
                    Store.Settings.BreakReminderMinutes = 30;
                    Store.SaveSettings();
                    if (!OperatingSystem.IsWindows())
                        return;   // A read-only file doesn't stop a rename there.
                    Expect(Store.SaveProblem == L.T("The file or its folder is protected against changes.") && told == 1, $"{Store.SaveProblem} ({told})");
                    Store.SaveSettings();
                    Expect(told == 1, "the same problem is said once");
                    File.SetAttributes(Paths.SettingsFile, FileAttributes.Normal);
                    Store.SaveSettings();
                    Expect(Store.SaveProblem is null && told == 2 && File.ReadAllText(Paths.SettingsFile).Contains("\"BreakReminderMinutes\": 30"), "saved at last");
                }
                finally
                {
                    Store.SaveProblemChanged -= Told;
                    File.SetAttributes(Paths.SettingsFile, FileAttributes.Normal);
                    Store.Settings.BreakReminderMinutes = 0;
                    Store.SaveSettings();
                }
                var full = new IOException("There is not enough space on the disk. : 'X'", OperatingSystem.IsWindows() ? unchecked((int)0x80070070) : 28);
                Expect(SafeFile.Explain(full) == "There is no room left on the disk." && Updater.Explain(full) == SafeFile.Explain(full), SafeFile.Explain(full));
            });

            Check("a timer made from a pinned game rings in all the game's places", () =>
            {
                GameHistory.Clear();
                GameHistory.Joined(new GameSession(7002, "job", "", ServerKind.Public, 700, DateTime.UtcNow), null);
                GameHistory.Joined(new GameSession(7001, "job0", "", ServerKind.Public, 700, DateTime.UtcNow.AddHours(-1)), null);
                Tools.Update(d =>
                {
                    d.Timers.Add(new GameTimer { PlaceId = 7001, Game = "Seas", Name = "Boss", Minutes = 5 });
                    d.Notes.Add(new GameNote { PlaceId = 8001, Game = "Pinned" });
                });
                Store.Settings.PinnedGames.Add(new PinnedGame { PlaceId = 8001, UniverseId = 800, Name = "Pinned" });
                try
                {
                    Expect(!Tools.Current.Timers.Single(t => t.PlaceId == 7001).IsFor(7002, 700), "not known yet");
                    using var offline = new HttpClient(new FailingHandler());
                    Tools.LearnGamesAsync(offline, CancellationToken.None).GetAwaiter().GetResult();
                    Expect(Tools.Current.Timers.Single(t => t.PlaceId == 7001).IsFor(7002, 700), "from the games played");
                    Expect(Tools.Current.Notes.Single(n => n.PlaceId == 8001).IsFor(8002, 800), "from the pinned games");
                }
                finally
                {
                    Store.Settings.PinnedGames.Clear();
                    Tools.Update(d => { d.Timers.RemoveAll(t => t.PlaceId == 7001); d.Notes.RemoveAll(n => n.PlaceId == 8001); });
                    GameHistory.Clear();
                }
            });

            Check("a mistake in pasted flags is explained by its line", () =>
            {
                try { FastFlagValidator.ParseJson("\n{\n  \"DFIntA\": 1,\n  \"FFlagB\" True\n}"); }
                catch (System.Text.Json.JsonException ex)
                {
                    Expect(ex.Message == "the mistake is on line 4, or just before it", ex.Message);
                    return;
                }
                throw new InvalidOperationException("it was accepted");
            });

            Check("the Roblox log is followed as it grows", () =>
            {
                string logs = Path.Combine(sandbox, "roblox-logs");
                Directory.CreateDirectory(logs);
                var since = DateTime.UtcNow;
                string log = Path.Combine(logs, "0.746.0_20261109T200000Z_Player_ABCDE_last.log");
                File.WriteAllText(log, "line 1\n");
                Expect(RobloxLog.NewestPlayerLog(since, logs) == log, "finds the new player log");
                File.WriteAllText(Path.Combine(logs, "0.746.0_20261109T200000Z_Studio_ABCDE_last.log"), "");
                Expect(RobloxLog.NewestPlayerLog(since, logs) == log, "ignores Studio logs");

                var lines = new List<string>();
                bool caughtUp = false;
                int polls = 0;
                var follow = RobloxLog.FollowAsync(log, lines.Add, () =>
                {
                    if (++polls == 1)
                        File.AppendAllText(log, "line 2\n");
                    return polls < 4;
                }, since, CancellationToken.None, logs, () => caughtUp = true);
                Expect(follow.Wait(TimeSpan.FromSeconds(10)), "stops when told to");
                Expect(caughtUp, "reports catching up");
                Expect(lines.SequenceEqual(new[] { "line 1", "line 2" }), $"read what was appended ({string.Join("|", lines)})");
            });

            Check("Sober's log: a game joined while Sober runs lands in the history", () =>
            {
                string log = Path.Combine(sandbox, "sober_logs", "latest.log");
                Directory.CreateDirectory(Path.GetDirectoryName(log)!);
                File.WriteAllText(log, "[FLog::Output] an old line from before\n");
                Environment.SetEnvironmentVariable("BLOXCODE_SOBER_LOG", log);
                Store.Settings.RememberGames = true;
                Store.Settings.ShowServerLocation = false;   // no network here
                GameHistory.Clear();

                var launchedAt = DateTime.UtcNow.AddSeconds(-2);
                var running = System.Diagnostics.Stopwatch.StartNew();
                using var http = new HttpClient(new FailingHandler());
                var said = new System.Collections.Concurrent.ConcurrentQueue<string>();
                var notes = new System.Collections.Concurrent.ConcurrentQueue<GameNote>();
                Tools.Update(d => d.Notes.Add(new GameNote { PlaceId = 920587237, Game = "x", OpenOnJoin = true }));
                var watch = SoberActivity.RunAsync(http, launchedAt, () => running.Elapsed < TimeSpan.FromSeconds(5), (title, body, _) => said.Enqueue(title + " " + body), CancellationToken.None, notes.Enqueue);
                Thread.Sleep(1500);   // the reader has caught up; this join is live
                File.AppendAllText(log,
                    "2026-11-10T20:03:57.727Z,1.0,1b98,6 [FLog::Output] ! Joining game '0f5c3e2a-1b2c-4d5e-8f90-123456789abc' place 920587237 at 10.0.0.1\n"
                    + "2026-11-10T20:03:58.000Z,1.0,1b98,6 [FLog::Network] UDMUX Address = 128.116.1.2, Port = 53260 | RCC Server Address = 10.0.0.1, Port = 53260\n"
                    + "2026-11-10T20:03:59.000Z,1.0,1b98,6 [FLog::Network] serverId: 10.0.0.1|53260\n");
                Thread.Sleep(1200);
                File.AppendAllText(log, "2026-11-10T20:04:59.000Z,1.0,1b98,6 [FLog::Network] Disconnect reason received: 277\n");
                Expect(watch.Wait(TimeSpan.FromSeconds(15)), "stops when Sober closes");
                File.Delete(Tools.FilePath);
                Expect(notes.Count == 1, $"notes opened: {notes.Count}");
                Expect(said.Count(s => s.Contains("277")) == 1, $"said: {string.Join(" / ", said)}");
                var played = GameHistory.Load();
                Expect(played.Count == 1 && played[0].PlaceId == 920587237 && played[0].Name == "Place 920587237", $"history: {played.Count} entries");
                Expect(played[0].LeftAt is not null, "the visit ends when Sober closes");
                Environment.SetEnvironmentVariable("BLOXCODE_SOBER_LOG", null);
            });

            Check("Sober slow to show up is still followed", () =>
            {
                string log = Path.Combine(sandbox, "sober_logs", "slow.log");
                File.WriteAllText(log, "[FLog::Output] first line\n");
                Environment.SetEnvironmentVariable("BLOXCODE_SOBER_LOG", log);
                GameHistory.Clear();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                using var http = new HttpClient(new FailingHandler());
                var watch = SoberActivity.RunAsync(http, DateTime.UtcNow, () => clock.Elapsed.TotalSeconds is > 2 and < 7, (_, _, _) => { }, CancellationToken.None);
                Thread.Sleep(4500);
                File.AppendAllText(log,
                    "2026-11-10T20:03:57.727Z,1.0,1b98,6 [FLog::Output] ! Joining game '0f5c3e2a-1b2c-4d5e-8f90-123456789abc' place 42 at 10.0.0.1\n"
                    + "2026-11-10T20:03:59.000Z,1.0,1b98,6 [FLog::Network] serverId: 10.0.0.1|53260\n");
                Expect(watch.Wait(TimeSpan.FromSeconds(15)), "stops when Sober closes");
                Environment.SetEnvironmentVariable("BLOXCODE_SOBER_LOG", null);
                Expect(GameHistory.Load() is [{ PlaceId: 42 }], $"history: {GameHistory.Load().Count} entries");
            });

            Check("a visit that ends before Roblox says the game's name still counts", () =>
            {
                string log = Path.Combine(sandbox, "sober_logs", "short.log");
                File.WriteAllText(log, "[FLog::Output] first line\n");
                Environment.SetEnvironmentVariable("BLOXCODE_SOBER_LOG", log);
                GameHistory.Clear();
                var clock = System.Diagnostics.Stopwatch.StartNew();
                using var http = new HttpClient(new SilentHandler());
                var watch = SoberActivity.RunAsync(http, DateTime.UtcNow, () => clock.Elapsed.TotalSeconds < 4, (_, _, _) => { }, CancellationToken.None);
                Thread.Sleep(1500);
                File.AppendAllText(log,
                    "2026-11-10T20:03:57.727Z,1.0,1b98,6 [FLog::Output] ! Joining game '0f5c3e2a-1b2c-4d5e-8f90-123456789abc' place 43 at 10.0.0.1\n"
                    + "2026-11-10T20:03:59.000Z,1.0,1b98,6 [FLog::Network] serverId: 10.0.0.1|53260\n"
                    + "2026-11-10T20:04:00.000Z,1.0,1b98,6 [FLog::Network] Time to disconnect replication data: 1\n");
                Expect(watch.Wait(TimeSpan.FromSeconds(15)), "stops when Sober closes");
                Environment.SetEnvironmentVariable("BLOXCODE_SOBER_LOG", null);
                Expect(GameHistory.Load() is [{ PlaceId: 43, LeftAt: not null }], $"history: {GameHistory.Load().Count} entries");
            });

            // Optional live check against Roblox's web APIs and ipinfo.io: BLOXCODE_LIVE_ACTIVITY=1.
            if (Environment.GetEnvironmentVariable("BLOXCODE_LIVE_ACTIVITY") == "1")
            {
                Check("game info and server location (live)", () =>
                {
                    using var http = new HttpClient();
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("BloxCode-SelfTest");
                    var game = RobloxGames.GetAsync(http, 2753915549, null, CancellationToken.None).GetAwaiter().GetResult();
                    Expect(game is { UniverseId: 994732206 } && game.Name.Length > 0 && game.IconUrl?.StartsWith("https://") == true,
                        $"game info ({game})");
                    string? where = ServerLocation.GetAsync(http, "128.116.1.1", CancellationToken.None).GetAwaiter().GetResult();
                    Expect(where is { Length: > 0 }, $"server location ({where})");
                    Console.WriteLine($"     {game!.Name} by {game.Creator} · 128.116.1.1 is in {where}");
                });
            }

            Check("updates from GitHub releases", () =>
            {
                string hash = new string('a', 64);
                byte[] Release(string digest, string extra = "\"draft\":false,\"prerelease\":false") => System.Text.Encoding.UTF8.GetBytes(
                    "{\"tag_name\":\"v9.8.7\"," + extra + ",\"assets\":[{\"name\":\"BloxCode-x86_64.AppImage\",\"state\":\"uploaded\",\"size\":5,\"digest\":\"" + digest + "\"}]}");
                const string from = "https://github.com/a/b/releases/download/";

                var info = Updater.ReadRelease(Release("sha256:" + hash), "v9.8.7", "BloxCode-x86_64.AppImage", from);
                Expect(info is { Version.Major: 9, Size: 5 } && info.Sha256 == hash && info.DownloadUrl == from + "v9.8.7/BloxCode-x86_64.AppImage", $"a release reads ({info})");
                Expect(Updater.ReadRelease(Release("sha256:" + hash), "v9.8.7", "BloxCode.exe", from) is null, "a missing platform is no update");
                Expect(Updater.ReadRelease(Release("sha256:" + hash, "\"draft\":false,\"prerelease\":true"), "v9.8.7", "BloxCode-x86_64.AppImage", from) is null, "a pre-release is no update");
                Expect(Throws(() => Updater.ReadRelease(Release(""), "v9.8.7", "BloxCode-x86_64.AppImage", from)), "a file without a checksum is rejected");
                Expect(Throws(() => Updater.ReadRelease(Release("sha256:" + hash), "v9.9.9", "BloxCode-x86_64.AppImage", from)), "another release's answer is rejected");
                Expect(Updater.TryParseTag("v1.2.3", out var v) && v == new Version(1, 2, 3) && !Updater.TryParseTag("v1.2.3-beta", out _), "tags");
                Expect(Updater.IsConfigured, $"this build follows a repository ({Updater.Repository})");

                var notes = ReleaseNotes.Parse("# Log\n\n## 2.0.0 — Big one\n\n### Fixes\n\n- **Bold** fix with `code`\n  wrapped [link](https://x)\n\n## 1.0.0\n- old\n", new Version(2, 0, 0));
                Expect(notes is { Title: "Big one" } && notes.Value.Body == "FIXES\n\n• Bold fix with code wrapped link", $"changelog section to text ({notes?.Body})");
                Expect(ReleaseNotes.For(Updater.Current) is not null, $"the built-in changelog has notes for {Updater.Current}");
            });

            // Optional live check against GitHub: BLOXCODE_LIVE_UPDATE=1, in a build older than the latest release.
            if (Environment.GetEnvironmentVariable("BLOXCODE_LIVE_UPDATE") == "1")
            {
                Check($"update from {Updater.Repository} (live)", () =>
                {
                    using var http = new HttpClient();
                    var update = Updater.CheckAsync(http, TimeSpan.FromSeconds(4), CancellationToken.None).GetAwaiter().GetResult();
                    Expect(update is not null, $"GitHub offers something newer than {Updater.Current}");
                    string file = Updater.DownloadAsync(http, update!, new Progress<(long, long)>(), CancellationToken.None).GetAwaiter().GetResult();
                    Expect(new FileInfo(file).Length == update!.Size, $"downloaded and verified {update.Version} ({file})");
                });
            }

            Check("one launch at a time", () =>
            {
                using (var first = InstanceLock.TryAcquire("selftest"))
                {
                    Expect(first is not null, "first acquires");
                    if (OperatingSystem.IsLinux() || OperatingSystem.IsWindows())
                        Expect(InstanceLock.TryAcquire("selftest") is null, "second waits");
                }
                using var again = InstanceLock.TryAcquire("selftest");
                Expect(again is not null, "free after release");
            });

            Check("updates replace a running AppImage without touching it", () =>
            {
                string installed = Path.Combine(sandbox, "bin", "bloxcode");
                string update = Path.Combine(sandbox, "update.AppImage");
                Directory.CreateDirectory(Path.GetDirectoryName(installed)!);
                File.WriteAllText(installed, "old");
                File.WriteAllText(update, "new");
                if (OperatingSystem.IsWindows())
                {
                    Paths.InstallExecutable(update, installed);
                }
                else
                {
                    // The running copy is mounted from its file; it must keep reading the old bytes.
                    using var running = new FileStream(installed, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    Paths.InstallExecutable(update, installed);
                    Expect(new StreamReader(running).ReadToEnd() == "old", "running copy unchanged");
                    Expect(File.GetUnixFileMode(installed).HasFlag(UnixFileMode.UserExecute), "executable");
                }
                Expect(File.ReadAllText(installed) == "new", "new copy in place");
                Expect(!File.Exists(installed + ".new"), "no temp file left");
            });

            Check("an unpacked AppImage (no FUSE) starts its next copy unpacked too", () =>
            {
                try
                {
                    Environment.SetEnvironmentVariable("APPIMAGE", Path.Combine(sandbox, "BloxCode-x86_64.AppImage"));
                    // CI runs this very test unpacked (no FUSE in containers), which the program path gives away.
                    bool selfUnpacked = (Environment.ProcessPath ?? "").Contains("/appimage_extracted", StringComparison.Ordinal);
                    Expect(Paths.IsExtractedAppImage == selfUnpacked
                           && Updater.StartInfo("bloxcode").Environment.ContainsKey("APPIMAGE_EXTRACT_AND_RUN") == selfUnpacked,
                        selfUnpacked ? "unpacked run detected from the program path" : "mounted: nothing added");
                    Environment.SetEnvironmentVariable("APPDIR", "/tmp/appimage_extracted_0123abcd");
                    Expect(Paths.IsExtractedAppImage, "detected from APPDIR");
                    Expect(Updater.StartInfo("bloxcode").Environment.TryGetValue("APPIMAGE_EXTRACT_AND_RUN", out var flag) && flag == "1", "passed to the next copy");
                }
                finally
                {
                    Environment.SetEnvironmentVariable("APPIMAGE", null);
                    Environment.SetEnvironmentVariable("APPDIR", null);
                }
            });

            Check("install and uninstall on the desktop", () =>
            {
                string appImage = Path.Combine(sandbox, "Downloads", "BloxCode-x86_64.AppImage");
                Directory.CreateDirectory(Path.GetDirectoryName(appImage)!);
                File.WriteAllText(appImage, "#!/bin/sh\n");
                Environment.SetEnvironmentVariable("APPIMAGE", appImage);
                try
                {
                    Expect(DesktopIntegration.CanInstall && !DesktopIntegration.IsInstalled, "can install");
                    DesktopIntegration.InstallAsync(size => new byte[] { (byte)(size / 4) }).GetAwaiter().GetResult();
                    Expect(File.ReadAllText(Paths.Application) == "#!/bin/sh\n", "AppImage copied to ~/.local/bin/bloxcode");
                    Expect(DesktopIntegration.IsInstalled, "installed");
                    string unpack = Paths.IsExtractedAppImage ? "env APPIMAGE_EXTRACT_AND_RUN=1 " : "";
                    Expect(File.ReadAllText(DesktopIntegration.DesktopFile).Contains($"Exec={unpack}{DesktopIntegration.QuoteExec(Paths.Application)} %u"), "menu entry runs the installed copy");
                    Expect(File.Exists(DesktopIntegration.IconFile(256)) && File.Exists(DesktopIntegration.IconFile(48)), "icons");
                    Expect(File.Exists(Path.Combine(Paths.Modifications, "README.txt")), "mods readme");
                    Expect(DesktopIntegration.IsDefaultAsync().GetAwaiter().GetResult(), "roblox:// links open Blox Code");

                    // A Sober update takes the links; the next run takes them back. Another launcher is left alone.
                    DesktopIntegration.SetHandlerAsync(Sober.DesktopId).GetAwaiter().GetResult();
                    Expect(DesktopIntegration.ReclaimLinksFromSoberAsync().GetAwaiter().GetResult()
                           && DesktopIntegration.IsDefaultAsync().GetAwaiter().GetResult(), "links taken back from Sober");
                    DesktopIntegration.SetHandlerAsync("other-launcher.desktop").GetAwaiter().GetResult();
                    Expect(!DesktopIntegration.ReclaimLinksFromSoberAsync().GetAwaiter().GetResult(), "another launcher's links are left alone");
                    DesktopIntegration.RegisterSchemesAsync().GetAwaiter().GetResult();

                    DesktopIntegration.UninstallAsync().GetAwaiter().GetResult();
                    Expect(!File.Exists(Paths.Application) && !File.Exists(DesktopIntegration.DesktopFile) && !File.Exists(DesktopIntegration.IconFile(256)), "files removed");
                    Expect(!MimeApps.Read(DesktopIntegration.MimeAppsFile).ContainsKey("x-scheme-handler/roblox")
                           || Proc.Which("xdg-mime") is not null, "links no longer point at Blox Code");
                    // The settings window is still open then, and saves as it closes.
                    Store.SaveSettings();
                    Store.SaveState();
                    Expect(!File.Exists(Paths.SettingsFile) && !File.Exists(Paths.StateFile), "the settings don't come back");
                    Store.Uninstalled = false;
                }
                finally
                {
                    Environment.SetEnvironmentVariable("APPIMAGE", null);
                }
            });

            if (OperatingSystem.IsLinux())
            {
                Check("helper programs run", () =>
                {
                    var sh = Proc.Which("sh") ?? throw new Exception("no sh on PATH");
                    var result = Proc.RunAsync(sh, new[] { "-c", "echo $LC_ALL; exit 3" }, TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
                    Expect(result.ExitCode == 3 && result.Output.Trim() == "C", $"exit {result.ExitCode}, output '{result.Output.Trim()}'");
                    bool timedOut = false;
                    try { Proc.RunAsync(sh, new[] { "-c", "sleep 5" }, TimeSpan.FromMilliseconds(300)).GetAwaiter().GetResult(); }
                    catch (TimeoutException) { timedOut = true; }
                    Expect(timedOut, "timeout kills");
                });
            }
        }
        finally
        {
            try { Directory.Delete(sandbox, recursive: true); } catch { }
        }

        Console.WriteLine(_failures == 0 ? "all checks passed" : $"{_failures} check(s) failed");
        return _failures == 0 ? 0 : 1;
    }

    private static void Check(string name, Action test)
    {
        try
        {
            test();
            Console.WriteLine($"ok   {name}");
        }
        catch (Exception ex)
        {
            _failures++;
            Console.WriteLine($"FAIL {name}: {ex.Message}");
        }
    }

    private static void Expect(bool condition, string what)
    {
        if (!condition)
            throw new Exception(what);
    }

    private static bool Throws(Action action)
    {
        try { action(); return false; }
        catch { return true; }
    }

    /// <summary>Takes the question and never answers.</summary>
    private sealed class SilentHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new OperationCanceledException();
        }
    }

    /// <summary>An HttpClient handler with no network: game info lookups fail fast, as offline.</summary>
    private sealed class FailingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("offline (self-test)"));
    }
}
