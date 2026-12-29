using System.Globalization;

namespace League.Models;

public sealed record InGameAugmentBadge(
    int AugmentId,
    string Name,
    double? WinRate,
    double? PickRate,
    long? Games,
    bool IsBest,
    Rectangle NameStrip
)
{
    public string Tier =>
        WinRate switch
        {
            >= 0.55 => "OP",
            >= 0.52 => "T1",
            >= 0.50 => "T2",
            >= 0.48 => "T3",
            >= 0.46 => "T4",
            null => "—",
            _ => "T5",
        };

    public string WinRateText => WinRate.HasValue ? $"{WinRate.Value:P1}" : "暂无统计";

    public string PickRateText => PickRate.HasValue ? $"选 {PickRate.Value:P1}" : string.Empty;

    public string Headline => WinRate.HasValue ? $"{Tier} {WinRateText}" : "暂无统计";
}

public sealed record InGameEnemySpellSlot(
    int Slot,
    string RawName,
    string ShortName,
    double CooldownSeconds,
    double RemainingSeconds
)
{
    public bool OnCooldown => RemainingSeconds > 0.5;

    public string ButtonText =>
        OnCooldown
            ? $"{ShortName} {Math.Ceiling(RemainingSeconds).ToString("0", CultureInfo.InvariantCulture)}s"
            : ShortName;
}

public sealed record InGameEnemySpellRow(
    string PlayerKey,
    string ChampionName,
    int Level,
    IReadOnlyList<InGameEnemySpellSlot> Spells,
    IReadOnlyList<string> SurvivalTags,
    string ControlSummary
);

public sealed record InGameRosterCompactRow(
    string PlayerKey,
    string ChampionName,
    bool IsAlly,
    bool Self,
    string TierText,
    string MasteryText,
    int PartySize,
    int PartyColorIndex,
    string KillParticipationText,
    string KdaText
);

public sealed record InGameOverlayDrawerState(
    string ChampionName,
    int ChampionId,
    string GameTimeText,
    string ScoreText,
    int CurrentGold,
    bool IsDead,
    double RespawnSeconds,
    bool IsMayhem,
    double? EnemyPhysicalShare,
    LiveDefensePriority DefensePriority,
    string ScanStatus,
    bool Scanning,
    IReadOnlyList<InGameAugmentBadge> LastAugments
)
{
    public double GameTimeSeconds { get; init; }

    public string NextCannonText { get; init; } = string.Empty;

    public string DeathTimingText { get; init; } = string.Empty;

    public string NextItemText { get; init; } = string.Empty;

    public IReadOnlyList<InGameEnemySpellRow> Enemies { get; init; } = Array.Empty<InGameEnemySpellRow>();

    public IReadOnlyList<InGameRosterCompactRow> Roster { get; init; } = Array.Empty<InGameRosterCompactRow>();

    public string ChatStatus { get; init; } = "点击下方按钮直接发送到局内聊天";

    public static InGameOverlayDrawerState Empty { get; } =
        new(
            string.Empty,
            0,
            "0:00",
            string.Empty,
            0,
            false,
            0,
            false,
            null,
            LiveDefensePriority.Unknown,
            "自动检测海克斯选卡；也可点击识别或右键悬浮球。",
            false,
            Array.Empty<InGameAugmentBadge>()
        );

    public string GoldText => FormatGold(CurrentGold);

    public string DefenseSummary
    {
        get
        {
            if (EnemyPhysicalShare is not double share || !double.IsFinite(share))
            {
                return "等待敌方伤害构成…";
            }

            int physical = (int)Math.Round(Math.Clamp(share, 0, 1) * 100);
            int magic = 100 - physical;
            string advice = DefensePriority switch
            {
                LiveDefensePriority.Armor => "建议优先护甲",
                LiveDefensePriority.MagicResist => "建议优先魔抗",
                LiveDefensePriority.Balanced => "双抗收益接近",
                _ => "均衡防御",
            };
            return $"物 {physical}% / 法 {magic}% · {advice}";
        }
    }

    public static string BuildAugmentsChatMessage(IReadOnlyList<InGameAugmentBadge> augments, string championName)
    {
        if (augments.Count == 0)
        {
            return string.Empty;
        }

        string hero = string.IsNullOrWhiteSpace(championName) ? "海克斯" : championName;
        var items = augments
            .OrderByDescending(a => a.WinRate ?? -1)
            .Select(a => a.WinRate.HasValue ? $"{a.Name}({a.Tier} {a.WinRateText})" : $"{a.Name}(暂无统计)");
        return $"【海克斯】{hero}：{string.Join(" / ", items)}";
    }

    public static string FormatGold(int gold) => Math.Max(0, gold).ToString("N0", CultureInfo.InvariantCulture) + " 金";

    public static string FormatClock(double seconds)
    {
        int total = Math.Max(0, (int)Math.Floor(seconds));
        return $"{total / 60}:{total % 60:00}";
    }
}

public enum InGameQuickChatScope
{
    Own,
    Enemy,
    Both,
}

public enum InGameQuickChatKind
{
    Record,
    Tier,
    Party,
    Mastery,
    HardControls,
    Controls,
    Composition,
    DeathStreak,
    WaveSpawn,
    WaveDeaths,
    Summoners,
    Augments,
    Custom,
}

public static class InGameQuickChatCatalog
{
    public static (string OverlayKind, string[] Targets, string Label) Resolve(
        InGameQuickChatKind kind,
        InGameQuickChatScope scope
    )
    {
        string[] sideTargets = scope switch
        {
            InGameQuickChatScope.Own => ["own"],
            InGameQuickChatScope.Enemy => ["enemy"],
            _ => ["own", "enemy"],
        };
        return kind switch
        {
            InGameQuickChatKind.Record => ("record", sideTargets, "战绩"),
            InGameQuickChatKind.Tier => ("tier", sideTargets, "英雄梯队"),
            InGameQuickChatKind.Party => ("party", sideTargets, "开黑信息"),
            InGameQuickChatKind.Mastery => ("mastery", sideTargets, "英雄熟练度"),
            InGameQuickChatKind.HardControls => ("hardControls", sideTargets, "硬控统计"),
            InGameQuickChatKind.Controls => ("controls", sideTargets, "控制统计"),
            InGameQuickChatKind.Composition => ("composition", sideTargets, "阵容分析"),
            InGameQuickChatKind.DeathStreak => ("deathStreak", sideTargets, "连死赏金"),
            InGameQuickChatKind.WaveSpawn => ("waves", [MinionWaveChatMessage.Spawn], "炮车兵线"),
            InGameQuickChatKind.WaveDeaths => ("waves", [MinionWaveChatMessage.Deaths], "复活时长"),
            InGameQuickChatKind.Summoners => ("summoner", [], "敌方技能冷却"),
            InGameQuickChatKind.Augments => ("augments", [], "海克斯胜率"),
            InGameQuickChatKind.Custom => ("custom", [], "自定义消息"),
            _ => (string.Empty, [], "消息"),
        };
    }

    public static string[] SplitCustomLines(string? text) =>
        string.IsNullOrWhiteSpace(text)
            ? []
            : text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
