using League.Controls;
using League.Models;
using League.Tests.Support;
using Newtonsoft.Json.Linq;

namespace League.Tests.Controls;

[Trait("Category", "UI")]
public class ChampSelectStripTests
{
    private static Task<Image?> NoIcon(int id) => Task.FromResult<Image?>(null);

    private static JObject Session(int[] mine, int[] theirs) =>
        new()
        {
            ["myTeam"] = new JArray(mine.Select((id, cell) => new JObject { ["cellId"] = cell, ["championId"] = id })),
            ["theirTeam"] = new JArray(
                theirs.Select((id, cell) => new JObject { ["cellId"] = cell + 5, ["championId"] = id })
            ),
        };

    [Fact]
    public void IconBounds_EnemySeats_ComeAfterOurTeamAndTheGap()
    {
        var lastAlly = ChampSelectStrip.IconBounds(true, 4);
        var firstEnemy = ChampSelectStrip.IconBounds(false, 0);

        Assert.Equal(ChampSelectStrip.TeamGap + ChampSelectStrip.IconGap, firstEnemy.X - lastAlly.Right);
    }

    [Fact]
    public void Strip_WithoutPicks_IsHidden()
    {
        UiHost.Run(_ =>
        {
            using var strip = new ChampSelectStrip(new ChampSelectRecord(), NoIcon);

            Assert.False(strip.Visible);
        });
    }

    [Fact]
    public void Strip_AfterPicks_ShowsOneIconPerChampion()
    {
        UiHost.Run(_ =>
        {
            var record = new ChampSelectRecord();
            using var strip = new ChampSelectStrip(record, NoIcon);

            record.Update(Session([1, 2, 3], [4, 5]));

            Assert.Equal((5, true), (strip.Controls.Count, strip.Visible));
        });
    }

    [Fact]
    public void Strip_Reset_RemovesTheIcons()
    {
        UiHost.Run(_ =>
        {
            var record = new ChampSelectRecord();
            using var strip = new ChampSelectStrip(record, NoIcon);
            record.Update(Session([1, 2], []));

            record.Reset();

            Assert.Equal((0, false), (strip.Controls.Count, strip.Visible));
        });
    }

    [Fact]
    public void Strip_SameChampionAgain_LoadsItsPortraitOnce()
    {
        UiHost.Run(_ =>
        {
            var record = new ChampSelectRecord();
            var loaded = new List<int>();
            using var strip = new ChampSelectStrip(
                record,
                id =>
                {
                    loaded.Add(id);
                    return NoIcon(id);
                }
            );

            record.Update(Session([1], []));
            record.Update(Session([1, 2], []));

            Assert.Equal([1, 2], loaded);
        });
    }
}
