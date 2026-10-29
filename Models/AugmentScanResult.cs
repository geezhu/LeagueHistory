namespace League.Models;

/// <summary>
/// What the main program answers a scan request with: the augments of the choice on screen (usually three), left to right; or,
/// with no choice on screen, the teammates' augments named in chat; or why there are none. Only names are previewed;
/// rates are looked up when the player sends them.
/// </summary>
public sealed record AugmentScanResult(
    string Message,
    IReadOnlyList<AugmentNameMatch> Cards,
    IReadOnlyList<AugmentChatPick> Picks
)
{
    public bool Recognized => Cards.Count > 0 || Picks.Count > 0;

    public static AugmentScanResult Found(IReadOnlyList<AugmentNameMatch> cards) => new("", cards, []);

    public static AugmentScanResult FoundInChat(IReadOnlyList<AugmentChatPick> picks) => new("", [], picks);

    public static AugmentScanResult Failed(string message) => new(message, [], []);
}
