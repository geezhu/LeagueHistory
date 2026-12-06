using System.Drawing;
using System.Drawing.Imaging;
using League.Controls;
using League.Models;
using League.Services;
using League.Tests.Support;
using Xunit;

namespace League.Tests.Controls;

[Trait("Category", "UI")]
public sealed class ChampSelectOverlayFormTests
{
    [Fact]
    public void RenderToBitmap_WithBenchAndTeamData_DrawsBadgesAndKeepsBackgroundTransparent()
    {
        var surface = new Size(1280, 720);
        var snapshot = new ChampSelectOverlaySnapshot(
            true,
            [new ChampSelectOverlayBenchItem(0, 67, "T1", 0.542, 7, 128000)],
            [new ChampSelectOverlayTeamItem(0, 0, 62, true, false, "T2", 0.503, 3, 6270, true)]
        );
        var benchRect = ChampSelectOverlayLayout.BenchBadgeBounds(surface, 0);
        var masteryRect = ChampSelectOverlayLayout.BenchMasteryBounds(surface, 0);
        var teamRect = ChampSelectOverlayLayout.TeamBadgeBounds(surface, 0, 1);

        using var bitmap = new Bitmap(surface.Width, surface.Height, PixelFormat.Format32bppPArgb);
        ChampSelectOverlayForm.RenderToBitmap(bitmap, snapshot);

        Assert.True(bitmap.GetPixel(benchRect.Left + benchRect.Width / 2, benchRect.Top + benchRect.Height / 2).A > 0);
        Assert.True(
            bitmap.GetPixel(masteryRect.Left + masteryRect.Width / 2, masteryRect.Top + masteryRect.Height / 2).A > 0
        );
        Assert.True(bitmap.GetPixel(teamRect.Left + teamRect.Width / 2, teamRect.Top + teamRect.Height / 2).A > 0);
        Assert.Equal(0, bitmap.GetPixel(surface.Width / 2, surface.Height / 2).A);
    }

    [Fact]
    public void RenderToBitmap_EmptySnapshot_LeavesEntireSurfaceTransparent()
    {
        using var bitmap = new Bitmap(640, 360, PixelFormat.Format32bppPArgb);

        ChampSelectOverlayForm.RenderToBitmap(bitmap, ChampSelectOverlaySnapshot.Empty);

        Assert.Equal(0, bitmap.GetPixel(0, 0).A);
        Assert.Equal(0, bitmap.GetPixel(320, 180).A);
    }

    [Fact]
    public void ApplySnapshot_InsideUiHost_CreatesClickThroughLayeredWindow()
    {
        UiHost.Run(_ =>
        {
            using var overlay = new ChampSelectOverlayForm();
            var snapshot = new ChampSelectOverlaySnapshot(
                true,
                [new ChampSelectOverlayBenchItem(0, 67, "T1", 0.54, 7, 120000)],
                []
            );

            overlay.ApplySnapshot(snapshot, new Rectangle(-2000, -2000, 640, 360));

            Assert.True(overlay.IsHandleCreated);
            Assert.False(overlay.Enabled);
        });
    }
}
