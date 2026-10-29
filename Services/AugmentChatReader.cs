using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using League.Models;

namespace League.Services;

/// <summary>
/// Reads augments named in the chat box. When a player shows an augment the game writes 「玩家（英雄）：海克斯已可用」 or
/// 「玩家（英雄）：海克斯」, the speaker's champion in blue and the augment in orange; when a player points at an enemy's
/// augment it writes 「玩家（英雄）：敌方英雄 海克斯」 with the enemy in red, and the augment is that enemy's. What players
/// type starts with its channel and is white, so a typed line that copies the format is not taken. Only champions and
/// augments are taken from a line; the player's name is neither kept nor matched.
///
/// Which champion an augment belongs to is decided by colour, not by reading: a line with red before the augment names
/// an enemy, and when the enemy cannot be read the line is dropped rather than credited to the speaker.
/// </summary>
public sealed class AugmentChatReader
{
    // The chat box at 1080p, anchored to the left edge: tall enough for the last several lines above the stats panel.
    private const double ReferenceHeight = 1080;
    private static readonly RectangleF ReferenceChat = new(20, 380, 680, 450);

    // Each scale misreads different characters (死之舞 at twice the size, 回归基本功 at three times), so the chat is
    // read at both and what either reading matched is kept.
    private static readonly int[] Zooms = [2, 3];

    // The four readings of the chat, each keeping one kind of text. Over a dark scene the brightest channel keeps whole
    // lines; over snow only the colour readings stay legible, so each part of a line is read in its own colour.
    private enum Ink
    {
        // The brightest channel from this level: whole lines over a dark scene.
        Lines,

        // Bluer than red: the speaker's champion and a typed line's channel, also over snow.
        Speaker,

        // Redder than blue with some green: the orange augment names only.
        Augment,

        // Redder than green: an enemy's name in red.
        Target,
    }

    private const int LinesFloor = 110;
    private const int SpeakerFloor = 120;
    private const int AugmentFloor = 70;
    private const int AugmentGreenFloor = 80;
    private const int TargetFloor = 60;

    // The game's augment lines are 3–7 % orange across the chat's width, typed lines none; a line's own bounds are
    // narrower, so this floor leaves room for short augment names.
    private const double MinOrangeShare = 0.01;

    // An enemy's name is two to four characters just before the augment; this many line heights to the left are
    // searched for its red, and this much red, in squared line heights, is about one character's strokes.
    private const double TargetReach = 5;
    private const double MinTargetRed = 0.3;

    // 「已可用」 may follow the augment; its last character is often misread, so the first two mark it.
    private const string Available = "已可";
    private static readonly char[] Separators = ['：', ':', '）', ')', '》', '《', '>'];
    private static readonly char[] Brackets = ['（', '(', '）', ')', '《', '》', '<', '>', '：', ':', '\'', '"'];

    // 「[所有人]」 and a misread character or two.
    private const int TypedPrefixLength = 6;

    // An augment name may hold a separator itself (质变：棱彩阶), so a few split points are tried from the right.
    private const int SplitsTried = 3;

    // Champion names come out with a character or two wrong; there are only five on each side to tell apart.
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
    /// <param name="allies">The own team: the speakers a line may name, with the slots the chat request will use.</param>
    /// <param name="enemies">The other team: the champions a line may point at in red.</param>
    /// <returns>Each champion's augments found, once each, in the order the lines were read.</returns>
    public async Task<IReadOnlyList<AugmentChatPick>> ReadAsync(
        Bitmap frame,
        IReadOnlyList<AugmentChatChampion> allies,
        IReadOnlyList<AugmentChatChampion> enemies,
        CancellationToken token
    )
    {
        if (allies.Count == 0)
        {
            return [];
        }

        var picks = new List<AugmentChatPick>();
        foreach (int zoom in Zooms)
        {
            picks.AddRange(await ReadAtAsync(frame, zoom, allies, enemies, token));
        }

        return picks.DistinctBy(pick => (pick.Champion.Slot, pick.Augment.Id)).ToArray();
    }

    private async Task<IEnumerable<AugmentChatPick>> ReadAtAsync(
        Bitmap frame,
        int zoom,
        IReadOnlyList<AugmentChatChampion> allies,
        IReadOnlyList<AugmentChatChampion> enemies,
        CancellationToken token
    )
    {
        using var chat = ChatImage.Prepare(frame, zoom);
        if (chat == null)
        {
            return [];
        }

        var read = new Dictionary<Ink, RecognizedLine[]>();
        foreach (var ink in Enum.GetValues<Ink>())
        {
            read[ink] = (await _recognizer.RecognizeAsync(chat.Inks[(int)ink], token)).ToArray();
        }

        bool Orange(RecognizedLine line) => chat.Share(chat.Orange, line.Bounds) >= MinOrangeShare;
        var lines = read[Ink.Lines].Where(Orange).ToArray();
        var pieces = read[Ink.Lines].Concat(read[Ink.Speaker]).ToArray();
        return lines
            .Where(line => !chat.HasRed(line.Bounds, MinTargetRed))
            .Select(line => Parse(line.Text, allies))
            .Concat(
                read[Ink.Augment]
                    .Where(Orange)
                    .Select(augment => PairWithLine(augment, pieces, read[Ink.Target], allies, enemies, chat))
            )
            .OfType<AugmentChatPick>()
            .ToArray();
    }

