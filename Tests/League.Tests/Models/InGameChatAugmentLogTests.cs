using League.Models;
using Xunit;

namespace League.Tests.Models;

public sealed class InGameChatAugmentLogTests
{
    [Fact]
    public void AddPicks_DeduplicatesAndTracksUnsentThenResend()
    {
        var log = new InGameChatAugmentLog();
        var lux = new AugmentChatChampion(0, 99, "拉克丝");
        var ahri = new AugmentChatChampion(5, 103, "阿狸");

        int added = log.AddPicks([
            new AugmentChatPick(lux, new AugmentNameMatch(1001, "坦克引擎", 1.0, 0.5)),
            new AugmentChatPick(lux, new AugmentNameMatch(1001, "坦克引擎", 1.0, 0.5)),
            new AugmentChatPick(ahri, new AugmentNameMatch(1002, "科学狂人", 1.0, 0.5)),
        ]);

        Assert.Equal(2, added);
        Assert.Equal(2, log.Count);
        Assert.Equal("拉克丝", log.Current?.DisplayPrefix);

        var firstBatch = log.GetAugmentsToSend(out bool resend1);
        Assert.False(resend1);
        Assert.Single(firstBatch);
        log.MarkSent(99, false, [1001]);

        var secondBatch = log.GetAugmentsToSend(out bool resend2);
        Assert.True(resend2);
        Assert.Single(secondBatch);

        var next = log.CycleNext();
        Assert.Equal("对面·阿狸", next?.DisplayPrefix);
    }
}
