using League.Models;

namespace League.Tests.Models;

/// <summary>
/// The two numbers shown beside a player in the loading screen: how many recent games were read, the KDA over them,
/// and the share won.
///
/// The two lists come from the same source but are read separately, and the game count is the one the matches give -
/// so a win history shorter than the match list does not change how many games are reported, only the rate.
/// Twenty games are the sample: more would say less about how the player is doing now.
/// </summary>
public class RoomRecentStatisticsTests
{
    private static MatchStat Stat(int kills, int deaths, int assists, int? teamDamageRank = null) =>
        new()
        {
            Kills = kills,
            Deaths = deaths,
            Assists = assists,
            TeamDamageRank = teamDamageRank,
        };

    private static PlayerMatchInfo Info(MatchStat[] matches, bool[] wins) =>
        new() { RecentMatches = [.. matches], WinHistory = [.. wins] };

    /// <summary>A history row as the parser writes it: a score for an ARAM: Mayhem game, none for another mode.</summary>
    private static ListViewItem Row(double? score, bool remake = false) =>
        new()
        {
            ForeColor = remake ? MatchResult.RemakeColor : Color.Green,
            Tag = new MatchMetadata { Score = score is double s ? new OwnMatchScore(s, MatchHonour.None) : null },
        };

    private static PlayerMatchInfo Scored(params ListViewItem[] rows) => new() { MatchItems = [.. rows] };

    // ---- the average estimated score ----

    [Fact]
    public void From_MayhemGames_AverageTheirEstimates()
    {
        RoomRecentStatistics statistics = RoomRecentStatistics.From(Scored(Row(8), Row(10), Row(12)));

        Assert.Equal(10, statistics.AverageScore.GetValueOrDefault(), 3);
    }

    [Fact]
    public void From_GamesOfOtherModes_AreLeftOutOfTheAverage()
    {
        RoomRecentStatistics statistics = RoomRecentStatistics.From(Scored(Row(8), Row(null), Row(12)));

        Assert.Equal((10d, 2), (statistics.AverageScore.GetValueOrDefault(), statistics.ScoredGames));
    }

    [Fact]
    public void From_ARemake_IsLeftOutOfTheAverage()
    {
        RoomRecentStatistics statistics = RoomRecentStatistics.From(Scored(Row(8), Row(2, remake: true)));

        Assert.Equal(8, statistics.AverageScore.GetValueOrDefault(), 3);
    }

    [Fact]
    public void From_NoMayhemGames_HasNoAverage()
    {
        Assert.Null(RoomRecentStatistics.From(Scored(Row(null), Row(null))).AverageScore);
    }

    [Fact]
    public void From_MoreThanTwentyScoredGames_AveragesTheFirstTwenty()
    {
        ListViewItem[] rows = [.. Enumerable.Range(0, 20).Select(_ => Row(9)), Row(19)];

        Assert.Equal(9, RoomRecentStatistics.From(Scored(rows)).AverageScore.GetValueOrDefault(), 3);
    }

    // ---- nothing to report ----

    [Fact]
    public void From_NoGamesAtAll_ReportsNothing()
    {
        // Zero games is not a KDA of zero and not a win rate of zero: there is nothing to average.
        RoomRecentStatistics statistics = RoomRecentStatistics.From(Info([], []));

        Assert.Equal(0, statistics.Games);
        Assert.Null(statistics.Kda);
        Assert.Null(statistics.WinRate);
    }

    [Fact]
    public void From_MatchesWithoutAWinHistory_StillReportsTheKda()
    {
        // The two lists are read independently, so one being empty does not spoil the other.
        RoomRecentStatistics statistics = RoomRecentStatistics.From(Info([Stat(1, 1, 1)], []));

        Assert.Equal(1, statistics.Games);
        Assert.NotNull(statistics.Kda);
        Assert.Null(statistics.WinRate);
    }

    // ---- the KDA ----

    [Fact]
    public void From_TheKda_IsThreeTimesKillsAndAssistsOverDeaths()
    {
        // Traced: kills and assists 5 + 2 + 1 + 0 = 8, deaths 3 + 4 = 7, so 3 × 8 / 7.
        RoomRecentStatistics statistics = RoomRecentStatistics.From(
            Info([Stat(5, 3, 2), Stat(1, 4, 0)], [true, false])
        );

        Assert.Equal(3 * 8d / 7, statistics.Kda.GetValueOrDefault(), 3);
    }

