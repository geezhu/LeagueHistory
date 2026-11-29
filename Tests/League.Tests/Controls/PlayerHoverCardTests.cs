using League.Controls;

namespace League.Tests.Controls;

/// <summary>Where the card over a scoreboard avatar sits relative to the pointer, and on a small screen.</summary>
public class PlayerHoverCardTests
{
    private static readonly Rectangle Screen = new(0, 0, 1920, 1040);
    private static readonly Size Card = new(470, 350);

    [Fact]
    [Trait("Category", "UI")]
    public void Constructor_NewCard_StaysAboveTheMainWindowAfterItIsActivatedAgain()
    {
        using var card = new PlayerHoverCard();

        Assert.True(card.TopMost);
    }

    [Fact]
    public void Placement_RoomOnBothSides_PutsTheCardBelowAndRightOfThePointer()
    {
        Point at = PlayerHoverCard.Placement(new Point(300, 200), Card, Screen);

        Assert.Equal(new Point(316, 216), at);
    }

    [Fact]
    public void Placement_NoRoomOnTheRight_PutsTheCardLeftOfThePointer()
    {
        Point at = PlayerHoverCard.Placement(new Point(1800, 200), Card, Screen);

        Assert.Equal(1800 - 16 - 470, at.X);
    }

    [Fact]
    public void Placement_NoRoomBelow_PutsTheCardAboveThePointer()
    {
        Point at = PlayerHoverCard.Placement(new Point(300, 900), Card, Screen);

        Assert.Equal(900 - 16 - 350, at.Y);
    }

    [Fact]
    public void Placement_ACardLargerThanTheSpaceOnEitherSide_StaysOnTheScreen()
    {
        Point at = PlayerHoverCard.Placement(new Point(100, 100), new Size(2000, 1200), Screen);

        Assert.Equal(new Point(0, 0), at);
    }
}