    // The augment's own reading, with the champion from the readings at the same height: the speaker, or the enemy in
    // red just before the augment.
    private AugmentChatPick? PairWithLine(
        RecognizedLine augment,
        IReadOnlyList<RecognizedLine> pieces,
        IReadOnlyList<RecognizedLine> targets,
        IReadOnlyList<AugmentChatChampion> allies,
        IReadOnlyList<AugmentChatChampion> enemies,
        ChatImage chat
    )
    {
        // The reading may cut one chat line into pieces; every piece at the augment's height is tried.
        var speaker = AtHeight(pieces, augment);
        if (speaker.Any(Typed))
        {
            return null;
        }

        int height = augment.Bounds.Height;
        var before = Rectangle.FromLTRB(
            (int)(augment.Bounds.Left - TargetReach * height),
            augment.Bounds.Top,
            augment.Bounds.Left,
            augment.Bounds.Bottom
        );
        if (chat.HasRed(before, MinTargetRed))
        {
            var target = AtHeight(targets, augment)
                .Concat([Clean(augment.Text)])
                .Select(text => FindChampion(text, enemies))
                .FirstOrDefault(found => found != null);
            var match = target == null ? null : MatchAugment(After(Clean(augment.Text), target));
            return match == null ? null : new AugmentChatPick(target!, match);
        }

        var own = MatchAugment(augment.Text);
        var champion =
            own == null
                ? null
                : speaker
                    .Select(piece => MatchChampion(ChampionText(piece), allies))
                    .FirstOrDefault(found => found != null);
        return champion == null ? null : new AugmentChatPick(champion, own!);
    }

    private static string[] AtHeight(IEnumerable<RecognizedLine> lines, RecognizedLine at)
    {
        float middle = at.Bounds.Top + at.Bounds.Height / 2f;
        return lines
            .Where(line => line.Bounds.Top <= middle && middle <= line.Bounds.Bottom)
            .Select(line => Clean(line.Text))
            .ToArray();
    }

