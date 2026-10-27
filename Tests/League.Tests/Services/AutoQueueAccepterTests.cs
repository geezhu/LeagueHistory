using System.Net;
using League.Clients;
using League.Models;
using League.Services;
using League.Tests.Support;

namespace League.Tests.Services;

/// <summary>
/// The ready-check accepter, driven by a host with no window. Neither path reaches the client: a disabled setting
/// stops before it, and a cancelled delay never gets that far. The tests that do reach the client give the accepter
/// a session whose transport is a stub, so they never touch <c>Globals</c>.
/// </summary>
public class AutoQueueAccepterTests
{
    [Fact]
    public async Task TryAcceptAsync_AutoAcceptDisabled_ReadsTheSettingOnceAndStops()
    {
        var host = new FakeGameFlowHost { Config = new LeagueConfig { EnableAutoAcceptQueue = false } };
        using var session = new LcuSession();
        var accepter = new AutoQueueAccepter(host, session);

        await accepter.TryAcceptAsync();

        Assert.Equal(1, host.ConfigReads);
    }

    [Fact]
    public async Task TryAcceptAsync_ResetDuringTheDelay_NeverReadsTheSetting()
    {
        var host = new FakeGameFlowHost { Config = new LeagueConfig { EnableAutoAcceptQueue = true } };
        using var session = new LcuSession();
        var accepter = new AutoQueueAccepter(host, session);

        Task attempt = accepter.TryAcceptAsync(5);
        accepter.Reset();
        await attempt;

        Assert.Equal(0, host.ConfigReads);
    }

    [Fact]
    public async Task TryAcceptAsync_NoReadyCheck_AsksTheGivenSessionForThePhaseOnly()
    {
        var requests = new List<string>();
        using var session = SessionAnswering("None", requests);
        var host = new FakeGameFlowHost { Config = new LeagueConfig { EnableAutoAcceptQueue = true } };
        var accepter = new AutoQueueAccepter(host, session);

        await accepter.TryAcceptAsync();

        Assert.Equal(["GET /lol-gameflow/v1/gameflow-phase"], requests);
    }

    [Fact]
    public async Task TryAcceptAsync_ReadyCheck_PostsTheAcceptThroughTheGivenSession()
    {
        var requests = new List<string>();
        using var session = SessionAnswering("ReadyCheck", requests);
        var host = new FakeGameFlowHost { Config = new LeagueConfig { EnableAutoAcceptQueue = true } };
        var accepter = new AutoQueueAccepter(host, session);

        await accepter.TryAcceptAsync();

        Assert.StartsWith("POST ", requests[1], StringComparison.Ordinal);
    }

    private static LcuSession SessionAnswering(string phase, List<string> requests)
    {
        var http = new HttpClient(new Answering(phase, requests)) { BaseAddress = new Uri("https://stub.test/") };
        return new LcuSession(new LcuClient(http));
    }

    private sealed class Answering(string phase, List<string> requests) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            requests.Add(request.Method + " " + request.RequestUri!.AbsolutePath);
            var body = request.Method == HttpMethod.Get ? $"\"{phase}\"" : "";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }
}
