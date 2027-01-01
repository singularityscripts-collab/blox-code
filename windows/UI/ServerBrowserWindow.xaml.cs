using System.Net.Http;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>
/// The public servers of one game, to pick one before joining (by players or ping); Join launches
/// straight into it. Closes with the chosen launch link in <see cref="Choice"/>.
/// </summary>
public partial class ServerBrowserWindow : Window
{
    private readonly long _placeId;
    private readonly List<ServerInfo> _servers = new();
    private string? _cursor;
    private ServerSort _sort;   // The order the servers here came in: a cursor only works with its own.
    private static readonly string PingNote = L.K("Ping is the server's own, an average for its players. You see where a server is once you join.");
    private CancellationTokenSource _cts = new();
    private bool _loading;

    /// <summary>The launch link for the server that was picked; null when closed without joining.</summary>
    public string? Choice { get; private set; }

    public ServerBrowserWindow(Window? owner, long placeId, string gameName)
    {
        _placeId = placeId;
        InitializeComponent();
        Localizer.Apply(this);
        Owner = owner;
        if (owner is null)
            (WindowStartupLocation, Topmost, ShowInTaskbar) = (WindowStartupLocation.CenterScreen, true, true);   // Over the game it was opened from.
        ThemeManager.ApplyChrome(this);
        GameText.Text = gameName;
        Loaded += async (_, _) => await LoadAsync(reset: true);
        Closed += (_, _) => _cts.Cancel();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
    }

    private ServerSort ApiSort => SortEmpty.IsChecked == true ? ServerSort.FewestPlayers : ServerSort.MostPlayers;

    private async Task LoadAsync(bool reset)
    {
        if (_loading && !reset)
            return;
        if (reset)
        {
            _cts.Cancel();
            _cts = new CancellationTokenSource();
            _servers.Clear();
            _cursor = null;
            _sort = ApiSort;
            ServerList.Children.Clear();
        }
        var ct = _cts.Token;
        _loading = true;
        MoreButton.IsEnabled = false;
        RetryButton.Visibility = Visibility.Collapsed;
        StatusText.Text = _servers.Count == 0 ? L.T("Asking Roblox for servers…") : "";
        NoteText.Text = L.T(PingNote);
        try
        {
            var page = await ServerBrowser.GetAsync(App.Http, _placeId, _sort, _cursor, ct);
            if (ct.IsCancellationRequested)
                return;
            _servers.AddRange(page.Servers.Where(s => _servers.All(o => o.Id != s.Id)));
            _cursor = page.NextCursor;
            Render();
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        // IOException: the connection fell in the middle of the answer.
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidDataException or System.Text.Json.JsonException or OperationCanceledException)
        {
            Logger.Warn("ServerBrowserWindow::Load", ex.Message);
            string problem = ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests }
                ? L.T("Roblox asked us to slow down. Try again in a minute.")
                : ex is OperationCanceledException ? L.T("Roblox took too long to answer. Try again.")
                : ex is HttpRequestException { StatusCode: { } status } ? L.F($"Roblox answered with an error ({(int)status}). Try again in a while.")
                : ex is HttpRequestException or IOException ? L.T("No connection. Check your internet and try again.")
                : L.T("Roblox's answer didn't make sense. Try again in a while.");
            // With servers already listed the message goes below them, and "Load more" is the way to try again.
            var says = _servers.Count == 0 ? StatusText : NoteText;
            says.Text = problem;
            says.Announce();
            RetryButton.Visibility = _servers.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            // A load that a newer one replaced must not unlock the button for it.
            if (ct == _cts.Token)
            {
                _loading = false;
                MoreButton.IsEnabled = true;
            }
        }
    }

    private void Render()
    {
        IEnumerable<ServerInfo> shown = _servers;
        if (SortPing.IsChecked == true)
            shown = shown.OrderBy(s => s.Ping ?? int.MaxValue);
        else if (SortEmpty.IsChecked == true)
            shown = shown.OrderBy(s => s.Playing);
        else
            shown = shown.OrderByDescending(s => s.Playing);

        using var rows = Motion.Remake(ServerList);
        ServerList.Children.Clear();
        foreach (var server in shown)
            ServerList.Children.Add(Row(server));
        StatusText.Text = _servers.Count == 0 ? L.T("No public server with room right now.") : "";
        CountText.Text = _servers.Count switch { 0 => "", 1 => L.T("1 server"), var n => L.F($"{n} servers") };
        MoreButton.Visibility = _cursor is null ? Visibility.Collapsed : Visibility.Visible;
        (_servers.Count == 0 ? StatusText : CountText).Announce();
    }

    private UIElement Row(ServerInfo server)
    {
        var join = new Button { Content = L.T("Join"), VerticalAlignment = VerticalAlignment.Center };
        join.SetResourceReference(StyleProperty, "Button.Secondary");
        join.Click += (_, _) =>
        {
            Choice = ServerBrowser.JoinArgs(_placeId, server);
            Close();
        };
        DockPanel.SetDock(join, Dock.Right);

        // Players, as a number and a thin bar of how full it is.
        var count = new TextBlock { Text = L.F($"{server.Playing} / {server.MaxPlayers} players") };
        count.SetResourceReference(StyleProperty, "Text.H2");
        var full = new ProgressBar { Maximum = Math.Max(1, server.MaxPlayers), Value = server.Playing, Height = 4, Margin = new Thickness(0, 6, 0, 0), Focusable = false };
        full.SetResourceReference(StyleProperty, "Progress");
        var players = new StackPanel { Width = 170, Margin = new Thickness(0, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center, Children = { count, full } };
        DockPanel.SetDock(players, Dock.Left);

        var details = new TextBlock
        {
            Text = (server.Ping is { } ping ? L.F($"{ping} ms") : L.T("ping ?")) + L.F($", {Math.Round(server.Fps):0} FPS"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        details.SetResourceReference(StyleProperty, "Text.Muted");
        AutomationProperties.SetName(join, $"{L.T("Join")}, {count.Text}, {details.Text}");   // Which of them, for who hears a list of "Join".

        var line = new Border { Child = new DockPanel { Children = { join, players, details } }, Height = 56, BorderThickness = new Thickness(0, 0, 0, 1), Tag = server.Id };
        line.SetResourceReference(Border.BorderBrushProperty, "Brush.Border");
        return line;
    }

    private async void OnSortChanged(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded)
            return;
        // Players sort on Roblox's side (its order decides which servers come first); ping sorts what's loaded.
        if (sender == SortPing && _servers.Count > 0)
            Render();
        else
            await LoadAsync(reset: true);
    }

    private async void OnRetry(object sender, RoutedEventArgs e) => await LoadAsync(reset: _servers.Count == 0);

    private async void OnMore(object sender, RoutedEventArgs e) => await LoadAsync(reset: false);
}
