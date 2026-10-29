using League.Models;

namespace League.Tests.Models;

public class AugmentCardLayoutTests
{
    [Fact]
    public void Default_1080p_PutsTheStripsOnTheScreenshotsNames()
    {
        var layout = AugmentCardLayout.Default(new Size(1920, 1080));

        Assert.Equal(
            [new Rectangle(452, 428, 280, 34), new Rectangle(820, 428, 280, 34), new Rectangle(1188, 428, 280, 34)],
            layout.Names
        );
    }

    [Fact]
    public void Default_UltrawideFrame_CentresTheMiddleStrip()
    {
        var layout = AugmentCardLayout.Default(new Size(2560, 1080));

        Assert.Equal(new Rectangle(1140, 428, 280, 34), layout.Names[1]);
    }

    [Fact]
    public void Default_1440p_ScalesTheStripsByHeight()
    {
        var layout = AugmentCardLayout.Default(new Size(2560, 1440));

        Assert.Equal(new Rectangle(603, 571, 373, 45), layout.Names[0]);
    }

    [Fact]
    public void FromNameCentres_NameNearTheEdge_ClipsItsStripToTheFrame()
    {
        var frame = new Size(1000, 600);

        var layout = AugmentCardLayout.FromNameCentres(frame, [new(100, 10), new(468, 10), new(836, 10)]);

        Assert.Equal(new Rectangle(0, 0, 240, 27), layout.Names[0]);
    }
}
