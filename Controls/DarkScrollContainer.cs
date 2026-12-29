namespace League.Controls;

/// <summary>
/// Borderless dark-themed vertical scroll container that eliminates the glaring white native WinForms
/// scrollbar. Supports mouse wheel scrolling and dragging/clicking the slim 6px dark track on the right.
/// </summary>
public sealed class DarkScrollContainer : Panel
{
    private const int ScrollBarWidth = 8;
    private const int WheelStep = 48;

    private static readonly Color TrackColor = Color.FromArgb(14, 38, 50);
    private static readonly Color ThumbColor = Color.FromArgb(66, 118, 136);
    private static readonly Color ThumbActiveColor = Color.FromArgb(104, 212, 220);

    private readonly Panel _viewport = new() { Dock = DockStyle.Fill, BackColor = Color.Transparent };
    private readonly FlowLayoutPanel _content = new()
    {
        Location = Point.Empty,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        BackColor = Color.Transparent,
        Padding = new Padding(8, 6, 6, 8),
    };
    private readonly ScrollTrack _track;

    private int _offset;

    public DarkScrollContainer()
    {
        DoubleBuffered = true;
        BackColor = Color.FromArgb(8, 29, 40);
        _track = new ScrollTrack(this) { Dock = DockStyle.Right, Width = ScrollBarWidth };

        _viewport.Controls.Add(_content);
        _viewport.SizeChanged += (_, _) => SyncLayout();
        _content.SizeChanged += (_, _) => SyncLayout();
        _content.ControlAdded += (_, e) => HookWheel(e.Control);

        Controls.Add(_viewport);
        Controls.Add(_track);
    }

    public FlowLayoutPanel Content => _content;

    public int ViewportWidth => Math.Max(120, _viewport.ClientSize.Width - _content.Padding.Horizontal);

    public void ResetScroll() => ScrollTo(0);

    public void ScrollToBottom() => ScrollTo(MaxScroll);

    public void ScrollBy(int deltaPixels) => ScrollTo(_offset + deltaPixels);

    public void ScrollTo(int value)
    {
        int max = MaxScroll;
        int next = Math.Clamp(value, 0, max);
        if (next == _offset && _content.Top == -next)
        {
            return;
        }

        _offset = next;
        _content.Top = -_offset;
        _track.Invalidate();
    }

    private int MaxScroll => Math.Max(0, _content.Height - _viewport.ClientSize.Height);

    private void SyncLayout()
    {
        if (IsDisposed)
        {
            return;
        }

        _content.MinimumSize = new Size(Math.Max(100, _viewport.ClientSize.Width), 0);
        int max = MaxScroll;
        if (_offset > max)
        {
            _offset = max;
        }

        _content.Top = -_offset;
        _track.Invalidate();
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        if (e.Delta != 0)
        {
            ScrollBy(e.Delta > 0 ? -WheelStep : WheelStep);
        }
    }

    private void HookWheel(Control? control)
    {
        if (control == null)
        {
            return;
        }

        control.MouseWheel += OnChildMouseWheel;
        control.ControlAdded += (_, e) => HookWheel(e.Control);
        foreach (Control child in control.Controls)
        {
            HookWheel(child);
        }
    }

    private void OnChildMouseWheel(object? sender, MouseEventArgs e)
    {
        if (e.Delta != 0)
        {
            ScrollBy(e.Delta > 0 ? -WheelStep : WheelStep);
        }
    }

    private sealed class ScrollTrack : Panel
    {
        private readonly DarkScrollContainer _owner;
        private bool _hover;
        private bool _dragging;
        private int _dragStartY;
        private int _dragStartOffset;

        public ScrollTrack(DarkScrollContainer owner)
        {
            _owner = owner;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(8, 29, 40);
            Cursor = Cursors.Hand;
        }

        private Rectangle ThumbRect()
        {
            int contentH = _owner._content.Height;
            int viewH = Math.Max(1, _owner._viewport.ClientSize.Height);
            if (contentH <= viewH)
            {
                return Rectangle.Empty;
            }

            int trackH = Math.Max(1, Height - 8);
            int thumbH = Math.Clamp(trackH * viewH / contentH, 24, trackH);
            int max = _owner.MaxScroll;
            int y = 4 + (max == 0 ? 0 : (int)((long)(trackH - thumbH) * _owner._offset / max));
            return new Rectangle(1, y, Math.Max(4, Width - 2), thumbH);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            _hover = true;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = false;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            var thumb = ThumbRect();
            if (thumb.IsEmpty)
            {
                return;
            }

            if (thumb.Contains(e.Location))
            {
                _dragging = true;
                _dragStartY = e.Y;
                _dragStartOffset = _owner._offset;
                Invalidate();
            }
            else
            {
                int step = _owner._viewport.ClientSize.Height * 3 / 4;
                _owner.ScrollBy(e.Y < thumb.Top ? -step : step);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!_dragging)
            {
                return;
            }

            var thumb = ThumbRect();
            int free = Math.Max(1, Height - 8 - thumb.Height);
            int deltaY = e.Y - _dragStartY;
            _owner.ScrollTo(_dragStartOffset + (int)((long)deltaY * _owner.MaxScroll / free));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragging)
            {
                _dragging = false;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.Clear(BackColor);
            var thumb = ThumbRect();
            if (thumb.IsEmpty)
            {
                return;
            }

            using var trackBrush = new SolidBrush(TrackColor);
            using var thumbBrush = new SolidBrush(_hover || _dragging ? ThumbActiveColor : ThumbColor);
            g.FillRectangle(trackBrush, 2, 4, Math.Max(2, Width - 4), Math.Max(1, Height - 8));
            g.FillRectangle(thumbBrush, thumb);
        }
    }
}
