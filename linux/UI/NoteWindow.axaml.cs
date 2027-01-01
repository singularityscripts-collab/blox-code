using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BloxCode.Core;

namespace BloxCode.Linux.UI;

/// <summary>
/// The notes of one game, in a small window that can stay over it. Saved a moment after typing. The
/// settings window and the one opened with the game are different processes: each takes in what the
/// other wrote when it comes to the front.
/// </summary>
public partial class NoteWindow : Window
{
    private static readonly Dictionary<long, NoteWindow> Windows = new();

    private readonly long _placeId;
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private DateTime _written;
    private bool _changed, _loading, _unreadable, _warned;

    public NoteWindow() : this(new GameNote(), false) { }

    private NoteWindow(GameItem game, bool overGame)
    {
        _placeId = game.PlaceId;
        InitializeComponent();
        Localizer.Apply(this);
        Chrome.AddResizeGrips(this, Root);
        GameText.Text = GameHistory.PlainName(game.Game);
        NoteBox.MaxLength = GameNotes.MaxLength;
        OnTop.IsChecked = Topmost = overGame;
        // Beside the game, without taking the keyboard from it.
        ShowActivated = !overGame;
        if (overGame)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            if (Screens.Primary is { } screen)
                Position = new PixelPoint(screen.WorkingArea.Right - (int)((Width + 12) * screen.Scaling), screen.WorkingArea.Y + (int)(48 * screen.Scaling));
        }
        else
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

        Reload();
        _save.Tick += (_, _) => Save();
        Activated += (_, _) =>
        {
            if (!_changed && GameNotes.WrittenAt(_placeId) != _written)
                Reload();
        };
        Closing += (_, e) =>
        {
            Save();
            // The disk is full, or the file is held: it stays open once, to copy the text out.
            if (_changed && !_unreadable && !_warned)
                e.Cancel = _warned = true;
        };
        Closed += (_, _) =>
        {
            _save.Stop();   // Still trying, it would write this text over what a new window of the same notes saves.
            Windows.Remove(_placeId);
        };
        Loaded += (_, _) =>
        {
            if (!overGame)
                NoteBox.Focus();
        };
        // Like every other window here, and the only way out by keyboard: Tab writes one in the notes.
        KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Escape)
                Close();
        };
    }

    /// <summary>Opens a game's notes, or brings them forward when they already are open.</summary>
    public static NoteWindow Show(GameItem game, bool overGame = false)
    {
        if (Windows.TryGetValue(game.PlaceId, out var window))
        {
            if (!overGame)
            {
                if (window.WindowState == WindowState.Minimized)
                    window.WindowState = WindowState.Normal;
                window.Activate();
            }
            return window;
        }
        window = Windows[game.PlaceId] = new NoteWindow(game, overGame);
        window.Show();
        return window;
    }

    /// <summary>The notes were deleted: nothing to save on the way out.</summary>
    public static void Discard(long placeId)
    {
        if (!Windows.TryGetValue(placeId, out var window))
            return;
        window._changed = false;
        window.Close();
    }

    private void Reload()
    {
        _loading = true;
        try
        {
            (string text, _written) = GameNotes.Read(_placeId);
            NoteBox.Text = text;
            _unreadable = NoteBox.IsReadOnly = false;
            StatusText.Text = L.T("Saved by itself, on this PC.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn("NoteWindow::Reload", ex.Message);
            _unreadable = NoteBox.IsReadOnly = true;
            StatusText.Text = L.T("Couldn't read the notes. Close and open again.");
        }
        finally { _loading = false; }
    }

    private void OnTextChanged(object? sender, TextChangedEventArgs e)
    {
        if (_loading)
            return;
        _changed = true;
        _save.Stop();
        _save.Start();
    }

    private void Save()
    {
        _save.Stop();
        if (!_changed || _unreadable)
            return;
        try
        {
            _written = GameNotes.Write(_placeId, NoteBox.Text ?? "");
            _changed = false;
            StatusText.Text = L.T("Saved by itself, on this PC.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn("NoteWindow::Save", ex.Message);
            StatusText.Text = L.F($"Couldn't save: {SafeFile.Explain(ex)}");
            _save.Start();
        }
    }

    private void OnTopChanged(object? sender, RoutedEventArgs e) => Topmost = OnTop.IsChecked == true;
}
