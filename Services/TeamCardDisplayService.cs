using League.Clients;
using League.Infrastructure;
using League.Managers;
using Newtonsoft.Json.Linq;
using static League.FormMain;

namespace League.Services;

public sealed class TeamCardDisplayService
{
    private readonly ITeamBoard _board;
    private readonly PlayerCardManager _cards;
    private readonly LcuSession _lcu;

    private readonly ResourceLoading _resources;
    private readonly ChampionAlerts _championAlerts = new();
    private CancellationTokenSource? _gameSessionLoad;
    private string _selectionQueue = "";
    private string _selectionRawQueue = "";
    private bool _fromChampionSelect;

    public TeamCardDisplayService(
        ITeamBoard board,
        PlayerCardManager cardManager,
        LcuSession lcu,
        ResourceLoading resources
    )
    {
        _resources = resources;
        _board = board;
        _cards = cardManager;
        _lcu = lcu;
    }

    /// <summary>The champions seen in the latest champion select; it outlives the champion select itself.</summary>
    public Models.ChampSelectRecord ChampSelect { get; } = new();

    public async Task EnterChampSelectAsync()
    {
        ChampSelect.Reset();
        StopGameSessionLoad();
        _cards.BeginSession();
        _fromChampionSelect = true;
        _selectionQueue = "";
        _selectionRawQueue = "";
        _board.CachedMyTeam = new JArray();
        _board.CachedEnemyTeam = new JArray();
        await _cards.ClearCardsAsync();
        await _cards._uiManager.DispatchAsync(() =>
        {
            _board.ShowTeamsLayout();
        });
    }

    public async Task ShowMyTeamCards(CancellationToken token = default)
    {
        long generation = _cards.Generation;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        var session = await _lcu.GetChampSelectSession(deadline.Token);
        token.ThrowIfCancellationRequested();
        if (generation != _cards.Generation || session?["myTeam"] is not JArray team || team.Count == 0)
        {
            return;
        }

        ChampSelect.Update((JObject)session);

        // A custom game (-1) or a queue without its own history filter (Mayhem's 3270) is resolved from the game mode
        // once per champion select; later snapshots reuse it.
        string raw = session.Value<string>("queueId") ?? "";
        string queue = raw.Length > 0 && raw == _selectionRawQueue ? _selectionQueue : raw;
        if (queue != _selectionQueue || queue.Length == 0)
        {
            if (string.IsNullOrEmpty(queue) || League.Parsers.PlayerMatchDataFetcher.GetQueueFilter(queue).Length == 0)
            {
                var game = await _lcu.GetGameSession(deadline.Token);
                string resolved = GameQueues.ForHistory(game?["gameData"]);
                queue = resolved.Length > 0 ? resolved : queue;
            }
        }
        token.ThrowIfCancellationRequested();
        if (generation != _cards.Generation)
        {
            return;
        }

        _selectionQueue = queue;
        _selectionRawQueue = raw;
        _board.CachedMyTeam = RoomPlayerLoader.Normalize(team);
        // Reconcile every snapshot. The loader keeps completed and in-flight players unchanged.
        await _cards.UpdateTeamAsync(team, true, generation, queue);
    }

    public void StartGameSessionLoad()
    {
        StopGameSessionLoad();
        var cancellation = _gameSessionLoad = new CancellationTokenSource();
        bool clearCards = !_fromChampionSelect;
        long generation = clearCards ? _cards.BeginSession() : _cards.Generation;
        _fromChampionSelect = false;
        _ = LoadGameSessionAsync(generation, cancellation.Token, clearCards);
    }

    private enum RosterAttempt
    {
        // 名单还没就绪，或换了新一局，需要重试/停止。
        Unavailable,
        Stale,

        // 已显示名单，但人数不足或含选人阶段补的临时身份，继续等更完整的名单。
        Partial,
        Complete,
    }

