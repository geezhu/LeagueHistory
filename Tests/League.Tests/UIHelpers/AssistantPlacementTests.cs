using League.UIHelpers;

namespace League.Tests.UIHelpers;

public class AssistantPlacementTests
{
    private static readonly Rectangle Screen = new(0, 0, 1920, 1080);
    private static readonly Size Panel = new(320, 630);

    [Fact]
    public void Beside_RoomOnTheLeft_SitsFlushAgainstTheClientsLeftEdge()
    {
        var client = new Rectangle(500, 100, 800, 700);

        var bounds = AssistantPlacement.Beside(client, Screen, Panel, gap: 6);

        Assert.Equal(174, bounds.Left);
    }

    [Fact]
    public void Beside_NoRoomOnTheLeft_FallsBackToTheRight()
    {
        var client = new Rectangle(100, 100, 1000, 700);

        var bounds = AssistantPlacement.Beside(client, Screen, Panel, gap: 6);

        Assert.Equal(1106, bounds.Left);
    }

    [Fact]
    public void Beside_NeitherSideFits_StaysOnScreen()
    {
        var screen = new Rectangle(-1280, 0, 1280, 720);
        var client = new Rectangle(-1280, 0, 1280, 720);

        var bounds = AssistantPlacement.Beside(client, screen, new Size(320, 900), gap: 6);

        Assert.True(screen.Contains(bounds));
    }

    [Fact]
    public void TabBeside_PanelOnTheLeft_SitsAtTheClientsLeftEdgeCentredVertically()
    {
        var client = new Rectangle(500, 100, 800, 700);
        var panel = AssistantPlacement.Beside(client, Screen, Panel, gap: 0);

        var tab = AssistantPlacement.TabBeside(client, Screen, panel, new Size(26, 120));

        Assert.Equal((client.Left, 390), (tab.Right, tab.Top));
    }

    [Fact]
    public void TabBeside_PanelOnTheRight_SitsAtTheClientsRightEdge()
    {
        var client = new Rectangle(100, 100, 1000, 700);
        var panel = AssistantPlacement.Beside(client, Screen, Panel, gap: 0);

        var tab = AssistantPlacement.TabBeside(client, Screen, panel, new Size(26, 120));

        Assert.Equal(client.Right, tab.Left);
    }
}
