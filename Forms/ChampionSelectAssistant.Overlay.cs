using League.Controls;
using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League;

internal sealed partial class ChampionSelectAssistant
{
    private ChampSelectOverlayForm? _clientOverlay;
    private AssistantWindowLayer? _clientOverlayLayer;
    private ClientWindowTracker? _clientWindowTracker;
    private CancellationTokenSource? _overlayWork;
    private ChampionSelectRoster? _overlayRoster;
    private readonly Dictionary<int, ChampionRosterTier> _overlayRanks = new();
    private readonly Dictionary<string, ChampionMasteryPage> _overlayMasteries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _overlayMasteryRetryAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _overlayMasteryLoading = new(StringComparer.OrdinalIgnoreCase);
    private string _overlayRankKey = string.Empty;
    private bool _overlayRankLoading;
    private long _overlayRankRetryAt;

    private void InitializeClientOverlay()
    {
        _clientOverlay = new ChampSelectOverlayForm();
        _clientOverlayLayer = new AssistantWindowLayer(_clientOverlay);
        _clientWindowTracker = new ClientWindowTracker();
        _clientWindowTracker.Changed += (_, _) => SyncClientOverlay();
    }

    private bool ClientOverlayEnabled => _owner.GetAppConfig()?.EnableChampSelectClientOverlay ?? true;

    private void UpdateClientOverlaySession(JObject session, int queue)
    {
        if (!ClientOverlayEnabled)
        {
            HideClientOverlay();
            return;
        }

        _overlayWork ??= new CancellationTokenSource();
        var next = ChampionSelectRoster.Parse(session);
        bool changed = !string.Equals(next.Signature, _overlayRoster?.Signature, StringComparison.Ordinal);
        _overlayRoster = next;

        EnsureOverlayRanks(queue, next.BenchEnabled);
        EnsureOverlayMasteries(next);

        if (changed)
        {
            SyncClientOverlay();
        }
    }

    private void EnsureOverlayRanks(int queue, bool benchEnabled)
    {
        bool supported = queue is 450 or 2400 || benchEnabled || SelectedMode is "aram" or "mayhem";
        if (!supported)
        {
            if (_overlayRanks.Count > 0)
            {
                _overlayRanks.Clear();
                _overlayRankKey = string.Empty;
            }

            return;
        }

        bool mayhem = queue == 2400 || SelectedMode == "mayhem";
        var query = (SelectedQuery with { Mode = "aram", ChampionId = 0 }).Normalize();
        string key = mayhem ? "mayhem" : $"aram:{query.Region}:{query.Tier}";
        if (string.Equals(_overlayRankKey, key, StringComparison.Ordinal) && _overlayRanks.Count > 0)
        {
            return;
        }

        if (_overlayRankLoading || Environment.TickCount64 < _overlayRankRetryAt)
        {
            return;
        }

        var token = _overlayWork?.Token ?? default;
        if (token.IsCancellationRequested)
        {
            return;
        }

        _overlayRankLoading = true;
        TrackAssistantWork(LoadOverlayRanksAsync(key, mayhem, query, token));
    }

    private async Task LoadOverlayRanksAsync(string key, bool mayhem, OpggQuery query, CancellationToken token)
    {
        try
        {
            var (ranks, _) = await LoadRosterRanksAsync(mayhem, query, token);
            if (_closing || IsDisposed || token.IsCancellationRequested)
            {
                return;
            }

            _overlayRanks.Clear();
            foreach (var pair in ranks)
            {
                _overlayRanks[pair.Key] = pair.Value;
            }

            _overlayRankKey = key;
            _overlayRankRetryAt = 0;
            SyncClientOverlay();
        }
        catch (OperationCanceledException)
        {
            // Session ended or overlay was reset.
        }
        catch (Exception error)
        {
            AppLog.Shared.Warn(LogCategory.Ui, "选人叠加层梯队加载失败", error);
            _overlayRankRetryAt = Environment.TickCount64 + 15000;
        }
        finally
        {
            _overlayRankLoading = false;
        }
    }

