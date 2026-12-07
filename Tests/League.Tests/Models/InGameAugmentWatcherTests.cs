using System.Drawing;
using League.Models;
using Xunit;

namespace League.Tests.Models;

public sealed class InGameAugmentWatcherTests
{
    private static readonly InGameAugmentBadge[] FirstOffer =
    [
        new(1001, "狂妄", 0.56, 0.08, 4000, true, new Rectangle(100, 440, 260, 32)),
        new(1002, "利维坦", 0.51, 0.06, 3000, false, new Rectangle(460, 440, 260, 32)),
    ];

    private static readonly InGameAugmentBadge[] RerolledOffer =
    [
        new(1003, "珠光护手", 0.58, 0.09, 5000, true, new Rectangle(100, 440, 260, 32)),
        new(1002, "利维坦", 0.51, 0.06, 3000, false, new Rectangle(460, 440, 260, 32)),
    ];

    [Fact]
    public void Apply_NewCardsThenSameCards_ShowsOnceThenKeeps()
    {
        var watcher = new InGameAugmentWatcher();

        var first = watcher.Apply(AugmentOfferOutcome.Recognized, FirstOffer);
        var second = watcher.Apply(AugmentOfferOutcome.Recognized, FirstOffer);

        Assert.Equal(AugmentWatchAction.ShowOrUpdate, first);
        Assert.Equal(AugmentWatchAction.Keep, second);
        Assert.True(watcher.HasActiveBadges);
    }

    [Fact]
    public void Apply_RerolledCards_TriggersShowOrUpdateWithNewBadges()
    {
        var watcher = new InGameAugmentWatcher();
        watcher.Apply(AugmentOfferOutcome.Recognized, FirstOffer);

        var action = watcher.Apply(AugmentOfferOutcome.Recognized, RerolledOffer);

        Assert.Equal(AugmentWatchAction.ShowOrUpdate, action);
        Assert.Equal(1003, watcher.ActiveBadges[0].AugmentId);
    }

    [Fact]
    public void Apply_NoCardsAfterActive_ClearsImmediately()
    {
        var watcher = new InGameAugmentWatcher();
        watcher.Apply(AugmentOfferOutcome.Recognized, FirstOffer);

        var action = watcher.Apply(AugmentOfferOutcome.NoCards, Array.Empty<InGameAugmentBadge>());

        Assert.Equal(AugmentWatchAction.Clear, action);
        Assert.False(watcher.HasActiveBadges);
    }

    [Fact]
    public void Apply_SingleUnreadableFrame_ToleratesAndSecondUnreadableClears()
    {
        var watcher = new InGameAugmentWatcher();
        watcher.Apply(AugmentOfferOutcome.Recognized, FirstOffer);

        var firstMiss = watcher.Apply(AugmentOfferOutcome.Unreadable, Array.Empty<InGameAugmentBadge>());
        var secondMiss = watcher.Apply(AugmentOfferOutcome.Unreadable, Array.Empty<InGameAugmentBadge>());

        Assert.Equal(AugmentWatchAction.Keep, firstMiss);
        Assert.Equal(AugmentWatchAction.Clear, secondMiss);
        Assert.False(watcher.HasActiveBadges);
    }
}
