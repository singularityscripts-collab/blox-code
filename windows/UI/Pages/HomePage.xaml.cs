using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using BloxCode.Core;

namespace BloxCode.UI.Pages;

public partial class HomePage : UserControl
{
    private readonly MainWindow _window;

    public HomePage(MainWindow window)
    {
        _window = window;
        InitializeComponent();
        Localizer.Apply(this);

        RefreshBanner();
        RefreshRecent();
        Loaded += (_, _) => Composer.Focus();
    }

    private string? _updatedNotice;

    private void RefreshBanner()
    {
        // Shown once, the first time the menu opens after a self-update.
        if (_updatedNotice is null && Store.State.JustUpdatedTo is { } version)
        {
            _updatedNotice = version;
            Store.State.JustUpdatedTo = null;
            Store.SaveState();
        }

        if (_updatedNotice is not null)
        {
            Banner.Visibility = Visibility.Visible;
            BannerTitle.Text = L.F($"Updated to v{_updatedNotice}");
            BannerText.Text = L.T("Blox Code reinstalled itself with the latest release.");
            BannerButton.Content = NotesFor(_updatedNotice) is null ? L.T("Got it") : L.T("What's new");
            DesktopShortcut.Visibility = DesktopShortcutLabel.Visibility = Visibility.Collapsed;
        }
        else if (!Installer.IsInstalled)
        {
            Banner.Visibility = Visibility.Visible;
            BannerTitle.Text = L.T("Blox Code isn't installed yet");
            BannerText.Text = L.T("Install it so roblox:// links open here, with Start menu shortcuts and an Apps & Features entry.");
            BannerButton.Content = L.T("Install");
        }
        else if (!Installer.IsDefaultLauncher)
        {
            string current = Installer.CurrentProtocolHandler() is { } cmd ? ExecutableName(cmd) : L.T("nothing");
            Banner.Visibility = Visibility.Visible;
            BannerTitle.Text = L.T("Roblox links don't open Blox Code");
            BannerText.Text = L.F($"roblox-player: is currently handled by {current}.");
            BannerButton.Content = L.T("Use Blox Code");
            DesktopShortcut.Visibility = DesktopShortcutLabel.Visibility = Visibility.Collapsed;
        }
        else if (!Store.State.ImportOffered && LauncherImport.Find().FirstOrDefault(s => s.Flags > 0 || s.Mods > 0) is { } source)
        {
            // Coming from Bloxstrap or a fork: offer its flags and mods once.
            _importSource = source;
            Banner.Visibility = Visibility.Visible;
            BannerTitle.Text = L.F($"Bring your {source.Name} setup");
            BannerText.Text = L.F($"{source.Flags} Fast Flags and {source.Mods} mod files found. {source.Name} stays as it is.");
            BannerButton.Content = L.T("Import");
            BannerDismiss.Visibility = Visibility.Visible;
            DesktopShortcut.Visibility = DesktopShortcutLabel.Visibility = Visibility.Collapsed;
        }
        else
        {
            Banner.Visibility = Visibility.Collapsed;
        }
    }

    private ImportSource? _importSource;

    private void OnBannerDismiss(object sender, RoutedEventArgs e)
    {
        Store.State.ImportOffered = true;
        Store.SaveState();
        _importSource = null;
        BannerDismiss.Visibility = Visibility.Collapsed;
        RefreshBanner();
    }

    private static (string Title, string Body)? NotesFor(string version) =>
        Version.TryParse(version, out var v) ? ReleaseNotes.For(v) : null;

    private static string ExecutableName(string command)
    {
        var match = Regex.Match(command, "\"([^\"]+\\.exe)\"|(\\S+\\.exe)", RegexOptions.IgnoreCase);
        return match.Success ? Path.GetFileName(match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value) : command;
    }

