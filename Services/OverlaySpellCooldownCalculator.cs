using System.Globalization;
using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Services;

/// <summary>
/// Pure cooldown and dynamic tooltip-text formatting for the floating overlay's Skills &amp; Stats tab,
/// reusing <see cref="CooldownOptions"/> and <see cref="AbilityCooldowns"/> for exact parity with Game Bar.
/// </summary>
public static class OverlaySpellCooldownCalculator
{
    public static double? EffectiveCooldown(
        SpellCooldown spell,
        int rank,
        double abilityHaste,
        bool estimatedHaste,
        CooldownOptions? options
    )
    {
        var set = options ?? CooldownOptions.None;
        bool isUltimate = string.Equals(spell.Key, "R", StringComparison.OrdinalIgnoreCase);
        if (isUltimate && set.UltimateSealed)
        {
            return null;
        }

        if (spell.Cooldowns.Length == 0)
        {
            return null;
        }

        int idx = Math.Clamp(rank - 1, 0, spell.Cooldowns.Length - 1);
        double baseCd =
            idx < spell.Recharge.Length && spell.Recharge[idx] > 0 ? spell.Recharge[idx] : spell.Cooldowns[idx];
        if (baseCd <= 0)
        {
            return 0;
        }

        double effectiveHaste = set.Haste(spell.Key, Math.Max(0, abilityHaste), estimatedHaste);
        double result = AbilityCooldowns.Hasted(baseCd, effectiveHaste) * set.Multiplier;
        return Math.Round(result, 2);
    }

    public static string FormatCooldown(
        SpellCooldown? spell,
        int rank,
        double abilityHaste,
        bool estimatedHaste,
        CooldownOptions? options
    )
    {
        if (spell == null)
        {
            return string.Empty;
        }

        if (string.Equals(spell.Key, "R", StringComparison.OrdinalIgnoreCase) && options?.UltimateSealed == true)
        {
            return "已封印";
        }

        double? cd = EffectiveCooldown(spell, rank, abilityHaste, estimatedHaste, options);
        return cd.HasValue ? cd.Value.ToString("0.#", CultureInfo.InvariantCulture) + "s" : string.Empty;
    }

    public static string RenderTooltipSegments(JArray? segments, int rank)
    {
        if (segments == null || segments.Count == 0)
        {
            return string.Empty;
        }

        var parts = new List<string>(segments.Count);
        foreach (var seg in segments.OfType<JObject>())
        {
            if (seg["values"] is JArray values && values.Count > 0)
            {
                bool partial = (bool?)seg["partial"] ?? false;
                string suffix = partial ? "+" : string.Empty;
                if (rank > 0)
                {
                    int idx = Math.Clamp(rank - 1, 0, values.Count - 1);
                    parts.Add(((string?)values[idx] ?? "?") + suffix);
                }
                else
                {
                    parts.Add(string.Join("/", values.Select(v => (string?)v ?? "?")) + suffix);
                }
            }
            else if ((string?)seg["text"] is { Length: > 0 } text)
            {
                parts.Add(text);
            }
        }

        return string.Concat(parts).Trim();
    }
}
