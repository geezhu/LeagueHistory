using System.Globalization;
using Newtonsoft.Json.Linq;

namespace League.Models;

/// <summary>One spoke of the radar: its name, the figure shown beside it and how far out the spoke reaches (0 to 1).</summary>
public sealed record RadarAxis(string Label, string Text, double Ratio);

public sealed record CardStat(string Label, string Text);

/// <summary>
/// What the card shown over a scoreboard avatar says about one player: a radar of how the player compared with the
/// rest of the game, and the table of the game's raw numbers.
/// </summary>
public sealed class ScoreboardPlayerCard
{
    public required IReadOnlyList<RadarAxis> Axes { get; init; }
    public required IReadOnlyList<CardStat> Stats { get; init; }

    /// <summary>
    /// Damage, damage taken, gold and the estimated score reach as far as the player's share of the game's best;
    /// kill participation is already a share, so it reaches out by its own value. Without a score the radar has
    /// four spokes instead of five.
    /// </summary>
    public static ScoreboardPlayerCard From(
        JObject player,
        IReadOnlyList<JObject> everyone,
        double? score = null,
        double? bestScore = null
    )
    {
        var axes = new List<RadarAxis>
        {
            Share(player, everyone, "totalDamageDealtToChampions", "对英雄总伤害"),
            Share(player, everyone, "totalDamageTaken", "承伤"),
        };
        if (score is double estimate)
        {
            double ratio = bestScore > 0 ? Math.Clamp(estimate / bestScore.Value, 0, 1) : 0;
            axes.Add(new("评价", estimate.ToString("0.0", CultureInfo.InvariantCulture), ratio));
        }

        axes.Add(Share(player, everyone, "goldEarned", "金钱"));
        double participation = Participation(player, everyone);
        axes.Add(
            new(
                "参团率",
                (participation * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%",
                Math.Clamp(participation, 0, 1)
            )
        );
        return new ScoreboardPlayerCard
        {
            Axes = axes,
            Stats =
            [
                new("杀敌", Number(player, "kills")),
                new("死亡", Number(player, "deaths")),
                new("助攻", Number(player, "assists")),
                new("补兵", Value(Minions(player))),
                new("最大连杀", Number(player, "largestKillingSpree")),
                new("最大多杀", Number(player, "largestMultiKill")),
                new("推塔", Number(player, "turretKills")),
                new("兵营", Number(player, "inhibitorKills")),
                new("总治疗", Number(player, "totalHeal")),
                new("英雄物理伤害", Number(player, "physicalDamageDealtToChampions")),
                new("英雄魔法伤害", Number(player, "magicDamageDealtToChampions")),
            ],
        };
    }

    private static RadarAxis Share(JObject player, IReadOnlyList<JObject> everyone, string key, string label)
    {
        double value = Read(player, key);
        double best = everyone.Select(p => Read(p, key)).DefaultIfEmpty(0).Max();
        return new(label, Compact(value), best > 0 ? Math.Clamp(value / best, 0, 1) : 0);
    }

    // The game's own figure when it is there; otherwise the player's kills and assists over the team's kills.
    private static double Participation(JObject player, IReadOnlyList<JObject> everyone)
    {
        if (player["challenges"]?["killParticipation"] is { Type: JTokenType.Float or JTokenType.Integer } token)
        {
            return token.Value<double>();
        }

        int team = (int?)player["teamId"] ?? 0;
        double teamKills = everyone.Where(p => ((int?)p["teamId"] ?? 0) == team).Sum(p => Read(p, "kills"));
        return teamKills > 0 ? (Read(player, "kills") + Read(player, "assists")) / teamKills : 0;
    }

    private static double Minions(JObject player) =>
        Read(player, "totalMinionsKilled") + Read(player, "neutralMinionsKilled");

    private static double Read(JObject player, string key) =>
        player[key] is { Type: JTokenType.Float or JTokenType.Integer } token ? token.Value<double>() : 0;

    private static string Number(JObject player, string key) => Value(Read(player, key));

    private static string Value(double value) => ((long)value).ToString("N0", CultureInfo.InvariantCulture);

    private static string Compact(double value) =>
        value >= 1000
            ? (value / 1000).ToString("0.0", CultureInfo.InvariantCulture) + "k"
            : ((long)value).ToString(CultureInfo.InvariantCulture);
}

/// <summary>Where the spokes of the radar end: the first points up and the rest follow clockwise.</summary>
public static class RadarGeometry
{
    public static PointF Vertex(PointF center, float radius, int index, int count, double ratio)
    {
        double angle = -Math.PI / 2 + 2 * Math.PI * index / count;
        float reach = radius * (float)Math.Clamp(ratio, 0, 1);
        return new PointF(center.X + reach * (float)Math.Cos(angle), center.Y + reach * (float)Math.Sin(angle));
    }
}
