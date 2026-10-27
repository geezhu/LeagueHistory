using League.Models;

namespace League.Tests.Models;

public class OutcomePagerSlotTests
{
    [Fact]
    public void For_SamePlayerAndQueue_ReturnsTheSamePager()
    {
        var slot = new OutcomePagerSlot();
        var first = slot.For("p", "q_450");

        var second = slot.For("p", "q_450");

        Assert.Same(first, second);
    }

    [Theory]
    [InlineData("other", "q_450")]
    [InlineData("p", "q_420")]
    public void For_AnotherPlayerOrQueue_StartsAFreshPager(string player, string queue)
    {
        var slot = new OutcomePagerSlot();
        var first = slot.For("p", "q_450");

        var second = slot.For(player, queue);

        Assert.NotSame(first, second);
    }

    [Fact]
    public void Reset_DropsThePagerSoTheNextRequestScansAgain()
    {
        var slot = new OutcomePagerSlot();
        var first = slot.For("p", "q_450");

        slot.Reset();

        Assert.Null(slot.Current);
        Assert.NotSame(first, slot.For("p", "q_450"));
    }

    [Fact]
    public void Current_BeforeAnyRequest_IsNull()
    {
        var slot = new OutcomePagerSlot();

        Assert.Null(slot.Current);
    }
}
