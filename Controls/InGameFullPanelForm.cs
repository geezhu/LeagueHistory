using League.Models;
using League.Services;

namespace League.Controls;

/// <summary>
/// Full-sized (~840x560) borderless tactical overlay panel opened on demand from the floating drawer.
/// Hosts 5v5 Roster, Controls &amp; Survival, Waves, ARAM Composition, and Champion Detail views.
/// </summary>
public sealed class InGameFullPanelForm : Form
{
    public const int PanelWidth = 840;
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
        Height = 34,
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
    private readonly Button[] _navButtons = new Button[5];
    private readonly Control[] _views = new Control[5];
    private readonly OverlayRosterView _rosterView;
    private readonly OverlayControlsView _controlsView;
    private readonly OverlayWavesView _wavesView;
    private readonly OverlayCompositionView _compositionView;
    private readonly Panel _detailHost = new() { Dock = DockStyle.Fill, BackColor = Surface };
    private readonly Button _voiceButton = CreateFooterButton("语音识别", 78, HeaderSurface, PrimaryText);
    private readonly Button _sendVoiceButton = CreateFooterButton("发语音", 64, AccentColors.Fill, Color.White);
    private readonly Label _footerStatus = new()
    {
        Dock = DockStyle.Fill,
        ForeColor = MutedText,
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(8, 0, 4, 0),
        AutoEllipsis = true,
    };
    private readonly Font _uiFont;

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
        _controlsView.SoundSettingChanged += (settings, respawn) => SoundSettingChanged?.Invoke(settings, respawn);
        _wavesView.QuickChatRequested += (kind, scope) => QuickChatRequested?.Invoke(kind, scope);
        _wavesView.SoundSettingChanged += (settings, respawn) => SoundSettingChanged?.Invoke(settings, respawn);
        _compositionView.QuickChatRequested += (kind, scope) => QuickChatRequested?.Invoke(kind, scope);

        _views[0] = _rosterView;
        _views[1] = _controlsView;
        _views[2] = _wavesView;
        _views[3] = _compositionView;
        _views[4] = _detailHost;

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
        _activeTab = Math.Clamp(index, 0, _views.Length - 1);
        for (int i = 0; i < _views.Length; i++)
        {
            bool active = i == _activeTab;
            _views[i].Visible = active;
            _navButtons[i].BackColor = active ? TabActiveSurface : HeaderSurface;
            _navButtons[i].ForeColor = active ? AccentText : MutedText;
        }
    }

    public void ApplySnapshot(
        OverlaySharedSnapshot snapshot,
        double gameTime,
        OverlayVoiceSnapshot voice,
        string status
    )
    {
        if (IsDisposed)
        {
            return;
        }

        _title.Text = $"对局战术面板 · {snapshot.Status}";
        _navButtons[3].Visible = snapshot.Composition != null;
        if (_activeTab == 3 && snapshot.Composition == null)
        {
            SelectTab(0);
        }

        _rosterView.ApplySnapshot(snapshot, gameTime);
        if (_activeTab == 1)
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

        ApplyVoiceFooter(voice, status);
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
            : (!string.IsNullOrEmpty(status) ? status : "点击任意玩家卡片查看英雄详情与战绩");
    }

    private void BuildHeader()
    {
        var close = new Button
        {
            Dock = DockStyle.Right,
            Width = 34,
            Text = "×",
            FlatStyle = FlatStyle.Flat,
            ForeColor = MutedText,
            BackColor = HeaderSurface,
            Cursor = Cursors.Hand,
            TabStop = false,
        };
        close.FlatAppearance.BorderSize = 0;
        close.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);

        WireDrag(_header);
        WireDrag(_title);
        _header.Controls.Add(_title);
        _header.Controls.Add(close);
    }

    private FlowLayoutPanel BuildNavBar()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 32,
            BackColor = HeaderSurface,
            Padding = new Padding(6, 3, 6, 3),
            WrapContents = false,
        };
        string[] labels = ["十人总览", "控制保命", "兵线详情", "阵容分析", "英雄详情"];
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

        _navButtons[4].Visible = false;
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
        var leftActions = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            Width = 370,
            WrapContents = false,
            BackColor = HeaderSurface,
        };
        var sendOwnTier = CreateFooterButton("发我方梯队", 84, Surface, GoldText);
        var sendEnemyTier = CreateFooterButton("发敌方梯队", 84, Surface, GoldText);
        var sendRecord = CreateFooterButton("发战绩", 62, Surface, PrimaryText);
        var sendParty = CreateFooterButton("发开黑", 62, Surface, PrimaryText);
        var sendDeath = CreateFooterButton("发连死", 62, Surface, PrimaryText);
        sendOwnTier.Click += (_, _) => QuickChatRequested?.Invoke(InGameQuickChatKind.Tier, InGameQuickChatScope.Own);
        sendEnemyTier.Click += (_, _) =>
            QuickChatRequested?.Invoke(InGameQuickChatKind.Tier, InGameQuickChatScope.Enemy);
        sendRecord.Click += (_, _) =>
            QuickChatRequested?.Invoke(InGameQuickChatKind.Record, InGameQuickChatScope.Enemy);
        sendParty.Click += (_, _) => QuickChatRequested?.Invoke(InGameQuickChatKind.Party, InGameQuickChatScope.Enemy);
        sendDeath.Click += (_, _) =>
            QuickChatRequested?.Invoke(InGameQuickChatKind.DeathStreak, InGameQuickChatScope.Own);

        leftActions.Controls.Add(sendOwnTier);
        leftActions.Controls.Add(sendEnemyTier);
        leftActions.Controls.Add(sendRecord);
        leftActions.Controls.Add(sendParty);
        leftActions.Controls.Add(sendDeath);

        _voiceButton.Dock = DockStyle.Right;
        _voiceButton.Click += (_, _) => VoiceToggleRequested?.Invoke(this, EventArgs.Empty);
        _sendVoiceButton.Dock = DockStyle.Right;
        _sendVoiceButton.Visible = false;
        _sendVoiceButton.Click += (_, _) => VoiceSendRequested?.Invoke(this, EventArgs.Empty);

        footer.Controls.Add(_footerStatus);
        footer.Controls.Add(leftActions);
        footer.Controls.Add(_voiceButton);
        footer.Controls.Add(_sendVoiceButton);
        return footer;
    }

    public void SetDetailTabVisible(bool visible, string title = "英雄详情")
    {
        _navButtons[4].Visible = visible;
        _navButtons[4].Text = title;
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
        btn.FlatAppearance.BorderColor = BorderColor;
        btn.FlatAppearance.BorderSize = 1;
        return btn;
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
