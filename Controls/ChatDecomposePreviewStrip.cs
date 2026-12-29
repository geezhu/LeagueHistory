using League.Services;

namespace League.Controls;

/// <summary>
/// Compact non-activating preview strip that renders decomposed chat tokens and lets the user click individual
/// characters to split/cycle (left click) or reset/forget (right click).
/// </summary>
public sealed class ChatDecomposePreviewStrip : Control
{
    private const int PaddingX = 6;
    private const int PaddingY = 3;
    private const int RowHeight = 20;
    private const int MaxRows = 2;
    private const int TokenGap = 1;
    private const string PrefixText = "点字:";

    private static readonly Color SurfaceColor = Color.FromArgb(14, 39, 51);
    private static readonly Color SplitChipColor = Color.FromArgb(26, 66, 82);
    private static readonly Color HoverChipColor = Color.FromArgb(36, 86, 106);
    private static readonly Color PrimaryText = Color.FromArgb(232, 240, 244);
    private static readonly Color MutedText = Color.FromArgb(156, 182, 192);
    private static readonly Color GoldText = Color.FromArgb(245, 214, 122);

    private IReadOnlyList<ChatDecomposeToken> _tokens = [];
    private Rectangle[] _tokenBounds = [];
    private int _hoveredIndex = -1;

    public ChatDecomposePreviewStrip()
    {
        SetStyle(
            ControlStyles.AllPaintingInWmPaint
                | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint
                | ControlStyles.ResizeRedraw,
            true
        );
        SetStyle(ControlStyles.Selectable, false);
        BackColor = SurfaceColor;
        Height = PaddingY * 2 + RowHeight;
    }

    public event Action<int, bool, Point>? TokenClicked;

    public void SetTokens(IReadOnlyList<ChatDecomposeToken> tokens)
    {
        _tokens = tokens ?? [];
        _hoveredIndex = -1;
        RecalculateLayout();
        Invalidate();
    }

    public int HitTestTokenIndex(Point point)
    {
        for (int i = 0; i < _tokenBounds.Length; i++)
        {
            if (_tokenBounds[i].Contains(point))
            {
                return i;
            }
        }

        return -1;
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        RecalculateLayout();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int next = HitTestTokenIndex(e.Location);
        if (next >= 0 && !_tokens[next].HasAnyReplacement)
        {
            next = -1;
        }

        if (next != _hoveredIndex)
        {
            _hoveredIndex = next;
            Cursor = _hoveredIndex >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoveredIndex != -1)
        {
            _hoveredIndex = -1;
            Cursor = Cursors.Default;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button is not (MouseButtons.Left or MouseButtons.Right))
        {
            return;
        }

        int index = HitTestTokenIndex(e.Location);
        if (index >= 0 && index < _tokens.Count && _tokens[index].HasAnyReplacement)
        {
            TokenClicked?.Invoke(index, e.Button == MouseButtons.Right, e.Location);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.Clear(SurfaceColor);

        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;
        int prefixWidth = TextRenderer.MeasureText(e.Graphics, PrefixText, Font, Size.Empty, flags).Width;
        var prefixRect = new Rectangle(PaddingX, PaddingY, prefixWidth, RowHeight);
        TextRenderer.DrawText(e.Graphics, PrefixText, Font, prefixRect, MutedText, flags);

        for (int i = 0; i < _tokens.Count && i < _tokenBounds.Length; i++)
        {
            Rectangle rect = _tokenBounds[i];
            if (rect.IsEmpty)
            {
                continue;
            }

            ChatDecomposeToken token = _tokens[i];
            if (i == _hoveredIndex)
            {
                using var hoverBrush = new SolidBrush(HoverChipColor);
                e.Graphics.FillRectangle(hoverBrush, rect);
            }
            else if (token.IsDecomposed)
            {
                using var splitBrush = new SolidBrush(SplitChipColor);
                e.Graphics.FillRectangle(splitBrush, rect);
            }

            Color textColor = token.IsDecomposed ? GoldText : (token.HasAnyReplacement ? PrimaryText : MutedText);
            TextRenderer.DrawText(
                e.Graphics,
                token.Display,
                Font,
                rect,
                textColor,
                TextFormatFlags.NoPadding | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
            );
        }
    }

    private void RecalculateLayout()
    {
        if (_tokens.Count == 0)
        {
            _tokenBounds = [];
            Height = PaddingY * 2 + RowHeight;
            return;
        }

        const TextFormatFlags flags = TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter;
        int maxRight = Math.Max(120, ClientSize.Width - PaddingX);
        int prefixWidth = TextRenderer.MeasureText(PrefixText, Font, Size.Empty, flags).Width;
        int x = PaddingX + prefixWidth + 4;
        int y = PaddingY;
        int row = 0;

        var bounds = new Rectangle[_tokens.Count];
        for (int i = 0; i < _tokens.Count; i++)
        {
            ChatDecomposeToken token = _tokens[i];
            int textWidth = TextRenderer.MeasureText(token.Display, Font, Size.Empty, flags).Width;
            int chipWidth = textWidth + (token.IsDecomposed ? 4 : 2);

            if (x + chipWidth > maxRight && x > PaddingX)
            {
                row++;
                if (row >= MaxRows)
                {
                    break;
                }

                x = PaddingX;
                y += RowHeight + 2;
            }

            bounds[i] = new Rectangle(x, y, chipWidth, RowHeight);
            x += chipWidth + TokenGap;
        }

        _tokenBounds = bounds;
        int rowsUsed = Math.Min(MaxRows, row + 1);
        Height = PaddingY * 2 + rowsUsed * RowHeight + (rowsUsed - 1) * 2;
    }
}
