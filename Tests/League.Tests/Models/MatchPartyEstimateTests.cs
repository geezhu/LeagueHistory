using League.Models;
using Newtonsoft.Json.Linq;
using Xunit;

namespace League.Tests.Models;

public sealed class MatchPartyEstimateTests
{
    private const string Viewed = "viewed-puuid";

    [Fact]
    public void EstimateAll_AllRandomTeammates_ReturnsEmpty()
    {
        var games = new[]
        {
            MakeGame(1, 1000, [Viewed, "a1", "a2", "a3", "a4"], ["e1", "e2", "e3", "e4", "e5"]),
            MakeGame(2, 2000, [Viewed, "b1", "b2", "b3", "b4"], ["e1", "e2", "e3", "e4", "e5"]),
        };

        var estimates = MatchPartyEstimate.EstimateAll(Viewed, games);

        Assert.Empty(estimates);
    }

    [Fact]
    public void EstimateAll_ConsecutiveDuoThenTrio_DistinguishesPartySizePerGame()
    {
        long t0 = 1_700_000_000_000;
        var games = new[]
        {
            MakeGame(1, t0, [Viewed, "friendA", "r1", "r2", "r3"], ["e1", "e2", "e3", "e4", "e5"]),
            MakeGame(2, t0 + 1_800_000, [Viewed, "friendA", "friendB", "r4", "r5"], ["e1", "e2", "e3", "e4", "e5"]),
            MakeGame(3, t0 + 3_600_000, [Viewed, "friendA", "friendB", "r6", "r7"], ["e1", "e2", "e3", "e4", "e5"]),
        };

        var estimates = MatchPartyEstimate.EstimateAll(Viewed, games);

        Assert.Equal(2, estimates["1"].Size);
        Assert.Equal("2排", estimates["1"].BadgeText);
        Assert.Equal(3, estimates["2"].Size);
        Assert.Equal("3排", estimates["2"].BadgeText);
        Assert.Equal(3, estimates["3"].Size);
        Assert.Contains("推断 3 排", estimates["3"].TooltipText);
        Assert.Contains("friendA", estimates["3"].TooltipText);
    }

    [Fact]
    public void EstimateAll_RepeatedOpponent_IsNotCountedAsPremadeTeammate()
    {
        long t0 = 1_700_000_000_000;
        var games = new[]
        {
            MakeGame(1, t0, [Viewed, "r1", "r2", "r3", "r4"], ["sameEnemy", "e2", "e3", "e4", "e5"]),
            MakeGame(2, t0 + 1_800_000, [Viewed, "r5", "r6", "r7", "r8"], ["sameEnemy", "e2", "e3", "e4", "e5"]),
        };

        var estimates = MatchPartyEstimate.EstimateAll(Viewed, games);

        Assert.Empty(estimates);
    }

    [Fact]
    public void EstimateAll_FiveStack_ReturnsFivePremade()
    {
        long t0 = 1_700_000_000_000;
        var games = new[]
        {
            MakeGame(1, t0, [Viewed, "f1", "f2", "f3", "f4"], ["e1", "e2", "e3", "e4", "e5"]),
            MakeGame(2, t0 + 1_800_000, [Viewed, "f1", "f2", "f3", "f4"], ["e6", "e7", "e8", "e9", "e10"]),
        };

        var estimates = MatchPartyEstimate.EstimateAll(Viewed, games);

        Assert.Equal(5, estimates["1"].Size);
        Assert.Equal("5排", estimates["1"].BadgeText);
    }

    private static JObject MakeGame(long id, long timestamp, string[] blueTeam, string[] redTeam)
    {
        var participants = new JArray();
        foreach (string p in blueTeam)
        {
            participants.Add(
                new JObject
                {
                    ["puuid"] = p,
                    ["teamId"] = 100,
                    ["riotIdGameName"] = p,
                }
            );
        }

        foreach (string p in redTeam)
        {
            participants.Add(
                new JObject
                {
                    ["puuid"] = p,
                    ["teamId"] = 200,
                    ["riotIdGameName"] = p,
                }
            );
        }

        return new JObject
        {
            ["json"] = new JObject
            {
                ["gameId"] = id,
                ["gameStartTimestamp"] = timestamp,
                ["participants"] = participants,
            },
        };
    }
}
