using League.Models;
using League.Services;
using League.UIHelpers;

namespace League.Controls;

/// <summary>
/// Compact non-activating 4-tab tactical drawer (本局 / 闪现 / 敌方 / 聊天) opened from the in-game floating ball.
/// </summary>
public sealed class InGameOverlayDrawerForm : Form
{
    public const int DrawerWidth = 314;
    public const int DrawerHeight = 338;

    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int WmMouseActivate = 0x0021;
    private const int MaActivate = 1;
    private const int MaNoActivate = 3;

    private static readonly Color Surface = Color.FromArgb(8, 29, 40);
    private static readonly Color HeaderSurface = Color.FromArgb(14, 42, 54);
    private static readonly Color CardSurface = Color.FromArgb(14, 39, 51);
    private static readonly Color TabActiveSurface = Color.FromArgb(20, 62, 78);
    private static readonly Color BorderColor = Color.FromArgb(62, 114, 130);
    private static readonly Color CooldownSurface = Color.FromArgb(148, 86, 16);
    private static readonly Color PrimaryText = Color.FromArgb(232, 240, 244);
    private static readonly Color MutedText = Color.FromArgb(156, 182, 192);
    private static readonly Color GoldText = Color.FromArgb(245, 214, 122);
    private static readonly Color AccentText = Color.FromArgb(104, 232, 238);

