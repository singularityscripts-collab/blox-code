using System.Net;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>
/// The public servers of one game, to pick one before joining (by players or ping). Closes with the
/// chosen launch link in <see cref="Choice"/>.
/// </summary>
public partial class ServerBrowserWindow : Window
{
    private static readonly string PingNote = L.K("Ping is the server's own, an average for its players. You see where a server is once you join.");

    private readonly long _placeId;
    private readonly List<ServerInfo> _servers = new();
    private readonly bool _ready;
    private string? _cursor;
    private ServerSort _sort;   // The order the servers here came in: a cursor only works with its own.
    private CancellationTokenSource _cts = new();
    private bool _loading;

    /// <summary>The launch link for the server that was picked; null when closed without joining.</summary>
    public string? Choice { get; private set; }

    public ServerBrowserWindow() : this(0, "") { }

    public ServerBrowserWindow(long placeId, string gameName)
    {
        _placeId = placeId;
        InitializeComponent();
        Localizer.Apply(this);
        _ready = true;
        GameText.Text = gameName;
        Opened += async (_, _) => await LoadAsync(reset: true);
        Closed += (_, _) => _cts.Cancel();
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
                Close();
        };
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
        RetryButton.IsVisible = false;
        Waiting.IsVisible = _servers.Count == 0;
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
            string problem = ex is HttpRequestException { StatusCode: HttpStatusCode.TooManyRequests }
                ? L.T("Roblox asked us to slow down. Try again in a minute.")
                : ex is OperationCanceledException ? L.T("Roblox took too long to answer. Try again.")
                : ex is HttpRequestException { StatusCode: { } status } ? L.F($"Roblox answered with an error ({(int)status}). Try again in a while.")
                : ex is HttpRequestException or IOException ? L.T("No connection. Check your internet and try again.")
                : L.T("Roblox's answer didn't make sense. Try again in a while.");
            // With servers already listed the message goes below them, and "Load more" is the way to try again.
            (_servers.Count == 0 ? StatusText : NoteText).Text = problem;
            RetryButton.IsVisible = _servers.Count == 0;
        }
        finally
        {
            // A load that a newer one replaced must not unlock the button for it.
            if (ct == _cts.Token)
            {
                _loading = Waiting.IsVisible = false;
                MoreButton.IsEnabled = true;
            }
        }
    }

    private void Render()
    {
        var shown = SortPing.IsChecked == true ? _servers.OrderBy(s => s.Ping ?? int.MaxValue)
            : SortEmpty.IsChecked == true ? _servers.OrderBy(s => s.Playing)
            : _servers.OrderByDescending(s => s.Playing);

        using var rows = Motion.Rebuilding(ServerList, row => row.Tag, new Vector(12, 0));
        ServerList.Children.Clear();
        ServerList.Children.AddRange(shown.Select(Row));
        StatusText.Text = _servers.Count == 0 ? L.T("No public server with room right now.") : "";
        CountText.Text = _servers.Count switch { 0 => "", 1 => L.T("1 server"), var n => L.F($"{n} servers") };
        MoreButton.IsVisible = _cursor is not null;
    }

    private Control Row(ServerInfo server)
    {
        var join = new Button { Content = L.T("Join"), Theme = Res.Theme("Button.Secondary"), VerticalAlignment = VerticalAlignment.Center };
        join.Click += (_, _) =>
        {
            Choice = ServerBrowser.JoinArgs(_placeId, server);
            Close();
        };
        DockPanel.SetDock(join, Dock.Right);
        string count = L.F($"{server.Playing} / {server.MaxPlayers} players");
        AutomationProperties.SetName(join, $"{L.T("Join")}, {count}" + (server.Ping is { } ms ? $", {ms} ms" : ""));   // Which of them, for who hears a list of "Join".

        // Players, as a number and a thin bar of how full it is.
        var players = new StackPanel
        {
            Width = 170, Margin = new Thickness(0, 0, 24, 0), VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = count, Theme = Res.Theme("Text.H2") },
                new Meter((double)server.Playing / server.MaxPlayers) { Margin = new Thickness(0, 6, 0, 0) },
            },
        };
        DockPanel.SetDock(players, Dock.Left);

        var details = new TextBlock
        {
            Text = (server.Ping is { } ping ? L.F($"{ping} ms") : L.T("ping ?")) + L.F($", {Math.Round(server.Fps):0} FPS"),
            Theme = Res.Theme("Text.Muted"), VerticalAlignment = VerticalAlignment.Center,
        };

        var line = new Border { Tag = server.Id, Child = new DockPanel { Children = { join, players, details } }, Height = 56, BorderThickness = new Thickness(0, 0, 0, 1) };
        Res.BindBrush(line, Border.BorderBrushProperty, "Brush.Border");
        return line;
    }

    private async void OnSortChanged(object? sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not RadioButton { IsChecked: true })
            return;
        // Avalonia says that one was chosen before it lets go of the one before; with both checked the order was the old one's.
        foreach (var choice in new[] { SortFull, SortEmpty, SortPing })
            choice.IsChecked = choice == sender;
        // Players sort on Roblox's side (its order decides which servers come first); ping sorts what's loaded.
        if (sender == SortPing && _servers.Count > 0)
            Render();
        else
            await LoadAsync(reset: true);
    }

    private async void OnRetry(object? sender, RoutedEventArgs e) => await LoadAsync(reset: _servers.Count == 0);

    private async void OnMore(object? sender, RoutedEventArgs e) => await LoadAsync(reset: false);
}
