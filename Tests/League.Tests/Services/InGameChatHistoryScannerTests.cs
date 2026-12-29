using System.Drawing;
using League.Services;

namespace League.Tests.Services;

public class InGameChatHistoryScannerTests
{
    [Fact]
    public void MergePages_OverlappingPages_DeduplicatesExactAndFuzzyLines()
    {
        IReadOnlyList<IReadOnlyList<string>> pages =
        [
            ["[队伍] 玩家A：开局打一级团", "[队伍] 玩家B：好我来了", "[队伍] 玩家C：注意草丛有人"],
            ["[队伍] 玩家B：好我来了", "[队伍] 玩家C：注意草丛有人.", "[队伍] 玩家A：拿完一血直接推线"],
            ["[队伍] 玩家A：拿完一血直接推线", "[队伍] 玩家B：***别送"],
        ];

        IReadOnlyList<string> merged = InGameChatHistoryScanner.MergePages(pages);

        Assert.Equal(
            [
                "[队伍] 玩家A：开局打一级团",
                "[队伍] 玩家B：好我来了",
                "[队伍] 玩家C：注意草丛有人",
                "[队伍] 玩家A：拿完一血直接推线",
                "[队伍] 玩家B：***别送",
            ],
            merged
        );
    }

    [Fact]
    public void MergePages_IdenticalDuplicatePage_ProducesNoExtraLines()
    {
        IReadOnlyList<IReadOnlyList<string>> pages =
        [
            ["第一行发言内容", "第二行发言内容"],
            ["第一行发言内容", "第二行发言内容"],
        ];

        IReadOnlyList<string> merged = InGameChatHistoryScanner.MergePages(pages);

        Assert.Equal(["第一行发言内容", "第二行发言内容"], merged);
    }

    [Fact]
    public void MergePages_SameSenderDifferentShortBodiesAndRepeatedLines_KeepsAllNewLines()
    {
        IReadOnlyList<IReadOnlyList<string>> pages =
        [
            [
                "[队伍]混学家(暗夜猎手):德玛西亚",
                "[队伍]混学家(暗夜猎手):1",
                "[队伍]混学家(暗夜猎手):2",
                "混学家(暗夜猎手):不灭狂雷-存活",
                "混学家(暗夜猎手):不灭狂雷惩戒",
            ],
            [
                "[队伍]混字家(暗夜猎手):德坞西业",
                "[队伍]混学家(暗夜猎手):1",
                "[队伍]混学家(暗夜猎手):2",
                "混学家(暗夜猎手):不灭狂雷-存活",
                "混学家(暗夜猎手):不灭狂雷惩戒",
                "混学家(暗夜猎手):不灭狂雷闪现",
                "混学家(暗夜猎手):不灭狂雷打野任务",
                "混学家(暗夜猎手):不灭狂雷不灭之握",
                "目前暂不可发送信号，请稍后再试。",
                "目前暂不可发送信号，请稍后再试。",
            ],
        ];

        IReadOnlyList<string> merged = InGameChatHistoryScanner.MergePages(pages);

        Assert.Equal(
            [
                "[队伍]混学家(暗夜猎手):德玛西亚",
                "[队伍]混学家(暗夜猎手):1",
                "[队伍]混学家(暗夜猎手):2",
                "混学家(暗夜猎手):不灭狂雷-存活",
                "混学家(暗夜猎手):不灭狂雷惩戒",
                "混学家(暗夜猎手):不灭狂雷闪现",
                "混学家(暗夜猎手):不灭狂雷打野任务",
                "混学家(暗夜猎手):不灭狂雷不灭之握",
                "目前暂不可发送信号，请稍后再试。",
                "目前暂不可发送信号，请稍后再试。",
            ],
            merged
        );
    }

