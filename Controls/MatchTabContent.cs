using System.Diagnostics;
using League.Models;
using League.Services;
using League.States;
using static League.FormMain;

namespace League.Controls
{
    public partial class MatchTabContent : UserControl
    {
        private Dictionary<TabPage, MatchTabPageContent> _tabPageContents =
            new Dictionary<TabPage, MatchTabPageContent>();

        public ClosableTabControl MainTabControl => closableTabControl1;

        public MatchTabContent()
        {
            InitializeComponent();
            MainTabControl.ControlRemoved += OnTabPageRemoved;
        }

        private void OnTabPageRemoved(object sender, ControlEventArgs e)
        {
            if (e.Control is TabPage tabPage && _tabPageContents.TryGetValue(tabPage, out var content))
            {
                content.ForceCleanup();
                _tabPageContents.Remove(tabPage);
            }
        }

        #region Tab 判断辅助方法（加强版）

        private bool IsSelfTab(TabPage tab)
        {
            if (tab?.Tag == null)
            {
                return false;
            }

            string? tabPuuid = tab.Tag as string;
            string? currentPuuid = Globals.CurrentPuuid;

            if (string.IsNullOrWhiteSpace(tabPuuid) || string.IsNullOrWhiteSpace(currentPuuid))
            {
                return false;
            }

            return string.Equals(tabPuuid, currentPuuid, StringComparison.OrdinalIgnoreCase);
        }

        #endregion

        /// <summary>
        /// 回到「查看历史」时，给当前显示的玩家补上新对局。
        /// </summary>
        public Task RefreshSelectedNewestAsync()
        {
            if (MainTabControl.SelectedTab is TabPage page && _tabPageContents.TryGetValue(page, out var content))
            {
                return content.RefreshNewestAsync();
            }
            return Task.CompletedTask;
        }