    private async Task LoadGameSessionAsync(long generation, CancellationToken token, bool clearCards)
    {
        bool hadRoster = false;
        var last = RosterAttempt.Unavailable;
        try
        {
            await ShowTeamsLayoutAsync(generation, token, clearCards);
            // Team data may not be ready at the first InProgress transition. Retry the roster,
            // without making the game-phase monitor await player histories or slow LCU calls.
            for (int attempt = 0; attempt < 5 && generation == _cards.Generation; attempt++)
            {
                try
                {
                    var result = last = await TryLoadRosterOnceAsync(generation, null, token);
                    if (result == RosterAttempt.Stale)
                    {
                        return;
                    }

                    hadRoster |= result is RosterAttempt.Partial or RosterAttempt.Complete;
                    // Allow a later complete team list to replace a provisional hidden profile.
                    if (result == RosterAttempt.Complete)
                    {
                        return;
                    }
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    RoomLoadDiagnostics.Shared.Report(generation, "session-timeout");
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    RoomLoadDiagnostics.Shared.Report(generation, "session-failed", detail: ex.GetType().Name);
                }
                await Task.Delay(1500, token);
            }

            if (last == RosterAttempt.Partial)
            {
                await PlaceHiddenPlayersAsync(generation, token);
            }

            RoomLoadDiagnostics.Shared.Report(generation, hadRoster ? "roster-ready" : "roster-unavailable");
        }
        // StopGameSessionLoad cancelled this load for a newer session or a cleared snapshot.
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            RoomLoadDiagnostics.Shared.Report(generation, "session-display-failed", detail: ex.GetType().Name);
        }
    }

    private async Task ShowTeamsLayoutAsync(long generation, CancellationToken token, bool clearCards)
    {
        if (clearCards)
        {
            _board.CachedMyTeam = new JArray();
            _board.CachedEnemyTeam = new JArray();
            await _cards.ClearCardsAsync();
        }
        await _cards._uiManager.DispatchAsync(() =>
        {
            if (token.IsCancellationRequested || generation != _cards.Generation)
            {
                return;
            }

            _board.ShowTeamsLayout();
        });
    }

    /// <summary>
    /// 名单仍不完整时（隐藏玩家不在客户端会话的任何一队里），等游戏内接口可用后用它判断隐藏玩家的队伍，再读一次名单。
    /// 游戏内接口要等加载界面结束才有数据，所以每 1.5 秒查一次，最多约两分钟。
    /// </summary>
    private async Task PlaceHiddenPlayersAsync(long generation, CancellationToken token)
    {
        for (int attempt = 0; attempt < 80 && generation == _cards.Generation; attempt++)
        {
            var liveTeams = await LiveTeamsAsync(token);
            if (liveTeams != null)
            {
                RoomLoadDiagnostics.Shared.Report(generation, "live-teams", detail: $"champions={liveTeams.Count}");
                try
                {
                    await TryLoadRosterOnceAsync(generation, liveTeams, token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !token.IsCancellationRequested)
                {
                    RoomLoadDiagnostics.Shared.Report(generation, "session-failed", detail: ex.GetType().Name);
                }

                return;
            }

            await Task.Delay(1500, token);
        }
    }

    /// <summary>Each live champion's team (100 or 200); null while the game is still loading or 2999 is unavailable.</summary>
    private async Task<IReadOnlyDictionary<int, int>?> LiveTeamsAsync(CancellationToken token)
    {
        try
        {
            using var live = new Clients.LiveMatchClient();
            var snapshot = await live.GetAsync(token);
            var known = _resources.Champions.Champions ?? [];
            var teams = new Dictionary<int, int>();
            foreach (var player in snapshot.Players)
            {
                int champion = Models.LiveChampionIdentity.Resolve(player, known)?.Id ?? 0;
                int team = Models.LiveMatchSnapshot.TeamId(player.Team);
                if (champion > 0 && team > 0)
                {
                    teams[champion] = team;
                }
            }

            return teams.Count > 0 ? teams : null;
        }
        catch (Exception e)
            when (e is HttpRequestException or Newtonsoft.Json.JsonException
                || (e is OperationCanceledException && !token.IsCancellationRequested)
            )
        {
            // The game is still loading; the caller asks again.
            return null;
        }
    }

    /// <summary>
    /// 读一次对局会话；只有能确定自己在哪一队时才显示双方名单。单次读取最多等 8 秒。
    /// </summary>
    private async Task<RosterAttempt> TryLoadRosterOnceAsync(
        long generation,
        IReadOnlyDictionary<int, int>? liveTeams,
        CancellationToken token
    )
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        var summoner = await _lcu.GetCurrentSummoner(deadline.Token);
        var session = await _lcu.GetGameSession(deadline.Token);
        token.ThrowIfCancellationRequested();
        if (generation != _cards.Generation)
        {
            return RosterAttempt.Stale;
        }

        string puuid = summoner?.Value<string>("puuid") ?? "";
        var data = session?["gameData"];
        var one = data?["teamOne"] as JArray;
        var two = data?["teamTwo"] as JArray;
        if (puuid.Length == 0 || one == null || two == null)
        {
            return RosterAttempt.Unavailable;
        }

        bool inOne = one.Any(p => p.Value<string>("puuid") == puuid);
        bool inTwo = two.Any(p => p.Value<string>("puuid") == puuid);
        if (inOne && inTwo)
        {
            // Leftovers from an earlier game put the user on both sides; the live game tells which players are real.
            data = await KeepLivePlayersAsync((JObject)data!, generation, deadline.Token);
            one = data?["teamOne"] as JArray ?? new();
            two = data?["teamTwo"] as JArray ?? new();
            inOne = one.Any(p => p.Value<string>("puuid") == puuid);
            inTwo = two.Any(p => p.Value<string>("puuid") == puuid);
        }

        if (inOne == inTwo)
        {
            return RosterAttempt.Unavailable;
        }

        // Returning to the lobby after the game needs the client's own queue; the cards use the one for statistics.
        _board.GameMode = data?["queue"]?.Value<string>("id") ?? "";
        string queue = GameQueues.ForHistory(data);
        AppLog.Shared.State(
            LogCategory.Game,
            "game-queue",
            $"对局队列 {_board.GameMode}（统计按 {queue}），双方 {one.Count}+{two.Count} 人"
        );
        var resolved = RoomPlayerLoader.ResolveGameTeams((JObject)data!, liveTeams);
        var ours = RoomPlayerLoader.KeepSelectionOrder(inOne ? resolved.One : resolved.Two, _board.CachedMyTeam);
        var theirs = WithoutAllies(ours, inOne ? resolved.Two : resolved.One);
        int supplemented = ours.Concat(theirs).Count(p => p.Value<bool?>("__roomSelectionOnly") == true);
        RoomLoadDiagnostics.Shared.Report(
            generation,
            "session-roster",
            detail: $"one={one.Count} two={two.Count} selections={(data?["playerChampionSelections"] as JArray)?.Count ?? 0} ally={ours.Count} enemy={theirs.Count} supplemented={supplemented}"
        );
        AnnounceWatchedChampions(generation, theirs);
        _board.CachedMyTeam = ours;
        _board.CachedEnemyTeam = theirs;
        await _cards.UpdateTeamAsync(ours, true, generation, queue);
        await _cards.UpdateTeamAsync(theirs, false, generation, queue);
        return ours.Count == 5 && theirs.Count == 5 && supplemented == 0
            ? RosterAttempt.Complete
            : RosterAttempt.Partial;
    }

    /// <summary>The session with only the players whose champions are in the live game; null when 2999 is unavailable.</summary>
    private async Task<JObject?> KeepLivePlayersAsync(JObject data, long generation, CancellationToken token)
    {
        HashSet<int> champions;
        try
        {
            using var live = new Clients.LiveMatchClient();
            var snapshot = await live.GetAsync(token);
            var known = _resources.Champions.Champions ?? [];
            champions = snapshot
                .Players.Select(p => Models.LiveChampionIdentity.Resolve(p, known)?.Id ?? 0)
                .Where(id => id > 0)
                .ToHashSet();
        }
        catch (Exception e)
            when (e is HttpRequestException or Newtonsoft.Json.JsonException
                || (e is OperationCanceledException && !token.IsCancellationRequested)
            )
        {
            AppLog.Shared.Warn(LogCategory.Game, "对局玩家：客户端名单含上一局残留，游戏内名单读取失败", e);
            return null;
        }

        RoomLoadDiagnostics.Shared.Report(
            generation,
            "session-conflict",
            detail: $"one={(data["teamOne"] as JArray)?.Count ?? 0} two={(data["teamTwo"] as JArray)?.Count ?? 0} live={champions.Count}"
        );
        return champions.Count > 0 ? GameSessionTeams.KeepLive(data, champions) : null;
    }

    // Known identities must never appear on both sides.
    private static JArray WithoutAllies(JArray ours, JArray theirs)
    {
        var ourIds = ours.Select(p => p.Value<long?>("summonerId") ?? 0).Where(id => id > 0).ToHashSet();
        var ourPuuids = ours.Select(RoomPlayerLoader.PublicPuuid).Where(p => p.Length > 0).ToHashSet();
        return new JArray(
            theirs
                .Where(p =>
                    !ourIds.Contains(p.Value<long?>("summonerId") ?? 0)
                    && !ourPuuids.Contains(RoomPlayerLoader.PublicPuuid(p))
                )
                .Select(p => p.DeepClone())
        );
    }

    // Chimes before the cards load player histories, which can take several seconds.
    private void AnnounceWatchedChampions(long generation, JArray enemies)
    {
        var watched = _board.GetAppConfig()?.AlertChampionIds;
        if (watched is not { Count: > 0 })
        {
            return;
        }

        var found = _championAlerts.Update(generation, enemies.Select(p => p.Value<int?>("championId") ?? 0), watched);
        if (found.Count > 0)
        {
            var champions = _resources.Champions;
            AppLog.Shared.Info(
                LogCategory.Game,
                "英雄提醒：敌方有 " + string.Join("、", found.Select(id => champions?.GetById(id)?.Name ?? $"#{id}"))
            );
        }
    }

    private void StopGameSessionLoad()
    {
        _gameSessionLoad?.Cancel();
        _gameSessionLoad?.Dispose();
        _gameSessionLoad = null;
    }

    public void ClearSnapshots()
    {
        StopGameSessionLoad();
        _cards.CancelPendingLoads();
        _fromChampionSelect = false;
        _board.ResetChampSelectSnapshot();
    }
}
