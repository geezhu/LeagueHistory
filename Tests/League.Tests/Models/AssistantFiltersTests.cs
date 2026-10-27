using League.Models;

namespace League.Tests.Models;

public class AssistantFiltersTests
{
    [Theory]
    [InlineData("ranked", true, true, true)]
    [InlineData("aram", true, true, false)]
    [InlineData("mayhem", false, false, false)]
    [InlineData("arena", true, false, false)]
    [InlineData("urf", true, true, false)]
    public void LayoutFor_Mode_ShowsOnlyTheFiltersItsSourceUses(string mode, bool region, bool tier, bool lane)
    {
        var layout = AssistantFilters.LayoutFor(mode);

        Assert.Equal(new AssistantFilterLayout(region, tier, lane), layout);
    }

    [Theory]
    [InlineData("ranked", "emerald_plus")]
    [InlineData("aram", "all")]
    [InlineData("arena", "all")]
    public void DefaultTier_Mode_StartsOnItsOwnTier(string mode, string expected)
    {
        Assert.Equal(expected, AssistantFilters.DefaultTier(mode));
    }

    [Fact]
    public void Summary_Ranked_NamesModeRegionTierAndLane()
    {
        string summary = AssistantFilters.Summary("ranked", "韩服", "钻石及以上", 2, "打野");

        Assert.Equal("峡谷 · 韩服 · 钻石+ · 打野", summary);
    }

    [Fact]
    public void Summary_RankedLaneZero_SaysAutomaticLane()
    {
        string summary = AssistantFilters.Summary("ranked", "全球", "黄金及以下", 0, "自动");

        Assert.Equal("峡谷 · 全球 · 黄金- · 自动分路", summary);
    }

    [Fact]
    public void Summary_Mayhem_LeavesOutRegionTierAndLane()
    {
        string summary = AssistantFilters.Summary("mayhem", "全球", "全部段位", 0, "自动");

        Assert.Equal("海克斯大乱斗", summary);
    }

    [Fact]
    public void Summary_Arena_KeepsRegionOnly()
    {
        string summary = AssistantFilters.Summary("arena", "北美", "全部段位", 0, "自动");

        Assert.Equal("斗魂竞技场 · 北美", summary);
    }

    [Fact]
    public void SwitchMode_FirstVisitToAMode_ReturnsItsDefaultTier()
    {
        var memory = new AssistantTierMemory();

        string tier = memory.SwitchMode("ranked", "platinum_plus", "aram");

        Assert.Equal("all", tier);
    }

    [Fact]
    public void SwitchMode_ReturningToAMode_RestoresTheTierLeftThere()
    {
        var memory = new AssistantTierMemory();
        memory.SwitchMode("ranked", "platinum_plus", "aram");

        string tier = memory.SwitchMode("aram", "all", "ranked");

        Assert.Equal("platinum_plus", tier);
    }
}
