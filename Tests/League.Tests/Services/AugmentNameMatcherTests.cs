using League.Services;
using League.Tests.Support;

namespace League.Tests.Services;

public class AugmentNameMatcherTests
{
    private readonly AugmentNameMatcher _matcher = AugmentFrames.Matcher();

    [Fact]
    public void Match_ExactName_ReturnsItsId()
    {
        var match = _matcher.Match("生机迸发");

        Assert.Equal(AugmentFrames.BurstOfLife, match?.Id);
    }

    [Fact]
    public void Match_OneCharacterMisread_ReturnsTheClosestName()
    {
        // Windows reads 迸 as 进 at 720p.
        var match = _matcher.Match("生机进发");

        Assert.Equal(AugmentFrames.BurstOfLife, match?.Id);
    }

    [Fact]
    public void Match_SpacesBetweenCharacters_AreIgnored()
    {
        var match = _matcher.Match("屹 立 不 倒");

        Assert.Equal(AugmentFrames.StandsFirm, match?.Id);
    }

    [Theory]
    [InlineData("质变:棱彩阶")]
    [InlineData("质变棱彩阶")]
    public void Match_ColonReadOtherwise_StillMatches(string read)
    {
        var match = _matcher.Match(read);

        Assert.Equal("质变：棱彩阶", match?.Name);
    }

    [Theory]
    [InlineData("获得攻击力、法术强度和攻击速度，")]
    [InlineData("1519")]
    [InlineData("")]
    public void Match_TextUnlikeAnyName_ReturnsNull(string read)
    {
        var match = _matcher.Match(read);

        Assert.Null(match);
    }

    [Fact]
    public void Match_LongNameWithTwoMisreads_ReturnsTheClosestName()
    {
        // How 回归基本功 reads in orange over snow.
        var match = _matcher.Match("回丿三基本功");

        Assert.Equal("回归基本功", match?.Name);
    }

    [Fact]
    public void Match_ShortNameWithAMisread_ReturnsNull()
    {
        // 尤里卡 with its last character wrong: one in three is too much to trust.
        var match = _matcher.Match("尤里卞");

        Assert.Null(match);
    }

    [Fact]
    public void Match_TextAsCloseToTwoNames_ReturnsNull()
    {
        var matcher = new AugmentNameMatcher([(1, "急速之刃"), (2, "疾速之刃")]);

        var match = matcher.Match("速之刃");

        Assert.Null(match);
    }

    [Fact]
    public void Constructor_TwoIdsShareAName_KeepsTheFirst()
    {
        var matcher = new AugmentNameMatcher([(7, "王冠之重"), (8, "王冠之重")]);

        var match = matcher.Match("王冠之重");

        Assert.Equal(7, match?.Id);
    }
}
