using System.Drawing.Drawing2D;
using System.Globalization;
using League.Models;
using League.Services;

namespace League.Controls;

/// <summary>
/// Standalone draggable, collapsible, opacity-adjustable mini wave strip floating above the game
/// (WinForms counterpart of the Game Bar "League 兵线" mini widget). Never steals keyboard focus.
/// </summary>
public sealed class InGameWaveStripForm : Form
{
    public const int StripWidth = 340;
    public const int CollapsedHeight = 36;
    private const int HeaderHeight = 32;
    private const int LaneRowHeight = 24;
    private const int ActionBarHeight = 30;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;

    private static readonly Color Surface = Color.FromArgb(8, 29, 40);
    private static readonly Color HeaderSurface = Color.FromArgb(14, 42, 54);
    private static readonly Color ButtonSurface = Color.FromArgb(18, 52, 66);
    private static readonly Color BorderColor = Color.FromArgb(62, 114, 130);
    private static readonly Color PrimaryText = Color.FromArgb(232, 240, 244);
    private static readonly Color MutedText = Color.FromArgb(156, 182, 192);
    private static readonly Color GoldText = Color.FromArgb(245, 214, 122);
    private static readonly Color AccentText = Color.FromArgb(104, 232, 238);
    private static readonly Color AllyColor = Color.FromArgb(72, 198, 206);
    private static readonly Color EnemyColor = Color.FromArgb(236, 118, 98);
    private static readonly Color TrackColor = Color.FromArgb(28, 60, 74);

