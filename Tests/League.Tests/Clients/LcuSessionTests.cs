using System.Net;
using League.Clients;

namespace League.Tests.Clients;

/// <summary>The session over a client whose transport is a stub: no client process is found and no request leaves.</summary>
public class LcuSessionTests
{
    [Fact]
    public async Task GetGameflowPhase_ClientAnswersAPhase_ReturnsItWithoutQuotes()
    {
        using var session = SessionAnswering(HttpStatusCode.OK, "\"ChampSelect\"", out _);

        string? phase = await session.GetGameflowPhase();

        Assert.Equal("ChampSelect", phase);
    }

    [Fact]
    public async Task GetGameflowPhase_ClientRefuses_ReturnsNull()
    {
        using var session = SessionAnswering(HttpStatusCode.NotFound, "", out _);

        string? phase = await session.GetGameflowPhase();

        Assert.Null(phase);
    }

    [Fact]
    public async Task AcceptReadyCheckAsync_ClientAccepts_PostsToTheAcceptRouteAndReportsSuccess()
    {
        using var session = SessionAnswering(HttpStatusCode.NoContent, "", out var requests);

        bool accepted = await session.AcceptReadyCheckAsync();

        Assert.True(accepted);
        Assert.Equal(["POST /lol-matchmaking/v1/ready-check/accept"], requests);
    }

    [Fact]
    public async Task AcceptReadyCheckAsync_ClientRefuses_ReportsFailure()
    {
        using var session = SessionAnswering(HttpStatusCode.InternalServerError, "", out _);

        bool accepted = await session.AcceptReadyCheckAsync();

        Assert.False(accepted);
    }

    [Fact]
    public void Client_BuiltOverAStub_IsTheStubsHttpClient()
    {
        var http = new HttpClient(new Answering(HttpStatusCode.OK, "", []))
        {
            BaseAddress = new Uri("https://stub.test/"),
        };
        using var session = new LcuSession(new LcuClient(http));

        Assert.Same(http, session.Client);
    }

    private static LcuSession SessionAnswering(HttpStatusCode status, string body, out List<string> requests)
    {
        requests = [];
        var http = new HttpClient(new Answering(status, body, requests))
        {
            BaseAddress = new Uri("https://stub.test/"),
        };
        return new LcuSession(new LcuClient(http));
    }

    private sealed class Answering(HttpStatusCode status, string body, List<string> requests) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            requests.Add(request.Method + " " + request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
        }
    }
}
