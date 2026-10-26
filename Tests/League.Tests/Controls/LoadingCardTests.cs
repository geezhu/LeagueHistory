using League.Controls;
using League.Tests.Support;

namespace League.Tests.Controls;

/// <summary>
/// The small card the main window floats over itself during a short wait, such as opening a player's profile.
/// </summary>
[Trait("Category", "UI")]
public class LoadingCardTests
{
    [Fact]
    public void New_Message_ShowsTheMessage()
    {
        UiHost.Run(_ =>
        {
            using var card = new LoadingCard("正在打开玩家主页…");

            var labels = card.Controls.OfType<Label>().Select(label => label.Text);

            Assert.Contains("正在打开玩家主页…", labels);
        });
    }

    [Fact]
    public void New_Message_WaitsWithALoadingBar()
    {
        UiHost.Run(_ =>
        {
            using var card = new LoadingCard("正在加载");

            var bars = card.Controls.OfType<ProgressBar>();

            Assert.IsType<LoadingBar>(Assert.Single(bars));
        });
    }

    [Fact]
    public void New_Message_IsOpaque()
    {
        UiHost.Run(_ =>
        {
            using var card = new LoadingCard("正在加载");

            Assert.Equal(255, card.BackColor.A);
        });
    }

    [Theory]
    [InlineData(280)]
    [InlineData(160)]
    public void Width_Changed_KeepsEveryPartInsideTheCard(int width)
    {
        UiHost.Run(_ =>
        {
            using var card = new LoadingCard("正在加载");

            card.Width = width;

            Assert.All(card.Controls.Cast<Control>(), part => Assert.True(card.ClientRectangle.Contains(part.Bounds)));
        });
    }
}
