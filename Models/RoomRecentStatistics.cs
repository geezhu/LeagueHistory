namespace League.Models;

public sealed record RoomRecentStatistics(int Games, double? Kda, double? WinRate)
{
    private const int Window = 20;

    /// <summary>
    /// The mean estimated score of the ARAM: Mayhem games in the window, remakes left out; null without any. The card
    /// shows it in place of the KDA.
    /// </summary>
    public double? AverageScore { get; init; }

    /// <summary>How many games the average covers.</summary>
    public int ScoredGames { get; init; }

    /// <summary>
    /// The mean 1-based champion damage rank within the player's own team over the window, remakes left out; null when
    /// no game carries team damage figures.
    /// </summary>
    public double? AverageDamageRank { get; init; }

    /// <summary>How many games the average damage rank covers.</summary>
    public int DamageRankedGames { get; init; }

    public static RoomRecentStatistics From(PlayerMatchInfo info) => From(info, championId: null);

    public static RoomRecentStatistics From(PlayerMatchInfo info, int? championId)
    {
        var source = championId is int id ? info.FilterByChampion(id) : info;
        var games = source.RecentMatches.Take(Window).Where((_, index) => !source.IsRemake(index)).ToArray();
        var (wins, counted) = source.WinRecord(Window);
        var scores = source
            .MatchItems.Take(Window)
            .Where(item => item.ForeColor != MatchResult.RemakeColor)
            .Select(item => (item.Tag as MatchMetadata)?.Score)
            .OfType<OwnMatchScore>()
            .Select(score => score.Estimate)
            .ToArray();
        var damageRanks = games.Where(g => g.TeamDamageRank is > 0).Select(g => g.TeamDamageRank!.Value).ToArray();
        return new RoomRecentStatistics(
            games.Length,
            games.Length == 0
                ? null
                : 3d * games.Sum(g => (long)g.Kills + g.Assists) / Math.Max(1L, games.Sum(g => (long)g.Deaths)),
            counted == 0 ? null : 100d * wins / counted
        )
        {
            AverageScore = scores.Length == 0 ? null : scores.Average(),
            ScoredGames = scores.Length,
            AverageDamageRank = damageRanks.Length == 0 ? null : damageRanks.Average(),
            DamageRankedGames = damageRanks.Length,
        };
    }
}
