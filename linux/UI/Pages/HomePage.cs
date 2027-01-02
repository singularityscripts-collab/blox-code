using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using BloxCode.Core;
using BloxCode.Linux.Platform;
using BloxCode.Linux.Runtime;

namespace BloxCode.Linux.UI.Pages;

/// <summary>
/// What Home does: the games, the pasted link, Sober's state and the notices. Each style draws it its own
/// way (<see cref="HomeManual"/>, <see cref="HomeFase"/>).
/// </summary>
public abstract class HomePage : UserControl
{
    private const int MostGames = 8, RecentAfterPins = 4;
    private readonly MainWindow _window;

    protected HomePage(MainWindow window)
    {
        _window = window;
        Focusable = false;
        AddHandler(KeyDownEvent, OnPasteAnywhere, RoutingStrategies.Tunnel);
    }

    /// <summary>The page for the style on screen.</summary>
    public static HomePage For(MainWindow window) => ThemeManager.IsLevel ? new HomeFase(window) : new HomeManual(window);

    /// <summary>The whole window's, for a page that lays itself out from the bottom of it.</summary>
    protected double WindowHeight => _window.Shell?.Bounds.Height ?? 0;

    /// <summary>Called by the style's page once its XAML is loaded.</summary>
    protected void Start()
    {
        // Shown once, the first time the menu opens after a self-update.
        if (Store.State.JustUpdatedTo is { } version)
        {
            _updatedNotice = version;
            Store.State.JustUpdatedTo = null;
            Store.SaveState();
        }
        LinkBox.TextChanged += (_, _) => RefreshLink();
        LinkBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
                OnLinkEnter();
        };
        PinLink.Click += OnPinLink;
        RefreshBanners();
        RefreshGames();
        RefreshLink();
        Loaded += async (_, _) =>
        {
            FirstFocus.Focus();
            await RefreshAsync();
        };
    }

    // ===== What a style's page provides =====

    protected abstract TextBox LinkBox { get; }
    /// <summary>The line about the link: wrong, being looked up, pinned.</summary>
    protected abstract TextBlock LinkNote { get; }
    protected abstract Button PinLink { get; }
    protected abstract Control FirstFocus { get; }

    protected abstract void ShowGames(IReadOnlyList<HomeGame> games, string week);

    /// <summary>This week's play time without the game's name, for when all of it doesn't fit.</summary>
    protected string WeekShort { get; private set; } = "";
    /// <summary>One notice at a time; <paramref name="more"/> is how many others wait.</summary>
    protected abstract void ShowBanner(HomeBanner? banner, int more);
    /// <summary>The link changed: see <see cref="Link"/>.</summary>
    protected abstract void ShowLink();
    protected abstract void OnLinkEnter();

    // ===== The link =====

    protected enum LinkState { Empty, Valid, Wrong }

    protected LinkState Link { get; private set; }

    private void RefreshLink()
    {
        string text = LinkBox.Text ?? "";
        Link = text.Trim().Length == 0 ? LinkState.Empty : RobloxLink.ToLaunchArgs(text) is not null ? LinkState.Valid : LinkState.Wrong;
        PinLink.IsVisible = RobloxLink.PlaceIdOf(text) is { } place && Store.Settings.PinnedGames.All(p => p.PlaceId != place);
        Look.SetError(LinkBox, Link == LinkState.Wrong);
        Note(Link == LinkState.Wrong ? L.T("That doesn't look like the link of a Roblox game.") : "", wrong: true);
        ShowLink();
    }

    private void Note(string text, bool wrong = false)
    {
        LinkNote.Text = text;
        LinkNote.IsVisible = text.Length > 0;
        Res.BindBrush(LinkNote, TextBlock.ForegroundProperty, wrong ? "Brush.Danger" : "Brush.TextMuted");
    }

    /// <summary>Pins the game of the link in the field, without having to play it first.</summary>
    private async void OnPinLink(object? sender, RoutedEventArgs e)
    {
        string asked = LinkBox.Text ?? "";
        if (RobloxLink.PlaceIdOf(asked) is not { } placeId)
            return;
        PinLink.IsVisible = false;
        Note(L.T("Looking the game up…"));
        GameInfo? game = null;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            game = await RobloxGames.GetAsync(App.Http, placeId, null, timeout.Token);
        }
        catch (OperationCanceledException) { }
        if (LinkBox.Text != asked)
            return;   // Another link by now.
        if (game is null)
        {
            PinLink.IsVisible = true;
            Note(L.T("Couldn't find that game. Check the link and your connection."), wrong: true);
            return;
        }
        TogglePin(new HomeGame(new PlayedGame { PlaceId = placeId, UniverseId = game.UniverseId, Name = game.Name, IconUrl = game.IconUrl }, Pinned: false));
        LinkBox.Clear();
        Note(L.F($"{Trim(HomeGame.ShortName(game.Name), 40)} is pinned to Home"));
    }

    /// <summary>Ctrl+V outside the field, with the link of a game copied, fills the field.</summary>
    private async void OnPasteAnywhere(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.V || e.KeyModifiers != KeyModifiers.Control || LinkBox.IsKeyboardFocusWithin || _window.Clipboard is not { } clipboard)
            return;
        try
        {
            string text = (await clipboard.TryGetTextAsync())?.Trim() ?? "";
            if (text.Length is 0 or > 2000 || RobloxLink.ToLaunchArgs(text) is null)
                return;
            LinkBox.Text = text;
            LinkBox.CaretIndex = text.Length;
            LinkBox.Focus();
        }
        catch (Exception ex)
        {
            Logger.Warn("HomePage::Paste", ex.Message);   // Another program is holding the clipboard, or there is none.
        }
    }

    // ===== Playing =====

    protected void OpenRoblox() => _window.LaunchRoblox();

    protected void Play(HomeGame game) => _window.LaunchRoblox($"roblox://experiences/start?placeId={game.Place}");

    /// <summary>Opens the game of the link in the field, if it is one.</summary>
    protected void PlayLink()
    {
        if (RobloxLink.ToLaunchArgs(LinkBox.Text ?? "") is { Length: > 0 } args)
            _window.LaunchRoblox(args);
    }

    private async void ChooseServer(HomeGame game)
    {
        var browser = new ServerBrowserWindow(game.Place, GameHistory.PlainName(game.Info.Name));
        await browser.ShowDialog(_window);
        if (browser.Choice is { } args)
            _window.LaunchRoblox(args);
    }

    // ===== The games =====

    /// <summary>The pinned games, then the last ones played (read from Sober's log while it ran), and this week's play time.</summary>
    private void RefreshGames()
    {
        // The games are a nicety: whatever is wrong with them must never keep the menu from opening.
        try
        {
            var history = Store.Settings.RememberGames ? GameHistory.Load() : new();
            var games = GamesToShow(Store.Settings.PinnedGames, history);
            var week = GameHistory.Stats(TimeSpan.FromDays(7), history);
            WeekShort = week.Total < TimeSpan.FromMinutes(1) ? "" : L.F($"{GameHistory.Duration(week.Total)} this week");
            ShowGames(games, WeekShort.Length > 0 && week.TopGame is { } top && games.Count > 1 ? L.F($"{WeekShort}, mostly {Trim(HomeGame.ShortName(top), 22)}") : WeekShort);
        }
        catch (Exception ex)
        {
            Logger.Error("HomePage::RefreshGames", ex);
            ShowGames(Array.Empty<HomeGame>(), "");
        }
    }

    /// <summary>Every pinned game, or none could be unpinned; the last ones played take the places left, and a few come after a full page of pins.</summary>
    internal static List<HomeGame> GamesToShow(IEnumerable<PinnedGame> pins, List<PlayedGame> history)
    {
        var universes = GameHistory.Universes(history);
        long GameOf(PlayedGame visit) => GameHistory.GameOf(visit.PlaceId, visit.UniverseId, universes);
        var pinned = new List<HomeGame>();
        var games = new HashSet<long>();
        foreach (var pin in pins)
        {
            long game = GameHistory.GameOf(pin.PlaceId, pin.UniverseId, universes);
            games.Add(game);
            pinned.Add(new HomeGame(history.FirstOrDefault(g => GameOf(g) == game) ?? new PlayedGame { PlaceId = pin.PlaceId, UniverseId = pin.UniverseId, Name = pin.Name, IconUrl = pin.IconUrl }, true) { Place = pin.PlaceId });
        }
        var recent = GameHistory.Recent(MostGames + pinned.Count, history).Where(g => !games.Contains(GameOf(g))).Select(g => new HomeGame(g, false) { Place = GameHistory.EntryPlace(g, history) });
        return pinned.Concat(recent.Take(pinned.Count < MostGames ? MostGames - pinned.Count : RecentAfterPins)).ToList();
    }

    private void TogglePin(HomeGame game)
    {
        Store.Settings.PinnedGames.RemoveAll(p => p.PlaceId == game.Place || (p.UniverseId is { } universe && universe == game.Info.UniverseId));
        if (!game.Pinned)
            Store.Settings.PinnedGames.Insert(0, new PinnedGame { PlaceId = game.Place, UniverseId = game.Info.UniverseId, Name = game.Info.Name, IconUrl = game.Info.IconUrl });
        Store.SaveSettings();
        RefreshGames();
    }

    /// <summary>Everything else that can be done with a game: on a right click, and on its "..." button.</summary>
    protected MenuFlyout MenuFor(HomeGame home)
    {
        var game = home.Info;
        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        void Add(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        Add(L.T("Play"), () => Play(home));
        // The same server is only worth trying while it may still be up, and only public ones take a server id.
        if (game.Kind == ServerKind.Public && game.JobId is { } job && DateTime.UtcNow - (game.LeftAt ?? game.JoinedAt) < TimeSpan.FromHours(6))
            Add(L.T("Rejoin the same server"), () => _window.LaunchRoblox(ServerBrowser.JoinArgs(game.PlaceId, job)));
        Add(L.T("Choose a server…"), () => ChooseServer(home));
        Add(home.Pinned ? L.T("Unpin from Home") : L.T("Pin to Home"), () => TogglePin(home));
        Add(L.T("Open the game page"), () => Shell.Open(RobloxGames.GamePage(home.Place), _window));
        if (game.JoinedAt != default)
            Add(L.T("Remove from recent"), () =>
            {
                GameHistory.HideFromRecent(game.PlaceId);
                RefreshGames();
            });
        return menu;
    }

    private static string Trim(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    // ===== The notices =====

    private string? _updatedNotice;
    private SoberStatus? _sober;
    private string? _nvidiaWarning;
    private bool _isDefault = true;
    private int _shown;   // Which of the notices.

    /// <summary>Looks at Sober, the link handler and the GPU again, then says what there is to do.</summary>
    private async Task RefreshAsync()
    {
        try
        {
            _sober = await Sober.DetectAsync();
            _isDefault = !DesktopIntegration.IsInstalled || await DesktopIntegration.IsDefaultAsync();
            _nvidiaWarning = _sober.State == SoberState.Installed ? await Sober.CheckNvidiaAsync() : null;
        }
        catch (Exception ex)
        {
            Logger.Error("HomePage::Refresh", ex);
        }
        _window.ShowSober(_sober);
        _shown = 0;
        RefreshBanners();
    }

    private void RefreshBanners()
    {
        var banners = Banners().ToList();
        ShowBanner(banners.Count == 0 ? null : banners[_shown % banners.Count], Math.Max(0, banners.Count - 1));
    }

    /// <summary>What there is to say, what matters most first.</summary>
    private IEnumerable<HomeBanner> Banners()
    {
        if (_sober?.State == SoberState.NoFlatpak)
            yield return new(L.T("Sober needs Flatpak"), Distro.Current.InstallFlatpakCommand is null
                    ? L.T("Roblox runs on Linux through Sober, which comes from Flathub. First install the \"flatpak\" package with your distro's package manager.")
                    : L.F($"Roblox runs on Linux through Sober, which comes from Flathub. Install Flatpak on {Distro.Current.Name} first; this asks for your password."),
                L.T("Check again"), () => _ = RefreshAsync(), Distro.Current.InstallFlatpakCommand);
        else if (_sober?.State == SoberState.NotInstalled)
            yield return new(L.T("Install Sober to play"), L.T("It runs Roblox on Linux. Blox Code gets it from Flathub, for your user, without a password. About 1 GB the first time."),
                L.T("Install Sober"), InstallSober);

        if (_updatedNotice is { } version)
            yield return new(L.F($"Updated to v{version}"), L.T("You're on the new version."), NotesOf(version) is null ? L.T("Got it") : L.T("What's new"), async () =>
            {
                _updatedNotice = null;
                RefreshBanners();
                if (NotesOf(version) is { } noted)
                    await MessageDialog.ShowNotesAsync(_window, noted);
            });

        if (Store.State.SettingsLost != SettingsLoss.None)
            yield return new(L.T("Your settings file was damaged"), Store.State.SettingsLost == SettingsLoss.Copy
                ? L.T("Blox Code used its copy. See if the last thing you changed is still there.") : L.T("Everything is back to the defaults. A backup can bring your setup back, in Settings."), L.T("Got it"), () =>
            {
                Store.State.SettingsLost = SettingsLoss.None;
                Store.SaveState();
                RefreshBanners();
            });

        if (_nvidiaWarning is { } nvidia)
            yield return new(L.T("Sober may run without your NVIDIA GPU"), nvidia + L.T(" Updating Flatpak installs the matching extension."), Command: "flatpak update");

        if (!DesktopIntegration.IsInstalled)
            yield return DesktopIntegration.CanInstall
                ? new(L.T("Install Blox Code on this PC"), L.T("Then Roblox links open here, with an app menu entry and automatic updates."), L.T("Install"), () => _ = InstallAsync())
                : new(L.T("Running from a build folder"), L.T("Install from BloxCode-x86_64.AppImage to get the app menu entry, Roblox links and updates."));
        else if (!_isDefault)
            yield return new(L.T("Roblox links don't open here"), L.T("Something else opens them, usually Sober itself, so Fast Flags and mods only apply when you start from here."),
                L.T("Use Blox Code"), () => _ = RegisterAsync());
    }

    /// <summary>The next one of the notices that wait.</summary>
    protected void NextBanner()
    {
        _shown++;
        RefreshBanners();
    }

    /// <summary>Copies the command a notice shows, and says so on the button.</summary>
    protected async void CopyCommand(Button button, string command) =>
        button.Content = await Shell.CopyAsync(_window, command) ? L.T("Copied") : L.T("Copy failed");

    /// <summary>The version, if there are notes of it to show.</summary>
    private static Version? NotesOf(string version) =>
        Version.TryParse(version, out var v) && ReleaseNotes.For(v) is not null ? v : null;

    private async void InstallSober()
    {
        if (!await MessageDialog.AskAsync(_window, L.T("Install Sober?"),
                L.F($"Blox Code will run:\n\n{Sober.InstallCommand}\n\nfor your user (no sudo). Sober's runtime is a large download the first time."),
                L.T("Install"), L.T("Cancel")))
            return;

        var window = LaunchWindow.ForSoberInstall(() => _ = RefreshAsync());
        await window.ShowDialog(_window);
        await RefreshAsync();
    }

    private async Task InstallAsync()
    {
        try
        {
            await DesktopIntegration.InstallAsync(App.Icon);
            await MessageDialog.ShowAsync(_window, L.T("Installed"),
                L.T("Blox Code is in your app menu now and opens Roblox links. You can delete the AppImage you downloaded."));
        }
        catch (Exception ex)
        {
            Logger.Error("HomePage::Install", ex);
            await MessageDialog.ShowAsync(_window, L.T("Couldn't finish"), SafeFile.Explain(ex));
        }
        _window.RefreshFooter();
        await RefreshAsync();
    }

    private async Task RegisterAsync()
    {
        try
        {
            await DesktopIntegration.RegisterSchemesAsync();
        }
        catch (Exception ex)
        {
            Logger.Error("HomePage::Register", ex);
            await MessageDialog.ShowAsync(_window, L.T("Couldn't finish"), SafeFile.Explain(ex));
        }
        await RefreshAsync();
    }
}

/// <summary>A notice on Home: what happened or can be done, and the button or the shell command that does it.</summary>
public sealed record HomeBanner(string Title, string Text, string? Action = null, Action? Act = null, string? Command = null);
