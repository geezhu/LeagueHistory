using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Tests.Models;

public class ChampionSkillTests
{
    [Fact]
    public void From_PassiveAndTwoSpells_ReturnsThemInPassiveQWEROrder()
    {
        var champion = JObject.Parse(
            """{"passive":{"name":"Passive","description":"First<br>Second"},"spells":[{"spellKey":"w","name":"Shield"},{"spellKey":"q","name":"Strike"}]}"""
        );

        var skills = ChampionSkill.From(champion);

        Assert.Equal(["被动", "Q", "W"], skills.Select(skill => skill.Key));
        Assert.Equal("Strike", skills[1].Name);
    }

    [Fact]
    public void From_SpellWithoutAKey_TakesItsPositionAsTheKey()
    {
        var champion = JObject.Parse("""{"spells":[{"name":"A"},{"name":"B"}]}""");

        var skills = ChampionSkill.From(champion);

        Assert.Equal(["Q", "W"], skills.Select(skill => skill.Key));
    }

    [Fact]
    public void From_MissingDescription_UsesThePlaceholder()
    {
        var champion = JObject.Parse("""{"passive":{"name":"Only"}}""");

        var skills = ChampionSkill.From(champion);

        Assert.Equal("暂无技能说明", skills.Single().Description);
    }

    [Fact]
    public void From_AbilityIconPath_WinsOverIconPath()
    {
        var champion = JObject.Parse("""{"passive":{"name":"P","abilityIconPath":"a.png","iconPath":"b.png"}}""");

        var skills = ChampionSkill.From(champion);

        Assert.Equal("a.png", skills.Single().Icon);
    }

    [Fact]
    public void From_MoreThanFourSpells_KeepsOnlyTheFirstFour()
    {
        var champion = JObject.Parse(
            """{"spells":[{"name":"1"},{"name":"2"},{"name":"3"},{"name":"4"},{"name":"5"}]}"""
        );

        var skills = ChampionSkill.From(champion);

        Assert.Equal(4, skills.Length);
    }
}
