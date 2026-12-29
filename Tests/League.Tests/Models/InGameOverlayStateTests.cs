using System.Drawing;
using League.Models;
using Xunit;

namespace League.Tests.Models;

public sealed class InGameOverlayStateTests
{
    [Theory]
    [InlineData(0.562, "OP", "56.2%")]
    [InlineData(0.531, "T1", "53.1%")]
    [InlineData(0.505, "T2", "50.5%")]
    [InlineData(0.485, "T3", "48.5%")]
    [InlineData(0.465, "T4", "46.5%")]
    [InlineData(0.440, "T5", "44.0%")]
    public void AugmentBadge_WithWinRate_ComputesTierAndFormattedText(
        double winRate,
        string expectedTier,
        string expectedWinRate
    )
    {
        var badge = new InGameAugmentBadge(1001, "狂妄", winRate, 0.082, 5000, true, new Rectangle(100, 400, 240, 32));

        Assert.Equal(expectedTier, badge.Tier);
        Assert.Equal(expectedWinRate, badge.WinRateText);
        Assert.Equal($"{expectedTier} {expectedWinRate}", badge.Headline);
        Assert.Equal("选 8.2%", badge.PickRateText);
    }

    [Fact]
    public void AugmentBadge_WithoutWinRate_ReturnsFallbackText()
    {
        var badge = new InGameAugmentBadge(1001, "狂妄", null, null, null, false, new Rectangle(100, 400, 240, 32));

        Assert.Equal("—", badge.Tier);
        Assert.Equal("暂无统计", badge.WinRateText);
        Assert.Equal("暂无统计", badge.Headline);
        Assert.Equal(string.Empty, badge.PickRateText);
    }

    [Fact]
    public void DrawerState_DefenseSummary_FormatsPhysicalMagicShareAndAdvice()
    {
        var state = InGameOverlayDrawerState.Empty with
        {
            CurrentGold = 2450,
            EnemyPhysicalShare = 0.72,
            DefensePriority = LiveDefensePriority.Armor,
        };

        Assert.Equal("2,450 金", state.GoldText);
        Assert.Equal("物 72% / 法 28% · 建议优先护甲", state.DefenseSummary);
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(65.9, "1:05")]
    [InlineData(754.2, "12:34")]
    public void DrawerState_FormatClock_FormatsMinutesAndSeconds(double seconds, string expected)
    {
        string actual = InGameOverlayDrawerState.FormatClock(seconds);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(InGameQuickChatKind.Record, InGameQuickChatScope.Own, "record", new[] { "own" })]
    [InlineData(InGameQuickChatKind.Tier, InGameQuickChatScope.Enemy, "tier", new[] { "enemy" })]
    [InlineData(InGameQuickChatKind.Party, InGameQuickChatScope.Both, "party", new[] { "own", "enemy" })]
    [InlineData(InGameQuickChatKind.Mastery, InGameQuickChatScope.Enemy, "mastery", new[] { "enemy" })]
    [InlineData(InGameQuickChatKind.HardControls, InGameQuickChatScope.Enemy, "hardControls", new[] { "enemy" })]
    [InlineData(InGameQuickChatKind.Controls, InGameQuickChatScope.Both, "controls", new[] { "own", "enemy" })]
    [InlineData(InGameQuickChatKind.Composition, InGameQuickChatScope.Own, "composition", new[] { "own" })]
    [InlineData(InGameQuickChatKind.DeathStreak, InGameQuickChatScope.Both, "deathStreak", new[] { "own", "enemy" })]
    [InlineData(InGameQuickChatKind.WaveSpawn, InGameQuickChatScope.Both, "waves", new[] { "spawn" })]
    [InlineData(InGameQuickChatKind.WaveDeaths, InGameQuickChatScope.Own, "waves", new[] { "deaths" })]
    [InlineData(InGameQuickChatKind.Custom, InGameQuickChatScope.Both, "custom", new string[0])]
    public void QuickChatCatalog_Resolve_MapsKindAndScopeToOverlayRequest(
        InGameQuickChatKind kind,
        InGameQuickChatScope scope,
        string expectedKind,
        string[] expectedTargets
    )
    {
        var (overlayKind, targets, label) = InGameQuickChatCatalog.Resolve(kind, scope);

        Assert.Equal(expectedKind, overlayKind);
        Assert.Equal(expectedTargets, targets);
        Assert.False(string.IsNullOrWhiteSpace(label));
    }

    [Fact]
    public void QuickChatCatalog_SplitCustomLines_TrimsAndSkipsBlankLines()
    {
        string[] lines = InGameQuickChatCatalog.SplitCustomLines("  第一行 \r\n\r\n  第二行  \n ");

        Assert.Equal(["第一行", "第二行"], lines);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \r\n\t ")]
    public void QuickChatCatalog_SplitCustomLines_BlankInput_ReturnsEmpty(string? input)
    {
        string[] lines = InGameQuickChatCatalog.SplitCustomLines(input);

        Assert.Empty(lines);
    }
}
