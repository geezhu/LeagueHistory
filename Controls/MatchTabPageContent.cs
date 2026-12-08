using System.ComponentModel;
using System.Diagnostics;
using League.Caching;
using League.Models;
using League.Services;
using League.States;
using Newtonsoft.Json.Linq;

namespace League.Controls
{
    public partial class MatchTabPageContent : UserControl, IDisposable
    {
        // 分页状态
        private int _currentPage = 1;
        private int _pageSize = 8;
        private string _selectedQueueId = "";
        private string _puuid;

        // 数据加载事件
        public event Func<string, int, int, string, Task<JArray>> LoadDataRequested;

        // 同 LoadDataRequested，但先用服务器最新一段对齐缓存头部。
        public event Func<string, int, int, string, Task<JArray>> RefreshDataRequested;
        public event Func<JObject, string, int, Task<Panel>> ParsePanelRequested;

        private SemaphoreSlim _loadSemaphore = new SemaphoreSlim(1, 1);
        private SemaphoreSlim _updateLock = new SemaphoreSlim(1, 1);
        private CancellationTokenSource _updateCts;

        // 列表最上面那场的对局 ID，用来判断回到战绩页时有没有新对局。
        private string _shownNewestId;

        // 保存当前JArray引用，用于释放
        private JArray _currentMatches;

        // 1. 添加一个字段，保存当前正在解析的任务（可选但推荐）
        private Task _currentParsingTask; // 新增这行

        // 新增字段：跟踪已加载的图片资源
        private List<Image> _loadedImages = new List<Image>();

        // 新增字段：用于深度清理
        private List<WeakReference> _allParsedPanels = new List<WeakReference>();
        private Dictionary<string, object> _parsedDataCache = new Dictionary<string, object>();

        private bool _needsRefresh = false;
        private DateTime _lastRefreshTime = DateTime.MinValue;
        private readonly TimeSpan _minimumRefreshInterval = TimeSpan.FromSeconds(2); // 最小刷新间隔
        private bool _isRefreshing = false; // 添加标志防止递归
        private string _summonerId; //保存该 Tab 的 summonerId

        // 添加属性和方法
        public bool NeedsRefresh => _needsRefresh;

        public MatchTabPageContent()
        {
            InitializeComponent();

            // 确保在构造函数中设置正确的属性
            this.AutoScaleMode = AutoScaleMode.None;
            this.Dock = DockStyle.Fill;

            // 对 flowLayoutPanelRight 的设置
            flowLayoutPanelRight.Anchor =
                AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
            flowLayoutPanelRight.AutoScroll = true;
            flowLayoutPanelRight.AutoSize = false; // 重要：关闭自动大小

            //初始化数据绑定
            InitComboBoxes();
            WireEvents();
            ConfigureHistoryLayout();
        }

        public void SetNeedsRefresh(bool needsRefresh)
        {
            _needsRefresh = needsRefresh;
        }

        // 新增 ForceCleanup 方法
        public void ForceCleanup()
        {
            // 停止所有异步操作。不在 UI 线程等待解析任务：它要回到 UI 线程创建面板，等待只会卡住界面；
            // 被取消的更新会自己释放晚到的面板。
            _updateCts?.Cancel();

            // 清理图片资源
            DisposeAllImages();

            // 清理 JSON 数据
            if (_currentMatches != null)
            {
                try
                {
                    _currentMatches.RemoveAll();
                }
                catch { }
                _currentMatches = null;
            }

            // 调用原有的 Cleanup
            Cleanup();
        }

        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Cleanup();
            _loadSemaphore?.Dispose();
            _updateLock?.Dispose();
            _updateCts?.Dispose();
            foreach (Control control in flowLayoutPanelRight.Controls)
            {
                if (control is IDisposable disposable)
                {
                    disposable.Dispose();
                }
            }
            flowLayoutPanelRight.Dispose();
            GC.SuppressFinalize(this);
        }

        // 初始化筛选器
        private void InitComboBoxes()
        {
            comboPage.Items.AddRange(new object[] { AutoPageSize, 7, 8, 10, 20, 30, 50 });
            comboPage.SelectedItem = AutoPageSize; // 默认按右栏高度决定每页场数
            _pageSize = DefaultPageSize;

            comboFilter.DisplayMember = "Text";
            comboFilter.ValueMember = "Value";
            comboFilter.Items.AddRange(
                new[]
                {
                    new QueueFilterItem { Text = "全部", Value = "" },
                    new QueueFilterItem { Text = "单双排位", Value = "q_420" },
                    new QueueFilterItem { Text = "灵活排位", Value = "q_440" },
                    new QueueFilterItem { Text = "匹配模式", Value = "q_430" },
                    new QueueFilterItem { Text = "极地大乱斗", Value = "q_450" },
                    new QueueFilterItem { Text = "海克斯大乱斗", Value = "q_2400" },
                    new QueueFilterItem { Text = "斗魂竞技场", Value = "q_1700" },
                }
            );
            comboFilter.SelectedIndex = 0;
        }

