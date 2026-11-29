using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using League.Models;

namespace League.Services;

/// <summary>
/// Reads the augments offered from a frame of the game window. The names are read from small strips where the layout
/// says they are, a few milliseconds each; the default layout has three cards. Only when that fails, and the caller
/// allows it, is the whole frame read: tens of milliseconds, but it finds two to four cards wherever the resolution or
/// interface scale put them, and returns their layout for the strips to use on the next frame.
/// </summary>
public sealed class AugmentOfferReader
{
    // Strips are scaled up to about this height before reading; at 720p the unscaled names lose strokes.
    private const int ReadHeight = 102;
    private const double MaxZoom = 4;

    // A card's name sits on the card's dark face with a little bright text; a game scene is rarely both.
    private const double MaxFaceLuminance = 90;
    private const int TextLuminance = 160;
    private const double MinTextShare = 0.01;
    private const double MaxTextShare = 0.35;

    // On the whole frame the names must sit on one row, evenly spaced and on card faces, so that an augment's name in
    // chat or in a description cannot pass for a card.
    private const double RowTolerance = 0.5;
    private const double SpacingTolerance = 0.15;

    // The choice usually offers three cards; some augments and modes offer two or four.
    private const int MinCards = 2;
    private const int MaxCards = 4;

    // Card text is near white. Stretching from a lower level keeps too much of the scene and the reader loses the names.
    private const int InkFloor = 160;

    private readonly ITextRecognizer _recognizer;
    private readonly AugmentNameMatcher _matcher;

    public AugmentOfferReader(ITextRecognizer recognizer, AugmentNameMatcher matcher)
    {
        _recognizer = recognizer;
        _matcher = matcher;
    }

    /// <param name="frame">The game window's frame; only read, and not kept once the task completes.</param>
    /// <param name="layout">
    /// Where to look first: the layout an earlier read returned for frames of this size, or null for the default.
    /// </param>
    /// <param name="allowFullFrame">
    /// Whether a strip read that finds nothing may fall back to the whole frame. The caller decides how often.
    /// </param>
    public async Task<AugmentOfferRead> ReadAsync(
        Bitmap frame,
        AugmentCardLayout? layout,
        bool allowFullFrame,
        CancellationToken token
    )
    {
        if (layout == null || layout.Frame != frame.Size)
        {
            layout = AugmentCardLayout.Default(frame.Size);
        }

        bool cards = layout.Names.All(strip => LooksLikeCardFace(frame, strip));
        if (cards)
        {
            var matches = await ReadStripsAsync(frame, layout, token);
            if (matches != null && !HasUnreadNeighbour(frame, layout))
            {
                return new(AugmentOfferOutcome.Recognized, matches, layout, false);
            }
        }

        if (!allowFullFrame)
        {
            return AugmentOfferRead.Nothing(
                cards ? AugmentOfferOutcome.Unreadable : AugmentOfferOutcome.NoCards,
                false
            );
        }

        return await ReadFullFrameAsync(frame, cards, token);
    }

    private async Task<AugmentNameMatch[]?> ReadStripsAsync(
        Bitmap frame,
        AugmentCardLayout layout,
        CancellationToken token
    )
    {
        var matches = new AugmentNameMatch[layout.Names.Length];
        for (int card = 0; card < matches.Length; card++)
        {
            token.ThrowIfCancellationRequested();
            using var strip = Zoomed(frame, layout.Names[card]);
            var lines = await _recognizer.RecognizeAsync(strip, token);
            var match = lines
                .Select(line => _matcher.Match(line.Text))
                .OfType<AugmentNameMatch>()
                .MaxBy(match => match.Score);
            if (match == null)
            {
                // The strip sits on a card's name, so what was read there is augment text, not chat or a player name.
                string read = string.Join(" / ", lines.Select(line => line.Text));
                AppLog.Shared.Info(
                    LogCategory.Ui,
                    $"海克斯识别：第 {card + 1} 张的名字条读到「{(read.Length == 0 ? "没有文字" : read)}」，没有匹配到海克斯"
                );
                return null;
            }

            matches[card] = match;
        }

        return matches;
    }

