using System.Diagnostics;
using League.Clients;
using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;
using static League.FormMain;

namespace League.Parsers
{
    /// <summary>
    /// 负责所有外部数据获取（LCU / SGP 调用）
    /// </summary>
    public class PlayerMatchDataFetcher
    {
        private readonly LcuSession? _lcu;
        private readonly SgpSession? _sgp;

        // 未注入时每次取当前的 Globals 会话，与 MatchQueryProcessor 的资源回退一致。
        private LcuSession Lcu => _lcu ?? Globals.lcuClient;
        private SgpSession Sgp => _sgp ?? Globals.sgpClient;

        // 匿名玩家插件宿主要用同一组会话。
        public HttpClient? LcuConnection => Lcu?.Client;
        public SgpSession SgpConnection => Sgp;

        public PlayerMatchDataFetcher(LcuSession? lcu = null, SgpSession? sgp = null)
        {
            _lcu = lcu;
            _sgp = sgp;
        }

        public async Task<JObject> GetGameNameBySummonerIdAsync(
            string summonerId,
            CancellationToken cancellationToken = default
        )
        {
            return await Lcu.GetGameNameBySummonerId(summonerId, cancellationToken);
        }

        public async Task<Dictionary<string, RankedStats>> GetRankedStatsAsync(
            string puuid,
            CancellationToken cancellationToken = default
        )
        {
            var rankedJson = await Lcu.GetCurrentRankedStatsAsync(puuid, cancellationToken);
            return RankedStats.FromJson(rankedJson);
        }

        public async Task<JArray> GetPlayerMatchesAsync(
            string puuid,
            string currentQueueId,
            int count = 20,
            CancellationToken cancellationToken = default
        )
        {
            count = count is 10 or 20 or 30 or 50 ? count : 20;
            string queueFilter = GetQueueFilter(currentQueueId);
            var matches = await Sgp.SgpFetchLatestMatches(puuid, 0, count, queueFilter, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            return matches ?? throw new HttpRequestException("Match history unavailable");
        }

        public async Task<string> GetCurrentQueueIdAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                var session = await Lcu.GetGameSession(cancellationToken);
                // Custom games report queue -1; their game mode picks the history filter.
                var queueId = GameQueues.ForHistory(session?["gameData"]);
                if (!string.IsNullOrEmpty(queueId) && queueId != "0")
                {
                    return queueId;
                }

                var selection = await Lcu.GetChampSelectSession(cancellationToken);
                return selection?["queueId"]?.ToString() ?? "";
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                AppLog.Shared.Warn(LogCategory.Data, "[模式过滤] 获取 session 失败", ex);
            }
            return "";
        }

        public static string GetQueueFilter(string queueId)
        {
            return queueId switch
            {
                "420" => "q_420",
                "440" => "q_440",
                "400" => "q_400",
                "430" => "q_430",
                "450" => "q_450",
                "480" => "q_480",
                "490" => "q_490",
                "2400" => "q_2400",
                _ => "",
            };
        }
    }
}
