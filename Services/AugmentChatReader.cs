using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using League.Models;

namespace League.Services;

/// <summary>
/// Reads teammates' augments from the chat box. When a player shows an augment the game writes
/// 「玩家（英雄）：海克斯已可用」 or 「玩家（英雄）：海克斯」 with the augment in orange. What players type starts with
/// its channel and is white, so a typed line that copies the format is not taken: either sign is enough to drop it. Only the champion and the augment are taken from a line; the
/// player's name is neither kept nor matched. A line counts when the augment matches the augment list and the
/// champion is clearly one of the given teammates.
/// </summary>
public sealed class AugmentChatReader
{
    // The chat box at 1080p, anchored to the left edge: tall enough for the last several lines above the stats panel.
    private const double ReferenceHeight = 1080;
    private static readonly RectangleF ReferenceChat = new(20, 380, 680, 450);

    // Each scale misreads different characters (死之舞 at twice the size, 回归基本功 at three times), so the chat is
    // read at both and the lines either reading matched are kept.
    private static readonly int[] Zooms = [2, 3];

    // Chat text is bright over a darker scene. The brightest channel, stretched from this level, keeps the text and
    // drops most of the scene: without it 双刀流 reads as 双刃 at 1080p.
    private const int InkFloor = 110;

    // How much redder than blue a pixel must be to count towards an augment name: the orange is about 195 ahead, snow
    // and the blue scene behind the chat fall below zero.
    private const int OrangeFloor = 70;

    // The game's augment lines are 3–7 % orange across the chat's width, typed lines none; a line's own bounds are
    // narrower, so this floor leaves room for short augment names.
    private const double MinOrangeShare = 0.01;

    // 「已可用」 may follow the augment; its last character is often misread, so the first two mark it.
    private const string Available = "已可";
    private static readonly char[] Separators = ['：', ':', '）', ')', '》', '《', '>'];
    private static readonly char[] Brackets = ['（', '(', '）', ')', '《', '》', '<', '>', '：', ':', '\'', '"'];

    // 「[所有人]」 and a misread character or two.
    private const int TypedPrefixLength = 6;

    // An augment name may hold a separator itself (质变：棱彩阶), so a few split points are tried from the right.
    private const int SplitsTried = 3;

    // Champion names come out with a character or two wrong; there are only five teammates to tell apart.
    private const double MinChampionScore = 0.5;
    private const double MinChampionMargin = 0.25;

    private readonly ITextRecognizer _recognizer;
    private readonly AugmentNameMatcher _matcher;

    public AugmentChatReader(ITextRecognizer recognizer, AugmentNameMatcher matcher)
    {
        _recognizer = recognizer;
        _matcher = matcher;
    }

    /// <param name="frame">The game window's frame; only read, and not kept once the task completes.</param>
    /// <param name="teammates">The champions a line may name, with the slots the chat request will use.</param>
    /// <returns>Each teammate's augments found, once each, in the order the lines were read.</returns>
    public async Task<IReadOnlyList<AugmentChatPick>> ReadAsync(
        Bitmap frame,
        IReadOnlyList<AugmentChatChampion> teammates,
        CancellationToken token
    )
    {
        if (teammates.Count == 0)
        {
            return [];
        }

        var picks = new List<AugmentChatPick>();
        foreach (int zoom in Zooms)
        {
            picks.AddRange(await ReadAtAsync(frame, zoom, teammates, token));
        }

        return picks.DistinctBy(pick => (pick.Champion.Slot, pick.Augment.Id)).ToArray();
    }

    private async Task<IEnumerable<AugmentChatPick>> ReadAtAsync(
        Bitmap frame,
        int zoom,
        IReadOnlyList<AugmentChatChampion> teammates,
        CancellationToken token
    )
    {
        var chat = Prepare(frame, zoom);
        if (chat == null)
        {
            return [];
        }

        using var ink = chat.Value.Ink;
        using var orangeInk = chat.Value.OrangeInk;
        bool Orange(RecognizedLine line) => OrangeShare(chat.Value.Orange, ink.Width, line.Bounds) >= MinOrangeShare;
        var lines = (await _recognizer.RecognizeAsync(ink, token)).Where(Orange).ToArray();
        var augments = (await _recognizer.RecognizeAsync(orangeInk, token)).Where(Orange).ToArray();
        return lines
            .Select(line => Parse(line.Text, teammates))
            .Concat(augments.Select(augment => PairWithLine(augment, lines, teammates)))
            .OfType<AugmentChatPick>()
            .ToArray();
    }