    // Windows' recognizer sometimes skips whole regions of a busy frame, cards included; the frame reduced to its
    // near-white text is read when the frame itself gives no row.
    private async Task<AugmentOfferRead> ReadFullFrameAsync(Bitmap frame, bool cards, CancellationToken token)
    {
        bool named = false;
        foreach (bool inked in new[] { false, true })
        {
            token.ThrowIfCancellationRequested();
            using var ink = inked ? Ink(frame) : null;
            var lines = await _recognizer.RecognizeAsync(ink ?? frame, token);
            var (names, rows) = FindRows(frame, lines);
            named |= names > 0;
            if (rows.Length == 1)
            {
                var (row, layout) = rows[0];
                return new(AugmentOfferOutcome.Recognized, row, layout, true);
            }
        }

        // No row means the names were not there or not read; more than one row cannot be told apart.
        var outcome = cards || named ? AugmentOfferOutcome.Unreadable : AugmentOfferOutcome.NoCards;
        return AugmentOfferRead.Nothing(outcome, true);
    }

    // The lines that name an augment, and the rows of two to four of them evenly spaced on card faces.
    private (int Names, (AugmentNameMatch[] Row, AugmentCardLayout Layout)[] Rows) FindRows(
        Bitmap frame,
        IReadOnlyList<RecognizedLine> lines
    )
    {
        var named = lines
            .Select(line => (Line: line, Match: _matcher.Match(line.Text)))
            .Where(named => named.Match != null)
            .ToArray();
        var rows = named
            .Select(anchor =>
                named
                    .Where(other =>
                        Math.Abs(Centre(other.Line).Y - Centre(anchor.Line).Y)
                        <= RowTolerance * anchor.Line.Bounds.Height
                    )
                    .OrderBy(other => other.Line.Bounds.X)
                    .ToArray()
            )
            .Where(row =>
                row.Length is >= MinCards and <= MaxCards
                && EvenlySpaced(row.Select(named => Centre(named.Line).X).ToArray())
            )
            .DistinctBy(row => string.Join(",", row.Select(named => named.Line.Bounds)))
            .Select(row =>
                (
                    Row: row,
                    Layout: AugmentCardLayout.FromNameCentres(
                        frame.Size,
                        row.Select(named => Centre(named.Line)).ToArray()
                    )
                )
            )
            // Any two names are evenly spaced, so each name must also sit on a card's dark face.
            .Where(found => found.Layout.Names.All(strip => LooksLikeCardFace(frame, strip)))
            // A row the recognizer missed a card of must not pass for the whole choice, nor be kept as the layout.
            .Where(found =>
            {
                bool incomplete = HasUnreadNeighbour(frame, found.Layout);
                if (incomplete)
                {
                    LogMissedCard(lines, found.Row, found.Layout);
                }

                return !incomplete;
            })
            .Select(found => (found.Row.Select(named => named.Match!).ToArray(), found.Layout))
            .ToArray();
        return (named.Length, rows);
    }

    // The brightest channel of each pixel, stretched from near white: card names and descriptions stay, the scene goes.
    private static Bitmap Ink(Bitmap frame)
    {
        var ink = new Bitmap(frame.Width, frame.Height, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(ink))
        {
            graphics.DrawImage(frame, new Rectangle(Point.Empty, frame.Size));
        }

        var data = ink.LockBits(
            new Rectangle(Point.Empty, ink.Size),
            ImageLockMode.ReadWrite,
            PixelFormat.Format32bppArgb
        );
        try
        {
            var row = new byte[ink.Width * 4];
            for (int y = 0; y < ink.Height; y++)
            {
                IntPtr start = data.Scan0 + y * data.Stride;
                Marshal.Copy(start, row, 0, row.Length);
                for (int x = 0; x < row.Length; x += 4)
                {
                    int brightest = Math.Max(row[x], Math.Max(row[x + 1], row[x + 2]));
                    byte value = (byte)Math.Clamp((brightest - InkFloor) * 2, 0, 255);
                    row[x] = value;
                    row[x + 1] = value;
                    row[x + 2] = value;
                    row[x + 3] = 255;
                }

                Marshal.Copy(row, 0, start, row.Length);
            }
        }
        finally
        {
            ink.UnlockBits(data);
        }

        return ink;
    }

