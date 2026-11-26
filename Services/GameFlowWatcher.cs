using System.Diagnostics;
using League.Clients;
using League.Infrastructure;
using League.Managers;
using League.Parsers;
using League.UIState;
using static League.FormMain;

namespace League.Services
{
    /// <summary>
    /// 游戏流程协调者（精简版）
    /// </summary>
    public class GameFlowWatcher
    {
        private readonly IGameFlowHost _host;
        private readonly FormUiStateManager _uiManager;
        private readonly PlayerCardManager _cardManager;
        private readonly MatchQueryProcessor _matchQueryProcessor;

        // 新分离的服务
        private readonly GameFlowPhaseMonitor _phaseMonitor;
        private readonly AutoQueueAccepter _autoAccepter;
        private readonly AutoPickService _autoPickService;
        private readonly TeamCardDisplayService _cardDisplayService;
        private readonly GameEndCleanupService _cleanupService;
        private readonly EndOfGamePanelLauncher _endOfGamePanel;

        private CancellationTokenSource? _watcherCts;

        /// <summary>
        /// The game's clock, kept apart from the client connection: it keeps counting when the client or the game is
        /// closed mid-match, so stopping the watcher does not stop it.
        /// </summary>
        public GameTimerService GameTimer { get; }

        /// <summary>The champions of the latest champion select, for the strip above the teams.</summary>
        public Models.ChampSelectRecord ChampSelect => _cardDisplayService.ChampSelect;

        public GameFlowWatcher(
            IGameFlowHost host,
            FormUiStateManager uiManager,
            PlayerCardManager cardManager,
            MatchQueryProcessor matchQueryProcessor,
            LcuSession lcu,
            ResourceLoading resources,
            GameTimerService? gameTimer = null
        )
        {
            GameTimer = gameTimer ?? new GameTimerService();
            _host = host;
            _uiManager = uiManager;
            _cardManager = cardManager;
            _matchQueryProcessor = matchQueryProcessor;

            // 初始化各服务
            _phaseMonitor = new GameFlowPhaseMonitor(lcu);
            _autoAccepter = new AutoQueueAccepter(host, lcu);
            _autoPickService = new AutoPickService(host, lcu);
            _cardDisplayService = new TeamCardDisplayService(host, cardManager, lcu, resources);
            _cleanupService = new GameEndCleanupService(host, cardManager, uiManager, lcu);
            _endOfGamePanel = new EndOfGamePanelLauncher(
                host.Window,
                new EndOfGameSummaryService(() => lcu?.Client),
                Clients.ChampionMasteryService.Shared,
                championId => resources.GetChampionIconAsync(championId)
            );

            // 订阅阶段变化事件
            _phaseMonitor.PhaseChanged += OnGameflowPhaseChanged;
            // 订阅断线事件,调用主窗体的重连逻辑
            _phaseMonitor.OnLcuDisconnected += HandleLcuDisconnected;
        }

        #region 启动与停止
        public async void StartGameflowWatcher()
        {
            if (!_uiManager.LcuReady)
            {
                return;
            }

            _watcherCts = new CancellationTokenSource();

            // 确保旧的已停止
            _phaseMonitor.Stop();
            _autoPickService.Stop();
            await _phaseMonitor.StartMonitoringAsync(_watcherCts.Token);
        }

        public void StopGameflowWatcher()
        {
            _watcherCts?.Cancel();
            _watcherCts?.Dispose();
            _watcherCts = null;

            _phaseMonitor.Stop();

            _autoPickService.Stop();
            _cleanupService.Cleanup();
            _cardDisplayService.ClearSnapshots();
            _endOfGamePanel.Close();
        }

        // <summary>
        /// LCU 断开连接处理
        /// </summary>
        private void HandleLcuDisconnected()
        {
            _autoAccepter.Reset();
            // Same key as the connection check, so the next successful connection is logged again.
            AppLog.Shared.State(LogCategory.Connection, "lcu-api", "客户端连接断开，重新开始检测");

            _uiManager.LcuReady = false;
            _uiManager.IsGame = false;
            _uiManager.SetLcuUiState(false, false);

            // 清理当前监听
            _phaseMonitor.Stop();
            _autoPickService.Stop();

            _cardDisplayService.ClearSnapshots();

            // 通知主窗体重新启动等待连接的轮询
            _host.StartLcuConnectPolling();
        }
        #endregion

        /// <summary>
        /// 核心：游戏阶段变化时分发处理
        /// </summary>
        /// <summary>最近一次收到的游戏阶段，供卡顿记录和诊断报告说明当时在做什么。</summary>
        public string CurrentPhase { get; private set; } = "未知";

