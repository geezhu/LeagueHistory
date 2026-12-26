namespace League.Services;

/// <summary>
/// Pure geometry calculations for the borderless in-game floating ball, tactical drawer, and
/// Hextech augment card badges.
/// </summary>
public static class InGameOverlayLayout
{
    private const int Margin = 10;
    private const int DrawerGap = 8;

    public static Rectangle BallPlacement(Rectangle gameBounds, Size ballSize, double relX, double relY)
    {
        if (gameBounds.Width <= 0 || gameBounds.Height <= 0 || ballSize.Width <= 0 || ballSize.Height <= 0)
        {
            return Rectangle.Empty;
        }

        double clampedX = Math.Clamp(relX, 0, 1);
        double clampedY = Math.Clamp(relY, 0, 1);
        int minLeft = gameBounds.Left + Margin;
        int maxLeft = Math.Max(minLeft, gameBounds.Right - ballSize.Width - Margin);
        int minTop = gameBounds.Top + Margin;
        int maxTop = Math.Max(minTop, gameBounds.Bottom - ballSize.Height - Margin);

        int centerX = gameBounds.Left + (int)Math.Round(gameBounds.Width * clampedX);
        int centerY = gameBounds.Top + (int)Math.Round(gameBounds.Height * clampedY);
        int left = Math.Clamp(centerX - ballSize.Width / 2, minLeft, maxLeft);
        int top = Math.Clamp(centerY - ballSize.Height / 2, minTop, maxTop);
        return new Rectangle(left, top, ballSize.Width, ballSize.Height);
    }

    public static (double RelX, double RelY) RelativeBallPosition(Rectangle gameBounds, Rectangle ballBounds)
    {
        if (gameBounds.Width <= 0 || gameBounds.Height <= 0)
        {
            return (0.96, 0.38);
        }

        double centerX = ballBounds.Left + ballBounds.Width / 2.0;
        double centerY = ballBounds.Top + ballBounds.Height / 2.0;
        return (
            Math.Clamp((centerX - gameBounds.Left) / gameBounds.Width, 0.02, 0.98),
            Math.Clamp((centerY - gameBounds.Top) / gameBounds.Height, 0.05, 0.95)
        );
    }

    public static Rectangle DrawerPlacement(Rectangle gameBounds, Rectangle ballBounds, Size drawerSize)
    {
        if (gameBounds.Width <= 0 || gameBounds.Height <= 0 || drawerSize.Width <= 0 || drawerSize.Height <= 0)
        {
            return Rectangle.Empty;
        }

        int width = Math.Min(drawerSize.Width, Math.Max(120, gameBounds.Width - Margin * 2));
        int height = Math.Min(drawerSize.Height, Math.Max(120, gameBounds.Height - Margin * 2));

        int ballCenterX = ballBounds.Left + ballBounds.Width / 2;
        int gameCenterX = gameBounds.Left + gameBounds.Width / 2;
        bool openLeft = ballCenterX >= gameCenterX;

        int preferredLeft = openLeft ? ballBounds.Left - DrawerGap - width : ballBounds.Right + DrawerGap;
        int minLeft = gameBounds.Left + Margin;
        int maxLeft = Math.Max(minLeft, gameBounds.Right - width - Margin);
        int left = Math.Clamp(preferredLeft, minLeft, maxLeft);

        int minTop = gameBounds.Top + Margin;
        int maxTop = Math.Max(minTop, gameBounds.Bottom - height - Margin);
        int top = Math.Clamp(ballBounds.Top, minTop, maxTop);

        return new Rectangle(left, top, width, height);
    }

