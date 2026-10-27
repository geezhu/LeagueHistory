using League.UIHelpers;

namespace League.Tests.UIHelpers;

public class TileRowLayoutTests
{
    [Theory]
    [InlineData(300, 44, 3, 6, 7)]
    [InlineData(94, 44, 3, 2, 6)]
    [InlineData(44, 44, 3, 1, 0)]
    [InlineData(20, 44, 3, 1, 0)]
    public void Fit_Width_PacksTilesAndSpreadsTheRemainder(int width, int tile, int minimumGap, int count, int gap)
    {
        var fit = TileRowLayout.Fit(width, tile, minimumGap);

        Assert.Equal((count, gap), fit);
    }

    [Fact]
    public void Fit_ManyTiles_NeverLeavesLessThanTheMinimumGap()
    {
        var (count, gap) = TileRowLayout.Fit(300, 44, 3);

        Assert.True(gap >= 3, $"{count} tiles left a {gap}px gap");
    }
}
