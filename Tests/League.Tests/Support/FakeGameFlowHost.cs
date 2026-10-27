using League.Models;
using League.PrimaryElection;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Tests.Support;

/// <summary>
/// A main window with no window: the config is whatever the test sets, and the UI actions are counted instead of
/// performed. <see cref="Window"/> is not available because nothing here owns a handle.
/// </summary>
public sealed class FakeGameFlowHost : IGameFlowHost
{
    public LeagueConfig? Config { get; set; } = new();

    public int ConfigReads { get; private set; }

    public int PollingRestarts { get; private set; }

    public int LobbyTabShown { get; private set; }

    public bool WindowOpen { get; set; } = true;

    public int DefaultTabRefreshes { get; private set; }

    public JArray? CachedMyTeam { get; set; }

    public JArray? CachedEnemyTeam { get; set; }

    public string? GameMode { get; set; }

    public Control Window => throw new NotSupportedException("The fake host has no window.");

    public LeagueConfig? GetAppConfig()
    {
        ConfigReads++;
        return Config;
    }

    public string GetCurrentPuuid() => "fake-puuid";

    public Task<PreliminaryConfig?> GetPreliminaryConfigAsync() => Task.FromResult<PreliminaryConfig?>(null);

    public void StartLcuConnectPolling() => PollingRestarts++;

    public void ShowTeamsLayout() { }

    public void ResetChampSelectSnapshot() { }

    public void ShowLobbyTab(Action beforeSelect)
    {
        beforeSelect();
        LobbyTabShown++;
    }

    public Task<bool> RefreshDefaultTabAsync()
    {
        if (!WindowOpen)
        {
            return Task.FromResult(false);
        }

        DefaultTabRefreshes++;
        return Task.FromResult(true);
    }
}
