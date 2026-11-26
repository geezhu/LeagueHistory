using League.Clients;
using League.Models;

namespace League.Services;

/// <summary>
/// Keeps a <see cref="GameClock"/> in step with the game: the phase from the client says when a game begins and ends,
/// and while it runs the game client's own time is read every few seconds. It owns the reading loop and stops it when
/// the game ends, the next queue starts or the service is disposed.
/// </summary>
public sealed class GameTimerService : IDisposable
{
    private readonly Func<CancellationToken, Task<double>> _readTime;
    private readonly TimeSpan _interval;
    private readonly object _gate = new();
    private CancellationTokenSource? _reading;
    private bool _disposed;

    public GameTimerService(Func<CancellationToken, Task<double>>? readTime = null, TimeSpan? interval = null)
    {
        Clock = new GameClock();
        _interval = interval ?? TimeSpan.FromSeconds(3);
        if (readTime != null)
        {
            _readTime = readTime;
            return;
        }

        var live = new LiveMatchClient();
        _readTime = async token => (await live.GetAsync(token)).Time;
        _ownedClient = live;
    }

    private readonly LiveMatchClient? _ownedClient;

    public GameClock Clock { get; }

    /// <summary>
    /// A game begins, ends or is left behind by the next queue. Lobby and no phase change nothing: the clock keeps the
    /// last game's final time until the next one starts.
    /// </summary>
    public void OnPhase(string phase)
    {
        switch (phase)
        {
            case "GameStart" or "InProgress" or "Reconnect":
                Clock.Begin();
                StartReading();
                break;
            case "EndOfGame" or "PreEndOfGame" or "WaitingForStats":
                StopReading();
                Clock.End();
                break;
            case "Matchmaking" or "ReadyCheck" or "ChampSelect":
                StopReading();
                Clock.Reset();
                break;
        }
    }

    private void StartReading()
    {
        lock (_gate)
        {
            if (_disposed || _reading != null)
            {
                return;
            }

            _reading = new CancellationTokenSource();
            _ = ReadLoopAsync(_reading.Token);
        }
    }

    private void StopReading()
    {
        lock (_gate)
        {
            _reading?.Cancel();
            _reading?.Dispose();
            _reading = null;
        }
    }

    private async Task ReadLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                double seconds = await _readTime(token);
                if (!token.IsCancellationRequested)
                {
                    Clock.Sync(seconds);
                    AppLog.Shared.State(LogCategory.Game, "game-timer", "对局计时：已读取游戏内时间");
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e)
            {
                // The game's own API is not up during loading and is gone once the game is closed; the clock keeps
                // counting from the last reading meanwhile. Only a change of state is recorded.
                AppLog.Shared.State(
                    LogCategory.Game,
                    "game-timer",
                    "对局计时：暂时读不到游戏内时间（" + e.GetType().Name + "）"
                );
            }

            try
            {
                await Task.Delay(_interval, token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
        }

        StopReading();
        _ownedClient?.Dispose();
    }
}
