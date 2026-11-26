namespace League.Models;

public enum GameClockState
{
    /// <summary>No game to show.</summary>
    Idle,

    /// <summary>A game has begun but the game client has not told its time yet.</summary>
    Waiting,

    /// <summary>The time follows the game, counted forward between two readings.</summary>
    Running,

    /// <summary>The game is over; the clock keeps its final time.</summary>
    Ended,
}

/// <summary>
/// The in-game clock as the player sees it: each reading from the game client sets it, and between readings it keeps
/// counting on the local clock, so it also moves while the game client is closed or the reading fails. A reading that
/// arrives after the game ended or the clock was reset is ignored.
/// </summary>
public sealed class GameClock
{
    private readonly Func<long> _now;
    private readonly object _gate = new();
    private GameClockState _state;
    private double _anchorSeconds;
    private long _anchorAt;
    private double _finalSeconds;

    public GameClock(Func<long>? now = null) => _now = now ?? (() => Environment.TickCount64);

    public GameClockState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    /// <summary>The game's time now; null until the game client has given one.</summary>
    public TimeSpan? Elapsed
    {
        get
        {
            lock (_gate)
            {
                return _state switch
                {
                    GameClockState.Running => TimeSpan.FromSeconds(
                        _anchorSeconds + Math.Max(0, _now() - _anchorAt) / 1000d
                    ),
                    GameClockState.Ended => TimeSpan.FromSeconds(_finalSeconds),
                    _ => null,
                };
            }
        }
    }

    /// <summary>The game has begun. A clock that is already running or waiting is left alone.</summary>
    public void Begin()
    {
        lock (_gate)
        {
            if (_state is GameClockState.Idle or GameClockState.Ended)
            {
                _state = GameClockState.Waiting;
            }
        }
    }

    public void Sync(double gameSeconds)
    {
        lock (_gate)
        {
            if (_state is GameClockState.Waiting or GameClockState.Running && gameSeconds >= 0)
            {
                _anchorSeconds = gameSeconds;
                _anchorAt = _now();
                _state = GameClockState.Running;
            }
        }
    }

    /// <summary>The game is over: a running clock stops at its time, one that never got a time goes away.</summary>
    public void End()
    {
        lock (_gate)
        {
            if (_state == GameClockState.Running)
            {
                _finalSeconds = _anchorSeconds + Math.Max(0, _now() - _anchorAt) / 1000d;
                _state = GameClockState.Ended;
            }
            else if (_state == GameClockState.Waiting)
            {
                _state = GameClockState.Idle;
            }
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _state = GameClockState.Idle;
        }
    }

    /// <summary>Minutes and seconds, with hours once the game passes one.</summary>
    public static string Format(TimeSpan time)
    {
        int total = (int)time.TotalSeconds;
        return total >= 3600
            ? $"{total / 3600}:{total / 60 % 60:00}:{total % 60:00}"
            : $"{total / 60:00}:{total % 60:00}";
    }
}