        public async Task OnGameflowPhaseChanged(string phase, string? previousPhase)
        {
            // The timeline that ties every other log line to what the player was doing at the time.
            AppLog.Shared.Info(LogCategory.Game, $"游戏阶段 {previousPhase ?? "无"} → {phase}");
            CurrentPhase = phase;
            GameTimer.OnPhase(phase);
            if (
                (phase is "EndOfGame" or "PreEndOfGame" or "WaitingForStats")
                && (previousPhase is "GameStart" or "InProgress" or "Reconnect")
            )
            {
                Clients.ChampionMasteryService.Shared.Invalidate(_host.GetCurrentPuuid() ?? "");
            }

            if (phase != "ReadyCheck")
            {
                _autoAccepter.Reset();
            }

            try
            {
                // 🔥 最重要的调试日志
                Debug.WriteLine(
                    $"[Phase Changed] {previousPhase ?? "null"} → {phase} | 时间: {DateTime.Now:HH:mm:ss.fff}"
                );

                switch (phase)
                {
                    case "Matchmaking":
                    case "ReadyCheck":
                        await HandleQueuePhase(phase);
                        break;

                    case "ChampSelect":
                        await HandleChampSelectStart();
                        break;

                    case "InProgress":
                        await HandleGameInProgress();
                        break;

                    // 🔥 扩大触发范围 + 放宽 previousPhase 条件
                    case "EndOfGame":
                    case "PreEndOfGame":
                    case "WaitingForStats":
                        _autoPickService.Stop();
                        _cardDisplayService.ClearSnapshots();
                        Debug.WriteLine($"[GameEnd Trigger] 检测到结束阶段: {phase}, previous={previousPhase}");
                        int queueId = int.TryParse(_host.GameMode, out int parsedQueue) ? parsedQueue : 0;
                        await HandleGameEnd(previousPhase); // 即使 previousPhase 为空也尝试处理
                        // 游戏一结束就打开面板，每局一次；赛后点赞界面可能停留近一分钟，不等结算界面。
                        if (
                            previousPhase is "GameStart" or "InProgress" or "Reconnect"
                            && _host.GetAppConfig()?.EnableEndOfGamePanel == true
                        )
                        {
                            _ = _endOfGamePanel.ShowAsync(queueId, _host.GetCurrentPuuid());
                        }
                        break;
                    case "Lobby":
                    case "None":
                        _autoPickService.Stop();
                        _cardDisplayService.ClearSnapshots();
                        if (_cleanupService.ShouldReturnToLobby())
                        {
                            Debug.WriteLine($"[Lobby] 检测到刚结束游戏，开始返回模式 {_host.GameMode}");

                            await _cleanupService.ReturnToSpecificLobbyAsync();
                        }
                        break;
                }
            }
            catch (Exception ex)
            {
                AppLog.Shared.Warn(LogCategory.Game, "[GameFlowWatcher] 阶段处理异常", ex);
            }
        }

        private async Task HandleQueuePhase(string phase)
        {
            _endOfGamePanel.Close();
            _autoPickService.Stop();
            _cardDisplayService.ClearSnapshots();
            _uiManager.IsGame = false;
            _cardDisplayService.ChampSelect.Reset();
            _cardManager.ClearAllCaches();
            _cardManager.ClearGameState();
            _matchQueryProcessor.ClearPlayerMatchCache();
            _cleanupService.Reset();

            // 🔥 重置自动接受状态
            _autoAccepter.Reset();

            // 验证是否自动接受对局，以及接受对局延时时间
            if (phase == "ReadyCheck" && _host.GetAppConfig()?.EnableAutoAcceptQueue == true)
            {
                int delay = _host.GetAppConfig()?.AutoAcceptDelaySeconds ?? 0;
                // 只允许 0 / 5 / 10，防止配置被改乱
                if (delay != 5 && delay != 10)
                {
                    delay = 0;
                }

                _ = _autoAccepter.TryAcceptAsync(delay);
            }

            _host.ShowLobbyTab(() => _uiManager.SetLcuUiState(_uiManager.LcuReady, false));
        }

        private async Task HandleChampSelectStart()
        {
            _endOfGamePanel.Close();
            _autoPickService.Stop();
            _uiManager.IsGame = true;
            await _cardDisplayService.EnterChampSelectAsync();

            // 🔥 重要：同时启动卡片更新和自动抢英雄
            _autoPickService.StartChampSelectMonitoring(_cardDisplayService);
        }

        private Task HandleGameInProgress()
        {
            _uiManager.IsGame = true;
            _autoPickService.Stop();
            _cardDisplayService.StartGameSessionLoad();
            return Task.CompletedTask;
        }

        private async Task HandleGameEnd(string? previousPhase)
        {
            Debug.WriteLine($"[HandleGameEnd] 被调用 | previousPhase={previousPhase}");

            // 更宽松的判断逻辑（兼容各种跳变情况）
            bool shouldHandle =
                previousPhase == "InProgress"
                || previousPhase == "WaitingForStats"
                || previousPhase == "ChampSelect"
                || previousPhase == "EndOfGame"
                || previousPhase == "PreEndOfGame";

            if (shouldHandle)
            {
                // 给游戏结束打一个标记
                if (!string.IsNullOrEmpty(_host.GameMode))
                {
                    _cleanupService.MarkGameJustEnded();

                    Debug.WriteLine($"[HandleGameEnd] 已标记游戏结束，等待Lobby后返回模式 {_host.GameMode}");
                }

                await _cleanupService.HandleGameEndAsync(previousPhase);
                _autoAccepter.Reset();
                _autoPickService.Reset();
            }
            else
            {
                Debug.WriteLine($"[HandleGameEnd] 条件不满足，跳过处理");
            }
        }

        public void ClearGameState()
        {
            _cardDisplayService.ClearSnapshots();
            _cardManager.ClearGameState();
        }
    }
}
