namespace League.Services;

/// <summary>
/// Maps normalized 16:9 League client champion-select coordinates onto the live client area.
/// </summary>
public static class ChampSelectOverlayLayout
{
    public const int MaxBenchSlots = 10;
    public const int MaxTeamRows = 5;

    // Measured against the fixed 16:9 LeagueClientUx layout (e.g. 1280x720):
    // Bench has 10 square portraits centered horizontally across the top bar (50px slots, 8px gaps).
    // Badges sit directly below each portrait (portrait bottom ~0.081, blue timer bar ~0.112).
    private const double BenchFirstLeft = 0.2765;
    private const double BenchSlotWidth = 0.0391;
    private const double BenchSlotPitch = 0.0453;
    private const double BenchBadgeTop = 0.0825;
    private const double BenchBadgeHeight = 0.0265;
    private const double BenchBadgeWidth = 0.0410;
    private const double BenchMasteryTop = 0.0130;
    private const double BenchMasteryHeight = 0.0215;
    private const double BenchMasteryWidth = 0.0235;

    // Teammate rows on the left column are vertically centered around ~41.8% of client height.
    private const double TeamCenterY = 0.4180;
    private const double TeamRowPitch = 0.1167;
    private const double TeamBadgeLeft = 0.0940;
    private const double TeamBadgeOffsetY = 0.0255;
    private const double TeamBadgeWidth = 0.1560;
    private const double TeamBadgeHeight = 0.0365;

    /// <summary>
    /// Bottom badge rect for a bench champion slot (0..9), relative to the overlay bitmap origin (0, 0).
    /// </summary>
    public static Rectangle BenchBadgeBounds(Size clientSize, int slotIndex)
    {
        if (clientSize.Width <= 0 || clientSize.Height <= 0 || slotIndex < 0 || slotIndex >= MaxBenchSlots)
        {
            return Rectangle.Empty;
        }

        double slotCenterX = BenchFirstLeft + slotIndex * BenchSlotPitch + BenchSlotWidth / 2.0;
        int width = Math.Max(28, (int)Math.Round(clientSize.Width * BenchBadgeWidth));
        int height = Math.Max(14, (int)Math.Round(clientSize.Height * BenchBadgeHeight));
        int left = (int)Math.Round(clientSize.Width * slotCenterX - width / 2.0);
        int top = (int)Math.Round(clientSize.Height * BenchBadgeTop);
        return ClampToSurface(new Rectangle(left, top, width, height), clientSize);
    }

    /// <summary>
    /// Compact top-right mastery pill for a bench champion slot (0..9), relative to the overlay bitmap origin.
    /// </summary>
    public static Rectangle BenchMasteryBounds(Size clientSize, int slotIndex)
    {
        if (clientSize.Width <= 0 || clientSize.Height <= 0 || slotIndex < 0 || slotIndex >= MaxBenchSlots)
        {
            return Rectangle.Empty;
        }

        double slotRight = BenchFirstLeft + slotIndex * BenchSlotPitch + BenchSlotWidth;
        int width = Math.Max(22, (int)Math.Round(clientSize.Width * BenchMasteryWidth));
        int height = Math.Max(13, (int)Math.Round(clientSize.Height * BenchMasteryHeight));
        int left = (int)Math.Round(clientSize.Width * slotRight - width);
        int top = (int)Math.Round(clientSize.Height * BenchMasteryTop);
        return ClampToSurface(new Rectangle(left, top, width, height), clientSize);
    }

    /// <summary>
    /// Badge rect positioned directly below a teammate's name in the left column, relative to the overlay bitmap origin.
    /// </summary>
    public static Rectangle TeamBadgeBounds(Size clientSize, int rowIndex, int teamCount)
    {
        if (
            clientSize.Width <= 0
            || clientSize.Height <= 0
            || teamCount <= 0
            || rowIndex < 0
            || rowIndex >= teamCount
            || rowIndex >= MaxTeamRows
        )
        {
            return Rectangle.Empty;
        }

        int clampedCount = Math.Min(teamCount, MaxTeamRows);
        double rowCenterY = TeamCenterY + (rowIndex - (clampedCount - 1) / 2.0) * TeamRowPitch;
        int left = (int)Math.Round(clientSize.Width * TeamBadgeLeft);
        int top = (int)Math.Round(clientSize.Height * (rowCenterY + TeamBadgeOffsetY));
        int width = Math.Max(72, (int)Math.Round(clientSize.Width * TeamBadgeWidth));
        int height = Math.Max(16, (int)Math.Round(clientSize.Height * TeamBadgeHeight));
        return ClampToSurface(new Rectangle(left, top, width, height), clientSize);
    }

    private static Rectangle ClampToSurface(Rectangle rect, Size surface)
    {
        int width = Math.Min(rect.Width, surface.Width);
        int height = Math.Min(rect.Height, surface.Height);
        int left = Math.Clamp(rect.Left, 0, Math.Max(0, surface.Width - width));
        int top = Math.Clamp(rect.Top, 0, Math.Max(0, surface.Height - height));
        return new Rectangle(left, top, width, height);
    }
}
