using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Models;

/// <summary>
/// How the champion select assistant reads OP.GG's recommendations: which spell pair and rune scheme stand out, and
/// the text that says so. The form only lays the answers out.
/// </summary>
public static class OpggRecommendations
{
    /// <summary>The most used and the best winning spell pair among <paramref name="options"/>; null where no pair has the rate.</summary>
    public static (JObject? Popular, JObject? Winning) SelectSpells(JArray options)
    {
        var valid = options
            .OfType<JObject>()
            .Where(o => o["ids"] is JArray ids && ids.Count == 2 && ids.Values<int>().All(id => id > 0))
            .ToArray();
        double? Win(JObject row) => AramMetaIndex.Rate(row["win_rate"]) ?? OpggBuild.Ratio(row["win"], row["play"]);
        var popular = valid
            .Where(o => AramMetaIndex.Rate(o["pick_rate"]) != null)
            .OrderByDescending(o => AramMetaIndex.Rate(o["pick_rate"]))
            .ThenByDescending(o => (long?)o["play"] ?? 0)
            .FirstOrDefault();
        var winning = valid
            .Where(o => Win(o) is >= 0 and <= 1)
            .OrderByDescending(Win)
            .ThenByDescending(o => (long?)o["play"] ?? 0)
            .FirstOrDefault();
        return (popular, winning);
    }

    /// <summary>Whether two spell options hold the same pair, whichever slot each spell is in.</summary>
    public static bool SameSpells(JObject? first, JObject? second) =>
        first != null
        && second != null
        && ((JArray)first["ids"]!)
            .Values<int>()
            .OrderBy(id => id)
            .SequenceEqual(((JArray)second["ids"]!).Values<int>().OrderBy(id => id));

    /// <param name="pick">True shows usage, false shows wins, null (one shared card) shows both.</param>
    public static string SpellRates(JObject option, bool? pick)
    {
        double? pickRate = AramMetaIndex.Rate(option["pick_rate"]),
            winRate = AramMetaIndex.Rate(option["win_rate"]) ?? OpggBuild.Ratio(option["win"], option["play"]);
        return pick switch
        {
            true => $"使用率 {pickRate:P2}",
            false => $"胜率 {winRate:P2}",
            null => $"使用率 {pickRate:P2} · 胜率 {winRate:P2}",
        };
    }

    /// <summary>The labels a rune scheme earns by topping its siblings on win rate or usage; "（并列）" marks a tie.</summary>
    public static string[] RuneHighlights(OpggRunes scheme, OpggRunes[] schemes)
    {
        bool Valid(double? value) => value is double n && double.IsFinite(n) && n >= 0 && n <= 1;
        var labels = new List<string>();
        foreach (
            var (name, value, values) in new[]
            {
                ("胜率最高", scheme.WinRate, schemes.Select(s => s.WinRate)),
                ("使用率最高", scheme.PickRate, schemes.Select(s => s.PickRate)),
            }
        )
        {
            var available = values.Where(Valid).Select(v => v!.Value).ToArray();
            if (!Valid(value) || available.Length == 0)
            {
                continue;
            }

            double maximum = available.Max();
            if (Math.Abs(value!.Value - maximum) < 1e-9)
            {
                labels.Add(name + (available.Count(v => Math.Abs(v - maximum) < 1e-9) > 1 ? "（并列）" : ""));
            }
        }
        return labels.ToArray();
    }

    /// <summary>The tooltip for a rune scheme: why it is highlighted and how small its sample is.</summary>
    public static string RuneAdvice(OpggRunes scheme, OpggRunes[] schemes)
    {
        var recommendation = string.Join(
            "\n",
            RuneHighlights(scheme, schemes)
                .Select(label =>
                    label.StartsWith("胜率")
                        ? label + "：当前返回方案中获胜比例最高。"
                        : label + "：当前返回方案中采用比例最高。"
                )
        );
        return recommendation
            + "\n"
            + $"仅比较当前英雄、模式、分路和段位下返回的方案。\n本方案样本：{(scheme.Plays.HasValue ? scheme.Plays.Value.ToString("N0") + " 场" : "未知")}。样本量较小时胜率可能波动较大。";
    }

    /// <summary>One core-item option as a line: the build order, win rate, usage and sample size.</summary>
    /// <param name="itemName">The name of an item id; null leaves the id itself in the line.</param>
    public static string ItemOption(JObject option, Func<int, string?> itemName)
    {
        string names = string.Join(" → ", OpggItemSetService.Ids(option).Select(id => itemName(id) ?? id.ToString()));
        double? win = OpggBuild.Ratio(option["win"], option["play"]),
            pick = (double?)option["pick_rate"];
        return $"{names} · 胜率 {(win.HasValue ? win.Value.ToString("P2") : "—")} / 使用率 {(pick.HasValue ? pick.Value.ToString("P2") : "—")} · {(long?)option["play"] ?? 0:N0} 场";
    }
}
