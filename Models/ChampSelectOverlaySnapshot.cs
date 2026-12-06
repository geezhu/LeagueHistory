using System.Globalization;

namespace League.Models;

public sealed record ChampSelectOverlayBenchItem(
    int SlotIndex,
    int ChampionId,
    string Tier,
    double? WinRate,
    int? SelfMasteryLevel,
    long? SelfMasteryPoints
)
{
    public bool HasTier => !string.IsNullOrWhiteSpace(Tier) && Tier != "—";

    public bool HasStats => HasTier || WinRate.HasValue;

    public bool HasSelfMastery => SelfMasteryLevel is > 0;

    public string WinRateText => WinRate.HasValue ? $"{WinRate.Value:P0}" : string.Empty;

    public string SelfMasteryText => SelfMasteryLevel is > 0 ? $"{SelfMasteryLevel}级" : string.Empty;
}

public sealed record ChampSelectOverlayTeamItem(
    int RowIndex,
    int CellId,
    int ChampionId,
    bool IsSelf,
    bool Preview,
    string Tier,
    double? WinRate,
    int? MasteryLevel,
    long? MasteryPoints,
    bool MasteryAvailable,
    bool MasteryStale = false
)
{
    public bool HasTier => !string.IsNullOrWhiteSpace(Tier) && Tier != "—";

    public bool HasMastery => MasteryAvailable && MasteryPoints.HasValue;

    public bool HasContent => HasTier || WinRate.HasValue || HasMastery;

    public string MasteryText
    {
        get
        {
            if (!HasMastery)
            {
                return string.Empty;
            }

            string points = FormatCompactPoints(MasteryPoints!.Value);
            string level = MasteryLevel is > 0 ? $"{MasteryLevel}级 " : string.Empty;
            return MasteryStale ? $"{level}{points}·缓存" : $"{level}{points}";
        }
    }

    public string SummaryText
    {
        get
        {
            var parts = new List<string>(3);
            if (HasTier)
            {
                parts.Add(Tier);
            }

            if (WinRate.HasValue)
            {
                parts.Add($"{WinRate.Value:P0}");
            }

            if (HasMastery)
            {
                parts.Add(MasteryText);
            }

            return string.Join(" · ", parts);
        }
    }

    public static string FormatCompactPoints(long points) =>
        points >= 100000000 ? (points / 100000000d).ToString("0.#", CultureInfo.InvariantCulture) + "亿"
        : points >= 10000 ? (points / 10000d).ToString("0.#", CultureInfo.InvariantCulture) + "万"
        : points.ToString("N0", CultureInfo.InvariantCulture);
}

public sealed record ChampSelectOverlaySnapshot(
    bool BenchEnabled,
    IReadOnlyList<ChampSelectOverlayBenchItem> Bench,
    IReadOnlyList<ChampSelectOverlayTeamItem> Team
)
{
    public static ChampSelectOverlaySnapshot Empty { get; } =
        new(false, Array.Empty<ChampSelectOverlayBenchItem>(), Array.Empty<ChampSelectOverlayTeamItem>());

    public bool HasAnyBadge =>
        (BenchEnabled && Bench.Any(b => b.HasStats || b.HasSelfMastery)) || Team.Any(t => t.HasContent);

    public string Signature =>
        (BenchEnabled ? "1|" : "0|")
        + string.Join(
            ";",
            Bench.Select(b =>
                $"{b.SlotIndex}:{b.ChampionId}:{b.Tier}:{b.WinRate?.ToString("F4", CultureInfo.InvariantCulture)}:{b.SelfMasteryLevel}:{b.SelfMasteryPoints}"
            )
        )
        + "|"
        + string.Join(
            ";",
            Team.Select(t =>
                $"{t.RowIndex}:{t.CellId}:{t.ChampionId}:{t.IsSelf}:{t.Preview}:{t.Tier}:{t.WinRate?.ToString("F4", CultureInfo.InvariantCulture)}:{t.MasteryLevel}:{t.MasteryPoints}:{t.MasteryAvailable}:{t.MasteryStale}"
            )
        );
}