        /// <summary>
        /// 当前筛选模式下拉框的显示名（如：单双排位、匹配模式）
        /// </summary>
        private string GetSelectedFilterText()
        {
            if (comboFilter.SelectedItem is QueueFilterItem item && !string.IsNullOrEmpty(item.Text))
            {
                return item.Text;
            }

            // 兜底：按 Value 映射
            return _selectedQueueId switch
            {
                "q_420" => "单双排位",
                "q_440" => "灵活排位",
                "q_430" => "匹配模式",
                "q_450" => "极地大乱斗",
                "q_2400" => "海克斯大乱斗",
                "q_1700" => "斗魂竞技场",
                _ => "全部",
            };
        }

        //下拉框事件绑定
        private void WireEvents()
        {
            btnPrev.Click += async (s, e) => await OnPrevPage();
            btnNext.Click += async (s, e) => await OnNextPage();

            // 将事件处理程序保存到成员变量
            asyncComboPageChangedHandler = async (s, e) => await OnPageSizeChanged();
            comboPage.SelectedIndexChanged += asyncComboPageChangedHandler;

            comboFilter.SelectedIndexChanged += async (s, e) => await OnFilterChanged();
        }

        public void Initialize(string puuid)
        {
            if (string.IsNullOrEmpty(puuid))
            {
                throw new ArgumentException("PUUID不能为空");
            }

            _puuid = puuid;
            SyncSelfFilterVisibility();
            _ = LoadDataAsync(); // 异步初始化加载
        }

        private async Task LoadDataAsync(bool resetPage = true)
        {
            if (resetPage)
            {
                _currentPage = 1;
                if (IsAutoPageSize)
                {
                    _pageSize = FittingPageSize();
                }
            }

            await UpdateMatchesDisplay();
        }

        private async Task<bool> TryAcquireAsync(SemaphoreSlim semaphore, int millisecondsTimeout = Timeout.Infinite)
        {
            if (_disposed || IsDisposed || Disposing)
            {
                return false;
            }

            try
            {
                return await semaphore.WaitAsync(millisecondsTimeout, CancellationToken.None);
            }
            catch (ObjectDisposedException)
            {
                // The tab closed while waiting for an in-flight load to finish.
                return false;
            }
        }

        private static void SafeRelease(SemaphoreSlim semaphore)
        {
            try
            {
                semaphore.Release();
            }
            catch (ObjectDisposedException)
            {
                // The tab was disposed while the async load held the semaphore.
            }
        }

        private async Task UpdateMatchesDisplay()
        {
            // _updateCts 只代表当前这一次列表更新，不是页面生命周期；排队等上一页加载结束不能被它取消。
            if (!await TryAcquireAsync(_loadSemaphore))
            {
                return;
            }
            Debug.WriteLine($"[{DateTime.Now:HH:mm:ss}] 开始加载数据 - PUUID: {_puuid}");

            try
            {
                if (this.LoadDataRequested == null || this.ParsePanelRequested == null)
                {
                    AppLog.Shared.Error(LogCategory.Ui, "战绩页数据加载事件未绑定");
                    ShowErrorMessage("系统错误：功能未初始化");
                    return;
                }

                SetLoadingState(isLoading: true);

                var (startIndex, count) = HistoryPaging.Window(_currentPage, _pageSize);
                if (count <= 0)
                {
                    ShowEmptyMessage("已到达API接口查询上限（最多200场），没有更多比赛记录了");
                    DisableNextPage();
                    return;
                }

                // 仅作上限参考，真正是否有下一页看本页返回数量
                TotalPages = HistoryPaging.MaxPages(_pageSize);

                JArray matches = await LoadCurrentPageAsync(startIndex, count);
                Debug.WriteLine(
                    $"收到 {(matches == null ? "null(服务器异常)" : matches.Count.ToString())} 条数据，请求参数: startIndex={startIndex}, count={count}"
                );
                SafeInvoke(() => _pageNumber.Text = _currentPage.ToString());

                if (matches == null)
                {
                    ShowServerUnavailable();
                    return;
                }

                AppLog.Shared.State(LogCategory.Data, "match-page", "战绩页加载正常");

                if (matches.Count == 0)
                {
                    ShowNoMatches();
                    DisableNextPage();
                    return;
                }

                await UpdateMatchList(matches);

                // ★ 关键：本页数据 < 请求数量 → 已是最后一页；胜负筛选的页数由分页器根据已检查记录决定
                bool hasMore = HistoryPaging.HasNext(
                    IsFilteredMode,
                    _currentPage,
                    TotalPages,
                    startIndex,
                    count,
                    matches.Count
                );

                SafeSetEnabled(btnPrev, _currentPage > 1);
                SafeSetEnabled(btnNext, hasMore);
            }
            catch (Exception ex)
            {
                ShowLoadFailure(ex);
            }
            finally
            {
                if (!_disposed && !IsDisposed)
                {
                    SetLoadingState(isLoading: false);
                }

                // 注意：SetLoadingState(false) 可能会把按钮重新 Enable，
                // 所以如果上面已经设过 Prev/Next，需要在 finally 里不要覆盖。
                // 若你的 SetLoadingState 会强制 Enabled=true，见下面「修改 3」
                SafeRelease(_loadSemaphore);
            }
        }

