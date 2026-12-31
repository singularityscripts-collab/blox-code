using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Threading;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>
/// The Tools page's things that follow the game: the bar over it and its sound. The numbers change once a second; when the
/// game's window moves, or another one comes to the front, Windows says so and nothing waits for the clock.
/// Lives in the process that stays while Roblox runs, on the interface's thread.
/// </summary>
public sealed class PlayCompanion : IDisposable
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private readonly PcNow _pc = new();
    private readonly HashSet<SoundSlider> _set = new();   // The ones whose volume was set, to what it says below.
    private int? _volume;
    private readonly HashSet<SoundSlider> _silenced = new();
    private bool _owed = Tools.Current.MutedNow;   // Muted by a run that ended before it could undo it.
    private PlayBar? _bar;
    private static readonly TimeSpan ListEvery = TimeSpan.FromSeconds(3);
    private List<int> _players = new();
    private int _front;
    private DateTime _listedAt;
    private IntPtr _game;    // The Roblox window that was in front last: the bar stays with it.
    private int _gamePid;
    private bool _ticking;
    private readonly WhenChanged _onFront, _onMoved;   // Kept: Windows calls them for as long as the hooks live.
    private readonly IntPtr _frontHook;
    private IntPtr _movedHook;

    public PlayCompanion()
    {
        _timer.Tick += (_, _) => Look();
        _onFront = (_, _, _, _, _, _, _) => _timer.Dispatcher.BeginInvoke(Look);
        _onMoved = (_, _, window, thing, _, _, _) =>
        {
            if (window == _game && thing == 0 && _bar is { IsVisible: true })
                Stick();
        };
        _frontHook = SetWinEventHook(0x3, 0x3, IntPtr.Zero, _onFront, 0, 0, 0);   // FOREGROUND
        _timer.Start();
    }

    private void Look()
    {
        if (_ticking)
            return;   // Asking about the sound lets other messages in.
        _ticking = true;
        try { Tick(Tools.Current); }
        catch (Exception ex) { Logger.Warn("PlayCompanion::Tick", ex.Message); }
        finally { _ticking = false; }
    }

    /// <summary>Puts the bar where the game is now; false when the game isn't on the screen.</summary>
    private bool Stick()
    {
        if (_bar is null || FixedWindows.Seen(_game) is not { } inside)
        {
            _bar?.Hide();
            return false;
        }
        _bar.PlaceIn(_game, inside, Tools.Current.Bar.Corner);
        return true;
    }

    private void Follow(IntPtr window, int pid)
    {
        _game = window;
        if (pid == _gamePid)
            return;
        if (_movedHook != IntPtr.Zero)
            UnhookWinEvent(_movedHook);
        _gamePid = pid;
        _movedHook = pid == 0 ? IntPtr.Zero : SetWinEventHook(0x800B, 0x800B, IntPtr.Zero, _onMoved, pid, 0, 0);   // LOCATIONCHANGE
    }

    /// <summary>The boxes Roblox shows its errors in are its windows too, but not the game.</summary>
    private static bool IsBox(IntPtr window)
    {
        var name = new StringBuilder(16);
        _ = GetClassName(window, name, name.Capacity);
        return name.ToString() == "#32770";
    }

    private delegate void WhenChanged(IntPtr hook, uint what, IntPtr window, int thing, int child, uint thread, uint time);

    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WhenChanged call, int pid, int thread, uint how);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr window, StringBuilder name, int size);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr window, uint which);

    private void Tick(ToolsData data)
    {
        bool sound = data.MuteInBackground || data.RobloxVolume is not null || _silenced.Count > 0 || _owed;
        if (!data.Bar.On && !sound)
        {
            _bar?.Hide();
            return;
        }
        var (window, pid) = FixedWindows.Foreground();
        // Asking Windows for its whole list of programs is most of what a round costs: only when another window came to the front, or now and then.
        bool again = pid != _front || DateTime.UtcNow - _listedAt >= ListEvery;
        if (again)
            (_players, _front, _listedAt) = (MultiInstance.PlayerIds(), pid, DateTime.UtcNow);
        var players = _players;
        bool inFront = players.Contains(pid);
        if (sound)
            // The notes of the game opened over it are ours, and are still playing.
            Sound(data, players, inFront || pid == Environment.ProcessId, again);

        if (inFront && GetAncestor(window, 3) is var whole && !IsBox(whole))   // ROOTOWNER
            Follow(whole, pid);
        else if (_gamePid != 0 && !players.Contains(_gamePid))
            Follow(IntPtr.Zero, 0);
        if (data.Bar.On && _game != IntPtr.Zero && FixedWindows.Seen(_game) is not null)
        {
            var playing = ActivityWatcher.Playing;
            var texts = PlayBar.Texts(data.Bar, DateTime.Now, playing is null ? null : DateTime.UtcNow - playing.JoinedAt, _pc.Cpu(), PcNow.Memory(), PcNow.Battery());
            if (texts.Count > 0)
            {
                _bar ??= new PlayBar();
                _bar.Say(texts);
                if (!_bar.IsVisible)
                    _bar.Show();
                Stick();
                return;
            }
        }
        _bar?.Hide();
    }

    /// <param name="again">Look at the players already done too: headphones plugged in during the game bring a slider of their own.</param>
    private void Sound(ToolsData data, List<int> players, bool playing, bool again)
    {
        if (_volume != data.RobloxVolume)
        {
            _volume = data.RobloxVolume;
            _set.Clear();
        }
        // Each slider once: moved by hand in Windows' mixer afterwards, it stays where it was put.
        if (_volume is { } volume && Due(players, _set, again) is { Count: > 0 } due)
            Audio.SetVolume(due, volume / 100f, _set);

        if (data.MuteInBackground && !playing)
            Silence(Due(players, _silenced, again));
        else
            Unsilence(players);
    }

    /// <summary>The players to look at: windows opened later make their sound later. No sound from one yet: tried again in a second.</summary>
    private static List<int> Due(List<int> players, HashSet<SoundSlider> done, bool again) =>
        again ? players : players.Where(p => done.All(s => s.Program != p)).ToList();

    private void Silence(List<int> players)
    {
        // Noted first: a crash in between must not leave Roblox silent for good.
        if (players.Count > 0 && (Tools.Current.MutedNow || Tools.Update(d => d.MutedNow = true)))
            Audio.SetMuted(players, true, _silenced);
    }

    private void Unsilence(List<int> players)
    {
        if ((_silenced.Count == 0 && !_owed) || players.Count == 0 || !Audio.SetMuted(players, false))
            return;
        _silenced.Clear();
        _owed = false;
        Tools.Update(d => d.MutedNow = false);
    }

    /// <summary>Puts the sound back and takes the bar away.</summary>
    public void Dispose()
    {
        _timer.Stop();
        UnhookWinEvent(_frontHook);
        Follow(IntPtr.Zero, 0);
        _bar?.Close();
        Unsilence(MultiInstance.PlayerIds());
    }
}
