using System.Collections.Concurrent;
using System.Diagnostics;
using League.Infrastructure;
using League.Managers;
using League.Models;
using League.Plugins;
using League.Services;
using Newtonsoft.Json.Linq;
using static League.FormMain;

namespace League.Parsers
{
    public class MatchQueryProcessor
    {
        // 静态图片缓存（保持原有行为）
        internal static readonly ConcurrentDictionary<string, Image> _imageCache = new();

        // 服务依赖（设为 readonly）
        private readonly PlayerMatchDataFetcher _fetcher;
        private readonly MatchDataParser _parser;
        private readonly PlayerMatchCacheManager _cacheManager;

        private readonly PlayerInfoFactory _factory;

        // 隐藏玩家的战绩由可选的本机插件提供；返回 null 表示没有插件。
        private readonly Func<NativeAnonymousPlayerPlugin?> _plugin;
        private int _matchHistoryCount = 20;

        public void SetMatchHistoryCount(int count)
        {
            int valid = count is 10 or 20 or 30 or 50 ? count : 20;
            if (_matchHistoryCount == valid)
            {
                return;
            }

            _matchHistoryCount = valid;
            ClearPlayerMatchCache();
        }

        private readonly IGameResources _resources;

        public MatchQueryProcessor(
            IGameResources resources,
            PlayerMatchDataFetcher fetcher,
            PlayerCardFactory failedCards,
            PlayerMatchCacheManager? cache = null,
            Func<NativeAnonymousPlayerPlugin?>? plugin = null
        )
        {
            _resources = resources;
            _plugin = plugin ?? (() => AnonymousPlayerPluginLoader.Current);
            _fetcher = fetcher;
            _parser = new MatchDataParser(resources);
            _cacheManager = cache ?? new PlayerMatchCacheManager();
            _factory = new PlayerInfoFactory(failedCards, resources);
        }

