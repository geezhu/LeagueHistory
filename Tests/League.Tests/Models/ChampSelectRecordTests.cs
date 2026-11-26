using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Tests.Models;

/// <summary>Which champions the record keeps from a champion select session.</summary>
public class ChampSelectRecordTests
{
    private static JObject Session(int[] mine) =>
        new()
        {
            ["myTeam"] = new JArray(mine.Select((id, cell) => new JObject { ["cellId"] = cell, ["championId"] = id })),
        };

    private static string Describe(ChampSelectRecord record) => string.Join(",", record.Champions);

    [Fact]
    public void Update_OurTeam_KeepsPicksInSeatOrder()
    {
        var record = new ChampSelectRecord();

        record.Update(Session([3, 5, 7]));

        Assert.Equal("3,5,7", Describe(record));
    }

    [Fact]
    public void Update_EnemyTeam_IsNotRecorded()
    {
        var record = new ChampSelectRecord();
        var session = Session([3]);
        session["theirTeam"] = new JArray(new JObject { ["cellId"] = 5, ["championId"] = 9 });

        record.Update(session);

        Assert.Equal("3", Describe(record));
    }

    [Fact]
    public void Update_SeatsWithoutAPick_AreLeftOut()
    {
        var record = new ChampSelectRecord();

        record.Update(Session([3, 0, 7]));

        Assert.Equal("3,7", Describe(record));
    }

    [Fact]
    public void Update_ChangedPick_ReplacesTheEarlierOne()
    {
        var record = new ChampSelectRecord();
        record.Update(Session([3]));

        record.Update(Session([9]));

        Assert.Equal("9", Describe(record));
    }

    [Fact]
    public void Update_SessionWithoutATeam_KeepsWhatWasRecorded()
    {
        var record = new ChampSelectRecord();
        record.Update(Session([3]));

        record.Update(new JObject());

        Assert.Equal("3", Describe(record));
    }

    [Fact]
    public void Update_SamePicksAgain_DoesNotRaiseChanged()
    {
        var record = new ChampSelectRecord();
        record.Update(Session([3]));
        int raised = 0;
        record.Changed += () => raised++;

        record.Update(Session([3]));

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
        record.Update(Session([3]));

        record.Reset();

        Assert.True(record.IsEmpty);
    }
}
