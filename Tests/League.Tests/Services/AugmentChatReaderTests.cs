using League.Models;
using League.Services;
using League.Tests.Support;

namespace League.Tests.Services;

public class AugmentChatReaderTests
{
    private readonly AugmentNameMatcher _matcher = AugmentFrames.Matcher();

    [Fact]
    public async Task ReadAsync_ShownAugmentLine_ReadsTheTeammateAndTheAugment()
    {
        var reader = Reader("真实伤害（镕铁少女）：回归基本功已可用");
        using var frame = AugmentFrames.Plain(AugmentFrames.ChatOrange);

        var picks = await reader.ReadAsync(
            frame,
            AugmentFrames.Teammates,
            AugmentFrames.Enemies,
            CancellationToken.None
        );

        var pick = Assert.Single(picks);
        Assert.Equal(0, pick.Champion.Slot);
        Assert.Equal(AugmentFrames.BackToBasics, pick.Augment.Id);
    }

    [Theory]
    [InlineData("真实伤害（沙漠皇帝）：终极唤醒")]
    [InlineData("真实伤害（沙漠皇帝）：终极唤醒已可用")]
    public async Task ReadAsync_AugmentWithOrWithoutAvailable_ReadsIt(string line)
    {
        var reader = Reader(line);
        using var frame = AugmentFrames.Plain(AugmentFrames.ChatOrange);

        var picks = await reader.ReadAsync(
            frame,
            AugmentFrames.Teammates,
            AugmentFrames.Enemies,
            CancellationToken.None
        );

        Assert.Equal(AugmentFrames.UltimateAwakening, Assert.Single(picks).Augment.Id);
    }

    [Theory]
    [InlineData("真实伤害（谘萨少女）：双刀流已可虍")]
    [InlineData("真实伤害铁少女）：双刀流已可")]
    [InlineData("真实伤害'铁少女《双刀流已可用")]
    public async Task ReadAsync_LineMisreadAroundTheNames_StillReadsIt(string line)
    {
        var reader = Reader(line);
        using var frame = AugmentFrames.Plain(AugmentFrames.ChatOrange);

        var picks = await reader.ReadAsync(
            frame,
            AugmentFrames.Teammates,
            AugmentFrames.Enemies,
            CancellationToken.None
        );

        var pick = Assert.Single(picks);
        Assert.Equal(526, pick.Champion.ChampionId);
        Assert.Equal(AugmentFrames.DualWield, pick.Augment.Id);
    }

    [Fact]
    public async Task ReadAsync_AugmentNameWithAColon_ReadsTheWholeName()
    {
        var reader = Reader("真实伤害（沙漠皇帝）：质变：棱彩阶已可用");
        using var frame = AugmentFrames.Plain(AugmentFrames.ChatOrange);

        var picks = await reader.ReadAsync(
            frame,
            AugmentFrames.Teammates,
            AugmentFrames.Enemies,
            CancellationToken.None
        );

        Assert.Equal("质变：棱彩阶", Assert.Single(picks).Augment.Name);
    }

    [Theory]
    [InlineData("[队伍]真实伤害（沙漠皇帝）：神射法师已可用")]
    [InlineData("队伍]真实伤害（沙漠皇帝）：神射法师")]
    [InlineData("[所有人]真实伤害（沙漠皇帝）：神射法师已可用")]
    public async Task ReadAsync_LineTypedInAChannel_IsIgnored(string line)
    {
        var reader = Reader(line);
        using var frame = AugmentFrames.Plain(AugmentFrames.ChatOrange);

        var picks = await reader.ReadAsync(
            frame,
            AugmentFrames.Teammates,
            AugmentFrames.Enemies,
            CancellationToken.None
        );

        Assert.Empty(picks);
    }