    // Only a pair of names can be a part of a bigger choice that is read as a whole: the recognizer skips a card now
    // and then, and the two it did read are evenly spaced like any two. A card face one spacing beyond either end
    // means the pair is not all there is. Three or four names are taken as read.
    private static bool HasUnreadNeighbour(Bitmap frame, AugmentCardLayout layout)
    {
        if (layout.Names.Length != 2)
        {
            return false;
        }

        var (first, second) = (layout.Names[0], layout.Names[1]);
        int spacing = second.X - first.X;
        var bounds = new Rectangle(Point.Empty, frame.Size);
        var before = Rectangle.Intersect(new Rectangle(first.X - spacing, first.Y, first.Width, first.Height), bounds);
        var after = Rectangle.Intersect(
            new Rectangle(second.X + spacing, second.Y, second.Width, second.Height),
            bounds
        );
        return LooksLikeCardFace(frame, before) || LooksLikeCardFace(frame, after);
    }

    // Logs what the recognizer read where the card beside a pair of names should have its name, so that a misread name
    // can be told from a card it skipped. Only text at that spot is written, never the rest of the frame (chat, names).
    private static void LogMissedCard(
        IReadOnlyList<RecognizedLine> lines,
        (RecognizedLine Line, AugmentNameMatch? Match)[] row,
        AugmentCardLayout layout
    )
    {
        var (first, second) = (layout.Names[0], layout.Names[1]);
        int spacing = second.X - first.X;
        var spots = new[]
        {
            new Rectangle(first.X - spacing, first.Y, first.Width, first.Height),
            new Rectangle(second.X + spacing, second.Y, second.Width, second.Height),
        };
        var near = lines
            .Where(line => spots.Any(spot => Rectangle.Inflate(spot, 0, spot.Height).Contains(Point.Round(Centre(line)))))
            .Select(line => line.Text)
            .ToArray();
        AppLog.Shared.Info(
            LogCategory.Ui,
            $"海克斯识别：整屏只认出两张（{string.Join("、", row.Select(named => named.Match!.Name))}），"
                + $"旁边还有卡牌，不采用；那个位置读到「{(near.Length == 0 ? "没有文字" : string.Join(" / ", near))}」"
        );
    }

    private static PointF Centre(RecognizedLine line) =>
        new(line.Bounds.X + line.Bounds.Width / 2f, line.Bounds.Y + line.Bounds.Height / 2f);

    private static bool EvenlySpaced(float[] x)
    {
        var gaps = x.Zip(x.Skip(1), (left, right) => right - left).ToArray();
        float mean = gaps.Average();
        return gaps.All(gap => gap > 0 && Math.Abs(gap - mean) <= SpacingTolerance * mean);
    }

    private static Bitmap Zoomed(Bitmap frame, Rectangle strip)
    {
        double zoom = Math.Clamp((double)ReadHeight / strip.Height, 1, MaxZoom);
        var zoomed = new Bitmap(
            Math.Max(1, (int)Math.Round(strip.Width * zoom)),
            Math.Max(1, (int)Math.Round(strip.Height * zoom)),
            PixelFormat.Format32bppArgb
        );
        using var graphics = Graphics.FromImage(zoomed);
        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
        graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
        graphics.DrawImage(frame, new Rectangle(Point.Empty, zoomed.Size), strip, GraphicsUnit.Pixel);
        return zoomed;
    }

    private static bool LooksLikeCardFace(Bitmap frame, Rectangle strip)
    {
        if (strip.Width <= 0 || strip.Height <= 0)
        {
            return false;
        }

        var data = frame.LockBits(strip, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[strip.Width * 4];
            double total = 0;
            int text = 0;
            for (int y = 0; y < strip.Height; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, row, 0, row.Length);
                for (int x = 0; x < row.Length; x += 4)
                {
                    // Rec. 601 luma from the BGRA bytes.
                    int luminance = (row[x] * 114 + row[x + 1] * 587 + row[x + 2] * 299) / 1000;
                    total += luminance;
                    if (luminance > TextLuminance)
                    {
                        text++;
                    }
                }
            }

            int pixels = strip.Width * strip.Height;
            double share = (double)text / pixels;
            return total / pixels <= MaxFaceLuminance && share >= MinTextShare && share <= MaxTextShare;
        }
        finally
        {
            frame.UnlockBits(data);
        }
    }
}
