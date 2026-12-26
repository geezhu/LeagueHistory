using League.Controls;
using League.Models;
using League.Services;
using League.Tests.Support;
using Xunit;

namespace League.Tests.Controls;

[Trait("Category", "UI")]
public sealed class InGameFullPanelFormTests
{
    [Fact]
    public void ApplySnapshot_SwitchesBetweenOverviewTabs_WithoutError()
    {
        UiHost.Run(_ =>
        {
            using var form = new InGameFullPanelForm(id => $"英雄{id}");

            form.ApplySnapshot(OverlaySharedSnapshot.Empty, 120.0, OverlayVoiceSnapshot.Empty, "就绪");
            form.SelectTab(1);
            form.ApplySnapshot(OverlaySharedSnapshot.Empty, 120.0, OverlayVoiceSnapshot.Empty, "控制");
            form.SelectTab(2);
            form.ApplySnapshot(OverlaySharedSnapshot.Empty, 120.0, OverlayVoiceSnapshot.Empty, "兵线");

            Assert.Equal(2, form.ActiveTab);
        });
    }
}