    [Fact]
    public void MergePages_LongOverlapWithMultipleNoisyLines_AlignsWithoutDuplicatingPage()
    {
        IReadOnlyList<IReadOnlyList<string>> pages =
        [
            [
                "[队伍]混学家(暗夜猎手):777",
                "[队伍]混学家(暗夜猎手):888",
                "[队伍]混学家(暗夜猎手):1",
                "[队伍]混学家(暗夜猎手):2",
                "[队伍]混学家(暗夜猎手):3",
                "混学家(暗夜猎手):不灭狂雷惩戒",
                "混学家(暗夜猎手):不灭狂雷闪现",
                "目前暂不可发送信号，请稍后再试。",
                "Q/note上没有可以写入的文本，",
                "-写入MyNotes.txt的信息help",
            ],
            [
                "人伍]混字家(暗夜猎手):771",
                "(伍]混学家(暗夜猎手):888",
                "人伍]混学家(暗夜猎手):1",
                "(伍]混学家(暗夜猎手):2",
                "(伍]混学家(暗夜猎手):3",
                "学家(暗夜猎手):不灭狂雷惩戒",
                "学家(暗夜猎手):不灭狂雷闪现",
                "前暂不可发送信号，请稍后再试。",
                "Iote上没有可以写入的文本。",
                "i入MyNotes.txt的信息help",
                "错误-好友列表里没有此用户",
            ],
        ];

        IReadOnlyList<string> merged = InGameChatHistoryScanner.MergePages(pages);

        Assert.Equal(11, merged.Count);
        Assert.Equal("错误-好友列表里没有此用户", merged[^1]);
    }

    [Theory]
    [InlineData("[队伍] 玩家：***别急", true)]
    [InlineData("正常发言只有单个*号", false)]
    [InlineData("普通聊天", false)]
    [InlineData("", false)]
    public void IsMaskedLine_DetectsDoubleAsteriskMask(string line, bool expected)
    {
        Assert.Equal(expected, InGameChatHistoryScanner.IsMaskedLine(line));
    }

    [Theory]
    [InlineData("×[队伍]混学家〈暗夜猎手）：1", "[队伍]混学家（暗夜猎手）：1")]
    [InlineData("9[队伍]混学家（暗夜猎手）：7", "[队伍]混学家（暗夜猎手）：7")]
    [InlineData("  [所有人]玩家：gg  ", "[所有人]玩家：gg")]
    public void CleanRecognizedLine_StripsSidebarIconNoiseAndNormalizesBrackets(string raw, string expected)
    {
        Assert.Equal(expected, InGameChatHistoryScanner.CleanRecognizedLine(raw));
    }

    [Fact]
    public void GroupRecognizedLines_MergesSameRowFragmentsAndDropsSingleCharNoise()
    {
        IReadOnlyList<RecognizedLine> fragments =
        [
            new("0", new Rectangle(8, 100, 16, 20)),
            new("[队伍]混学家（暗夜猎手）", new Rectangle(90, 140, 260, 22)),
            new("：0", new Rectangle(355, 142, 24, 22)),
            new("过", new Rectangle(12, 180, 18, 20)),
        ];

        string[] lines = InGameChatHistoryScanner.GroupRecognizedLines(fragments);

        Assert.Equal(["[队伍]混学家（暗夜猎手）：0"], lines);
    }

    [Fact]
    public void AreBitmapsNearlyIdentical_SameContent_ReturnsTrueAndDifferentReturnsFalse()
    {
        using var first = new Bitmap(64, 64);
        using var second = new Bitmap(64, 64);
        using var different = new Bitmap(64, 64);
        using (Graphics g = Graphics.FromImage(first))
        {
            g.Clear(Color.FromArgb(20, 30, 40));
        }

        using (Graphics g = Graphics.FromImage(second))
        {
            g.Clear(Color.FromArgb(21, 30, 40));
        }

        using (Graphics g = Graphics.FromImage(different))
        {
            g.Clear(Color.White);
        }

        Assert.True(InGameChatHistoryScanner.AreBitmapsNearlyIdentical(first, second));
        Assert.False(InGameChatHistoryScanner.AreBitmapsNearlyIdentical(first, different));
    }

    [Fact]
    public void PrepareColorForOcr_SmallBitmap_PreservesColorPixelsAndDimensions()
    {
        using var source = new Bitmap(80, 60);
        Color sample = Color.FromArgb(255, 112, 198, 240);
        using (Graphics g = Graphics.FromImage(source))
        {
            g.Clear(sample);
        }

        using Bitmap prepared = InGameChatHistoryScanner.PrepareColorForOcr(source);

        Assert.Equal(80, prepared.Width);
        Assert.Equal(60, prepared.Height);
        Assert.Equal(sample, prepared.GetPixel(10, 10));
    }
}
