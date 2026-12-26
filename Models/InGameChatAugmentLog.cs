namespace League.Models;

public sealed record ChatAugmentChampionEntry(
    int ChampionId,
    string ChampionName,
    bool Enemy,
    IReadOnlyList<(int Id, string Name)> Augments,
    int SentCount
)
{
    public string DisplayPrefix => Enemy ? $"对面·{ChampionName}" : ChampionName;

    public bool HasUnsent => SentCount < Augments.Count;
}

/// <summary>
/// Accumulates augments recognized from the in-game chat box during a Mayhem match,
/// tracking which entries were already sent so follow-up sends only report newly discovered augments.
/// </summary>
public sealed class InGameChatAugmentLog
{
    private sealed class ChampionBucket(int championId, string championName, bool enemy)
    {
        public int ChampionId { get; } = championId;

        public string ChampionName { get; } = championName;

        public bool Enemy { get; } = enemy;

        public List<(int Id, string Name)> Augments { get; } = new();

        public HashSet<int> SentIds { get; } = new();
    }

    private readonly List<ChampionBucket> _buckets = new();
    private int _selectedIndex;

    public int Count => _buckets.Count;

    public ChatAugmentChampionEntry? Current =>
        _buckets.Count == 0 ? null : ToEntry(_buckets[Math.Clamp(_selectedIndex, 0, _buckets.Count - 1)]);

    public int AddPicks(IReadOnlyList<AugmentChatPick> picks)
    {
        int added = 0;
        foreach (var pick in picks)
        {
            if (pick.Champion.ChampionId <= 0 || pick.Augment.Id <= 0 || string.IsNullOrWhiteSpace(pick.Augment.Name))
            {
                continue;
            }

            bool enemy = pick.Champion.Slot >= 5;
            var bucket = _buckets.FirstOrDefault(b => b.ChampionId == pick.Champion.ChampionId && b.Enemy == enemy);
            if (bucket == null)
            {
                bucket = new ChampionBucket(pick.Champion.ChampionId, pick.Champion.Name, enemy);
                _buckets.Add(bucket);
            }

            if (!bucket.Augments.Any(a => a.Id == pick.Augment.Id))
            {
                bucket.Augments.Add((pick.Augment.Id, pick.Augment.Name));
                added++;
            }
        }

        if (_buckets.Count > 0 && _selectedIndex >= _buckets.Count)
        {
            _selectedIndex = 0;
        }

        return added;
    }

    public ChatAugmentChampionEntry? CycleNext()
    {
        if (_buckets.Count == 0)
        {
            return null;
        }

        _selectedIndex = (_selectedIndex + 1) % _buckets.Count;
        return Current;
    }

    public IReadOnlyList<(int Id, string Name)> GetAugmentsToSend(out bool isResend)
    {
        isResend = false;
        if (_buckets.Count == 0)
        {
            return Array.Empty<(int Id, string Name)>();
        }

        var bucket = _buckets[Math.Clamp(_selectedIndex, 0, _buckets.Count - 1)];
        var unsent = bucket.Augments.Where(a => !bucket.SentIds.Contains(a.Id)).ToArray();
        if (unsent.Length > 0)
        {
            return unsent;
        }

        isResend = true;
        return bucket.Augments.ToArray();
    }

    public void MarkSent(int championId, bool enemy, IEnumerable<int> augmentIds)
    {
        var bucket = _buckets.FirstOrDefault(b => b.ChampionId == championId && b.Enemy == enemy);
        if (bucket == null)
        {
            return;
        }

        foreach (int id in augmentIds)
        {
            bucket.SentIds.Add(id);
        }
    }

    public void Clear()
    {
        _buckets.Clear();
        _selectedIndex = 0;
    }

    private static ChatAugmentChampionEntry ToEntry(ChampionBucket bucket) =>
        new(bucket.ChampionId, bucket.ChampionName, bucket.Enemy, bucket.Augments.ToArray(), bucket.SentIds.Count);
}