    [Fact]
    public async Task ReadAsync_LineWithoutOrange_IsIgnored()
    {
        // A typed line whose channel was misread away still is not in the game's augment colour.
        var reader = Reader("真实伤害（沙漠皇帝）：神射法师已可用");
        using var frame = AugmentFrames.Plain(Color.White);

        var picks = await reader.ReadAsync(
            frame,
            AugmentFrames.Teammates,
            AugmentFrames.Enemies,
            CancellationToken.None
        );

        Assert.Empty(picks);
    }

    [Theory]
    [InlineData("[队伍]真实伤害（镕铁少女）：【镕铁少女·海克斯】arammeta")]
    [InlineData("真实伤害（亚索）：回归基本功已可用")]
    [InlineData("真实伤害（镕铁少女）：快点推塔已可用")]
    [InlineData("输入/help获取命令列表")]
    public async Task ReadAsync_LineThatIsNotATeammatesAugment_IsIgnored(string line)
    {
        var reader = Reader(line);
        using var frame = AugmentFrames.Plain(AugmentFrames.ChatOrange);

        var picks = await reader.ReadAsync(
            frame,
            AugmentFrames.Teammates,
            AugmentFrames.Enemies,
            CancellationToken.None
        );

        Assert.Empty(picks);
    }

    [Fact]
    public async Task ReadAsync_LinesFromSeveralPlayers_KeepsEachTeammatesOwnAndDropsTheEnemys()
    {
        var reader = Reader(
            "玩家甲（镕铁少女）：回归基本功已可用",
            "玩家乙（沙漠皇帝）：终极唤醒已可用",
            "玩家丙（亚索）：巨人杀手已可用",
            "玩家甲（镕铁少女）：双刀流"
        );
        using var frame = AugmentFrames.Plain(AugmentFrames.ChatOrange);

        var picks = await reader.ReadAsync(
            frame,
            AugmentFrames.Teammates,
            AugmentFrames.Enemies,
            CancellationToken.None
        );

        Assert.Equal(
            [(0, AugmentFrames.BackToBasics), (1, AugmentFrames.UltimateAwakening), (0, AugmentFrames.DualWield)],
            picks.Select(pick => (pick.Champion.Slot, pick.Augment.Id))
        );
    }

    [Fact]
    public async Task ReadAsync_AugmentAfterAnEnemysRedName_BelongsToTheEnemy()
    {
        var reader = Reader("玩家（不祥之刃）：暗裔剑魔巨人杀手");
        using var frame = AugmentFrames.Striped(AugmentFrames.ChatRed, AugmentFrames.ChatOrange);

        var picks = await reader.ReadAsync(
            frame,
            AugmentFrames.Teammates,
            AugmentFrames.Enemies,
            CancellationToken.None
        );

        var pick = Assert.Single(picks);
        Assert.Equal(266, pick.Champion.ChampionId);
        Assert.Equal(AugmentFrames.GiantSlayer, pick.Augment.Id);
    }

    [Fact]
    public async Task ReadAsync_RedNameUnreadable_DropsTheLineInsteadOfCreditingTheSpeaker()
    {
        var reader = Reader("玩家（不祥之刃）：巨人杀手");
        using var frame = AugmentFrames.Striped(AugmentFrames.ChatRed, AugmentFrames.ChatOrange);

        var picks = await reader.ReadAsync(
            frame,
            AugmentFrames.Teammates,
            AugmentFrames.Enemies,
            CancellationToken.None
        );

        Assert.Empty(picks);
    }

    [Fact]
    public async Task ReadAsync_SameAugmentShownTwice_ReadsItOnce()
    {
        var reader = Reader("真实伤害（镕铁少女）：巨人杀手已可用", "真实伤害（镕铁少女）：巨人杀手");
        using var frame = AugmentFrames.Plain(AugmentFrames.ChatOrange);

        var picks = await reader.ReadAsync(
            frame,
            AugmentFrames.Teammates,
            AugmentFrames.Enemies,
            CancellationToken.None
        );

        Assert.Single(picks);
    }

