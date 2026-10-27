using League.PrimaryElection;

namespace League.Services;

/// <summary>
/// 游戏流程逻辑向主窗口要的东西：当前玩家、预选列表，以及重启连接轮询、刷新默认页和切到大厅页这几个动作。
/// 生产实现是 <see cref="FormMain"/>。
/// </summary>
public interface IGameFlowHost : ITeamBoard
{
    /// <summary>结算面板等弹窗以它定位、归属；只作为窗口句柄使用。</summary>
    Control Window { get; }

    string GetCurrentPuuid();

    Task<PreliminaryConfig?> GetPreliminaryConfigAsync();

    void StartLcuConnectPolling();

    /// <summary>在界面线程上执行 <paramref name="beforeSelect"/>，然后切到大厅页。窗口已关闭时什么也不做。</summary>
    void ShowLobbyTab(Action beforeSelect);

    /// <summary>重建默认页（当前玩家的战绩）。窗口已关闭时返回 false，不做任何事。</summary>
    Task<bool> RefreshDefaultTabAsync();
}
