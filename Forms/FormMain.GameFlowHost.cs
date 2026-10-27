using League.Extensions;
using League.Services;
using League.UIState;

namespace League;

// 游戏流程逻辑（GameFlowWatcher 及其协作者）和聊天发送（GameChatSender）只通过这几个接口使用主窗口。
public partial class FormMain : IGameFlowHost, IChatSendHost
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

    string? ITeamBoard.GameMode
    {
        get => Globals.CurrGameMod;
        set => Globals.CurrGameMod = value;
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

    bool IChatSendHost.IsClosing => IsDisposed;

    IReadOnlyDictionary<long, League.Models.PlayerMatchInfo> IChatSendHost.CachedPlayerInfos =>
        _playerCardManager?.GetAllCachedPlayerInfos() ?? new Dictionary<long, League.Models.PlayerMatchInfo>();

    async Task<(bool isCustomMode, string content)> IChatSendHost.ReadSendSettingsAsync()
    {
        bool isCustomMode = false;
        string content = "";
        await this.InvokeIfRequiredAsync(() =>
        {
            isCustomMode = GetSendMode();
            content = GetCustomSendContent();
            return Task.CompletedTask;
        });
        return (isCustomMode, content);
    }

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
