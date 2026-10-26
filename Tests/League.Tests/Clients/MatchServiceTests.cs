using System.Net;
using League.Clients;
using League.Services;
using League.Tests.Support;
using Newtonsoft.Json.Linq;

namespace League.Tests.Clients;

/// <summary>
/// The match-history service's final failure line: a paged request that never succeeds has to leave one summary in the
/// shared log, with the range and the last status, instead of disappearing after the per-attempt diagnostics.
/// The HTTP transport is a stub, so no request leaves the process.
/// </summary>
[Collection(EnvironmentCollection.Name)]
public class MatchServiceTests : IDisposable
{
    private readonly TempFolder _folder = new("match-service");

    public void Dispose()
    {
        _folder.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task FetchMatchesWithRetryAsync_Refused_LogsTheRangeAndLastStatus()
    {
        string body = _folder.File("empty.json");
        await File.WriteAllTextAsync(body, "{}");
        using var handler = new StubHttpHandler(body, HttpStatusCode.InternalServerError);
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://lcu.example/") };
        var service = new MatchService(new LcuClient(http));

        JArray? games = await service.FetchMatchesWithRetryAsync("p-1", 91, 97);

        await AppLog.Shared.FlushAsync();
        string log = await File.ReadAllTextAsync(AppLog.Shared.CurrentPath);
        Assert.Null(games);
        Assert.Contains("战绩请求失败：区间 91-97", log, StringComparison.Ordinal);
        Assert.Contains("最后 HTTP 500", log, StringComparison.Ordinal);
        Assert.DoesNotContain("p-1", log, StringComparison.Ordinal);
    }
}