        /// <summary>
        /// 胜负筛选由分页器跨页查找；普通翻页直接请求这一页，返回不足一页时这就是最后一页。null 表示服务器异常。
        /// </summary>
        private async Task<JArray> LoadCurrentPageAsync(int startIndex, int count)
        {
            if (IsFilteredMode)
            {
                return await LoadOutcomePage();
            }

            var matches = await this.LoadDataRequested(_puuid, startIndex, count, _selectedQueueId);
            if (matches != null && matches.Count < count)
            {
                TotalPages = _currentPage;
            }

            SafeInvoke(() => _filterScope.Text = $"第 {_currentPage} 页 · 按时间从新到旧");
            return matches;
        }

        private void ShowNoMatches()
        {
            if (_currentPage > 1)
            {
                // 翻到没有数据的页
                ShowEmptyMessage("没有更多比赛记录了");
                return;
            }

            // 第一页就没有；「全部」时不写【全部】，文案更自然
            string modeName = GetSelectedFilterText();
            string msg =
                modeName == "全部"
                    ? "没有匹配的比赛记录或玩家长时间未登录，所以暂时查不到..."
                    : $"没有匹配的【{modeName}】比赛记录或玩家长时间未登录，所以暂时查不到...";

            ShowEmptyMessage(msg);
        }

        // 失败、空页或到达上限时：仍可回到上一页，不能再往后翻。
        private void DisableNextPage()
        {
            SafeSetEnabled(btnPrev, _currentPage > 1);
            SafeSetEnabled(btnNext, false);
        }

        // 战绩服务器返回失败（不是「没有战绩」）。
        private void ShowServerUnavailable()
        {
            AppLog.Shared.State(LogCategory.Data, "match-page", "战绩服务器不可用");
            ShowErrorMessage(
                "战绩服务器异常\n"
                    + "客户端头像处对局记录查不到，那么这里也查不到，表示正在维护中（一般3-5小时会恢复）..."
            );
            DisableNextPage();
        }

