using League.Services;
using League.Tests.Support;

namespace League.Tests.Services;

public class GameWindowCaptureTests
{
    [Fact]
    public async Task CaptureAsync_NoWindow_ReturnsNull()
    {
        var frame = await GameWindowCapture.CaptureAsync(IntPtr.Zero, CancellationToken.None);

        Assert.Null(frame);
    }

    [Fact]
    [Trait("Category", "UI")]
    public void CaptureAsync_ShownWindow_ReturnsWhatItDraws()
    {
        var colour = Color.FromArgb(200, 40, 120);
        Color centre = Color.Empty;

        UiHost.Run(async host =>
        {
            // The host waits off screen, where the compositor keeps no picture of it; capture needs it on screen.
            host.Location = Point.Empty;
            host.BackColor = colour;
            host.Refresh();
            using var frame = await GameWindowCapture.CaptureAsync(host.Handle, CancellationToken.None);
            centre = frame!.GetPixel(frame.Width / 2, frame.Height / 2);
        });

        Assert.Equal(colour.ToArgb(), centre.ToArgb());
    }
}
