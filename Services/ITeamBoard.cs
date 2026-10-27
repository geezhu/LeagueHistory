using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Services;

/// <summary>
/// 对局玩家面板对流程逻辑暴露的全部内容：最近一次的两队名单、等待提示与队伍布局的切换。
/// 生产实现是 <see cref="FormMain"/>；队伍布局只能在界面线程上调用。
/// </summary>
public interface ITeamBoard
{
    LeagueConfig? GetAppConfig();

    JArray? CachedMyTeam { get; set; }

    JArray? CachedEnemyTeam { get; set; }

    /// <summary>当前对局的队列 ID（字符串）；游戏结束后用它回到同模式大厅，没有对局时为空。</summary>
    string? GameMode { get; set; }

    /// <summary>撤掉等待提示并显示两队卡片布局。</summary>
    void ShowTeamsLayout();

    /// <summary>忘掉上一次选人阶段的快照文本，下一次快照会被当作新的。</summary>
    void ResetChampSelectSnapshot();
}
