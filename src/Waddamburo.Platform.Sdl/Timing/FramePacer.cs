using System.Diagnostics;

namespace Waddamburo.Platform.Sdl.Timing;

/// <summary>
/// When each frame is due on a screen that shows every frame, in order, for one refresh. Such a screen moves on evenly
/// however unevenly the frames are made, so what moves is placed by these times: one refresh apart, drawn towards the
/// clock by a small part of the difference at each. Where frames take longer than a refresh, and after a stall, a frame
/// is due when it starts.
/// </summary>
public sealed class FramePacer
{
    /// <summary>The part of the way back to the clock taken at each frame.</summary>
    private const int Pull = 16;

    /// <summary>The frames on time before their times are evened out again.</summary>
    private const int Settled = 20;

    private readonly long _refresh;
    private long _due;
    private int _onTime;

    /// <param name="refresh">The time between two refreshes, about: the pull makes up for what it is off by.</param>
    public FramePacer(TimeSpan refresh)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(refresh, TimeSpan.Zero);
        _refresh = (long)(refresh.TotalSeconds * Stopwatch.Frequency);
    }

    /// <summary>A frame starts at <paramref name="now"/> (Stopwatch): when it is due, on the same clock.</summary>
    public long Start(long now)
    {
        var due = _due + _refresh;
        var late = now - due;
        // A refresh and a half: the frame queued ahead covers one late start, and one refresh missed is made up for in
        // small steps.
        if (Math.Abs(late) > _refresh * 3 / 2)
        {
            _onTime = 0;
            return _due = Math.Max(now, _due);
        }
        if (_onTime < Settled)
        {
            // Not even yet (a scene's first frames, or a rate below the screen's): the clock itself.
            _onTime = Math.Abs(late) < _refresh / 2 ? _onTime + 1 : 0;
            return _due = Math.Max(now, _due);
        }
        return _due = due + late / Pull;
    }

    /// <summary>The next frame is due when it starts: the time until then was spent on something else.</summary>
    public void Restart() => (_due, _onTime) = (0, 0);
}