    private void EnsureOverlayMasteries(ChampionSelectRoster roster)
    {
        var token = _overlayWork?.Token ?? default;
        if (token.IsCancellationRequested)
        {
            return;
        }

        var puuids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string selfPuuid = ResolveSelfPuuid();
        if (roster.BenchEnabled && roster.Bench.Length > 0 && IsPublicPuuid(selfPuuid))
        {
            puuids.Add(selfPuuid);
        }

        foreach (var member in roster.Team)
        {
            if (member.ChampionId <= 0)
            {
                continue;
            }

            string puuid = ResolveMemberPuuid(member, selfPuuid);
            if (IsPublicPuuid(puuid))
            {
                puuids.Add(puuid);
            }
        }

        long now = Environment.TickCount64;
        foreach (string puuid in puuids)
        {
            if (_overlayMasteryLoading.Contains(puuid))
            {
                continue;
            }

            if (_overlayMasteryRetryAt.TryGetValue(puuid, out long retryAt) && now < retryAt)
            {
                continue;
            }

            if (_overlayMasteries.TryGetValue(puuid, out var existing) && existing.Data != null && !existing.Stale)
            {
                continue;
            }

            _overlayMasteryLoading.Add(puuid);
            TrackAssistantWork(LoadOverlayMasteryAsync(puuid, token));
        }
    }

    private async Task LoadOverlayMasteryAsync(string puuid, CancellationToken token)
    {
        try
        {
            var page = await _masteryService.GetAsync(puuid, token);
            if (_closing || IsDisposed || token.IsCancellationRequested)
            {
                return;
            }

            _overlayMasteries[puuid] = page;
            _overlayMasteryRetryAt[puuid] = Environment.TickCount64 + (page.Stale ? 5000 : 30000);
            SyncClientOverlay();
        }
        catch (OperationCanceledException)
        {
            // Session ended or overlay was reset.
        }
        catch (Exception error)
        {
            AppLog.Shared.Warn(LogCategory.Ui, "选人叠加层熟练度加载失败", error);
            _overlayMasteryRetryAt[puuid] = Environment.TickCount64 + 30000;
        }
        finally
        {
            _overlayMasteryLoading.Remove(puuid);
        }
    }

    private void SyncClientOverlay(IntPtr? clientHandle = null)
    {
        if (_closing || IsDisposed || _clientOverlay == null || _clientOverlayLayer == null)
        {
            return;
        }

        if (!_selecting || !ClientOverlayEnabled)
        {
            HideClientOverlay();
            return;
        }

        IntPtr handle = clientHandle ?? (_clientWindow != IntPtr.Zero ? _clientWindow : FindClientWindow());
        if (handle == IntPtr.Zero || !ClientWindowTracker.TryGetClientArea(handle, out var clientArea))
        {
            HideClientOverlay();
            return;
        }

        _clientWindowTracker?.Attach(handle);

        var snapshot = BuildOverlaySnapshot();
        if (!snapshot.HasAnyBadge)
        {
            HideClientOverlay();
            return;
        }

        _clientOverlay.ApplySnapshot(snapshot, clientArea);
        ShowAttached(_clientOverlay, _clientOverlayLayer, handle);
    }

    private ChampSelectOverlaySnapshot BuildOverlaySnapshot()
    {
        var roster = _overlayRoster;
        if (roster == null)
        {
            return ChampSelectOverlaySnapshot.Empty;
        }

        string selfPuuid = ResolveSelfPuuid();
        var benchItems = BuildBenchOverlayItems(roster, selfPuuid);
        var teamItems = BuildTeamOverlayItems(roster, selfPuuid);
        return new ChampSelectOverlaySnapshot(roster.BenchEnabled, benchItems, teamItems);
    }

