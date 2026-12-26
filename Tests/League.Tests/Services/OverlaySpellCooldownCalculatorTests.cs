using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;
using Xunit;

namespace League.Tests.Services;

public sealed class OverlaySpellCooldownCalculatorTests
{
    [Fact]
    public void EffectiveCooldown_StandardAbilityHaste_AppliesFormula()
    {
        var q = new SpellCooldown("Q", "测试Q", [10, 9, 8, 7, 6]);

        double? cd = OverlaySpellCooldownCalculator.EffectiveCooldown(q, 1, 100, false, null);

        Assert.Equal(5.0, cd);
    }

    [Fact]
    public void FormatCooldown_BackToBasicsOnUltimate_ReturnsSealedLabel()
    {
        var r = new SpellCooldown("R", "测试R", [120, 100, 80]);
        var options = CooldownOptions.None with { UltimateSealed = true };

        string text = OverlaySpellCooldownCalculator.FormatCooldown(r, 1, 50, false, options);

        Assert.Equal("已封印", text);
    }

    [Fact]
    public void EffectiveCooldown_PuristCasterMultiplier_AppliesTenPercentReduction()
    {
        var w = new SpellCooldown("W", "测试W", [10]);
        var options = CooldownOptions.None with { Purist = true };

        double? cd = OverlaySpellCooldownCalculator.EffectiveCooldown(w, 1, 0, false, options);

        Assert.Equal(9.0, cd);
    }

    [Fact]
    public void RenderTooltipSegments_PicksRankValueAndAppendsPartialPlus()
    {
        var segments = new JArray
        {
            new JObject { ["text"] = "造成 " },
            new JObject { ["values"] = new JArray("80", "120", "160"), ["partial"] = true },
            new JObject { ["text"] = " 点魔法伤害" },
        };

        string rank2 = OverlaySpellCooldownCalculator.RenderTooltipSegments(segments, 2);

        Assert.Equal("造成 120+ 点魔法伤害", rank2);
    }
}
