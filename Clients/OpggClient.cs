using League.Models;
using League.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace League.Clients;

public sealed class OpggClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly OpggCache _cache;

    /// <param name="cache">
    /// Where answers are kept. By default the shared one on disk; a client given its own handler is a test or a check
    /// and keeps its answers in memory instead, never in the user's cache.
    /// </param>
    public OpggClient(HttpMessageHandler? handler = null, OpggCache? cache = null)
    {
        _http = handler == null ? new HttpClient() : new HttpClient(handler);
        _http.BaseAddress = new Uri("https://lol-api-champion.op.gg");
        _http.Timeout = TimeSpan.FromSeconds(20);
        _cache = cache ?? (handler == null ? OpggCache.Shared : new OpggCache());
    }

    public static void Validate(OpggQuery query)
    {
        if (
            !new[] { "global", "kr", "na", "euw" }.Contains(query.Region)
            || !new[] { "ranked", "aram", "arena", "urf", "nexus_blitz" }.Contains(query.Mode)
            || !new[]
            {
                "all",
                "ibsg",
                "gold_plus",
                "platinum_plus",
                "emerald_plus",
                "diamond_plus",
                "master",
                "master_plus",
                "grandmaster",
                "challenger",
            }.Contains(query.Tier)
            || (query.Mode == "ranked" && !new[] { "top", "jungle", "mid", "adc", "support" }.Contains(query.Position))
        )
        {
            throw new InvalidOperationException("该模式或筛选条件暂不支持 OP.GG 攻略。");
        }
    }

    public async Task<OpggBuild> GetBuildAsync(OpggQuery query, bool refresh, CancellationToken token)
    {
        query = query.Normalize();
        Validate(query);
        if (query.ChampionId <= 0)
        {
            throw new InvalidOperationException("请选择英雄。");
        }

        string path =
            $"/api/{query.Region}/champions/{query.Mode}/{query.ChampionId}"
            + (query.Mode == "arena" ? "" : "/" + query.Position)
            + "?tier="
            + query.Tier;
        var (raw, staleSince) = await GetAsync(path, refresh, token);
        return OpggBuild.Parse(raw, query) with { StaleSince = staleSince };
    }

    public async Task<OpggTiers> GetTiersAsync(OpggQuery query, bool refresh, CancellationToken token)
    {
        query = query.Normalize();
        Validate(query);
        var (raw, staleSince) = await GetAsync(
            $"/api/{query.Region}/champions/{query.Mode}?tier={query.Tier}",
            refresh,
            token
        );
        return new OpggTiers((string?)raw["meta"]?["version"] ?? "未知", OpggBuild.ParseTiers(raw, query.Mode))
        {
            StaleSince = staleSince,
        };
    }

    // A fresh answer is used as it is. Otherwise the site is asked, and when it cannot be reached an older answer
    // stands in, marked with when it was fetched; a "no data" answer is not a failure and is reported as such.
    private async Task<(JObject Data, DateTime? StaleSince)> GetAsync(
        string path,
        bool refresh,
        CancellationToken token
    )
    {
        if (!refresh && _cache.Find(path) is { } cached && _cache.IsFresh(cached))
        {
            return ((JObject)cached.Data.DeepClone(), null);
        }

        using var slot = await _cache.LockAsync(path, token);
        var known = _cache.Find(path);
        // Another caller may have fetched it while this one waited.
        if (!refresh && known != null && _cache.IsFresh(known))
        {
            return ((JObject)known.Data.DeepClone(), null);
        }

        try
        {
            var data = await FetchAsync(path, token);
            _cache.Store(path, data);
            return ((JObject)data.DeepClone(), null);
        }
        catch (Exception ex)
            when (known != null
                && !token.IsCancellationRequested
                && ex is HttpRequestException or TaskCanceledException or JsonException
            )
        {
            AppLog.Shared.Warn(
                LogCategory.Data,
                $"OP.GG 请求失败，改用 {known.FetchedUtc.ToLocalTime():MM-dd HH:mm} 的缓存 {path}",
                ex
            );
            return ((JObject)known.Data.DeepClone(), known.FetchedUtc);
        }
    }

    private async Task<JObject> FetchAsync(string path, CancellationToken token)
    {
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using var response = await _http.GetAsync(path, token);
            if (attempt == 0 && ((int)response.StatusCode >= 500 || (int)response.StatusCode == 429))
            {
                await Task.Delay(1000, token);
                continue;
            }
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound || (int)response.StatusCode == 422)
            {
                throw new InvalidDataException("当前英雄、模式或分路暂无可用数据。");
            }

            response.EnsureSuccessStatusCode();
            return JObject.Parse(await response.Content.ReadAsStringAsync(token));
        }
        throw new HttpRequestException("OP.GG 暂时无法访问，请稍后重试。");
    }

    public void Dispose() => _http.Dispose();
}
