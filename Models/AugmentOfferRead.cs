namespace League.Models;

/// <summary>What one frame showed of the augment choice.</summary>
public enum AugmentOfferOutcome
{
    /// <summary>The frame does not look like the augment choice.</summary>
    NoCards,

    /// <summary>The cards seem to be there, but not every name was read clearly enough to show.</summary>
    Unreadable,

    /// <summary>Every card's name matched an augment.</summary>
    Recognized,
}

/// <summary>A card's name matched against the client's augment list, with how clearly it beat the next name.</summary>
public sealed record AugmentNameMatch(int Id, string Name, double Score, double Margin);

/// <summary>
/// What reading one frame came to. Cards are left to right and empty unless all were recognized; the layout is
/// where they were read, to look first on the next frame. FullFrame says whether the whole frame had to be read.
/// </summary>
public sealed record AugmentOfferRead(
    AugmentOfferOutcome Outcome,
    IReadOnlyList<AugmentNameMatch> Cards,
    AugmentCardLayout? Layout,
    bool FullFrame
)
{
    public static AugmentOfferRead Nothing(AugmentOfferOutcome outcome, bool fullFrame) =>
        new(outcome, [], null, fullFrame);
}
