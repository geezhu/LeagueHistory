using League.Controls;
using League.Models;
using League.Tests.Support;

namespace League.Tests.Controls;

/// <summary>What the timer above the teams says in each state of the game clock.</summary>
[Trait("Category", "UI")]
public class GameTimerLabelTests
{
    [Theory]
    [InlineData(GameClockState.Idle, null, "")]
    [InlineData(GameClockState.Waiting, null, "对局时间  --:--")]
    [InlineData(GameClockState.Running, 754.0, "对局时间  12:34")]
    [InlineData(GameClockState.Ended, 1265.0, "本局用时  21:05")]
    public void Describe_EachState_SaysWhatThePlayerShouldRead(GameClockState state, double? seconds, string expected)
    {
        TimeSpan? elapsed = seconds is double value ? TimeSpan.FromSeconds(value) : null;

        Assert.Equal(expected, GameTimerLabel.Describe(state, elapsed));
    }

    [Fact]
    public void Describe_ARunningClockWithoutATime_ShowsNothing()
    {
        Assert.Equal("", GameTimerLabel.Describe(GameClockState.Running, null));
    }

    [Fact]
    public void Label_WithoutAGame_IsHidden()
    {
        UiHost.Run(_ =>
        {
            using var label = new GameTimerLabel(new GameClock());

            Assert.False(label.Visible);
        });
    }

    [Fact]
    public void Label_ARunningGame_ShowsItsTime()
    {
        UiHost.Run(_ =>
        {
            var clock = new GameClock(() => 0);
            clock.Begin();
            clock.Sync(754);
            using var label = new GameTimerLabel(clock);

            Assert.Equal(("对局时间  12:34", true), (label.Text, label.Visible));
        });
    }
}
