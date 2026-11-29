using System.Drawing.Drawing2D;
using League.Models;

namespace League.Controls;

/// <summary>
/// The card that follows the pointer over a scoreboard avatar: the player and champion mastery on top, the radar
/// on the left and the table of raw numbers on the right. It never takes focus, so the scoreboard keeps the pointer.
/// </summary>
public sealed class PlayerHoverCard : Form
{
    private const int CardWidth = 470;
    private const int CardHeight = 350;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;

    private static readonly Color Ground = Color.FromArgb(24, 27, 33);
    private static readonly Color Line = Color.FromArgb(70, 76, 88);
    private static readonly Color Ink = Color.FromArgb(235, 238, 243);
    private static readonly Color Soft = Color.FromArgb(150, 158, 171);
    private static readonly Color Shape = Color.FromArgb(214, 84, 96);

    private readonly Font _nameFont = new("Microsoft YaHei UI", 11f, FontStyle.Bold);
    private readonly Font _textFont = new("Microsoft YaHei UI", 9f);
    private readonly Font _figureFont = new("Microsoft YaHei UI", 9f, FontStyle.Bold);
    private ScoreboardPlayerCard? _data;
    private string _name = "";
    private string _mastery = "--";
    private Image? _icon;

    public PlayerHoverCard()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        // Without an owner, the main window rises above the card once it is activated again after a window switch.
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Ground;
        ClientSize = new Size(CardWidth, CardHeight);
        DoubleBuffered = true;
        Opacity = 0.96;
    }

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

    /// <summary>The mastery arrives after the card is shown, so it reads as unknown until then.</summary>
    public void SetMastery(string text)
    {
        _mastery = text;
        Invalidate();
    }

    public void ShowFor(ScoreboardPlayerCard data, string name, Image? icon, Point screenPoint)
    {
        _data = data;
        _name = name;
        _mastery = "--";
        _icon?.Dispose();
        _icon = icon == null ? null : new Bitmap(icon);
        Location = Placement(screenPoint, Size, Screen.FromPoint(screenPoint).WorkingArea);
        if (!Visible)
        {
            Show();
        }

        Invalidate();
    }

    public void HideCard()
    {
        if (Visible)
        {
            Hide();
        }
    }

    /// <summary>Below and right of the pointer, moved to the other side of it where the screen would cut the card.</summary>
    public static Point Placement(Point pointer, Size size, Rectangle area)
    {
        const int gap = 16;
        int x = pointer.X + gap + size.Width <= area.Right ? pointer.X + gap : pointer.X - gap - size.Width;
        int y = pointer.Y + gap + size.Height <= area.Bottom ? pointer.Y + gap : pointer.Y - gap - size.Height;
        return new Point(Math.Max(area.Left, x), Math.Max(area.Top, y));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        var graphics = e.Graphics;
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using (var border = new Pen(Line))
        {
            graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        }

        PaintHeader(graphics);
        if (_data == null)
        {
            return;
        }

        PaintRadar(graphics, _data.Axes);
        PaintStats(graphics, _data.Stats);
    }

    private void PaintHeader(Graphics graphics)
    {
        if (_icon != null)
        {
            graphics.DrawImage(_icon, new Rectangle(14, 12, 48, 48));
        }

        var flags = TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        TextRenderer.DrawText(graphics, _name, _nameFont, new Rectangle(72, 12, CardWidth - 86, 24), Ink, flags);
        TextRenderer.DrawText(
            graphics,
            $"熟练度：{_mastery}",
            _textFont,
            new Rectangle(72, 40, CardWidth - 86, 20),
            Soft,
            flags
        );
    }

    private void PaintRadar(Graphics graphics, IReadOnlyList<RadarAxis> axes)
    {
        var center = new PointF(140, 205);
        const float radius = 78;
        int count = axes.Count;
        using var grid = new Pen(Line);
        for (int ring = 1; ring <= 4; ring++)
        {
            graphics.DrawPolygon(
                grid,
                Enumerable
                    .Range(0, count)
                    .Select(i => RadarGeometry.Vertex(center, radius, i, count, ring / 4d))
                    .ToArray()
            );
        }

        for (int i = 0; i < count; i++)
        {
            graphics.DrawLine(grid, center, RadarGeometry.Vertex(center, radius, i, count, 1));
        }

        var shape = Enumerable
            .Range(0, count)
            .Select(i => RadarGeometry.Vertex(center, radius, i, count, axes[i].Ratio))
            .ToArray();
        using (var fill = new SolidBrush(Color.FromArgb(70, Shape)))
        using (var outline = new Pen(Shape, 1.5f))
        {
            graphics.FillPolygon(fill, shape);
            graphics.DrawPolygon(outline, shape);
        }

        for (int i = 0; i < count; i++)
        {
            PaintSpokeLabel(graphics, axes[i], RadarGeometry.Vertex(center, radius + 16, i, count, 1));
        }
    }

    // The figure over the name, centred on the point just outside the end of the spoke.
    private void PaintSpokeLabel(Graphics graphics, RadarAxis axis, PointF at)
    {
        const int width = 96;
        const int height = 38;
        var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        int x = (int)at.X - width / 2;
        int y = (int)at.Y - height / 2;
        TextRenderer.DrawText(graphics, axis.Text, _figureFont, new Rectangle(x, y, width, 19), Ink, flags);
        TextRenderer.DrawText(graphics, axis.Label, _textFont, new Rectangle(x, y + 18, width, 19), Soft, flags);
    }

    private void PaintStats(Graphics graphics, IReadOnlyList<CardStat> stats)
    {
        const int left = 300;
        const int rowHeight = 24;
        int y = 78;
        foreach (var stat in stats)
        {
            TextRenderer.DrawText(
                graphics,
                stat.Label,
                _textFont,
                new Rectangle(left, y, 100, rowHeight),
                Soft,
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding
            );
            TextRenderer.DrawText(
                graphics,
                stat.Text,
                _figureFont,
                new Rectangle(left + 80, y, CardWidth - left - 94, rowHeight),
                Ink,
                TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding
            );
            y += rowHeight;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _nameFont.Dispose();
            _textFont.Dispose();
            _figureFont.Dispose();
            _icon?.Dispose();
        }

        base.Dispose(disposing);
    }
}