    private static string Clean(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    // The orange text is the augment, maybe followed by 「已可用」 and preceded by a separator the reading caught; a
    // separator inside the name (升级：收集者) is kept when the whole name matches.
    private AugmentNameMatch? MatchAugment(string text)
    {
        string line = Clean(text);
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

    private AugmentChatPick? Parse(string text, IReadOnlyList<AugmentChatChampion> allies)
    {
        string line = Clean(text);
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
            var champion = augment == null ? null : MatchChampion(line[..split].TrimEnd(Brackets), allies);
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
    private static AugmentChatChampion? MatchChampion(string before, IReadOnlyList<AugmentChatChampion> champions) =>
        Best(
            champions,
            champion =>
                Score(before.Length > champion.Name.Length ? before[^champion.Name.Length..] : before, champion.Name)
        );

    // A champion named anywhere in the text: each name is compared with every run of as many characters.
    private static AugmentChatChampion? FindChampion(string text, IReadOnlyList<AugmentChatChampion> champions) =>
        Best(champions, champion => Runs(text, champion.Name.Length).Max(window => Score(window, champion.Name)));

    // The text after the champion's name, when the reading caught the name and the augment together.
    private static string After(string text, AugmentChatChampion champion)
    {
        int length = champion.Name.Length;
        var best = Enumerable
            .Range(0, Math.Max(1, text.Length - length + 1))
            .Select(start => (Start: start, Score: Score(Window(text, start, length), champion.Name)))
            .MaxBy(window => window.Score);
        int end = best.Start + length;
        return best.Score >= MinChampionScore && end < text.Length ? text[end..] : text;
    }

    private static IEnumerable<string> Runs(string text, int length) =>
        Enumerable.Range(0, Math.Max(1, text.Length - length + 1)).Select(start => Window(text, start, length));

    private static string Window(string text, int start, int length) =>
        text.Length > length ? text.Substring(start, length) : text;

    private static double Score(string read, string name) =>
        name.Length == 0 ? 0 : 1 - (double)Distance(read, name) / name.Length;

    private static AugmentChatChampion? Best(
        IReadOnlyList<AugmentChatChampion> champions,
        Func<AugmentChatChampion, double> score
    )
    {
        var ranked = champions
            .Where(champion => champion.Name.Length > 0)
            .Select(champion => (Champion: champion, Score: score(champion)))
            .OrderByDescending(candidate => candidate.Score)
            .Take(2)
            .ToArray();
        if (ranked.Length == 0)
        {
            return null;
        }

        double margin = ranked[0].Score - (ranked.Length > 1 ? ranked[1].Score : 0);
        return ranked[0].Score >= MinChampionScore && margin >= MinChampionMargin ? ranked[0].Champion : null;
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

    /// <summary>The chat area scaled up and read four ways, with which of its pixels were augment orange or enemy red.</summary>
    private sealed class ChatImage : IDisposable
    {
        public Bitmap[] Inks { get; }

        public bool[] Orange { get; }

        public bool[] Red { get; }

        private readonly int _width;

        private ChatImage(Bitmap[] inks, bool[] orange, bool[] red, int width)
        {
            Inks = inks;
            Orange = orange;
            Red = red;
            _width = width;
        }

        public double Share(bool[] mask, Rectangle bounds)
        {
            var area = Rectangle.Intersect(bounds, new Rectangle(0, 0, _width, mask.Length / _width));
            return area.Width <= 0 || area.Height <= 0 ? 0 : (double)Count(mask, area) / (area.Width * area.Height);
        }

        // At least this many squared line heights of red within the bounds.
        public bool HasRed(Rectangle bounds, double minimum)
        {
            var area = Rectangle.Intersect(bounds, new Rectangle(0, 0, _width, Red.Length / _width));
            return area.Width > 0 && area.Height > 0 && Count(Red, area) >= minimum * bounds.Height * bounds.Height;
        }

        private int Count(bool[] mask, Rectangle area)
        {
            int count = 0;
            for (int y = area.Top; y < area.Bottom; y++)
            {
                for (int x = area.Left; x < area.Right; x++)
                {
                    count += mask[y * _width + x] ? 1 : 0;
                }
            }

            return count;
        }

        public static ChatImage? Prepare(Bitmap frame, int zoom)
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

            using var colour = new Bitmap(area.Width * zoom, area.Height * zoom, PixelFormat.Format32bppArgb);
            using (var graphics = Graphics.FromImage(colour))
            {
                graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                graphics.DrawImage(frame, new Rectangle(Point.Empty, colour.Size), area, GraphicsUnit.Pixel);
            }

            int width = colour.Width,
                height = colour.Height;
            var pixels = new byte[width * height * 4];
            var source = colour.LockBits(
                new Rectangle(0, 0, width, height),
                ImageLockMode.ReadOnly,
                PixelFormat.Format32bppArgb
            );
            try
            {
                for (int y = 0; y < height; y++)
                {
                    Marshal.Copy(source.Scan0 + y * source.Stride, pixels, y * width * 4, width * 4);
                }
            }
            finally
            {
                colour.UnlockBits(source);
            }

            var orange = new bool[width * height];
            var red = new bool[width * height];
            var inks = Enum.GetValues<Ink>().Select(_ => new byte[pixels.Length]).ToArray();
            for (int p = 0; p < width * height; p++)
            {
                int i = p * 4;
                int b = pixels[i],
                    g = pixels[i + 1],
                    r = pixels[i + 2];
                orange[p] = IsOrange(b, g, r);
                red[p] = IsRed(b, g, r);
                Grey(inks[(int)Ink.Lines], i, Math.Max(r, Math.Max(g, b)) - LinesFloor);
                Grey(inks[(int)Ink.Speaker], i, b - r - SpeakerFloor);
                Grey(inks[(int)Ink.Augment], i, Math.Min(r - b - AugmentFloor, (g - AugmentGreenFloor) * 2));
                Grey(inks[(int)Ink.Target], i, r - g - TargetFloor);
            }

            return new ChatImage(inks.Select(ink => ToBitmap(ink, width, height)).ToArray(), orange, red, width);
        }

        // The game's augment orange, which neither the white of typed chat nor the blue and green of names reach.
        private static bool IsOrange(int blue, int green, int red) =>
            red >= 170 && green is >= 90 and <= 200 && blue <= 110 && red - blue >= 100;

        // The red of an enemy's name: little green, unlike the augment orange.
        private static bool IsRed(int blue, int green, int red) =>
            red >= 150 && green <= 110 && blue <= 120 && red - green >= 90;

        // Stretched to double contrast above the floor the value is already measured from.
        private static void Grey(byte[] ink, int i, int value)
        {
            byte grey = (byte)Math.Clamp(value * 2, 0, 255);
            ink[i] = grey;
            ink[i + 1] = grey;
            ink[i + 2] = grey;
            ink[i + 3] = 255;
        }

        private static Bitmap ToBitmap(byte[] ink, int width, int height)
        {
            var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
            var data = bitmap.LockBits(
                new Rectangle(0, 0, width, height),
                ImageLockMode.WriteOnly,
                PixelFormat.Format32bppArgb
            );
            try
            {
                for (int y = 0; y < height; y++)
                {
                    Marshal.Copy(ink, y * width * 4, data.Scan0 + y * data.Stride, width * 4);
                }
            }
            finally
            {
                bitmap.UnlockBits(data);
            }

            return bitmap;
        }

        public void Dispose()
        {
            foreach (var ink in Inks)
            {
                ink.Dispose();
            }
        }
    }
}