    private readonly Label _title = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = PrimaryText,
        Padding = new Padding(10, 0, 0, 0),
        AutoEllipsis = true,
    };
    private readonly Button[] _tabButtons = new Button[4];
    private readonly Panel[] _tabPages = new Panel[4];
    private int _activeTab;

    // Tab 0: 本局
    private readonly Button _scanButton = CreateActionButton("识别海克斯", AccentColors.Fill, Color.White, 84);
    private readonly Button _sendAugmentsButton = CreateActionButton("发胜率", CardSurface, AccentText, 56);
    private readonly Button _clearButton = CreateActionButton("清除贴片", CardSurface, PrimaryText, 66);
    private readonly Panel _rosterBoard = new()
    {
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        BackColor = Surface,
        Padding = Padding.Empty,
        Margin = new Padding(0, 0, 0, 4),
    };
    private readonly Button _statsSectionToggle = new()
    {
        Height = 24,
        FlatStyle = FlatStyle.Flat,
        BackColor = HeaderSurface,
        ForeColor = MutedText,
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(6, 0, 6, 0),
        Cursor = Cursors.Hand,
        Margin = new Padding(0, 2, 0, 2),
        Text = "▸ 战况与海克斯",
    };
    private readonly FlowLayoutPanel _statsSectionPanel = new()
    {
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        BackColor = Surface,
        Padding = Padding.Empty,
        Margin = Padding.Empty,
        Visible = false,
    };
    private readonly Button _quickChatSectionToggle = new()
    {
        Height = 24,
        FlatStyle = FlatStyle.Flat,
        BackColor = HeaderSurface,
        ForeColor = MutedText,
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(6, 0, 6, 0),
        Cursor = Cursors.Hand,
        Margin = new Padding(0, 2, 0, 2),
        Text = "▸ 快捷播报",
    };
    private readonly FlowLayoutPanel _quickChatSectionPanel = new()
    {
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        BackColor = Surface,
        Padding = Padding.Empty,
        Margin = Padding.Empty,
        Visible = false,
    };
    private IReadOnlyList<InGameRosterCompactRow> _latestRoster = [];
    private string _renderedRosterKey = string.Empty;
    private readonly Label _liveSummary = CreateInfoLabel(GoldText, 22);
    private readonly Label _defenseLabel = CreateInfoLabel(PrimaryText, 20);
    private readonly Label _buildLabel = CreateInfoLabel(AccentText, 20);
    private readonly Label _tempoLabel = CreateInfoLabel(MutedText, 20);
    private readonly Label _scanStatus = CreateInfoLabel(MutedText, 22);
    private readonly FlowLayoutPanel _augmentList = CreateListPanel();

    // Tab 1: 闪现
    private readonly FlowLayoutPanel _summonerList = CreateListPanel();
    private readonly Button _sendTimersButton = CreateActionButton(
        "播报冷却到聊天",
        AccentColors.Fill,
        Color.White,
        124
    );
    private readonly Button _clearTimersButton = CreateActionButton("清空计时", CardSurface, PrimaryText, 78);

    // Tab 2: 敌方
    private readonly FlowLayoutPanel _enemyIntelList = CreateListPanel();

    // Tab 3: 发消息
    private readonly Button[] _scopeButtons = new Button[3];
    private readonly Button _waveStripButton = CreateActionButton("兵线", HeaderSurface, MutedText, 42);
    private readonly Button _fullPanelButton = CreateActionButton("⤢ 展开", HeaderSurface, AccentText, 54);
    private readonly Button _voiceButton = CreateActionButton("语音", CardSurface, PrimaryText, 40);
    private readonly Button _decomposeButton = CreateActionButton("拆:关", CardSurface, MutedText, 46);
    private readonly TextBox _customInputBox = new()
    {
        Dock = DockStyle.Fill,
        BackColor = Color.FromArgb(16, 46, 60),
        ForeColor = PrimaryText,
        BorderStyle = BorderStyle.FixedSingle,
        PlaceholderText = "输入发送，或写要求点AI…",
    };
    private readonly Button _customInputSendButton = CreateActionButton("发", AccentColors.Fill, Color.White, 32);
    private bool _allowActivation;
    private string _lastAppliedVoiceText = string.Empty;
    private ChatDecomposeMode _decomposeMode = ChatDecomposeMode.Off;
    private List<ChatDecomposeToken> _previewTokens = [];
    private readonly ChatDecomposePreviewStrip _decomposePreviewStrip = new()
    {
        Dock = DockStyle.Bottom,
        Visible = false,
    };
    private readonly ContextMenuStrip _tokenPickerMenu = new()
    {
        ShowImageMargin = false,
        BackColor = Color.FromArgb(14, 39, 51),
        ForeColor = Color.FromArgb(232, 240, 244),
    };
    private readonly Button _soundCannonButton = CreateActionButton("炮车音:关", CardSurface, MutedText, 68);
    private readonly Button _soundEnemyButton = CreateActionButton("敌保命", CardSurface, AccentText, 52);
    private readonly Button _soundAllyButton = CreateActionButton("我保命", CardSurface, MutedText, 52);
    private readonly Button _soundSummonerButton = CreateActionButton("召音", CardSurface, AccentText, 44);
    private readonly Button _soundRespawnButton = CreateActionButton("复音", CardSurface, AccentText, 44);
    private readonly Panel _chatAugmentBar = new()
    {
        Dock = DockStyle.Bottom,
        Height = 26,
        BackColor = CardSurface,
        Padding = new Padding(8, 2, 6, 2),
        Visible = false,
    };

    // Tab 4: 聊天
    private readonly Button _scanChatHistoryButton = CreateActionButton("提取", AccentColors.Fill, Color.White, 44);
    private readonly Button _incrementalScanButton = CreateActionButton("增量", CardSurface, AccentText, 44);
    private readonly Button _aiReplyChatButton = CreateActionButton("AI", TabActiveSurface, AccentText, 32);
    private readonly Button _onlyPlayerChatButton = CreateActionButton("只看人话", CardSurface, MutedText, 68);
    private readonly Button _clearChatHistoryButton = CreateActionButton("清空", CardSurface, MutedText, 44);
    private readonly Button _chatMoreButton = CreateActionButton("⋯", CardSurface, MutedText, 30);
    private readonly ContextMenuStrip _chatMoreMenu = new()
    {
        ShowImageMargin = false,
        BackColor = Color.FromArgb(14, 39, 51),
        ForeColor = Color.FromArgb(232, 240, 244),
    };
    private readonly ToolStripMenuItem _copyAllMenuItem = new("复制全部");
    private readonly ToolStripMenuItem _debugCaptureMenuItem = new("留图调试：关");
    private readonly DarkScrollContainer _chatHistoryScroll = new() { Dock = DockStyle.Fill, BackColor = Surface };
    private readonly FlowLayoutPanel _replySuggestionsPanel = new()
    {
        Dock = DockStyle.Bottom,
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        AutoSize = true,
        MaximumSize = new Size(DrawerWidth, 120),
        Padding = new Padding(10, 3, 10, 3),
        BackColor = HeaderSurface,
        Visible = false,
    };
    private readonly Label _chatHistoryStatus = new()
    {
        Dock = DockStyle.Bottom,
        Height = 22,
        Padding = new Padding(10, 1, 10, 2),
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = MutedText,
        BackColor = HeaderSurface,
        AutoEllipsis = true,
        Text = "点「提取」全量抓取，或点「增量」追最新一页",
    };
    private string _lastAppliedChatStatus = string.Empty;
    private IReadOnlyList<string> _chatHistoryLines = [];
    private IReadOnlyList<ChatHistoryEntry> _chatHistoryEntries = [];
    private string _selfChampionName = string.Empty;
    private HashSet<string> _enemyChampionNames = new(StringComparer.Ordinal);
    private bool _onlyPlayerChat;
    private bool _chatAiBusy;
    private readonly Label _chatAugmentLabel = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = GoldText,
        AutoEllipsis = true,
        Cursor = Cursors.Hand,
    };
    private readonly Button _chatAugmentSendButton = CreateActionButton(
        "发聊天海克斯",
        AccentColors.Fill,
        Color.White,
        86
    );
    private readonly Label _chatStatus = new()
    {
        Dock = DockStyle.Bottom,
        Height = 30,
        Padding = new Padding(10, 2, 10, 4),
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = MutedText,
        BackColor = HeaderSurface,
        AutoEllipsis = true,
    };
    private InGameQuickChatScope _chatScope = InGameQuickChatScope.Enemy;
    private ControlSettings _soundSettings = ControlSettings.Default;
    private bool _respawnSound = true;

    private readonly Font _uiFont;
    private readonly Font _compactFont;
    private string _renderedEnemyKey = string.Empty;
    private string _renderedAugmentKey = string.Empty;

    public InGameOverlayDrawerForm()
    {
        Text = "局内浮窗";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        BackColor = Surface;
        ForeColor = PrimaryText;
        Font = _uiFont = new Font("Microsoft YaHei UI", 9f);
        _compactFont = new Font("Microsoft YaHei UI", 8f);
        ClientSize = new Size(DrawerWidth, DrawerHeight);
        Padding = new Padding(1);

        var header = CreateHeader();
        var tabs = CreateTabBar();
        var body = new Panel { Dock = DockStyle.Fill, BackColor = Surface };
        _tabPages[0] = CreateLiveTab();
        _tabPages[1] = CreateSummonerTab();
        _tabPages[2] = CreateEnemyTab();
        _tabPages[3] = CreateChatHistoryTab();
        foreach (var page in _tabPages)
        {
            page.Dock = DockStyle.Fill;
            body.Controls.Add(page);
        }

        Controls.Add(body);
        Controls.Add(tabs);
        Controls.Add(header);

        SelectTab(0);
        ApplyState(InGameOverlayDrawerState.Empty, hasActiveBadges: false, hasActiveTimers: false);
    }

    public event EventHandler? ScanAugmentsRequested;

    public event EventHandler? ClearBadgesRequested;

    public event EventHandler? SendAugmentsRequested;

    public event Action<string, int, double>? SummonerSpellClicked;

    public event EventHandler? SendTimersRequested;

    public event EventHandler? ClearTimersRequested;

    public event Action<InGameQuickChatKind, InGameQuickChatScope>? QuickChatRequested;

    public event EventHandler? ToggleWaveStripRequested;

    public event EventHandler? ToggleFullPanelRequested;

    public event EventHandler? VoiceToggleRequested;

    public event EventHandler? ChatDecomposeCycleRequested;

    public event Action<string>? ChatDecomposeNoteChanged;

    public event Action<bool>? CustomInputFocusChanged;

    public event Action<string>? CustomInputSendRequested;

    public event Action<ControlSettings, bool>? SoundSettingChanged;

    public event EventHandler? ChatAugmentCycleRequested;

    public event EventHandler? ChatAugmentSendRequested;

    public event EventHandler? ScanChatHistoryRequested;

    public event EventHandler? IncrementalScanChatHistoryRequested;

    public event EventHandler<(IReadOnlyList<ChatHistoryEntry> Entries, string Instruction)>? AiSuggestRepliesRequested;

    public event EventHandler? ChatHistoryDebugCaptureToggleRequested;

    public event EventHandler? OpenChatHistoryDebugFolderRequested;

    public event EventHandler? CloseRequested;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WsExNoActivate | WsExToolWindow;
            return parameters;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmMouseActivate)
        {
            m.Result = new IntPtr(_allowActivation ? MaActivate : MaNoActivate);
            return;
        }

        base.WndProc(ref m);
    }

    public void SetTemporaryActivation(bool allow)
    {
        _allowActivation = allow;
        if (!allow && _customInputBox.Focused)
        {
            ActiveControl = null;
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(BorderColor);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    public void ApplyState(InGameOverlayDrawerState state, bool hasActiveBadges, bool hasActiveTimers)
    {
        if (IsDisposed)
        {
            return;
        }

        string hero = string.IsNullOrWhiteSpace(state.ChampionName) ? "局内助手" : state.ChampionName;
        _title.Text = $"{hero} · {state.GameTimeText}";
        _selfChampionName = state.ChampionName ?? string.Empty;
        _enemyChampionNames = new HashSet<string>(
            state.Enemies.Select(e => e.ChampionName).Where(name => !string.IsNullOrWhiteSpace(name)),
            StringComparer.Ordinal
        );

        string deadTag = state.IsDead ? $" · 复活 {Math.Ceiling(state.RespawnSeconds):0}s" : string.Empty;
        string score = string.IsNullOrEmpty(state.ScoreText) ? string.Empty : $" · {state.ScoreText}";
        _liveSummary.Text = $"{state.GoldText}{score}{deadTag}";
        _defenseLabel.Text = state.DefenseSummary;
        _buildLabel.Text = string.IsNullOrEmpty(state.NextItemText) ? "推荐出装：等待对局数据…" : state.NextItemText;
        _buildLabel.Visible = !string.IsNullOrEmpty(state.NextItemText);

        var tempoParts = new List<string>(2);
        if (!string.IsNullOrEmpty(state.NextCannonText))
        {
            tempoParts.Add(state.NextCannonText);
        }

        if (!string.IsNullOrEmpty(state.DeathTimingText))
        {
            tempoParts.Add(state.DeathTimingText);
        }

        _tempoLabel.Text = tempoParts.Count > 0 ? string.Join(" · ", tempoParts) : "节奏提示：等待兵线数据…";
        _tempoLabel.Visible = tempoParts.Count > 0;

        _scanButton.Enabled = !state.Scanning;
        _scanButton.Text = state.Scanning ? "识别…" : "识别海克斯";
        _sendAugmentsButton.Visible = state.LastAugments.Count > 0;
        _clearButton.Visible = hasActiveBadges;
        _scanStatus.Text = state.ScanStatus;
        _chatStatus.Text = state.ChatStatus;
        if (!string.Equals(_lastAppliedChatStatus, state.ChatStatus, StringComparison.Ordinal))
        {
            _lastAppliedChatStatus = state.ChatStatus;
            if (_activeTab == 3 && !string.IsNullOrWhiteSpace(state.ChatStatus))
            {
                _chatHistoryStatus.Text = state.ChatStatus;
            }
        }

        _sendTimersButton.Enabled = hasActiveTimers;
        _clearTimersButton.Enabled = hasActiveTimers;

        if (state.LastAugments.Count > 0 && !_statsSectionPanel.Visible)
        {
            _statsSectionPanel.Visible = true;
        }

        UpdateStatsSectionToggleText(state);
        _latestRoster = state.Roster;
        RenderRosterList();
        RenderAugmentList(state.LastAugments);
        RenderEnemyTabs(state.Enemies);
    }

    public void ApplyOverlayExtras(
        bool waveStripVisible,
        OverlayVoiceSnapshot voice,
        ControlSettings soundSettings,
        bool respawnSound,
        ChatAugmentChampionEntry? chatAugment,
        ChatDecomposeMode decomposeMode = ChatDecomposeMode.Off
    )
    {
        if (IsDisposed)
        {
            return;
        }

        _soundSettings = soundSettings;
        _respawnSound = respawnSound;

        _waveStripButton.ForeColor = waveStripVisible ? GoldText : MutedText;
        bool decomposeChanged = _decomposeMode != decomposeMode;
        _decomposeMode = decomposeMode;
        (_decomposeButton.Text, _decomposeButton.BackColor, _decomposeButton.ForeColor) = decomposeMode switch
        {
            ChatDecomposeMode.Remembered => ("拆:记", TabActiveSurface, AccentText),
            ChatDecomposeMode.All => ("拆:全", TabActiveSurface, GoldText),
            _ => ("拆:关", CardSurface, MutedText),
        };
        if (decomposeChanged)
        {
            RefreshDecomposePreview();
        }
        _voiceButton.Text = voice.Phase switch
        {
            OverlayVoicePhase.Preparing => "准备…",
            OverlayVoicePhase.Listening => "停止",
            OverlayVoicePhase.Recognizing => "识别…",
            _ => "语音",
        };
        _voiceButton.ForeColor = voice.Phase == OverlayVoicePhase.Listening ? GoldText : PrimaryText;
        _voiceButton.Enabled = voice.Phase != OverlayVoicePhase.Recognizing;
        if (voice.CanSend && !string.IsNullOrEmpty(voice.Text))
        {
            if (!string.Equals(_lastAppliedVoiceText, voice.Text, StringComparison.Ordinal))
            {
                _lastAppliedVoiceText = voice.Text;
                _customInputBox.Text = voice.Text;
                _customInputBox.SelectionStart = _customInputBox.Text.Length;
            }
        }
        else if (string.IsNullOrEmpty(voice.Text))
        {
            _lastAppliedVoiceText = string.Empty;
        }

        _soundCannonButton.Text = soundSettings.CannonSound switch
        {
            CannonSoundModes.Next => "炮车:提前",
            CannonSoundModes.Spawn => "炮车:出兵",
            _ => "炮车:关",
        };
        _soundCannonButton.ForeColor = soundSettings.CannonSound == CannonSoundModes.Off ? MutedText : GoldText;
        _soundEnemyButton.ForeColor = soundSettings.EnemySound ? AccentText : MutedText;
        _soundAllyButton.ForeColor = soundSettings.AllySound ? AccentText : MutedText;
        _soundSummonerButton.ForeColor = soundSettings.SummonerSound ? AccentText : MutedText;
        _soundRespawnButton.ForeColor = respawnSound ? AccentText : MutedText;

        _chatAugmentBar.Visible = chatAugment != null;
        if (chatAugment != null)
        {
            string names = string.Join("、", chatAugment.Augments.Select(a => a.Name));
            _chatAugmentLabel.Text = $"{chatAugment.DisplayPrefix}：{names}";
            _chatAugmentSendButton.Text = chatAugment.HasUnsent ? "发聊天海克斯" : "重发海克斯";
        }
    }

    public IReadOnlyList<string> CurrentChatHistoryLines => _chatHistoryLines;

    public IReadOnlyList<ChatHistoryEntry> CurrentChatHistoryEntries => _chatHistoryEntries;

    public void SetChatHistoryScanning(bool scanning, string status)
    {
        if (IsDisposed)
        {
            return;
        }

        _scanChatHistoryButton.Enabled = !scanning;
        _incrementalScanButton.Enabled = !scanning;
        _scanChatHistoryButton.Text = scanning ? "提取…" : "提取";
        _chatHistoryStatus.Text = status;
    }

    public void SetChatHistoryDebugCapture(bool enabled)
    {
        if (IsDisposed)
        {
            return;
        }

        _debugCaptureMenuItem.Text = enabled ? "留图调试：开" : "留图调试：关";
        _debugCaptureMenuItem.ForeColor = enabled ? GoldText : PrimaryText;
    }

    public void ApplyChatHistory(IReadOnlyList<string> lines, string status)
    {
        if (IsDisposed)
        {
            return;
        }

        _chatHistoryLines = lines ?? [];
        _chatHistoryEntries = ChatHistoryEntry.ParseLines(_chatHistoryLines);
        _scanChatHistoryButton.Enabled = true;
        _incrementalScanButton.Enabled = true;
        _scanChatHistoryButton.Text = "提取";
        UpdateChatHistoryActionButtons();
        _chatHistoryStatus.Text = status;
        RenderChatHistoryList(scrollToBottom: true);
    }

    public void ApplyChatHistoryEntries(
        IReadOnlyList<string> rawLines,
        IReadOnlyList<ChatHistoryEntry> entries,
        string status,
        bool scrollToBottom = true
    )
    {
        if (IsDisposed)
        {
            return;
        }

        _chatHistoryLines = rawLines ?? [];
        _chatHistoryEntries = entries ?? [];
        _scanChatHistoryButton.Enabled = true;
        _incrementalScanButton.Enabled = true;
        _scanChatHistoryButton.Text = "提取";
        _chatAiBusy = false;
        _aiReplyChatButton.Text = "AI";
        UpdateChatHistoryActionButtons();
        _chatHistoryStatus.Text = status;
        RenderChatHistoryList(scrollToBottom);
    }

    public void ApplyStructuredChatHistory(IReadOnlyList<ChatHistoryEntry> entries, string status)
    {
        if (IsDisposed)
        {
            return;
        }

        _chatHistoryEntries = entries ?? [];
        _chatAiBusy = false;
        _aiReplyChatButton.Text = "AI";
        UpdateChatHistoryActionButtons();
        _chatHistoryStatus.Text = status;
        RenderChatHistoryList();
    }

    public void SetChatHistoryAiBusy(bool busy, string status)
    {
        if (IsDisposed)
        {
            return;
        }

        _chatAiBusy = busy;
        _aiReplyChatButton.Text = busy ? "…" : "AI";
        UpdateChatHistoryActionButtons();
        _chatHistoryStatus.Text = status;
    }

    public void ApplyChatReplySuggestions(IReadOnlyList<string> replies, string status)
    {
        if (IsDisposed)
        {
            return;
        }

        _chatAiBusy = false;
        _aiReplyChatButton.Text = "AI";
        UpdateChatHistoryActionButtons();
        _chatHistoryStatus.Text = status;

        ClearChildControls(_replySuggestionsPanel);
        if (replies == null || replies.Count == 0)
        {
            _replySuggestionsPanel.Visible = false;
            return;
        }

        int chipMaxWidth = DrawerWidth - 24;
        foreach (string reply in replies)
        {
            string captured = reply;
            var chip = new Button
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                MaximumSize = new Size(chipMaxWidth, 26),
                MinimumSize = new Size(0, 22),
                FlatStyle = FlatStyle.Flat,
                BackColor = TabActiveSurface,
                ForeColor = AccentText,
                Padding = new Padding(6, 1, 6, 1),
                Margin = new Padding(0, 1, 0, 2),
                Cursor = Cursors.Hand,
                TextAlign = ContentAlignment.MiddleLeft,
                Text = captured,
            };
            chip.FlatAppearance.BorderColor = BorderColor;
            chip.Click += (_, _) => FillSuggestedReplyIntoComposer(captured);
            _replySuggestionsPanel.Controls.Add(chip);
        }

        _replySuggestionsPanel.Visible = true;
    }

    private void UpdateChatHistoryActionButtons()
    {
        bool hasLines = _chatHistoryLines.Count > 0 || _chatHistoryEntries.Count > 0;
        bool hasPrompt = !string.IsNullOrWhiteSpace(_customInputBox.Text);
        _copyAllMenuItem.Enabled = hasLines;
        _aiReplyChatButton.Enabled = !_chatAiBusy && (_chatHistoryEntries.Count > 0 || hasPrompt);
    }

    private void FillSuggestedReplyIntoComposer(string reply)
    {
        _replySuggestionsPanel.Visible = false;
        _customInputBox.Text = reply;
        _customInputBox.SelectionStart = _customInputBox.Text.Length;
        _chatHistoryStatus.Text = "已填入下方发送框，可点「发送」或回车发出。";
    }

    private Panel CreateHeader()
    {
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 30,
            BackColor = HeaderSurface,
        };
        _waveStripButton.Dock = DockStyle.Right;
        _waveStripButton.Height = 30;
        _waveStripButton.FlatAppearance.BorderSize = 0;
        _waveStripButton.Click += (_, _) => ToggleWaveStripRequested?.Invoke(this, EventArgs.Empty);

        _fullPanelButton.Dock = DockStyle.Right;
        _fullPanelButton.Height = 30;
        _fullPanelButton.FlatAppearance.BorderSize = 0;
        _fullPanelButton.Click += (_, _) => ToggleFullPanelRequested?.Invoke(this, EventArgs.Empty);

        var close = new Button
        {
            Dock = DockStyle.Right,
            Width = 30,
            Text = "×",
            FlatStyle = FlatStyle.Flat,
            ForeColor = MutedText,
            BackColor = HeaderSurface,
            Cursor = Cursors.Hand,
        };
        close.FlatAppearance.BorderSize = 0;
        close.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        header.Controls.Add(_title);
        header.Controls.Add(_fullPanelButton);
        header.Controls.Add(_waveStripButton);
        header.Controls.Add(close);
        return header;
    }

    private TableLayoutPanel CreateTabBar()
    {
        var bar = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 28,
            ColumnCount = 4,
            RowCount = 1,
            BackColor = HeaderSurface,
            Margin = Padding.Empty,
            Padding = new Padding(4, 2, 4, 2),
        };
        string[] labels = ["本局", "闪现", "敌方", "聊天"];
        for (int i = 0; i < labels.Length; i++)
        {
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / labels.Length));
            int tabIndex = i;
            var button = new Button
            {
                Dock = DockStyle.Fill,
                Text = labels[i],
                FlatStyle = FlatStyle.Flat,
                Cursor = Cursors.Hand,
                Margin = new Padding(2, 0, 2, 0),
            };
            button.FlatAppearance.BorderSize = 0;
            button.Click += (_, _) => SelectTab(tabIndex);
            _tabButtons[i] = button;
            bar.Controls.Add(button, i, 0);
        }

        return bar;
    }

    private void SelectTab(int index)
    {
        _activeTab = Math.Clamp(index, 0, _tabPages.Length - 1);
        if (_activeTab != 3 && _allowActivation)
        {
            SetTemporaryActivation(false);
            CustomInputFocusChanged?.Invoke(false);
        }

        for (int i = 0; i < _tabPages.Length; i++)
        {
            bool active = i == _activeTab;
            _tabPages[i].Visible = active;
            _tabButtons[i].BackColor = active ? TabActiveSurface : HeaderSurface;
            _tabButtons[i].ForeColor = active ? AccentText : MutedText;
        }
    }

    private Panel CreateLiveTab()
    {
        var page = new Panel { BackColor = Surface };
        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 30,
            Padding = new Padding(8, 3, 8, 2),
            WrapContents = false,
            BackColor = Surface,
        };
        _scanButton.Height = 24;
        _sendAugmentsButton.Height = 24;
        _clearButton.Height = 24;
        _scanButton.Click += (_, _) => ScanAugmentsRequested?.Invoke(this, EventArgs.Empty);
        _sendAugmentsButton.Click += (_, _) => SendAugmentsRequested?.Invoke(this, EventArgs.Empty);
        _clearButton.Click += (_, _) => ClearBadgesRequested?.Invoke(this, EventArgs.Empty);
        _sendAugmentsButton.Visible = false;
        _clearButton.Visible = false;
        actions.Controls.Add(_scanButton);
        actions.Controls.Add(_sendAugmentsButton);
        actions.Controls.Add(_clearButton);

        int contentWidth = DrawerWidth - 28;
        var scroll = new DarkScrollContainer { Dock = DockStyle.Fill, BackColor = Surface };
        scroll.Content.Padding = new Padding(8, 2, 4, 6);

        _rosterBoard.Width = contentWidth;

        _statsSectionToggle.Width = contentWidth;
        _statsSectionToggle.FlatAppearance.BorderSize = 0;
        _statsSectionToggle.Click += (_, _) =>
        {
            _statsSectionPanel.Visible = !_statsSectionPanel.Visible;
            UpdateStatsSectionToggleText(null);
        };

        var card = new Panel
        {
            Width = contentWidth,
            AutoSize = true,
            BackColor = CardSurface,
            Padding = new Padding(6, 5, 6, 5),
            Margin = new Padding(0, 0, 0, 4),
        };
        card.Controls.Add(_tempoLabel);
        card.Controls.Add(_buildLabel);
        card.Controls.Add(_defenseLabel);
        card.Controls.Add(_liveSummary);

        _scanStatus.Dock = DockStyle.None;
        _scanStatus.Width = contentWidth;
        _scanStatus.Padding = Padding.Empty;
        _scanStatus.Margin = new Padding(0, 0, 0, 2);

        _chatAugmentLabel.Click += (_, _) => ChatAugmentCycleRequested?.Invoke(this, EventArgs.Empty);
        _chatAugmentSendButton.Dock = DockStyle.Right;
        _chatAugmentSendButton.Height = 22;
        _chatAugmentSendButton.Click += (_, _) => ChatAugmentSendRequested?.Invoke(this, EventArgs.Empty);
        _chatAugmentBar.Dock = DockStyle.None;
        _chatAugmentBar.Width = contentWidth;
        _chatAugmentBar.Margin = new Padding(0, 0, 0, 4);
        _chatAugmentBar.Controls.Add(_chatAugmentLabel);
        _chatAugmentBar.Controls.Add(_chatAugmentSendButton);

        _augmentList.Dock = DockStyle.None;
        _augmentList.AutoSize = true;
        _augmentList.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        _augmentList.Width = contentWidth;
        _augmentList.Padding = Padding.Empty;
        _augmentList.Margin = new Padding(0, 0, 0, 4);
        _augmentList.Visible = false;

        _statsSectionPanel.Width = contentWidth;
        _statsSectionPanel.Controls.Add(card);
        _statsSectionPanel.Controls.Add(_scanStatus);
        _statsSectionPanel.Controls.Add(_chatAugmentBar);
        _statsSectionPanel.Controls.Add(_augmentList);

        _quickChatSectionToggle.Width = contentWidth;
        _quickChatSectionToggle.FlatAppearance.BorderSize = 0;
        _quickChatSectionToggle.Click += (_, _) =>
        {
            _quickChatSectionPanel.Visible = !_quickChatSectionPanel.Visible;
            _quickChatSectionToggle.Text = _quickChatSectionPanel.Visible ? "▾ 快捷播报" : "▸ 快捷播报";
        };

        FlowLayoutPanel scopeBar = CreateChatScopeBar();
        scopeBar.Dock = DockStyle.None;
        scopeBar.Width = contentWidth;
        scopeBar.Padding = new Padding(0, 4, 0, 2);
        scopeBar.Margin = new Padding(0, 2, 0, 0);

        FlowLayoutPanel groups = CreateChatActionGroups(contentWidth);
        groups.Dock = DockStyle.None;
        groups.AutoSize = true;
        groups.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        groups.Width = contentWidth;
        groups.Padding = Padding.Empty;
        groups.Margin = Padding.Empty;

        _quickChatSectionPanel.Width = contentWidth;
        _quickChatSectionPanel.Controls.Add(scopeBar);
        _quickChatSectionPanel.Controls.Add(groups);

        scroll.Content.Controls.Add(_rosterBoard);
        scroll.Content.Controls.Add(_statsSectionToggle);
        scroll.Content.Controls.Add(_statsSectionPanel);
        scroll.Content.Controls.Add(_quickChatSectionToggle);
        scroll.Content.Controls.Add(_quickChatSectionPanel);

        SelectChatScope(_chatScope);

        _chatStatus.Height = 22;
        page.Controls.Add(scroll);
        page.Controls.Add(_chatStatus);
        page.Controls.Add(actions);
        return page;
    }

    private void UpdateStatsSectionToggleText(InGameOverlayDrawerState? state)
    {
        string arrow = _statsSectionPanel.Visible ? "▾" : "▸";
        string brief = string.Empty;
        if (state != null && state.CurrentGold > 0)
        {
            brief = $" · {state.GoldText}";
        }
        else if (!string.IsNullOrWhiteSpace(_liveSummary.Text))
        {
            int dot = _liveSummary.Text.IndexOf(" · ", StringComparison.Ordinal);
            string first = dot > 0 ? _liveSummary.Text[..dot] : _liveSummary.Text;
            if (!string.IsNullOrWhiteSpace(first) && first != "0 金")
            {
                brief = $" · {first}";
            }
        }

        _statsSectionToggle.Text = $"{arrow} 战况与海克斯{brief}";
    }

    private static readonly Color[] PartyBadgeColors =
    [
        Color.FromArgb(42, 102, 138),
        Color.FromArgb(136, 96, 30),
        Color.FromArgb(104, 68, 138),
        Color.FromArgb(46, 118, 76),
    ];

    private void RenderRosterList()
    {
        string key = string.Join(
            "|",
            _latestRoster.Select(r =>
                $"{r.PlayerKey}:{r.IsAlly}:{r.ChampionName}:{r.TierText}:{r.MasteryText}:{r.PartySize}:{r.PartyColorIndex}:{r.KillParticipationText}:{r.KdaText}"
            )
        );
        if (string.Equals(key, _renderedRosterKey, StringComparison.Ordinal))
        {
            return;
        }

        _renderedRosterKey = key;
        int boardWidth = DrawerWidth - 28;
        using var redraw = new RedrawSuspension(_rosterBoard);
        ClearChildControls(_rosterBoard);

        if (_latestRoster.Count == 0)
        {
            _rosterBoard.Controls.Add(
                new Label
                {
                    Width = boardWidth,
                    Height = 28,
                    ForeColor = MutedText,
                    TextAlign = ContentAlignment.MiddleLeft,
                    Text = "等待双方阵容、Tier 与熟练度数据…",
                }
            );
            return;
        }

        List<InGameRosterCompactRow> allies = _latestRoster.Where(r => r.IsAlly).ToList();
        List<InGameRosterCompactRow> enemies = _latestRoster.Where(r => !r.IsAlly).ToList();
        int rows = Math.Max(1, Math.Max(allies.Count, enemies.Count));

        var grid = new TableLayoutPanel
        {
            Width = boardWidth,
            Height = 17 + rows * 37,
            ColumnCount = 2,
            RowCount = rows + 1,
            BackColor = Surface,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 17f));
        for (int r = 0; r < rows; r++)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 37f));
        }

        grid.Controls.Add(CreateTeamColumnHeader("我方", LolChatCyan), 0, 0);
        grid.Controls.Add(CreateTeamColumnHeader("敌方", LolChatRed), 1, 0);

        for (int r = 0; r < rows; r++)
        {
            if (r < allies.Count)
            {
                grid.Controls.Add(CreateCompactRosterCell(allies[r], isRightCol: false), 0, r + 1);
            }

            if (r < enemies.Count)
            {
                grid.Controls.Add(CreateCompactRosterCell(enemies[r], isRightCol: true), 1, r + 1);
            }
        }

        _rosterBoard.Controls.Add(grid);
    }

    private Label CreateTeamColumnHeader(string text, Color color) =>
        new()
        {
            Dock = DockStyle.Fill,
            Font = _compactFont,
            ForeColor = color,
            Text = text,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(4, 0, 0, 0),
            Margin = Padding.Empty,
        };

    private Control CreateCompactRosterCell(InGameRosterCompactRow row, bool isRightCol)
    {
        var cell = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = row.Self ? Color.FromArgb(20, 52, 66) : CardSurface,
            Padding = new Padding(4, 2, 4, 2),
            Margin = new Padding(isRightCol ? 2 : 0, 1, isRightCol ? 0 : 2, 2),
        };

        var topLine = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 16,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = Padding.Empty,
            Padding = Padding.Empty,
        };
        topLine.Controls.Add(
            new Label
            {
                AutoSize = true,
                MaximumSize = new Size(76, 16),
                AutoEllipsis = true,
                Font = _compactFont,
                ForeColor = row.Self ? GoldText : (row.IsAlly ? LolChatCyan : PrimaryText),
                Text = row.ChampionName,
                Margin = new Padding(0, 0, 3, 0),
            }
        );

        if (!string.IsNullOrEmpty(row.TierText))
        {
            Color tierColor =
                row.TierText.StartsWith("OP", StringComparison.OrdinalIgnoreCase)
                || row.TierText.StartsWith("T1", StringComparison.OrdinalIgnoreCase)
                    ? GoldText
                    : AccentText;
            topLine.Controls.Add(
                new Label
                {
                    AutoSize = true,
                    Font = _compactFont,
                    BackColor = TabActiveSurface,
                    ForeColor = tierColor,
                    Text = row.TierText,
                    Padding = new Padding(2, 0, 2, 0),
                    Margin = new Padding(0, 0, 2, 0),
                }
            );
        }

        if (row.PartySize >= 2)
        {
            Color partyBg = PartyBadgeColors[Math.Abs(row.PartyColorIndex) % PartyBadgeColors.Length];
            topLine.Controls.Add(
                new Label
                {
                    AutoSize = true,
                    Font = _compactFont,
                    BackColor = partyBg,
                    ForeColor = Color.White,
                    Text = $"{row.PartySize}排",
                    Padding = new Padding(2, 0, 2, 0),
                    Margin = Padding.Empty,
                }
            );
        }

        var bottomParts = new List<string>(2);
        if (!string.IsNullOrEmpty(row.MasteryText))
        {
            bottomParts.Add(row.MasteryText);
        }

        if (!string.IsNullOrEmpty(row.KillParticipationText))
        {
            bottomParts.Add(row.KillParticipationText.Replace("参团", "参", StringComparison.Ordinal));
        }
        else if (!string.IsNullOrEmpty(row.KdaText))
        {
            bottomParts.Add(row.KdaText);
        }

        var bottomLine = new Label
        {
            Dock = DockStyle.Bottom,
            Height = 14,
            Font = _compactFont,
            ForeColor = MutedText,
            AutoEllipsis = true,
            Text = bottomParts.Count > 0 ? string.Join(" · ", bottomParts) : "—",
        };

        cell.Controls.Add(bottomLine);
        cell.Controls.Add(topLine);
        return cell;
    }

    private Panel CreateSummonerTab()
    {
        var page = new Panel { BackColor = Surface };
        var footer = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 38,
            Padding = new Padding(10, 5, 10, 5),
            WrapContents = false,
            BackColor = HeaderSurface,
        };
        _sendTimersButton.Click += (_, _) => SendTimersRequested?.Invoke(this, EventArgs.Empty);
        _clearTimersButton.Click += (_, _) => ClearTimersRequested?.Invoke(this, EventArgs.Empty);
        footer.Controls.Add(_sendTimersButton);
        footer.Controls.Add(_clearTimersButton);

        var hint = CreateInfoLabel(MutedText, 22);
        hint.Padding = new Padding(10, 4, 10, 0);
        hint.Text = "点击敌方技能开始倒计时，再点取消：";

        page.Controls.Add(_summonerList);
        page.Controls.Add(hint);
        page.Controls.Add(footer);
        return page;
    }

    private Panel CreateEnemyTab()
    {
        var page = new Panel { BackColor = Surface };
        var hint = CreateInfoLabel(MutedText, 22);
        hint.Padding = new Padding(10, 4, 10, 0);
        hint.Text = "敌方保命装与已识别硬控速查：";
        page.Controls.Add(_enemyIntelList);
        page.Controls.Add(hint);
        return page;
    }

    private Panel CreateChatHistoryTab()
    {
        var page = new Panel { BackColor = Surface };
        var actionsRow = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 30,
            Padding = new Padding(10, 3, 10, 2),
            WrapContents = false,
            BackColor = Surface,
        };
        _scanChatHistoryButton.Click += (_, _) => ScanChatHistoryRequested?.Invoke(this, EventArgs.Empty);
        _incrementalScanButton.Click += (_, _) => IncrementalScanChatHistoryRequested?.Invoke(this, EventArgs.Empty);
        _aiReplyChatButton.Enabled = false;
        _aiReplyChatButton.Click += (_, _) => TriggerReplySuggestion();
        _onlyPlayerChatButton.Click += (_, _) => ToggleOnlyPlayerChat();
        _clearChatHistoryButton.Click += (_, _) =>
        {
            ClearChildControls(_replySuggestionsPanel);
            _replySuggestionsPanel.Visible = false;
            ApplyChatHistory([], "已清空，点「提取」重新抓取。");
        };

        _copyAllMenuItem.Enabled = false;
        _copyAllMenuItem.Click += (_, _) => CopyAllChatHistory();
        _debugCaptureMenuItem.Click += (_, _) => ChatHistoryDebugCaptureToggleRequested?.Invoke(this, EventArgs.Empty);
        var openDebugItem = new ToolStripMenuItem("打开截图目录");
        openDebugItem.Click += (_, _) => OpenChatHistoryDebugFolderRequested?.Invoke(this, EventArgs.Empty);
        _chatMoreMenu.Items.Add(_copyAllMenuItem);
        _chatMoreMenu.Items.Add(new ToolStripSeparator());
        _chatMoreMenu.Items.Add(_debugCaptureMenuItem);
        _chatMoreMenu.Items.Add(openDebugItem);
        _chatMoreButton.Click += (_, _) => _chatMoreMenu.Show(_chatMoreButton, new Point(0, _chatMoreButton.Height));

        actionsRow.Controls.Add(_scanChatHistoryButton);
        actionsRow.Controls.Add(_incrementalScanButton);
        actionsRow.Controls.Add(_onlyPlayerChatButton);
        actionsRow.Controls.Add(_clearChatHistoryButton);
        actionsRow.Controls.Add(_chatMoreButton);

        _chatHistoryScroll.Content.Padding = new Padding(8, 4, 4, 6);

        Panel customInputBar = CreateCustomInputBar();
        _decomposePreviewStrip.TokenClicked += OnPreviewTokenClicked;

        page.Controls.Add(_chatHistoryScroll);
        page.Controls.Add(_replySuggestionsPanel);
        page.Controls.Add(_decomposePreviewStrip);
        page.Controls.Add(customInputBar);
        page.Controls.Add(_chatHistoryStatus);
        page.Controls.Add(actionsRow);
        return page;
    }

    private void TriggerReplySuggestion()
    {
        string instruction = _customInputBox.Text.Trim();
        SetTemporaryActivation(false);
        CustomInputFocusChanged?.Invoke(false);
        if (_chatAiBusy || (_chatHistoryEntries.Count == 0 && string.IsNullOrEmpty(instruction)))
        {
            return;
        }

        AiSuggestRepliesRequested?.Invoke(this, (_chatHistoryEntries, instruction));
    }

    private void ToggleOnlyPlayerChat()
    {
        _onlyPlayerChat = !_onlyPlayerChat;
        _onlyPlayerChatButton.BackColor = _onlyPlayerChat ? TabActiveSurface : CardSurface;
        _onlyPlayerChatButton.ForeColor = _onlyPlayerChat ? AccentText : MutedText;
        RenderChatHistoryList();
    }

    private void RenderChatHistoryList(bool scrollToBottom = false)
    {
        FlowLayoutPanel list = _chatHistoryScroll.Content;
        using var redraw = new RedrawSuspension(list);
        ClearChildControls(list);

        List<ChatHistoryEntry> visible = _onlyPlayerChat
            ? _chatHistoryEntries.Where(e => e.Kind is ChatMessageKind.Team or ChatMessageKind.All).ToList()
            : _chatHistoryEntries.ToList();

        int cardWidth = DrawerWidth - 28;
        if (visible.Count == 0)
        {
            string emptyText =
                _chatHistoryEntries.Count == 0
                    ? "暂无提取记录。安全时点「提取」全量抓取，或点「增量」只追最新一页。"
                    : "当前筛选下没有玩家发言，再点一次「只看人话」可恢复全部。";
            list.Controls.Add(
                new Label
                {
                    Width = cardWidth,
                    Height = 36,
                    Text = emptyText,
                    ForeColor = MutedText,
                    TextAlign = ContentAlignment.MiddleLeft,
                }
            );
            _chatHistoryScroll.ResetScroll();
            return;
        }

        foreach (ChatHistoryEntry entry in visible)
        {
            Control row = CreateChatEntryControl(entry, cardWidth);
            list.Controls.Add(row);
        }

        if (scrollToBottom)
        {
            list.PerformLayout();
            _chatHistoryScroll.ScrollToBottom();
        }
    }

    private static readonly Color LolChatCyan = Color.FromArgb(89, 184, 255);
    private static readonly Color LolChatRed = Color.FromArgb(232, 76, 76);
    private static readonly Color LolChatGold = Color.FromArgb(240, 168, 64);
    private static readonly Color LolChatWhite = Color.FromArgb(242, 245, 249);
    private static readonly Color LolChatTime = Color.FromArgb(184, 196, 212);

    private Control CreateChatEntryControl(ChatHistoryEntry entry, int cardWidth)
    {
        string plain = entry.FormatPlainText();
        Color normalBack = entry.Masked ? Color.FromArgb(46, 35, 16) : Surface;
        Color hoverBack = entry.Masked ? Color.FromArgb(58, 44, 20) : CardSurface;
        List<(string Text, Color Color)> spans = BuildChatSpans(entry);

        var row = new InlineChatLineRow(spans, normalBack, hoverBack, _uiFont, cardWidth);
        row.Click += (_, _) => TryCopyTextToClipboard(plain, "已复制该行到剪贴板。");
        return row;
    }

    private List<(string Text, Color Color)> BuildChatSpans(ChatHistoryEntry entry)
    {
        var spans = new List<(string Text, Color Color)>(5);
        if (!string.IsNullOrWhiteSpace(entry.Timestamp))
        {
            spans.Add(($"{entry.Timestamp} ", LolChatTime));
        }

        if (entry.Kind == ChatMessageKind.System || string.IsNullOrWhiteSpace(entry.Sender))
        {
            Color sysColor = entry.Text.StartsWith("未知的命令", StringComparison.Ordinal)
                ? LolChatWhite
                : (entry.Masked ? GoldText : LolChatGold);
            AppendSystemSpans(spans, entry.Text, sysColor);
            return spans;
        }

        string tag = entry.Kind switch
        {
            ChatMessageKind.Team => "[队伍] ",
            ChatMessageKind.All => "[所有人] ",
            _ => string.Empty,
        };
        string champ = string.IsNullOrWhiteSpace(entry.Champion) ? string.Empty : $" ({entry.Champion})";
        bool enemySender = entry.Kind == ChatMessageKind.All && IsEnemyChampion(entry.Champion);
        Color prefixColor = enemySender ? LolChatRed : LolChatCyan;
        spans.Add(($"{tag}{entry.Sender}{champ}: ", prefixColor));

        if (entry.Masked)
        {
            spans.Add((entry.Text, GoldText));
            return spans;
        }

        if (entry.Kind == ChatMessageKind.Ping)
        {
            AppendPingBodySpans(spans, entry.Text, entry.Champion, entry.SubKind);
            return spans;
        }

        spans.Add((entry.Text, LolChatWhite));
        return spans;
    }

    private void AppendPingBodySpans(
        List<(string Text, Color Color)> spans,
        string body,
        string senderChampion,
        ChatMessageSubKind subKind
    )
    {
        Color remainderColor = subKind == ChatMessageSubKind.PingSkillOrItem ? LolChatGold : LolChatWhite;
        string trimmed = body.Trim();
        string? matchedEnemy = FindLeadingChampion(trimmed, _enemyChampionNames);
        if (matchedEnemy != null)
        {
            spans.Add((matchedEnemy, LolChatRed));
            AppendPingRemainder(spans, trimmed[matchedEnemy.Length..], remainderColor);
            return;
        }

        var allyNames = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(senderChampion))
        {
            allyNames.Add(senderChampion);
        }

        if (!string.IsNullOrWhiteSpace(_selfChampionName))
        {
            allyNames.Add(_selfChampionName);
        }

        string? matchedAlly = FindLeadingChampion(trimmed, allyNames);
        if (matchedAlly != null)
        {
            spans.Add((matchedAlly, LolChatCyan));
            AppendPingRemainder(spans, trimmed[matchedAlly.Length..], remainderColor);
            return;
        }

        // Universal LoL ping format: "<gold skill/quest name> - <white status/progress>"
        int dashIdx = trimmed.IndexOf(" - ", StringComparison.Ordinal);
        if (dashIdx > 0)
        {
            spans.Add((trimmed[..dashIdx], LolChatGold));
            spans.Add((trimmed[dashIdx..], LolChatWhite));
            return;
        }

        spans.Add((trimmed, remainderColor));
    }

    private static void AppendPingRemainder(List<(string Text, Color Color)> spans, string remainder, Color color)
    {
        if (string.IsNullOrEmpty(remainder))
        {
            return;
        }

        string normalized = remainder.StartsWith(' ') ? remainder : " " + remainder;
        spans.Add((normalized, color));
    }

    private void AppendSystemSpans(List<(string Text, Color Color)> spans, string text, Color defaultColor)
    {
        string? enemy = FindLeadingChampion(text, _enemyChampionNames);
        if (enemy != null)
        {
            int split = FindSystemSubjectEnd(text, enemy.Length);
            spans.Add((text[..split], LolChatRed));
            if (split < text.Length)
            {
                spans.Add((text[split..], defaultColor));
            }

            return;
        }

        spans.Add((text, defaultColor));
    }

    private bool IsEnemyChampion(string champion) =>
        !string.IsNullOrWhiteSpace(champion) && _enemyChampionNames.Contains(champion.Trim());

    private static string? FindLeadingChampion(string text, IEnumerable<string> candidates)
    {
        string? best = null;
        foreach (string name in candidates)
        {
            if (
                !string.IsNullOrWhiteSpace(name)
                && text.StartsWith(name, StringComparison.Ordinal)
                && (best == null || name.Length > best.Length)
            )
            {
                best = name;
            }
        }

        return best;
    }

    private static int FindSystemSubjectEnd(string text, int start)
    {
        int i = start;
        while (i < text.Length)
        {
            if (text[i] is '(' or '（')
            {
                int close = text.IndexOfAny([')', '）'], i + 1);
                if (close > i)
                {
                    i = close + 1;
                    continue;
                }
            }

            break;
        }

        return i;
    }

    private sealed class InlineChatLineRow : Control
    {
        private const int PadX = 4;
        private const int PadY = 2;
        private const TextFormatFlags MeasureFlags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;

        private readonly List<(string Text, Color Color, Point Position)> _segments = [];
        private readonly Color _normalBack;
        private readonly Color _hoverBack;
        private bool _hovered;

        public InlineChatLineRow(
            IReadOnlyList<(string Text, Color Color)> spans,
            Color normalBack,
            Color hoverBack,
            Font font,
            int width
        )
        {
            _normalBack = normalBack;
            _hoverBack = hoverBack;
            Font = font;
            BackColor = normalBack;
            Cursor = Cursors.Hand;
            Margin = new Padding(0, 0, 0, 1);
            SetStyle(
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint,
                true
            );

            int totalHeight = LayoutSegments(spans, font, Math.Max(80, width - PadX * 2));
            Size = new Size(width, totalHeight);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hovered = true;
            BackColor = _hoverBack;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hovered = false;
            BackColor = _normalBack;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using var brush = new SolidBrush(_hovered ? _hoverBack : _normalBack);
            e.Graphics.FillRectangle(brush, ClientRectangle);
            foreach ((string text, Color color, Point pos) in _segments)
            {
                TextRenderer.DrawText(e.Graphics, text, Font, pos, color, MeasureFlags);
            }
        }

        private int LayoutSegments(IReadOnlyList<(string Text, Color Color)> spans, Font font, int contentWidth)
        {
            int lineHeight = Math.Max(16, TextRenderer.MeasureText("测", font, Size.Empty, MeasureFlags).Height + 1);
            int x = PadX;
            int y = PadY;

            foreach ((string text, Color color) in spans)
            {
                AppendWrapped(text, color, font, contentWidth, lineHeight, ref x, ref y);
            }

            return y + lineHeight + PadY;
        }

        private void AppendWrapped(
            string text,
            Color color,
            Font font,
            int contentWidth,
            int lineHeight,
            ref int x,
            ref int y
        )
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            int index = 0;
            while (index < text.Length)
            {
                int avail = Math.Max(16, PadX + contentWidth - x);
                int len = FitCharCount(text, index, avail, font);
                if (len == 0 && x > PadX)
                {
                    x = PadX;
                    y += lineHeight;
                    continue;
                }

                len = Math.Max(1, len);
                string chunk = text.Substring(index, len);
                _segments.Add((chunk, color, new Point(x, y)));
                int chunkWidth = TextRenderer.MeasureText(chunk, font, Size.Empty, MeasureFlags).Width;
                index += len;
                if (index < text.Length)
                {
                    x = PadX;
                    y += lineHeight;
                }
                else
                {
                    x += chunkWidth;
                }
            }
        }

        private static int FitCharCount(string text, int start, int maxWidth, Font font)
        {
            int remaining = text.Length - start;
            if (
                TextRenderer.MeasureText(text.Substring(start, remaining), font, Size.Empty, MeasureFlags).Width
                <= maxWidth
            )
            {
                return remaining;
            }

            int lo = 0;
            int hi = remaining;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) / 2;
                int w = TextRenderer.MeasureText(text.Substring(start, mid), font, Size.Empty, MeasureFlags).Width;
                if (w <= maxWidth)
                {
                    lo = mid;
                }
                else
                {
                    hi = mid - 1;
                }
            }

            return lo;
        }
    }

    private void CopyAllChatHistory()
    {
        if (_chatHistoryEntries.Count == 0)
        {
            return;
        }

        TryCopyTextToClipboard(
            string.Join(Environment.NewLine, _chatHistoryEntries.Select(e => e.FormatPlainText())),
            $"已复制全部 {_chatHistoryEntries.Count} 行到剪贴板。"
        );
    }

    private void TryCopyTextToClipboard(string text, string successMessage)
    {
        try
        {
            Clipboard.SetText(text);
            _chatHistoryStatus.Text = successMessage;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            _chatHistoryStatus.Text = "剪贴板正被占用，请重试。";
        }
    }

    private Panel CreateCustomInputBar()
    {
        var bar = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 30,
            BackColor = HeaderSurface,
            Padding = new Padding(8, 3, 8, 3),
        };
        _voiceButton.Dock = DockStyle.Left;
        _voiceButton.Height = 23;
        _voiceButton.Click += (_, _) => VoiceToggleRequested?.Invoke(this, EventArgs.Empty);
        _decomposeButton.Dock = DockStyle.Left;
        _decomposeButton.Height = 23;
        _decomposeButton.Click += (_, _) => ChatDecomposeCycleRequested?.Invoke(this, EventArgs.Empty);
        var leftButtons = new Panel
        {
            Dock = DockStyle.Left,
            Width = _voiceButton.Width + _decomposeButton.Width + 4,
            BackColor = HeaderSurface,
        };
        var decomposeWrap = new Panel
        {
            Dock = DockStyle.Right,
            Width = _decomposeButton.Width,
            BackColor = HeaderSurface,
        };
        decomposeWrap.Controls.Add(_decomposeButton);
        leftButtons.Controls.Add(_voiceButton);
        leftButtons.Controls.Add(decomposeWrap);
        _customInputBox.MouseDown += (_, _) => ActivateCustomInput();
        _customInputBox.Enter += (_, _) => CustomInputFocusChanged?.Invoke(true);
        _customInputBox.Leave += (_, _) => CustomInputFocusChanged?.Invoke(false);
        _customInputBox.TextChanged += (_, _) =>
        {
            RefreshDecomposePreview();
            UpdateChatHistoryActionButtons();
        };
        _customInputBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && e.Control)
            {
                e.SuppressKeyPress = true;
                TriggerReplySuggestion();
            }
            else if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                SubmitCustomInput();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                CancelCustomInput();
            }
        };
        _aiReplyChatButton.Dock = DockStyle.Left;
        _aiReplyChatButton.Height = 23;
        _customInputSendButton.Dock = DockStyle.Right;
        _customInputSendButton.Height = 23;
        _customInputSendButton.Click += (_, _) => SubmitCustomInput();

        var rightButtons = new Panel
        {
            Dock = DockStyle.Right,
            Width = _aiReplyChatButton.Width + _customInputSendButton.Width + 4,
            BackColor = HeaderSurface,
        };
        rightButtons.Controls.Add(_aiReplyChatButton);
        rightButtons.Controls.Add(_customInputSendButton);

        var inputWrap = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4, 0, 4, 0) };
        inputWrap.Controls.Add(_customInputBox);
        bar.Controls.Add(inputWrap);
        bar.Controls.Add(leftButtons);
        bar.Controls.Add(rightButtons);
        return bar;
    }

    private void ActivateCustomInput()
    {
        _allowActivation = true;
        CustomInputFocusChanged?.Invoke(true);
        if (!_customInputBox.Focused)
        {
            _customInputBox.Focus();
        }
    }

    private void RefreshDecomposePreview()
    {
        string raw = _customInputBox.Text.Trim();
        if (_decomposeMode == ChatDecomposeMode.Off || string.IsNullOrEmpty(raw))
        {
            _previewTokens = [];
            _decomposePreviewStrip.SetTokens(_previewTokens);
            _decomposePreviewStrip.Visible = false;
            return;
        }

        _previewTokens = ChatTextDecomposer.Shared.BuildTokens(
            raw,
            _decomposeMode,
            ChatDecomposePreferenceStore.Shared
        );
        _decomposePreviewStrip.SetTokens(_previewTokens);
        _decomposePreviewStrip.Visible = true;
    }

    private void OnPreviewTokenClicked(int index, bool isRightClick, Point location)
    {
        if (index < 0 || index >= _previewTokens.Count)
        {
            return;
        }

        ChatDecomposeToken current = _previewTokens[index];
        if (!current.HasAnyReplacement)
        {
            return;
        }

        if (isRightClick)
        {
            ShowTokenPickerMenu(index, current, location);
            return;
        }

        ChatDecomposeToken updated = ChatTextDecomposer.CycleToken(current);
        ApplyTokenChoice(updated);
    }

    private void ShowTokenPickerMenu(int index, ChatDecomposeToken token, Point location)
    {
        _tokenPickerMenu.Items.Clear();

        var resetItem = new ToolStripMenuItem(
            token.IsDecomposed ? $"还原「{token.Original}」（取消记住）" : $"✓ 原字「{token.Original}」"
        )
        {
            ForeColor = PrimaryText,
            BackColor = CardSurface,
        };
        resetItem.Click += (_, _) =>
        {
            if (index >= 0 && index < _previewTokens.Count)
            {
                ApplyTokenChoice(ChatTextDecomposer.ResetToken(_previewTokens[index]));
            }
        };
        _tokenPickerMenu.Items.Add(resetItem);

        if (token.Options.Count > 0)
        {
            _tokenPickerMenu.Items.Add(new ToolStripSeparator());
            foreach (string option in token.Options)
            {
                string choice = option;
                bool active = token.IsDecomposed && string.Equals(token.Display, choice, StringComparison.Ordinal);
                var item = new ToolStripMenuItem((active ? "✓ " : "   ") + "拆：" + choice)
                {
                    ForeColor = active ? GoldText : PrimaryText,
                    BackColor = CardSurface,
                };
                item.Click += (_, _) =>
                {
                    if (index >= 0 && index < _previewTokens.Count)
                    {
                        ApplyTokenChoice(ChatTextDecomposer.ApplyReplacement(_previewTokens[index], choice));
                    }
                };
                _tokenPickerMenu.Items.Add(item);
            }
        }

        if (token.SimilarOptions.Count > 0)
        {
            _tokenPickerMenu.Items.Add(new ToolStripSeparator());
            foreach (string sim in token.SimilarOptions)
            {
                string choice = sim;
                bool active = token.IsDecomposed && string.Equals(token.Display, choice, StringComparison.Ordinal);
                var item = new ToolStripMenuItem((active ? "✓ " : "   ") + "形：" + choice)
                {
                    ForeColor = active ? GoldText : AccentText,
                    BackColor = CardSurface,
                };
                item.Click += (_, _) =>
                {
                    if (index >= 0 && index < _previewTokens.Count)
                    {
                        ApplyTokenChoice(ChatTextDecomposer.Shared.ApplySimilar(_previewTokens[index], choice));
                    }
                };
                _tokenPickerMenu.Items.Add(item);
            }
        }

        _tokenPickerMenu.Show(_decomposePreviewStrip, location);
    }

    private void ApplyTokenChoice(ChatDecomposeToken updated)
    {
        // Apply the same choice to every occurrence of this character in the current sentence.
        for (int i = 0; i < _previewTokens.Count; i++)
        {
            if (_previewTokens[i].Original == updated.Original)
            {
                _previewTokens[i] = updated;
            }
        }

        if (updated.IsDecomposed)
        {
            ChatDecomposePreferenceStore.Shared.Remember(updated.Original, updated.Display);
            ChatDecomposeNoteChanged?.Invoke($"已记住「{updated.Original}→{updated.Display}」，下次自动替换。");
        }
        else
        {
            ChatDecomposePreferenceStore.Shared.Forget(updated.Original);
            ChatDecomposeNoteChanged?.Invoke($"已还原「{updated.Original}」并移出自动替换。");
        }

        _decomposePreviewStrip.SetTokens(_previewTokens);
    }

    private void SubmitCustomInput()
    {
        string raw = _customInputBox.Text.Trim();
        string outgoing =
            _decomposeMode != ChatDecomposeMode.Off && _previewTokens.Count > 0
                ? ChatTextDecomposer.JoinTokens(_previewTokens)
                : raw;
        SetTemporaryActivation(false);
        CustomInputFocusChanged?.Invoke(false);
        if (string.IsNullOrWhiteSpace(outgoing))
        {
            return;
        }

        _previewTokens = [];
        _decomposePreviewStrip.SetTokens(_previewTokens);
        _decomposePreviewStrip.Visible = false;
        _customInputBox.Clear();
        CustomInputSendRequested?.Invoke(outgoing);
    }

    private void CancelCustomInput()
    {
        SetTemporaryActivation(false);
        CustomInputFocusChanged?.Invoke(false);
    }

    private FlowLayoutPanel CreateChatActionGroups(int width)
    {
        var host = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = Surface,
            Padding = Padding.Empty,
        };
        AddChatGroup(
            host,
            width,
            "对局信息",
            [
                ("战绩", InGameQuickChatKind.Record),
                ("梯队", InGameQuickChatKind.Tier),
                ("开黑", InGameQuickChatKind.Party),
                ("熟练度", InGameQuickChatKind.Mastery),
            ]
        );
        AddChatGroup(
            host,
            width,
            "团战控制",
            [
                ("硬控", InGameQuickChatKind.HardControls),
                ("全控", InGameQuickChatKind.Controls),
                ("阵容", InGameQuickChatKind.Composition),
                ("连死", InGameQuickChatKind.DeathStreak),
            ]
        );
        AddChatGroup(
            host,
            width,
            "节奏强化",
            [
                ("炮车", InGameQuickChatKind.WaveSpawn),
                ("复活", InGameQuickChatKind.WaveDeaths),
                ("闪现", InGameQuickChatKind.Summoners),
                ("海克斯", InGameQuickChatKind.Augments),
            ]
        );
        return host;
    }

    private void AddChatGroup(
        FlowLayoutPanel host,
        int width,
        string groupTitle,
        (string Label, InGameQuickChatKind Kind)[] items
    )
    {
        host.Controls.Add(
            new Label
            {
                Width = width,
                Height = 17,
                Text = groupTitle,
                ForeColor = MutedText,
                Margin = new Padding(0, 4, 0, 2),
            }
        );

        var row = new TableLayoutPanel
        {
            Width = width,
            Height = 28,
            ColumnCount = items.Length,
            RowCount = 1,
            BackColor = Surface,
            Margin = Padding.Empty,
        };
        for (int i = 0; i < items.Length; i++)
        {
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / items.Length));
            var kind = items[i].Kind;
            var btn = new Button
            {
                Dock = DockStyle.Fill,
                Text = items[i].Label,
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(18, 50, 64),
                ForeColor = PrimaryText,
                Cursor = Cursors.Hand,
                Margin = new Padding(i == 0 ? 0 : 3, 0, 0, 0),
                TabStop = false,
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.Click += (_, _) => QuickChatRequested?.Invoke(kind, _chatScope);
            row.Controls.Add(btn, i, 0);
        }

        host.Controls.Add(row);
    }

    private FlowLayoutPanel CreateSoundBar()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            Height = 30,
            BackColor = Surface,
            Padding = new Padding(8, 3, 8, 2),
            WrapContents = false,
        };
        _soundCannonButton.Height = 23;
        _soundEnemyButton.Height = 23;
        _soundAllyButton.Height = 23;
        _soundSummonerButton.Height = 23;
        _soundRespawnButton.Height = 23;

        _soundCannonButton.Click += (_, _) =>
        {
            string next = _soundSettings.CannonSound switch
            {
                CannonSoundModes.Off => CannonSoundModes.Next,
                CannonSoundModes.Next => CannonSoundModes.Spawn,
                _ => CannonSoundModes.Off,
            };
            SoundSettingChanged?.Invoke(_soundSettings with { CannonSound = next }, _respawnSound);
        };
        _soundEnemyButton.Click += (_, _) =>
            SoundSettingChanged?.Invoke(_soundSettings with { EnemySound = !_soundSettings.EnemySound }, _respawnSound);
        _soundAllyButton.Click += (_, _) =>
            SoundSettingChanged?.Invoke(_soundSettings with { AllySound = !_soundSettings.AllySound }, _respawnSound);
        _soundSummonerButton.Click += (_, _) =>
            SoundSettingChanged?.Invoke(
                _soundSettings with
                {
                    SummonerSound = !_soundSettings.SummonerSound,
                },
                _respawnSound
            );
        _soundRespawnButton.Click += (_, _) => SoundSettingChanged?.Invoke(_soundSettings, !_respawnSound);

        bar.Controls.Add(_soundCannonButton);
        bar.Controls.Add(_soundEnemyButton);
        bar.Controls.Add(_soundAllyButton);
        bar.Controls.Add(_soundSummonerButton);
        bar.Controls.Add(_soundRespawnButton);
        return bar;
    }

    private FlowLayoutPanel CreateChatScopeBar()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 32,
            Padding = new Padding(10, 5, 10, 2),
            WrapContents = false,
            BackColor = Surface,
        };
        bar.Controls.Add(
            new Label
            {
                Width = 38,
                Height = 22,
                Text = "对象",
                ForeColor = MutedText,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 1, 4, 0),
            }
        );

        (string Text, InGameQuickChatScope Scope)[] scopes =
        [
            ("我方", InGameQuickChatScope.Own),
            ("敌方", InGameQuickChatScope.Enemy),
            ("双方", InGameQuickChatScope.Both),
        ];
        for (int i = 0; i < scopes.Length; i++)
        {
            var scope = scopes[i].Scope;
            var button = CreateActionButton(scopes[i].Text, CardSurface, MutedText, 52);
            button.Height = 23;
            button.Click += (_, _) => SelectChatScope(scope);
            _scopeButtons[i] = button;
            bar.Controls.Add(button);
        }

        var customButton = CreateActionButton("自定义", Color.FromArgb(18, 50, 64), AccentText, 58);
        customButton.Height = 23;
        customButton.Margin = new Padding(6, 0, 0, 0);
        customButton.Click += (_, _) => QuickChatRequested?.Invoke(InGameQuickChatKind.Custom, _chatScope);
        bar.Controls.Add(customButton);

        return bar;
    }

    private void SelectChatScope(InGameQuickChatScope scope)
    {
        _chatScope = scope;
        int activeIndex = scope switch
        {
            InGameQuickChatScope.Own => 0,
            InGameQuickChatScope.Enemy => 1,
            _ => 2,
        };
        for (int i = 0; i < _scopeButtons.Length; i++)
        {
            bool active = i == activeIndex;
            _scopeButtons[i].BackColor = active ? TabActiveSurface : CardSurface;
            _scopeButtons[i].ForeColor = active ? AccentText : MutedText;
        }
    }

    private TableLayoutPanel CreateChatActionGrid()
    {
        (string Label, InGameQuickChatKind Kind)[] items =
        [
            ("发战绩", InGameQuickChatKind.Record),
            ("发英雄梯队", InGameQuickChatKind.Tier),
            ("发开黑", InGameQuickChatKind.Party),
            ("发熟练度", InGameQuickChatKind.Mastery),
            ("发硬控", InGameQuickChatKind.HardControls),
            ("发全控制", InGameQuickChatKind.Controls),
            ("发阵容", InGameQuickChatKind.Composition),
            ("发连死赏金", InGameQuickChatKind.DeathStreak),
            ("发炮车兵线", InGameQuickChatKind.WaveSpawn),
            ("发复活时长", InGameQuickChatKind.WaveDeaths),
            ("发闪现冷却", InGameQuickChatKind.Summoners),
            ("发海克斯胜率", InGameQuickChatKind.Augments),
        ];

        int rows = (items.Length + 1) / 2;
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = rows,
            BackColor = Surface,
            Padding = new Padding(10, 4, 10, 6),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        for (int r = 0; r < rows; r++)
        {
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / rows));
        }

        for (int i = 0; i < items.Length; i++)
        {
            var kind = items[i].Kind;
            var button = new Button
            {
                Dock = DockStyle.Fill,
                Text = items[i].Label,
                FlatStyle = FlatStyle.Flat,
                BackColor = CardSurface,
                ForeColor = PrimaryText,
                Cursor = Cursors.Hand,
                Margin = new Padding(3),
            };
            button.FlatAppearance.BorderSize = 1;
            button.FlatAppearance.BorderColor = BorderColor;
            button.Click += (_, _) => QuickChatRequested?.Invoke(kind, _chatScope);
            grid.Controls.Add(button, i % 2, i / 2);
        }

        return grid;
    }

    private void RenderAugmentList(IReadOnlyList<InGameAugmentBadge> augments)
    {
        string key = string.Join("|", augments.Select(a => $"{a.AugmentId}:{a.Headline}:{a.IsBest}"));
        if (string.Equals(key, _renderedAugmentKey, StringComparison.Ordinal))
        {
            return;
        }

        _renderedAugmentKey = key;
        _augmentList.SuspendLayout();
        try
        {
            ClearChildControls(_augmentList);
            foreach (var item in augments.OrderByDescending(a => a.WinRate ?? -1).Take(4))
            {
                _augmentList.Controls.Add(
                    new Label
                    {
                        Width = DrawerWidth - 28,
                        Height = 20,
                        AutoEllipsis = true,
                        ForeColor = item.IsBest ? GoldText : PrimaryText,
                        Text = $"{(item.IsBest ? "★ " : "")}{item.Headline}  {item.Name}",
                        Margin = new Padding(0, 1, 0, 1),
                    }
                );
            }

            _augmentList.Visible = _augmentList.Controls.Count > 0;
        }
        finally
        {
            _augmentList.ResumeLayout();
        }
    }

    private void RenderEnemyTabs(IReadOnlyList<InGameEnemySpellRow> enemies)
    {
        string key = string.Join(
            "|",
            enemies.Select(e =>
                $"{e.PlayerKey}:{e.Level}:{string.Join(",", e.Spells.Select(s => s.ButtonText))}:{string.Join(",", e.SurvivalTags)}:{e.ControlSummary}"
            )
        );
        if (string.Equals(key, _renderedEnemyKey, StringComparison.Ordinal))
        {
            return;
        }

        _renderedEnemyKey = key;
        RenderSummonerRows(enemies);
        RenderEnemyIntelRows(enemies);
    }

    private void RenderSummonerRows(IReadOnlyList<InGameEnemySpellRow> enemies)
    {
        _summonerList.SuspendLayout();
        try
        {
            ClearChildControls(_summonerList);
            if (enemies.Count == 0)
            {
                _summonerList.Controls.Add(CreateEmptyRow("等待对局加载敌方召唤师技能…"));
                return;
            }

            foreach (var enemy in enemies.Take(5))
            {
                var row = new Panel
                {
                    Width = DrawerWidth - 24,
                    Height = 36,
                    BackColor = CardSurface,
                    Margin = new Padding(0, 2, 0, 2),
                    Padding = new Padding(6, 4, 6, 4),
                };
                var name = new Label
                {
                    Dock = DockStyle.Fill,
                    TextAlign = ContentAlignment.MiddleLeft,
                    ForeColor = PrimaryText,
                    AutoEllipsis = true,
                    Text = enemy.ChampionName,
                };
                var buttons = new FlowLayoutPanel
                {
                    Dock = DockStyle.Right,
                    Width = 154,
                    FlowDirection = FlowDirection.RightToLeft,
                    WrapContents = false,
                    BackColor = CardSurface,
                };
                foreach (var spell in enemy.Spells.Take(2).Reverse())
                {
                    string playerKey = enemy.PlayerKey;
                    int slot = spell.Slot;
                    double cd = spell.CooldownSeconds;
                    var btn = CreateActionButton(
                        spell.ButtonText,
                        spell.OnCooldown ? CooldownSurface : TabActiveSurface,
                        spell.OnCooldown ? GoldText : PrimaryText,
                        72
                    );
                    btn.Height = 26;
                    btn.Margin = new Padding(4, 1, 0, 1);
                    btn.Click += (_, _) => SummonerSpellClicked?.Invoke(playerKey, slot, cd);
                    buttons.Controls.Add(btn);
                }

                row.Controls.Add(name);
                row.Controls.Add(buttons);
                _summonerList.Controls.Add(row);
            }
        }
        finally
        {
            _summonerList.ResumeLayout();
        }
    }

    private void RenderEnemyIntelRows(IReadOnlyList<InGameEnemySpellRow> enemies)
    {
        _enemyIntelList.SuspendLayout();
        try
        {
            ClearChildControls(_enemyIntelList);
            if (enemies.Count == 0)
            {
                _enemyIntelList.Controls.Add(CreateEmptyRow("等待对局加载敌方阵容…"));
                return;
            }

            foreach (var enemy in enemies.Take(5))
            {
                var row = new Panel
                {
                    Width = DrawerWidth - 24,
                    Height = 44,
                    BackColor = CardSurface,
                    Margin = new Padding(0, 2, 0, 2),
                    Padding = new Padding(6, 3, 6, 3),
                };
                string survival =
                    enemy.SurvivalTags.Count > 0 ? " · " + string.Join("/", enemy.SurvivalTags) : string.Empty;
                var top = new Label
                {
                    Dock = DockStyle.Top,
                    Height = 19,
                    AutoEllipsis = true,
                    ForeColor = enemy.SurvivalTags.Count > 0 ? GoldText : PrimaryText,
                    Text = $"{enemy.ChampionName} Lv.{enemy.Level}{survival}",
                };
                var bottom = new Label
                {
                    Dock = DockStyle.Fill,
                    AutoEllipsis = true,
                    ForeColor = MutedText,
                    Text = string.IsNullOrEmpty(enemy.ControlSummary) ? "无明显硬控" : enemy.ControlSummary,
                };
                row.Controls.Add(bottom);
                row.Controls.Add(top);
                _enemyIntelList.Controls.Add(row);
            }
        }
        finally
        {
            _enemyIntelList.ResumeLayout();
        }
    }

    private static Label CreateEmptyRow(string text) =>
        new()
        {
            Width = DrawerWidth - 26,
            Height = 26,
            ForeColor = MutedText,
            Text = text,
            TextAlign = ContentAlignment.MiddleLeft,
        };

    private static Button CreateActionButton(string text, Color backColor, Color foreColor, int width)
    {
        var button = new Button
        {
            Text = text,
            Height = 26,
            Width = width,
            FlatStyle = FlatStyle.Flat,
            BackColor = backColor,
            ForeColor = foreColor,
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 6, 0),
        };
        button.FlatAppearance.BorderSize = 0;
        return button;
    }

    private static Label CreateInfoLabel(Color foreColor, int height) =>
        new()
        {
            Dock = DockStyle.Top,
            Height = height,
            TextAlign = ContentAlignment.MiddleLeft,
            ForeColor = foreColor,
            AutoEllipsis = true,
        };

    private static FlowLayoutPanel CreateListPanel() =>
        new()
        {
            Dock = DockStyle.Fill,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(10, 4, 10, 6),
            AutoScroll = false,
            BackColor = Surface,
        };

    private static void ClearChildControls(Control container)
    {
        foreach (Control control in container.Controls)
        {
            control.Dispose();
        }

        container.Controls.Clear();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tokenPickerMenu.Dispose();
            _chatMoreMenu.Dispose();
            _compactFont.Dispose();
            _uiFont.Dispose();
        }

        base.Dispose(disposing);
    }
}