        private void ShowLoadFailure(Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Data, $"战绩页加载失败（第 {_currentPage} 页）", ex);
            ShowErrorMessage(
                "加载失败：战绩服务器异常\n"
                    + "客户端头像处对局记录查不到，那么这里也查不到\n\n"
                    + $"详情：{ex.Message}"
            );
            DisableNextPage();
        }

        /// <summary>
        /// 回到战绩页时补上新对局：只在第一页、没有胜负筛选、没有别的加载时请求最新一页；最上面那场变了才重画。
        /// </summary>
        public async Task RefreshNewestAsync()
        {
            if (
                _currentPage != 1
                || IsFilteredMode
                || _isRefreshing
                || RefreshDataRequested == null
                || string.IsNullOrEmpty(_puuid)
                || DateTime.Now - _lastRefreshTime < _minimumRefreshInterval
            )
            {
                return;
            }
            // 正在加载的那一页本身就是最新的，不插队。
            if (!await TryAcquireAsync(_loadSemaphore, 0))
            {
                return;
            }

            try
            {
                _lastRefreshTime = DateTime.Now;
                JArray matches = await RefreshDataRequested(_puuid, 0, _pageSize, _selectedQueueId);
                if (matches == null)
                {
                    AppLog.Shared.State(LogCategory.Data, "match-newest", "回到战绩页补新对局失败：服务器无响应");
                    return;
                }

                AppLog.Shared.State(LogCategory.Data, "match-newest", "正常");
                if (matches.Count == 0 || MatchCache.GameId(matches[0]) == _shownNewestId)
                {
                    return;
                }

                AppLog.Shared.Info(LogCategory.Data, $"回到战绩页补到新对局，本页返回 {matches.Count} 场");
                await UpdateMatchList(matches);
                SafeSetEnabled(btnNext, matches.Count >= _pageSize);
            }
            catch (Exception ex)
            {
                // 后台补新对局，失败时保留当前列表，下次回到战绩页再试。
                AppLog.Shared.Warn(LogCategory.Data, "回到战绩页刷新新对局失败", ex);
            }
            finally
            {
                SafeRelease(_loadSemaphore);
            }
        }

        private async Task UpdateMatchList(JArray matches)
        {
            _shownNewestId = matches.Count > 0 ? MatchCache.GameId(matches[0]) : null;
            // 等的是上一次列表更新退出，新的取消源要在拿到锁之后才创建，所以这里不能用旧的取消源。
            if (!await TryAcquireAsync(_updateLock))
            {
                return;
            }
            try
            {
                if (_updateCts != null)
                {
                    await _updateCts.CancelAsync();
                }

                _updateCts = new CancellationTokenSource();
                CancellationToken token = _updateCts.Token;
                if (flowLayoutPanelRight.InvokeRequired)
                {
                    await flowLayoutPanelRight.Invoke(
                        (Func<Task>)
                            async delegate
                            {
                                if (!token.IsCancellationRequested)
                                {
                                    await UpdateMatchListInternal(matches, token);
                                }
                            }
                    );
                }
                else if (!token.IsCancellationRequested)
                {
                    await UpdateMatchListInternal(matches, token);
                }
            }
            finally
            {
                SafeRelease(_updateLock);
            }
        }

        // 修改 UpdateMatchListInternal 方法，跟踪解析的面板
        private async Task UpdateMatchListInternal(JArray matches, CancellationToken token)
        {
            // Keep the current detail alive while the next page is being parsed.
            var oldPanels = _allParsedPanels.ToArray();
            var panels = await Task.Run(() => ParsePanelsAsync(matches, token), token);

            // 清理时不再等待解析，取消后晚到的面板由这里释放，不再加入已清理的列表
            if (token.IsCancellationRequested)
            {
                foreach (var panel in panels)
                {
                    panel.Dispose();
                }

                return;
            }

            SafeInvoke(flowLayoutPanelRight, () => ReplacePanels(panels, oldPanels));
        }

        // 并行请求解析，按比赛顺序收集面板；取消后停止收集。
        private async Task<List<Panel>> ParsePanelsAsync(JArray matches, CancellationToken token)
        {
            var panelList = new List<Panel>();
            var pageGames = matches.OfType<JObject>().ToList();
            var partyPool = MatchCache.SnapshotPlayerMatches(_puuid);
            partyPool.AddRange(pageGames);
            var partyEstimates = MatchPartyEstimate.EstimateAll(_puuid, partyPool);

            int num = 1;
            var tasks = pageGames.Select(match => ParsePanelRequested?.Invoke(match, _puuid, num++)).ToList();

            _currentParsingTask = Task.WhenAll(tasks);

            for (int i = 0; i < tasks.Count; i++)
            {
                if (token.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    var panel = await tasks[i].ConfigureAwait(false);
                    if (panel != null)
                    {
                        if (
                            panel is MatchListPanel matchPanel
                            && partyEstimates.TryGetValue(MatchCache.GameId(pageGames[i]), out var estimate)
                        )
                        {
                            matchPanel.PartyEstimate = estimate;
                        }

                        panelList.Add(panel);
                        _allParsedPanels.Add(new WeakReference(panel)); // 🔥 跟踪
                    }
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }

            _currentParsingTask = null;
            return panelList;
        }

        /// <summary>
        /// 在 UI 线程换上新一页：释放旧面板；如果正在看详情，改为打开新一页的第一场。
        /// </summary>
        private void ReplacePanels(List<Panel> panels, WeakReference[] oldPanels)
        {
            bool reopenDetail = _detailView != null;
            if (reopenDetail)
            {
                _selectedCard = null;
            }
            flowLayoutPanelRight.SuspendLayout();
            try
            {
                // 先清理旧的
                foreach (Control control in flowLayoutPanelRight.Controls.Cast<Control>().ToArray())
                {
                    if (control is IDisposable disposable)
                    {
                        disposable.Dispose();
                    }
                }
                flowLayoutPanelRight.Controls.Clear();

                // 添加新的
                flowLayoutPanelRight.Controls.AddRange(panels.ToArray());
                foreach (var reference in oldPanels)
                {
                    if (reference.Target is Control old && !old.IsDisposed)
                    {
                        old.Dispose();
                    }

                    _allParsedPanels.Remove(reference);
                }
                if (reopenDetail)
                {
                    var first = panels.OfType<MatchListPanel>().FirstOrDefault();
                    if (first?.MatchInfo != null)
                    {
                        OpenInlineMatch(first.MatchInfo);
                    }
                    else
                    {
                        ReturnToProfile();
                    }
                }
            }
            finally
            {
                flowLayoutPanelRight.ResumeLayout(true);
            }
        }

        public async Task SafeInitializeAsync(string puuid, string? summonerId = null)
        {
            if (string.IsNullOrEmpty(puuid))
            {
                return;
            }

            _puuid = puuid;
            if (!string.IsNullOrEmpty(summonerId))
            {
                _summonerId = summonerId;
            }

            // 等控件加载完的固定延迟，与列表更新的取消源无关。
            await Task.Delay(200, CancellationToken.None);

            SafeInvoke(() =>
            {
                SyncSelfFilterVisibility();
                _masteryView.LoadPlayer(puuid);
                _profileBackground.LoadPlayer(puuid);
                _recentActivity.LoadPlayer(puuid);
            });

            await LoadDataAsync();
        }

        public async Task InitiaRank(
            string fullName,
            string profileIconId,
            string summonerLevel,
            string privacy,
            Dictionary<string, RankedStats> rankedStats,
            bool isOwnProfile = false
        )
        {
            // 检查是否在UI线程
            if (this.InvokeRequired)
            {
                // 使用异步方式，避免死锁
                await this.Invoke(
                    (Func<Task>)(
                        () => InitiaRank(fullName, profileIconId, summonerLevel, privacy, rankedStats, isOwnProfile)
                    )
                );
                return;
            }

            try
            {
                linkGameName.Tag = fullName;
                League.UIHelpers.PlayerNamePresentation.Apply(
                    linkGameName,
                    fullName,
                    privacy == "隐藏" ? false
                        : privacy == "公开" ? true
                        : null
                );
                lblLevel.Text = $"等级：【{summonerLevel}】";
                picChampionId.Level = summonerLevel;
                lblPrivacy.Text = $"隐私：【{privacy}】";

                // 只在头像ID不同时才更新图片
                rankedStats ??= new Dictionary<string, RankedStats>();

                // 访问单双排数据（安全访问）
                if (rankedStats.TryGetValue("单双排", out var soloStats))
                {
                    lblSoloTier.Text = soloStats.FormattedTier;
                    lblSoloGames.Text = soloStats.TotalGamesDisplay;
                    lblSoloWins.Text = soloStats.WinsDisplay;
                    SetRankHistory("SoloRankHistory", soloStats);
                    lblSoloLosses.Text = soloStats.LossesDisplay;
                    lblSoloWinRate.Text = soloStats.WinRateDisplay;
                    lblSoloLeaguePoints.Text = $"{soloStats.LeaguePoints}点";
                }

                // 访问灵活组排数据
                if (rankedStats.TryGetValue("灵活组排", out var flexStats))
                {
                    lblFlexTier.Text = flexStats.FormattedTier;
                    lblFlexGames.Text = flexStats.TotalGamesDisplay;
                    lblFlexWins.Text = flexStats.WinsDisplay;
                    SetRankHistory("FlexRankHistory", flexStats);
                    lblFlexLosses.Text = flexStats.LossesDisplay;
                    lblFlexWinRate.Text = flexStats.WinRateDisplay;
                    lblFlexLeaguePoints.Text = $"{flexStats.LeaguePoints}点";
                }
                // Other-player ranked responses can contain placeholder loss counts.
                if (!isOwnProfile)
                {
                    lblSoloGames.Text = lblSoloLosses.Text = lblSoloWinRate.Text = "—";
                    lblFlexGames.Text = lblFlexLosses.Text = lblFlexWinRate.Text = "—";
                }
                if (int.TryParse(profileIconId, out int iconId))
                {
                    // 获取当前头像ID（如果有的话）
                    int currentIconId = GetCurrentProfileIconId();

                    // 只有当头像ID不同时才更新
                    if (currentIconId != iconId)
                    {
                        await UpdateProfileIcon(iconId);
                    }
                }

                // 检查数据是否存在
            }
            catch (Exception ex)
            {
                AppLog.Shared.Warn(LogCategory.Ui, "[InitiaRank异常]", ex);
            }
        }

        // 修改 ForceRefreshData 方法，添加防重复调用检查
        public async Task ForceRefreshData(string puuid)
        {
            if (string.IsNullOrEmpty(puuid) || !string.Equals(puuid, _puuid, StringComparison.OrdinalIgnoreCase))
            {
                Debug.WriteLine($"[ForceRefreshData] PUUID不匹配: 传入={puuid}, 当前={_puuid}");
                return;
            }

            // 🔥 防止重复调用：检查时间间隔
            if ((DateTime.Now - _lastRefreshTime) < _minimumRefreshInterval)
            {
                AppLog.Shared.State(LogCategory.Data, "match-refresh-skip", "距上次刷新不到 2 秒，跳过");
                return;
            }

            // 🔥 防止递归：设置正在刷新标志
            if (_isRefreshing)
            {
                AppLog.Shared.State(LogCategory.Data, "match-refresh-skip", "已在刷新中，跳过重复调用");
                return;
            }

            _isRefreshing = true;
            _lastRefreshTime = DateTime.Now;
            bool refreshed = false;

            try
            {
                // 确保在UI线程上执行
                if (this.InvokeRequired)
                {
                    // 强制刷新自己会替换 _updateCts，不能被即将作废的旧取消源取消。
                    await Task.Run(
                        async () =>
                        {
                            _isRefreshing = true;
                            await ForceRefreshDataInternal(puuid);
                        },
                        CancellationToken.None
                    );
                    refreshed = true;
                    return;
                }

                await ForceRefreshDataInternal(puuid);
                refreshed = true;
            }
            catch (Exception ex)
            {
                AppLog.Shared.Warn(LogCategory.Ui, "[ForceRefreshData异常]", ex);
            }
            finally
            {
                _isRefreshing = false;
                if (refreshed)
                {
                    AppLog.Shared.ResetStates("match-refresh-skip");
                    AppLog.Shared.Info(LogCategory.Data, "当前玩家战绩强制刷新完成");
                }
            }
        }

        // 分离出实际的刷新逻辑
        private async Task ForceRefreshDataInternal(string puuid)
        {
            _outcomePagers.Reset();
            // 重置页面状态
            _currentPage = 1;

            // 清理缓存
            if (_currentMatches != null)
            {
                try
                {
                    _currentMatches.RemoveAll();
                    _currentMatches = null;
                }
                catch { }
            }

            // 清理UI控件
            SafeInvoke(() =>
            {
                flowLayoutPanelRight.SuspendLayout();
                try
                {
                    // 清理所有面板
                    var controls = flowLayoutPanelRight.Controls.OfType<Control>().ToList();
                    foreach (Control control in controls)
                    {
                        if (control is IDisposable disposable)
                        {
                            disposable.Dispose();
                        }
                    }
                    flowLayoutPanelRight.Controls.Clear();
                }
                finally
                {
                    flowLayoutPanelRight.ResumeLayout(true);
                }
            });

            // 重新加载数据
            await LoadDataAsync(true);

            // 重置强制刷新状态，避免后续重复刷新
            RefreshState.ForceMatchRefresh = false;
        }

        // 辅助方法：获取当前头像ID
        private int GetCurrentProfileIconId()
        {
            // 这里可以从Tag或其他地方存储当前头像ID
            // 暂时返回-1表示没有当前头像
            if (picChampionId.Tag != null && int.TryParse(picChampionId.Tag.ToString(), out int currentId))
            {
                return currentId;
            }
            return -1;
        }

        // 辅助方法：更新头像
        private async Task UpdateProfileIcon(int iconId)
        {
            if (iconId <= 0)
            {
                return;
            }

            try
            {
                Image? newImage = null;
                try
                {
                    newImage = await Profileicon.GetProfileIconAsync(iconId);
                }
                catch (Exception ex)
                {
                    AppLog.Shared.Warn(LogCategory.Ui, "[GetProfileIconAsync异常]", ex);
                }

                if (newImage == null)
                {
                    return;
                }

                SafeInvoke(() =>
                {
                    try
                    {
                        var oldImage = picChampionId.Image;
                        picChampionId.Image = newImage;
                        picChampionId.Tag = iconId.ToString();

                        if (oldImage != null && oldImage != newImage)
                        {
                            oldImage.Dispose();
                        }
                    }
                    catch (Exception ex)
                    {
                        AppLog.Shared.Warn(LogCategory.Ui, "[UpdateProfileIcon UI异常]", ex);
                        // 最后兜底
                        try
                        {
                            picChampionId.Image = new Bitmap(
                                Profileicon.GetDefaultImageSafe() as Bitmap ?? new Bitmap(64, 64)
                            );
                        }
                        catch { }
                    }
                });
            }
            catch (Exception ex)
            {
                AppLog.Shared.Warn(LogCategory.Ui, "[UpdateProfileIcon 外层异常]", ex);
            }
        }

        // 🔥 清理所有图片资源的方法
        private void DisposeAllImages()
        {
            SafeInvoke(() =>
            {
                // 清理 profile icon
                if (picChampionId.Image != null)
                {
                    try
                    {
                        picChampionId.Image.Dispose();
                    }
                    catch { }
                    picChampionId.Image = null;
                }

                // 清理已跟踪的图片
                foreach (var image in _loadedImages)
                {
                    try
                    {
                        image?.Dispose();
                    }
                    catch { }
                }
                _loadedImages.Clear();

                // 递归清理 flowLayoutPanelRight 中的所有图片
                foreach (Control control in flowLayoutPanelRight.Controls)
                {
                    if (control is MatchListPanel matchPanel)
                    {
                        try
                        {
                            matchPanel.DisposeImages();
                        }
                        catch { }
                    }
                }
            });
        }

        private async Task OnPrevPage()
        {
            if (_currentPage > 1)
            {
                _currentPage--;
                await UpdateMatchesDisplay();
            }
        }

        private async Task OnNextPage()
        {
            if (_currentPage < TotalPages)
            {
                _currentPage++;
                await UpdateMatchesDisplay();
            }
        }

        private async Task OnPageSizeChanged()
        {
            int newPageSize = IsAutoPageSize ? FittingPageSize() : 0;
            if (newPageSize > 0 || int.TryParse(comboPage.SelectedItem?.ToString(), out newPageSize))
            {
                if (_pageSize != newPageSize)
                {
                    _pageSize = newPageSize;
                    _currentPage = 1;
                    await UpdateMatchesDisplay();
                }
            }
        }

        private async Task OnFilterChanged()
        {
            var item = comboFilter.SelectedItem as QueueFilterItem;
            _selectedQueueId = item?.Value;

            // A new queue goes back to the default page size, which fits the history column.
            if (!IsAutoPageSize)
            {
                SafeSetSelectedItem(comboPage, AutoPageSize);
            }
            _pageSize = FittingPageSize();

            _currentPage = 1;
            await UpdateMatchesDisplay();
        }

        // 你需要把这个事件委托保存为成员
        private EventHandler asyncComboPageChangedHandler;

        private void SetLoadingState(bool isLoading)
        {
            // 翻页按钮由 UpdateMatchesDisplay 根据数据量单独控制，这里不要动
            SafeSetEnabled(_outcomeFilter, !isLoading);
            SafeSetEnabled(_selfFilter, !isLoading);
            SafeSetEnabled(comboPage, !isLoading);
            SafeSetEnabled(comboFilter, !isLoading);

            // 加载中时临时禁用翻页，防止连点
            if (isLoading)
            {
                SafeSetEnabled(btnPrev, false);
                SafeSetEnabled(btnNext, false);
            }

            SafeInvoke(() =>
            {
                _historyLoading.Visible = isLoading;
                // A page already on screen stays while the next one loads; an empty list says what it is waiting for.
                if (isLoading && !flowLayoutPanelRight.Controls.OfType<MatchListPanel>().Any())
                {
                    ShowStatusMessage($"正在加载第 {_currentPage} 页战绩…", Theme.Muted);
                }
            });
        }

        private void ShowErrorMessage(string message)
        {
            ShowStatusMessage(message, isError: true);
        }

        private void ShowEmptyMessage(string? customMessage = null)
        {
            string message = customMessage ?? "没有匹配的比赛记录或玩家长时间未登录，所以暂时查不到...";

            ShowStatusMessage(message, isError: false);
        }

        /// <summary>
        /// 统一状态提示（支持多行换行）
        /// </summary>
        private void ShowStatusMessage(string message, bool isError) =>
            ShowStatusMessage(message, isError ? Color.Red : Color.DarkOrange);

        private void ShowStatusMessage(string message, Color color)
        {
            if (flowLayoutPanelRight.InvokeRequired)
            {
                flowLayoutPanelRight.Invoke((Action)(() => ShowStatusMessage(message, color)));
                return;
            }

            flowLayoutPanelRight.SuspendLayout();
            try
            {
                flowLayoutPanelRight.Controls.Clear();

                int width = Math.Max(flowLayoutPanelRight.ClientSize.Width - 30, 200);

                var label = new Label
                {
                    Text = message.Replace("\\n", "\n"),
                    TextAlign = ContentAlignment.MiddleCenter,
                    AutoSize = false,
                    Width = width,
                    Height = 160,
                    // ★ 不要 Dock，FlowLayoutPanel 里 Dock 容易导致不显示
                    Margin = new Padding(10, 40, 10, 10),
                    BackColor = Color.White,
                    ForeColor = color,
                    Padding = new Padding(12),
                    Font = new Font("Microsoft YaHei UI", 10f),
                };

                flowLayoutPanelRight.Controls.Add(label);

                Debug.WriteLine($"[状态提示] {message}");
            }
            finally
            {
                flowLayoutPanelRight.ResumeLayout(true);
                flowLayoutPanelRight.PerformLayout();
                flowLayoutPanelRight.Update();
                flowLayoutPanelRight.Parent?.Refresh();
            }
        }

        private void linkGameName_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            // 获取LinkLabel的文本
            string textToCopy = linkGameName.Tag as string ?? linkGameName.Text;

            // 复制文本到剪贴板
            Clipboard.SetText(textToCopy);

            // 将屏幕坐标转成控件坐标
            Point clientPos = linkGameName.PointToClient(Cursor.Position);

            // 在鼠标附近显示 ToolTip
            new ToolTip().Show($"已复制: {textToCopy}", linkGameName, clientPos.X + 10, clientPos.Y + 10, 1500);
        }

        /// <summary>
        /// 通用线程安全调用（带控件）
        /// 适合跨线程访问 WinForms 控件
        /// </summary>
        private void SafeInvoke(Control ctrl, Action action)
        {
            if (ctrl == null || ctrl.IsDisposed || ctrl.Disposing)
            {
                return;
            }

            try
            {
                if (ctrl.InvokeRequired)
                {
                    ctrl.Invoke(action);
                }
                else
                {
                    action();
                }
            }
            catch (ObjectDisposedException)
            {
                // 控件已释放时静默忽略
            }
        }

        /// <summary>
        /// 当前控件自身安全调用（无参数）
        /// 用于从控件内部调用UI更新
        /// </summary>
        private void SafeInvoke(Action action)
        {
            if (IsDisposed || Disposing)
            {
                return;
            }

            try
            {
                if (InvokeRequired)
                {
                    BeginInvoke(action);
                }
                else
                {
                    action();
                }
            }
            catch (ObjectDisposedException)
            {
                // 控件已释放时静默忽略
            }
        }

        private void SafeSetEnabled(Control ctrl, bool enabled)
        {
            if (ctrl == null)
            {
                return;
            }

            SafeInvoke(() =>
            {
                if (!ctrl.IsDisposed)
                {
                    ctrl.Enabled = enabled;
                }
            });
        }

        private void SafeSetSelectedItem(ComboBox combo, object item)
        {
            SafeInvoke(
                combo,
                () =>
                {
                    combo.SelectedIndexChanged -= asyncComboPageChangedHandler;
                    combo.SelectedItem = item;
                    combo.SelectedIndexChanged += asyncComboPageChangedHandler;
                }
            );
        }

        // 修改 Cleanup 方法，增加深度清理
        public void Cleanup()
        {
            Debug.WriteLine($"[深度清理] MatchTabPageContent 开始清理，PUUID: {_puuid}");

            // 1. 取消所有异步操作；与 ForceCleanup 相同，不在 UI 线程等待解析任务
            _updateCts?.Cancel();

            // 3. 清理所有图片资源
            DisposeAllImages();

            // 4. 清理 JSON 数据
            if (_currentMatches != null)
            {
                try
                {
                    // 深度清理JSON对象
                    DeepCleanJArray(_currentMatches);
                    _currentMatches = null;
                }
                catch { }
            }

            // 5. 清理所有已解析的面板
            CleanupAllParsedPanels();

            // 6. 清理数据缓存
            _parsedDataCache.Clear();

            // 7. 清理UI控件
            SafeInvoke(() =>
            {
                try
                {
                    // 获取副本，避免修改集合时遍历
                    var controls = flowLayoutPanelRight.Controls.OfType<Control>().ToList();
                    foreach (var control in controls)
                    {
                        if (control is MatchListPanel matchPanel)
                        {
                            // 深度清理MatchListPanel
                            matchPanel.DeepClean();
                        }
                        control.Dispose();
                    }
                    flowLayoutPanelRight.Controls.Clear();
                }
                catch (Exception ex)
                {
                    AppLog.Shared.Warn(LogCategory.Ui, "[UI清理异常]", ex);
                }
            });

            // 8. 清理事件引用
            LoadDataRequested = null;
            RefreshDataRequested = null;
            ParsePanelRequested = null;

            // 9. 清理下拉框事件
            if (asyncComboPageChangedHandler != null)
            {
                comboPage.SelectedIndexChanged -= asyncComboPageChangedHandler;
                asyncComboPageChangedHandler = null;
            }

            // 10. 清理委托缓存
            _currentParsingTask = null;
            _puuid = null;

            // 11. 清理弱引用列表
            _allParsedPanels.Clear();

            // 12. 通知GC
            GC.Collect(0, GCCollectionMode.Forced);
            GC.WaitForPendingFinalizers();

            Debug.WriteLine($"[深度清理] MatchTabPageContent 清理完成");
        }

        // 🔥 新增：深度清理JArray
        private void DeepCleanJArray(JArray array)
        {
            if (array == null)
            {
                return;
            }

            try
            {
                // 遍历所有JObject
                foreach (var item in array)
                {
                    if (item is JObject obj)
                    {
                        DeepCleanJObject(obj);
                    }
                }
                array.RemoveAll();
            }
            catch { }
        }

        // 🔥 新增：深度清理JObject
        private void DeepCleanJObject(JObject obj)
        {
            if (obj == null)
            {
                return;
            }

            try
            {
                // 移除所有属性
                var properties = obj.Properties().ToList();
                foreach (var prop in properties)
                {
                    prop.Remove();
                }
            }
            catch { }
        }

        // 🔥 新增：清理所有已解析的面板
        private void CleanupAllParsedPanels()
        {
            foreach (var weakRef in _allParsedPanels)
            {
                if (weakRef.IsAlive && weakRef.Target is Panel panel)
                {
                    try
                    {
                        if (panel is MatchListPanel matchPanel)
                        {
                            matchPanel.DeepClean();
                        }
                        panel.Dispose();
                    }
                    catch { }
                }
            }
            _allParsedPanels.Clear();
        }

        #region 公共属性
        [Browsable(false)]
        public int CurrentPage => _currentPage;

        [Browsable(false)]
        public int TotalPages { get; private set; }

        [Browsable(false)]
        public string CurrentFilter => _selectedQueueId;
        #endregion
    }

    public class QueueFilterItem
    {
        public string Text { get; set; }
        public string Value { get; set; }
    }
}
