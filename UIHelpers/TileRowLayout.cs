namespace League.UIHelpers;

public static class TileRowLayout
{
    /// <summary>
    /// How many square tiles fit one row of <paramref name="width"/> with at least <paramref name="minimumGap"/> between
    /// them, and the even gap that spreads them across the full width. One tile always fits; a lone tile has no gap.
    /// </summary>
    public static (int Count, int Gap) Fit(int width, int tile, int minimumGap)
    {
        int count = Math.Max(1, (width + minimumGap) / (tile + minimumGap));
        int gap = count > 1 ? (width - count * tile) / (count - 1) : 0;
        return (count, gap);
    }
}
