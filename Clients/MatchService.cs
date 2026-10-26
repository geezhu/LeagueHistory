using System.Diagnostics;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Clients
{
    /// <summary>
    /// 对战记录服务
    /// </summary>
    public class MatchService
    {
        private readonly LcuClient _client;
        private readonly Queue<long> _responseTimeHistory = new();
        private const int MaxHistorySize = 5;
        private readonly SemaphoreSlim _concurrencySemaphore = new(6);

        public MatchService(LcuClient client)
        {
            _client = client ?? throw new ArgumentNullException(nameof(client));
        }

        /// <summary>
        /// 分页查询历史战绩
        /// </summary>
        public async Task<JArray> FetchMatchesWithRetryAsync(
            string puuid,
            int begIndex,
            int endIndex,
            bool isPreheat = false
        )
        {
            int maxRetries = isPreheat ? 1 : 3;
            int attempt = 0;
            string lastFailure = "未开始";
            Exception? lastError = null;
            var elapsed = Stopwatch.StartNew();
            while (attempt < maxRetries)
            {
                attempt++;
                await _concurrencySemaphore.WaitAsync();
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(attempt == 1 ? 2 : 4));

                    var path =
                        $"/lol-match-history/v1/products/lol/{puuid}/matches?begIndex={begIndex}&endIndex={endIndex}";

                    var watch = Stopwatch.StartNew();
                    var response = await _client.GetAsync(path, cts.Token);
                    watch.Stop();

                    if (response.IsSuccessStatusCode)
                    {
                        var content = await response.Content.ReadAsStringAsync(cts.Token);

                        if (!isPreheat)
                        {
                            UpdateResponseTimeHistory(watch.ElapsedMilliseconds);
                            Debug.WriteLine($"[正常请求] （默认返回{endIndex}场）耗时: {watch.ElapsedMilliseconds}ms");
                        }

                        var json = JObject.Parse(content);
                        var games = json["games"]?["games"] as JArray;
                        if (games != null)
                        {
                            AppLog.Shared.ResetStates("match-preheat");
                            return games;
                        }

                        lastFailure = "响应缺少 games";
                        lastError = null;
                        break;
                    }
                    lastFailure = $"HTTP {(int)response.StatusCode}";
                    lastError = null;
                }
                catch (TaskCanceledException ex)
                {
                    lastFailure = "超时";
                    lastError = ex;
                    Debug.WriteLine($"第{attempt}次请求超时");
                    if (isPreheat)
                    {
                        break;
                    }
                }
                catch (Exception ex)
                {
                    lastFailure = DescribeFailure(ex);
                    lastError = ex;
                }
                finally
                {
                    _concurrencySemaphore.Release();
                }
            }

            elapsed.Stop();
            LogFetchFailure(
                $"战绩请求失败：区间 {begIndex}-{endIndex}，尝试 {attempt} 次，最后 {lastFailure}",
                isPreheat,
                "match-preheat",
                elapsed.ElapsedMilliseconds,
                lastError
            );

            return null;
        }

        private static string DescribeFailure(Exception error) =>
            error is HttpRequestException { StatusCode: { } status } ? $"HTTP {(int)status}" : error.GetType().Name;

        private static void LogFetchFailure(
            string summary,
            bool isPreheat,
            string preheatKey,
            long elapsedMilliseconds,
            Exception? error
        )
        {
            if (isPreheat)
            {
                // Preheat failures are routine while the client starts; only a changed outcome is worth a line.
                AppLog.Shared.State(LogCategory.Data, preheatKey, summary);
                return;
            }

            AppLog.Shared.Warn(LogCategory.Data, $"{summary}，耗时 {elapsedMilliseconds}ms", error);
        }

        /// <summary>
        /// 查询最新对战记录（不分页）
        /// </summary>
        public async Task<JArray> FetchLatestMatchesAsync(string puuid, bool isPreheat = false)
        {
            int[] retryDelays = { 10, 15 };
            string lastFailure = "未开始";
            Exception? lastError = null;
            var elapsed = Stopwatch.StartNew();
            int attempt = 0;

            for (int i = 0; i < retryDelays.Length; i++)
            {
                attempt++;
                var timeout = TimeSpan.FromSeconds(retryDelays[i]);

                try
                {
                    using var cts = new CancellationTokenSource(timeout);
                    var response = await _client.GetAsync(
                        $"/lol-match-history/v1/products/lol/{puuid}/matches",
                        cts.Token
                    );

                    response.EnsureSuccessStatusCode();

                    var content = await response.Content.ReadAsStringAsync(cts.Token);
                    var json = JObject.Parse(content);
                    var games = json["games"]?["games"] as JArray;
                    if (games != null)
                    {
                        AppLog.Shared.ResetStates("match-preheat-latest");
                        return games;
                    }

                    lastFailure = "响应缺少 games";
                    lastError = null;
                    break;
                }
                catch (TaskCanceledException ex)
                {
                    lastFailure = "超时";
                    lastError = ex;
                    Debug.WriteLine($"[Fetch超时] {puuid} 超过 {retryDelays[i]} 秒未响应");
                }
                catch (Exception ex)
                {
                    lastFailure = DescribeFailure(ex);
                    lastError = ex;
                }

                if (i < retryDelays.Length - 1)
                {
                    Debug.WriteLine($"[等待重试] 即将进行第{i + 2}次尝试");
                    await Task.Delay(1000);
                }
            }

            elapsed.Stop();
            LogFetchFailure(
                $"最新战绩请求失败：尝试 {attempt} 次，最后 {lastFailure}",
                isPreheat,
                "match-preheat-latest",
                elapsed.ElapsedMilliseconds,
                lastError
            );

            return null;
        }

        /// <summary>
        /// 获取完整对战详情
        /// </summary>
        public async Task<JObject> GetFullMatchByGameIdAsync(long gameId)
        {
            try
            {
                var response = await _client.GetAsync($"/lol-match-history/v1/games/{gameId}");

                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                var content = await response.Content.ReadAsStringAsync();
                return JObject.Parse(content);
            }
            catch (TaskCanceledException ex)
            {
                Debug.WriteLine($"[LCU] 请求超时: {ex.Message}");
                return null;
            }
            catch (Exception ex)
            {
                AppLog.Shared.Warn(LogCategory.Data, "获取完整对战信息失败", ex);
                return null;
            }
        }

        /// <summary>
        /// 更新响应时间历史记录
        /// </summary>
        private void UpdateResponseTimeHistory(long elapsedMs)
        {
            _responseTimeHistory.Enqueue(elapsedMs);
            if (_responseTimeHistory.Count > MaxHistorySize)
            {
                _responseTimeHistory.Dequeue();
            }
        }

        /// <summary>
        /// 获取平均响应时间
        /// </summary>
        public double GetAverageResponseTime()
        {
            if (_responseTimeHistory.Count == 0)
            {
                return 0;
            }

            return _responseTimeHistory.Average();
        }
    }
}
