using League.Models;
using League.Services;
using League.Tests.Support;

namespace League.Tests.Services;

/// <summary>
/// The ready-check accepter, driven by a host with no window. Neither path reaches the client: a disabled setting
/// stops before it, and a cancelled delay never gets that far.
/// </summary>
public class AutoQueueAccepterTests
{
    [Fact]
    public async Task TryAcceptAsync_AutoAcceptDisabled_ReadsTheSettingOnceAndStops()
    {
        var host = new FakeGameFlowHost { Config = new LeagueConfig { EnableAutoAcceptQueue = false } };
        var accepter = new AutoQueueAccepter(host);

        await accepter.TryAcceptAsync();

        Assert.Equal(1, host.ConfigReads);
    }

    [Fact]
    public async Task TryAcceptAsync_ResetDuringTheDelay_NeverReadsTheSetting()
    {
        var host = new FakeGameFlowHost { Config = new LeagueConfig { EnableAutoAcceptQueue = true } };
        var accepter = new AutoQueueAccepter(host);

        Task attempt = accepter.TryAcceptAsync(5);
        accepter.Reset();
        await attempt;

        Assert.Equal(0, host.ConfigReads);
    }
}
