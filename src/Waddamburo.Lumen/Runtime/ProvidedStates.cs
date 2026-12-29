namespace Waddamburo.Lumen.Runtime;

/// <summary>
/// States told together, tick after tick, to every movie on stage (<see cref="LumenPlayer.Publish(ProvidedStates)"/>):
/// filled anew each tick, its version moves on only when a value differs from the last fill's. For states outside a play
/// (WdName.Scope "play" is not one).
/// </summary>
public sealed class ProvidedStates
{
    private readonly List<(string Name, LumenHostValue Value, int Drum)> _states = [];
    private int _filled;

    internal IReadOnlyList<(string Name, LumenHostValue Value, int Drum)> All => _states;

    /// <summary>Which fill's values these are; the same number as long as they stay the same.</summary>
    public int Version { get; private set; }

    /// <summary>Starts a fill.</summary>
    public void Begin() => _filled = 0;

    /// <summary>The fill's next state, as <see cref="LumenPlayer.Publish(string, LumenHostValue, int)"/> takes it.</summary>
    public void Add(string name, LumenHostValue value, int drum = 0)
    {
        var state = (name, value, drum);
        if (_filled == _states.Count)
            _states.Add(state);
        else if (_states[_filled] == state)
        {
            _filled++;
            return;
        }
        else
            _states[_filled] = state;
        _filled++;
        Version++;
    }

    /// <summary>Ends a fill: what the last one had beyond it goes.</summary>
    public void End()
    {
        if (_filled == _states.Count)
            return;
        _states.RemoveRange(_filled, _states.Count - _filled);
        Version++;
    }
}
