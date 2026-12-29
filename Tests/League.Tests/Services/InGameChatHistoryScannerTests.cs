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
    public void MergePages_NoisyShortWrappedLines_DoesNotDuplicateOverlap()
    {
        IReadOnlyList<IReadOnlyList<string>> pages =
        [
            [
                "10:21[队伍]混学家(暗夜猎手):7级狗熊，也就这样吧",
                "10:35[所有人]混学家(暗夜猎手):7级狗熊，也就这样吧",
                "[所有人]混学家(暗夜猎手):狗熊你就这点本事？抓我三次没",
                "X抓到",
                "21:15[队伍]混学家(暗夜猎手):【硬控·对方】不灭狂雷Q晕眩/",
                "禁锢",
                "21:18[队伍]混学家(暗夜猎手):【硬控·我方】暗夜猎手E击退/晕",
                "品眩",
                "21:20[队伍]混学家(暗夜猎手):【硬控·我方】暗夜猎手E击退/",
                "=晕眩",
                "-39:30己方军团正在向胜利迈进!",
            ],
            [
                "10:21队伍|混字家(暗夜猎丰):7级狗熊，也就这样吧",
                "10:35[所有人]混学家(暗夜猎手):7级狗熊，也就这样吧",
                "一20:57[所有人]混学家(暗夜猎手:狗熊你就这点本事？抓我三次没",
                "❤抓到",
                "21:15[队伍]混学家(暗夜猎手):【硬控·对方】不灭狂雷Q晕眩/",
                "禁铜<",
                "21:18[队伍]混学家(暗夜猎手):【硬控·我方】暗夜猎手E击退/晕",
                "X眩",
                "21:20[队伍]混学家(暗夜猎手):【硬控·我方】暗夜猎手E击退/",
                "晕眩",
                "一3930己方军团正在向胜利迈进!",
                "41:01己方军团正在向胜利迈进!",
            ],
        ];

        IReadOnlyList<string> merged = InGameChatHistoryScanner.MergePages(pages);

        Assert.Equal(12, merged.Count);
        Assert.Equal("41:01己方军团正在向胜利迈进!", merged[^1]);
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

    [Fact]
    public void MergeIncremental_AppendsOnlyNewBottomLinesAndReportsCount()
    {
        IReadOnlyList<string> existing =
        [
            "[队伍]混学家(暗夜猎手):1",
            "[队伍]混学家(暗夜猎手):2",
            "混学家(暗夜猎手):不灭狂雷闪现",
        ];
        IReadOnlyList<string> latestPage =
        [
            "[队伍]混学家(暗夜猎手):2",
            "混学家(暗夜猎手):不灭狂雷闪现",
            "[队伍]混学家(暗夜猎手):这波打小龙",
            "[队伍]队友B(盲僧):好我来了",
        ];

        IReadOnlyList<string> merged = InGameChatHistoryScanner.MergeIncremental(
            existing,
            latestPage,
            out int addedCount
        );

        Assert.Equal(2, addedCount);
        Assert.Equal(5, merged.Count);
        Assert.Equal("[队伍]队友B(盲僧):好我来了", merged[^1]);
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
}
