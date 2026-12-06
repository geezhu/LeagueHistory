using League.Models;
using Newtonsoft.Json.Linq;
using Xunit;

namespace League.Tests.Models;

public sealed class MatchSelfPresenceTests
{
    private const string SelfPuuid = "self-puuid-1111";
    private const string OtherPuuid = "other-puuid-2222";

    [Theory]
    [InlineData("other-puuid-2222", "self-puuid-1111", true)]
    [InlineData("self-puuid-1111", "SELF-PUUID-1111", false)]
    [InlineData("", "self-puuid-1111", false)]
    [InlineData("other-puuid-2222", "", false)]
    public void IsViewingOtherPlayer_VariousPuuids_ReturnsExpected(string viewed, string self, bool expected)
    {
        bool actual = MatchSelfPresence.IsViewingOtherPlayer(viewed, self);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Evaluate_ViewingOwnHistory_ReturnsAbsent()
    {
        using var match = BuildMatch(SelfPuuid, teamSelf: 100, teamOther: 100, includeSelf: true);

        var presence = MatchSelfPresence.Evaluate(match, SelfPuuid);

        Assert.False(presence.Present);
        Assert.Equal(MatchSelfRelation.None, presence.Relation);
    }

    [Fact]
    public void Evaluate_OtherHistoryWithSelfOnSameTeam_ReturnsTeammateAndTooltip()
    {
        using var match = BuildMatch(OtherPuuid, teamSelf: 100, teamOther: 100, includeSelf: true);

        var presence = MatchSelfPresence.Evaluate(match, SelfPuuid);

        Assert.True(presence.Present);
        Assert.Equal(MatchSelfRelation.Teammate, presence.Relation);
        Assert.Equal("我", presence.BadgeText);
        Assert.Equal("本局与你同队 · 齐天大圣 8/3/12", presence.TooltipText);
    }

    [Fact]
    public void Evaluate_OtherHistoryWithSelfOnOppositeTeam_ReturnsOpponentAndTooltip()
    {
        using var match = BuildMatch(OtherPuuid, teamSelf: 200, teamOther: 100, includeSelf: true);

        var presence = MatchSelfPresence.Evaluate(match, SelfPuuid);

        Assert.True(presence.Present);
        Assert.Equal(MatchSelfRelation.Opponent, presence.Relation);
        Assert.Equal("本局与你对位 · 齐天大圣 8/3/12", presence.TooltipText);
    }

    [Fact]
    public void Evaluate_OtherHistoryWithoutSelf_ReturnsAbsent()
    {
        using var match = BuildMatch(OtherPuuid, teamSelf: 100, teamOther: 100, includeSelf: false);

        var presence = MatchSelfPresence.Evaluate(match, SelfPuuid);

        Assert.False(presence.Present);
    }

    [Fact]
    public void ContainsPlayer_HandlesSgpAndLcuShapes()
    {
        var sgp = new JObject
        {
            ["json"] = new JObject { ["participants"] = new JArray(new JObject { ["puuid"] = SelfPuuid }) },
        };
        var lcu = new JObject
        {
            ["participants"] = new JArray(new JObject { ["participantId"] = 3 }),
            ["participantIdentities"] = new JArray(
                new JObject
                {
                    ["participantId"] = 3,
                    ["player"] = new JObject { ["puuid"] = SelfPuuid },
                }
            ),
        };

        Assert.True(MatchSelfPresence.ContainsPlayer(sgp, SelfPuuid));
        Assert.True(MatchSelfPresence.ContainsPlayer(lcu, SelfPuuid));
        Assert.False(MatchSelfPresence.ContainsPlayer(sgp, "someone-else"));
    }

    [Fact]
    public async Task OutcomeHistoryPager_WithSelfFilterPredicate_ReturnsOnlyMatchingGames()
    {
        var records = new[]
        {
            MakeGame(OtherPuuid, win: true, includeSelf: false),
            MakeGame(OtherPuuid, win: true, includeSelf: true),
            MakeGame(OtherPuuid, win: false, includeSelf: true),
        };
        var pager = new OutcomeHistoryPager();

        var page = await pager.LoadPage(
            1,
            5,
            g => MatchSelfPresence.ContainsPlayer(g, SelfPuuid),
            (offset, count) => Task.FromResult(new JArray(records.Skip(offset).Take(count)))
        );

        Assert.Equal(2, page.Count);
        Assert.Equal(2, pager.Matches);
    }

    private static MatchInfo BuildMatch(string viewedPuuid, int teamSelf, int teamOther, bool includeSelf)
    {
        var participants = new List<JObject>
        {
            new()
            {
                ["puuid"] = OtherPuuid,
                ["teamId"] = teamOther,
                ["championName"] = "盖伦",
                ["kills"] = 4,
                ["deaths"] = 5,
                ["assists"] = 6,
            },
        };
        if (includeSelf)
        {
            participants.Add(
                new JObject
                {
                    ["puuid"] = SelfPuuid,
                    ["teamId"] = teamSelf,
                    ["championName"] = "齐天大圣",
                    ["kills"] = 8,
                    ["deaths"] = 3,
                    ["assists"] = 12,
                }
            );
        }

        return new MatchInfo { CurrPuuid = viewedPuuid, AllParticipants = participants };
    }

    private static JObject MakeGame(string viewedPuuid, bool win, bool includeSelf)
    {
        var participants = new JArray(new JObject { ["puuid"] = viewedPuuid, ["win"] = win });
        if (includeSelf)
        {
            participants.Add(new JObject { ["puuid"] = SelfPuuid, ["win"] = win });
        }

        return new JObject { ["participants"] = participants };
    }
}
