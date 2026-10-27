using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Tests.Models;

public class ChampSelectPickTests
{
    [Fact]
    public void From_LocalPlayerHasPicked_ReturnsTheirChampionAndPuuid()
    {
        var session = JObject.Parse(
            """{"localPlayerCellId":2,"myTeam":[{"cellId":1,"championId":10},{"cellId":2,"championId":157,"puuid":"me"}]}"""
        );

        var pick = ChampSelectPick.From(session);

        Assert.Equal((157, "me", true), (pick.Hero, pick.Puuid, pick.Present));
    }

    [Fact]
    public void From_NotPickedYet_FallsBackToTheLastPickAction()
    {
        var session = JObject.Parse(
            """
            {"localPlayerCellId":2,"myTeam":[{"cellId":2,"championId":0,"puuid":"me"}],
             "actions":[[{"actorCellId":2,"type":"ban","championId":99},{"actorCellId":2,"type":"pick","championId":0}],
                        [{"actorCellId":2,"type":"pick","championId":86},{"actorCellId":3,"type":"pick","championId":5}]]}
            """
        );

        var pick = ChampSelectPick.From(session);

        Assert.Equal(86, pick.Hero);
    }

    [Fact]
    public void From_LocalPlayerNotInTheTeam_IsNotPresent()
    {
        var session = JObject.Parse("""{"localPlayerCellId":9,"myTeam":[{"cellId":1,"championId":10}]}""");

        var pick = ChampSelectPick.From(session);

        Assert.False(pick.Present);
    }

    [Theory]
    [InlineData("MIDDLE", "mid")]
    [InlineData("BOTTOM", "adc")]
    [InlineData("UTILITY", "support")]
    [InlineData("TOP", "top")]
    [InlineData("JUNGLE", "jungle")]
    [InlineData("", null)]
    public void From_AssignedPosition_IsNamedTheWayOpggDoes(string assigned, string? lane)
    {
        var session = JObject.Parse(
            "{\"localPlayerCellId\":0,\"myTeam\":[{\"cellId\":0,\"championId\":1,\"assignedPosition\":\""
                + assigned
                + "\"}]}"
        );

        Assert.Equal(lane, ChampSelectPick.From(session).Lane);
    }

    [Theory]
    [InlineData("", "me", true)]
    [InlineData("00000000-0000-0000-0000-000000000000", "me", true)]
    [InlineData("me", "me", true)]
    [InlineData("someone-else", "me", false)]
    public void MatchesPuuid_Identity_AcceptsBlankZeroAndExpected(string identity, string expected, bool matches)
    {
        Assert.Equal(matches, ChampSelectPick.MatchesPuuid(identity, expected));
    }
}
