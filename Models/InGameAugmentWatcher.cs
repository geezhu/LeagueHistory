namespace League.Models;

public enum AugmentWatchAction
{
    None,
    ShowOrUpdate,
    Keep,
    Clear,
}

/// <summary>
/// Tracks on-screen Hextech augment cards so badges appear automatically when cards open,
/// update on reroll, tolerate a brief unreadable frame, and clear as soon as the cards disappear.
/// </summary>
public sealed class InGameAugmentWatcher
{
    private const int UnreadableClearThreshold = 2;

    private string _activeSignature = string.Empty;
    private int _unreadableMisses;

    public IReadOnlyList<InGameAugmentBadge> ActiveBadges { get; private set; } = Array.Empty<InGameAugmentBadge>();

    public bool HasActiveBadges => ActiveBadges.Count > 0;

    public AugmentWatchAction Apply(AugmentOfferOutcome outcome, IReadOnlyList<InGameAugmentBadge> badges)
    {
        if (outcome == AugmentOfferOutcome.Recognized && badges.Count > 0)
        {
            _unreadableMisses = 0;
            string signature = BuildSignature(badges);
            if (string.Equals(signature, _activeSignature, StringComparison.Ordinal))
            {
                return AugmentWatchAction.Keep;
            }

            ActiveBadges = badges;
            _activeSignature = signature;
            return AugmentWatchAction.ShowOrUpdate;
        }

        if (outcome == AugmentOfferOutcome.NoCards)
        {
            if (!HasActiveBadges)
            {
                _unreadableMisses = 0;
                return AugmentWatchAction.None;
            }

            Clear();
            return AugmentWatchAction.Clear;
        }

        // Unreadable: cards may still be animating or momentarily covered by a tooltip.
        if (!HasActiveBadges)
        {
            return AugmentWatchAction.None;
        }

        _unreadableMisses++;
        if (_unreadableMisses >= UnreadableClearThreshold)
        {
            Clear();
            return AugmentWatchAction.Clear;
        }

        return AugmentWatchAction.Keep;
    }

    public void Clear()
    {
        ActiveBadges = Array.Empty<InGameAugmentBadge>();
        _activeSignature = string.Empty;
        _unreadableMisses = 0;
    }

    private static string BuildSignature(IReadOnlyList<InGameAugmentBadge> badges) =>
        string.Join(",", badges.Select(b => $"{b.AugmentId}:{b.NameStrip.X}:{b.NameStrip.Y}"));
}
