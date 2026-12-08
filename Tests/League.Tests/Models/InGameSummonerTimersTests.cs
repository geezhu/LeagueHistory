using System.Drawing;
using League.Models;
using Xunit;

namespace League.Tests.Models;

public sealed class InGameSummonerTimersTests
{
    [Theory]
    [InlineData("SummonerFlash", "CLASSIC", 11, 300)]
    [InlineData("SummonerFlash", "ARAM", 12, 176)]
    [InlineData("SummonerFlash", "KIWI", 12, 176)]
    [InlineData("SummonerExhaust", "ARAM", 12, 171)]
    [InlineData("SummonerFlash", "URF", 11, 75)]
    public void EffectiveCooldown_AppliesModeHasteAndOverrides(string spell, string mode, int map, double expected)
    {
        double actual = InGameSummonerTimers.EffectiveCooldown(spell, mode, map);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Toggle_StartsCountsDownAndTogglesOffOnSecondClick()
    {
        var timers = new InGameSummonerTimers();

        bool started = timers.Toggle("enemy-1", 0, gameTime: 600, cooldownSeconds: 176);
        double remainingAt610 = timers.RemainingSeconds("enemy-1", 0, gameTime: 610);
        bool cancelled = timers.Toggle("enemy-1", 0, gameTime: 615, cooldownSeconds: 176);
        double remainingAfterCancel = timers.RemainingSeconds("enemy-1", 0, gameTime: 615);

        Assert.True(started);
        Assert.Equal(166, remainingAt610);
        Assert.False(cancelled);
        Assert.Equal(0, remainingAfterCancel);
    }

    [Fact]
    public void BuildChatSummary_FormatsActiveEnemyCooldowns()
    {
        var timers = new InGameSummonerTimers();
        timers.Toggle("enemy-1", 0, gameTime: 600, cooldownSeconds: 176);
        var enemies = new[]
        {
            new InGameEnemySpellRow(
                "enemy-1",
                "梦魇",
                11,
                [new InGameEnemySpellSlot(0, "SummonerFlash", "闪现", 176, 156)],
                [],
                string.Empty
            ),
        };

        string summary = timers.BuildChatSummary(enemies, gameTime: 620);

        Assert.Equal("敌方技能冷却：梦魇闪现 12:56(剩156s)", summary);
    }

    [Fact]
    public void BuildAugmentsChatMessage_OrdersByWinRateDescending()
    {
        var badges = new[]
        {
            new InGameAugmentBadge(1002, "利维坦", 0.514, 0.06, 2000, false, new Rectangle(0, 0, 100, 20)),
            new InGameAugmentBadge(1001, "狂妄", 0.572, 0.08, 4000, true, new Rectangle(0, 0, 100, 20)),
        };

        string text = InGameOverlayDrawerState.BuildAugmentsChatMessage(badges, "梦魇");

        Assert.Equal("【海克斯】梦魇：狂妄(OP 57.2%) / 利维坦(T2 51.4%)", text);
    }
}
