using League.Models;

namespace League.Tests.Models;

public class HiddenPlayerNameTests
{
    [Fact]
    public void From_GameNameAndTag_ShowsTheNameMarkedHiddenAndCopiesTheRiotId()
    {
        var name = HiddenPlayerName.From("""{"gameName":"某玩家","tagLine":"1234"}""");

        Assert.Equal(("某玩家(隐藏)", "某玩家#1234"), (name.Display, name.Full));
    }

    [Fact]
    public void From_NoTag_UsesTheNameAlone()
    {
        var name = HiddenPlayerName.From("""{"gameName":"某玩家","tagLine":""}""");

        Assert.Equal(("某玩家(隐藏)", "某玩家"), (name.Display, name.Full));
    }

    [Fact]
    public void From_OnlyADisplayName_FallsBackToIt()
    {
        var name = HiddenPlayerName.From("""{"displayName":"旧名字"}""");

        Assert.Equal("旧名字(隐藏)", name.Display);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{"gameName":"  ","tagLine":"1"}""")]
    public void From_NothingUsable_KeepsThePlainHiddenPlayer(string? json)
    {
        var name = HiddenPlayerName.From(json);

        Assert.Equal(HiddenPlayerName.Fallback, name);
    }
}
