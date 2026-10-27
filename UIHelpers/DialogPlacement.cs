namespace League.UIHelpers;

public static class DialogPlacement
{
    /// <summary>
    /// A dialog of <paramref name="size"/> centred on <paramref name="client"/> and kept inside <paramref name="work"/>,
    /// shrunk if the work area is smaller than the dialog.
    /// </summary>
    public static Rectangle CenteredOn(Rectangle client, Rectangle work, Size size)
    {
        int width = Math.Min(size.Width, work.Width),
            height = Math.Min(size.Height, work.Height);
        return new Rectangle(
            Math.Clamp(client.Left + (client.Width - width) / 2, work.Left, work.Right - width),
            Math.Clamp(client.Top + (client.Height - height) / 2, work.Top, work.Bottom - height),
            width,
            height
        );
    }
}
