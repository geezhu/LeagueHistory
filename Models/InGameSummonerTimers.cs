using System.Globalization;

namespace League.Models;

/// <summary>
/// Tracks manually clicked enemy summoner-spell cooldowns using the live game clock, applying
/// mode-specific summoner spell haste (ARAM/Mayhem 70 haste, URF 300 haste).
/// </summary>
public sealed class InGameSummonerTimers
{
    private readonly Dictionary<(string Key, int Slot), double> _readyAt = new();

    private static readonly Dictionary<string, (string ShortName, double BaseCooldown)> Spells = new(
        StringComparer.OrdinalIgnoreCase
    )
    {
        ["SummonerFlash"] = ("闪现", 300),
        ["SummonerFlashPerksHextechFlashtraptionV2"] = ("闪现", 300),
        ["SummonerExhaust"] = ("虚弱", 240),
        ["SummonerHaste"] = ("疾跑", 240),
        ["SummonerBarrier"] = ("屏障", 180),
        ["SummonerHeal"] = ("治疗", 240),
        ["SummonerBoost"] = ("净化", 240),
        ["SummonerDot"] = ("点燃", 180),
        ["SummonerTeleport"] = ("传送", 300),
        ["S12_SummonerTeleportUpgrade"] = ("传送", 240),
        ["SummonerSnowball"] = ("雪球", 80),
        ["SummonerMana"] = ("清晰", 240),
        ["SummonerSmite"] = ("惩戒", 90),
    };

    public static string ShortName(string rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName))
        {
            return "技能";
        }

        if (Spells.TryGetValue(rawName, out var info))
        {
            return info.ShortName;
        }

        if (rawName.Contains("Flash", StringComparison.OrdinalIgnoreCase))
        {
            return "闪现";
        }

        if (rawName.Contains("Teleport", StringComparison.OrdinalIgnoreCase))
        {
            return "传送";
        }

        if (rawName.Contains("Smite", StringComparison.OrdinalIgnoreCase))
        {
            return "惩戒";
        }

        return rawName.Length > 4 ? rawName[..4] : rawName;
    }

    public static double EffectiveCooldown(string rawName, string mode, int map)
    {
        bool isAram =
            map == 12
            || mode.Contains("ARAM", StringComparison.OrdinalIgnoreCase)
            || mode.Equals("KIWI", StringComparison.OrdinalIgnoreCase);
        bool isUrf = mode.Contains("URF", StringComparison.OrdinalIgnoreCase);

        double baseCooldown = Spells.TryGetValue(rawName, out var info) ? info.BaseCooldown : 240;
        if (isAram && rawName.Equals("SummonerExhaust", StringComparison.OrdinalIgnoreCase))
        {
            // Howling Abyss overrides Exhaust's base cooldown to 290s before the 70 haste aura.
            baseCooldown = 290;
        }

        double haste =
            isUrf ? 300
            : isAram ? 70
            : 0;
        return Math.Round(baseCooldown * 100.0 / (100.0 + haste));
    }

    /// <summary>Starts a cooldown timer if ready, or clears it if already running (toggle behavior).</summary>
    public bool Toggle(string playerKey, int slot, double gameTime, double cooldownSeconds)
    {
        var key = (playerKey, slot);
        if (_readyAt.TryGetValue(key, out double readyAt) && readyAt > gameTime)
        {
            _readyAt.Remove(key);
            return false;
        }

        _readyAt[key] = gameTime + Math.Max(1, cooldownSeconds);
        return true;
    }

    public double RemainingSeconds(string playerKey, int slot, double gameTime)
    {
        var key = (playerKey, slot);
        if (!_readyAt.TryGetValue(key, out double readyAt))
        {
            return 0;
        }

        double remaining = readyAt - gameTime;
        if (remaining <= 0)
        {
            _readyAt.Remove(key);
            return 0;
        }

        return remaining;
    }

    public bool HasActiveTimers(double gameTime) => _readyAt.Values.Any(ready => ready > gameTime);

    public void Clear() => _readyAt.Clear();

    public string BuildChatSummary(IReadOnlyList<InGameEnemySpellRow> enemies, double gameTime)
    {
        var parts = new List<string>();
        foreach (var enemy in enemies)
        {
            foreach (var spell in enemy.Spells)
            {
                double remaining = RemainingSeconds(enemy.PlayerKey, spell.Slot, gameTime);
                if (remaining <= 1)
                {
                    continue;
                }

                double readyTime = gameTime + remaining;
                string clock = InGameOverlayDrawerState.FormatClock(readyTime);
                parts.Add(
                    $"{enemy.ChampionName}{spell.ShortName} {clock}(剩{Math.Ceiling(remaining).ToString("0", CultureInfo.InvariantCulture)}s)"
                );
            }
        }

        return parts.Count == 0 ? string.Empty : "敌方技能冷却：" + string.Join("，", parts);
    }
}