    [Fact]
    [Trait("Category", "UI")]
    public async Task ReadAsync_ChatScreenshot_ReadsTheThreeShownAugments()
    {
        var reader = WindowsReader();
        using var frame = AugmentFrames.ChatShown();

        var picks = await reader.ReadAsync(
            frame,
            AugmentFrames.Teammates,
            AugmentFrames.Enemies,
            CancellationToken.None
        );

        Assert.Equal(
            [AugmentFrames.BackToBasics, AugmentFrames.DualWield, AugmentFrames.GiantSlayer],
            picks.Select(pick => pick.Augment.Id)
        );
        Assert.All(picks, pick => Assert.Equal(0, pick.Champion.Slot));
    }

    [Fact]
    [Trait("Category", "UI")]
    public async Task ReadAsync_ChatWithTypedCopies_ReadsOnlyTheGamesLines()
    {
        var reader = WindowsReader();
        using var frame = AugmentFrames.ChatTyped();

        var picks = await reader.ReadAsync(
            frame,
            AugmentFrames.Teammates,
            AugmentFrames.Enemies,
            CancellationToken.None
        );

        Assert.Equal(
            [AugmentFrames.UltimateAwakening, AugmentFrames.OminousPact, AugmentFrames.DanceOfDeath],
            picks.Select(pick => pick.Augment.Id)
        );
        Assert.All(picks, pick => Assert.Equal(1, pick.Champion.Slot));
    }

    [Fact]
    [Trait("Category", "UI")]
    public async Task ReadAsync_ChatOverBrightSnow_ReadsEveryShownAugment()
    {
        var reader = WindowsReader();
        using var frame = AugmentFrames.ChatBright();

        var picks = await reader.ReadAsync(
            frame,
            AugmentFrames.Teammates,
            AugmentFrames.Enemies,
            CancellationToken.None
        );

        Assert.Equal(
            new[]
            {
                AugmentFrames.EscapePlan,
                AugmentFrames.ShadowRunner,
                AugmentFrames.LegDay,
                AugmentFrames.UpgradeCollector,
                AugmentFrames.Heavy,
            }.Order(),
            picks.Select(pick => pick.Augment.Id).Order()
        );
        Assert.All(picks, pick => Assert.Equal(2, pick.Champion.Slot));
    }

    [Fact]
    [Trait("Category", "UI")]
    public async Task ReadAsync_ChatPointingAtEnemies_CreditsEachEnemyAndTheSpeakersOwn()
    {
        var reader = WindowsReader();
        using var frame = AugmentFrames.ChatEnemy();

        var picks = await reader.ReadAsync(
            frame,
            AugmentFrames.Teammates,
            AugmentFrames.Enemies,
            CancellationToken.None
        );

        Assert.Equal(
            new[]
            {
                (3, AugmentFrames.CantTouchThis),
                (5, AugmentFrames.GiantSlayer),
                (6, AugmentFrames.HolySnowball),
                (7, AugmentFrames.Archmage),
                (8, AugmentFrames.BackToBasics),
            },
            picks.Select(pick => (pick.Champion.Slot, pick.Augment.Id)).Order()
        );
    }

    private AugmentChatReader Reader(params string[] lines) => new(new LinesRecognizer(lines), _matcher);

    private AugmentChatReader WindowsReader()
    {
        var recognizer = WindowsTextRecognizer.TryCreate();
        Assert.NotNull(recognizer);
        return new AugmentChatReader(recognizer, _matcher);
    }

    /// <summary>Reads the given lines off any image, one above the other.</summary>
    private sealed class LinesRecognizer(string[] lines) : ITextRecognizer
    {
        public Task<IReadOnlyList<RecognizedLine>> RecognizeAsync(Bitmap image, CancellationToken token) =>
            Task.FromResult<IReadOnlyList<RecognizedLine>>(
                lines.Select((line, row) => new RecognizedLine(line, new Rectangle(200, row * 40, 400, 36))).ToArray()
            );
    }
}