    // Over a bright scene only the orange-only reading keeps the augment legible; the champion comes from the whole
    // line at the same height, which also says whether the line was typed.
    private AugmentChatPick? PairWithLine(
        RecognizedLine augment,
        IReadOnlyList<RecognizedLine> lines,
        IReadOnlyList<AugmentChatChampion> teammates
    )
    {
        // The reading may cut one chat line into pieces; every piece at the augment's height is tried.
        float middle = augment.Bounds.Top + augment.Bounds.Height / 2f;
        var pieces = lines
            .Where(line => line.Bounds.Top <= middle && middle <= line.Bounds.Bottom)
            .Select(line => string.Concat(line.Text.Where(c => !char.IsWhiteSpace(c))))
            .ToArray();
        var match = pieces.Length == 0 || pieces.Any(Typed) ? null : MatchAugment(augment.Text);
        var champion =
            match == null
                ? null
                : pieces
                    .Select(piece => MatchChampion(ChampionText(piece), teammates))
                    .FirstOrDefault(found => found != null);
        return champion == null ? null : new AugmentChatPick(champion, match!);
    }

    // The orange text is the augment, maybe followed by 「已可用」 and preceded by a separator the reading caught; a
    // separator inside the name (升级：收集者) is kept when the whole name matches.
    private AugmentNameMatch? MatchAugment(string text)
    {
        string line = string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
        int available = line.LastIndexOf(Available, StringComparison.Ordinal);
        int end = available > 0 ? available : line.Length;
        var match = _matcher.Match(line[..end]);
        int split = end;
        for (int tried = 0; match == null && tried < SplitsTried; tried++)
        {
            split = split > 0 ? line.LastIndexOfAny(Separators, split - 1) : -1;
            if (split < 0)
            {
                return null;
            }

            match = _matcher.Match(line[(split + 1)..end]);
        }

        return match;
    }

    // The champion is in the brackets after the player; when the opening bracket was misread, the text before the
    // first separator ends with it.
    private static string ChampionText(string line)
    {
        int open = line.IndexOfAny(['（', '(']);
        int close = line.IndexOfAny(Separators, open + 1);
        return open >= 0 ? line[(open + 1)..(close > open ? close : line.Length)]
            : close > 0 ? line[..close].TrimEnd(Brackets)
            : line;
    }

    private AugmentChatPick? Parse(string text, IReadOnlyList<AugmentChatChampion> teammates)
    {
        string line = string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
        if (Typed(line))
        {
            return null;
        }

        int available = line.LastIndexOf(Available, StringComparison.Ordinal);
        int end = available > 0 ? available : line.Length;
        int split = end;
        for (int tried = 0; tried < SplitsTried; tried++)
        {
            split = split > 0 ? line.LastIndexOfAny(Separators, split - 1) : -1;
            if (split <= 0)
            {
                return null;
            }

            var augment = _matcher.Match(line[(split + 1)..end]);
            var champion = augment == null ? null : MatchChampion(line[..split].TrimEnd(Brackets), teammates);
            if (champion != null)
            {
                return new AugmentChatPick(champion, augment!);
            }
        }

        return null;
    }

    // What players type starts with its channel, 「[队伍]」 or 「[所有人]」; the game's augment lines start with the
    // player. Only the start is looked at, where a misread bracket still leaves the channel's name.
    private static bool Typed(string line)
    {
        string start = line.Length > TypedPrefixLength ? line[..TypedPrefixLength] : line;
        return start.Contains("队伍", StringComparison.Ordinal) || start.Contains("所有人", StringComparison.Ordinal);
    }

    // The champion name ends the text before the separator, so each name is compared with as many characters there.
    private static AugmentChatChampion? MatchChampion(string before, IReadOnlyList<AugmentChatChampion> teammates)
    {
        var ranked = teammates
            .Where(teammate => teammate.Name.Length > 0)
            .Select(teammate =>
            {
                string tail = before.Length > teammate.Name.Length ? before[^teammate.Name.Length..] : before;
                return (Teammate: teammate, Score: 1 - (double)Distance(tail, teammate.Name) / teammate.Name.Length);
            })
            .OrderByDescending(candidate => candidate.Score)
            .Take(2)
            .ToArray();
        if (ranked.Length == 0)
        {
            return null;
        }

        double margin = ranked[0].Score - (ranked.Length > 1 ? ranked[1].Score : 0);
        return ranked[0].Score >= MinChampionScore && margin >= MinChampionMargin ? ranked[0].Teammate : null;
    }

