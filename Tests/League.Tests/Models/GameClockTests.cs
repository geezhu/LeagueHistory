using League.Models;

namespace League.Tests.Models;

/// <summary>
/// The in-game clock: set by each reading from the game client, counting on between readings, kept at its final time
/// once the game ends. The local clock is a settable number here, so no test waits.
/// </summary>
public class GameClockTests
{
    private long _now;

    private GameClock Clock() => new(() => _now);

    [Fact]
    public void Elapsed_BeforeAnyGame_IsNothing()
    {
        Assert.Null(Clock().Elapsed);
    }

    [Fact]
    public void Elapsed_AGameThatHasBegunButNotBeenRead_IsStillNothing()
    {
        var clock = Clock();

        clock.Begin();

        Assert.Equal((GameClockState.Waiting, (TimeSpan?)null), (clock.State, clock.Elapsed));
    }

    [Fact]
    public void Elapsed_AfterAReading_IsThatTime()
    {
        var clock = Clock();
        clock.Begin();

        clock.Sync(754.5);

        Assert.Equal(TimeSpan.FromSeconds(754.5), clock.Elapsed);
    }

    [Fact]
    public void Elapsed_BetweenReadings_CountsOnTheLocalClock()
    {
        var clock = Clock();
        clock.Begin();
        _now = 10_000;
        clock.Sync(100);

        _now = 12_500;

        Assert.Equal(TimeSpan.FromSeconds(102.5), clock.Elapsed);
    }

    [Fact]
    public void Sync_ANewReading_ReplacesTheCountedTime()
    {
        var clock = Clock();
        clock.Begin();
        clock.Sync(100);
        _now = 5_000;

        clock.Sync(110);

        Assert.Equal(TimeSpan.FromSeconds(110), clock.Elapsed);
    }

    [Fact]
    public void Sync_WithoutAGame_IsIgnored()
    {
        var clock = Clock();

        clock.Sync(100);

        Assert.Equal(GameClockState.Idle, clock.State);
    }

    [Fact]
    public void Sync_ANegativeTime_IsIgnored()
    {
        var clock = Clock();
        clock.Begin();

        clock.Sync(-1);

        Assert.Equal(GameClockState.Waiting, clock.State);
    }

    [Fact]
    public void End_ARunningClock_KeepsItsFinalTime()
    {
        var clock = Clock();
        clock.Begin();
        clock.Sync(1200);
        _now = 4_000;

        clock.End();
        _now = 60_000;

        Assert.Equal((GameClockState.Ended, (TimeSpan?)TimeSpan.FromSeconds(1204)), (clock.State, clock.Elapsed));
    }

    [Fact]
    public void Sync_AfterTheGameEnded_DoesNotMoveTheFinalTime()
    {
        var clock = Clock();
        clock.Begin();
        clock.Sync(1200);
        clock.End();

        clock.Sync(1500);

        Assert.Equal(TimeSpan.FromSeconds(1200), clock.Elapsed);
    }

    [Fact]
    public void End_AGameThatNeverGotATime_LeavesNothingToShow()
    {
        var clock = Clock();
        clock.Begin();

        clock.End();

        Assert.Equal(GameClockState.Idle, clock.State);
    }

    [Fact]
    public void Begin_AfterAnEndedGame_StartsWaitingAgain()
    {
        var clock = Clock();
        clock.Begin();
        clock.Sync(1200);
        clock.End();

        clock.Begin();

        Assert.Equal((GameClockState.Waiting, (TimeSpan?)null), (clock.State, clock.Elapsed));
    }

    [Fact]
    public void Begin_AClockThatIsRunning_KeepsCounting()
    {
        var clock = Clock();
        clock.Begin();
        clock.Sync(300);

        clock.Begin();

        Assert.Equal(GameClockState.Running, clock.State);
    }

    [Fact]
    public void Reset_AnEndedClock_ShowsNothing()
    {
        var clock = Clock();
        clock.Begin();
        clock.Sync(1200);
        clock.End();

        clock.Reset();

        Assert.Equal((GameClockState.Idle, (TimeSpan?)null), (clock.State, clock.Elapsed));
    }

    [Theory]
    [InlineData(0, "00:00")]
    [InlineData(59.9, "00:59")]
    [InlineData(754, "12:34")]
    [InlineData(3599, "59:59")]
    [InlineData(3600, "1:00:00")]
    [InlineData(4505, "1:15:05")]
    public void Format_Time_IsMinutesAndSecondsWithHoursFromOne(double seconds, string expected)
    {
        Assert.Equal(expected, GameClock.Format(TimeSpan.FromSeconds(seconds)));
    }
}
