using League.Controls;
using League.Models;
using League.Tests.Support;
using Xunit;

namespace League.Tests.Controls;

[Trait("Category", "UI")]
public sealed class OverlaySkillsStatsViewTests
{
    [Fact]
    public void ApplyPlayer_WithEmptySnapshot_RendersWithoutError()
    {
        UiHost.Run(_ =>
        {
            using var view = new OverlaySkillsStatsView();
            var player = new LoadingPlayer("p1", "Tester", "puuid-1", 1, 103, 100, true);

            view.ApplyPlayer(OverlaySharedSnapshot.Empty, player, 180.0);

            Assert.True(view.Controls.Count > 0);
        });
    }
}
