using League.Models;
using League.Services;
using League.UIHelpers;

namespace League.Controls;

/// <summary>
/// Streamlined full-sized (~860x560) tactical overlay panel with master-detail Roster+Detail tab,
/// unified sound settings menu, and one-click collapse back to the compact drawer.
/// </summary>
public sealed class InGameFullPanelForm : Form
{
    public const int PanelWidth = 860;
    public const int PanelHeight = 560;

    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;
    private const int MaActivate = 1;

    private static readonly Color Surface = Color.FromArgb(8, 29, 40);
    private static readonly Color HeaderSurface = Color.FromArgb(14, 42, 54);
    private static readonly Color TabActiveSurface = Color.FromArgb(20, 62, 78);
    private static readonly Color BorderColor = Color.FromArgb(62, 114, 130);
    private static readonly Color PrimaryText = Color.FromArgb(232, 240, 244);
    private static readonly Color MutedText = Color.FromArgb(156, 182, 192);
    private static readonly Color GoldText = Color.FromArgb(245, 214, 122);
    private static readonly Color AccentText = Color.FromArgb(104, 232, 238);

    private readonly Panel _header = new()
    {
        Dock = DockStyle.Top,
        Height = 32,
        BackColor = HeaderSurface,
        Cursor = Cursors.SizeAll,
    };
    private readonly Label _title = new()
    {
        Dock = DockStyle.Fill,
        Text = "对局战术面板",
        ForeColor = PrimaryText,
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(10, 0, 0, 0),
        AutoEllipsis = true,
        Cursor = Cursors.SizeAll,
    };
    private readonly Button[] _navButtons = new Button[4];
    private readonly Control[] _views = new Control[4];
    private readonly OverlayRosterView _rosterView;
    private readonly OverlayControlsView _controlsView;
    private readonly OverlayWavesView _wavesView;
    private readonly OverlayCompositionView _compositionView;
    private readonly Panel _detailHost = new() { Dock = DockStyle.Fill, BackColor = Surface };
    private readonly ContextMenuStrip _soundMenu = new();
    private readonly ContextMenuStrip _sendMenu = new();
    private readonly Button _voiceButton = CreateFooterButton("🎙 语音", 74, Color.FromArgb(18, 52, 66), PrimaryText);
    private readonly Button _sendVoiceButton = CreateFooterButton("发语音", 60, AccentColors.Fill, Color.White);
    private readonly Label _footerStatus = new()
    {
        Dock = DockStyle.Fill,
        ForeColor = MutedText,
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(8, 0, 4, 0),
        AutoEllipsis = true,
    };
    private readonly Font _uiFont;

    private ControlSettings _soundSettings = ControlSettings.Default;
    private OverlaySharedSnapshot _lastSnapshot = OverlaySharedSnapshot.Empty;
    private double _lastGameTime;
    private int _lastSelectedSlot = -1;
    private bool _respawnSound = true;
    private int _activeTab;
    private bool _allowActivation;
    private bool _dragging;
    private Point _dragStartScreen;
    private Point _dragStartLocation;
    private Rectangle _dragClampBounds;

    public InGameFullPanelForm(Func<int, string> championName)
    {
        Text = "对局战术面板";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        BackColor = Surface;
        ForeColor = PrimaryText;
        Font = _uiFont = new Font("Microsoft YaHei UI", 9f);
        ClientSize = new Size(PanelWidth, PanelHeight);
        Padding = new Padding(1);

        _rosterView = new OverlayRosterView(championName);
        _controlsView = new OverlayControlsView(championName);
        _wavesView = new OverlayWavesView();
        _compositionView = new OverlayCompositionView();

        _rosterView.PlayerSelected += (slot, player) => PlayerSelected?.Invoke(slot, player);
        _rosterView.AllySummonerClicked += (key, spell) => AllySummonerClicked?.Invoke(key, spell);
        _rosterView.AllySummonerRightClicked += (key, spell) => AllySummonerRightClicked?.Invoke(key, spell);
        _controlsView.QuickChatRequested += (kind, scope) => QuickChatRequested?.Invoke(kind, scope);
        _wavesView.QuickChatRequested += (kind, scope) => QuickChatRequested?.Invoke(kind, scope);
        _compositionView.QuickChatRequested += (kind, scope) => QuickChatRequested?.Invoke(kind, scope);

        _views[0] = BuildMasterDetailPage();
        _views[1] = _controlsView;
        _views[2] = _wavesView;
        _views[3] = _compositionView;

        var body = new Panel { Dock = DockStyle.Fill, BackColor = Surface };
        foreach (var view in _views)
        {
            view.Dock = DockStyle.Fill;
            body.Controls.Add(view);
        }

        BuildHeader();
        var navBar = BuildNavBar();
        var footer = BuildFooter();

        Controls.Add(body);
        Controls.Add(navBar);
        Controls.Add(_header);
        Controls.Add(footer);

        SelectTab(0);
    }