        public async Task<PlayerMatchInfo> SafeFetchPlayerMatchInfoAsync(JToken playerData, int retryTimes = 2)
        {
            long sid = playerData["summonerId"]?.Value<long>() ?? 0;
            string puuid = playerData["puuid"]?.ToString() ?? "";
            int cid = playerData["championId"]?.Value<int>() ?? 0;

            string nameVisibility = playerData["nameVisibilityType"]?.ToString() ?? "UNHIDDEN";

            // 🔥 真正隐藏的玩家才直接返回 Hidden
            if (nameVisibility == "HIDDEN")
            {
                Debug.WriteLine($"[HiddenPlayer] nameVisibility=HIDDEN → 标记为隐藏");
                return await FetchHiddenPlayerAsync(playerData, sid, cid);
            }

            // summonerId 为0，但有 puuid → 数据不完整，使用 puuid 兜底查询
            if (sid == 0 && !string.IsNullOrEmpty(puuid))
            {
                Debug.WriteLine($"[Puuid兜底] summonerId=0 但有 puuid，使用 puuid 查询: {puuid.Substring(0, 8)}...");

                var tempData = new JObject
                {
                    ["puuid"] = puuid,
                    ["championId"] = cid,
                    ["summonerId"] = 0,
                };

                return await FetchPlayerMatchInfoAsync(tempData);
            }

            // 正常情况
            for (int attempt = 1; attempt <= retryTimes + 1; attempt++)
            {
                try
                {
                    var info = await FetchPlayerMatchInfoAsync(playerData);
                    if (
                        info?.Player != null
                        && (!string.IsNullOrEmpty(info.Player.Puuid) || info.Player.SummonerId != 0)
                    )
                    {
                        return info;
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Shared.Warn(LogCategory.Data, $"[SafeFetch] 第{attempt}次失败", ex);
                    if (attempt <= retryTimes)
                    {
                        await Task.Delay(800);
                    }
                }
            }

            // 最终失败
            Debug.WriteLine($"[SafeFetch] 多次尝试后仍失败 → SID:{sid} Puuid:{puuid.Substring(0, 8)}...");
            return _factory.CreateFailedPlayerInfo(sid, cid);
        }

        public async Task<PlayerMatchInfo> FetchPlayerMatchInfoAsync(
            JToken playerData,
            CancellationToken cancellationToken = default,
            string? queueOverride = null,
            Action<string>? stage = null
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (playerData == null)
            {
                throw new ArgumentNullException(nameof(playerData));
            }

            long summonerId = playerData["summonerId"]?.Value<long>() ?? 0;
            string puuid = playerData["puuid"]?.ToString() ?? "";
            int championId = playerData["championId"]?.Value<int>() ?? 0;

            if (IsHiddenPlayer(playerData, summonerId, puuid))
            {
                return await TryFetchPluginPlayerAsync(playerData, championId, queueOverride, stage, cancellationToken)
                    ?? _factory.CreateHiddenPlayerInfo(summonerId, championId);
            }

            // 缓存检查
            stage?.Invoke("queue");
            string queueId = queueOverride ?? await _fetcher.GetCurrentQueueIdAsync(cancellationToken);
            int count = _matchHistoryCount;
            string historyFilter = PlayerMatchDataFetcher.GetQueueFilter(queueId) + ":" + count;
            if (
                summonerId != 0
                && _cacheManager.TryGetPlayerMatch(summonerId, historyFilter, out var cached)
                && cached.Player.Puuid == puuid
            )
            {
                cached = await CopyCachedForChampionAsync(cached, championId, queueOverride, cancellationToken);
                stage?.Invoke("cache-hit");
                return cached;
            }

            return await QueryPlayerMatchInfoAsync(
                summonerId,
                puuid,
                championId,
                queueId,
                count,
                historyFilter,
                queueOverride,
                stage,
                cancellationToken
            );
        }

        /// <summary>
        /// 缓存未命中时的查询：召唤师资料 → 段位 → 战绩 → 解析，结果按玩家和模式写入缓存。
        /// </summary>
        private async Task<PlayerMatchInfo> QueryPlayerMatchInfoAsync(
            long summonerId,
            string puuid,
            int championId,
            string queueId,
            int count,
            string historyFilter,
            string? queueOverride,
            Action<string>? stage,
            CancellationToken cancellationToken
        )
        {
            stage?.Invoke("profile");
            var summonerInfo =
                summonerId != 0
                    ? await _fetcher.GetGameNameBySummonerIdAsync(summonerId.ToString(), cancellationToken)
                    : null;
            if (summonerInfo == null && summonerId != 0)
            {
                throw new HttpRequestException("Player profile unavailable");
            }

            string gameName = summonerInfo?["gameName"]?.ToString() ?? "未知玩家";
            string tagLine = summonerInfo?["tagLine"]?.ToString() ?? "";
            string privacyStatus =
                summonerInfo?["privacy"]?.ToString().Equals("PUBLIC", StringComparison.OrdinalIgnoreCase) == true
                    ? "公开"
                    : "隐藏";
            puuid = summonerInfo?["puuid"]?.ToString() ?? puuid;

            // 拼接完整名称
            string fullName = string.IsNullOrEmpty(tagLine) ? gameName : $"{gameName}#{tagLine}";

            if (string.IsNullOrEmpty(puuid) || puuid.Length < 10)
            {
                return _factory.CreateHiddenPlayerInfo(0, championId);
            }

            stage?.Invoke("rank");
            var rankedStats = await _fetcher.GetRankedStatsAsync(puuid, cancellationToken);
            string soloRank = GetFormattedRank(rankedStats, "单双排");
            string flexRank = GetFormattedRank(rankedStats, "灵活组排");

            stage?.Invoke("history");
            var matchesJson = await _fetcher.GetPlayerMatchesAsync(puuid, queueId, count, cancellationToken);
            stage?.Invoke("parse");
            var result = await _parser.ParsePlayerMatchInfo(puuid, matchesJson, cancellationToken);

            result.Player = new PlayerInfo
            {
                Puuid = puuid,
                SummonerId = summonerId,
                ChampionId = championId,
                ChampionName = _resources.GetChampionById(championId)?.Name ?? "Unknown",
                Avatar =
                    queueOverride == null
                        ? await _resources.GetChampionIconAsync(championId).WaitAsync(cancellationToken)
                        : null!,
                GameName = gameName, // 短名字（显示用）
                FullName = fullName, // 完整名字（复制用）  ← 关键
                SoloRank = soloRank,
                FlexRank = flexRank,
                IsPublic = privacyStatus,
            };

            // 计算玩家是否压力怪
            CalculatePlayerBehavior(result);

            cancellationToken.ThrowIfCancellationRequested();
            _cacheManager.CachePlayerMatch(summonerId, historyFilter, result);
            return result;
        }

        // 没有插件时，名称隐藏的玩家只显示隐藏卡片，不重试也不查询战绩。
        private async Task<PlayerMatchInfo> FetchHiddenPlayerAsync(JToken playerData, long summonerId, int championId)
        {
            if (_plugin() == null)
            {
                return _factory.CreateHiddenPlayerInfo(summonerId, championId);
            }

            try
            {
                return await FetchPlayerMatchInfoAsync(playerData);
            }
            catch (Exception ex)
            {
                AppLog.Shared.Warn(LogCategory.Data, "[SafeFetch] 插件查询战绩失败", ex);
                return _factory.CreateFailedPlayerInfo(summonerId, championId);
            }
        }

        // 插件可以替隐藏卡片提供战绩；插件缺失或不处理这个玩家时返回 null，由调用方显示隐藏卡片。
        private async Task<PlayerMatchInfo?> TryFetchPluginPlayerAsync(
            JToken playerData,
            int championId,
            string? queueOverride,
            Action<string>? stage,
            CancellationToken cancellationToken
        )
        {
            var plugin = _plugin();
            if (plugin == null)
            {
                return null;
            }

            stage?.Invoke("queue");
            string queueId = queueOverride ?? await _fetcher.GetCurrentQueueIdAsync(cancellationToken);
            stage?.Invoke("history");
            var host = AnonymousPlayerPluginLoader.CreateHost(() => _fetcher.LcuConnection, _fetcher.SgpConnection);
            var lookup = await plugin.GetMatchesAsync(
                host,
                playerData,
                PlayerMatchDataFetcher.GetQueueFilter(queueId),
                _matchHistoryCount,
                cancellationToken
            );
            if (lookup == null)
            {
                return null;
            }

            stage?.Invoke("name");
            var name = await ReadHiddenPlayerNameAsync(host, lookup.Puuid, cancellationToken);
            stage?.Invoke("rank");
            var rankedStats = await ReadHiddenPlayerRankAsync(lookup.Puuid, cancellationToken);
            stage?.Invoke("parse");
            var result = await _parser.ParsePlayerMatchInfo(
                lookup.Puuid,
                JArray.Parse(lookup.MatchesJson),
                cancellationToken
            );
            result.Player = new PlayerInfo
            {
                Puuid = lookup.Puuid,
                ChampionId = championId,
                ChampionName = _resources.GetChampionById(championId)?.Name ?? "Unknown",
                Avatar =
                    queueOverride == null
                        ? await _resources.GetChampionIconAsync(championId).WaitAsync(cancellationToken)
                        : null!,
                GameName = name.Display,
                FullName = name.Full,
                SoloRank = rankedStats == null ? "隐藏" : GetFormattedRank(rankedStats, "单双排"),
                FlexRank = rankedStats == null ? "隐藏" : GetFormattedRank(rankedStats, "灵活组排"),
                IsPublic = "隐藏",
                NameColor = Color.Gray,
            };
            CalculatePlayerBehavior(result);
            cancellationToken.ThrowIfCancellationRequested();
            return result;
        }

        // 查不到段位时仍显示「隐藏」，不影响战绩。
        private async Task<Dictionary<string, RankedStats>?> ReadHiddenPlayerRankAsync(
            string puuid,
            CancellationToken cancellationToken
        )
        {
            try
            {
                return await _fetcher.GetRankedStatsAsync(puuid, cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or Newtonsoft.Json.JsonException)
            {
                AppLog.Shared.Warn(LogCategory.Data, "[匿名玩家] 按 puuid 查段位失败，显示隐藏", ex);
                return null;
            }
        }

        // 插件已经找到账号，名字按 puuid 向客户端查；查不到时仍显示「隐藏玩家」。
        private static async Task<HiddenPlayerName> ReadHiddenPlayerNameAsync(
            IAnonymousPlayerHost host,
            string puuid,
            CancellationToken cancellationToken
        )
        {
            try
            {
                return HiddenPlayerName.From(await host.GetSummonerAsync(puuid, cancellationToken));
            }
            catch (Exception ex) when (ex is HttpRequestException or Newtonsoft.Json.JsonException)
            {
                AppLog.Shared.Warn(LogCategory.Data, "[匿名玩家] 按 puuid 查名字失败，显示隐藏玩家", ex);
                return HiddenPlayerName.Fallback;
            }
        }

        // 名称隐藏、身份缺失或被混淆的玩家只显示隐藏卡片，不查询战绩。
        private static bool IsHiddenPlayer(JToken playerData, long summonerId, string puuid)
        {
            string nameVisibility = playerData["nameVisibilityType"]?.ToString() ?? "UNHIDDEN";
            return nameVisibility == "HIDDEN"
                || string.IsNullOrEmpty(puuid)
                || summonerId == 0
                || puuid.StartsWith("OBFUSCATED_")
                || puuid.StartsWith("HIDDEN_");
        }

        // 缓存按玩家和模式保存；同一玩家换英雄时复制一份，换上当前英雄的名称和头像。
        private async Task<PlayerMatchInfo> CopyCachedForChampionAsync(
            PlayerMatchInfo cached,
            int championId,
            string? queueOverride,
            CancellationToken cancellationToken
        )
        {
            var copy = cached.CopyForChampion(championId);
            copy.Player.ChampionId = championId;
            copy.Player.ChampionName = _resources.GetChampionById(championId)?.Name ?? "Unknown";
            if (queueOverride == null)
            {
                copy.Player.Avatar = await _resources.GetChampionIconAsync(championId).WaitAsync(cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            return copy;
        }

        private void CalculatePlayerBehavior(PlayerMatchInfo info)
        {
            if (info?.RecentMatches == null || info.RecentMatches.Count == 0)
            {
                return;
            }

            int surrenderCount = 0;
            int totalMissing = 0;
            int totalVision = 0;
            int totalGetBack = 0;
            int totalDanger = 0;
            int shortCount = 0;

            foreach (var m in info.RecentMatches)
            {
                if (m.GameEndedInSurrender || m.GameEndedInEarlySurrender)
                {
                    surrenderCount++;
                }

                if (m.GameDurationMinutes < 18)
                {
                    shortCount++;
                }

                totalMissing += m.EnemyMissingPings;
                totalVision += m.EnemyVisionPings;
                totalGetBack += m.GetBackPings;
                totalDanger += m.DangerPings;
            }

            int count = info.RecentMatches.Count;
            var b = info.Behavior;

            b.SurrenderRate = Math.Round(surrenderCount * 100.0 / count, 1);
            // 平均值判定标签，总次数用于发送
            b.AvgMissingPings = totalMissing / (double)count;
            b.AvgVisionPings = totalVision / (double)count;
            b.AvgGetBackPings = totalGetBack / (double)count;
            b.AvgDangerPings = totalDanger / (double)count;
            b.TotalMissingPings = totalMissing;
            b.TotalVisionPings = totalVision;
            b.TotalGetBackPings = totalGetBack;
            b.TotalDangerPings = totalDanger;

            b.ShortGameCount = shortCount;
            b.BehaviorSummary = BehaviorTags.Summary(b);
        }

        private string GetFormattedRank(Dictionary<string, RankedStats> rankedStats, string queueType)
        {
            if (rankedStats?.TryGetValue(queueType, out var stats) == true)
            {
                return $"{stats.FormattedTier}({stats.LeaguePoints})";
            }
            return "未知";
        }

        public void ClearPlayerMatchCache()
        {
            _cacheManager.ClearCache();
        }
    }
}
