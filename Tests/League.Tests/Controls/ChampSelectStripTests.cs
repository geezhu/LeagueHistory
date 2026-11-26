using League.Controls;
using League.Models;
using League.Tests.Support;
using Newtonsoft.Json.Linq;

namespace League.Tests.Controls;

[Trait("Category", "UI")]
public class ChampSelectStripTests
{
    private static Task<Image?> NoIcon(int id) => Task.FromResult<Image?>(null);

    private static JObject Session(int[] mine) =>
        new()
        {
            ["myTeam"] = new JArray(mine.Select((id, cell) => new JObject { ["cellId"] = cell, ["championId"] = id })),
        };

    [Fact]
    public void IconBounds_NextSeat_SitsOneIconAndGapToTheRight()
    {
        Assert.Equal(
            ChampSelectStrip.IconSize + ChampSelectStrip.IconGap,
            ChampSelectStrip.IconBounds(1).X - ChampSelectStrip.IconBounds(0).X
        );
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

            record.Update(Session([1, 2, 3]));

            Assert.Equal((3, true), (strip.Controls.Count, strip.Visible));
        });
    }

    [Fact]
    public void Strip_Reset_RemovesTheIcons()
    {
        UiHost.Run(_ =>
        {
            var record = new ChampSelectRecord();
            using var strip = new ChampSelectStrip(record, NoIcon);
            record.Update(Session([1, 2]));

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

            record.Update(Session([1]));
            record.Update(Session([1, 2]));

            Assert.Equal([1, 2], loaded);
        });
    }
}
