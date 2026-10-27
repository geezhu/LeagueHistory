using System.Net;
using League.Clients;
using League.Services;

namespace League.Tests.Services;

/// <summary>Where the end-of-game actions send the player back to, over a client whose transport is a stub.</summary>
public class EndGameActionsTests
{
    [Fact]
    public async Task ReturnToSpecificLobbyAsync_GameModeIsAQueueId_PostsThatLobby()
    {
        var requests = new List<string>();
        using var session = SessionRecording(requests);
        var actions = new EndGameActions(session, () => "450");

        await actions.ReturnToSpecificLobbyAsync();

        Assert.Equal(["POST /lol-lobby/v2/lobby"], requests);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("not-a-queue")]
    public async Task ReturnToSpecificLobbyAsync_NoUsableGameMode_AsksForTheGenericLobby(string? gameMode)
    {
        var requests = new List<string>();
        using var session = SessionRecording(requests);
        var actions = new EndGameActions(session, () => gameMode);

        await actions.ReturnToSpecificLobbyAsync();

        Assert.Equal(["POST /lol-gameflow/v1/session/request-lobby"], requests);
    }

    private static LcuSession SessionRecording(List<string> requests)
    {
        var http = new HttpClient(new Recording(requests)) { BaseAddress = new Uri("https://stub.test/") };
        return new LcuSession(new LcuClient(http));
    }

    private sealed class Recording(List<string> requests) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            requests.Add(request.Method + " " + request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        }
    }
}
