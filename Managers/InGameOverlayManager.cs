using System.Globalization;
using System.Runtime.InteropServices;
using League.Clients;
using League.Controls;
using League.Infrastructure;
using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Managers;

/// <summary>
/// Standalone borderless in-game overlay manager (floating orb, 3-tab tactical drawer, and
/// click-through Hextech augment win-rate badges). Independent of Game Bar.
/// </summary>
internal sealed partial class InGameOverlayManager : IDisposable
{
    private const int FirstMayhemAugment = 1000;
    private const int HighGoldThreshold = 1800;

    private readonly FormMain _owner;
    private readonly LcuSession _lcu;
    private readonly ResourceLoading _resources;
    private readonly LoadingOverlayManager? _loadingOverlay;
    private readonly LiveMatchClient _live = new();
    private readonly AramMetaClient _aramMeta;
    private readonly InGameOverlayBallForm _ball = new();
    private readonly InGameOverlayDrawerForm _drawer = new();
    private readonly InGameAugmentOverlayForm _augmentOverlay = new();
    private readonly InGameWaveStripForm _waveStrip = new();
    private readonly InGameAugmentWatcher _augmentWatcher = new();
    private readonly InGameSummonerTimers _summonerTimers = new();
    private readonly OverlayFullscreenGuard _fullscreenGuard = new();
    private readonly Dictionary<int, string> _controlSummaries = new();
    private readonly HashSet<int> _controlLoading = new();
    private readonly System.Windows.Forms.Timer _followTimer = new() { Interval = 300 };
    private readonly System.Windows.Forms.Timer _liveTimer = new() { Interval = 2000 };
    private readonly System.Windows.Forms.Timer _watchTimer = new() { Interval = 650 };
    private readonly System.Windows.Forms.Timer _timerTick = new() { Interval = 1000 };
    private readonly CancellationTokenSource _life = new();

    private OverlaySharedSnapshot _sharedSnapshot = OverlaySharedSnapshot.Empty;
    private AugmentCardLayout? _augmentLayout;
    private ITextRecognizer? _recognizer;
    private bool _recognizerChecked;
    private AugmentNameMatcher? _matcher;
    private int _matcherCount;
    private AramMetaPage? _cachedMetaPage;
    private int _cachedMetaChampionId;
    private LiveMatchSnapshot? _lastLiveSnapshot;
    private long _lastLiveTick;
    private InGameOverlayDrawerState _state = InGameOverlayDrawerState.Empty;
    private Size _activeBadgeFrame;
    private Rectangle _lastGameBounds;
    private bool _drawerOpen;
    private bool _pollingLive;
    private bool _scanning;
    private readonly ChatHistoryAiService _chatHistoryAi = new();
    private bool _scanningChatHistory;
    private bool _runningChatAi;
    private bool _watching;
    private bool _sendingChat;
    private bool _disposed;
    private int _prefetchedChampionId;

    public InGameOverlayManager(
        FormMain owner,
        LcuSession lcu,
        ResourceLoading resources,
        LoadingOverlayManager? loadingOverlay = null
    )
    {
        _owner = owner;
        _lcu = lcu;
        _resources = resources;
        _loadingOverlay = loadingOverlay;
        _aramMeta = new AramMetaClient(cacheLifetime: () =>
            TimeSpan.FromMinutes(Math.Clamp(_owner.GetAppConfig()?.AramMetaCacheMinutes ?? 1440, 1, 10080))
        );

        _ball.ToggleDrawerRequested += (_, _) => ToggleDrawer();
        _ball.ScanAugmentsRequested += (_, _) => _ = ScanAugmentsAsync();
        _ball.PositionCommitted += OnBallPositionCommitted;

        _drawer.ScanAugmentsRequested += (_, _) => _ = ScanAugmentsAsync();
        _drawer.ClearBadgesRequested += (_, _) => ClearActiveBadges();
        _drawer.SendAugmentsRequested += (_, _) => _ = SendAugmentsToChatAsync();
        _drawer.SummonerSpellClicked += OnSummonerSpellClicked;
        _drawer.SendTimersRequested += (_, _) => _ = SendTimersToChatAsync();
        _drawer.ClearTimersRequested += (_, _) => ClearSummonerTimers();
        _drawer.QuickChatRequested += (kind, scope) => _ = SendQuickChatAsync(kind, scope);
        _drawer.ChatDecomposeCycleRequested += (_, _) => CycleChatDecomposeMode();
        _drawer.ChatDecomposeNoteChanged += UpdateChatStatus;
        _drawer.ScanChatHistoryRequested += (_, _) => _ = ScanChatHistoryAsync(incremental: false);
        _drawer.IncrementalScanChatHistoryRequested += (_, _) => _ = ScanChatHistoryAsync(incremental: true);
        _drawer.AiSuggestRepliesRequested += (_, req) => _ = RunAiSuggestRepliesAsync(req.Entries, req.Instruction);
        _drawer.ChatHistoryDebugCaptureToggleRequested += (_, _) => ToggleChatHistoryDebugCapture();
        _drawer.OpenChatHistoryDebugFolderRequested += (_, _) => OpenChatHistoryDebugFolder();
        _drawer.CustomInputFocusChanged += OnDrawerInputFocusChanged;
        _drawer.CustomInputSendRequested += text => _ = SendDrawerCustomInputAsync(text);
        _drawer.CloseRequested += (_, _) => CloseDrawer();
        InitializeVoiceAndWaveStrip();
        InitializeFullPanel();

        _followTimer.Tick += (_, _) => SyncWindowVisibility();
        _liveTimer.Tick += (_, _) => _ = PollLiveAsync();
        _watchTimer.Tick += (_, _) => _ = WatchAugmentsAsync();
        _timerTick.Tick += (_, _) => RefreshCountdownView();
        _followTimer.Start();
        _liveTimer.Start();
        _watchTimer.Start();
        _timerTick.Start();

        if (_loadingOverlay != null)
        {
            _loadingOverlay.SharedSnapshotUpdated += OnSharedSnapshotUpdated;
            if (_loadingOverlay.CurrentSharedSnapshot.Revision > 0)
            {
                OnSharedSnapshotUpdated(_loadingOverlay.CurrentSharedSnapshot);
            }
        }
    }

    private bool Enabled => _owner.GetAppConfig()?.EnableInGameOverlay ?? true;

    private ChatDecomposeMode ChatDecomposeMode =>
        ChatTextDecomposer.ParseMode(_owner.GetAppConfig()?.OverlayChatDecomposeMode);

    private bool SaveChatHistoryDebugCaptures => _owner.GetAppConfig()?.SaveChatHistoryDebugCaptures ?? false;

    private double EstimatedGameTime =>
        _lastLiveSnapshot == null
            ? _state.GameTimeSeconds
            : _lastLiveSnapshot.Time + Math.Max(0, (Environment.TickCount64 - _lastLiveTick) / 1000.0);

    private void ToggleDrawer()
    {
        if (_fullPanelOpen)
        {
            _fullPanelOpen = false;
            if (_fullPanel is { Visible: true })
            {
                _fullPanel.SetTemporaryActivation(false);
                _fullPanel.Hide();
            }

            SyncWindowVisibility();
            return;
        }

        _drawerOpen = !_drawerOpen;
        SyncWindowVisibility();
    }

    private void CloseDrawer()
    {
        if (!_drawerOpen)
        {
            return;
        }

        _drawerOpen = false;
        _drawer.SetTemporaryActivation(false);
        if (_drawer.Visible)
        {
            _drawer.Hide();
        }

        SyncWindowVisibility();
    }

