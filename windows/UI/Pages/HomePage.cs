using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BloxCode.Core;

namespace BloxCode.UI.Pages;

/// <summary>
/// What Home does: the games, the pasted link and the notices. Each style draws it its own way
/// (<see cref="HomeManual"/>, <see cref="HomeFase"/>).
/// </summary>
public abstract class HomePage : UserControl
{
    private const int MostGames = 8, RecentAfterPins = 4;
    private readonly MainWindow _window;
    private IReadOnlyList<HomeGame> _games = Array.Empty<HomeGame>();

    protected HomePage(MainWindow window)
    {
        _window = window;
        Focusable = false;
        PreviewKeyDown += OnPasteAnywhere;
    }

    /// <summary>The page for the style on screen.</summary>
    public static HomePage For(MainWindow window) => ThemeManager.IsLevel ? new HomeFase(window) : new HomeManual(window);

    /// <summary>The whole window's, for a page that lays itself out from the bottom of it.</summary>
    protected double WindowHeight => (_window.Content as FrameworkElement)?.ActualHeight ?? 0;

    /// <summary>Called by the style's page once its XAML is loaded.</summary>
    protected void Start()
    {
        Localizer.Apply(this);
        LinkBox.TextChanged += (_, _) => RefreshLink();
        LinkBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
                OnLinkEnter();
        };
        PinLink.Click += OnPinLink;
        RefreshBanner();
        RefreshGames();
        RefreshLink();
        Loaded += (_, _) => FirstFocus.Focus();
    }

    // ===== What a style's page provides =====

    protected abstract TextBox LinkBox { get; }
    /// <summary>The line about the link: wrong, being looked up, pinned.</summary>
    protected abstract TextBlock LinkNote { get; }
    protected abstract Button PinLink { get; }
    protected abstract UIElement FirstFocus { get; }

    protected abstract void ShowGames(IReadOnlyList<HomeGame> games, string week);

    /// <summary>This week's play time without the game's name, for when all of it doesn't fit.</summary>
    protected string WeekShort { get; private set; } = "";
    protected abstract void ShowBanner(HomeBanner? banner);
    /// <summary>The link changed: see <see cref="Link"/>.</summary>
    protected abstract void ShowLink();
    protected abstract void OnLinkEnter();

    // ===== The link =====

    protected enum LinkState { Empty, Valid, Wrong }

    protected LinkState Link { get; private set; }

    private void RefreshLink()
    {
        Link = LinkBox.Text.Trim().Length == 0 ? LinkState.Empty : RobloxLink.ToLaunchArgs(LinkBox.Text) is not null ? LinkState.Valid : LinkState.Wrong;
        PinLink.Visibility = RobloxLink.PlaceIdOf(LinkBox.Text) is { } place && Store.Settings.PinnedGames.All(p => p.PlaceId != place)
            ? Visibility.Visible : Visibility.Collapsed;
        Look.SetError(LinkBox, Link == LinkState.Wrong);
        Note(Link == LinkState.Wrong ? L.T("That doesn't look like the link of a Roblox game.") : "", wrong: true);
        ShowLink();
    }

    private void Note(string text, bool wrong = false)
    {
        bool news = LinkNote.Text != text;   // It comes again with every letter of a link still being written.
        LinkNote.Text = text;
        Motion.Show(LinkNote, text.Length > 0, atOnce: true);
        if (news)
            LinkNote.Announce();
        LinkNote.SetResourceReference(TextBlock.ForegroundProperty, wrong ? "Brush.Danger" : "Brush.TextMuted");
    }

    /// <summary>Ctrl+V outside the field, with the link of a game copied, fills the field.</summary>
    private void OnPasteAnywhere(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.V || Keyboard.Modifiers != ModifierKeys.Control || LinkBox.IsKeyboardFocusWithin)
            return;
        string text;
        try
        {
            text = Clipboard.ContainsText() ? Clipboard.GetText().Trim() : "";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return;   // Another program is holding the clipboard.
        }
        if (text.Length is 0 or > 2000 || RobloxLink.ToLaunchArgs(text) is null)
            return;
        LinkBox.Text = text;
        LinkBox.CaretIndex = text.Length;
        LinkBox.Focus();
        e.Handled = true;
    }

    /// <summary>Pins the game of the link in the field, without having to play it first.</summary>
    private async void OnPinLink(object sender, RoutedEventArgs e)
    {
        if (RobloxLink.PlaceIdOf(LinkBox.Text) is not { } placeId)
            return;
        PinLink.Visibility = Visibility.Collapsed;
        Note(L.T("Looking the game up…"));
        string asked = LinkBox.Text;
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
            PinLink.Visibility = Visibility.Visible;
            Note(L.T("Couldn't find that game. Check the link and your connection."), wrong: true);
            return;
        }
        TogglePin(new HomeGame(new PlayedGame { PlaceId = placeId, UniverseId = game.UniverseId, Name = game.Name, IconUrl = game.IconUrl }, Pinned: false));
        LinkBox.Clear();
        Note(L.F($"{Trim(HomeGame.ShortName(game.Name), 40)} is pinned to Home"));
    }

    // ===== Playing =====

    protected void OpenRoblox() => _window.LaunchRoblox();

    protected void Play(HomeGame game) => _window.LaunchRoblox($"roblox://experiences/start?placeId={game.Place}");

    /// <summary>Opens the game of the link in the field, if it is one.</summary>
    protected void PlayLink()
    {
        if (RobloxLink.ToLaunchArgs(LinkBox.Text) is { Length: > 0 } args)
            _window.LaunchRoblox(args);
    }

    private void ChooseServer(long placeId, string name)
    {
        var browser = new ServerBrowserWindow(_window, placeId, GameHistory.PlainName(name));
        browser.ShowDialog();
        if (browser.Choice is { } args)
            _window.LaunchRoblox(args);
    }

    // ===== The games =====

    /// <summary>The pinned games, then the last ones played, and this week's play time.</summary>
    private void RefreshGames()
    {
        // The games are a nicety: whatever is wrong with them must never keep the menu from opening.
        try
        {
            var history = Store.Settings.RememberGames ? GameHistory.Load() : new();
            _games = GamesToShow(Store.Settings.PinnedGames, history);

            var week = GameHistory.Stats(TimeSpan.FromDays(7), history);
            WeekShort = week.Total < TimeSpan.FromMinutes(1) ? "" : L.F($"{GameHistory.Duration(week.Total)} this week");
            string time = WeekShort.Length == 0 ? ""
                : week.TopGame is { } top && _games.Count > 1
                    ? L.F($"{GameHistory.Duration(week.Total)} this week, mostly {Trim(HomeGame.ShortName(top), 22)}")
                    : WeekShort;
            ShowGames(_games, time);
        }
        catch (Exception ex)
        {
            Logger.Error("HomePage::RefreshGames", ex);
            _games = Array.Empty<HomeGame>();
            ShowGames(_games, "");
        }
    }

    /// <summary>Every pinned game, or none could be unpinned; the last ones played take the places left, and a few come after a full page of pins.</summary>
    public static List<HomeGame> GamesToShow(IEnumerable<PinnedGame> pins, List<PlayedGame> history)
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
        JumpLists.Refresh();
    }

    private async Task CreateShortcutAsync(HomeGame game)
    {
        try
        {
            string path = await GameShortcuts.CreateAsync(App.Http, game.Place, game.Info.Name, game.Info.IconUrl);
            MessageDialog.Show(_window, L.T("Shortcut created"), L.F($"\"{Path.GetFileNameWithoutExtension(path)}\" is on your desktop. It opens the game through Blox Code, with your mods and its graphics."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            Logger.Error("HomePage::CreateShortcut", ex);
            MessageDialog.Show(_window, L.T("Couldn't create the shortcut"), SafeFile.Explain(ex));
        }
    }

    /// <summary>Everything else that can be done with a game: on a right click, and on its "..." button.</summary>
    protected ContextMenu MenuFor(HomeGame home)
    {
        var game = home.Info;
        var menu = new ContextMenu();
        void Add(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        Add(L.T("Play"), () => Play(home));
        // The same server is only worth trying while it may still be up, and only public ones take a server id.
        if (game.Kind == ServerKind.Public && game.JobId is { } job && DateTime.UtcNow - (game.LeftAt ?? game.JoinedAt) < TimeSpan.FromHours(6))
            Add(L.T("Rejoin the same server"), () => _window.LaunchRoblox($"roblox://experiences/start?placeId={game.PlaceId}&gameInstanceId={job}"));
        Add(L.T("Choose a server…"), () => ChooseServer(home.Place, game.Name));
        menu.Items.Add(GraphicsMenu(home.Place));
        Add(home.Pinned ? L.T("Unpin from Home") : L.T("Pin to Home"), () => TogglePin(home));
        Add(L.T("Create a desktop shortcut"), async () => await CreateShortcutAsync(home));
        Add(L.T("Open the game page"), () => Shell.Open(RobloxGames.GamePage(home.Place)));
        // A pinned game that was never played isn't among them.
        if (game.JoinedAt != default)
            Add(L.T("Remove from recent"), () =>
            {
                GameHistory.HideFromRecent(game.PlaceId);
                RefreshGames();
                JumpLists.Refresh();
            });
        return menu;
    }

    /// <summary>
    /// "Graphics for this game": one of the presets or a saved profile, used whenever this game
    /// starts, or the usual flags. Applies to that launch only; the flags set elsewhere stay.
    /// </summary>
    private MenuItem GraphicsMenu(long placeId)
    {
        string? current = GameProfiles.ChoiceFor(placeId);
        var root = new MenuItem { Header = Plain(GameProfiles.Describe(current) is { } d ? L.F($"Graphics for this game: {d}") : L.T("Graphics for this game")) };

        MenuItem Item(string header, string? choice)
        {
            var item = new MenuItem { Header = Plain(header), IsCheckable = true, IsChecked = current == choice };
            item.Click += (_, _) =>
            {
                GameProfiles.Set(placeId, choice);
                RefreshGames();
            };
            return item;
        }

        root.Items.Add(Item(L.T("My usual flags"), null));
        foreach (var preset in Enum.GetValues<GraphicsPreset>().Where(p => p != GraphicsPreset.Auto))
            root.Items.Add(Item($"{GraphicsPresetText.Name(preset)}: {GraphicsPresetText.Short(preset)}", GameProfiles.PresetPrefix + preset));
        foreach (string profile in Store.Settings.FastFlagProfiles.Keys.OrderBy(k => k, StringComparer.CurrentCultureIgnoreCase))
            root.Items.Add(Item(L.F($"Profile: {profile}"), GameProfiles.ProfilePrefix + profile));
        return root;
    }

    /// <summary>A menu takes one "_" as the mark of a shortcut key and hides it; a profile may have one in its name.</summary>
    private static string Plain(string header) => header.Replace("_", "__");

    private static string Trim(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    // ===== The notice =====

    private string? _updatedNotice;
    private ImportSource? _importSource;

    private void RefreshBanner()
    {
        // Shown once, the first time the menu opens after a self-update.
        if (_updatedNotice is null && Store.State.JustUpdatedTo is { } version)
        {
            _updatedNotice = version;
            Store.State.JustUpdatedTo = null;
            Store.SaveState();
        }
        _importSource = null;
        ShowBanner(Banner());
    }

    private HomeBanner? Banner()
    {
        if (_updatedNotice is { } version)
            return new(L.F($"Updated to v{version}"), L.T("You're on the new version."), NotesOf(version) is null ? L.T("Got it") : L.T("What's new"));
        if (Store.State.SettingsLost != SettingsLoss.None)
            return new(L.T("Your settings file was damaged"), Store.State.SettingsLost == SettingsLoss.Copy
                ? L.T("Blox Code used its copy. See if the last thing you changed is still there.") : L.T("Everything is back to the defaults. A backup can bring your setup back, in Settings."), L.T("Got it"));
        if (!Installer.IsInstalled)
            return new(L.T("Install Blox Code on this PC"), L.T("Then Roblox links open here."), L.T("Install"), AsksIcon: true);
        if (!Installer.IsDefaultLauncher)
            return new(L.T("Roblox links don't open here"),
                Installer.CurrentProtocolHandler() is { } command ? L.F($"{ProgramName(command)} opens them today.") : L.T("No program opens them today."),
                L.T("Use Blox Code"));
        if (!Store.State.ImportOffered && LauncherImport.Find().FirstOrDefault(s => s.Flags > 0 || s.Mods > 0) is { } source)
        {
            // Coming from Bloxstrap or a fork: offer its flags and mods once.
            _importSource = source;
            string flags = source.Flags == 1 ? L.T("1 Fast Flag") : L.F($"{source.Flags} Fast Flags");
            string mods = source.Mods == 1 ? L.T("1 mod") : L.F($"{source.Mods} mods");
            return new(L.F($"Bring your things from {source.Name}"), L.F($"{flags} and {mods}. {source.Name} stays as it is."), L.T("Import"), CanWait: true);
        }
        return null;
    }

    /// <summary>The version, if there are notes of it to show.</summary>
    private static Version? NotesOf(string version) =>
        Version.TryParse(version, out var v) && ReleaseNotes.For(v) is not null ? v : null;

    /// <summary>The program in a command line, as people know it: "Bloxstrap", "Roblox".</summary>
    private static string ProgramName(string command)
    {
        var match = Regex.Match(command, "\"([^\"]+)\\.exe\"|(\\S+)\\.exe", RegexOptions.IgnoreCase);
        string name = match.Success ? Path.GetFileName(match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value) : command;
        return name.StartsWith("RobloxPlayer", StringComparison.OrdinalIgnoreCase) ? "Roblox" : name;
    }

    /// <summary>"Not now" on the offer to import.</summary>
    protected void DismissBanner()
    {
        Store.State.ImportOffered = true;
        Store.SaveState();
        RefreshBanner();
    }

    /// <summary>The notice's button.</summary>
    protected void AcceptBanner(bool desktopIcon)
    {
        if (_updatedNotice is { } version)
        {
            if (NotesOf(version) is { } noted)
                MessageDialog.ShowNotes(_window, noted);
            _updatedNotice = null;
            RefreshBanner();
            return;
        }
        if (Store.State.SettingsLost != SettingsLoss.None)
        {
            Store.State.SettingsLost = SettingsLoss.None;
            Store.SaveState();
            RefreshBanner();
            return;
        }
        if (_importSource is { } source)
        {
            if (BehaviourPage.RunImport(_window, source))
                RefreshBanner();
            return;
        }

        try
        {
            if (!Installer.IsInstalled)
            {
                Installer.Install(desktopIcon);
                MessageDialog.Show(_window, L.T("Installed"), L.T("Blox Code now opens Roblox links. You can launch it from the Start menu."));
            }
            else
            {
                Installer.RegisterProtocols();
            }
        }
        catch (Exception ex)
        {
            Logger.Error("HomePage::AcceptBanner", ex);
            MessageDialog.Show(_window, L.T("Couldn't finish"), SafeFile.Explain(ex));
        }
        RefreshBanner();
        _window.RefreshFooter();
    }
}

/// <summary>A notice on Home: what happened or can be done, and the button that does it.</summary>
/// <param name="AsksIcon">Installing: also asks whether to put an icon on the desktop.</param>
/// <param name="CanWait">Has a "Not now".</param>
public sealed record HomeBanner(string Title, string Text, string Action, bool AsksIcon = false, bool CanWait = false);
