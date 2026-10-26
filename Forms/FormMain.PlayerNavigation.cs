using League.Services;
using League.States;
using Newtonsoft.Json.Linq;

namespace League;

public partial class FormMain
{
    private bool _openingPlayerProfile;

    // Shared by history player icons and detail player names.
    public async Task OpenPlayerProfileAsync(string summonerId)
    {
        if (
            IsDisposed
            || Disposing
            || _openingPlayerProfile
            || string.IsNullOrWhiteSpace(summonerId)
            || summonerId == "0"
        )
        {
            return;
        }

        _openingPlayerProfile = true;
        _uiManager!.ShowLoadingIndicator("正在打开玩家主页…");
        try
        {
            JObject? summoner = await Globals.lcuClient.GetGameNameBySummonerId(summonerId);
            if (IsDisposed || Disposing)
            {
                return;
            }
            if (summoner != null && !string.IsNullOrWhiteSpace(summoner["puuid"]?.ToString()))
            {
                RefreshState.ForceMatchRefresh = true;
                var rankedStats = await GetRankedStatsAsync(summoner["puuid"]?.ToString() ?? "");
                if (IsDisposed || Disposing)
                {
                    return;
                }
                string privacyStatus = GetPrivacyStatus(summoner);

                _matchTabContent?.CreateNewTab(
                    summoner["summonerId"]?.ToString() ?? "",
                    summoner["gameName"]?.ToString() ?? "",
                    summoner["tagLine"]?.ToString() ?? "",
                    summoner["puuid"]?.ToString() ?? "",
                    summoner["profileIconId"]?.ToString() ?? "",
                    summoner["summonerLevel"]?.ToString() ?? "",
                    privacyStatus,
                    rankedStats
                );
                txtGameName.Text = "";
                imageTabControl1.SelectedIndex = 0;
                Activate();
            }
            else
            {
                AppLog.Shared.Warn(LogCategory.Ui, "玩家资料为空");
                MessageBox.Show("无法获取该玩家的资料，请确认客户端已连接后重试。");
            }
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Ui, "Player profile navigation", ex);
            if (!IsDisposed && !Disposing)
            {
                MessageBox.Show(this, "查询失败: " + ex.Message);
            }
        }
        finally
        {
            _openingPlayerProfile = false;
            if (!IsDisposed && !Disposing)
            {
                _uiManager!.HideLoadingIndicator();
            }
        }
    }
}