    private void ClearActiveBadges(string? statusMessage = null)
    {
        _augmentWatcher.Clear();
        if (_augmentOverlay.Visible)
        {
            _augmentOverlay.Hide();
        }

        if (!string.IsNullOrEmpty(statusMessage))
        {
            _state = _state with { ScanStatus = statusMessage };
        }

        PublishDrawerState();
    }

    private void OnSummonerSpellClicked(string playerKey, int slot, double cooldownSeconds)
    {
        double now = EstimatedGameTime;
        _summonerTimers.Toggle(playerKey, slot, now, cooldownSeconds);
        RefreshEnemyRowsAndPublish(now);
    }

    private void ClearSummonerTimers()
    {
        _summonerTimers.Clear();
        RefreshEnemyRowsAndPublish(EstimatedGameTime);
    }

    private void RefreshCountdownView()
    {
        if (_disposed || _lastLiveSnapshot == null)
        {
            return;
        }

        double now = EstimatedGameTime;
        if (_drawerOpen && _summonerTimers.HasActiveTimers(now))
        {
            RefreshEnemyRowsAndPublish(now);
        }

        if (WaveStripEnabled && _waveStrip.Visible)
        {
            PublishWaveStripState();
        }

        if (_fullPanelOpen && _fullPanel is { Visible: true })
        {
            RefreshFullPanelCountdowns();
        }
    }

    private void RefreshEnemyRowsAndPublish(double gameTime)
    {
        if (_lastLiveSnapshot == null)
        {
            PublishDrawerState();
            return;
        }

        var self = _lastLiveSnapshot.Players.FirstOrDefault(p => p.Self);
        if (self == null)
        {
            PublishDrawerState();
            return;
        }

        var enemies = BuildEnemyRows(_lastLiveSnapshot, self.Team, gameTime);
        _state = _state with { GameTimeSeconds = gameTime, Enemies = enemies };
        PublishDrawerState();
    }

    private void PublishDrawerState()
    {
        if (_disposed || _drawer.IsDisposed)
        {
            return;
        }

        bool hasTimers = _summonerTimers.HasActiveTimers(EstimatedGameTime);
        _drawer.ApplyState(_state, _augmentWatcher.HasActiveBadges, hasTimers);
        _drawer.ApplyOverlayExtras(
            WaveStripEnabled,
            _voiceState,
            _loadingOverlay?.CurrentSoundSettings ?? ControlSettings.Default,
            _loadingOverlay?.RespawnSoundEnabled ?? true,
            _chatAugments.Current,
            ChatDecomposeMode
        );
        _drawer.SetChatHistoryDebugCapture(SaveChatHistoryDebugCaptures);
    }

    private async Task SendAugmentsToChatAsync()
    {
        string text = InGameOverlayDrawerState.BuildAugmentsChatMessage(_state.LastAugments, _state.ChampionName);
        if (string.IsNullOrWhiteSpace(text))
        {
            UpdateChatStatus("未发送：请先识别海克斯选卡。");
            return;
        }

        await SendChatLinesAsync([text], "海克斯胜率");
    }

    private async Task SendTimersToChatAsync()
    {
        string text = _summonerTimers.BuildChatSummary(_state.Enemies, EstimatedGameTime);
        if (string.IsNullOrWhiteSpace(text))
        {
            UpdateChatStatus("未发送：当前没有进行中的闪现/技能倒计时。");
            return;
        }

        await SendChatLinesAsync([text], "敌方技能冷却");
    }

    private async Task SendQuickChatAsync(InGameQuickChatKind kind, InGameQuickChatScope scope)
    {
        if (kind == InGameQuickChatKind.Augments)
        {
            await SendAugmentsToChatAsync();
            return;
        }

        if (kind == InGameQuickChatKind.Summoners)
        {
            await SendTimersToChatAsync();
            return;
        }

        if (kind == InGameQuickChatKind.Custom)
        {
            await SendCustomMessageToChatAsync();
            return;
        }

        if (_loadingOverlay == null)
        {
            UpdateChatStatus("未发送：对局数据服务未就绪。");
            return;
        }

        var (overlayKind, targets, label) = InGameQuickChatCatalog.Resolve(kind, scope);
        if (string.IsNullOrEmpty(overlayKind))
        {
            UpdateChatStatus($"未发送：{label}暂无数据。");
            return;
        }

        if (!_loadingOverlay.TryBuildQuickChatMessages(overlayKind, targets, out var messages, out string error))
        {
            UpdateChatStatus(string.IsNullOrWhiteSpace(error) ? $"未发送：{label}暂无数据。" : error);
            return;
        }

        await SendChatLinesAsync(messages, label);
    }

    private async Task SendCustomMessageToChatAsync()
    {
        string raw = _owner.GetCustomSendContent();
        if (string.IsNullOrWhiteSpace(raw))
        {
            raw = _owner.GetAppConfig()?.CustomSendContent ?? string.Empty;
        }

        string[] lines = InGameQuickChatCatalog.SplitCustomLines(raw);
        if (lines.Length == 0)
        {
            UpdateChatStatus("未发送：请先在设置页填写自定义消息内容。");
            return;
        }

        IReadOnlyList<string> prepared = ChatTextDecomposer.Shared.TransformLines(
            lines,
            ChatDecomposeMode,
            ChatDecomposePreferenceStore.Shared
        );
        if (await SendChatLinesAsync(prepared, "自定义消息"))
        {
            UpdateChatStatus("已发：" + string.Join(" / ", prepared));
        }
    }

    private void CycleChatDecomposeMode()
    {
        ChatDecomposeMode next = ChatTextDecomposer.NextMode(ChatDecomposeMode);
        var config = _owner.GetAppConfig();
        if (config != null)
        {
            config.OverlayChatDecomposeMode = ChatTextDecomposer.FormatMode(next);
            _owner.SaveAppConfig();
        }

        string note = next switch
        {
            ChatDecomposeMode.Remembered =>
                $"拆字：记忆模式（已记 {ChatDecomposePreferenceStore.Shared.Count} 字；左键点字拆并记住，右键还原）",
            ChatDecomposeMode.All => "拆字：全拆模式（所有可拆字自动拆，左键可换拆法、右键还原）",
            _ => "拆字已关闭（原样发送）",
        };
        UpdateChatStatus(note);
    }

    private void OnDrawerInputFocusChanged(bool active)
    {
        if (_disposed || _drawer.IsDisposed)
        {
            return;
        }

        _drawer.SetTemporaryActivation(active);
        if (active)
        {
            if (_drawer.IsHandleCreated)
            {
                SetForegroundWindow(_drawer.Handle);
            }
        }
        else
        {
            RestoreGameForeground();
        }
    }

    private async Task SendDrawerCustomInputAsync(string text)
    {
        string[] lines = InGameQuickChatCatalog.SplitCustomLines(text);
        if (lines.Length == 0)
        {
            return;
        }

        OnDrawerInputFocusChanged(false);
        await WaitForGameForegroundAsync();
        bool sent = await SendChatLinesAsync(lines, "自定义消息");
        if (sent)
        {
            if (!string.IsNullOrEmpty(_voice.Current.Text))
            {
                _voice.ClearRecognizedText("消息已提交发送。");
            }

            UpdateChatStatus("已发：" + string.Join(" / ", lines));
        }
    }

