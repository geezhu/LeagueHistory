using League.Services;

namespace League.Models;

/// <summary>
/// Read-only in-process snapshot of all match data computed by <c>LoadingOverlayManager</c>,
/// shared between Game Bar and the borderless WinForms in-game overlay.
/// </summary>
public sealed record OverlaySharedSnapshot(
    string MatchId,
    string Phase,
    string Status,
    bool Active,
    LoadingRoster? Roster,
    LiveMatchSnapshot? LiveSnapshot,
    OverlayLiveState? LiveState,
    IReadOnlyDictionary<string, PlayerChampionTier> Ranks,
    IReadOnlyDictionary<int, Image> Icons,
    IReadOnlyDictionary<string, PlayerChampionMastery> Masteries,
    IReadOnlyDictionary<string, LiveDeathStreak> DeathStreaks,
    IReadOnlyDictionary<string, OverlayPartyMarker> Parties,
    IReadOnlyDictionary<int, ControlSkill[]> Controls,
    IReadOnlyDictionary<int, SpellCooldown[]> Cooldowns,
    GameComposition? Composition,
    StatPageSources? StatPages,
    ControlSettings SoundSettings,
    IReadOnlySet<int> RespawnMarkedSlots,
    bool RespawnSoundEnabled,
    long Revision
)
{
    public static OverlaySharedSnapshot Empty { get; } =
        new(
            string.Empty,
            string.Empty,
            "等待当前对局数据…",
            false,
            null,
            null,
            null,
            new Dictionary<string, PlayerChampionTier>(),
            new Dictionary<int, Image>(),
            new Dictionary<string, PlayerChampionMastery>(),
            new Dictionary<string, LiveDeathStreak>(),
            new Dictionary<string, OverlayPartyMarker>(),
            new Dictionary<int, ControlSkill[]>(),
            new Dictionary<int, SpellCooldown[]>(),
            null,
            null,
            ControlSettings.Default,
            new HashSet<int>(),
            true,
            0
        );
}

/// <summary>
/// Per-match user-mutated overlay state (respawn marks, ally summoner timers, manual augment stacks,
/// and ultimate haste) shared in-process so both Game Bar and floating overlay panels stay in sync.
/// </summary>
public sealed class OverlayMatchOverrides
{
    private readonly HashSet<int> _respawnMarkedSlots = new();
    private readonly List<SummonerTimer> _allySummonerTimers = new();
    private readonly List<AugmentSelection> _augmentSelections = new();
    private readonly Dictionary<string, double> _ultimateHaste = new(StringComparer.Ordinal);

    public IReadOnlySet<int> RespawnMarkedSlots => _respawnMarkedSlots;

    public SummonerTimer[] GetAllySummonerTimers() => _allySummonerTimers.ToArray();

    public AugmentSelection[] GetAugmentSelections() => _augmentSelections.ToArray();

    public IReadOnlyDictionary<string, double> GetUltimateHaste() =>
        new Dictionary<string, double>(_ultimateHaste, StringComparer.Ordinal);

    public bool ToggleRespawnMark(int slot)
    {
        if (slot is < 0 or >= 10)
        {
            return false;
        }

        if (_respawnMarkedSlots.Contains(slot))
        {
            _respawnMarkedSlots.Remove(slot);
            return false;
        }

        _respawnMarkedSlots.Add(slot);
        return true;
    }

    public void ReplaceRespawnMarks(IEnumerable<int> slots)
    {
        _respawnMarkedSlots.Clear();
        foreach (int slot in slots)
        {
            if (slot is >= 0 and < 10)
            {
                _respawnMarkedSlots.Add(slot);
            }
        }
    }

    public bool ToggleAllySummonerTimer(string playerKey, int slot, double gameTime)
    {
        if (string.IsNullOrWhiteSpace(playerKey) || slot is < 0 or > 1 || gameTime < 0)
        {
            return false;
        }

        int existing = _allySummonerTimers.FindIndex(t =>
            string.Equals(t.Player, playerKey, StringComparison.Ordinal) && t.Slot == slot
        );
        if (existing >= 0)
        {
            _allySummonerTimers.RemoveAt(existing);
            return false;
        }

        _allySummonerTimers.Add(new SummonerTimer(playerKey, slot, gameTime));
        return true;
    }

    public void ReplaceAllySummonerTimers(IEnumerable<SummonerTimer> timers)
    {
        _allySummonerTimers.Clear();
        _allySummonerTimers.AddRange(timers);
    }

    public void UpsertAugmentSelection(AugmentSelection selection)
    {
        int existing = _augmentSelections.FindIndex(s =>
            string.Equals(s.Player, selection.Player, StringComparison.Ordinal) && s.Augment == selection.Augment
        );
        if (existing >= 0)
        {
            _augmentSelections[existing] = selection;
            return;
        }

        _augmentSelections.Add(selection);
    }

    public bool RemoveAugmentSelection(string playerKey, TrackedAugment augment)
    {
        int existing = _augmentSelections.FindIndex(s =>
            string.Equals(s.Player, playerKey, StringComparison.Ordinal) && s.Augment == augment
        );
        if (existing < 0)
        {
            return false;
        }

        _augmentSelections.RemoveAt(existing);
        return true;
    }

    public void ReplaceAugmentSelections(IEnumerable<AugmentSelection> selections)
    {
        _augmentSelections.Clear();
        _augmentSelections.AddRange(selections);
    }

    public void SetUltimateHaste(string playerKey, double haste)
    {
        if (string.IsNullOrWhiteSpace(playerKey))
        {
            return;
        }

        double clamped = Math.Clamp(haste, 0, 500);
        if (clamped <= 0)
        {
            _ultimateHaste.Remove(playerKey);
            return;
        }

        _ultimateHaste[playerKey] = clamped;
    }

    public void ReplaceUltimateHaste(IReadOnlyDictionary<string, double> values)
    {
        _ultimateHaste.Clear();
        foreach (var (key, value) in values)
        {
            SetUltimateHaste(key, value);
        }
    }

    public void Reset()
    {
        _respawnMarkedSlots.Clear();
        _allySummonerTimers.Clear();
        _augmentSelections.Clear();
        _ultimateHaste.Clear();
    }
}
