using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Tests.Models;

public class OpggRecommendationsTests
{
    private static JArray Spells(string json) => JArray.Parse(json);

    [Fact]
    public void SelectSpells_UsageAndWinRateLeadDifferently_PicksEachIndependently()
    {
        var options = Spells(
            """[{"ids":[4,14],"pick_rate":0.7,"play":100,"win":50},{"ids":[4,12],"pick_rate":0.3,"play":20,"win":12}]"""
        );

        var (popular, winning) = OpggRecommendations.SelectSpells(options);

        Assert.Equal((14, 12), ((int)popular!["ids"]![1]!, (int)winning!["ids"]![1]!));
    }

    [Fact]
    public void SelectSpells_NoRatesAtAll_SelectsNothing()
    {
        var options = Spells("""[{"ids":[4,12],"play":0,"win":0}]""");

        var (popular, winning) = OpggRecommendations.SelectSpells(options);

        Assert.Null(popular);
        Assert.Null(winning);
    }

    [Fact]
    public void SelectSpells_PairWithAZeroId_IsIgnored()
    {
        var options = Spells("""[{"ids":[0,12],"pick_rate":0.9,"play":10,"win":9}]""");

        var (popular, winning) = OpggRecommendations.SelectSpells(options);

        Assert.Null(popular);
        Assert.Null(winning);
    }

    [Theory]
    [InlineData("""{"ids":[4,14]}""", """{"ids":[14,4]}""", true)]
    [InlineData("""{"ids":[4,14]}""", """{"ids":[4,12]}""", false)]
    public void SameSpells_Pairs_IgnoreSlotOrder(string first, string second, bool expected)
    {
        bool same = OpggRecommendations.SameSpells(JObject.Parse(first), JObject.Parse(second));

        Assert.Equal(expected, same);
    }

    [Fact]
    public void SameSpells_AMissingOption_IsNeverTheSame()
    {
        Assert.False(OpggRecommendations.SameSpells(null, JObject.Parse("""{"ids":[4,14]}""")));
    }

    [Fact]
    public void SpellRates_ForUsage_ShowsOnlyUsage()
    {
        var option = JObject.Parse("""{"ids":[4,14],"pick_rate":0.25,"win_rate":0.5}""");

        string text = OpggRecommendations.SpellRates(option, pick: true);

        Assert.StartsWith("使用率 ", text);
        Assert.DoesNotContain("胜率", text);
    }

    [Fact]
    public void SpellRates_ForASharedCard_ShowsBoth()
    {
        var option = JObject.Parse("""{"ids":[4,14],"pick_rate":0.25,"win_rate":0.5}""");

        string text = OpggRecommendations.SpellRates(option, pick: null);

        Assert.Contains("使用率", text);
        Assert.Contains("胜率", text);
    }

    [Fact]
    public void RuneHighlights_EachSchemeLeadsOneRate_LabelsThemSeparately()
    {
        var first = Scheme(winRate: 0.5, pickRate: 0.6);
        var second = Scheme(winRate: 0.6, pickRate: 0.4);
        var schemes = new[] { first, second };

        Assert.Equal(["使用率最高"], OpggRecommendations.RuneHighlights(first, schemes));
        Assert.Equal(["胜率最高"], OpggRecommendations.RuneHighlights(second, schemes));
    }

    [Fact]
    public void RuneHighlights_TiedLeaders_AreMarkedAsTied()
    {
        var first = Scheme(winRate: 0.5, pickRate: 0.1);
        var second = Scheme(winRate: 0.5, pickRate: 0.2);

        string[] labels = OpggRecommendations.RuneHighlights(first, [first, second]);

        Assert.Equal(["胜率最高（并列）"], labels);
    }

    [Fact]
    public void RuneHighlights_MissingRates_EarnNoLabel()
    {
        var missing = Scheme(winRate: null, pickRate: null);

        Assert.Empty(OpggRecommendations.RuneHighlights(missing, [missing]));
    }

    [Fact]
    public void RuneAdvice_UnknownSample_SaysUnknown()
    {
        var scheme = Scheme(winRate: 0.5, pickRate: 0.5) with { Plays = null };

        string text = OpggRecommendations.RuneAdvice(scheme, [scheme]);

        Assert.Contains("本方案样本：未知", text);
    }

    [Fact]
    public void RuneAdvice_KnownSample_FormatsTheCount()
    {
        var scheme = Scheme(winRate: 0.5, pickRate: 0.5) with { Plays = 12345 };

        string text = OpggRecommendations.RuneAdvice(scheme, [scheme]);

        Assert.Contains(12345.ToString("N0") + " 场", text);
    }

    [Fact]
    public void ItemOption_UnknownItemName_FallsBackToTheId()
    {
        var option = JObject.Parse("""{"ids":[3089,3157],"win":50,"play":100,"pick_rate":0.25}""");

        string line = OpggRecommendations.ItemOption(option, id => id == 3089 ? "灭世者的死亡之帽" : null);

        Assert.StartsWith("灭世者的死亡之帽 → 3157 · 胜率 ", line);
    }

    private static OpggRunes Scheme(double? winRate, double? pickRate) =>
        new(8100, 8200, [8112, 8126, 8138, 8135, 8226, 8210], 1000, winRate) { PickRate = pickRate };
}
