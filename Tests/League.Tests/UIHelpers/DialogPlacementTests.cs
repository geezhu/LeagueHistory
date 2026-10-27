using League.UIHelpers;

namespace League.Tests.UIHelpers;

public class DialogPlacementTests
{
    [Fact]
    public void CenteredOn_DialogFitsInTheWorkArea_CentresOnTheClient()
    {
        var work = new Rectangle(0, 0, 1920, 1080);

        var bounds = DialogPlacement.CenteredOn(new Rectangle(400, 100, 1000, 700), work, new Size(660, 620));

        Assert.Equal(new Point(570, 140), bounds.Location);
    }

    [Fact]
    public void CenteredOn_ClientNearAnEdge_StaysInsideTheWorkArea()
    {
        var work = new Rectangle(0, 0, 1920, 1080);

        var bounds = DialogPlacement.CenteredOn(new Rectangle(1800, 1000, 100, 80), work, new Size(660, 620));

        Assert.True(work.Contains(bounds));
    }

    [Fact]
    public void CenteredOn_DialogLargerThanTheWorkArea_ShrinksToIt()
    {
        var work = new Rectangle(-1280, 0, 1280, 720);

        var bounds = DialogPlacement.CenteredOn(work, work, new Size(1500, 900));

        Assert.Equal(work, bounds);
    }
}
