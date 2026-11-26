using League.Models;
using League.Services;

namespace League.Tests.Services;

/// <summary>
/// The service that keeps the clock in step with the game. The game client is a stub that answers from a queue, and
/// every wait is a signal the stub raises when it is asked, so no test sleeps.
/// </summary>
public class GameTimerServiceTests
{
    private static readonly TimeSpan Quick = TimeSpan.FromMilliseconds(5);

    /// <summary>Answers each reading with the next time (or failure) and tells the test when it was read.</summary>
    private sealed class StubGame
    {
        private readonly Queue<Func<double>> _answers = new();
        private readonly SemaphoreSlim _read = new(0);
        public int Reads { get; private set; }

        public StubGame Answer(double seconds)
        {
            _answers.Enqueue(() => seconds);
            return this;
        }

        public StubGame Fail()
        {
            _answers.Enqueue(() => throw new HttpRequestException("the game is not up"));
            return this;
        }

        public Task<double> ReadAsync(CancellationToken token)
        {
            Reads++;
            _read.Release();
            // Once the queue runs dry the stub keeps repeating the last good answer's silence: it fails.
            return Task.FromResult(_answers.Count > 0 ? _answers.Dequeue()() : throw new HttpRequestException("none"));
        }

        public async Task WaitForReadsAsync(int count)
        {
            for (int i = 0; i < count; i++)
            {
                await _read.WaitAsync(TimeSpan.FromSeconds(10));
            }
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "the condition never became true");
            await Task.Delay(2);
        }
    }

    [Fact]
    public async Task OnPhase_InProgress_ReadsTheGameTimeIntoTheClock()
    {
        var game = new StubGame().Answer(754);
        using var service = new GameTimerService(game.ReadAsync, Quick);

        service.OnPhase("InProgress");
        await WaitUntilAsync(() => service.Clock.State == GameClockState.Running);

        Assert.True(service.Clock.Elapsed >= TimeSpan.FromSeconds(754));
    }

    [Fact]
    public async Task OnPhase_ReadingsThatFail_LeaveTheClockCountingFromTheLastOne()
    {
        var game = new StubGame().Answer(100).Fail().Fail();
        using var service = new GameTimerService(game.ReadAsync, Quick);

        service.OnPhase("InProgress");
        await game.WaitForReadsAsync(3);

        Assert.Equal(GameClockState.Running, service.Clock.State);
    }

    [Fact]
    public async Task OnPhase_Reconnect_KeepsTheLoopOfTheGameThatWasRunning()
    {
        var game = new StubGame().Answer(100);
        using var service = new GameTimerService(game.ReadAsync, Quick);
        service.OnPhase("InProgress");
        await WaitUntilAsync(() => service.Clock.State == GameClockState.Running);

        service.OnPhase("Reconnect");

        Assert.Equal(GameClockState.Running, service.Clock.State);
    }

    [Fact]
    public async Task OnPhase_EndOfGame_KeepsTheFinalTimeAndStopsReading()
    {
        var game = new StubGame().Answer(1200);
        using var service = new GameTimerService(game.ReadAsync, Quick);
        service.OnPhase("InProgress");
        await WaitUntilAsync(() => service.Clock.State == GameClockState.Running);

        service.OnPhase("EndOfGame");
        int readsAtTheEnd = game.Reads;
        await Task.Delay(50);

        Assert.Equal((GameClockState.Ended, readsAtTheEnd), (service.Clock.State, game.Reads));
    }

    [Fact]
    public async Task OnPhase_LobbyAfterTheEnd_KeepsTheFinalTime()
    {
        var game = new StubGame().Answer(1200);
        using var service = new GameTimerService(game.ReadAsync, Quick);
        service.OnPhase("InProgress");
        await WaitUntilAsync(() => service.Clock.State == GameClockState.Running);
        service.OnPhase("EndOfGame");

        service.OnPhase("Lobby");

        Assert.Equal(GameClockState.Ended, service.Clock.State);
    }

    [Theory]
    [InlineData("Matchmaking")]
    [InlineData("ReadyCheck")]
    [InlineData("ChampSelect")]
    public async Task OnPhase_ANewQueue_ClearsTheLastGame(string phase)
    {
        var game = new StubGame().Answer(1200);
        using var service = new GameTimerService(game.ReadAsync, Quick);
        service.OnPhase("InProgress");
        await WaitUntilAsync(() => service.Clock.State == GameClockState.Running);
        service.OnPhase("EndOfGame");

        service.OnPhase(phase);

        Assert.Equal(GameClockState.Idle, service.Clock.State);
    }

    [Fact]
    public void OnPhase_AnUnrelatedPhase_DoesNothing()
    {
        var game = new StubGame();
        using var service = new GameTimerService(game.ReadAsync, Quick);

        service.OnPhase("Lobby");

        Assert.Equal((GameClockState.Idle, 0), (service.Clock.State, game.Reads));
    }

    [Fact]
    public async Task Dispose_StopsTheReading()
    {
        var game = new StubGame().Answer(100);
        var service = new GameTimerService(game.ReadAsync, Quick);
        service.OnPhase("InProgress");
        await WaitUntilAsync(() => service.Clock.State == GameClockState.Running);

        service.Dispose();
        await Task.Delay(30);
        int reads = game.Reads;
        await Task.Delay(50);

        Assert.Equal(reads, game.Reads);
    }

    [Fact]
    public async Task OnPhase_AfterDispose_StartsNothing()
    {
        var game = new StubGame();
        var service = new GameTimerService(game.ReadAsync, Quick);
        service.Dispose();

        service.OnPhase("InProgress");
        await Task.Delay(30);

        Assert.Equal(0, game.Reads);
    }
}
