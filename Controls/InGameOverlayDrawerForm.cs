using League.Models;

namespace League.Controls;

/// <summary>
/// Compact non-activating tactical drawer opened from the in-game floating ball.
/// </summary>
public sealed class InGameOverlayDrawerForm : Form
{
    public const int DrawerWidth = 286;
    public const int DrawerHeight = 252;

    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;

    private static readonly Color Surface = Color.FromArgb(8, 29, 40);
    private static readonly Color HeaderSurface = Color.FromArgb(14, 42, 54);
    private static readonly Color CardSurface = Color.FromArgb(14, 39, 51);
    private static readonly Color BorderColor = Color.FromArgb(62, 114, 130);
    private static readonly Color PrimaryText = Color.FromArgb(232, 240, 244);
    private static readonly Color MutedText = Color.FromArgb(156, 182, 192);
    private static readonly Color GoldText = Color.FromArgb(245, 214, 122);

    private readonly Label _title = new()
    {
        Dock = DockStyle.Fill,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = PrimaryText,
        Padding = new Padding(10, 0, 0, 0),
        AutoEllipsis = true,
    };
    private readonly Button _scanButton = new()
    {
        Text = "识别海克斯",
        Height = 28,
        Width = 112,
        FlatStyle = FlatStyle.Flat,
        BackColor = AccentColors.Fill,
        ForeColor = Color.White,
        Cursor = Cursors.Hand,
    };
    private readonly Button _clearButton = new()
    {
        Text = "清除贴片",
        Height = 28,
        Width = 84,
        FlatStyle = FlatStyle.Flat,
        BackColor = CardSurface,
        ForeColor = PrimaryText,
        Cursor = Cursors.Hand,
        Visible = false,
    };
    private readonly Label _liveSummary = new()
    {
        Dock = DockStyle.Top,
        Height = 24,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = GoldText,
        Padding = new Padding(8, 0, 8, 0),
        AutoEllipsis = true,
    };
    private readonly Label _defenseLabel = new()
    {
        Dock = DockStyle.Top,
        Height = 22,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = PrimaryText,
        Padding = new Padding(8, 0, 8, 0),
        AutoEllipsis = true,
    };
    private readonly Label _scanStatus = new()
    {
        Dock = DockStyle.Top,
        Height = 24,
        TextAlign = ContentAlignment.MiddleLeft,
        ForeColor = MutedText,
        Padding = new Padding(10, 2, 10, 0),
        AutoEllipsis = true,
    };
    private readonly FlowLayoutPanel _augmentList = new()
    {
        Dock = DockStyle.Fill,
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        Padding = new Padding(10, 4, 10, 8),
        AutoScroll = false,
    };
    private readonly Font _uiFont;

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
        var actions = CreateActions();
        var statsCard = CreateStatsCard();

        Controls.Add(_augmentList);
        Controls.Add(_scanStatus);
        Controls.Add(statsCard);
        Controls.Add(actions);
        Controls.Add(header);

        ApplyState(InGameOverlayDrawerState.Empty, hasActiveBadges: false);
    }

    public event EventHandler? ScanAugmentsRequested;

    public event EventHandler? ClearBadgesRequested;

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

    public void ApplyState(InGameOverlayDrawerState state, bool hasActiveBadges)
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

        _scanButton.Enabled = !state.Scanning;
        _scanButton.Text = state.Scanning ? "识别中…" : "识别海克斯";
        _clearButton.Visible = hasActiveBadges;
        _scanStatus.Text = state.ScanStatus;

        RenderAugmentList(state.LastAugments);
    }

    private Panel CreateHeader()
    {
        var header = new Panel
        {
            Dock = DockStyle.Top,
            Height = 32,
            BackColor = HeaderSurface,
        };
        var close = new Button
        {
            Dock = DockStyle.Right,
            Width = 34,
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

    private FlowLayoutPanel CreateActions()
    {
        var actions = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 40,
            Padding = new Padding(10, 6, 10, 4),
            WrapContents = false,
            BackColor = Surface,
        };
        _scanButton.FlatAppearance.BorderSize = 0;
        _scanButton.Margin = new Padding(0, 0, 8, 0);
        _scanButton.Click += (_, _) => ScanAugmentsRequested?.Invoke(this, EventArgs.Empty);

        _clearButton.FlatAppearance.BorderColor = BorderColor;
        _clearButton.FlatAppearance.BorderSize = 1;
        _clearButton.Margin = Padding.Empty;
        _clearButton.Click += (_, _) => ClearBadgesRequested?.Invoke(this, EventArgs.Empty);

        actions.Controls.Add(_scanButton);
        actions.Controls.Add(_clearButton);
        return actions;
    }

    private Panel CreateStatsCard()
    {
        var container = new Panel
        {
            Dock = DockStyle.Top,
            Height = 56,
            Padding = new Padding(10, 2, 10, 2),
        };
        var card = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = CardSurface,
            Padding = new Padding(2, 3, 2, 3),
        };
        card.Controls.Add(_defenseLabel);
        card.Controls.Add(_liveSummary);
        container.Controls.Add(card);
        return container;
    }

    private void RenderAugmentList(IReadOnlyList<InGameAugmentBadge> augments)
    {
        _augmentList.SuspendLayout();
        try
        {
            foreach (Control control in _augmentList.Controls)
            {
                control.Dispose();
            }

            _augmentList.Controls.Clear();
            foreach (var item in augments.OrderByDescending(a => a.WinRate ?? -1).Take(4))
            {
                var row = new Label
                {
                    Width = DrawerWidth - 24,
                    Height = 20,
                    AutoEllipsis = true,
                    ForeColor = item.IsBest ? GoldText : PrimaryText,
                    Text = $"{(item.IsBest ? "★ " : "")}{item.Headline}  {item.Name}",
                    Margin = new Padding(0, 1, 0, 1),
                };
                _augmentList.Controls.Add(row);
            }
        }
        finally
        {
            _augmentList.ResumeLayout();
        }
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
