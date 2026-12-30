namespace BloxCode.Core;

/// <summary>
/// "Time for a break?": counts continuous play (any game, any window) and says when another
/// <paramref name="every"/> has gone by. Ten minutes without a game starts the count over, so a
/// quick restart or a teleport doesn't. The PC asleep with the game open counts as without one.
/// </summary>
public sealed class BreakReminder(TimeSpan every)
{
    public static readonly TimeSpan Pause = TimeSpan.FromMinutes(10);

    /// <summary>May change in the middle of a game: what was already played counts.</summary>
    public TimeSpan Every { get; set; } = every;

    private DateTime? _since;
    private DateTime? _idleSince;
    private DateTime? _last;
    private int _reminded;

    /// <summary>Call regularly; true when it is time to remind, with how long play has gone on.</summary>
    public bool Tick(bool playing, DateTime now, out TimeSpan played)
    {
        played = TimeSpan.Zero;

        // Asked every few seconds: this long without a call is the PC asleep, not somebody playing.
        if (now - _last >= Pause)
        {
            _since = null;
            _reminded = 0;
        }
        _last = now;

        if (!playing)
        {
            _idleSince ??= now;
            if (now - _idleSince >= Pause)
            {
                _since = null;
                _reminded = 0;
            }
            return false;
        }

        _idleSince = null;
        _since ??= now;
        played = now - _since.Value;
        if (Every <= TimeSpan.Zero)
            return false;
        int due = (int)(played / Every);
        bool remind = due > _reminded;
        // Also when it went down, by a longer stretch: the next one is counted with that.
        _reminded = due;
        return remind;
    }
}
