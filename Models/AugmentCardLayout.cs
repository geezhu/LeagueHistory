namespace League.Models;

/// <summary>
/// Where the augment cards' names sit in a frame of the game window, in pixels, left to right. The default is
/// measured on a 1920×1080 frame; a layout found by reading the whole frame replaces it for frames of that size.
/// </summary>
public sealed record AugmentCardLayout(Size Frame, Rectangle[] Names)
{
    // Measured at 1080p: the middle name is centred on the screen and the others 368 px to either side. The strip
    // around each name is wide enough for the longest names and scales with the spacing, so a layout found anywhere
    // keeps the same proportions.
    private const double ReferenceHeight = 1080;
    private const double ReferenceSpacing = 368;
    private const double ReferenceNameY = 445;
    private const double StripWidthPerSpacing = 280 / ReferenceSpacing;
    private const double StripHeightPerSpacing = 34 / ReferenceSpacing;

    /// <summary>The layout measured at 1080p, scaled by the frame's height around its centre.</summary>
    public static AugmentCardLayout Default(Size frame)
    {
        double scale = frame.Height / ReferenceHeight;
        double centre = frame.Width / 2.0;
        var names = new[] { -1, 0, 1 }
            .Select(card => new PointF(
                (float)(centre + card * ReferenceSpacing * scale),
                (float)(ReferenceNameY * scale)
            ))
            .ToArray();
        return FromNameCentres(frame, names);
    }

    /// <summary>The layout around the centres of two or more names found left to right, evenly spaced.</summary>
    public static AugmentCardLayout FromNameCentres(Size frame, IReadOnlyList<PointF> names)
    {
        double spacing = (names[^1].X - names[0].X) / (names.Count - 1);
        int width = (int)Math.Round(spacing * StripWidthPerSpacing);
        int height = (int)Math.Round(spacing * StripHeightPerSpacing);
        var bounds = new Rectangle(Point.Empty, frame);
        return new(
            frame,
            names
                .Select(name =>
                    Rectangle.Intersect(
                        new Rectangle(
                            (int)Math.Round(name.X - width / 2.0),
                            (int)Math.Round(name.Y - height / 2.0),
                            width,
                            height
                        ),
                        bounds
                    )
                )
                .ToArray()
        );
    }
}