    private void OnBannerAction(object sender, RoutedEventArgs e)
    {
        if (_updatedNotice is not null)
        {
            if (NotesFor(_updatedNotice) is { } notes)
                MessageDialog.Show(_window, L.F($"What's new in v{_updatedNotice}") + (notes.Title.Length > 0 ? $" — {notes.Title}" : ""), notes.Body);
            DesktopShortcut.Visibility = DesktopShortcutLabel.Visibility = Visibility.Visible;
            _updatedNotice = null;
            Banner.Visibility = Visibility.Collapsed;
            RefreshBanner();
            return;
        }

        if (_importSource is { } source)
        {
            if (BehaviourPage.RunImport(_window, source))
            {
                _importSource = null;
                BannerDismiss.Visibility = Visibility.Collapsed;
                RefreshBanner();
            }
            return;
        }

        try
        {
            if (!Installer.IsInstalled)
            {
                Installer.Install(DesktopShortcut.IsChecked == true);
                MessageDialog.Show(_window, L.T("Installed"), L.T("Blox Code now opens Roblox links. You can launch it from the Start menu."));
            }
            else
            {
                Installer.RegisterProtocols();
            }
        }
        catch (Exception ex)
        {
            Logger.Error("HomePage::OnBannerAction", ex);
            MessageDialog.Show(_window, L.T("Couldn't finish"), ex.Message);
        }

        RefreshBanner();
        _window.RefreshFooter();
    }

    /// <summary>The last games played, as cards that jump straight back in, and this week's play time.</summary>
    private void RefreshRecent()
    {
        // The recent games are a nicety: whatever is wrong with them must never keep the menu from opening.
        try
        {
            ShowRecent();
        }
        catch (Exception ex)
        {
            Logger.Error("HomePage::RefreshRecent", ex);
            RecentSection.Visibility = Visibility.Collapsed;
        }
    }

    private void ShowRecent()
    {
        var history = Store.Settings.RememberGames ? GameHistory.Load() : new();
        // Pinned games first (two rows at most), then the latest ones played, filling at least one row.
        var pinned = Store.Settings.PinnedGames.Take(8)
            .Select(p => (Game: history.FirstOrDefault(g => g.PlaceId == p.PlaceId) ?? new PlayedGame { PlaceId = p.PlaceId, Name = p.Name, IconUrl = p.IconUrl }, Pinned: true))
            .ToList();
        var recent = GameHistory.Recent(8, history).Where(g => pinned.All(p => p.Game.PlaceId != g.PlaceId))
            .Select(g => (Game: g, Pinned: false));
        var cards = pinned.Concat(recent).Take(Math.Max(4, Math.Min(8, pinned.Count + (pinned.Count % 4 == 0 ? 0 : 4 - pinned.Count % 4)))).ToList();
        RecentSection.Visibility = cards.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        RecentTitle.Text = pinned.Count > 0 ? L.T("games") : L.T("recent");
        RecentGames.Children.Clear();
        foreach (var (game, isPinned) in cards)
            RecentGames.Children.Add(GameCard(game, isPinned));

        var week = GameHistory.Stats(TimeSpan.FromDays(7), history);
        StatsText.Text = week.Total < TimeSpan.FromMinutes(1)
            ? ""
            : L.F($"{GameHistory.Duration(week.Total)} this week") + (week.TopGame is { } top && cards.Count > 1 ? L.F($" · mostly {Trim(GameHistory.PlainName(top), 22)}") : "");
    }

    private void ChooseServer(long placeId, string name)
    {
        var browser = new ServerBrowserWindow(_window, placeId, GameHistory.PlainName(name));
        browser.ShowDialog();
        if (browser.Choice is { } args)
            _window.LaunchRoblox(args);
    }

    private void TogglePin(PlayedGame game, bool pinned)
    {
        Store.Settings.PinnedGames.RemoveAll(p => p.PlaceId == game.PlaceId);
        if (!pinned)
            Store.Settings.PinnedGames.Insert(0, new PinnedGame { PlaceId = game.PlaceId, Name = game.Name, IconUrl = game.IconUrl });
        Store.SaveSettings();
        RefreshRecent();
        JumpLists.Refresh();
    }

