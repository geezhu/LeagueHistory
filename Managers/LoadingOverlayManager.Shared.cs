using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Managers;

internal sealed partial class LoadingOverlayManager
{
    private readonly OverlayMatchOverrides _sharedOverrides = new();
    private LiveMatchSnapshot? _lastLiveSnapshot;
    private bool _respawnSoundEnabled = true;
    private long _sharedRevision;
    private OverlaySharedSnapshot _sharedSnapshot = OverlaySharedSnapshot.Empty;

    public event Action<OverlaySharedSnapshot>? SharedSnapshotUpdated;

    public OverlaySharedSnapshot CurrentSharedSnapshot => _sharedSnapshot;

    public ControlSettings CurrentSoundSettings => _controlSettings;

    public bool RespawnSoundEnabled => _respawnSoundEnabled;

    public string ResolveChampionName(int championId) => Champion(championId);

    public string ResolvePlayerDetails(LoadingPlayer player) => Details(player);

    private void LoadSoundSettingsFromConfig()
    {
        var config = _owner.GetAppConfig();
        if (config == null)
        {
            return;
        }

        string cannon = CannonSoundModes.IsKnown(config.OverlayCannonSound)
            ? config.OverlayCannonSound
            : CannonSoundModes.Off;
        _controlSettings = new ControlSettings(config.OverlayEnemySurvivalSound, config.OverlayAllySurvivalSound)
        {
            SummonerSound = config.OverlaySummonerSound,
            CannonSound = cannon,
        };
        _respawnSoundEnabled = config.OverlayRespawnMarkSound;
    }

    public void UpdateSoundSettings(ControlSettings settings, bool? respawnSound = null)
    {
        if (_disposed)
        {
            return;
        }

        _controlSettings = settings;
        if (respawnSound.HasValue)
        {
            _respawnSoundEnabled = respawnSound.Value;
        }

        var config = _owner.GetAppConfig();
        if (config != null)
        {
            config.OverlayEnemySurvivalSound = settings.EnemySound;
            config.OverlayAllySurvivalSound = settings.AllySound;
            config.OverlaySummonerSound = settings.SummonerSound;
            config.OverlayCannonSound = settings.CannonSound;
            config.OverlayRespawnMarkSound = _respawnSoundEnabled;
            _owner.SaveAppConfig();
        }

        SchedulePaint();
    }

    public bool ToggleRespawnMark(int slot)
    {
        if (_disposed)
        {
            return false;
        }

        bool marked = _sharedOverrides.ToggleRespawnMark(slot);
        SchedulePaint();
        return marked;
    }

    public bool ToggleAllySummonerTimer(string playerKey, int slot, double gameTime)
    {
        if (_disposed)
        {
            return false;
        }

        bool started = _sharedOverrides.ToggleAllySummonerTimer(playerKey, slot, gameTime);
        _summonerTimers = _sharedOverrides.GetAllySummonerTimers();
        if (_roster != null && _lastLiveSnapshot != null)
        {
            UpdateLive(_roster, _lastLiveSnapshot);
        }

        SchedulePaint();
        return started;
    }

    public void UpsertAugmentSelection(AugmentSelection selection)
    {
        if (_disposed)
        {
            return;
        }

        _sharedOverrides.UpsertAugmentSelection(selection);
        _augmentSelections = _sharedOverrides.GetAugmentSelections();
        if (_roster != null && _lastLiveSnapshot != null)
        {
            UpdateLive(_roster, _lastLiveSnapshot);
        }

        SchedulePaint();
    }

    public bool RemoveAugmentSelection(string playerKey, TrackedAugment augment)
    {
        if (_disposed)
        {
            return false;
        }

        bool removed = _sharedOverrides.RemoveAugmentSelection(playerKey, augment);
        if (removed)
        {
            _augmentSelections = _sharedOverrides.GetAugmentSelections();
            if (_roster != null && _lastLiveSnapshot != null)
            {
                UpdateLive(_roster, _lastLiveSnapshot);
            }

            SchedulePaint();
        }

        return removed;
    }

    public void SetUltimateHaste(string playerKey, double haste)
    {
        if (_disposed)
        {
            return;
        }

        _sharedOverrides.SetUltimateHaste(playerKey, haste);
        _ultimateHaste = _sharedOverrides.GetUltimateHaste();
        if (_roster != null && _lastLiveSnapshot != null)
        {
            UpdateLive(_roster, _lastLiveSnapshot);
        }

        SchedulePaint();
    }

    public async Task<JObject?> LoadChampionDetailForOverlayAsync(
        LoadingPlayer player,
        Action<JObject>? onProgress,
        CancellationToken token
    )
    {
        var roster = _roster;
        if (_disposed || roster == null || player.ChampionId <= 0)
        {
            return null;
        }

        string position = _ranks.GetValueOrDefault(player.Key)?.Position ?? "none";

        void Notify(JObject data)
        {
            if (_disposed || token.IsCancellationRequested)
            {
                return;
            }

            AddRecordSections(data, player, roster);
            onProgress?.Invoke((JObject)data.DeepClone());
        }

        var result = await _championDetails.LoadAsync(player.ChampionId, roster.Queue, position, token, Notify);
        if (_disposed || token.IsCancellationRequested)
        {
            return null;
        }

        AddRecordSections(result, player, roster);
        return result;
    }

    public bool TryBuildAllySummonerChatMessage(string playerKey, int slot, out string message, out string error)
    {
        message = string.Empty;
        error = string.Empty;
        if (_roster == null || _liveState == null)
        {
            error = "未发送：对局实时数据未就绪。";
            return false;
        }

        var player = _roster.Players.FirstOrDefault(p => string.Equals(p.Key, playerKey, StringComparison.Ordinal));
        int ownTeam = _roster.Players.FirstOrDefault(p => p.Self)?.Team ?? 0;
        try
        {
            var lines = SummonerChatMessage.Build(
                player,
                ownTeam,
                _liveState,
                slot,
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            );
            message = lines.FirstOrDefault() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(message))
            {
                error = "未发送：该技能暂无可用计时。";
                return false;
            }

            return true;
        }
        catch (InvalidOperationException ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private void PublishSharedSnapshot()
    {
        if (_disposed)
        {
            return;
        }

        RequestControls();
        RequestComposition();
        bool active = LoadingRoster.CanDisplay(_phase) && Environment.TickCount64 - _lastPhaseRead <= 15000;
        var snapshot = new OverlaySharedSnapshot(
            _match,
            _phase,
            LoadingRoster.CanDisplay(_phase) ? _status : LoadingRoster.WaitingStatus(_phase),
            active,
            _roster,
            _lastLiveSnapshot,
            _liveState,
            new Dictionary<string, PlayerChampionTier>(_ranks),
            new Dictionary<int, Image>(_icons),
            new Dictionary<string, PlayerChampionMastery>(_masteries),
            new Dictionary<string, LiveDeathStreak>(_deathStreaks),
            OverlayPartyAnalysis.ForRoster(_roster, CachedPlayers()),
            new Dictionary<int, ControlSkill[]>(_controls),
            ModeCooldowns(),
            CurrentComposition(),
            StatPageSources(),
            _controlSettings,
            new HashSet<int>(_sharedOverrides.RespawnMarkedSlots),
            _respawnSoundEnabled,
            ++_sharedRevision
        );
        _sharedSnapshot = snapshot;
        SharedSnapshotUpdated?.Invoke(snapshot);
    }
}
