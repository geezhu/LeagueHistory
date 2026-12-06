using System.Drawing;
using League.Services;
using Xunit;

namespace League.Tests.Services;

public sealed class ChampSelectOverlayLayoutTests
{
    [Theory]
    [InlineData(1280, 720)]
    [InlineData(1600, 900)]
    [InlineData(1024, 576)]
    public void BenchBadgeBounds_AllTenSlots_StayInsideSurfaceWithoutHorizontalOverlap(int width, int height)
    {
        var surface = new Size(width, height);
        var surfaceRect = new Rectangle(Point.Empty, surface);

        Rectangle previous = Rectangle.Empty;
        for (int slot = 0; slot < ChampSelectOverlayLayout.MaxBenchSlots; slot++)
        {
            var rect = ChampSelectOverlayLayout.BenchBadgeBounds(surface, slot);

            Assert.False(rect.IsEmpty);
            Assert.True(surfaceRect.Contains(rect));
            Assert.True(rect.Top >= (int)(height * 0.080), "Bench badge should sit below the champion portrait.");
            Assert.True(rect.Bottom < (int)(height * 0.112), "Bench badge should clear the countdown progress bar.");
            if (!previous.IsEmpty)
            {
                Assert.True(rect.Left >= previous.Right, $"Slot {slot} overlaps slot {slot - 1}.");
            }

            previous = rect;
        }
    }

    [Fact]
    public void BenchMasteryBounds_ValidSlot_SitsAboveBottomBadge()
    {
        var surface = new Size(1280, 720);

        var mastery = ChampSelectOverlayLayout.BenchMasteryBounds(surface, 0);
        var badge = ChampSelectOverlayLayout.BenchBadgeBounds(surface, 0);

        Assert.False(mastery.IsEmpty);
        Assert.True(mastery.Bottom <= badge.Top);
    }

    [Fact]
    public void TeamBadgeBounds_FivePlayers_VerticallyOrderedAndCenteredOnMiddleRow()
    {
        var surface = new Size(1280, 720);

        var row0 = ChampSelectOverlayLayout.TeamBadgeBounds(surface, 0, 5);
        var row2 = ChampSelectOverlayLayout.TeamBadgeBounds(surface, 2, 5);
        var row4 = ChampSelectOverlayLayout.TeamBadgeBounds(surface, 4, 5);
        var solo = ChampSelectOverlayLayout.TeamBadgeBounds(surface, 0, 1);

        Assert.True(row0.Bottom < row2.Top);
        Assert.True(row2.Bottom < row4.Top);
        Assert.Equal(row2, solo);
    }

    [Theory]
    [InlineData(0, 720, 0)]
    [InlineData(1280, 0, 0)]
    [InlineData(1280, 720, -1)]
    [InlineData(1280, 720, 10)]
    public void BenchBadgeBounds_InvalidInputs_ReturnsEmpty(int width, int height, int slot)
    {
        var rect = ChampSelectOverlayLayout.BenchBadgeBounds(new Size(width, height), slot);

        Assert.Equal(Rectangle.Empty, rect);
    }

    [Theory]
    [InlineData(0, 720, 0, 5)]
    [InlineData(1280, 720, -1, 5)]
    [InlineData(1280, 720, 5, 5)]
    [InlineData(1280, 720, 0, 0)]
    public void TeamBadgeBounds_InvalidInputs_ReturnsEmpty(int width, int height, int row, int count)
    {
        var rect = ChampSelectOverlayLayout.TeamBadgeBounds(new Size(width, height), row, count);

        Assert.Equal(Rectangle.Empty, rect);
    }
}
