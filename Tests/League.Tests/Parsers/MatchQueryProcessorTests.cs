using League.Clients;
using League.Managers;
using League.Models;
using League.Parsers;
using League.Tests.Support;
using Newtonsoft.Json.Linq;

namespace League.Tests.Parsers;

/// <summary>
/// The processor that turns a player card into a player's history. Its resources, data fetcher, failed-card factory
/// and cache come in through the constructor, so the hidden-player rule, the cache hit and the retry give-up path are
/// driven through the public surface. The behaviour averages and the rank text sit behind a successful fetch and are
/// still checked by <c>Tests/StatisticsChecks/MatchQueryProcessorChecks.cs</c>.
/// <para>
/// This class joins the process-wide state collection because the processor owns a process-wide image cache and writes
/// through <c>AppLog.Shared</c> when a fetch fails. Every dependency a test reaches is injected, so it does not swap
/// <c>Globals</c>. The anonymous player plugin is pinned to "absent" because a development machine may have the real
/// DLL installed, which would answer for hidden cards.
/// </para>
/// </summary>
[Collection(EnvironmentCollection.Name)]
public class MatchQueryProcessorTests
{
    [Fact]
    public void PublicSurface_NoArguments_IsAccepted()
    {
        var processor = NewProcessor();

        processor.SetMatchHistoryCount(50);
        processor.ClearPlayerMatchCache();

        Assert.NotNull(processor);
    }

    [Fact]
    public async Task FetchPlayerMatchInfoAsync_MissingPlayerCard_IsRefused()
    {
        var processor = NewProcessor();

        await Assert.ThrowsAsync<ArgumentNullException>(() => processor.FetchPlayerMatchInfoAsync(null!));
    }

    [Fact]
    public async Task FetchPlayerMatchInfoAsync_CancelledRead_IsRefused()
    {
        var processor = NewProcessor();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            processor.FetchPlayerMatchInfoAsync(PlayerCard(7, "p-0000000001"), cancelled.Token)
        );
    }

    [Theory]
    [InlineData(0, "a-real-puuid")]
    [InlineData(7, "")]
    [InlineData(7, "OBFUSCATED_abc")]
    [InlineData(7, "HIDDEN_abc")]
    public async Task FetchPlayerMatchInfoAsync_UnidentifiableCard_ReturnsHiddenCard(long summonerId, string puuid)
    {
        var processor = NewProcessor();

        var info = await processor.FetchPlayerMatchInfoAsync(PlayerCard(summonerId, puuid));

        Assert.Equal("隐藏玩家", info.Player.GameName);
    }

    [Fact]
    public async Task FetchPlayerMatchInfoAsync_MarkedHidden_ReturnsHiddenCard()
    {
        var processor = NewProcessor();
        var card = PlayerCard(7, "a-real-puuid");
        card["nameVisibilityType"] = "HIDDEN";

        var info = await processor.FetchPlayerMatchInfoAsync(card);

        Assert.Equal("隐藏玩家", info.Player.GameName);
    }

    [Fact]
    public async Task FetchPlayerMatchInfoAsync_CachedPlayer_ReturnsCopyForTheAskedChampion()
    {
        var cache = new PlayerMatchCacheManager();
        var cached = CachedPlayer(7, "p-0000000001");
        cache.CachePlayerMatch(7, ":20", cached);
        var processor = NewProcessor(cache: cache);

        var hit = await processor.FetchPlayerMatchInfoAsync(PlayerCard(7, "p-0000000001"), queueOverride: "");

        Assert.NotSame(cached, hit);
        Assert.Equal(103, hit.Player.ChampionId);
        Assert.Equal("p-0000000001", hit.Player.Puuid);
    }

    [Fact]
    public async Task FetchPlayerMatchInfoAsync_CachedPlayer_ReportsTheCacheHitStages()
    {
        var cache = new PlayerMatchCacheManager();
        cache.CachePlayerMatch(7, ":20", CachedPlayer(7, "p-0000000001"));
        var processor = NewProcessor(cache: cache);
        var stages = new List<string>();

        await processor.FetchPlayerMatchInfoAsync(PlayerCard(7, "p-0000000001"), queueOverride: "", stage: stages.Add);

        Assert.Equal(["queue", "cache-hit"], stages);
    }

    [Fact]
    public async Task FetchPlayerMatchInfoAsync_CachedPlayerWithQueueOverride_CarriesNoAvatar()
    {
        var cache = new PlayerMatchCacheManager();
        cache.CachePlayerMatch(7, ":20", CachedPlayer(7, "p-0000000001"));
        var processor = NewProcessor(cache: cache);

        var hit = await processor.FetchPlayerMatchInfoAsync(PlayerCard(7, "p-0000000001"), queueOverride: "");

        Assert.Null(hit.Player.Avatar);
    }

    [Fact]
    public void ClearPlayerMatchCache_FilledCache_DropsTheCachedPlayer()
    {
        var cache = new PlayerMatchCacheManager();
        cache.CachePlayerMatch(7, ":20", CachedPlayer(7, "p-0000000001"));
        var processor = NewProcessor(cache: cache);

        processor.ClearPlayerMatchCache();

        Assert.False(cache.TryGetPlayerMatch(7, ":20", out _));
    }

    [Fact]
    public async Task SafeFetchPlayerMatchInfoAsync_HiddenCard_ReturnsHiddenCardWithoutRetrying()
    {
        var processor = NewProcessor();
        var hidden = PlayerCard(7, "p-0000000001");
        hidden["nameVisibilityType"] = "HIDDEN";

        var info = await processor.SafeFetchPlayerMatchInfoAsync(hidden);

        Assert.Equal("隐藏玩家", info.Player.GameName);
    }

    [Fact]
    public async Task SafeFetchPlayerMatchInfoAsync_ClientNotConnected_GivesUpWithFailedCard()
    {
        var processor = NewProcessor();

        var info = await processor.SafeFetchPlayerMatchInfoAsync(PlayerCard(7, "p-0000000001"), retryTimes: 0);

        Assert.Equal("失败", info.Player.GameName);
    }

    private static MatchQueryProcessor NewProcessor(PlayerMatchCacheManager? cache = null)
    {
        var resources = new FakeGameResources();
        return new MatchQueryProcessor(
            resources,
            new PlayerMatchDataFetcher(new LcuSession(), new SgpSession()),
            new PlayerCardFactory(resources),
            cache,
            () => null
        );
    }

    private static PlayerMatchInfo CachedPlayer(long summonerId, string puuid) =>
        new()
        {
            Player = new PlayerInfo
            {
                SummonerId = summonerId,
                Puuid = puuid,
                GameName = "甲",
                ChampionId = 1,
            },
            WinHistory = [true, false],
        };

    private static JObject PlayerCard(long summonerId, string puuid) =>
        new()
        {
            ["summonerId"] = summonerId,
            ["puuid"] = puuid,
            ["championId"] = 103,
        };
}