    /// <summary>Pins the game of the link in the bar, without having to play it first.</summary>
    private async void OnPinLink(object sender, RoutedEventArgs e)
    {
        if (RobloxLink.PlaceIdOf(Composer.Text) is not { } placeId)
            return;
        PinLinkButton.IsEnabled = false;
        ComposerHint.Text = L.T("Looking the game up…");
        GameInfo? game = null;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            game = await RobloxGames.GetAsync(App.Http, placeId, null, timeout.Token);
        }
        catch (OperationCanceledException) { }
        PinLinkButton.IsEnabled = true;
        if (game is null)
        {
            ComposerHint.Text = L.T("Couldn't find that game. Check the link and your connection.");
            return;
        }
        TogglePin(new PlayedGame { PlaceId = placeId, Name = game.Name, IconUrl = game.IconUrl }, pinned: false);
        Composer.Clear();
        ComposerHint.Text = L.F($"{Trim(GameHistory.PlainName(game.Name), 40)} is pinned to Home");
    }

    private async Task CreateShortcutAsync(PlayedGame game)
    {
        try
        {
            string path = await GameShortcuts.CreateAsync(App.Http, game.PlaceId, game.Name, game.IconUrl);
            MessageDialog.Show(_window, L.T("Shortcut created"), L.F($"\"{Path.GetFileNameWithoutExtension(path)}\" is on your desktop. It opens the game through Blox Code, with your mods and its graphics."));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            Logger.Error("HomePage::CreateShortcut", ex);
            MessageDialog.Show(_window, L.T("Couldn't create the shortcut"), ex.Message);
        }
    }

    /// <summary>
    /// "Graphics for this game": one of the presets or a saved profile, used whenever this game
    /// starts, or the usual flags. Applies to that launch only; the flags set elsewhere stay.
    /// </summary>
    private MenuItem GraphicsMenu(long placeId)
    {
        string? current = GameProfiles.ChoiceFor(placeId);
        var root = new MenuItem { Header = GameProfiles.Describe(current) is { } d ? L.F($"Graphics for this game: {d}") : L.T("Graphics for this game") };

        MenuItem Item(string header, string? choice)
        {
            var item = new MenuItem { Header = header, IsCheckable = true, IsChecked = current == choice };
            item.Click += (_, _) =>
            {
                GameProfiles.Set(placeId, choice);
                RefreshRecent();
            };
            return item;
        }

        root.Items.Add(Item(L.T("My usual flags"), null));
        foreach (var preset in Enum.GetValues<GraphicsPreset>().Where(p => p != GraphicsPreset.Auto))
            root.Items.Add(Item($"{GraphicsPresetText.Name(preset)} — {GraphicsPresetText.Short(preset)}", GameProfiles.PresetPrefix + preset));
        foreach (string profile in Store.Settings.FastFlagProfiles.Keys.OrderBy(k => k, StringComparer.CurrentCultureIgnoreCase))
            root.Items.Add(Item(L.F($"Profile: {profile}"), GameProfiles.ProfilePrefix + profile));
        return root;
    }

    private static string Trim(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    private Button GameCard(PlayedGame game, bool pinned)
    {
        var icon = new Border { Height = 118, CornerRadius = new CornerRadius(12), Margin = new Thickness(0, 0, 0, 10) };
        icon.SetResourceReference(Border.BackgroundProperty, "Brush.SurfaceAlt");
        if (game.IconUrl is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            try
            {
                var image = new System.Windows.Media.Imaging.BitmapImage();
                image.BeginInit();
                image.UriSource = uri;
                image.DecodePixelWidth = 224;
                image.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                image.EndInit();
                icon.Background = new System.Windows.Media.ImageBrush(image) { Stretch = System.Windows.Media.Stretch.UniformToFill };
            }
            catch (Exception ex)
            {
                Logger.Warn("HomePage::GameCard", ex.Message);
            }
        }

        var name = new TextBlock { Text = GameHistory.PlainName(game.Name), FontSize = 13, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
        // A pinned game that was never played (or left the history) has no time to show.
        string whenText = game.JoinedAt == default ? L.T("pinned") : $"{GameHistory.Ago(game.LeftAt ?? game.JoinedAt)} · {GameHistory.Duration(game.Played)}";
        if (pinned && game.JoinedAt != default)
            whenText = L.T("pinned · ") + whenText;
        var when = new TextBlock { Text = whenText, Margin = new Thickness(0, 3, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        when.SetResourceReference(StyleProperty, "Text.Mono");

        var card = new Button
        {
            Content = new StackPanel { Children = { icon, name, when } },
            Padding = new Thickness(6),
            Margin = new Thickness(0),
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Top,
            ToolTip = L.F($"Play {game.Name}") + (game.Creator is { Length: > 0 } by ? L.F($" by {by}") : "")
                + (GameProfiles.Describe(GameProfiles.ChoiceFor(game.PlaceId)) is { } graphics ? L.F($"\nGraphics: {graphics}") : ""),
        };
        card.SetResourceReference(StyleProperty, "Button.Base");
        // Flat until hovered: just the game's icon, its name and when it was played
        card.Background = System.Windows.Media.Brushes.Transparent;
        card.BorderBrush = System.Windows.Media.Brushes.Transparent;
        card.SetResourceReference(TagProperty, "Brush.Hover");
        card.Click += (_, _) => _window.LaunchRoblox($"roblox://experiences/start?placeId={game.PlaceId}");

        var menu = new ContextMenu();
        var play = new MenuItem { Header = L.T("Play") };
        play.Click += (_, _) => _window.LaunchRoblox($"roblox://experiences/start?placeId={game.PlaceId}");
        menu.Items.Add(play);
        // The same server is only worth trying while it may still be up, and only public ones take a server id.
        if (game.Kind == ServerKind.Public && game.JobId is { } job && DateTime.UtcNow - (game.LeftAt ?? game.JoinedAt) < TimeSpan.FromHours(6))
        {
            var rejoin = new MenuItem { Header = L.T("Rejoin the same server") };
            rejoin.Click += (_, _) => _window.LaunchRoblox($"roblox://experiences/start?placeId={game.PlaceId}&gameInstanceId={job}");
            menu.Items.Add(rejoin);
        }
        var servers = new MenuItem { Header = L.T("Choose a server…") };
        servers.Click += (_, _) => ChooseServer(game.PlaceId, game.Name);
        menu.Items.Add(servers);
        menu.Items.Add(GraphicsMenu(game.PlaceId));
        var pin = new MenuItem { Header = pinned ? L.T("Unpin from Home") : L.T("Pin to Home") };
        pin.Click += (_, _) => TogglePin(game, pinned);
        menu.Items.Add(pin);
        var shortcut = new MenuItem { Header = L.T("Create a desktop shortcut") };
        shortcut.Click += async (_, _) => await CreateShortcutAsync(game);
        menu.Items.Add(shortcut);
        var page = new MenuItem { Header = L.T("Open the game page") };
        page.Click += (_, _) => Process.Start(new ProcessStartInfo(RobloxGames.GamePage(game.PlaceId)) { UseShellExecute = true });
        menu.Items.Add(page);
        var forget = new MenuItem { Header = L.T("Remove from recent") };
        forget.Click += (_, _) => { GameHistory.Forget(game.PlaceId); RefreshRecent(); JumpLists.Refresh(); };
        menu.Items.Add(forget);
        card.ContextMenu = menu;
        return card;
    }

    private void OnComposerChanged(object sender, TextChangedEventArgs e)
    {
        bool empty = Composer.Text.Trim().Length == 0;
        bool valid = RobloxLink.ToLaunchArgs(Composer.Text) is not null;
        SendButton.IsEnabled = empty || valid;
        PinLinkButton.Visibility = RobloxLink.PlaceIdOf(Composer.Text) is { } place && Store.Settings.PinnedGames.All(p => p.PlaceId != place)
            ? Visibility.Visible : Visibility.Collapsed;
        ComposerHint.Text = empty
            ? L.T("Enter to launch · empty opens Roblox")
            : valid ? L.T("Enter to join this experience") : L.T("That doesn't look like a Roblox game link");
    }

    /// <summary>Focused, the bar firms up and gets an accent line along its bottom, like Windows' search box.</summary>
    private void OnComposerFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        bool focused = Composer.IsKeyboardFocusWithin;
        Bar.SetResourceReference(Border.BackgroundProperty, focused ? "Brush.SurfaceAlt" : "Brush.Surface");
        if (focused)
        {
            Bar.BorderThickness = new Thickness(1, 1, 1, 2);
            Bar.SetResourceReference(Border.BorderBrushProperty, "Brush.Accent");
        }
        else
        {
            Bar.BorderThickness = new Thickness(1);
            Bar.SetResourceReference(Border.BorderBrushProperty, "Brush.BorderStrong");
        }
    }

    private void OnComposerKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            OnSend(sender, e);
    }

    private void OnSend(object sender, RoutedEventArgs e)
    {
        if (Composer.Text.Trim().Length == 0)
            _window.LaunchRoblox();
        else if (RobloxLink.ToLaunchArgs(Composer.Text) is { } args)
            _window.LaunchRoblox(args);
    }

    private void OnOpenStudio(object sender, RoutedEventArgs e) => _window.LaunchStudio();

    private void OnReinstall(object sender, RoutedEventArgs e)
    {
        if (!MessageDialog.Ask(_window, L.T("Reinstall Roblox?"), L.T("Blox Code will re-download and re-extract Roblox the next time it launches."), L.T("Reinstall now"), L.T("Cancel")))
            return;
        Store.State.ForceReinstall = true;
        Store.SaveState();
        _window.LaunchRoblox();
    }
}
