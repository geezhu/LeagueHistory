using System.Drawing;
using League.Services;
using Xunit;

namespace League.Tests.Services;

public sealed class InGameOverlayLayoutTests
{
    [Fact]
    public void BallPlacement_ClampsInsideGameBoundsAndRoundTripsRelativeCoords()
    {
        var game = new Rectangle(100, 50, 1920, 1080);
        var orbSize = new Size(44, 44);

        var placed = InGameOverlayLayout.BallPlacement(game, orbSize, 0.96, 0.38);
        var (relX, relY) = InGameOverlayLayout.RelativeBallPosition(game, placed);

        Assert.True(game.Contains(placed));
        Assert.InRange(relX, 0.93, 0.98);
        Assert.InRange(relY, 0.36, 0.40);
    }

    [Fact]
    public void DrawerPlacement_BallOnRightHalf_OpensDrawerToLeftOfBall()
    {
        var game = new Rectangle(0, 0, 1920, 1080);
        var ball = new Rectangle(1840, 400, 44, 44);

        var drawer = InGameOverlayLayout.DrawerPlacement(game, ball, new Size(286, 252));

        Assert.True(game.Contains(drawer));
        Assert.True(drawer.Right < ball.Left);
    }

    [Fact]
    public void DrawerPlacement_BallOnLeftHalf_OpensDrawerToRightOfBall()
    {
        var game = new Rectangle(0, 0, 1920, 1080);
        var ball = new Rectangle(20, 400, 44, 44);

        var drawer = InGameOverlayLayout.DrawerPlacement(game, ball, new Size(286, 252));

        Assert.True(game.Contains(drawer));
        Assert.True(drawer.Left > ball.Right);
    }

    [Fact]
    public void AugmentBadgeBounds_ThreeCards_PlacesEachBadgeDirectlyAboveNameStrip()
    {
        var frame = new Size(1920, 1080);
        var layout = League.Models.AugmentCardLayout.Default(frame);

        Rectangle previous = Rectangle.Empty;
        foreach (var strip in layout.Names)
        {
            var badge = InGameOverlayLayout.AugmentBadgeBounds(strip, frame, frame);

            Assert.False(badge.IsEmpty);
            Assert.True(badge.Bottom < strip.Top);
            if (!previous.IsEmpty)
            {
                Assert.True(badge.Left > previous.Right);
            }

            previous = badge;
        }
    }

    [Fact]
    public void WaveStripPlacement_TopCenterAnchor_ClampsInsideGameAndRoundTrips()
    {
        var game = new Rectangle(100, 40, 1920, 1080);
        var stripSize = new Size(340, 110);

        var placed = InGameOverlayLayout.WaveStripPlacement(game, stripSize, 0.50, 0.02);
        var (relX, relY) = InGameOverlayLayout.RelativeStripPosition(game, placed);

        Assert.True(game.Contains(placed));
        Assert.InRange(relX, 0.48, 0.52);
        Assert.InRange(relY, 0.01, 0.04);
    }

    [Fact]
    public void FullPanelPlacement_CentersInsideGameBoundsAndClampsToSmallWindow()
    {
        var large = new Rectangle(100, 50, 1920, 1080);
        var panel = new Size(840, 560);

        var placed = InGameOverlayLayout.FullPanelPlacement(large, panel);

        Assert.True(large.Contains(placed));
        Assert.Equal(840, placed.Width);
        Assert.Equal(560, placed.Height);
    }
}
