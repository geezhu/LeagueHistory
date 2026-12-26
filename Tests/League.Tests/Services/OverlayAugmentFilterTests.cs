using League.Services;
using Newtonsoft.Json.Linq;
using Xunit;

namespace League.Tests.Services;

public sealed class OverlayAugmentFilterTests
{
    [Fact]
    public void Filter_ByPinyinInitials_RanksNameMatchesBeforeDescriptionMatches()
    {
        var sections = new[]
        {
            new JObject
            {
                ["title"] = "黄金强化",
                ["rows"] = new JArray
                {
                    new JObject
                    {
                        ["title"] = "歌利亚巨人",
                        ["description"] = "效果类似坦克引擎的血量加成",
                        ["initials"] = "glyjr",
                    },
                    new JObject
                    {
                        ["title"] = "坦克引擎",
                        ["description"] = "参与击杀获得最大生命值层数",
                        ["initials"] = "tkyq",
                    },
                },
            },
        };

        var byInitials = OverlayAugmentFilter.Filter(sections, "tkyq");
        var byChinese = OverlayAugmentFilter.Filter(sections, "坦克引擎");

        Assert.Single(byInitials);
        Assert.Equal("坦克引擎", (string?)byInitials[0].Row["title"]);
        Assert.Equal(2, byChinese.Count);
        Assert.Equal("坦克引擎", (string?)byChinese[0].Row["title"]);
        Assert.True(byChinese[0].NameMatch);
        Assert.False(byChinese[1].NameMatch);
    }
}
