using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Tests.Support;

/// <summary>
/// The augment choice screenshot and the augment names under <c>TestData/AugmentOffers</c>, and frames made from the
/// screenshot for the sizes and positions no real screenshot covers yet; see the README there.
/// </summary>
internal static class AugmentFrames
{
    public const int StandsFirm = 3131;

    public const int BurstOfLife = 1401;

    public const int CrownsWeight = 3132;

    public const int BackToBasics = 1004;

    public const int DualWield = 1225;

    public const int GiantSlayer = 1195;

    public const int UltimateAwakening = 1349;

    public const int OminousPact = 1332;

    public const int DanceOfDeath = 3079;

    public const int Sharpshooter = 1129;

    public const int EscapePlan = 1333;

    public const int ShadowRunner = 1073;

    public const int LegDay = 1305;

    public const int UpgradeCollector = 1320;

    public const int Heavy = 3170;

    public const int CantTouchThis = 1011;

    public const int HolySnowball = 1392;

    public const int Archmage = 2087;

    /// <summary>The colour the game writes an enemy's name in chat with.</summary>
    public static Color ChatRed { get; } = Color.FromArgb(225, 45, 45);

    /// <summary>The colour the game writes augment names in chat with.</summary>
    public static Color ChatOrange { get; } = Color.FromArgb(232, 150, 40);

    public static Size Screenshot { get; } = new(1920, 1080);

    /// <summary>
    /// An own team holding the chat screenshots' speakers: Rell, Azir, Kayn, Katarina and Zoe. The screenshots come
    /// from different games; one team keeps the tests short.
    /// </summary>
    public static AugmentChatChampion[] Teammates { get; } =
    [
        new(0, 526, "镕铁少女"),
        new(1, 268, "沙漠皇帝"),
        new(2, 141, "影流之镰"),
        new(3, 55, "不祥之刃"),
        new(4, 142, "暮光星灵"),
    ];

    /// <summary>The other team in the enemy screenshot, whose augments Katarina pointed at in chat.</summary>
    public static AugmentChatChampion[] Enemies { get; } =
    [
        new(5, 266, "暗裔剑魔"),
        new(6, 77, "兽灵行者"),
        new(7, 902, "明烛"),
        new(8, 39, "刀锋舞者"),
        new(9, 157, "疾风剑豪"),
    ];

    /// <summary>A game where Katarina showed an augment and pointed at four enemies' augments, over bright snow.</summary>
    public static Bitmap ChatEnemy() => new(PathOf("chat-enemy-1080p.png"));

    /// <summary>
    /// A frame striped in two colours wide enough to survive scaling, so any line read off it has both: for chat lines
    /// whose text is scripted but whose colours the reader still measures.
    /// </summary>
    public static Bitmap Striped(Color first, Color second)
    {
        var frame = Plain(first);
        using var graphics = Graphics.FromImage(frame);
        using var brush = new SolidBrush(second);
        foreach (int x in Enumerable.Range(0, Screenshot.Width / 40))
        {
            graphics.FillRectangle(brush, x * 40, 0, 20, Screenshot.Height);
        }

        return frame;
    }

    /// <summary>A game where Rell showed three augments in chat; see the README.</summary>
    public static Bitmap ChatShown() => new(PathOf("chat-shown-1080p.png"));

    /// <summary>A game where Azir showed augments, with and without 已可用, and two typed lines copied them.</summary>
    public static Bitmap ChatTyped() => new(PathOf("chat-typed-1080p.png"));

    /// <summary>A game where Kayn showed five augments in chat over bright snow.</summary>
    public static Bitmap ChatBright() => new(PathOf("chat-bright-1080p.png"));

    public static AugmentNameMatcher Matcher() =>
        new(
            JArray
                .Parse(File.ReadAllText(PathOf("names-16.21.json")))
                .Select(row => ((int)row["id"]!, (string)row["name"]!))
        );

    public static Bitmap ThreeCards() => new(PathOf("three-cards-1080p.png"));

    /// <summary>The screenshot scaled by height into a frame of the given size, centred, black at the sides.</summary>
    public static Bitmap Resized(Size size)
    {
        using var shot = ThreeCards();
        int width = (int)Math.Round(shot.Width * (double)size.Height / shot.Height);
        return Draw(size, shot, new Rectangle((size.Width - width) / 2, 0, width, size.Height));
    }

    /// <summary>The 1080p screenshot moved by an offset, as if the cards were away from where the default looks.</summary>
    public static Bitmap Shifted(int dx, int dy)
    {
        using var shot = ThreeCards();
        return Draw(shot.Size, shot, new Rectangle(dx, dy, shot.Width, shot.Height));
    }

    /// <summary>
    /// The 1080p screenshot with its cards rearranged into <paramref name="count"/> cards at the same spacing,
    /// centred: 「屹立不倒」「生机迸发」「王冠之重」 in turn, a fourth repeating the first. No real screenshot of two or
    /// four cards exists yet; this assumes the client keeps the spacing.
    /// </summary>
    public static Bitmap Rearranged(int count)
    {
        const int Spacing = 368;
        using var shot = ThreeCards();
        var frame = new Bitmap(shot);
        using var graphics = Graphics.FromImage(frame);
        using var scene = new SolidBrush(Color.FromArgb(24, 36, 58));
        graphics.FillRectangle(scene, 400, 180, 1120, 640);
        foreach (int card in Enumerable.Range(0, count))
        {
            int from = 960 + (card % 3 - 1) * Spacing;
            int to = (int)(960 + (card - (count - 1) / 2.0) * Spacing);
            graphics.DrawImage(
                shot,
                new Rectangle(to - 165, 185, 330, 615),
                new Rectangle(from - 165, 185, 330, 615),
                GraphicsUnit.Pixel
            );
        }

        return frame;
    }

    /// <summary>A frame of one colour: nothing on it looks like a card or reads as text.</summary>
    public static Bitmap Plain(Color colour)
    {
        var frame = new Bitmap(Screenshot.Width, Screenshot.Height);
        using var graphics = Graphics.FromImage(frame);
        graphics.Clear(colour);
        return frame;
    }

    private static Bitmap Draw(Size size, Bitmap shot, Rectangle target)
    {
        var frame = new Bitmap(size.Width, size.Height);
        using var graphics = Graphics.FromImage(frame);
        graphics.Clear(Color.Black);
        graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        graphics.DrawImage(shot, target);
        return frame;
    }

    private static string PathOf(string name) =>
        Path.Combine(AppContext.BaseDirectory, "TestData", "AugmentOffers", name);
}
