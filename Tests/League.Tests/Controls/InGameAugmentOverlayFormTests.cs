using System.Drawing;
using System.Drawing.Imaging;
using League.Controls;
using League.Models;
using League.Services;
using Xunit;

namespace League.Tests.Controls;

[Trait("Category", "UI")]
public sealed class InGameAugmentOverlayFormTests
{
    [Fact]
    public void RenderToBitmap_WithThreeBadges_DrawsAllBadgesAndKeepsBackgroundTransparent()
    {
        var frame = new Size(1920, 1080);
        var layout = AugmentCardLayout.Default(frame);
        var badges = new[]
        {
            new InGameAugmentBadge(1001, "狂妄", 0.572, 0.081, 4200, true, layout.Names[0]),
            new InGameAugmentBadge(1002, "利维坦", 0.514, 0.062, 3100, false, layout.Names[1]),
            new InGameAugmentBadge(1003, "珠光护手", 0.491, 0.055, 2800, false, layout.Names[2]),
        };

        using var bitmap = new Bitmap(frame.Width, frame.Height, PixelFormat.Format32bppPArgb);
        InGameAugmentOverlayForm.RenderToBitmap(bitmap, badges, frame);

        foreach (var badge in badges)
        {
            var rect = InGameOverlayLayout.AugmentBadgeBounds(badge.NameStrip, frame, frame);
            Assert.True(bitmap.GetPixel(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2).A > 0);
        }

        Assert.Equal(0, bitmap.GetPixel(10, 10).A);
    }

    [Fact]
    public void RenderToBitmap_EmptyBadges_LeavesSurfaceTransparent()
    {
        using var bitmap = new Bitmap(640, 360, PixelFormat.Format32bppPArgb);

        InGameAugmentOverlayForm.RenderToBitmap(bitmap, Array.Empty<InGameAugmentBadge>(), new Size(640, 360));

        Assert.Equal(0, bitmap.GetPixel(0, 0).A);
        Assert.Equal(0, bitmap.GetPixel(320, 180).A);
    }
}