    private List<ChampSelectOverlayBenchItem> BuildBenchOverlayItems(ChampionSelectRoster roster, string selfPuuid)
    {
        var items = new List<ChampSelectOverlayBenchItem>(roster.Bench.Length);
        if (!roster.BenchEnabled)
        {
            return items;
        }

        _overlayMasteries.TryGetValue(selfPuuid, out var selfPage);
        int count = Math.Min(roster.Bench.Length, ChampSelectOverlayLayout.MaxBenchSlots);
        for (int i = 0; i < count; i++)
        {
            int championId = roster.Bench[i];
            var rank = _overlayRanks.GetValueOrDefault(championId);
            var selfMastery = selfPage?.ForChampion(championId);
            items.Add(
                new ChampSelectOverlayBenchItem(
                    i,
                    championId,
                    rank.Tier ?? string.Empty,
                    rank.Win,
                    selfMastery is { Available: true } ? selfMastery.Level : null,
                    selfMastery is { Available: true } ? selfMastery.Points : null
                )
            );
        }

        return items;
    }

    private List<ChampSelectOverlayTeamItem> BuildTeamOverlayItems(ChampionSelectRoster roster, string selfPuuid)
    {
        int teamCount = Math.Min(roster.Team.Length, ChampSelectOverlayLayout.MaxTeamRows);
        var items = new List<ChampSelectOverlayTeamItem>(teamCount);
        for (int i = 0; i < teamCount; i++)
        {
            var member = roster.Team[i];
            if (member.ChampionId <= 0)
            {
                items.Add(
                    new ChampSelectOverlayTeamItem(
                        i,
                        member.CellId,
                        0,
                        member.IsSelf,
                        member.Preview,
                        string.Empty,
                        null,
                        null,
                        null,
                        false
                    )
                );
                continue;
            }

            var rank = _overlayRanks.GetValueOrDefault(member.ChampionId);
            string puuid = ResolveMemberPuuid(member, selfPuuid);
            PlayerChampionMastery? mastery = null;
            if (IsPublicPuuid(puuid) && _overlayMasteries.TryGetValue(puuid, out var page))
            {
                mastery = page.ForChampion(member.ChampionId);
            }

            items.Add(
                new ChampSelectOverlayTeamItem(
                    i,
                    member.CellId,
                    member.ChampionId,
                    member.IsSelf,
                    member.Preview,
                    rank.Tier ?? string.Empty,
                    rank.Win,
                    mastery is { Available: true } ? mastery.Level : null,
                    mastery is { Available: true } ? mastery.Points : null,
                    mastery is { Available: true },
                    mastery is { Stale: true }
                )
            );
        }

        return items;
    }

    private string ResolveSelfPuuid()
    {
        if (IsPublicPuuid(_masteryPuuid))
        {
            return _masteryPuuid;
        }

        return _owner.GetCurrentPuuid() ?? string.Empty;
    }

    private static string ResolveMemberPuuid(ChampionSelectRosterEntry member, string selfPuuid)
    {
        if (IsPublicPuuid(member.Puuid))
        {
            return member.Puuid;
        }

        return member.IsSelf ? selfPuuid : string.Empty;
    }

    private static bool IsPublicPuuid(string? puuid) =>
        !string.IsNullOrWhiteSpace(puuid) && (!Guid.TryParse(puuid, out var id) || id != Guid.Empty);

    private void HideClientOverlay()
    {
        if (_clientOverlay is { IsDisposed: false, Visible: true })
        {
            _clientOverlay.Hide();
        }
    }

    private void ResetClientOverlay()
    {
        var work = _overlayWork;
        _overlayWork = null;
        RetireAssistantSource(work);
        _overlayRoster = null;
        _overlayRanks.Clear();
        _overlayMasteries.Clear();
        _overlayMasteryRetryAt.Clear();
        _overlayMasteryLoading.Clear();
        _overlayRankKey = string.Empty;
        _overlayRankLoading = false;
        _overlayRankRetryAt = 0;
        HideClientOverlay();
        _clientWindowTracker?.Detach();
        _clientOverlayLayer?.Detach();
    }

    private void DisposeClientOverlay()
    {
        var work = _overlayWork;
        _overlayWork = null;
        RetireAssistantSource(work);
        _clientWindowTracker?.Dispose();
        _clientWindowTracker = null;
        _clientOverlayLayer?.Dispose();
        _clientOverlayLayer = null;
        _clientOverlay?.Dispose();
        _clientOverlay = null;
    }
}
