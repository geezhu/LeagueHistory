using System.Diagnostics;
using League.Caching;
using League.ChampionSkin;
using League.Clients;
using League.Controls;
using League.Extensions;
using League.Infrastructure;
using League.Managers;
using League.Models;
using League.Parsers;
using League.PrimaryElection;
using League.Services;
using League.States;
using League.UIState;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace League
{
    public partial class FormMain : Form, IGameServicesHost
    {
        // 窗体拥有会话和资源：它把这三样传给自己创建的服务，并作为宿主交给窗体里的控件。
        private readonly LcuSession _lcu = new();
        private readonly SgpSession _sgp = new();
        private readonly ResourceLoading _resources = new();

        LcuSession IGameServicesHost.Lcu => _lcu;

        SgpSession IGameServicesHost.Sgp => _sgp;

        ResourceLoading IGameServicesHost.Resources => _resources;

        // 管理器实例
        private FormUiStateManager? _uiManager;
        private GameFlowWatcher? _gameFlowWatcher;
        public PlayerCardManager? _playerCardManager;
        private MatchQueryProcessor? _matchQueryProcessor;
        private ConfigUpdateManager? _configUpdateManager;
        private MatchDetailManager? _matchDetailManager;

        // 英雄管理器（用于预加载所有英雄数据）
        private ChampionManager? _championManager;
        private ClientUtilityService? _clientUtility; //客户端辅助

        // 原有字段
        private AsyncPoller _lcuPoller = new AsyncPoller();
        private MatchTabContent? _matchTabContent;
        public int myTeamId = 0;
        public List<string> lastChampSelectSnapshot = new List<string>();
        public string lastChampSelectSnapshotString = "";
        private Poller _tab1Poller = new Poller();
        public JArray? _cachedMyTeam;
        public JArray? _cachedEnemyTeam;
        private LeagueConfig? _appConfig;

        public LeagueConfig GetAppConfig() => _appConfig;

        // UI控件引用
        public Panel? _waitingPanel; // 添加这个字段

        // 读取预选英雄列表
        private PreliminaryConfig? _preliminaryConfig = null;

        // 战绩发送处理
        private ChatMessageBuilder? _chatMessageBuilder;

        // 热键注册及按键监听
        private HotkeyManager? _hotkeyManager;
        private LoadingOverlayManager? _loadingOverlay;

        // 热键业务处理管理器
        private GameChatSender? _chatSender;

        private readonly FormMainOptions _options;

        public FormMain()
            : this(new FormMainOptions()) { }

        public FormMain(FormMainOptions options)
        {
            _options = options;
            InitializeComponent();
            ConfigureWindowChrome();
            ConfigureLauncherSettings();
            InitializeSearchHistory();
            InitializeManagers();
            ConfigureOpgg();
        }

        private void InitializeManagers()
        {
            // UI提示处理
            _uiManager = new FormUiStateManager(this);

            // 预选英雄管理器
            _championManager = new ChampionManager(
                new HttpClient(), // 直接新建，不依赖 LCU
                _resources
            );

            // 装配点：会话和资源在这里显式传给各服务，不再让它们各自去读 Globals。
            var lcu = _lcu;
            var resources = _resources;
            var sgp = _sgp;
            Clients.ChampionMasteryService.Shared.Bind(
                () => lcu.Client,
                () => (sgp.DataScope ?? "") + "|" + Globals.CurrentPuuid
            );

            // 选人阶段卡片战绩查询
            var cardFactory = new PlayerCardFactory(resources);
            _matchQueryProcessor = new MatchQueryProcessor(
                resources,
                new PlayerMatchDataFetcher(lcu, sgp),
                cardFactory
            );

            // 选人阶段卡片管理器
            _playerCardManager = new PlayerCardManager(this, _matchQueryProcessor, cardFactory, lcu);

            // 游戏流程监视器
            _gameFlowWatcher = new GameFlowWatcher(
                this,
                _uiManager,
                _playerCardManager,
                _matchQueryProcessor,
                lcu,
                resources
            );

            // 玩家界面顶部的空白区显示对局计时；窗口关闭时一并停止读取。
            League.Controls.PlayerTeamsLayout.AttachTimer(tableLayoutPanel1, _gameFlowWatcher.GameTimer.Clock);
            League.Controls.PlayerTeamsLayout.AttachChampionFilter(
                tableLayoutPanel1,
                enabled => _playerCardManager._uiManager.SetFilterCurrentChampion(enabled)
            );
            League.Controls.PlayerTeamsLayout.AttachRefreshButton(
                tableLayoutPanel1,
                () => _playerCardManager.ReloadCurrentRoomAsync()
            );
            Disposed += (_, _) => _gameFlowWatcher?.GameTimer.Dispose();
            League.Controls.PlayerTeamsLayout.AttachChampSelect(
                tableLayoutPanel1,
                _gameFlowWatcher.ChampSelect,
                resources.GetChampionIconAsync,
                id => resources.Champions?.GetById(id)?.Name
            );

            _configUpdateManager = new ConfigUpdateManager(this, lcu, resources);
            _matchDetailManager = new MatchDetailManager(this, lcu);

            // 初始化按键消息预处理
            //_chatMessageBuilder = new ChatMessageBuilder(_playerCardManager.GetAllCachedPlayerInfos, null!);
            // ★★★ 修改为先传 null ★★★
            _chatMessageBuilder = null; // 或者 new ChatMessageBuilder(..., null!) 但建议直接 null

            // 热键注册全局生效，对局速览管理器启动轮询定时器；两者都可以不创建，使用处按空值处理。
            if (_options.StartGameIntegration)
            {
                _hotkeyManager = new HotkeyManager(this, lcu);
                _loadingOverlay = new LoadingOverlayManager(this, lcu, sgp, resources);
                Disposed += (_, _) => _loadingOverlay?.Dispose();
            }

            // 新增：业务处理管理器
            _chatSender = new GameChatSender(this, _chatMessageBuilder, lcu);

            _clientUtility = new ClientUtilityService(lcu); // 初始化客户端辅助

            // 订阅热键
            if (_hotkeyManager != null)
            {
                _hotkeyManager.OnMyTeamHotkey += async () => await _chatSender.HandleMyTeamAsync();
                _hotkeyManager.OnFullTeamHotkey += async () => await _chatSender.HandleFullTeamAsync();
                _hotkeyManager.OnChampSelectF7 += async () => await _chatSender.HandleChampSelectF7Async();
            }
        }

        internal Task SendOverlayTiersAsync(
            IReadOnlyList<string> messages,
            Action<string, string> progress,
            Func<bool> current,
            CancellationToken token
        ) =>
            _chatSender?.HandleTierAsync(_ => Task.FromResult(messages), progress, current, token)
            ?? Task.CompletedTask;

        public void SaveAppConfig()
        {
            LeagueConfigManager.Save(_appConfig);
            Debug.WriteLine("[配置] 主窗体保存配置完成");
        }

        #region 窗体事件
        private async void FormMain_Load(object sender, EventArgs e)
        {
            try
            {
                ConfigureRailIcons();

                // 绑定事件
                imageTabControl1.MouseMove += (s, ev) => _uiManager!.HandleImageTabControlMouseMove(s, ev);

                // 读取配置
                _appConfig = _configUpdateManager!.LoadConfig();

                // 按配置的更新源检查更新（默认不更新；不等待，避免阻塞UI）
                if (_options.StartBackgroundServices && !string.IsNullOrWhiteSpace(_appConfig.UpdateSource))
                {
                    _ = _configUpdateManager.CheckForUpdates(_appConfig.UpdateSource);
                }
                _hotkeyManager?.ApplyConfig(_appConfig);
                ConfigureAramMetaSettings();
                ConfigureSettingsLayout();
                if (_options.StartBackgroundServices)
                {
                    var assistant = new ChampionSelectAssistant(this, _lcu, _resources);
                    Disposed += (_, _) => assistant.Dispose();
                    var inGameOverlay = new InGameOverlayManager(this, _lcu, _resources, _loadingOverlay);
                    Disposed += (_, _) => inGameOverlay.Dispose();
                }

                // 先恢复控件状态再绑定事件，防止初始化触发不必要的自动保存
                RestoreSettingControls();
                RestoreSendMode();
                BindSettingEvents();

                if (!_options.StartBackgroundServices)
                {
                    return;
                }

                // 启动轮询 LCU 检测
                StartLcuConnectPolling();

                // After the window is shown, so the question is not hidden behind the splash of an empty form.
                BeginInvoke(ShowCrashPromptIfNeeded);
                ShowSetupChecklistOnFirstRun();
                StartHangMonitor();
            }
            catch (Exception ex)
            {
                AppLog.Shared.Error(LogCategory.App, "主窗口初始化失败", ex);
            }
        }

        // Glyphs from Segoe Fluent Icons / MDL2 Assets: History, People, Setting.
        private void ConfigureRailIcons()
        {
            imageTabControl1.ShowLabels = true;
            imageTabControl1.TabPages[0].Tag = new RailIcon("\uE81C", "历史");
            imageTabControl1.TabPages[1].Tag = new RailIcon("\uE716", "玩家");
            imageTabControl1.TabPages[2].Tag = new RailIcon("\uE713", "设置");
        }

        private void RestoreSettingControls()
        {
            chkNormal.Checked = _appConfig.EnablePreliminaryInNormal; //匹配
            chkRanked.Checked = _appConfig.EnablePreliminaryInRanked; //排位
            chkAram.Checked = _appConfig.EnablePreliminaryInAram; //大乱斗
            chkNexus.Checked = _appConfig.EnablePreliminaryInNexusBlitz; //海克斯乱斗
            chkAutoAccept.Checked = _appConfig.EnableAutoAcceptQueue; // 自动接受对局
            chkUrf.Checked = _appConfig.EnablePreliminaryInUrf; // 无限乱斗（900）
            chkPickUrf.Checked = _appConfig.EnablePreliminaryInPickUrf; // 无限火力（1900）

            chkHideSelf.Checked = _appConfig.HideSelfWhenSending; //发送战绩时是否隐藏自己
            chkUseChampionName.Checked = _appConfig.UseChampionNameWhenSending; //发送战绩时是否使用英雄名称
            chkSkipHonor.Checked = _appConfig.EnableSkipHonor; //自动跳过点赞界面
            chkSkipEndOfGameStats.Checked = _appConfig.EnableSkipEndOfGameStats; //自动跳过结算统计界面

            chkAutoSkinSelect.Checked = _appConfig.EnableAutoSkinSelect; // 是否自动配置皮肤
        }

        // 根据配置文件恢复消息发送信息；恢复后再绑定事件，防止初始化触发不必要的自动保存
        private void RestoreSendMode()
        {
            if (rbModeMatch == null || rbModeCustom == null || txtCustomContent == null)
            {
                return;
            }

            txtCustomContent.Text = _appConfig.CustomSendContent ?? string.Empty;

            if (_appConfig.SendMode == 2)
            {
                rbModeCustom.Checked = true;
                txtCustomContent.Visible = true; // 显示文本框
            }
            else
            {
                rbModeMatch.Checked = true;
                txtCustomContent.Visible = false; // 隐藏文本框
            }

            rbModeMatch.CheckedChanged += SendMode_CheckedChanged;
            rbModeCustom.CheckedChanged += SendMode_CheckedChanged;

            // 绑定文本框失去焦点事件，用来自动保存文本
            txtCustomContent.Leave += TxtCustomContent_Leave;
        }

        private void BindSettingEvents()
        {
            chkNormal.CheckedChanged += ModeCheckBox_CheckedChanged;
            chkRanked.CheckedChanged += ModeCheckBox_CheckedChanged;
            chkAram.CheckedChanged += ModeCheckBox_CheckedChanged;
            chkNexus.CheckedChanged += ModeCheckBox_CheckedChanged;
            chkUrf.CheckedChanged += ModeCheckBox_CheckedChanged;
            chkPickUrf.CheckedChanged += ModeCheckBox_CheckedChanged;
            chkAutoAccept.CheckedChanged += AutoAccept_CheckedChanged;
            chkHideSelf.CheckedChanged += HideSelf_CheckedChanged;
            chkUseChampionName.CheckedChanged += UseChampionName_CheckedChanged;
            chkSkipHonor.CheckedChanged += ChkSkipHonor_CheckedChanged;
            chkSkipEndOfGameStats.CheckedChanged += ChkSkipEndOfGameStats_CheckedChanged;
            chkAutoSkinSelect.CheckedChanged += chkAutoSkinSelect_CheckedChanged;
        }

        #endregion

        #region LCU连接管理
        /// <summary>
        /// 启动窗口，轮询监听是否登录了lcu客户端
        /// </summary>
        public void StartLcuConnectPolling()
        {
            _uiManager!.SetLcuUiState(connected: false, inGame: false);

            _lcuPoller.Start(
                async delegate
                {
                    if (!_uiManager!.LcuReady)
                    {
                        if (await _lcu.InitializeAsync())
                        {
                            _uiManager!.LcuReady = true;
                            _lcuPoller.Stop();

                            // 初始化英雄资源，及查询SGP服务
                            await InitializeAfterLcuConnected();
                        }
                        else
                        {
                            Debug.WriteLine("[LCU检测中] 未找到 LCU 客户端");
                        }
                    }
                },
                5000
            );
        }

        /// <summary>
        /// 等待召唤师信息 + SGP 均就绪（登录后 token/session 可能延迟几百 ms～数秒）
        /// </summary>
        private async Task<bool> WaitForSessionAndSgpReadyAsync(int maxAttempts = 20, int delayMs = 800)
        {
            for (int i = 1; i <= maxAttempts; i++)
            {
                try
                {
                    var summoner = await _lcu.GetCurrentSummoner();
                    bool summonerOk = summoner != null && !string.IsNullOrEmpty(summoner["puuid"]?.ToString());

                    bool sgpOk = false;
                    if (summonerOk)
                    {
                        sgpOk = await _sgp.InitSgpAsync(_lcu.Client);
                    }

                    Debug.WriteLine($"[就绪检查] 第 {i}/{maxAttempts} 次 → summoner={summonerOk}, sgp={sgpOk}");

                    if (summonerOk && sgpOk)
                    {
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    AppLog.Shared.Warn(LogCategory.Ui, "[就绪检查] 异常", ex);
                }

                await Task.Delay(delayMs);
            }

            return false;
        }

        ///// <summary>
        ///// LCU 连接成功后的初始化（基本保持原逻辑）
        ///// </summary>
        //private async Task InitializeAfterLcuConnected()
        //{
        //    // 加载资源
        //    _resources.loadingResource(_lcu);

        //    if (_championManager != null)
        //    {
        //        try
        //        {
        //            Debug.WriteLine("[英雄预加载] 开始加载所有英雄数据...");
        //            await _championManager.InitializeAsync(forceRefresh: false);
        //            Debug.WriteLine($"[英雄预加载] 成功！共加载 {_championManager.AllChampions.Count} 个英雄");
        //        }
        //        catch (Exception ex)
        //        {
        //            Debug.WriteLine($"[英雄预加载] 失败: {ex.Message}");
        //        }
        //    }

        //    // 延迟创建 ChatMessageBuilder
        //    if (_chatMessageBuilder == null && _championManager != null)
        //    {
        //        _chatMessageBuilder = new ChatMessageBuilder(
        //            _playerCardManager.GetAllCachedPlayerInfos,
        //            _championManager!,
        //            _appConfig?.HideSelfWhenSending ?? false
        //        );
        //        _chatSender?.SetChatMessageBuilder(_chatMessageBuilder);
        //        Debug.WriteLine("[ChatMessageBuilder] 已成功延迟创建并注入 ChampionManager");
        //    }

        //    // 初始化 SGP
        //    if (await _sgp.InitSgpAsync(_lcu.Client))
        //    {
        //        Debug.WriteLine("SGP 连接初始化成功！");
        //    }
        //    else
        //    {
        //        Debug.WriteLine("SGP 连接初始化失败！");
        //    }

        //    // 初始化战绩 Tab
        //    InitializeMatchTabContent();

        //    // 初始化默认 Tab 和预热
        //    await this.InvokeIfRequiredAsync(async () =>
        //    {
        //        RefreshState.ForceMatchRefresh = false;
        //        await InitializeDefaultTab();
        //        _configUpdateManager!.PreWarmUiComponents();

        //        // 主动查一次当前 phase（LcuManager 连接后也会查，这里再补一次更保险）
        //        string? currentPhase = await _lcu.GetGameflowPhase();
        //        if (!string.IsNullOrEmpty(currentPhase))
        //            await _gameFlowWatcher!.OnGameflowPhaseChanged(currentPhase, null);

        //        _gameFlowWatcher!.StartGameflowWatcher();

        //        // 必须在 phase 处理之后：InProgress 会把 IsGame 设为 true
        //        _uiManager!.SetLcuUiState(_uiManager.LcuReady, _uiManager.IsGame);

        //        // 已在游戏中则直接切到卡片 Tab
        //        if (_uiManager.IsGame && imageTabControl1.TabPages.Count > 1)
        //            imageTabControl1.SelectedIndex = 1;
        //    });

        //    _uiManager!.SetLcuUiState(_uiManager!.LcuReady, _uiManager!.IsGame);
        //}

        /// <summary>
        /// LCU 连接成功后的初始化（带会话就绪等待，避免首屏战绩空白）
        /// </summary>
        private async Task InitializeAfterLcuConnected()
        {
            // 加载资源（不依赖登录完成）
            _resources.loadingResource(_lcu);

            if (_championManager != null)
            {
                try
                {
                    Debug.WriteLine("[英雄预加载] 开始加载所有英雄数据...");
                    await _championManager.InitializeAsync(forceRefresh: false);
                    Debug.WriteLine($"[英雄预加载] 成功！共加载 {_championManager.AllChampions.Count} 个英雄");
                }
                catch (Exception ex)
                {
                    AppLog.Shared.Warn(LogCategory.Ui, "[英雄预加载] 失败", ex);
                }
            }

            // 延迟创建 ChatMessageBuilder
            if (_chatMessageBuilder == null && _championManager != null)
            {
                _chatMessageBuilder = new ChatMessageBuilder(
                    _playerCardManager.GetAllCachedPlayerInfos,
                    _championManager!,
                    _appConfig?.HideSelfWhenSending ?? false
                );
                _chatSender?.SetChatMessageBuilder(_chatMessageBuilder);
                Debug.WriteLine("[ChatMessageBuilder] 已成功延迟创建并注入 ChampionManager");
            }

            // ★ 关键：等召唤师 + SGP 都就绪再加载战绩
            Debug.WriteLine("[LCU] 等待会话与 SGP 就绪...");
            bool ready = await WaitForSessionAndSgpReadyAsync(maxAttempts: 20, delayMs: 800);
            if (!ready)
            {
                Debug.WriteLine("[LCU] 会话/SGP 等待超时，仍尝试初始化（可能空白，可后续强制刷新）");
                // 再试一次 SGP，不阻塞后续 phase 监听
                _ = await _sgp.InitSgpAsync(_lcu.Client);
            }
            else
            {
                Debug.WriteLine("SGP 连接初始化成功！");
            }

            // 初始化战绩 Tab
            InitializeMatchTabContent();

            // 初始化默认 Tab 和预热
            await this.InvokeIfRequiredAsync(async () =>
            {
                RefreshState.ForceMatchRefresh = true; // 首次加载走网络，避免脏缓存
                await InitializeDefaultTab();
                _configUpdateManager!.PreWarmUiComponents();

                string? currentPhase = await _lcu.GetGameflowPhase();
                if (!string.IsNullOrEmpty(currentPhase))
                {
                    await _gameFlowWatcher!.OnGameflowPhaseChanged(currentPhase, null);
                }

                _gameFlowWatcher!.StartGameflowWatcher();

                _uiManager!.SetLcuUiState(_uiManager.LcuReady, _uiManager.IsGame);

                if (_uiManager.IsGame && imageTabControl1.TabPages.Count > 1)
                {
                    imageTabControl1.SelectedIndex = 1;
                }
            });

            _uiManager!.SetLcuUiState(_uiManager!.LcuReady, _uiManager!.IsGame);
        }

        private void InitializeMatchTabContent()
        {
            FormUiStateManager.SafeInvoke(
                panelMatchList,
                delegate
                {
                    panelMatchList.Controls.Clear();
                    _matchTabContent = new MatchTabContent();
                    _matchTabContent.Dock = DockStyle.Fill;
                    panelMatchList.Controls.Add(_matchTabContent);
                    AttachSearchToPlayerTabs();
                }
            );
        }

        #endregion

        #region 战绩查询
        /// <summary>
        /// 默认查询当前客户端玩家对战数据
        /// </summary>
        public async Task InitializeDefaultTab()
        {
            bool force = RefreshState.ForceMatchRefresh;
            string phase = _gameFlowWatcher?.CurrentPhase ?? "未知";
            AppLog.Shared.State(LogCategory.App, "default-tab", $"开始：阶段 {phase}，强制刷新={force}");

            var summoner = await _lcu.GetCurrentSummoner();
            string? puuid = summoner?["puuid"]?.ToString();
            if (summoner == null || string.IsNullOrEmpty(puuid))
            {
                AppLog.Shared.State(
                    LogCategory.App,
                    "default-tab",
                    $"跳过：取不到当前召唤师（阶段 {phase}，强制刷新={force}）"
                );
                return;
            }

            Globals.SetCurrentSummoner(puuid, summoner["gameName"]?.ToString());

            _chatMessageBuilder?.SetMyPuuid(Globals.CurrentPuuid);

            Debug.WriteLine($"[InitializeDefaultTab] 当前玩家 PUUID: {Globals.CurrentPuuid}");

            var rankedStats = await GetRankedStatsAsync(puuid);
            string privacyStatus = GetPrivacyStatus(summoner);

            Debug.WriteLine(
                $"[InitializeDefaultTab] 调用 CreateNewTab，ForceMatchRefresh={RefreshState.ForceMatchRefresh}"
            );

            _matchTabContent?.CreateNewTab(
                summoner["summonerId"]?.ToString() ?? "",
                summoner["gameName"]?.ToString() ?? "",
                summoner["tagLine"]?.ToString() ?? "",
                puuid,
                summoner["profileIconId"]?.ToString() ?? "",
                summoner["summonerLevel"]?.ToString() ?? "",
                privacyStatus,
                rankedStats
            );

            AppLog.Shared.State(LogCategory.App, "default-tab", $"完成：阶段 {phase}，强制刷新={force}");
        }

        //public async Task InitializeDefaultTab()
        //{
        //    Debug.WriteLine($"[InitializeDefaultTab] 开始，ForceMatchRefresh={RefreshState.ForceMatchRefresh}");

        //    var summoner = await _lcu.GetCurrentSummoner();
        //    if (summoner == null)
        //    {
        //        Debug.WriteLine("[InitializeDefaultTab] 获取当前召唤师失败");
        //        return;
        //    }

        //    Globals.CurrentPuuid = summoner["puuid"]?.ToString() ?? "";
        //    Globals.CurrentSummonerName = summoner["gameName"]?.ToString();

        //    // 把自己的PUUID告诉消息构建器，用来过滤自己
        //    _chatMessageBuilder?.SetMyPuuid(Globals.CurrentPuuid);

        //    Debug.WriteLine($"[InitializeDefaultTab] 当前玩家 PUUID: {Globals.CurrentPuuid}");

        //    var rankedStats = await GetRankedStatsAsync(summoner["puuid"]?.ToString() ?? "");
        //    string privacyStatus = GetPrivacyStatus(summoner);

        //    // 记录调用 CreateNewTab 前的状态
        //    Debug.WriteLine($"[InitializeDefaultTab] 调用 CreateNewTab，ForceMatchRefresh={RefreshState.ForceMatchRefresh}");

        //    _matchTabContent?.CreateNewTab(
        //        summoner["summonerId"]?.ToString() ?? "",
        //        summoner["gameName"]?.ToString() ?? "",
        //        summoner["tagLine"]?.ToString() ?? "",
        //        summoner["puuid"]?.ToString() ?? "",
        //        summoner["profileIconId"]?.ToString() ?? "",
        //        summoner["summonerLevel"]?.ToString() ?? "",
        //        privacyStatus,
        //        rankedStats
        //    );

        //    Debug.WriteLine("[InitializeDefaultTab] 完成");
        //}

        private async Task SubmitPlayerSearchAsync()
        {
            if (_searchInProgress)
            {
                return;
            }

            _searchInProgress = true;
            txtGameName.Enabled = false;
            _uiManager!.ShowLoadingIndicator("正在查询玩家…");

            try
            {
                if (!_uiManager!.LcuReady)
                {
                    MessageBox.Show("LCU 客户端未连接，请先登录游戏并稍后重试！");
                    return;
                }

                string input = txtGameName.Text.Trim();
                if (!input.Contains("#"))
                {
                    MessageBox.Show("请输入完整名称，如：玩家名#区号");
                    return;
                }

                await SearchPlayerAsync(input);
            }
            catch (Exception ex)
            {
                AppLog.Shared.Warn(LogCategory.Data, "玩家查询异常", ex);
                MessageBox.Show("查询失败: " + ex.Message);
            }
            finally
            {
                _uiManager!.HideLoadingIndicator();
                _searchInProgress = false;
                txtGameName.Enabled = true;
            }
        }

        private async Task SearchPlayerAsync(string playerName)
        {
            JObject? summoner = await _lcu.GetSummonerByNameAsync(playerName);
            if (summoner == null)
            {
                AppLog.Shared.Warn(LogCategory.Data, "玩家查询无结果");
                MessageBox.Show("玩家不存在,本软件只能查询相同大区玩家!");
                return;
            }

            RefreshState.ForceMatchRefresh = true;
            string historyName = summoner["gameName"]?.ToString() ?? "";
            string historyTag = summoner["tagLine"]?.ToString() ?? "";
            _searchHistory.Add(
                !string.IsNullOrWhiteSpace(historyName) && !string.IsNullOrWhiteSpace(historyTag)
                    ? $"{historyName}#{historyTag}"
                    : playerName
            );
            RefreshSearchHistory();
            var rankedStats = await GetRankedStatsAsync(summoner["puuid"]?.ToString() ?? "");
            string privacyStatus = GetPrivacyStatus(summoner);

            // 检查是否是当前玩家
            string summonerPuuid = summoner["puuid"]?.ToString() ?? "";
            bool isCurrentPlayer = string.Equals(
                summonerPuuid,
                Globals.CurrentPuuid,
                StringComparison.OrdinalIgnoreCase
            );

            // 如果是当前玩家，提示用户
            if (isCurrentPlayer)
            {
                Debug.WriteLine("[查询] 查询的是当前玩家，将刷新数据");
            }

            _matchTabContent?.CreateNewTab(
                summoner["summonerId"]?.ToString() ?? "",
                summoner["gameName"]?.ToString() ?? "",
                summoner["tagLine"]?.ToString() ?? "",
                summonerPuuid,
                summoner["profileIconId"]?.ToString() ?? "",
                summoner["summonerLevel"]?.ToString() ?? "",
                privacyStatus,
                rankedStats
            );
        }

        private async void Panel_PlayerIconClicked(string summonerId)
        {
            await OpenPlayerProfileAsync(summonerId);
        }

        /// <summary>
        /// 查询数据（保留原有方法）
        /// </summary>
        public async Task<JArray?> LoadFullMatchDataAsync(
            string puuid,
            int begIndex,
            int pageSize,
            string? queueId = null,
            bool? forceRefresh = null
        )
        {
            bool refreshFlag = forceRefresh ?? RefreshState.ForceMatchRefresh;
            string filter = queueId ?? "all";
            var watch = Stopwatch.StartNew();

            // 强制刷新只取最新一段对齐缓存头部；翻到没取过的页只取缺的尾部。null 表示服务器异常。
            JArray? games = await MatchCache.GetPageAsync(
                puuid,
                queueId,
                begIndex,
                pageSize,
                refreshFlag,
                (start, count) => _sgp.SgpFetchLatestMatches(puuid, start, count, queueId)
            );
            watch.Stop();

            if (games == null)
            {
                AppLog.Shared.Warn(
                    LogCategory.Data,
                    $"战绩数据请求失败：筛选 {filter}，区间 {begIndex}-{begIndex + pageSize}，"
                        + $"强制刷新={refreshFlag}，耗时 {watch.ElapsedMilliseconds}ms"
                );
            }
            else if (refreshFlag)
            {
                AppLog.Shared.State(
                    LogCategory.Data,
                    "match-data",
                    $"战绩数据刷新：筛选 {filter}，区间 {begIndex}-{begIndex + pageSize}，"
                        + $"强制刷新=True，返回 {games.Count} 场"
                );
            }

            // 重置强制刷新状态（只生效一次）
            RefreshState.ForceMatchRefresh = false;

            return games;
        }

        /// <summary>
        /// 数据解析（保留原有方法）
        /// </summary>
        public async Task<Panel?> ParseGameToPanelAsync(
            JObject? gameObj,
            string summonerId,
            string gameName,
            string tagLine,
            int index
        )
        {
            if (gameObj == null)
            {
                return null;
            }

            MatchParserSgp _parser = new MatchParserSgp(_resources);
            _parser.PlayerIconClicked += Panel_PlayerIconClicked;
            Panel? panel = await _parser.ParseGameToPanelFromSgpAsync(gameObj, summonerId, gameName, tagLine, index);

            if (panel is MatchListPanel matchPanel)
            {
                matchPanel.ReplayClicked += async delegate(MatchInfo matchInfo)
                {
                    await _matchDetailManager!.HandleReplayClick(matchInfo, matchPanel);
                };
            }
            return panel;
        }

        #endregion

        #region 辅助方法
        /// <summary>
        /// 获取当前发送模式（供 GameChatSender 调用）
        /// </summary>
        public bool GetSendMode()
        {
            return rbModeCustom?.Checked ?? false;
        }

        /// <summary>
        /// 获取自定义发送内容（供 GameChatSender 调用）
        /// </summary>
        public string GetCustomSendContent()
        {
            return txtCustomContent?.Text?.Trim() ?? "";
        }

        private async Task<Dictionary<string, RankedStats>> GetRankedStatsAsync(string puuid)
        {
            if (string.IsNullOrEmpty(puuid))
            {
                return new Dictionary<string, RankedStats>();
            }

            var rankedJson = await _lcu.GetCurrentRankedStatsAsync(puuid);
            return RankedStats.FromJson(rankedJson) ?? new Dictionary<string, RankedStats>();
        }

        private string GetPrivacyStatus(JObject summoner)
        {
            return League.Models.PlayerPrivacy.Describe(summoner);
        }

        // 为消息发送提供当前Puuid
        public string GetCurrentPuuid()
        {
            return Globals.CurrentPuuid;
        }

        /// <summary>
        /// 读取预选列表配置（异步，避免阻塞 UI 线程）；关闭预选窗口后清除缓存重新读取。
        /// </summary>
        public async Task<PreliminaryConfig?> GetPreliminaryConfigAsync()
        {
            if (_preliminaryConfig != null)
            {
                return _preliminaryConfig;
            }

            try
            {
                // Use the same persistent settings as the settings page, regardless of launch directory.
                var config = await Task.Run(LeagueConfigManager.Load);
                _preliminaryConfig = config?.Preliminary ?? new PreliminaryConfig();
            }
            catch (Exception ex)
                when (ex is IOException or UnauthorizedAccessException or Newtonsoft.Json.JsonException)
            {
                AppLog.Shared.Warn(LogCategory.Ui, "[自动预选] 读取配置异常", ex);
                _preliminaryConfig = new PreliminaryConfig();
            }

            return _preliminaryConfig;
        }
        #endregion

        #region 自动化操作事件处理方法
        private void imageTabControl1_SelectedIndexChanged(object sender, EventArgs e)
        {
            _uiManager!.HandleTabSelectionChanged(imageTabControl1.SelectedIndex, _tab1Poller);
            if (imageTabControl1.SelectedTab == tabPage1 && _matchTabContent != null)
            {
                _ = _matchTabContent.RefreshSelectedNewestAsync();
            }
        }

        /// <summary>
        /// 打开英雄预选配置面板
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void lkbPreliminary_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            if (!_uiManager!.LcuReady)
            {
                MessageBox.Show(
                    "请先登录英雄联盟客户端并等待连接成功！",
                    "客户端未连接",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning
                );
                return;
            }

            using (Preliminary pre = new Preliminary(_appConfig!, new LcuPreliminarySource(_resources))) // 传入主配置实例
            {
                pre.Owner = this; // 重要！这样 Preliminary_FormClosing 里能找到 mainForm
                pre.ShowDialog();
            }

            _preliminaryConfig = null; // 清除缓存，下次自动预选会重新读取最新
            Debug.WriteLine("[自动预选] 预选配置已修改，缓存已清除");
        }

        /// <summary>
        /// 浏览已有英雄 + 为每英雄选默认皮肤
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void labChampionSkinBrowser_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            if (!_uiManager!.LcuReady)
            {
                MessageBox.Show(
                    "请先登录英雄联盟客户端并等待连接成功！",
                    "客户端未连接",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning
                );
                return;
            }

            using var form = new League.ChampionSkin.ChampionSkinBrowser(
                _appConfig!,
                new LcuSkinBrowserSource(_lcu, _resources)
            );
            form.Owner = this;
            form.ShowDialog();
        }

        private void ModeCheckBox_CheckedChanged(object sender, EventArgs e)
        {
            if (_appConfig == null)
            {
                return;
            }

            _appConfig.EnablePreliminaryInNormal = chkNormal.Checked; // 匹配
            _appConfig.EnablePreliminaryInRanked = chkRanked.Checked; // 排位，单双/灵活
            _appConfig.EnablePreliminaryInAram = chkAram.Checked; // 大乱斗
            _appConfig.EnablePreliminaryInNexusBlitz = chkNexus.Checked; // 海克斯乱斗
            _appConfig.EnablePreliminaryInUrf = chkUrf.Checked; // 无限乱斗
            _appConfig.EnablePreliminaryInPickUrf = chkPickUrf.Checked; // 无限火力

            SaveAppConfig(); // 立即保存到 LeagueConfig.json

            Debug.WriteLine("[自动预选模式] 配置已更新并保存");
        }

        /// <summary>
        /// 自动接受对局
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void AutoAccept_CheckedChanged(object sender, EventArgs e)
        {
            SaveAutoAcceptConfig();
        }

        /// <summary>
        /// 自动接受对局延时设置
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void cboAutoAcceptDelay_SelectedIndexChanged(object sender, EventArgs e)
        {
            SaveAutoAcceptConfig();
        }

        /// <summary>
        /// 保存自动接受对局与对局接受延时时间
        /// </summary>
        private void SaveAutoAcceptConfig()
        {
            if (_appConfig == null)
            {
                return;
            }

            _appConfig.EnableAutoAcceptQueue = chkAutoAccept.Checked;

            SaveAppConfig();
            Debug.WriteLine(
                $"[自动接受] 开关={_appConfig.EnableAutoAcceptQueue}, 延迟={_appConfig.AutoAcceptDelaySeconds}秒"
            );
        }

        /// <summary>
        /// 设置发送消息是战绩，还是自定义消息
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void SendMode_CheckedChanged(object sender, EventArgs e)
        {
            if (rbModeCustom == null || txtCustomContent == null || _appConfig == null)
            {
                return;
            }

            // 联动控制文本框的显示与隐藏
            txtCustomContent.Visible = rbModeCustom.Checked;

            // 更新配置对象：如果是勾选了自定义，存2，否则存1
            _appConfig.SendMode = rbModeCustom.Checked ? 2 : 1;

            // 顺便联动切换文本框的显示隐藏
            txtCustomContent.Visible = rbModeCustom.Checked;

            // 存盘
            SaveAppConfig();
        }

        /// <summary>
        /// 自定义消息配置自动保存
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void TxtCustomContent_Leave(object sender, EventArgs e)
        {
            if (txtCustomContent == null || _appConfig == null)
            {
                return;
            }

            // 将当前文本框的内容同步到配置中
            _appConfig.CustomSendContent = txtCustomContent.Text;

            // 存盘
            SaveAppConfig();
        }

        /// <summary>
        /// 发送战绩时是否隐藏自己
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void HideSelf_CheckedChanged(object sender, EventArgs e)
        {
            if (_appConfig == null)
            {
                return;
            }

            _appConfig.HideSelfWhenSending = chkHideSelf.Checked;
            SaveAppConfig();
            Debug.WriteLine($"[发送配置] 隐藏自己 已更新: {_appConfig.HideSelfWhenSending}");
        }

        /// <summary>
        /// 发送战绩时是否使用英雄名称
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void UseChampionName_CheckedChanged(object sender, EventArgs e)
        {
            if (_appConfig == null)
            {
                return;
            }

            _appConfig.UseChampionNameWhenSending = chkUseChampionName.Checked;
            SaveAppConfig();
            Debug.WriteLine($"[发送配置] 使用英雄名称 已更新: {_appConfig.UseChampionNameWhenSending}");
        }

        /// <summary>
        /// 游戏结束时是否跳过点赞界面
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ChkSkipHonor_CheckedChanged(object? sender, EventArgs e)
        {
            if (_appConfig == null)
            {
                return;
            }

            _appConfig.EnableSkipHonor = chkSkipHonor.Checked;
            SaveAppConfig();
            Debug.WriteLine($"[游戏结束配置] 跳过点赞界面 已更新: {_appConfig.EnableSkipHonor}");
        }

        /// <summary>
        /// 游戏结束时是否跳过结算界面
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ChkSkipEndOfGameStats_CheckedChanged(object? sender, EventArgs e)
        {
            if (_appConfig == null)
            {
                return;
            }

            _appConfig.EnableSkipEndOfGameStats = chkSkipEndOfGameStats.Checked;
            SaveAppConfig();
            Debug.WriteLine($"[游戏结束配置] 跳过结算界面 已更新: {_appConfig.EnableSkipEndOfGameStats}");
        }

        /// <summary>
        /// 是否自动配置英雄皮肤
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void chkAutoSkinSelect_CheckedChanged(object? sender, EventArgs e)
        {
            if (_appConfig == null)
            {
                return;
            }

            _appConfig.EnableAutoSkinSelect = chkAutoSkinSelect.Checked;
            SaveAppConfig();
            Debug.WriteLine($"[英雄皮肤自动配置] 自动配置皮肤 已更新: {_appConfig.EnableAutoSkinSelect}");
        }

        #endregion

        #region 静态全局类
        public static class Globals
        {
            public static string? CurrGameMod;

            // 当前玩家的 PUUID 和名称总是一起换：读到的一对不会一半属于上一个账号。
            private sealed record PlayerIdentity(string? Puuid, string? Name);

            private static volatile PlayerIdentity _currentPlayer = new(null, null);

            public static string? CurrentPuuid
            {
                get => _currentPlayer.Puuid;
                set => _currentPlayer = _currentPlayer with { Puuid = value };
            }

            /// <summary>纯 displayName（不带 #）。</summary>
            public static string? CurrentSummonerName
            {
                get => _currentPlayer.Name;
                set => _currentPlayer = _currentPlayer with { Name = value };
            }

            public static void SetCurrentSummoner(string? puuid, string? name) =>
                _currentPlayer = new PlayerIdentity(puuid, name);

            // 新增这行：全局保存 WebSocket 客户端
            //public static LcuWebSocketClient? WsClient;
        }
        #endregion

        #region 窗体UI事件方法

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (_matchTabContent != null)
            {
                _matchTabContent.CleanupAllTabs(isFormClosing: true);
            }

            _gameFlowWatcher?.StopGameflowWatcher();
            _lcuPoller?.Stop();
            _tab1Poller?.Stop();

            // 卸载热键钩子
            // Stop first: closing work on the UI thread is not a hang worth reporting.
            StopHangMonitor();
            _hotkeyManager?.Dispose();
            _loadingOverlay?.Dispose();

            base.OnFormClosing(e);

            _playerCardManager?.Dispose();
        }

        private void lk_GitPro_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            lk_GitPro.LinkVisited = true;

            // 直接使用 LinkLabel 的 Text 作为 URL
            string url = lk_GitPro.Text;

            try
            {
                System.Diagnostics.Process.Start(
                    new System.Diagnostics.ProcessStartInfo { FileName = url, UseShellExecute = true }
                );
            }
            catch (Exception ex)
            {
                MessageBox.Show($"无法打开链接：{ex.Message}", "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        // 添加第二个 LinkLabel 控件（假设命名为 lk_QQGroup）
        private void lk_QQGroup_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            string groupNumber = lk_QQGroup.Text; // 例如：123456789

            string url =
                $"http://qm.qq.com/cgi-bin/qm/qr?_wv=1027&k=D6PkzL9J67rjSKOFjH7FuLBNFlsE_GVe&authKey=tms7jm6kh844bBlq0fx4y3lUbHhwssJ75XbuvJK%2BBALqEKiua0%2FMG%2BXCyQSLDMvU&noverify=0&group_code={groupNumber}";

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo
                {
                    FileName = url,
                    UseShellExecute = true, // ← 关键！必须设为 true
                    Verb = "open",
                };

                Process.Start(psi);
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开QQ群失败：\n" + ex.Message + "\n\n请确认已安装QQ客户端并登录！");
            }
        }

        /// <summary>
        /// 重启客户端界面（不退出登录）
        /// 适用于：选人卡住、大厅加载不全、按钮点不动等情况
        /// </summary>
        private async void btnRestartUx_Click(object sender, EventArgs e)
        {
            if (_clientUtility == null)
            {
                MessageBox.Show("工具未初始化", "提示");
                return;
            }

            btnRestartUx.Enabled = false;
            try
            {
                var (ok, msg) = await _clientUtility.RestartUxAsync();
                // 游戏内会直接返回说明文字；其它情况可按需弹窗
                MessageBox.Show(
                    msg,
                    "重启界面",
                    MessageBoxButtons.OK,
                    ok ? MessageBoxIcon.Information : MessageBoxIcon.Warning
                );
            }
            finally
            {
                btnRestartUx.Enabled = true;
            }
        }

        /// <summary>
        /// 强制结束所有相关客户端进程（解决残留进程问题）
        /// </summary>
        private void btnCloseClients_Click(object sender, EventArgs e)
        {
            if (_clientUtility == null)
            {
                _clientUtility = new ClientUtilityService(_lcu);
            }

            if (
                MessageBox.Show(
                    "确定强制关闭所有客户端相关进程吗？\n"
                        + "会结束 LeagueClient / LeagueClientUx 等（不依赖是否已登录 LCU）。",
                    "确认关闭客户端",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question
                ) != DialogResult.Yes
            )
            {
                return;
            }

            btnCloseClients.Enabled = false;
            try
            {
                var (anyKilled, msg) = _clientUtility.CloseAllClients();
                MessageBox.Show(
                    msg,
                    "关闭客户端",
                    MessageBoxButtons.OK,
                    anyKilled ? MessageBoxIcon.Information : MessageBoxIcon.Warning
                );
            }
            finally
            {
                btnCloseClients.Enabled = true;
            }
        }

        #endregion
    }
}
