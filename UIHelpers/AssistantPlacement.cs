namespace League.UIHelpers;

/// <summary>Where the champion select assistant's panel and its collapsed tab sit around the League client window.</summary>
public static class AssistantPlacement
{
    /// <summary>
    /// The panel beside <paramref name="client"/>: on its left when that fits on the screen, otherwise on its right,
    /// and clamped inside <paramref name="screen"/> when neither side has room.
    /// </summary>
    public static Rectangle Beside(Rectangle client, Rectangle screen, Size size, int gap)
    {
        int width = Math.Min(size.Width, screen.Width),
            height = Math.Min(size.Height, screen.Height);
        int x = client.Left - width - gap;
        if (x < screen.Left && client.Right + gap + width <= screen.Right)
        {
            x = client.Right + gap;
        }

        return new Rectangle(
            Math.Clamp(x, screen.Left, screen.Right - width),
            Math.Clamp(client.Top, screen.Top, screen.Bottom - height),
            width,
            height
        );
    }

    /// <summary>The collapsed tab sits against the client edge on the side the panel uses.</summary>
    public static Rectangle TabBeside(Rectangle client, Rectangle screen, Rectangle panel, Size size)
    {
        int x = panel.Left >= client.Right ? client.Right : client.Left - size.Width;
        int y = client.Top + (client.Height - size.Height) / 2;
        return new Rectangle(
            Math.Clamp(x, screen.Left, screen.Right - size.Width),
            Math.Clamp(y, screen.Top, screen.Bottom - size.Height),
            size.Width,
            size.Height
        );
    }
}