    private static int Distance(string a, string b)
    {
        var previous = Enumerable.Range(0, b.Length + 1).ToArray();
        var current = new int[b.Length + 1];
        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                current[j] = Math.Min(
                    previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1),
                    Math.Min(previous[j], current[j - 1]) + 1
                );
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }

    private static double OrangeShare(bool[] orange, int width, Rectangle bounds)
    {
        int height = orange.Length / width;
        var area = Rectangle.Intersect(bounds, new Rectangle(0, 0, width, height));
        if (area.Width <= 0 || area.Height <= 0)
        {
            return 0;
        }

        int count = 0;
        for (int y = area.Top; y < area.Bottom; y++)
        {
            for (int x = area.Left; x < area.Right; x++)
            {
                count += orange[y * width + x] ? 1 : 0;
            }
        }

        return (double)count / (area.Width * area.Height);
    }

    // The game's augment orange, which neither the white of typed chat nor the blue and green of names reach.
    private static bool IsOrange(byte blue, byte green, byte red) =>
        red >= 170 && green is >= 90 and <= 200 && blue <= 110 && red - blue >= 100;

    // The chat area scaled up, twice: as the brightest channel of each pixel stretched to full contrast, which keeps
    // whole lines over a dark scene; and as how much redder than blue each pixel is, which keeps only the orange
    // augment names but keeps them over snow too. Also which pixels were orange.
    private static (Bitmap Ink, Bitmap OrangeInk, bool[] Orange)? Prepare(Bitmap frame, int zoom)
    {
        double scale = frame.Height / ReferenceHeight;
        var area = Rectangle.Intersect(
            Rectangle.Round(
                new RectangleF(
                    (float)(ReferenceChat.X * scale),
                    (float)(ReferenceChat.Y * scale),
                    (float)(ReferenceChat.Width * scale),
                    (float)(ReferenceChat.Height * scale)
                )
            ),
            new Rectangle(Point.Empty, frame.Size)
        );
        if (area.Width <= 0 || area.Height <= 0)
        {
            return null;
        }

        var ink = new Bitmap(area.Width * zoom, area.Height * zoom, PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(ink))
        {
            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            graphics.DrawImage(frame, new Rectangle(Point.Empty, ink.Size), area, GraphicsUnit.Pixel);
        }

        var orangeInk = new Bitmap(ink.Width, ink.Height, PixelFormat.Format32bppArgb);
        var orange = new bool[ink.Width * ink.Height];
        var all = new Rectangle(Point.Empty, ink.Size);
        var data = ink.LockBits(all, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        var orangeData = orangeInk.LockBits(all, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[ink.Width * 4];
            var orangeRow = new byte[ink.Width * 4];
            for (int y = 0; y < ink.Height; y++)
            {
                IntPtr start = data.Scan0 + y * data.Stride;
                Marshal.Copy(start, row, 0, row.Length);
                for (int x = 0; x < ink.Width; x++)
                {
                    int i = x * 4;
                    orange[y * ink.Width + x] = IsOrange(row[i], row[i + 1], row[i + 2]);
                    Grey(orangeRow, i, (row[i + 2] - row[i] - OrangeFloor) * 2);
                    Grey(row, i, (Math.Max(row[i], Math.Max(row[i + 1], row[i + 2])) - InkFloor) * 2);
                }

                Marshal.Copy(row, 0, start, row.Length);
                Marshal.Copy(orangeRow, 0, orangeData.Scan0 + y * orangeData.Stride, orangeRow.Length);
            }
        }
        finally
        {
            ink.UnlockBits(data);
            orangeInk.UnlockBits(orangeData);
        }

        return (ink, orangeInk, orange);
    }

    private static void Grey(byte[] row, int i, int value)
    {
        byte grey = (byte)Math.Clamp(value, 0, 255);
        row[i] = grey;
        row[i + 1] = grey;
        row[i + 2] = grey;
        row[i + 3] = 255;
    }
}