    private async Task ScanChatHistoryAsync(bool incremental = false)
    {
        if (_disposed || _scanningChatHistory)
        {
            return;
        }

        IntPtr gameWindow = GameWindowCapture.FindGameWindow();
        if (gameWindow == IntPtr.Zero)
        {
            _drawer.ApplyChatHistory([], "未检测到运行中的游戏窗口。");
            return;
        }

        IReadOnlyList<string> existingLines = incremental ? _drawer.CurrentChatHistoryLines : [];
        IReadOnlyList<ChatHistoryEntry> existingEntries = incremental ? _drawer.CurrentChatHistoryEntries : [];
        bool effectiveIncremental = incremental && existingLines.Count > 0;

        _scanningChatHistory = true;
        _drawer.SetChatHistoryScanning(
            true,
            effectiveIncremental ? "正在准备增量抓取最新一页聊天…" : "正在准备提取聊天记录…"
        );
        try
        {
            var (recognizer, usingVlm, vlmLabel) = await GetOrCreateChatRecognizerAsync(_life.Token);
            if (_disposed || _drawer.IsDisposed)
            {
                return;
            }

            if (recognizer == null)
            {
                _drawer.ApplyChatHistory([], "离线中文 OCR 未就绪，无法提取聊天。");
                return;
            }

            _drawer.SetChatHistoryScanning(
                true,
                effectiveIncremental
                    ? (usingVlm ? $"正在增量抓取并用{vlmLabel}识图…" : "正在增量抓取最新一页聊天…")
                    : (usingVlm ? $"正在抓取截图并用{vlmLabel}识图…" : "正在准备翻页提取聊天…")
            );

            var scanner = new InGameChatHistoryScanner(recognizer);
            var (lines, error) = await scanner.ScanAsync(
                gameWindow,
                status =>
                {
                    if (!_disposed && !_drawer.IsDisposed)
                    {
                        _drawer.SetChatHistoryScanning(true, status);
                    }
                },
                saveDebugCaptures: SaveChatHistoryDebugCaptures,
                _life.Token,
                incremental: effectiveIncremental
            );

            if (_disposed || _drawer.IsDisposed)
            {
                return;
            }

            if (!string.IsNullOrEmpty(error))
            {
                _drawer.SetChatHistoryScanning(false, error);
                return;
            }

            if (effectiveIncremental)
            {
                IReadOnlyList<string> mergedRaw = InGameChatHistoryScanner.MergeIncremental(
                    existingLines,
                    lines,
                    out int addedCount
                );
                if (addedCount == 0)
                {
                    _drawer.SetChatHistoryScanning(false, $"暂无新增聊天（共 {existingEntries.Count} 条）。");
                    return;
                }

                string[] deltaLines = mergedRaw.Skip(existingLines.Count).ToArray();
                var combinedEntries = new List<ChatHistoryEntry>(existingEntries.Count + deltaLines.Length);
                combinedEntries.AddRange(existingEntries);
                combinedEntries.AddRange(ChatHistoryEntry.ParseLines(deltaLines));
                _drawer.ApplyChatHistoryEntries(
                    mergedRaw,
                    combinedEntries,
                    $"增量新增 {addedCount} 行（共 {combinedEntries.Count} 条）。"
                );
                if (!usingVlm && (_owner.GetAppConfig()?.ChatAiAutoClean ?? false))
                {
                    _ = RunAiCleanIncrementalDeltaAsync(mergedRaw, existingEntries, deltaLines);
                }

                return;
            }

            int maskedCount = lines.Count(InGameChatHistoryScanner.IsMaskedLine);
            string summary =
                lines.Count == 0
                    ? "未识别到聊天文字，请确认游戏内有聊天记录。"
                    : (
                        maskedCount > 0
                            ? $"共提取 {lines.Count} 行（含 {maskedCount} 行屏蔽），点任意行可复制。"
                            : $"共提取 {lines.Count} 行，点任意行可复制。"
                    );
            _drawer.ApplyChatHistory(lines, summary);
            if (!usingVlm && lines.Count > 0 && (_owner.GetAppConfig()?.ChatAiAutoClean ?? false))
            {
                _ = RunAiCleanChatHistoryAsync(lines);
            }
        }
        catch (OperationCanceledException)
        {
            // Disposing or cancelled.
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Ui, "局内聊天记录提取失败", ex);
            if (!_disposed && !_drawer.IsDisposed)
            {
                _drawer.SetChatHistoryScanning(false, "提取失败，请保持游戏在前台后重试。");
            }
        }
        finally
        {
            _scanningChatHistory = false;
        }
    }

    private async Task RunAiCleanIncrementalDeltaAsync(
        IReadOnlyList<string> mergedRaw,
        IReadOnlyList<ChatHistoryEntry> existingEntries,
        IReadOnlyList<string> deltaLines
    )
    {
        if (_disposed || _runningChatAi || deltaLines.Count == 0)
        {
            return;
        }

        _runningChatAi = true;
        _drawer.SetChatHistoryAiBusy(true, $"正在增量清洗新增的 {deltaLines.Count} 行…");
        try
        {
            ChatAiRequestOptions? options = await ResolveChatAiOptionsAsync(_life.Token);
            if (options == null)
            {
                _drawer.SetChatHistoryAiBusy(false, $"增量新增 {deltaLines.Count} 行（AI 清洗未开启）。");
                return;
            }

            IReadOnlyList<ChatHistoryEntry>? cleanedDelta = await _chatHistoryAi.CleanChatLinesAsync(
                deltaLines,
                options,
                _life.Token,
                BuildChatAiMatchContext()
            );
            if (_disposed || _drawer.IsDisposed || cleanedDelta == null || cleanedDelta.Count == 0)
            {
                return;
            }

            var combined = new List<ChatHistoryEntry>(existingEntries.Count + cleanedDelta.Count);
            combined.AddRange(existingEntries);
            combined.AddRange(cleanedDelta);
            _drawer.ApplyChatHistoryEntries(
                mergedRaw,
                combined,
                $"已增量清洗 {cleanedDelta.Count} 条新消息（共 {combined.Count} 条）。"
            );
        }
        catch (OperationCanceledException)
        {
            // Disposing or cancelled.
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Ui, "增量聊天 AI 清洗失败", ex);
            if (!_disposed && !_drawer.IsDisposed)
            {
                _drawer.SetChatHistoryAiBusy(false, $"增量清洗失败：{ex.Message}");
            }
        }
        finally
        {
            _runningChatAi = false;
        }
    }

    private async Task RunAiCleanChatHistoryAsync(IReadOnlyList<string> rawLines)
    {
        if (_disposed || _runningChatAi || rawLines.Count == 0)
        {
            return;
        }

        _runningChatAi = true;
        _drawer.SetChatHistoryAiBusy(true, "正在调用本地小模型清洗 JSON…");
        try
        {
            ChatAiRequestOptions? options = await ResolveChatAiOptionsAsync(_life.Token);
            if (options == null)
            {
                _drawer.SetChatHistoryAiBusy(false, "AI 清洗未开启，请在「消息发送」中配置。");
                return;
            }

            IReadOnlyList<ChatHistoryEntry>? cleaned = await _chatHistoryAi.CleanChatLinesAsync(
                rawLines,
                options,
                _life.Token,
                BuildChatAiMatchContext()
            );
            if (_disposed || _drawer.IsDisposed)
            {
                return;
            }

            if (cleaned == null || cleaned.Count == 0)
            {
                _drawer.SetChatHistoryAiBusy(false, "AI 未返回有效 JSON，保留规则解析结果。");
                return;
            }

            _drawer.ApplyStructuredChatHistory(cleaned, $"AI 已清洗并结构化 {cleaned.Count} 条消息。");
        }
        catch (OperationCanceledException)
        {
            // Disposing or cancelled.
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Ui, "局内聊天 AI 清洗失败", ex);
            if (!_disposed && !_drawer.IsDisposed)
            {
                _drawer.SetChatHistoryAiBusy(false, $"AI 清洗失败：{ex.Message}");
            }
        }
        finally
        {
            _runningChatAi = false;
        }
    }

    private async Task RunAiSuggestRepliesAsync(IReadOnlyList<ChatHistoryEntry> entries, string userInstruction)
    {
        if (_disposed || _runningChatAi || (entries.Count == 0 && string.IsNullOrWhiteSpace(userInstruction)))
        {
            return;
        }

        _runningChatAi = true;
        bool usingCloud = !string.IsNullOrWhiteSpace(_owner.GetAppConfig()?.ChatReplyEndpoint);
        _drawer.SetChatHistoryAiBusy(true, usingCloud ? "正在调用云端模型生成回复…" : "正在生成快捷回复建议…");
        try
        {
            ChatAiRequestOptions? options = await ResolveChatReplyOptionsAsync(_life.Token);
            if (options == null)
            {
                _drawer.SetChatHistoryAiBusy(false, "AI 回复未配置，请在「消息发送」中填写云端接口或开启本地模型。");
                return;
            }

            ChatAiMatchContext? matchContext = BuildChatAiMatchContext();
            var toolProvider = new LiveMatchReplyToolProvider(
                _state,
                _lastLiveSnapshot ?? _sharedSnapshot.LiveSnapshot,
                _sharedSnapshot,
                matchContext,
                entries
            );
            bool enableTools = _owner.GetAppConfig()?.ChatReplyEnableTools ?? true;
            IReadOnlyList<string> replies = await _chatHistoryAi.SuggestRepliesAsync(
                entries,
                options,
                _life.Token,
                matchContext,
                toolProvider,
                enableTools,
                userInstruction
            );
            if (_disposed || _drawer.IsDisposed)
            {
                return;
            }

            _drawer.ApplyChatReplySuggestions(
                replies,
                replies.Count > 0 ? "点下方建议回复直接填入发送框。" : "未生成有效回复建议。"
            );
        }
        catch (OperationCanceledException)
        {
            // Disposing or cancelled.
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Ui, "局内聊天回复建议生成失败", ex);
            if (!_disposed && !_drawer.IsDisposed)
            {
                _drawer.SetChatHistoryAiBusy(false, $"生成回复失败：{ex.Message}");
            }
        }
        finally
        {
            _runningChatAi = false;
        }
    }

    private async Task<ChatAiRequestOptions?> ResolveChatReplyOptionsAsync(CancellationToken token)
    {
        Models.LeagueConfig? config = _owner.GetAppConfig();
        string replyEndpoint = config?.ChatReplyEndpoint?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(replyEndpoint))
        {
            string replyModel = config?.ChatReplyModel?.Trim() ?? string.Empty;
            string replyKey = config?.ChatReplyApiKey?.Trim() ?? string.Empty;
            return new ChatAiRequestOptions(replyEndpoint, replyModel, replyKey, UseGpu: true);
        }

        return await ResolveChatAiOptionsAsync(token);
    }

    private sealed class LiveMatchReplyToolProvider(
        InGameOverlayDrawerState state,
        LiveMatchSnapshot? liveSnapshot,
        OverlaySharedSnapshot sharedSnapshot,
        ChatAiMatchContext? matchContext,
        IReadOnlyList<ChatHistoryEntry> entries
    ) : IChatReplyToolProvider
    {
        public string ExecuteTool(string toolName, string argumentsJson) =>
            toolName switch
            {
                "get_match_overview" => Newtonsoft.Json.JsonConvert.SerializeObject(
                    new
                    {
                        gameTime = state.GameTimeText,
                        selfChampion = state.ChampionName,
                        isDead = state.IsDead,
                        respawnSeconds = Math.Ceiling(state.RespawnSeconds),
                        score = state.ScoreText,
                        gold = state.GoldText,
                        nextCannon = state.NextCannonText,
                        nextItem = state.NextItemText,
                    }
                ),
                "get_scoreboard" => BuildScoreboardJson(),
                "get_match_intel" => BuildMatchIntelJson(),
                "get_enemy_status" => Newtonsoft.Json.JsonConvert.SerializeObject(
                    state.Enemies.Select(e => new
                    {
                        champion = e.ChampionName,
                        level = e.Level,
                        survivalTags = e.SurvivalTags,
                        control = e.ControlSummary,
                        spells = e.Spells.Select(s => new
                        {
                            name = s.ShortName,
                            onCooldown = s.OnCooldown,
                            remainingSeconds = Math.Ceiling(s.RemainingSeconds),
                        }),
                    })
                ),
                "get_recent_pings" => Newtonsoft.Json.JsonConvert.SerializeObject(
                    entries
                        .Where(e => e.Kind is ChatMessageKind.Ping or ChatMessageKind.System)
                        .TakeLast(10)
                        .Select(e => e.FormatPlainText())
                ),
                "get_team_roster" => Newtonsoft.Json.JsonConvert.SerializeObject(
                    new { allies = matchContext?.AllyChampions ?? [], enemies = matchContext?.EnemyChampions ?? [] }
                ),
                _ => "{\"error\":\"unknown_tool\"}",
            };

        private string BuildScoreboardJson()
        {
            LiveMatchPlayer[] players = liveSnapshot?.Players ?? [];
            if (players.Length == 0)
            {
                return "{\"players\":[]}";
            }

            string selfTeam = players.FirstOrDefault(p => p.Self)?.Team ?? string.Empty;
            int allyKills = players
                .Where(p => string.Equals(p.Team, selfTeam, StringComparison.OrdinalIgnoreCase))
                .Sum(p => p.Kills ?? 0);
            int enemyKills = players
                .Where(p => !string.Equals(p.Team, selfTeam, StringComparison.OrdinalIgnoreCase))
                .Sum(p => p.Kills ?? 0);

            return Newtonsoft.Json.JsonConvert.SerializeObject(
                new
                {
                    allyTotalKills = allyKills,
                    enemyTotalKills = enemyKills,
                    players = players.Select(p =>
                    {
                        bool isAlly = string.Equals(p.Team, selfTeam, StringComparison.OrdinalIgnoreCase);
                        int teamKills = isAlly ? allyKills : enemyKills;
                        string kp =
                            teamKills > 0 && p.Kills is int k && p.Assists is int a
                                ? $"{(int)Math.Round(Math.Clamp((k + a) * 100.0 / teamKills, 0, 100))}%"
                                : string.Empty;
                        string kda =
                            p.Kills is int kk && p.Deaths is int dd && p.Assists is int aa
                                ? $"{kk}/{dd}/{aa}"
                                : string.Empty;
                        string[] items = (p.Items ?? [])
                            .Where(i => !string.IsNullOrWhiteSpace(i.Name) && i.Price >= 400)
                            .Select(i => i.Name)
                            .Take(6)
                            .ToArray();
                        return new
                        {
                            side = isAlly ? "ally" : "enemy",
                            self = p.Self,
                            champion = string.IsNullOrWhiteSpace(p.ChampionName) ? p.ChampionAlias : p.ChampionName,
                            level = p.Level,
                            kda,
                            kp,
                            dead = p.IsDead,
                            respawnSeconds = p.IsDead ? (int)Math.Ceiling(p.RespawnTimer) : 0,
                            items,
                        };
                    }),
                }
            );
        }

        private string BuildMatchIntelJson() =>
            Newtonsoft.Json.JsonConvert.SerializeObject(
                new
                {
                    defenseSummary = state.DefenseSummary,
                    players = state.Roster.Select(r =>
                    {
                        string deathStreak =
                            sharedSnapshot.DeathStreaks.TryGetValue(r.PlayerKey, out var ds) && ds.Current is >= 2
                                ? $"连死{ds.Current}次"
                                : string.Empty;
                        return new
                        {
                            side = r.IsAlly ? "ally" : "enemy",
                            self = r.Self,
                            champion = r.ChampionName,
                            tier = r.TierText,
                            mastery = r.MasteryText,
                            party = r.PartySize >= 2 ? $"{r.PartySize}排" : string.Empty,
                            deathStreak,
                        };
                    }),
                    currentAugments = state.LastAugments.Select(a => $"{a.Name}({a.Headline})"),
                }
            );
    }

    private ChatAiMatchContext? BuildChatAiMatchContext()
    {
        if (_lastLiveSnapshot == null)
        {
            return null;
        }

        var self = _lastLiveSnapshot.Players.FirstOrDefault(p => p.Self);
        string selfTeam = self?.Team ?? string.Empty;
        var allies = new List<string>();
        var enemies = new List<string>();
        foreach (var player in _lastLiveSnapshot.Players)
        {
            string name = string.IsNullOrWhiteSpace(player.ChampionName) ? player.ChampionAlias : player.ChampionName;
            if (string.IsNullOrWhiteSpace(name))
            {
                continue;
            }

            if (string.Equals(player.Team, selfTeam, StringComparison.OrdinalIgnoreCase))
            {
                allies.Add(name);
            }
            else
            {
                enemies.Add(name);
            }
        }

        return new ChatAiMatchContext(_state.ChampionName, _state.GameTimeText, allies, enemies);
    }

    private async Task<ChatAiRequestOptions?> ResolveChatAiOptionsAsync(CancellationToken token)
    {
        Models.LeagueConfig? config = _owner.GetAppConfig();
        string backend = config?.ChatAiBackend ?? "llama-server";
        if (string.Equals(backend, "off", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string device = string.IsNullOrWhiteSpace(config?.ChatAiDevice) ? "gpu" : config.ChatAiDevice.Trim();
        bool useGpu = !string.Equals(device, "cpu", StringComparison.OrdinalIgnoreCase);
        string model = string.IsNullOrWhiteSpace(config?.ChatAiModel)
            ? LocalLlmManager.ModelPresets[0].FileName
            : config.ChatAiModel.Trim();

        if (string.Equals(backend, "llama-server", StringComparison.OrdinalIgnoreCase))
        {
            string endpoint = await LocalLlmManager.Shared.EnsureServerRunningAsync(model, device, token);
            return new ChatAiRequestOptions(endpoint, model, string.Empty, useGpu);
        }

        string remoteEndpoint = config?.ChatAiEndpoint?.Trim() ?? string.Empty;
        string apiKey = config?.ChatAiApiKey?.Trim() ?? string.Empty;
        return new ChatAiRequestOptions(remoteEndpoint, model, apiKey, useGpu);
    }

    private async Task<(ITextRecognizer? Recognizer, bool UsingVlm, string VlmLabel)> GetOrCreateChatRecognizerAsync(
        CancellationToken token
    )
    {
        Models.LeagueConfig? config = _owner.GetAppConfig();
        if (config?.ChatAiUseLocalVisionOcr ?? false)
        {
            string backend = config.ChatAiBackend ?? "llama-server";
            string model = string.IsNullOrWhiteSpace(config.ChatAiModel)
                ? LocalLlmManager.ModelPresets[0].FileName
                : config.ChatAiModel.Trim();
            if (
                string.Equals(backend, "llama-server", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrEmpty(LocalLlmManager.Shared.ResolveMmprojPath(model))
            )
            {
                _drawer.SetChatHistoryScanning(true, "正在启动本机视觉模型…");
                ChatAiRequestOptions? localOptions = await ResolveChatAiOptionsAsync(token);
                if (localOptions != null)
                {
                    return (
                        new VisionLlmTextRecognizer(_chatHistoryAi, localOptions, BuildChatAiMatchContext()),
                        true,
                        "本机视觉模型"
                    );
                }
            }
        }

        if (
            (config?.ChatAiUseCloudVisionOcr ?? false)
            && !string.IsNullOrWhiteSpace(config?.ChatReplyEndpoint)
            && !string.IsNullOrWhiteSpace(config?.ChatReplyModel)
        )
        {
            var options = new ChatAiRequestOptions(
                config.ChatReplyEndpoint.Trim(),
                config.ChatReplyModel.Trim(),
                config.ChatReplyApiKey?.Trim() ?? string.Empty,
                UseGpu: true
            );
            return (
                new VisionLlmTextRecognizer(_chatHistoryAi, options, BuildChatAiMatchContext()),
                true,
                "云端视觉模型"
            );
        }

        return (GetOrCreateRecognizer(), false, string.Empty);
    }

    private void ToggleChatHistoryDebugCapture()
    {
        bool next = !SaveChatHistoryDebugCaptures;
        var config = _owner.GetAppConfig();
        if (config != null)
        {
            config.SaveChatHistoryDebugCaptures = next;
            _owner.SaveAppConfig();
        }

        _drawer.SetChatHistoryDebugCapture(next);
        _drawer.SetChatHistoryScanning(
            _scanningChatHistory,
            next ? "留图调试已开启：提取时保存原图、OCR 增强图和识别结果。" : "留图调试已关闭。"
        );
    }

    private void OpenChatHistoryDebugFolder()
    {
        try
        {
            string dir = InGameChatHistoryScanner.DebugCapturesRoot;
            Directory.CreateDirectory(dir);
            System.Diagnostics.Process.Start(
                new System.Diagnostics.ProcessStartInfo { FileName = dir, UseShellExecute = true }
            );
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Ui, "打开聊天调试截图目录失败", ex);
            _drawer.SetChatHistoryScanning(_scanningChatHistory, "打开截图目录失败。");
        }
    }

    private static void RestoreGameForeground()
    {
        IntPtr gameWindow = GameWindowCapture.FindGameWindow();
        if (gameWindow != IntPtr.Zero)
        {
            SetForegroundWindow(gameWindow);
        }
    }

    private async Task WaitForGameForegroundAsync()
    {
        long deadline = Environment.TickCount64 + 400;
        while (!_disposed && !GameInputService.GetGameForegroundState().IsGame && Environment.TickCount64 < deadline)
        {
            RestoreGameForeground();
            try
            {
                await Task.Delay(25, _life.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private void UpdateChatStatus(string status)
    {
        if (_disposed)
        {
            return;
        }

        _state = _state with { ScanStatus = status, ChatStatus = status };
        PublishDrawerState();
    }

    private async Task<bool> SendChatLinesAsync(IReadOnlyList<string> messages, string label)
    {
        if (_disposed || _sendingChat || messages.Count == 0)
        {
            return false;
        }

        _sendingChat = true;
        bool completed = false;
        UpdateChatStatus($"正在发送{label}到聊天…");
        try
        {
            await _owner.SendOverlayTiersAsync(
                messages,
                (stage, status) =>
                {
                    if (string.Equals(stage, "input-complete", StringComparison.Ordinal))
                    {
                        completed = true;
                    }

                    if (!_disposed && !string.IsNullOrWhiteSpace(status))
                    {
                        UpdateChatStatus(status);
                    }
                },
                () => !_disposed && !_life.IsCancellationRequested,
                _life.Token
            );
            return completed;
        }
        catch (OperationCanceledException)
        {
            // Disposing.
            return false;
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Ui, $"局内浮窗发送{label}失败", ex);
            if (!_disposed)
            {
                UpdateChatStatus($"发送{label}失败，请确认游戏在前台。");
            }

            return false;
        }
        finally
        {
            _sendingChat = false;
            PublishDrawerState();
        }
    }

    private void OnBallPositionCommitted(Rectangle ballBounds)
    {
        if (_lastGameBounds.IsEmpty)
        {
            return;
        }

        var (relX, relY) = InGameOverlayLayout.RelativeBallPosition(_lastGameBounds, ballBounds);
        var config = _owner.GetAppConfig();
        if (config != null)
        {
            config.InGameOverlayBallX = relX;
            config.InGameOverlayBallY = relY;
            _owner.SaveAppConfig();
        }

        if (_drawerOpen)
        {
            PositionDrawer(_lastGameBounds, ballBounds);
        }
    }

    private void SyncWindowVisibility()
    {
        if (_disposed)
        {
            return;
        }

        if (!Enabled)
        {
            HideAll();
            return;
        }

        IntPtr gameWindow = GameWindowCapture.FindGameWindow();
        if (gameWindow == IntPtr.Zero || !ClientWindowTracker.TryGetClientArea(gameWindow, out var gameBounds))
        {
            HideAll();
            return;
        }

        if (!IsGameOrOverlayForeground(gameWindow))
        {
            HideAll();
            return;
        }

        if (_fullscreenGuard.ShouldPause(Environment.TickCount64))
        {
            HideAll();
            return;
        }

        _lastGameBounds = gameBounds;
        var config = _owner.GetAppConfig();
        double relX = config?.InGameOverlayBallX ?? 0.96;
        double relY = config?.InGameOverlayBallY ?? 0.38;

        var ballRect = InGameOverlayLayout.BallPlacement(
            gameBounds,
            new Size(InGameOverlayBallForm.OrbDiameter, InGameOverlayBallForm.OrbDiameter),
            relX,
            relY
        );
        bool highlightGold = _state.IsDead || _state.CurrentGold >= HighGoldThreshold;
        _ball.UpdateVisualState(_drawerOpen, _scanning, highlightGold, gameBounds);
        if (!_ball.IsDragging)
        {
            _ball.PlaceAt(ballRect.Location);
        }

        if (!_ball.Visible)
        {
            _ball.Show();
        }

        SyncDrawerVisibility(gameBounds, _ball.IsDragging ? _ball.Bounds : ballRect);
        SyncAugmentOverlayVisibility(gameBounds);
        SyncWaveStripVisibility(gameBounds);
        SyncFullPanelVisibility(gameBounds);
    }

    private void SyncDrawerVisibility(Rectangle gameBounds, Rectangle ballRect)
    {
        if (!_drawerOpen)
        {
            if (_drawer.Visible)
            {
                _drawer.Hide();
            }

            return;
        }

        PositionDrawer(gameBounds, ballRect);
        if (!_drawer.Visible)
        {
            _drawer.Show();
        }
    }

    private void PositionDrawer(Rectangle gameBounds, Rectangle ballRect)
    {
        var drawerRect = InGameOverlayLayout.DrawerPlacement(
            gameBounds,
            ballRect,
            new Size(InGameOverlayDrawerForm.DrawerWidth, InGameOverlayDrawerForm.DrawerHeight)
        );
        if (!drawerRect.IsEmpty && _drawer.Bounds != drawerRect)
        {
            _drawer.Bounds = drawerRect;
        }
    }

    private void SyncAugmentOverlayVisibility(Rectangle gameBounds)
    {
        if (!_augmentWatcher.HasActiveBadges)
        {
            if (_augmentOverlay.Visible)
            {
                _augmentOverlay.Hide();
            }

            return;
        }

        _augmentOverlay.ApplyBadges(_augmentWatcher.ActiveBadges, _activeBadgeFrame, gameBounds);
        if (!_augmentOverlay.Visible)
        {
            _augmentOverlay.Show();
        }
    }

    private bool IsGameOrOverlayForeground(IntPtr gameWindow)
    {
        IntPtr foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero)
        {
            return false;
        }

        if (foreground == gameWindow)
        {
            return true;
        }

        return (_ball.IsHandleCreated && foreground == _ball.Handle)
            || (_drawer.IsHandleCreated && foreground == _drawer.Handle)
            || (_waveStrip.IsHandleCreated && foreground == _waveStrip.Handle)
            || (_fullPanel is { IsHandleCreated: true } && foreground == _fullPanel.Handle);
    }

    private void HideAll()
    {
        if (_ball.Visible)
        {
            _ball.Hide();
        }

        if (_drawer.Visible)
        {
            _drawer.Hide();
        }

        if (_augmentOverlay.Visible)
        {
            _augmentOverlay.Hide();
        }

        if (_waveStrip.Visible)
        {
            _waveStrip.Hide();
        }

        if (_fullPanel is { Visible: true })
        {
            _fullPanel.Hide();
        }
    }

    private void OnSharedSnapshotUpdated(OverlaySharedSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        _sharedSnapshot = snapshot;
        foreach (var (championId, skills) in snapshot.Controls)
        {
            _controlSummaries[championId] = FormatControlSummary(skills);
        }

        if (snapshot.LiveSnapshot != null)
        {
            ApplyLiveSnapshot(snapshot.LiveSnapshot);
        }
        else if (_lastLiveSnapshot != null)
        {
            ApplyLiveSnapshot(_lastLiveSnapshot);
        }
        else if (snapshot.Roster != null)
        {
            _state = _state with { Roster = BuildCompactRosterRows(null, string.Empty) };
            PublishDrawerState();
        }

        PublishFullPanelState();
    }

    private static string FormatControlSummary(ControlSkill[] skills) =>
        skills.Length == 0
            ? string.Empty
            : "控：" + string.Join(" / ", skills.Take(3).Select(s => $"{s.Key}{string.Join("·", s.Effects.Take(2))}"));

    private async Task PollLiveAsync()
    {
        if (_disposed || _pollingLive || !Enabled)
        {
            return;
        }

        if (GameWindowCapture.FindGameWindow() == IntPtr.Zero)
        {
            ResetMatchState();
            return;
        }

        // Reuse LoadingOverlayManager's live snapshot when it is actively polling; only fall back to direct 2999
        // polling when the shared snapshot has not delivered a live frame yet.
        if (_loadingOverlay != null && _sharedSnapshot.LiveSnapshot != null)
        {
            return;
        }

        _pollingLive = true;
        try
        {
            var snapshot = await _live.GetAsync(_life.Token);
            if (_disposed || _life.IsCancellationRequested)
            {
                return;
            }

            ApplyLiveSnapshot(snapshot);
        }
        catch (OperationCanceledException)
        {
            // Disposing or shutting down.
        }
        catch
        {
            // 127.0.0.1:2999 is unavailable during loading or after game exit.
        }
        finally
        {
            _pollingLive = false;
        }
    }

    private void ApplyLiveSnapshot(LiveMatchSnapshot snapshot)
    {
        var self = snapshot.Players.FirstOrDefault(p => p.Self);
        if (self == null)
        {
            return;
        }

        _lastLiveSnapshot = snapshot;
        _lastLiveTick = Environment.TickCount64;

        int championId = ResolveChampionId(self);
        bool isMayhem = snapshot.Mode.Contains("KIWI", StringComparison.OrdinalIgnoreCase);
        if (championId > 0 && championId != _prefetchedChampionId)
        {
            _prefetchedChampionId = championId;
            _ = PrefetchChampionAugmentsAsync(championId);
        }

        double? physicalShare = EstimateEnemyPhysicalShare(snapshot, self.Team);
        var defense = snapshot.Active?.Stats is { } stats ? LiveDefenseAdvice.Calculate(stats, physicalShare) : null;
        string score =
            self.Kills is int k && self.Deaths is int d && self.Assists is int a ? $"{k}/{d}/{a}" : string.Empty;
        int gold = (int)Math.Round(snapshot.Active?.CurrentGold ?? 0);

        var (cannonText, deathTimingText) = BuildTempoTexts(snapshot, _sharedSnapshot.LiveState?.Waves);
        string nextItemText = BuildNextItemText(championId, self.Items);
        var enemies = BuildEnemyRows(snapshot, self.Team, snapshot.Time);
        var roster = BuildCompactRosterRows(snapshot, self.Team);

        _state = _state with
        {
            ChampionName = string.IsNullOrWhiteSpace(self.ChampionName) ? self.ChampionAlias : self.ChampionName,
            ChampionId = championId,
            GameTimeSeconds = snapshot.Time,
            GameTimeText = InGameOverlayDrawerState.FormatClock(snapshot.Time),
            ScoreText = score,
            CurrentGold = gold,
            IsDead = self.IsDead,
            RespawnSeconds = self.IsDead ? self.RespawnTimer : 0,
            IsMayhem = isMayhem,
            EnemyPhysicalShare = defense?.PhysicalShare ?? physicalShare,
            DefensePriority = defense?.Priority ?? LiveDefensePriority.Unknown,
            NextCannonText = cannonText,
            DeathTimingText = deathTimingText,
            NextItemText = nextItemText,
            Enemies = enemies,
            Roster = roster,
        };
        PublishDrawerState();
    }

    private IReadOnlyList<InGameRosterCompactRow> BuildCompactRosterRows(
        LiveMatchSnapshot? liveSnapshot,
        string selfLiveTeam
    )
    {
        var livePlayers = liveSnapshot?.Players ?? [];
        int allyKills = livePlayers
            .Where(p => string.Equals(p.Team, selfLiveTeam, StringComparison.OrdinalIgnoreCase))
            .Sum(p => p.Kills ?? 0);
        int enemyKills = livePlayers
            .Where(p => !string.Equals(p.Team, selfLiveTeam, StringComparison.OrdinalIgnoreCase))
            .Sum(p => p.Kills ?? 0);

        if (_sharedSnapshot.Roster is { Players.Length: > 0 } sharedRoster)
        {
            int selfTeam = sharedRoster.Players.FirstOrDefault(p => p.Self)?.Team ?? 100;
            var rows = new List<InGameRosterCompactRow>(sharedRoster.Players.Length);
            foreach (LoadingPlayer player in sharedRoster.Players)
            {
                bool isAlly = player.Team == selfTeam;
                string champName = ResolveSharedChampionName(player.ChampionId);
                LiveMatchPlayer? live = FindMatchingLivePlayer(livePlayers, selfLiveTeam, isAlly, player, champName);
                string tierText = _sharedSnapshot.Ranks.TryGetValue(player.Key, out var tier)
                    ? tier.Tier
                    : string.Empty;
                string masteryText = _sharedSnapshot.Masteries.TryGetValue(player.Key, out var mastery)
                    ? FormatCompactMastery(mastery)
                    : string.Empty;
                int partySize = 0;
                int partyColor = 0;
                if (_sharedSnapshot.Parties.TryGetValue(player.Key, out var party) && party.Size >= 2)
                {
                    partySize = party.Size;
                    partyColor = party.Color;
                }

                int teamKills = isAlly ? allyKills : enemyKills;
                (string kpText, string kdaText) = FormatLiveParticipationAndKda(live, teamKills);
                rows.Add(
                    new InGameRosterCompactRow(
                        player.Key,
                        champName,
                        isAlly,
                        player.Self,
                        tierText,
                        masteryText,
                        partySize,
                        partyColor,
                        kpText,
                        kdaText
                    )
                );
            }

            return rows;
        }

        if (livePlayers.Length == 0)
        {
            return [];
        }

        var fallback = new List<InGameRosterCompactRow>(livePlayers.Length);
        foreach (LiveMatchPlayer p in livePlayers)
        {
            bool isAlly = string.Equals(p.Team, selfLiveTeam, StringComparison.OrdinalIgnoreCase);
            string champName = string.IsNullOrWhiteSpace(p.ChampionName) ? p.ChampionAlias : p.ChampionName;
            int teamKills = isAlly ? allyKills : enemyKills;
            (string kpText, string kdaText) = FormatLiveParticipationAndKda(p, teamKills);
            fallback.Add(
                new InGameRosterCompactRow(
                    $"{p.Team}:{champName}",
                    champName,
                    isAlly,
                    p.Self,
                    string.Empty,
                    string.Empty,
                    0,
                    0,
                    kpText,
                    kdaText
                )
            );
        }

        return fallback;
    }

    private LiveMatchPlayer? FindMatchingLivePlayer(
        LiveMatchPlayer[] livePlayers,
        string selfLiveTeam,
        bool isAlly,
        LoadingPlayer player,
        string champName
    )
    {
        if (livePlayers.Length == 0)
        {
            return null;
        }

        if (player.Self)
        {
            LiveMatchPlayer? self = livePlayers.FirstOrDefault(p => p.Self);
            if (self != null)
            {
                return self;
            }
        }

        foreach (LiveMatchPlayer candidate in livePlayers)
        {
            bool candidateAlly =
                string.IsNullOrEmpty(selfLiveTeam)
                || string.Equals(candidate.Team, selfLiveTeam, StringComparison.OrdinalIgnoreCase);
            if (candidateAlly != isAlly)
            {
                continue;
            }

            if (player.ChampionId > 0 && ResolveChampionId(candidate) == player.ChampionId)
            {
                return candidate;
            }

            if (
                !string.IsNullOrWhiteSpace(champName)
                && string.Equals(candidate.ChampionName, champName, StringComparison.OrdinalIgnoreCase)
            )
            {
                return candidate;
            }
        }

        return null;
    }

    private static string FormatCompactMastery(PlayerChampionMastery mastery)
    {
        if (!mastery.Available || !mastery.Points.HasValue)
        {
            return string.Empty;
        }

        long points = mastery.Points.Value;
        string pts =
            points >= 100_000 ? $"{points / 10_000.0:0.0}万"
            : points >= 10_000 ? $"{points / 10_000.0:0.0}万"
            : points.ToString(CultureInfo.InvariantCulture);
        return mastery.Level.HasValue ? $"{mastery.Level.Value}级·{pts}" : pts;
    }

    private static (string KpText, string KdaText) FormatLiveParticipationAndKda(LiveMatchPlayer? live, int teamKills)
    {
        if (live is not { Kills: int k, Deaths: int d, Assists: int a })
        {
            return (string.Empty, string.Empty);
        }

        string kda = $"{k}/{d}/{a}";
        if (teamKills <= 0)
        {
            return (string.Empty, kda);
        }

        int pct = (int)Math.Round(Math.Clamp((k + a) * 100.0 / teamKills, 0, 100));
        return ($"参团{pct}%", kda);
    }

    private static (string CannonText, string DeathTimingText) BuildTempoTexts(
        LiveMatchSnapshot snapshot,
        MinionWaveForecast? sharedWaves = null
    )
    {
        var waves = sharedWaves ?? MinionWaveForecaster.Calculate(snapshot, Environment.TickCount64);
        if (waves == null)
        {
            return (string.Empty, string.Empty);
        }

        string cannonText = string.Empty;
        var nextCannon = waves.Spawns.FirstOrDefault(s => s.Siege > 0);
        if (nextCannon != null)
        {
            int seconds = Math.Max(0, (int)Math.Ceiling(nextCannon.Time - snapshot.Time));
            cannonText = $"下波炮车 {seconds.ToString(CultureInfo.InvariantCulture)}s";
        }

        string deathTimingText = string.Empty;
        var timing = waves.DeathAdvice ?? DeathTimingAdvisor.Evaluate(snapshot, waves, null);
        if (timing != null)
        {
            deathTimingText = timing.Verdict switch
            {
                DeathTimingVerdict.Good => "送塔：推荐",
                DeathTimingVerdict.Okay => "送塔：可以",
                _ => "送塔：暂缓",
            };
        }

        return (cannonText, deathTimingText);
    }

    private string BuildNextItemText(int championId, LiveMatchItem[]? ownedItems)
    {
        if (championId <= 0 || _cachedMetaPage == null || _cachedMetaChampionId != championId)
        {
            return string.Empty;
        }

        var recommendations = AramMetaRecommendation.Read(_cachedMetaPage, championId, "core");
        if (recommendations.Length == 0)
        {
            return string.Empty;
        }

        var options = recommendations.Select(r => new LiveBuildOption(r.Ids, r.WinRate, r.PickRate, r.Games));
        var ownedIds = (ownedItems ?? []).Select(i => SurvivalItems.BaseId(i.Id)).Where(id => id > 0);
        var advice = LiveBuildAdvice.Choose(options, ownedIds);
        if (advice?.Next is not int nextId)
        {
            return string.Empty;
        }

        string name = _resources.GetItemById(nextId)?.Name ?? $"装备 {nextId}";
        return $"下一件推荐：{name}";
    }

    private IReadOnlyList<InGameEnemySpellRow> BuildEnemyRows(
        LiveMatchSnapshot snapshot,
        string ownTeam,
        double gameTime
    )
    {
        int ownTeamId = LiveMatchSnapshot.TeamId(ownTeam);
        if (ownTeamId is not (100 or 200))
        {
            return Array.Empty<InGameEnemySpellRow>();
        }

        var rows = new List<InGameEnemySpellRow>(5);
        foreach (var enemy in snapshot.Players)
        {
            if (LiveMatchSnapshot.TeamId(enemy.Team) == ownTeamId)
            {
                continue;
            }

            int enemyChampId = ResolveChampionId(enemy);
            if (enemyChampId > 0)
            {
                EnsureControlSummaryLoaded(enemyChampId);
            }

            var spells = new List<InGameEnemySpellSlot>(2);
            for (int slot = 0; slot < Math.Min(2, enemy.SummonerSpells.Length); slot++)
            {
                string raw = enemy.SummonerSpells[slot];
                double cd = InGameSummonerTimers.EffectiveCooldown(raw, snapshot.Mode, snapshot.Map);
                double remaining = _summonerTimers.RemainingSeconds(enemy.Key, slot, gameTime);
                spells.Add(new InGameEnemySpellSlot(slot, raw, InGameSummonerTimers.ShortName(raw), cd, remaining));
            }

            string[] survivalTags = SurvivalItems.Find(enemy.Items).Select(item => item.Effect).Distinct().ToArray();
            string control =
                enemyChampId > 0 ? _controlSummaries.GetValueOrDefault(enemyChampId) ?? string.Empty : string.Empty;
            string displayName = string.IsNullOrWhiteSpace(enemy.ChampionName)
                ? enemy.ChampionAlias
                : enemy.ChampionName;
            rows.Add(new InGameEnemySpellRow(enemy.Key, displayName, enemy.Level, spells, survivalTags, control));
        }

        return rows;
    }

    private void EnsureControlSummaryLoaded(int championId)
    {
        if (_controlSummaries.ContainsKey(championId) || !_controlLoading.Add(championId))
        {
            return;
        }

        _ = Task.Run(() => LoadControlSummaryAsync(championId, _life.Token), _life.Token);
    }

    private async Task LoadControlSummaryAsync(int championId, CancellationToken token)
    {
        try
        {
            var client = _lcu.Client;
            if (client == null)
            {
                return;
            }

            string json = await client
                .GetStringAsync($"/lol-game-data/assets/v1/champions/{championId}.json", token)
                .ConfigureAwait(false);
            var skills = ChampionControlSkills.Parse(JObject.Parse(json));
            string summary =
                skills.Length == 0
                    ? string.Empty
                    : "控："
                        + string.Join(
                            " / ",
                            skills.Take(3).Select(s => $"{s.Key}{string.Join("·", s.Effects.Take(2))}")
                        );
            _controlSummaries[championId] = summary;
        }
        catch (OperationCanceledException)
        {
            // Shutdown.
        }
        catch
        {
            // LCU game data may be temporarily unavailable; leave summary empty.
        }
        finally
        {
            _controlLoading.Remove(championId);
        }
    }

    private int ResolveChampionId(LiveMatchPlayer player)
    {
        if (!string.IsNullOrWhiteSpace(player.ChampionAlias))
        {
            var byAlias = _resources.Champions.Champions.FirstOrDefault(c =>
                c.Alias.Equals(player.ChampionAlias, StringComparison.OrdinalIgnoreCase)
            );
            if (byAlias != null)
            {
                return byAlias.Id;
            }
        }

        if (!string.IsNullOrWhiteSpace(player.ChampionName))
        {
            var byName = _resources.Champions.Champions.FirstOrDefault(c =>
                c.Name.Equals(player.ChampionName, StringComparison.OrdinalIgnoreCase)
            );
            if (byName != null)
            {
                return byName.Id;
            }
        }

        return 0;
    }

    private static double? EstimateEnemyPhysicalShare(LiveMatchSnapshot snapshot, string ownTeam)
    {
        int ownTeamId = LiveMatchSnapshot.TeamId(ownTeam);
        if (ownTeamId is not (100 or 200))
        {
            return null;
        }

        int physicalWeight = 0;
        int magicWeight = 0;
        foreach (var enemy in snapshot.Players)
        {
            if (LiveMatchSnapshot.TeamId(enemy.Team) == ownTeamId)
            {
                continue;
            }

            foreach (var item in enemy.Items ?? [])
            {
                int price = Math.Max(300, item.Price) * Math.Max(1, item.Count);
                if (
                    item.Name.Contains("法")
                    || item.Name.Contains("魔")
                    || item.Name.Contains("帽")
                    || item.Name.Contains("杖")
                )
                {
                    magicWeight += price;
                }
                else
                {
                    physicalWeight += price;
                }
            }
        }

        int total = physicalWeight + magicWeight;
        return total > 0 ? (double)physicalWeight / total : null;
    }

    private void ResetMatchState()
    {
        if (_state == InGameOverlayDrawerState.Empty && !_augmentWatcher.HasActiveBadges && _lastLiveSnapshot == null)
        {
            return;
        }

        _prefetchedChampionId = 0;
        _cachedMetaChampionId = 0;
        _cachedMetaPage = null;
        _lastLiveSnapshot = null;
        _augmentLayout = null;
        _drawerOpen = false;
        _fullPanelOpen = false;
        _augmentWatcher.Clear();
        _summonerTimers.Clear();
        _chatAugments.Clear();
        _voice.Cancel();
        _state = InGameOverlayDrawerState.Empty;
        PublishDrawerState();
        PublishWaveStripState();
        HideAll();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_loadingOverlay != null)
        {
            _loadingOverlay.SharedSnapshotUpdated -= OnSharedSnapshotUpdated;
        }

        _followTimer.Stop();
        _followTimer.Dispose();
        _liveTimer.Stop();
        _liveTimer.Dispose();
        _watchTimer.Stop();
        _watchTimer.Dispose();
        _timerTick.Stop();
        _timerTick.Dispose();
        _life.Cancel();
        _life.Dispose();
        _live.Dispose();
        _aramMeta.Dispose();
        _voice.Dispose();
        LocalLlmManager.Shared.StopServer();
        _ball.Dispose();
        _drawer.Dispose();
        _augmentOverlay.Dispose();
        _waveStrip.Dispose();
        DisposeFullPanelResources();
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
}
