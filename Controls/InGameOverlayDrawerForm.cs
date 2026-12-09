using League.Models;

namespace League.Controls;

/// <summary>
/// Compact non-activating 4-tab tactical drawer (本局 / 闪现 / 敌方 / 发消息) opened from the in-game floating ball.
/// </summary>
public sealed class InGameOverlayDrawerForm : Form
{
    public const int DrawerWidth = 314;
    public const int DrawerHeight = 354;

    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int WmMouseActivate = 0x0021;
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
    private readonly Button _scanButton = CreateActionButton("识别海克斯", AccentColors.Fill, Color.White, 92);
    private readonly Button _sendAugmentsButton = CreateActionButton("发胜率", CardSurface, AccentText, 64);
    private readonly Button _clearButton = CreateActionButton("清除贴片", CardSurface, PrimaryText, 74);
    private readonly Label _liveSummary = CreateInfoLabel(GoldText, 22);
    private readonly Label _defenseLabel = CreateInfoLabel(PrimaryText, 20);
    private readonly Label _buildLabel = CreateInfoLabel(AccentText, 20);
    private readonly Label _tempoLabel = CreateInfoLabel(MutedText, 20);
    private readonly Label _scanStatus = CreateInfoLabel(MutedText, 22);
    private readonly FlowLayoutPanel _augmentList = CreateListPanel();

    // Tab 1: 闪现
    private readonly FlowLayoutPanel _summonerList = CreateListPanel();
    private readonly Button _sendTimersButton = CreateActionButton("播报冷却到聊天", AccentColors.Fill, Color.White, 124);
    private readonly Button _clearTimersButton = CreateActionButton("清空计时", CardSurface, PrimaryText, 78);

    // Tab 2: 敌方
    private readonly FlowLayoutPanel _enemyIntelList = CreateListPanel();

    // Tab 3: 发消息
    private readonly Button[] _scopeButtons = new Button[3];
    private readonly Label _chatStatus = new()
    {
        Dock = DockStyle.Bottom,
        Height = 34,
        Padding = new Padding(10, 2, 10, 4),
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = MutedText,
        BackColor = HeaderSurface,
        AutoEllipsis = true,
    };
    private InGameQuickChatScope _chatScope = InGameQuickChatScope.Enemy;

    private readonly Font _uiFont;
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
        ClientSize = new Size(DrawerWidth, DrawerHeight);
        Padding = new Padding(1);

        var header = CreateHeader();
        var tabs = CreateTabBar();
        var body = new Panel { Dock = DockStyle.Fill, BackColor = Surface };
        _tabPages[0] = CreateLiveTab();
        _tabPages[1] = CreateSummonerTab();
        _tabPages[2] = CreateEnemyTab();
        _tabPages[3] = CreateChatTab();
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
            m.Result = new IntPtr(MaNoActivate);
            return;
        }

        base.WndProc(ref m);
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
        _scanButton.Text = state.Scanning ? "识别中…" : "识别海克斯";
        _sendAugmentsButton.Visible = state.LastAugments.Count > 0;
        _clearButton.Visible = hasActiveBadges;
        _scanStatus.Text = state.ScanStatus;
        _chatStatus.Text = state.ChatStatus;

        _sendTimersButton.Enabled = hasActiveTimers;
        _clearTimersButton.Enabled = hasActiveTimers;

        RenderAugmentList(state.LastAugments);
        RenderEnemyTabs(state.Enemies);
    }

    private Panel CreateHeader()
    {
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 30,
            BackColor = HeaderSurface,
        };
        var close = new Button
        {
            Dock = DockStyle.Right,
            Width = 32,
            Text = "×",
            FlatStyle = FlatStyle.Flat,
            ForeColor = MutedText,
            BackColor = HeaderSurface,
            Cursor = Cursors.Hand,
        };
        close.FlatAppearance.BorderSize = 0;
        close.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        header.Controls.Add(_title);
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
        string[] labels = ["本局", "闪现", "敌方", "发消息"];
        for (int i = 0; i < 4; i++)
        {
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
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
            Height = 36,
            Padding = new Padding(10, 6, 10, 2),
            WrapContents = false,
            BackColor = Surface,
        };
        _scanButton.Click += (_, _) => ScanAugmentsRequested?.Invoke(this, EventArgs.Empty);
        _sendAugmentsButton.Click += (_, _) => SendAugmentsRequested?.Invoke(this, EventArgs.Empty);
        _clearButton.Click += (_, _) => ClearBadgesRequested?.Invoke(this, EventArgs.Empty);
        _sendAugmentsButton.Visible = false;
        _clearButton.Visible = false;
        actions.Controls.Add(_scanButton);
        actions.Controls.Add(_sendAugmentsButton);
        actions.Controls.Add(_clearButton);

        var statsContainer = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            Padding = new Padding(10, 4, 10, 4),
        };
        var card = new Panel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            BackColor = CardSurface,
            Padding = new Padding(6, 5, 6, 5),
        };
        card.Controls.Add(_tempoLabel);
        card.Controls.Add(_buildLabel);
        card.Controls.Add(_defenseLabel);
        card.Controls.Add(_liveSummary);
        statsContainer.Controls.Add(card);

        _scanStatus.Padding = new Padding(10, 2, 10, 0);
        page.Controls.Add(_augmentList);
        page.Controls.Add(_scanStatus);
        page.Controls.Add(statsContainer);
        page.Controls.Add(actions);
        return page;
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

    private Panel CreateChatTab()
    {
        var page = new Panel { BackColor = Surface };
        var scopeBar = CreateChatScopeBar();
        var grid = CreateChatActionGrid();
        page.Controls.Add(grid);
        page.Controls.Add(scopeBar);
        page.Controls.Add(_chatStatus);
        SelectChatScope(_chatScope);
        return page;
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
                        Width = DrawerWidth - 26,
                        Height = 20,
                        AutoEllipsis = true,
                        ForeColor = item.IsBest ? GoldText : PrimaryText,
                        Text = $"{(item.IsBest ? "★ " : "")}{item.Headline}  {item.Name}",
                        Margin = new Padding(0, 1, 0, 1),
                    }
                );
            }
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
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = BorderColor;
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
            _uiFont.Dispose();
        }

        base.Dispose(disposing);
    }
}
