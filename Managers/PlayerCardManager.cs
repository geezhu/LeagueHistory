using League.Clients;
using League.Models;
using League.Networking;
using League.Parsers;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Managers;

public sealed class PlayerCardManager : IDisposable
{
    private readonly MatchQueryProcessor _matchQueryProcessor;
    private readonly PlayerCardCache _cache = new();

    // Histories the plugin loaded for hidden players: they have no summoner ID, so the cache cannot hold them.
    private volatile PlayerMatchInfo[] _anonymous = [];
    public readonly PlayerCardUIManager _uiManager;
    public readonly PlayerCardFactory _factory;
    private readonly RoomPlayerLoader _loader;
    public long Generation => _loader.Generation;

    public PlayerCardManager(
        FormMain form,
        MatchQueryProcessor matchQueryProcessor,
        PlayerCardFactory factory,
        LcuSession lcu
    )
    {
        _factory = factory;
        _matchQueryProcessor = matchQueryProcessor;
        _uiManager = new PlayerCardUIManager(form, lcu);
        _loader = new RoomPlayerLoader(
            FetchAsync,
            _uiManager.DispatchAsync,
            states =>
            {
                foreach (var team in states.GroupBy(s => s.Ally))
                {
                    new PartyDetector().Detect(
                        team.Where(s => !string.IsNullOrEmpty(s.Info?.Player?.Puuid)).Select(s => s.Info!).ToList()
                    );
                }

                _uiManager.Render(states);
                _anonymous =
                [
                    .. states
                        .Where(s =>
                            s.Info?.Player is { SummonerId: 0 } player
                            && LoadingRosterIdentityService.HasPuuid(player.Puuid)
                        )
                        .Select(s => s.Info!.CopyForChampion(s.Player.Value<int?>("championId") ?? 0)),
                ];
                _cache.Replace(
                    states
                        .Where(s => s.Info?.Player?.SummonerId > 0)
                        .Select(s => s.Info!.CopyForChampion(s.Player.Value<int?>("championId") ?? 0))
                );
            }
        );
        _uiManager.RetryRequested = (key, generation) => _ = RetryAsync(key, generation);
        form.Disposed += (_, _) => Dispose();
    }

    private Task<PlayerMatchInfo> FetchAsync(JObject player, CancellationToken token)
    {
        long generation = Generation;
        string key = RoomPlayerLoader.Identity(player, 0);
        return _matchQueryProcessor.FetchPlayerMatchInfoAsync(
            player,
            token,
            player.Value<string>("__roomQueue"),
            stage => RoomLoadDiagnostics.Shared.Report(generation, "fetch-" + stage, key)
        );
    }

    private async Task RetryAsync(string key, long generation)
    {
        try
        {
            await _loader.RetryAsync(key, generation);
        }
        // A newer room or a closed window cancelled the retry; its result is no longer wanted.
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            RoomLoadDiagnostics.Shared.Report(generation, "retry-failed", key, ex.GetType().Name);
        }
    }

    public Task UpdateTeamAsync(JArray players, bool ally, long generation, string queueId)
    {
        var snapshot = (JArray)players.DeepClone();
        foreach (var player in snapshot.OfType<JObject>())
        {
            player["__roomQueue"] = queueId;
        }

        return _loader.UpdateTeamAsync(snapshot, ally, generation);
    }

    public async Task ReloadCurrentRoomAsync()
    {
        _matchQueryProcessor.ClearPlayerMatchCache();
        try
        {
            await _loader.ReloadAllAsync();
        }
        catch (OperationCanceledException)
        {
            // A newer room or a closed window cancelled the reload; its result is no longer wanted.
        }
        catch (Exception ex)
        {
            RoomLoadDiagnostics.Shared.Report(Generation, "reload-failed", detail: ex.GetType().Name);
        }
    }

    public Task ClearCardsAsync() => _uiManager.DispatchAsync(() => _uiManager.Render(Array.Empty<RoomPlayerState>()));

    public long BeginSession()
    {
        long generation = _loader.Reset();
        _cache.ClearGameState();
        _anonymous = [];
        return generation;
    }

    public void CancelPendingLoads() => _loader.Reset();

    public PlayerMatchInfo CreateFailedPlayerInfo(long sid, int champion) =>
        _factory.CreateFailedPlayerInfo(sid, champion);

    public Dictionary<long, PlayerMatchInfo> GetAllCachedPlayerInfos() => _cache.GetAllCachedPlayerInfos();

    public IReadOnlyList<PlayerMatchInfo> GetAnonymousPlayerInfos() => _anonymous;

    public void ClearAllCaches()
    {
        _matchQueryProcessor.ClearPlayerMatchCache();
        _cache.ClearAll();
        _anonymous = [];
    }

    public void ClearGameState()
    {
        CancelPendingLoads();
        _cache.ClearGameState();
        _anonymous = [];
    }

    public void Dispose() => _loader.Dispose();
}
