using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Controls;

/// <summary>
/// ARAM / Mayhem side-by-side team composition analysis view (7 capability grades, damage mix,
/// frontline count, weaknesses, and Mayhem estimated win rate + top pairs).
/// </summary>
public sealed class OverlayCompositionView : UserControl
{
    private static readonly Color Surface = Color.FromArgb(8, 29, 40);
    private static readonly Color CardSurface = Color.FromArgb(14, 42, 54);
    private static readonly Color BorderColor = Color.FromArgb(52, 98, 114);
    private static readonly Color PrimaryText = Color.FromArgb(232, 240, 244);
    private static readonly Color MutedText = Color.FromArgb(156, 182, 192);
    private static readonly Color GoldText = Color.FromArgb(245, 214, 122);
    private static readonly Color AccentText = Color.FromArgb(104, 232, 238);
    private static readonly Color DangerText = Color.FromArgb(255, 120, 108);

    private readonly Label _note = new()
    {
        Dock = DockStyle.Top,
        Height = 24,
        ForeColor = MutedText,
        Padding = new Padding(10, 4, 10, 0),
        AutoEllipsis = true,
    };
    private readonly TableLayoutPanel _columns = new()
    {
        Dock = DockStyle.Fill,
        ColumnCount = 2,
        RowCount = 1,
        BackColor = Surface,
        Padding = new Padding(8, 4, 8, 8),
    };
    private readonly FlowLayoutPanel[] _teamPanels = new FlowLayoutPanel[2];
    private string _renderedRevision = string.Empty;

    public OverlayCompositionView()
    {
        Dock = DockStyle.Fill;
        BackColor = Surface;
        ForeColor = PrimaryText;
        DoubleBuffered = true;

        var toolbar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 34,
            BackColor = Color.FromArgb(12, 36, 48),
            Padding = new Padding(8, 4, 8, 4),
            WrapContents = false,
        };
        var sendOwn = CreateButton("发我方阵容", 92);
        var sendEnemy = CreateButton("发敌方阵容", 92);
        sendOwn.Click += (_, _) =>
            QuickChatRequested?.Invoke(InGameQuickChatKind.Composition, InGameQuickChatScope.Own);
        sendEnemy.Click += (_, _) =>
            QuickChatRequested?.Invoke(InGameQuickChatKind.Composition, InGameQuickChatScope.Enemy);
        toolbar.Controls.Add(sendOwn);
        toolbar.Controls.Add(sendEnemy);

        _columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        _columns.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        for (int i = 0; i < 2; i++)
        {
            _teamPanels[i] = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = CardSurface,
                Padding = new Padding(10, 8, 10, 8),
                Margin = new Padding(4),
            };
            _columns.Controls.Add(_teamPanels[i], i, 0);
        }

        Controls.Add(_columns);
        Controls.Add(_note);
        Controls.Add(toolbar);
    }

    public event Action<InGameQuickChatKind, InGameQuickChatScope>? QuickChatRequested;

    public void ApplySnapshot(OverlaySharedSnapshot snapshot)
    {
        if (IsDisposed)
        {
            return;
        }

        var comp = snapshot.Composition;
        if (comp == null)
        {
            _note.Text = "阵容分析仅在大乱斗 / 海克斯大乱斗对局中可用。";
            return;
        }

        string rev = (string?)comp.Json["revision"] ?? string.Empty;
        if (string.Equals(rev, _renderedRevision, StringComparison.Ordinal))
        {
            return;
        }

        _renderedRevision = rev;
        _note.Text = (string?)comp.Json["note"] ?? string.Empty;
        var teams = comp.Json["teams"] as JArray;
        for (int i = 0; i < 2; i++)
        {
            RenderTeam(_teamPanels[i], teams?[i] as JObject, i == 0 ? AccentText : Color.FromArgb(243, 179, 126));
        }
    }

    private static void RenderTeam(FlowLayoutPanel panel, JObject? team, Color titleColor)
    {
        panel.SuspendLayout();
        try
        {
            foreach (Control c in panel.Controls)
            {
                c.Dispose();
            }

            panel.Controls.Clear();
            if (team == null)
            {
                return;
            }

            panel.Controls.Add(CreateRow((string?)team["title"] ?? string.Empty, titleColor, 24));
            if ((string?)team["winRate"] is { Length: > 0 } winRate)
            {
                panel.Controls.Add(CreateRow(winRate, GoldText, 22));
                panel.Controls.Add(CreateRow((string?)team["winDetail"] ?? string.Empty, MutedText, 20));
            }

            panel.Controls.Add(CreateRow((string?)team["damage"] ?? string.Empty, PrimaryText, 22));
            if (team["capabilities"] is JArray caps)
            {
                foreach (var cap in caps.OfType<JObject>())
                {
                    panel.Controls.Add(CreateCapabilityRow(cap));
                }
            }

            if ((string?)team["lacks"] is { Length: > 0 } lacks)
            {
                panel.Controls.Add(CreateRow("短板：" + lacks, DangerText, 22));
            }

            if (team["pairs"] is JArray pairs && pairs.Count > 0)
            {
                panel.Controls.Add(CreateRow("关键搭配：", GoldText, 22));
                foreach (var pair in pairs)
                {
                    panel.Controls.Add(CreateRow("· " + pair, PrimaryText, 20));
                }
            }
        }
        finally
        {
            panel.ResumeLayout();
        }
    }

    private static Panel CreateCapabilityRow(JObject cap)
    {
        bool lack = (bool?)cap["lack"] ?? false;
        double pct = Math.Clamp((double?)cap["percentile"] ?? 0, 0, 1);
        string name = (string?)cap["name"] ?? string.Empty;
        string grade = (string?)cap["grade"] ?? "-";

        var row = new Panel
        {
            Width = 352,
            Height = 24,
            Margin = new Padding(0, 2, 0, 2),
        };
        var nameLabel = new Label
        {
            Dock = DockStyle.Left,
            Width = 52,
            Text = name,
            ForeColor = lack ? DangerText : PrimaryText,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        var gradeLabel = new Label
        {
            Dock = DockStyle.Right,
            Width = 34,
            Text = grade,
            ForeColor = lack ? DangerText : GoldText,
            TextAlign = ContentAlignment.MiddleRight,
        };
        var barBg = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = Color.FromArgb(24, 56, 68),
            Margin = new Padding(4, 6, 4, 6),
        };
        var barFill = new Panel
        {
            Dock = DockStyle.Left,
            Width = Math.Max(4, (int)Math.Round(pct * 248)),
            BackColor = lack ? DangerText : AccentText,
        };
        barBg.Controls.Add(barFill);

        row.Controls.Add(barBg);
        row.Controls.Add(gradeLabel);
        row.Controls.Add(nameLabel);
        return row;
    }

    private static Label CreateRow(string text, Color color, int height) =>
        new()
        {
            Width = 352,
            Height = height,
            Text = text,
            ForeColor = color,
            AutoEllipsis = true,
            Margin = new Padding(0, 2, 0, 1),
        };

    private static Button CreateButton(string text, int width)
    {
        var btn = new Button
        {
            Width = width,
            Height = 24,
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = CardSurface,
            ForeColor = PrimaryText,
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 6, 0),
            TabStop = false,
        };
        btn.FlatAppearance.BorderColor = BorderColor;
        btn.FlatAppearance.BorderSize = 1;
        return btn;
    }
}