    /// <summary>
    /// Places a floating win-rate badge directly above an augment card's recognized name strip,
    /// scaled from the captured frame size to the overlay surface size.
    /// </summary>
    public static Rectangle AugmentBadgeBounds(Rectangle nameStrip, Size frameSize, Size overlaySize)
    {
        if (
            nameStrip.Width <= 0
            || nameStrip.Height <= 0
            || frameSize.Width <= 0
            || frameSize.Height <= 0
            || overlaySize.Width <= 0
            || overlaySize.Height <= 0
        )
        {
            return Rectangle.Empty;
        }

        double scaleX = (double)overlaySize.Width / frameSize.Width;
        double scaleY = (double)overlaySize.Height / frameSize.Height;

        int mappedCenterX = (int)Math.Round((nameStrip.Left + nameStrip.Width / 2.0) * scaleX);
        int mappedTop = (int)Math.Round(nameStrip.Top * scaleY);
        int mappedWidth = (int)Math.Round(nameStrip.Width * scaleX);

        int badgeWidth = Math.Clamp((int)Math.Round(mappedWidth * 0.88), 116, Math.Min(210, overlaySize.Width - 8));
        int badgeHeight = Math.Clamp((int)Math.Round(overlaySize.Height * 0.044), 34, 52);
        int gap = Math.Max(8, (int)Math.Round(overlaySize.Height * 0.012));

        int left = Math.Clamp(mappedCenterX - badgeWidth / 2, 4, Math.Max(4, overlaySize.Width - badgeWidth - 4));
        int top = Math.Clamp(mappedTop - badgeHeight - gap, 4, Math.Max(4, overlaySize.Height - badgeHeight - 4));
        return new Rectangle(left, top, badgeWidth, badgeHeight);
    }

    public static Rectangle WaveStripPlacement(Rectangle gameBounds, Size stripSize, double relX, double relY)
    {
        if (gameBounds.Width <= 0 || gameBounds.Height <= 0 || stripSize.Width <= 0 || stripSize.Height <= 0)
        {
            return Rectangle.Empty;
        }

        int width = Math.Min(stripSize.Width, Math.Max(180, gameBounds.Width - Margin * 2));
        int height = Math.Min(stripSize.Height, Math.Max(36, gameBounds.Height - Margin * 2));
        int minLeft = gameBounds.Left + Margin;
        int maxLeft = Math.Max(minLeft, gameBounds.Right - width - Margin);
        int minTop = gameBounds.Top + Margin;
        int maxTop = Math.Max(minTop, gameBounds.Bottom - height - Margin);

        int centerX = gameBounds.Left + (int)Math.Round(gameBounds.Width * Math.Clamp(relX, 0, 1));
        int topAnchor = gameBounds.Top + (int)Math.Round(gameBounds.Height * Math.Clamp(relY, 0, 1));
        int left = Math.Clamp(centerX - width / 2, minLeft, maxLeft);
        int top = Math.Clamp(topAnchor, minTop, maxTop);
        return new Rectangle(left, top, width, height);
    }

    public static (double RelX, double RelY) RelativeStripPosition(Rectangle gameBounds, Rectangle stripBounds)
    {
        if (gameBounds.Width <= 0 || gameBounds.Height <= 0)
        {
            return (0.50, 0.02);
        }

        double centerX = stripBounds.Left + stripBounds.Width / 2.0;
        return (
            Math.Clamp((centerX - gameBounds.Left) / gameBounds.Width, 0.05, 0.95),
            Math.Clamp((double)(stripBounds.Top - gameBounds.Top) / gameBounds.Height, 0.0, 0.95)
        );
    }

    public static Rectangle FullPanelPlacement(Rectangle gameBounds, Size panelSize)
    {
        if (gameBounds.Width <= 0 || gameBounds.Height <= 0 || panelSize.Width <= 0 || panelSize.Height <= 0)
        {
            return Rectangle.Empty;
        }

        int width = Math.Min(panelSize.Width, Math.Max(480, gameBounds.Width - Margin * 4));
        int height = Math.Min(panelSize.Height, Math.Max(360, gameBounds.Height - Margin * 4));
        int left = gameBounds.Left + Math.Max(Margin, (gameBounds.Width - width) / 2);
        int top = gameBounds.Top + Math.Max(Margin, (gameBounds.Height - height) / 2);
        return new Rectangle(left, top, width, height);
    }
}
