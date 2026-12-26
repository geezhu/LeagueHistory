using League.Controls;
using League.Models;
using League.Tests.Support;
using Newtonsoft.Json.Linq;
using Xunit;

namespace League.Tests.Controls;

[Trait("Category", "UI")]
public sealed class OverlayChampionDetailViewTests
{
    [Fact]
    public void ApplyDetailPayload_PopulatesSubTabsAndSwitchesCleanly()
    {
        UiHost.Run(_ =>
        {
            using var view = new OverlayChampionDetailView(id => $"英雄{id}");
            var payload = new JObject
            {
                ["mode"] = "海克斯大乱斗",
                ["source"] = "arammeta",
                ["sections"] = new JArray
                {
                    new JObject
                    {
                        ["tab"] = "builds",
                        ["title"] = "推荐装备",
                        ["layout"] = "equipment",
                        ["rows"] = new JArray
                        {
                            new JObject
                            {
                                ["title"] = "",
                                ["winRateText"] = "胜率 54.0%",
                                ["pickRateText"] = "使用率 12.0%",
                                ["icons"] = new JArray { new JObject { ["name"] = "中娅沙漏" } },
                            },
                        },
                    },
                    new JObject
                    {
                        ["tab"] = "augments",
                        ["title"] = "黄金强化",
                        ["rows"] = new JArray
                        {
                            new JObject
                            {
                                ["title"] = "坦克引擎",
                                ["initials"] = "tkyq",
                                ["description"] = "增加生命值",
                            },
                        },
                    },
                },
            };

            view.ApplyContext(OverlaySharedSnapshot.Empty, 0);
            view.ApplyDetailPayload(payload);
            view.SelectSubTab(2);
            view.SelectSubTab(3);

            Assert.Equal(3, view.ActiveSubTab);
        });
    }
}