    public event Action<int, LoadingPlayer>? PlayerSelected;

    public event Action<string, int>? AllySummonerClicked;

    public event Action<string, int>? AllySummonerRightClicked;

    public event Action<InGameQuickChatKind, InGameQuickChatScope>? QuickChatRequested;

    public event Action<ControlSettings, bool>? SoundSettingChanged;

    public event EventHandler? VoiceToggleRequested;

    public event EventHandler? VoiceSendRequested;

    public event EventHandler? CollapseToDrawerRequested;

    public event EventHandler? CloseRequested;

    public Panel DetailHost => _detailHost;

    public int ActiveTab => _activeTab;

    public bool IsDragging => _dragging;

    protected override bool ShowWithoutActivation => !_allowActivation;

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

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using var pen = new Pen(BorderColor);
        e.Graphics.DrawRectangle(pen, 0, 0, Width - 1, Height - 1);
    }

    public void SetTemporaryActivation(bool allow) => _allowActivation = allow;

    public void SetDragBounds(Rectangle bounds) => _dragClampBounds = bounds;

    public void SelectTab(int index)
    {
        using var redraw = new RedrawSuspension(this);
        _activeTab = Math.Clamp(index, 0, _views.Length - 1);
        for (int i = 0; i < _views.Length; i++)
        {
            bool active = i == _activeTab;
            _views[i].Visible = active;
            _navButtons[i].BackColor = active ? TabActiveSurface : HeaderSurface;
            _navButtons[i].ForeColor = active ? AccentText : MutedText;
        }

        RefreshActiveTab(_lastSnapshot, _lastGameTime, _lastSelectedSlot);
    }

    public void ApplyCountdowns(OverlaySharedSnapshot snapshot, double gameTime, int selectedSlot = -1)
    {
        if (IsDisposed)
        {
            return;
        }

        _lastSnapshot = snapshot;
        _lastGameTime = gameTime;
        _lastSelectedSlot = selectedSlot;
        if (_activeTab == 0)
        {
            _rosterView.ApplySnapshot(snapshot, gameTime, selectedSlot);
        }
        else if (_activeTab == 2)
        {
            _wavesView.ApplySnapshot(snapshot, gameTime);
        }
    }

    public void ApplySnapshot(
        OverlaySharedSnapshot snapshot,
        double gameTime,
        OverlayVoiceSnapshot voice,
        string status,
        int selectedSlot = -1
    )
    {
        if (IsDisposed)
        {
            return;
        }

        _lastSnapshot = snapshot;
        _lastGameTime = gameTime;
        _lastSelectedSlot = selectedSlot;
        _soundSettings = snapshot.SoundSettings;
        _respawnSound = snapshot.RespawnSoundEnabled;
        string clock = InGameOverlayDrawerState.FormatClock(gameTime);
        string mode =
            snapshot.Roster != null ? OverlayChampionDetailService.ModeName(snapshot.Roster.Queue) : "等待对局";
        _title.Text = $"对局战术面板  ·  {mode}  ·  {clock}";
        _navButtons[3].Visible = snapshot.Composition != null;
        if (_activeTab == 3 && snapshot.Composition == null)
        {
            SelectTab(0);
        }

        RefreshActiveTab(snapshot, gameTime, selectedSlot);
        ApplyVoiceFooter(voice, status);
    }

    private void RefreshActiveTab(OverlaySharedSnapshot snapshot, double gameTime, int selectedSlot)
    {
        if (_activeTab == 0)
        {
            _rosterView.ApplySnapshot(snapshot, gameTime, selectedSlot);
        }
        else if (_activeTab == 1)
        {
            _controlsView.ApplySnapshot(snapshot);
        }
        else if (_activeTab == 2)
        {
            _wavesView.ApplySnapshot(snapshot, gameTime);
        }
        else if (_activeTab == 3)
        {
            _compositionView.ApplySnapshot(snapshot);
        }
    }

    private Panel BuildMasterDetailPage()
    {
        var host = new Panel { Dock = DockStyle.Fill, BackColor = Surface };
        var leftPane = new Panel
        {
            Dock = DockStyle.Left,
            Width = 266,
            BackColor = Surface,
            Padding = new Padding(0, 0, 1, 0),
        };
        leftPane.Controls.Add(_rosterView);

        var divider = new Panel
        {
            Dock = DockStyle.Left,
            Width = 1,
            BackColor = BorderColor,
        };

        host.Controls.Add(_detailHost);
        host.Controls.Add(divider);
        host.Controls.Add(leftPane);
        return host;
    }

    private void ApplyVoiceFooter(OverlayVoiceSnapshot voice, string status)
    {
        _voiceButton.Text = voice.Phase switch
        {
            OverlayVoicePhase.Preparing => "准备…",
            OverlayVoicePhase.Listening => "停止录音",
            OverlayVoicePhase.Recognizing => "识别中…",
            OverlayVoicePhase.Ready => "重新录音",
            _ => "语音识别",
        };
        _voiceButton.Enabled = voice.Phase != OverlayVoicePhase.Recognizing;
        _sendVoiceButton.Visible = voice.CanSend;
        _footerStatus.ForeColor = voice.CanSend ? AccentText : MutedText;
        _footerStatus.Text = !string.IsNullOrEmpty(voice.Text)
            ? voice.Text
            : (!string.IsNullOrEmpty(status) ? status : "点击左侧任意玩家直接查看右侧详情");
    }

    private void BuildHeader()
    {
        var soundBtn = CreateHeaderButton("🔔 提示音 ▾", 84, GoldText);
        soundBtn.Click += (_, _) => ShowSoundMenu(soundBtn);

        var collapseBtn = CreateHeaderButton("⤡ 收起", 62, AccentText);
        collapseBtn.Click += (_, _) => CollapseToDrawerRequested?.Invoke(this, EventArgs.Empty);

        var closeBtn = CreateHeaderButton("×", 32, MutedText);
        closeBtn.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);

        WireDrag(_header);
        WireDrag(_title);
        _header.Controls.Add(_title);
        _header.Controls.Add(soundBtn);
        _header.Controls.Add(collapseBtn);
        _header.Controls.Add(closeBtn);
    }

    private void ShowSoundMenu(Control anchor)
    {
        _soundMenu.Items.Clear();
        AddToggleItem(
            "敌方保命装备提示音",
            _soundSettings.EnemySound,
            () =>
                SoundSettingChanged?.Invoke(
                    _soundSettings with
                    {
                        EnemySound = !_soundSettings.EnemySound,
                    },
                    _respawnSound
                )
        );
        AddToggleItem(
            "我方保命装备提示音",
            _soundSettings.AllySound,
            () =>
                SoundSettingChanged?.Invoke(
                    _soundSettings with
                    {
                        AllySound = !_soundSettings.AllySound,
                    },
                    _respawnSound
                )
        );
        AddToggleItem(
            "召唤师技能转好提示音",
            _soundSettings.SummonerSound,
            () =>
                SoundSettingChanged?.Invoke(
                    _soundSettings with
                    {
                        SummonerSound = !_soundSettings.SummonerSound,
                    },
                    _respawnSound
                )
        );
        AddToggleItem(
            "标记复活提示音",
            _respawnSound,
            () => SoundSettingChanged?.Invoke(_soundSettings, !_respawnSound)
        );
        _soundMenu.Items.Add(new ToolStripSeparator());
        AddToggleItem(
            "炮车提示音：关",
            _soundSettings.CannonSound == CannonSoundModes.Off,
            () => SoundSettingChanged?.Invoke(_soundSettings with { CannonSound = CannonSoundModes.Off }, _respawnSound)
        );
        AddToggleItem(
            "炮车提示音：提前一波",
            _soundSettings.CannonSound == CannonSoundModes.Next,
            () =>
                SoundSettingChanged?.Invoke(_soundSettings with { CannonSound = CannonSoundModes.Next }, _respawnSound)
        );
        AddToggleItem(
            "炮车提示音：出兵时",
            _soundSettings.CannonSound == CannonSoundModes.Spawn,
            () =>
                SoundSettingChanged?.Invoke(_soundSettings with { CannonSound = CannonSoundModes.Spawn }, _respawnSound)
        );
        _soundMenu.Show(anchor, new Point(0, anchor.Height));
    }

    private void AddToggleItem(string text, bool isChecked, Action onClick)
    {
        var item = new ToolStripMenuItem(text) { Checked = isChecked };
        item.Click += (_, _) => onClick();
        _soundMenu.Items.Add(item);
    }

    private FlowLayoutPanel BuildNavBar()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 30,
            BackColor = HeaderSurface,
            Padding = new Padding(6, 2, 6, 2),
            WrapContents = false,
        };
        string[] labels = ["对局与详情", "控制保命", "兵线", "阵容"];
        for (int i = 0; i < labels.Length; i++)
        {
            int idx = i;
            var btn = new Button
            {
                Width = 96,
                Height = 25,
                Text = labels[i],
                FlatStyle = FlatStyle.Flat,
                BackColor = HeaderSurface,
                ForeColor = MutedText,
                Cursor = Cursors.Hand,
                Margin = new Padding(2, 0, 4, 0),
                TabStop = false,
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.Click += (_, _) => SelectTab(idx);
            _navButtons[i] = btn;
            bar.Controls.Add(btn);
        }

        return bar;
    }

    private Panel BuildFooter()
    {
        var footer = new Panel
        {
            Dock = DockStyle.Bottom,
            Height = 34,
            BackColor = HeaderSurface,
            Padding = new Padding(8, 4, 8, 4),
        };
        var sendBtn = CreateFooterButton("发送 ▾", 68, Color.FromArgb(18, 52, 66), GoldText);
        sendBtn.Dock = DockStyle.Left;
        sendBtn.Click += (_, _) => ShowSendMenu(sendBtn);

        _voiceButton.Dock = DockStyle.Right;
        _voiceButton.Click += (_, _) => VoiceToggleRequested?.Invoke(this, EventArgs.Empty);
        _sendVoiceButton.Dock = DockStyle.Right;
        _sendVoiceButton.Visible = false;
        _sendVoiceButton.Click += (_, _) => VoiceSendRequested?.Invoke(this, EventArgs.Empty);

        footer.Controls.Add(_footerStatus);
        footer.Controls.Add(sendBtn);
        footer.Controls.Add(_voiceButton);
        footer.Controls.Add(_sendVoiceButton);
        return footer;
    }

    private void ShowSendMenu(Control anchor)
    {
        _sendMenu.Items.Clear();
        AddSendItem("发我方梯队", InGameQuickChatKind.Tier, InGameQuickChatScope.Own);
        AddSendItem("发敌方梯队", InGameQuickChatKind.Tier, InGameQuickChatScope.Enemy);
        _sendMenu.Items.Add(new ToolStripSeparator());
        AddSendItem("发敌方战绩", InGameQuickChatKind.Record, InGameQuickChatScope.Enemy);
        AddSendItem("发我方战绩", InGameQuickChatKind.Record, InGameQuickChatScope.Own);
        AddSendItem("发敌方开黑", InGameQuickChatKind.Party, InGameQuickChatScope.Enemy);
        AddSendItem("发我方熟练度", InGameQuickChatKind.Mastery, InGameQuickChatScope.Own);
        AddSendItem("发我方连死", InGameQuickChatKind.DeathStreak, InGameQuickChatScope.Own);
        _sendMenu.Items.Add(new ToolStripSeparator());
        AddSendItem("发敌方硬控", InGameQuickChatKind.HardControls, InGameQuickChatScope.Enemy);
        AddSendItem("发敌方全控制", InGameQuickChatKind.Controls, InGameQuickChatScope.Enemy);
        AddSendItem("发炮车兵线", InGameQuickChatKind.WaveSpawn, InGameQuickChatScope.Both);
        AddSendItem("发复活时长", InGameQuickChatKind.WaveDeaths, InGameQuickChatScope.Both);
        _sendMenu.Items.Add(new ToolStripSeparator());
        AddSendItem("发自定义消息", InGameQuickChatKind.Custom, InGameQuickChatScope.Both);
        _sendMenu.Show(anchor, new Point(0, -_sendMenu.PreferredSize.Height));
    }

    private void AddSendItem(string text, InGameQuickChatKind kind, InGameQuickChatScope scope)
    {
        var item = new ToolStripMenuItem(text);
        item.Click += (_, _) => QuickChatRequested?.Invoke(kind, scope);
        _sendMenu.Items.Add(item);
    }

    private void WireDrag(Control control)
    {
        control.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            _dragging = true;
            _dragStartScreen = Cursor.Position;
            _dragStartLocation = Location;
        };
        control.MouseMove += (_, _) =>
        {
            if (!_dragging)
            {
                return;
            }

            Point current = Cursor.Position;
            int nextX = _dragStartLocation.X + (current.X - _dragStartScreen.X);
            int nextY = _dragStartLocation.Y + (current.Y - _dragStartScreen.Y);
            if (!_dragClampBounds.IsEmpty)
            {
                nextX = Math.Clamp(
                    nextX,
                    _dragClampBounds.Left,
                    Math.Max(_dragClampBounds.Left, _dragClampBounds.Right - Width)
                );
                nextY = Math.Clamp(
                    nextY,
                    _dragClampBounds.Top,
                    Math.Max(_dragClampBounds.Top, _dragClampBounds.Bottom - Height)
                );
            }

            Location = new Point(nextX, nextY);
        };
        control.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                _dragging = false;
            }
        };
    }

    private static Button CreateHeaderButton(string text, int width, Color fore)
    {
        var btn = new Button
        {
            Dock = DockStyle.Right,
            Width = width,
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = HeaderSurface,
            ForeColor = fore,
            Cursor = Cursors.Hand,
            TabStop = false,
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }

    private static Button CreateFooterButton(string text, int width, Color back, Color fore)
    {
        var btn = new Button
        {
            Width = width,
            Height = 25,
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = back,
            ForeColor = fore,
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 4, 0),
            TabStop = false,
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _soundMenu.Dispose();
            _sendMenu.Dispose();
            _uiFont.Dispose();
        }

        base.Dispose(disposing);
    }
}