        /// <summary>
        /// 正常关闭单个 Tab（保护自己）
        /// </summary>
        public void CloseTab(TabPage tab)
        {
            if (IsSelfTab(tab))
            {
                MessageBox.Show("此选项卡为自己数据，不能关闭", "提示", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
                return;
            }

            PerformCloseTab(tab);
        }

        /// <summary>
        /// 强制关闭（窗体关闭时使用）
        /// </summary>
        private void CloseTabForce(TabPage tab)
        {
            PerformCloseTab(tab, force: true);
        }

        private void PerformCloseTab(TabPage tab, bool force = false)
        {
            if (tab == null)
            {
                return;
            }

            string? puuid = tab.Tag as string;
            Debug.WriteLine($"[CloseTab] 执行关闭 -> Tab: {tab.Text} | PUUID: {puuid} | Force: {force}");

            // 清理内容控件
            if (_tabPageContents.TryGetValue(tab, out var content))
            {
                content.ForceCleanup();
                _tabPageContents.Remove(tab);
            }

            // 清理子控件
            foreach (Control c in tab.Controls)
            {
                if (c is IDisposable d)
                {
                    d.Dispose();
                }
            }

            tab.Controls.Clear();

            // 移除并释放
            MainTabControl.TabPages.Remove(tab);
            tab.Dispose();
        }

        /// <summary>
        /// 关闭除指定标签页和自己之外的全部他人标签页
        /// </summary>
        public void CloseOtherTabs(TabPage keep)
        {
            var tabsToClose = MainTabControl
                .TabPages.Cast<TabPage>()
                .Where(t => !ReferenceEquals(t, keep) && !IsSelfTab(t))
                .ToList();
            foreach (var tab in tabsToClose)
            {
                PerformCloseTab(tab);
            }
        }

        /// <summary>
        /// 关闭指定标签页右侧的全部他人标签页
        /// </summary>
        public void CloseTabsToRight(TabPage anchor)
        {
            int index = MainTabControl.TabPages.IndexOf(anchor);
            if (index < 0)
            {
                return;
            }

            var tabsToClose = MainTabControl
                .TabPages.Cast<TabPage>()
                .Skip(index + 1)
                .Where(t => !IsSelfTab(t))
                .ToList();
            foreach (var tab in tabsToClose)
            {
                PerformCloseTab(tab);
            }
        }

        /// <summary>
        /// 一键关闭全部他人标签页（保留自己的主页）
        /// </summary>
        public void CloseAllOtherPlayers()
        {
            var tabsToClose = MainTabControl.TabPages.Cast<TabPage>().Where(t => !IsSelfTab(t)).ToList();
            foreach (var tab in tabsToClose)
            {
                PerformCloseTab(tab);
            }
        }

        /// <summary>
        /// 清理所有 Tab
        /// </summary>
        public void CleanupAllTabs(bool isFormClosing = false)
        {
            Debug.WriteLine(
                $"[CleanupAllTabs] 调用 | 当前Tab数: {MainTabControl.TabPages.Count} | FormClosing={isFormClosing}"
            );

            if (isFormClosing)
            {
                var tabs = MainTabControl.TabPages.Cast<TabPage>().ToList();
                foreach (var tab in tabs)
                {
                    CloseTabForce(tab); // 强制关闭所有，包括自己
                }
                _tabPageContents.Clear();
                Debug.WriteLine("[CleanupAllTabs] 窗体关闭清理完成");
                return;
            }

            // 普通模式：保留自己（不清空 _tabPageContents，保留自己页的映射）
            if (MainTabControl.TabPages.Count == 1 && IsSelfTab(MainTabControl.TabPages[0]))
            {
                Debug.WriteLine("只剩自己 Tab，跳过 CleanupAllTabs");
                return;
            }

            CloseAllOtherPlayers();
        }

        /// <summary>
        /// 创建新 Tab
        /// </summary>
        public void CreateNewTab(
            string summonerId,
            string gameName,
            string tagLine,
            string puuid,
            string profileIconId,
            string summonerLevel,
            string privacy,
            Dictionary<string, RankedStats> rankedStats
        )
        {
            if (string.IsNullOrWhiteSpace(puuid))
            {
                Debug.WriteLine("[CreateNewTab] PUUID为空，拒绝创建");
                return;
            }

            if (TrySelectExistingTab(puuid) || !MakeRoomForNewTab())
            {
                return;
            }

            string fullName = $"{gameName}#{tagLine}";
            var newTab = new TabPage(fullName) { Tag = puuid };
            var tabContent = CreateTabContent(summonerId, gameName, tagLine);
            _ = tabContent.InitiaRank(
                fullName,
                profileIconId,
                summonerLevel,
                privacy,
                rankedStats,
                string.Equals(puuid, Globals.CurrentPuuid, StringComparison.OrdinalIgnoreCase)
            );

            // 异步加载数据
            Task.Run(async () =>
            {
                try
                {
                    await tabContent.SafeInitializeAsync(puuid, summonerId);
                }
                catch (Exception ex)
                {
                    AppLog.Shared.Warn(LogCategory.Ui, "Tab加载失败", ex);
                }
            });

            newTab.Controls.Add(tabContent);
            MainTabControl.TabPages.Add(newTab);
            MainTabControl.SelectedTab = newTab;

            _tabPageContents[newTab] = tabContent;

            Debug.WriteLine($"[CreateNewTab] 成功创建: {fullName} | PUUID: {puuid}");
        }

        /// <summary>
        /// 该玩家已有 Tab 时切换过去；是自己的 Tab 且要求强制刷新时，延迟刷新一次战绩。
        /// </summary>
        private bool TrySelectExistingTab(string puuid)
        {
            foreach (TabPage page in MainTabControl.TabPages)
            {
                if (!string.Equals(page.Tag as string, puuid, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                MainTabControl.SelectedTab = page;
                Debug.WriteLine($"[Tab 已存在] 切换到: {puuid}");

                bool isCurrentPlayer = string.Equals(puuid, Globals.CurrentPuuid, StringComparison.OrdinalIgnoreCase);
                if (
                    _tabPageContents.TryGetValue(page, out var existingContent)
                    && RefreshState.ForceMatchRefresh
                    && isCurrentPlayer
                )
                {
                    ScheduleForcedRefresh(existingContent, puuid);
                }
                return true;
            }
            return false;
        }

        private static void ScheduleForcedRefresh(MatchTabPageContent existingContent, string puuid)
        {
            AppLog.Shared.State(LogCategory.Data, "match-refresh-schedule", "已安排当前玩家战绩刷新");

            existingContent.SetNeedsRefresh(true); // 确保 MatchTabPageContent 有这个方法

            // 延迟执行刷新
            Task.Delay(800)
                .ContinueWith(
                    async _ =>
                    {
                        try
                        {
                            if (existingContent.NeedsRefresh)
                            {
                                await existingContent.ForceRefreshData(puuid);
                                existingContent.SetNeedsRefresh(false);
                                RefreshState.ForceMatchRefresh = false; // 刷新完重置
                                AppLog.Shared.ResetStates("match-refresh-schedule");
                            }
                            else
                            {
                                AppLog.Shared.State(
                                    LogCategory.Data,
                                    "match-refresh-schedule",
                                    "延迟刷新时已不需要，跳过"
                                );
                            }
                        }
                        catch (Exception ex)
                        {
                            AppLog.Shared.Warn(LogCategory.Ui, "[强制刷新异常]", ex);
                        }
                    },
                    TaskScheduler.FromCurrentSynchronizationContext()
                );
        }

        /// <summary>
        /// Tab 达到上限时关闭最早的非自己 Tab；只剩自己的 Tab 时提示并放弃创建。
        /// </summary>
        private bool MakeRoomForNewTab()
        {
            const int MAX_TABS = 20;
            if (MainTabControl.TabPages.Count < MAX_TABS)
            {
                return true;
            }

            var oldestNonSelf = MainTabControl.TabPages.Cast<TabPage>().FirstOrDefault(t => !IsSelfTab(t));
            if (oldestNonSelf == null)
            {
                MessageBox.Show($"已达到最大Tab数量({MAX_TABS})", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            CloseTab(oldestNonSelf);
            return true;
        }

        private MatchTabPageContent CreateTabContent(string summonerId, string gameName, string tagLine)
        {
            var tabContent = new MatchTabPageContent();
            tabContent.LoadDataRequested += async (p, beg, end, q) =>
                await ((FormMain)this.ParentForm).LoadFullMatchDataAsync(p, beg, end, q);

            tabContent.RefreshDataRequested += async (p, beg, end, q) =>
                await ((FormMain)this.ParentForm).LoadFullMatchDataAsync(p, beg, end, q, forceRefresh: true);

            tabContent.ParsePanelRequested += async (match, puuidParam, index) =>
                await ((FormMain)this.ParentForm).ParseGameToPanelAsync(match, summonerId, gameName, tagLine, index);
            return tabContent;
        }
    }
}
