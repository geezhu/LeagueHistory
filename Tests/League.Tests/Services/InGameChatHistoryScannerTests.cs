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
