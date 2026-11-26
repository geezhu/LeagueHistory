using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Tests.Models;

/// <summary>Which champions the record keeps from a champion select session.</summary>
public class ChampSelectRecordTests
{
    private static JObject Session(int[] mine, int[]? theirs = null)
    {
        var session = new JObject { ["myTeam"] = Team(mine) };
        if (theirs != null)
        {
            session["theirTeam"] = Team(theirs);
        }

        return session;
    }

    private static string Describe(ChampSelectRecord record) =>
        string.Join(",", record.Allies) + "|" + string.Join(",", record.Enemies);

    private static JArray Team(int[] champions) =>
        new(champions.Select((id, cell) => new JObject { ["cellId"] = cell, ["championId"] = id }));

    [Fact]
    public void Update_BothTeams_KeepsPicksInSeatOrder()
    {
        var record = new ChampSelectRecord();

        record.Update(Session([3, 5, 7], [11, 13]));

        Assert.Equal("3,5,7|11,13", Describe(record));
    }

    [Fact]
    public void Update_SeatsWithoutAPick_AreLeftOut()
    {
        var record = new ChampSelectRecord();

        record.Update(Session([3, 0, 7], [0, 0]));

        Assert.Equal("3,7|", Describe(record));
    }

    [Fact]
    public void Update_ChangedPick_ReplacesTheEarlierOne()
    {
        var record = new ChampSelectRecord();
        record.Update(Session([3]));

        record.Update(Session([9]));

        Assert.Equal([9], record.Allies);
    }

    [Fact]
    public void Update_SessionWithoutATeam_KeepsWhatWasRecorded()
    {
        var record = new ChampSelectRecord();
        record.Update(Session([3]));

        record.Update(new JObject());

        Assert.Equal([3], record.Allies);
    }

    [Fact]
    public void Update_SamePicksAgain_DoesNotRaiseChanged()
    {
        var record = new ChampSelectRecord();
        record.Update(Session([3], [4]));
        int raised = 0;
        record.Changed += () => raised++;

        record.Update(Session([3], [4]));

        Assert.Equal(0, raised);
    }

    [Fact]
    public void Update_NewPick_RaisesChangedOnce()
    {
        var record = new ChampSelectRecord();
        int raised = 0;
        record.Changed += () => raised++;

        record.Update(Session([3]));

        Assert.Equal(1, raised);
    }

    [Fact]
    public void Reset_AfterPicks_IsEmpty()
    {
        var record = new ChampSelectRecord();
        record.Update(Session([3], [4]));

        record.Reset();

        Assert.True(record.IsEmpty);
    }
}
