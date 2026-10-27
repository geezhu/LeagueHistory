using League.Controls;
using Newtonsoft.Json.Linq;

namespace League.Models;

/// <summary>One of a champion's five abilities as the assistant and the Game Bar detail show it.</summary>
public sealed record ChampionSkill(string Key, string Name, string Description, string Icon)
{
    private static readonly string[] Order = ["被动", "Q", "W", "E", "R"];

    /// <summary>The passive and Q W E R of a CommunityDragon champion record, in that order.</summary>
    public static ChampionSkill[] From(JObject champion)
    {
        var result = new List<ChampionSkill>();
        void Add(string key, JObject data)
        {
            result.Add(
                new ChampionSkill(
                    key,
                    (string?)data["name"] ?? key,
                    TooltipText.PlainText((string?)data["description"] ?? "暂无技能说明"),
                    (string?)data["abilityIconPath"] ?? (string?)data["iconPath"] ?? ""
                )
            );
        }
        if (champion["passive"] is JObject passive)
        {
            Add("被动", passive);
        }

        var spells = (champion["spells"] as JArray ?? new()).OfType<JObject>().ToArray();
        var keys = new[] { "Q", "W", "E", "R" };
        for (int i = 0; i < Math.Min(4, spells.Length); i++)
        {
            var key = ((string?)spells[i]["spellKey"])?.ToUpperInvariant();
            Add(key != null && keys.Contains(key) ? key : keys[i], spells[i]);
        }
        return result.OrderBy(skill => Array.IndexOf(Order, skill.Key)).ToArray();
    }
}
