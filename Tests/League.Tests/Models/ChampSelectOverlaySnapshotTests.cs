using League.Models;
using Xunit;

namespace League.Tests.Models;

public sealed class ChampSelectOverlaySnapshotTests
{
    [Theory]
    [InlineData(6270, "6,270")]
    [InlineData(12400, "1.2万")]
    [InlineData(125400, "12.5万")]
    [InlineData(120000000, "1.2亿")]
    public void FormatCompactPoints_VariousValues_FormatsExpectedUnit(long points, string expected)
    {
        string actual = ChampSelectOverlayTeamItem.FormatCompactPoints(points);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void TeamItem_WithTierWinRateAndMastery_BuildsCompleteSummary()
    {
        var item = new ChampSelectOverlayTeamItem(0, 0, 62, true, false, "T2", 0.503, 3, 6270, true);

        Assert.True(item.HasTier);
        Assert.True(item.HasMastery);
        Assert.True(item.HasContent);
        Assert.Equal("3级 6,270", item.MasteryText);
        Assert.Equal("T2 · 50% · 3级 6,270", item.SummaryText);
    }

    [Fact]
    public void TeamItem_WithoutTierOrMastery_HasNoContent()
    {
        var item = new ChampSelectOverlayTeamItem(0, 0, 62, false, false, "—", null, null, null, false);

        Assert.False(item.HasTier);
        Assert.False(item.HasMastery);
        Assert.False(item.HasContent);
        Assert.Equal(string.Empty, item.SummaryText);
    }

    [Fact]
    public void BenchItem_WithTierAndSelfMastery_ReportsBothFlags()
    {
        var item = new ChampSelectOverlayBenchItem(0, 67, "T1", 0.542, 7, 128000);

        Assert.True(item.HasTier);
        Assert.True(item.HasStats);
        Assert.True(item.HasSelfMastery);
        Assert.Equal("54%", item.WinRateText);
        Assert.Equal("7级", item.SelfMasteryText);
    }

    [Fact]
    public void Snapshot_EmptyOrNoBadges_ReportsHasAnyBadgeFalse()
    {
        Assert.False(ChampSelectOverlaySnapshot.Empty.HasAnyBadge);

        var benchDisabled = new ChampSelectOverlaySnapshot(
            false,
            [new ChampSelectOverlayBenchItem(0, 67, "T1", 0.54, 7, 120000)],
            [new ChampSelectOverlayTeamItem(0, 0, 62, true, false, string.Empty, null, null, null, false)]
        );

        Assert.False(benchDisabled.HasAnyBadge);
    }

    [Fact]
    public void Snapshot_Signature_ChangesWhenContentChangesAndMatchesWhenEqual()
    {
        var first = new ChampSelectOverlaySnapshot(
            true,
            [new ChampSelectOverlayBenchItem(0, 67, "T1", 0.542, 7, 120000)],
            [new ChampSelectOverlayTeamItem(0, 0, 62, true, false, "T2", 0.503, 3, 6270, true)]
        );
        var copy = new ChampSelectOverlaySnapshot(
            true,
            [new ChampSelectOverlayBenchItem(0, 67, "T1", 0.542, 7, 120000)],
            [new ChampSelectOverlayTeamItem(0, 0, 62, true, false, "T2", 0.503, 3, 6270, true)]
        );
        var updated = new ChampSelectOverlaySnapshot(
            true,
            [new ChampSelectOverlayBenchItem(0, 67, "T1", 0.542, 7, 120000)],
            [new ChampSelectOverlayTeamItem(0, 0, 62, true, false, "T1", 0.551, 3, 6270, true)]
        );

        Assert.Equal(first.Signature, copy.Signature);
        Assert.NotEqual(first.Signature, updated.Signature);
    }
}
