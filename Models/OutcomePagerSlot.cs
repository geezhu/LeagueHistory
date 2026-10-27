namespace League.Models;

/// <summary>
/// Holds the <see cref="OutcomeHistoryPager"/> for the player and queue being browsed. Asking for another player or
/// queue starts a fresh pager, because records scanned for one are not the records of the other.
/// </summary>
public sealed class OutcomePagerSlot
{
    private string? _player;
    private string? _queue;

    /// <summary>The pager handed out last; null before the first request and after <see cref="Reset"/>.</summary>
    public OutcomeHistoryPager? Current { get; private set; }

    public OutcomeHistoryPager For(string player, string queue)
    {
        if (Current == null || _player != player || _queue != queue)
        {
            Current = new OutcomeHistoryPager();
            _player = player;
            _queue = queue;
        }

        return Current;
    }

    /// <summary>Drops the scanned records so the next request scans again, as a forced refresh needs.</summary>
    public void Reset() => Current = null;
}