    [Fact]
    public void From_NoDeathsAtAll_DoesNotDivideByZero()
    {
        // The denominator is floored at one, so a flawless run reads as a large number rather than infinity.
        RoomRecentStatistics statistics = RoomRecentStatistics.From(Info([Stat(1, 0, 0)], []));

        Assert.Equal(3, statistics.Kda.GetValueOrDefault(), 3);
    }

    // ---- the win rate ----

    [Fact]
    public void From_ARemake_IsNotCountedInTheWinRate()
    {
        var info = new PlayerMatchInfo
        {
            WinHistory = [true, false, false],
            MatchItems = [Row(null), Row(null, remake: true), Row(null)],
        };

        Assert.Equal(50, RoomRecentStatistics.From(info).WinRate.GetValueOrDefault(), 3);
    }

    [Fact]
    public void From_ARemake_IsNotCountedInTheGamesOrTheKda()
    {
        var info = new PlayerMatchInfo
        {
            RecentMatches = [Stat(4, 2, 2), Stat(0, 5, 0)],
            MatchItems = [Row(null), Row(null, remake: true)],
        };

        RoomRecentStatistics statistics = RoomRecentStatistics.From(info);

        Assert.Equal((1, 9d), (statistics.Games, statistics.Kda.GetValueOrDefault()));
    }

    [Fact]
    public void From_OnlyRemakes_HaveNoWinRate()
    {
        var info = new PlayerMatchInfo { WinHistory = [false], MatchItems = [Row(null, remake: true)] };

        Assert.Null(RoomRecentStatistics.From(info).WinRate);
    }

    [Fact]
    public void From_TheWinRate_IsTheShareWonAsAPercentage()
    {
        RoomRecentStatistics statistics = RoomRecentStatistics.From(Info([], [true, false, true, false]));

        Assert.Equal(50, statistics.WinRate.GetValueOrDefault(), 3);
    }

    [Fact]
    public void From_EveryGameWon_IsAHundredPercent()
    {
        Assert.Equal(100, RoomRecentStatistics.From(Info([], [true, true])).WinRate.GetValueOrDefault(), 3);
    }

    [Fact]
    public void From_EveryGameLost_IsZeroPercentRatherThanNothing()
    {
        // Zero is a real answer here: games were played and none were won.
        Assert.Equal(0, RoomRecentStatistics.From(Info([], [false, false])).WinRate);
    }

    // ---- the sample size ----

    [Fact]
    public void From_MoreThanTwentyGames_KeepsTwenty()
    {
        // Twenty is the sample; older games say less about how the player is doing now.
        MatchStat[] matches = [.. Enumerable.Range(0, 25).Select(_ => Stat(1, 1, 1))];

        Assert.Equal(20, RoomRecentStatistics.From(Info(matches, [])).Games);
    }

    [Fact]
    public void From_TheFirstTwentyOfTheList_AreTheOnesCounted()
    {
        // Traced: the first twenty are kills of one and deaths of zero, so 3 × 20 / max(1, 0) = 60.
        MatchStat[] matches = [.. Enumerable.Range(0, 20).Select(_ => Stat(1, 0, 0)), Stat(0, 100, 0)];

        Assert.Equal(60, RoomRecentStatistics.From(Info(matches, [])).Kda.GetValueOrDefault(), 3);
    }

    [Fact]
    public void From_AWinHistoryLongerThanTheMatches_IsAlsoCutToTwenty()
    {
        // Traced: twenty-five entries, the first ten wins. Taking twenty keeps ten wins and ten losses, so half.
        RoomRecentStatistics statistics = RoomRecentStatistics.From(
            Info(
                [.. Enumerable.Range(0, 20).Select(_ => Stat(1, 1, 0))],
                [.. Enumerable.Range(0, 25).Select(i => i < 10)]
            )
        );

        Assert.Equal(20, statistics.Games);
        Assert.Equal(50, statistics.WinRate.GetValueOrDefault(), 3);
    }

    // ---- the average team damage rank ----

    [Fact]
    public void From_TeamDamageRanks_AveragesNonNullRanks()
    {
        RoomRecentStatistics statistics = RoomRecentStatistics.From(
            Info([Stat(1, 1, 1, 1), Stat(1, 1, 1, null), Stat(1, 1, 1, 4)], [])
        );

        Assert.Equal(2.5, statistics.AverageDamageRank.GetValueOrDefault(), 3);
        Assert.Equal(2, statistics.DamageRankedGames);
    }

