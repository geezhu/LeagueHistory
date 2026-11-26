using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Tests.Models;

/// <summary>Which champions the record keeps from a champion select session.</summary>
public class ChampSelectRecordTests
{
    private static JObject Session(params int[] bench) =>
        new() { ["benchChampions"] = new JArray(bench.Select(id => new JObject { ["championId"] = id })) };

    private static string Describe(ChampSelectRecord record) => string.Join(",", record.Champions);

    [Fact]
    public void Update_Bench_KeepsTheListedOrder()
    {
        var record = new ChampSelectRecord();

        record.Update(Session(7, 3, 5));

        Assert.Equal("7,3,5", Describe(record));
    }

    [Fact]
    public void Update_OurTeam_IsNotRecorded()
    {
        var record = new ChampSelectRecord();
        var session = Session(3);
        session["myTeam"] = new JArray(new JObject { ["cellId"] = 0, ["championId"] = 9 });

        record.Update(session);

        Assert.Equal("3", Describe(record));
    }

    [Fact]
    public void Update_EntriesWithoutAChampion_AreLeftOut()
    {
        var record = new ChampSelectRecord();

        record.Update(Session(3, 0, 7));

        Assert.Equal("3,7", Describe(record));
    }

    [Fact]
    public void Update_ChangedBench_ReplacesTheEarlierOne()
    {
        var record = new ChampSelectRecord();
        record.Update(Session(3, 4));

        record.Update(Session(9));

        Assert.Equal("9", Describe(record));
    }

    [Fact]
    public void Update_SessionWithoutABench_KeepsWhatWasRecorded()
    {
        var record = new ChampSelectRecord();
        record.Update(Session(3));

        record.Update(new JObject());

        Assert.Equal("3", Describe(record));
    }

    [Fact]
    public void Update_SameBenchAgain_DoesNotRaiseChanged()
    {
        var record = new ChampSelectRecord();
        record.Update(Session(3));
        int raised = 0;
        record.Changed += () => raised++;

        record.Update(Session(3));

        Assert.Equal(0, raised);
    }

    [Fact]
    public void Update_NewBench_RaisesChangedOnce()
    {
        var record = new ChampSelectRecord();
        int raised = 0;
        record.Changed += () => raised++;

        record.Update(Session(3));

        Assert.Equal(1, raised);
    }

    [Fact]
    public void Reset_AfterABench_IsEmpty()
    {
        var record = new ChampSelectRecord();
        record.Update(Session(3));

        record.Reset();

        Assert.True(record.IsEmpty);
    }
}
