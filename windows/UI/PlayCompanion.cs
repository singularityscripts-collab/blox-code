using System.Windows.Threading;
using BloxCode.Core;

namespace BloxCode.UI;

/// <summary>
/// The Tools page's things that follow the game second by second: the bar over it and its sound.
/// Lives in the process that stays while Roblox runs, on the interface's thread.
/// </summary>
public sealed class PlayCompanion : IDisposable
{
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
    private readonly PcNow _pc = new();
    private readonly HashSet<int> _set = new();   // The players whose volume was set, to what it says below.
    private int? _volume;
    private readonly HashSet<int> _silenced = new();
    private bool _owed = Tools.Current.MutedNow;   // Muted by a run that ended before it could undo it.
    private PlayBar? _bar;
    private static readonly TimeSpan ListEvery = TimeSpan.FromSeconds(3);
    private List<int> _players = new();
    private int _front;
    private DateTime _listedAt;

    public PlayCompanion()
    {
        _timer.Tick += (_, _) =>
        {
            try { Tick(Tools.Current); }
            catch (Exception ex) { Logger.Warn("PlayCompanion::Tick", ex.Message); }
        };
        _timer.Start();
    }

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
        if (pid != _front || DateTime.UtcNow - _listedAt >= ListEvery)
            (_players, _front, _listedAt) = (MultiInstance.PlayerIds(), pid, DateTime.UtcNow);
        var players = _players;
        bool inFront = players.Contains(pid);
        if (sound)
            // The notes of the game opened over it are ours, and are still playing.
            Sound(data, players, inFront || pid == Environment.ProcessId);

        if (data.Bar.On && inFront && FixedWindows.Inside(window) is { } game)
        {
            var playing = ActivityWatcher.Playing;
            var texts = PlayBar.Texts(data.Bar, DateTime.Now, playing is null ? null : DateTime.UtcNow - playing.JoinedAt, _pc.Cpu(), PcNow.Memory(), PcNow.Battery());
            if (texts.Count > 0)
            {
                _bar ??= new PlayBar();
                _bar.Say(texts);
                if (!_bar.IsVisible)
                    _bar.Show();
                _bar.PlaceIn(game, data.Bar.Corner);
                return;
            }
        }
        _bar?.Hide();
    }

    private void Sound(ToolsData data, List<int> players, bool playing)
    {
        if (_volume != data.RobloxVolume)
        {
            _volume = data.RobloxVolume;
            _set.Clear();
        }
        // Each player once: moved by hand in Windows' mixer afterwards, it stays where it was put.
        if (_volume is { } volume)
            foreach (int player in players)
                if (!_set.Contains(player) && Audio.SetVolume(new[] { player }, volume / 100f))
                    _set.Add(player);

        if (data.MuteInBackground && !playing)
            Silence(players);
        else
            Unsilence(players);
    }

    private void Silence(List<int> players)
    {
        // Each one, as windows opened later make their sound later. No sound from it yet: tried again in a second.
        foreach (int player in players.Where(p => !_silenced.Contains(p)))
        {
            // Noted first: a crash in between must not leave Roblox silent for good.
            if (!Tools.Current.MutedNow && !Tools.Update(d => d.MutedNow = true))
                return;
            if (Audio.SetMuted(new[] { player }, true))
                _silenced.Add(player);
        }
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
        _bar?.Close();
        Unsilence(MultiInstance.PlayerIds());
    }
}