    [Fact]
    public void From_ARemake_IsLeftOutOfTheAverageDamageRank()
    {
        var info = new PlayerMatchInfo
        {
            RecentMatches = [Stat(1, 1, 1, 2), Stat(0, 0, 0, 5)],
            MatchItems = [Row(null), Row(null, remake: true)],
        };

        RoomRecentStatistics statistics = RoomRecentStatistics.From(info);

        Assert.Equal(2, statistics.AverageDamageRank.GetValueOrDefault(), 3);
        Assert.Equal(1, statistics.DamageRankedGames);
    }

    [Fact]
    public void From_MoreThanTwentyGames_AveragesDamageRankOverTheFirstTwenty()
    {
        MatchStat[] matches = [.. Enumerable.Range(0, 20).Select(_ => Stat(1, 1, 1, 2)), Stat(1, 1, 1, 5)];

        RoomRecentStatistics statistics = RoomRecentStatistics.From(Info(matches, []));

        Assert.Equal(2, statistics.AverageDamageRank.GetValueOrDefault(), 3);
        Assert.Equal(20, statistics.DamageRankedGames);
    }

    [Fact]
    public void From_NoDamageRanks_ReportsNullAverageDamageRank()
    {
        RoomRecentStatistics statistics = RoomRecentStatistics.From(Info([Stat(1, 1, 1)], []));

        Assert.Null(statistics.AverageDamageRank);
        Assert.Equal(0, statistics.DamageRankedGames);
    }

    // ---- current champion filter ----

    [Fact]
    public void From_WithChampionFilter_ComputesStatsOnlyForMatchingChampion()
    {
        var ahri1 = Stat(8, 2, 4, 1);
        ahri1.ChampionId = 103;
        var lux = Stat(1, 9, 2, 5);
        lux.ChampionId = 99;
        var ahri2 = Stat(4, 2, 6, 3);
        ahri2.ChampionId = 103;

        var info = new PlayerMatchInfo
        {
            RecentMatches = [ahri1, lux, ahri2],
            WinHistory = [true, false, false],
            MatchItems = [Row(11), Row(3), Row(7)],
            MatchKeys = ["1_100", "2_100", "3_100"],
        };

        RoomRecentStatistics statistics = RoomRecentStatistics.From(info, championId: 103);

        Assert.Equal(2, statistics.Games);
        Assert.Equal(50, statistics.WinRate.GetValueOrDefault(), 3);
        Assert.Equal(9, statistics.AverageScore.GetValueOrDefault(), 3);
        Assert.Equal(2, statistics.ScoredGames);
        Assert.Equal(2, statistics.AverageDamageRank.GetValueOrDefault(), 3);
        Assert.Equal(2, statistics.DamageRankedGames);
        Assert.Equal(3, info.MatchItems.Count);
    }

    [Fact]
    public void From_WithUnplayedChampion_ReportsEmptyStatistics()
    {
        var lux = Stat(5, 1, 5, 1);
        lux.ChampionId = 99;
        var info = new PlayerMatchInfo
        {
            RecentMatches = [lux],
            WinHistory = [true],
            MatchItems = [Row(10)],
        };

        RoomRecentStatistics statistics = RoomRecentStatistics.From(info, championId: 103);

        Assert.Equal(0, statistics.Games);
        Assert.Null(statistics.Kda);
        Assert.Null(statistics.WinRate);
        Assert.Null(statistics.AverageScore);
        Assert.Null(statistics.AverageDamageRank);
    }

    [Fact]
    public void FilterByChampion_WithZeroChampionId_ReturnsEmptyHistory()
    {
        var lux = Stat(5, 1, 5, 1);
        lux.ChampionId = 99;
        var info = new PlayerMatchInfo
        {
            RecentMatches = [lux],
            WinHistory = [true],
            MatchItems = [Row(10)],
            MatchKeys = ["1_100"],
        };

        PlayerMatchInfo filtered = info.FilterByChampion(0);

        Assert.Empty(filtered.RecentMatches);
        Assert.Empty(filtered.WinHistory);
        Assert.Empty(filtered.MatchItems);
        Assert.Empty(filtered.MatchKeys);
        Assert.Single(info.MatchItems);
    }
}
