using League.Extensions;
using League.Services;
using League.UIState;

namespace League;

// 游戏流程逻辑（GameFlowWatcher 及其协作者）只通过这两个接口使用主窗口。
public partial class FormMain : IGameFlowHost
{
    Control IGameFlowHost.Window => this;

    Newtonsoft.Json.Linq.JArray? ITeamBoard.CachedMyTeam
    {
        get => _cachedMyTeam;
        set => _cachedMyTeam = value;
    }

    Newtonsoft.Json.Linq.JArray? ITeamBoard.CachedEnemyTeam
    {
        get => _cachedEnemyTeam;
        set => _cachedEnemyTeam = value;
    }

    void ITeamBoard.ShowTeamsLayout()
    {
        _waitingPanel?.Dispose();
        _waitingPanel = null;
        League.Controls.PlayerTeamsLayout.Show(tableLayoutPanel1, penalGameMatchData);
    }

    void ITeamBoard.ResetChampSelectSnapshot() => lastChampSelectSnapshotString = "";

    void IGameFlowHost.ShowLobbyTab(Action beforeSelect) =>
        FormUiStateManager.SafeInvoke(
            imageTabControl1,
            () =>
            {
                beforeSelect();
                imageTabControl1.SelectedIndex = 1;
            }
        );

    async Task<bool> IGameFlowHost.RefreshDefaultTabAsync()
    {
        if (IsDisposed || Disposing || !IsHandleCreated)
        {
            return false;
        }

        await this.InvokeIfRequiredAsync(async () => await InitializeDefaultTab());
        return true;
    }
}
