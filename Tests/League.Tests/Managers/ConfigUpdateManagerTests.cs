using System.Net;
using System.Text;
using League.Managers;

namespace League.Tests.Managers;

public class ConfigUpdateManagerTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("invalid-source")]
    public async Task CheckForUpdates_EmptyOrInvalidSource_MakesNoHttpRequest(string? source)
    {
        var handler = new RecordingHandler("""{"tag_name":"v0.0.0"}""");
        using var client = new HttpClient(handler);
        var manager = new ConfigUpdateManager(null!, null!, null!, client);

        await manager.CheckForUpdates(source);

        Assert.Empty(handler.RequestedUris);
    }

    [Fact]
    public async Task CheckForUpdates_ConfiguredSource_RequestsResolvedLatestReleaseUrl()
    {
        // Returning tag 0.0.0 ensures remote <= local so no modal dialog is shown.
        var handler = new RecordingHandler("""{"tag_name":"v0.0.0"}""");
        using var client = new HttpClient(handler);
        var manager = new ConfigUpdateManager(null!, null!, null!, client);

        await manager.CheckForUpdates("geezhu/LeagueHistory");

        Uri requested = Assert.Single(handler.RequestedUris);
        Assert.Equal("https://api.github.com/repos/geezhu/LeagueHistory/releases/latest", requested.AbsoluteUri);
    }

    private sealed class RecordingHandler(string body) : HttpMessageHandler
    {
        public List<Uri> RequestedUris { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            RequestedUris.Add(request.RequestUri!);
            return Task.FromResult(
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body, Encoding.UTF8, "application/json"),
                }
            );
        }
    }
}
