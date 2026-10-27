using League.Models;
using League.Parsers;
using League.Tests.Support;
using Newtonsoft.Json.Linq;

namespace League.Tests.Parsers;

/// <summary>
/// The lazy half of a history row, run on a hand-built participant list and a resource table that answers from the
/// ids alone: no client, no assets and no <c>Globals</c>.
/// </summary>
public class MatchRowLoaderTests
{
    private const string SelfPuuid = "self-puuid";

    [Fact]
    public async Task LoadAsync_SelfParticipant_FillsSpellsAndItemsFromTheirIds()
    {
        MatchInfo info = InfoWith(Participant(SelfPuuid, 100, spell1: 4, spell2: 14, item0: 3089));
        var loader = new MatchRowLoader(new FakeGameResources());

        await loader.LoadAsync(info, "1", "玩家", "0001");

        Assert.Equal(["spell-4", "spell-14"], info.SpellNames);
        Assert.Equal(3089, info.Items.Single().Id);
        Assert.Equal("item-3089", info.Items.Single().Name);
    }

    [Fact]
    public async Task LoadAsync_ParticipantsOfBothTeams_SplitsThemIntoBlueAndRed()
    {
        MatchInfo info = InfoWith(
            Participant(SelfPuuid, 100, summonerId: 1),
            Participant("ally", 100, summonerId: 2),
            Participant("enemy", 200, summonerId: 3)
        );
        var loader = new MatchRowLoader(new FakeGameResources());

        await loader.LoadAsync(info, "1", "玩家", "0001");

        Assert.Equal(2, info.BlueTeam.Count);
        Assert.Single(info.RedTeam);
    }

    [Fact]
    public async Task LoadAsync_SelfIsMatchedBySummonerId()
    {
        MatchInfo info = InfoWith(Participant(SelfPuuid, 100, summonerId: 1), Participant("ally", 100, summonerId: 2));
        var loader = new MatchRowLoader(new FakeGameResources());

        await loader.LoadAsync(info, "2", "玩家", "0001");

        Assert.Equal(1, info.BlueTeam.Count(player => player.IsSelf));
        Assert.Equal(2, info.BlueTeam.Single(player => player.IsSelf).SummonerId);
    }

    [Fact]
    public async Task LoadAsync_NoParticipantMatchesThePuuid_ChangesNothing()
    {
        MatchInfo info = InfoWith(Participant("someone-else", 100));
        var loader = new MatchRowLoader(new FakeGameResources());

        await loader.LoadAsync(info, "1", "玩家", "0001");

        Assert.Empty(info.BlueTeam ?? []);
        Assert.Null(info.SpellNames[0]);
    }

    private static MatchInfo InfoWith(params JObject[] participants) =>
        new() { CurrPuuid = SelfPuuid, AllParticipants = [.. participants] };

    private static JObject Participant(
        string puuid,
        int teamId,
        long summonerId = 0,
        int spell1 = 0,
        int spell2 = 0,
        int item0 = 0
    ) =>
        new()
        {
            ["puuid"] = puuid,
            ["teamId"] = teamId,
            ["summonerId"] = summonerId,
            ["championId"] = 0,
            ["spell1Id"] = spell1,
            ["spell2Id"] = spell2,
            ["item0"] = item0,
        };
}