    private readonly Panel _header = new()
    {
        Dock = DockStyle.Top,
        Height = HeaderHeight,
        BackColor = HeaderSurface,
        Cursor = Cursors.SizeAll,
    };
    private readonly Label _waveLabel = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = PrimaryText,
        Padding = new Padding(8, 0, 0, 0),
        AutoEllipsis = true,
        Cursor = Cursors.SizeAll,
    };
    private readonly Label _deathLabel = new()
    {
        Dock = DockStyle.Right,
        Width = 86,
        TextAlign = ContentAlignment.MiddleRight,
        ForeColor = MutedText,
        Padding = new Padding(0, 0, 4, 0),
    };
    private readonly Button _collapseButton = CreateHeaderButton("▾", 26);
    private readonly Button _opacityButton = CreateHeaderButton("透", 26);
    private readonly Button _closeButton = CreateHeaderButton("×", 24);
    private readonly LaneCanvas _lanesPanel = new() { Dock = DockStyle.Fill, BackColor = Surface };
    private readonly Panel _actionBar = new()
    {
        Dock = DockStyle.Bottom,
        Height = ActionBarHeight,
        BackColor = HeaderSurface,
        Padding = new Padding(6, 3, 6, 3),
    };
    private readonly Button _voiceButton = CreateActionButton("语音", ButtonSurface, PrimaryText, 62);
    private readonly Button _sendVoiceButton = CreateActionButton("发语音", AccentColors.Fill, Color.White, 56);
    private readonly Button _augmentButton = CreateActionButton("识海克斯", ButtonSurface, GoldText, 68);
    private readonly Label _actionStatus = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = MutedText,
        AutoEllipsis = true,
        Padding = new Padding(6, 0, 4, 0),
        Cursor = Cursors.Hand,
    };
    private readonly ToolTip _tips = new() { ShowAlways = true };
    private readonly Font _uiFont;

    private MinionWaveForecast? _waves;
    private double _gameTime;
    private bool _isDead;
    private double _respawnSeconds;
    private bool _isMayhem;
    private bool _collapsed;
    private int _opacityPercent = 82;
    private OverlayVoiceSnapshot _voice = OverlayVoiceSnapshot.Empty;
    private ChatAugmentChampionEntry? _chatAugment;
    private bool _dragging;
    private Point _dragStartScreen;
    private Point _dragStartLocation;
    private Rectangle _dragClampBounds;

    public InGameWaveStripForm()
    {
        Text = "兵线浮条";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;
        BackColor = Surface;
        ForeColor = PrimaryText;
        Font = _uiFont = new Font("Microsoft YaHei UI", 8.5f);
        Padding = new Padding(1);
        ClientSize = new Size(StripWidth, CollapsedHeight);

        _collapseButton.Click += (_, _) => ToggleCollapsed();
        _opacityButton.Click += (_, _) => CycleOpacity();
        _closeButton.Click += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        _voiceButton.Click += (_, _) => VoiceToggleRequested?.Invoke(this, EventArgs.Empty);
        _sendVoiceButton.Click += (_, _) => VoiceSendRequested?.Invoke(this, EventArgs.Empty);
        _augmentButton.Click += (_, _) => AugmentScanRequested?.Invoke(this, EventArgs.Empty);
        _actionStatus.Click += (_, _) => ChatAugmentCycleRequested?.Invoke(this, EventArgs.Empty);

        WireDrag(_header);
        WireDrag(_waveLabel);
        WireDrag(_deathLabel);

        _header.Controls.Add(_waveLabel);
        _header.Controls.Add(_deathLabel);
        _header.Controls.Add(_opacityButton);
        _header.Controls.Add(_collapseButton);
        _header.Controls.Add(_closeButton);

        _voiceButton.Dock = DockStyle.Left;
        _sendVoiceButton.Dock = DockStyle.Right;
        _augmentButton.Dock = DockStyle.Right;
        _actionBar.Controls.Add(_actionStatus);
        _actionBar.Controls.Add(_voiceButton);
        _actionBar.Controls.Add(_augmentButton);
        _actionBar.Controls.Add(_sendVoiceButton);

        Controls.Add(_lanesPanel);
        Controls.Add(_actionBar);
        Controls.Add(_header);

        _tips.SetToolTip(_opacityButton, "点击循环调整透明度");
        _tips.SetToolTip(_collapseButton, "收起或展开兵线进度条");
        UpdateLayoutHeight();
        ApplyOpacity(_opacityPercent);
    }

    public event EventHandler? CloseRequested;

    public event Action<bool>? CollapsedChanged;

    public event Action<int>? OpacityChanged;

    public event Action<Rectangle>? PositionCommitted;

    public event EventHandler? VoiceToggleRequested;

    public event EventHandler? VoiceSendRequested;

    public event EventHandler? AugmentScanRequested;

    public event EventHandler? ChatAugmentCycleRequested;

    public bool IsDragging => _dragging;

    public bool IsCollapsed => _collapsed;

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

    public void Configure(bool collapsed, int opacityPercent, Rectangle dragBounds)
    {
        _dragClampBounds = dragBounds;
        if (_collapsed != collapsed)
        {
            _collapsed = collapsed;
            _collapseButton.Text = _collapsed ? "▾" : "▴";
            UpdateLayoutHeight();
        }

        ApplyOpacity(opacityPercent);
    }

    public void PlaceAt(Point location)
    {
        if (!_dragging && Location != location)
        {
            Location = location;
        }
    }

    public void ApplyState(
        MinionWaveForecast? waves,
        double gameTime,
        bool isDead,
        double respawnSeconds,
        bool isMayhem,
        OverlayVoiceSnapshot voice,
        ChatAugmentChampionEntry? chatAugment
    )
    {
        if (IsDisposed)
        {
            return;
        }

        _waves = waves;
        _gameTime = gameTime;
        _isDead = isDead;
        _respawnSeconds = respawnSeconds;
        _isMayhem = isMayhem;
        _voice = voice;
        _chatAugment = chatAugment;

        RenderHeader();
        RenderActionBar();
        _lanesPanel.UpdateData(waves, gameTime);
        UpdateLayoutHeight();
    }

    private void RenderHeader()
    {
        if (_waves == null || _waves.Spawns.Length == 0)
        {
            _waveLabel.ForeColor = MutedText;
            _waveLabel.Text = "兵线：等待对局数据…";
        }
        else
        {
            var next = _waves.Spawns.FirstOrDefault(s => s.Time >= _gameTime) ?? _waves.Spawns[0];
            int nextSec = Math.Max(0, (int)Math.Ceiling(next.Time - _gameTime));
            bool isCannon = next.Siege > 0;
            var nextCannon = _waves.Spawns.FirstOrDefault(s => s.Siege > 0 && s.Time >= _gameTime);
            string cannonTail =
                !isCannon && nextCannon != null
                    ? $" · 炮车 {Math.Max(0, (int)Math.Ceiling(nextCannon.Time - _gameTime))}s"
                    : string.Empty;
            _waveLabel.ForeColor = isCannon ? GoldText : PrimaryText;
            _waveLabel.Text = $"#{next.Number} {(isCannon ? "炮车" : "普通")} {nextSec}s{cannonTail}";
        }

        if (_isDead && _respawnSeconds > 0.5)
        {
            _deathLabel.ForeColor = EnemyColor;
            _deathLabel.Text = $"复活 {Math.Ceiling(_respawnSeconds).ToString("0", CultureInfo.InvariantCulture)}s";
            _tips.SetToolTip(_deathLabel, "当前阵亡复活倒计时");
        }
        else if (_waves?.Deaths.FirstOrDefault(d => d.Self) is { } selfCost)
        {
            _deathLabel.ForeColor = _waves.DeathAdvice?.Verdict == DeathTimingVerdict.Good ? AccentText : MutedText;
            _deathLabel.Text = $"阵亡 {Math.Ceiling(selfCost.Seconds).ToString("0", CultureInfo.InvariantCulture)}s";
            string tip =
                _waves.DeathAdvice != null
                    ? $"{_waves.DeathAdvice.Verdict}：{string.Join("；", _waves.DeathAdvice.Factors.Select(DeathTimingAdvice.Describe))}"
                    : "现在阵亡预计需要等待的复活时间";
            _tips.SetToolTip(_deathLabel, tip);
        }
        else
        {
            _deathLabel.Text = string.Empty;
        }
    }

    private void RenderActionBar()
    {
        _voiceButton.Text = _voice.Phase switch
        {
            OverlayVoicePhase.Preparing => "准备…",
            OverlayVoicePhase.Listening => "停止",
            OverlayVoicePhase.Recognizing => "识别中",
            OverlayVoicePhase.Ready => "重录",
            _ => "语音",
        };
        _voiceButton.Enabled = _voice.Phase != OverlayVoicePhase.Recognizing;
        _sendVoiceButton.Visible = _voice.CanSend;
        _augmentButton.Visible = _isMayhem && !_voice.IsBusy && !_voice.CanSend;

        if (_voice.IsBusy || _voice.CanSend || _voice.Phase == OverlayVoicePhase.Error)
        {
            _actionStatus.ForeColor = _voice.CanSend ? AccentText : MutedText;
            _actionStatus.Text = string.IsNullOrEmpty(_voice.Text) ? _voice.Status : _voice.Text;
            _tips.SetToolTip(_actionStatus, _actionStatus.Text);
        }
        else if (_chatAugment != null)
        {
            _actionStatus.ForeColor = GoldText;
            string names = string.Join("、", _chatAugment.Augments.Select(a => a.Name));
            _actionStatus.Text = $"{_chatAugment.DisplayPrefix}：{names}";
            _tips.SetToolTip(_actionStatus, $"{_actionStatus.Text}（点击切换英雄）");
        }
        else
        {
            _actionStatus.ForeColor = MutedText;
            _actionStatus.Text = _isMayhem ? "点「语音」说话或「识海克斯」" : "点击「语音」离线转文字";
        }
    }

    private void ToggleCollapsed()
    {
        _collapsed = !_collapsed;
        _collapseButton.Text = _collapsed ? "▾" : "▴";
        UpdateLayoutHeight();
        CollapsedChanged?.Invoke(_collapsed);
    }

    private void CycleOpacity()
    {
        int next = _opacityPercent switch
        {
            >= 90 => 70,
            >= 65 => 45,
            _ => 95,
        };
        ApplyOpacity(next);
        OpacityChanged?.Invoke(next);
    }

    private void ApplyOpacity(int percent)
    {
        _opacityPercent = Math.Clamp(percent, 25, 100);
        Opacity = _opacityPercent / 100.0;
    }

    private void UpdateLayoutHeight()
    {
        _lanesPanel.Visible = !_collapsed;
        _actionBar.Visible = !_collapsed;
        int laneCount = Math.Clamp(_waves?.Lanes.Length ?? 1, 1, 3);
        int desiredHeight = _collapsed
            ? CollapsedHeight
            : HeaderHeight + laneCount * LaneRowHeight + ActionBarHeight + 6;
        if (ClientSize.Height != desiredHeight || ClientSize.Width != StripWidth)
        {
            ClientSize = new Size(StripWidth, desiredHeight);
        }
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
                    _dragClampBounds.Left + 4,
                    Math.Max(_dragClampBounds.Left + 4, _dragClampBounds.Right - Width - 4)
                );
                nextY = Math.Clamp(
                    nextY,
                    _dragClampBounds.Top + 4,
                    Math.Max(_dragClampBounds.Top + 4, _dragClampBounds.Bottom - Height - 4)
                );
            }

            Location = new Point(nextX, nextY);
        };
        control.MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || !_dragging)
            {
                return;
            }

            _dragging = false;
            PositionCommitted?.Invoke(Bounds);
        };
    }

    private static Button CreateHeaderButton(string text, int width)
    {
        var button = new Button
        {
            Dock = DockStyle.Right,
            Width = width,
            Text = text,
            FlatStyle = FlatStyle.Flat,
            ForeColor = MutedText,
            BackColor = HeaderSurface,
            Cursor = Cursors.Hand,
            TabStop = false,
        };
        button.FlatAppearance.BorderSize = 0;
        return button;
    }

    private static Button CreateActionButton(string text, Color back, Color fore, int width)
    {
        var button = new Button
        {
            Width = width,
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = back,
            ForeColor = fore,
            Cursor = Cursors.Hand,
            TabStop = false,
            Margin = new Padding(2, 0, 2, 0),
        };
        button.FlatAppearance.BorderColor = BorderColor;
        button.FlatAppearance.BorderSize = 1;
        return button;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
            _uiFont.Dispose();
        }

        base.Dispose(disposing);
    }

    private sealed class LaneCanvas : Panel
    {
        private MinionWaveForecast? _waves;
        private double _gameTime;

        public LaneCanvas()
        {
            DoubleBuffered = true;
            SetStyle(
                ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint,
                true
            );
        }

        public void UpdateData(MinionWaveForecast? waves, double gameTime)
        {
            _waves = waves;
            _gameTime = gameTime;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Surface);

            if (_waves == null || _waves.Lanes.Length == 0)
            {
                TextRenderer.DrawText(
                    g,
                    "进入对局后显示兵线进度条",
                    Font,
                    new Rectangle(8, 4, Width - 16, Height - 8),
                    MutedText,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left
                );
                return;
            }

            using var trackBrush = new SolidBrush(TrackColor);
            using var allyBrush = new SolidBrush(AllyColor);
            using var enemyBrush = new SolidBrush(EnemyColor);
            using var deadBrush = new SolidBrush(Color.FromArgb(72, 92, 102));
            using var cannonBrush = new SolidBrush(GoldText);
            using var meetBrush = new SolidBrush(Color.FromArgb(220, 232, 240));

            for (int i = 0; i < _waves.Lanes.Length; i++)
            {
                DrawLaneRow(
                    g,
                    _waves.Lanes[i],
                    i * LaneRowHeight + 2,
                    trackBrush,
                    allyBrush,
                    enemyBrush,
                    deadBrush,
                    cannonBrush,
                    meetBrush
                );
            }
        }

        private void DrawLaneRow(
            Graphics g,
            LaneWaveForecast lane,
            int rowTop,
            Brush trackBrush,
            Brush allyBrush,
            Brush enemyBrush,
            Brush deadBrush,
            Brush cannonBrush,
            Brush meetBrush
        )
        {
            int barLeft = 36;
            int barWidth = Math.Max(60, Width - 88);
            int barY = rowTop + 9;

            TextRenderer.DrawText(
                g,
                lane.Name,
                Font,
                new Rectangle(6, rowTop, 28, LaneRowHeight - 2),
                MutedText,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left
            );
            g.FillRectangle(trackBrush, barLeft, barY, barWidth, 4);

            if (lane.Progress is { } progress)
            {
                DrawLaneProgress(
                    g,
                    progress,
                    barLeft,
                    barWidth,
                    barY,
                    allyBrush,
                    enemyBrush,
                    deadBrush,
                    cannonBrush,
                    meetBrush
                );
            }

            int eta = Math.Max(0, (int)Math.Ceiling(lane.Ally.From - _gameTime));
            TextRenderer.DrawText(
                g,
                $"{eta}s",
                Font,
                new Rectangle(barLeft + barWidth + 4, rowTop, 42, LaneRowHeight - 2),
                PrimaryText,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Right
            );
        }

        private void DrawLaneProgress(
            Graphics g,
            LaneProgress progress,
            int barLeft,
            int barWidth,
            int barY,
            Brush allyBrush,
            Brush enemyBrush,
            Brush deadBrush,
            Brush cannonBrush,
            Brush meetBrush
        )
        {
            foreach (var marker in progress.Markers)
            {
                int x = barLeft + (int)Math.Round(Math.Clamp(marker.At, 0, 1) * barWidth);
                var brush =
                    !marker.Alive ? deadBrush
                    : marker.Ally ? allyBrush
                    : enemyBrush;
                int size = marker.Kind == LaneStructureKind.Nexus ? 6 : 5;
                g.FillRectangle(brush, x - size / 2, barY - size / 2 + 2, size, size);
            }

            foreach (var wave in progress.Waves)
            {
                double elapsed = _gameTime - wave.Time;
                if (elapsed < 0 || progress.Length <= 0 || wave.Speed <= 0)
                {
                    continue;
                }

                double delta = (elapsed * wave.Speed + wave.Bonus) / progress.Length;
                double allyPos = progress.Spawn + delta;
                double enemyPos = progress.EnemySpawn - delta;
                if (allyPos <= enemyPos && allyPos is >= 0 and <= 1)
                {
                    int ax = barLeft + (int)Math.Round(allyPos * barWidth);
                    g.FillEllipse(wave.Cannon ? cannonBrush : allyBrush, ax - 3, barY - 1, 6, 6);
                }

                if (enemyPos >= allyPos && enemyPos is >= 0 and <= 1)
                {
                    int ex = barLeft + (int)Math.Round(enemyPos * barWidth);
                    g.FillEllipse(wave.Cannon ? cannonBrush : enemyBrush, ex - 3, barY - 1, 6, 6);
                }
            }

            double frontAlly = progress
                .Markers.Where(m => m.Ally && m.Alive)
                .Select(m => m.At)
                .DefaultIfEmpty(progress.Spawn)
                .Max();
            double frontEnemy = progress
                .Markers.Where(m => !m.Ally && m.Alive)
                .Select(m => m.At)
                .DefaultIfEmpty(progress.EnemySpawn)
                .Min();
            int mx = barLeft + (int)Math.Round(Math.Clamp((frontAlly + frontEnemy) / 2.0, 0, 1) * barWidth);
            g.FillPolygon(
                meetBrush,
                new[]
                {
                    new Point(mx, barY - 3),
                    new Point(mx + 3, barY + 2),
                    new Point(mx, barY + 7),
                    new Point(mx - 3, barY + 2),
                }
            );
        }
    }
}
