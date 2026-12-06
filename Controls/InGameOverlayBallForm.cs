using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace League.Controls;

/// <summary>
/// Draggable circular floating orb for borderless in-game mode. Never steals keyboard focus
/// from the game window.
/// </summary>
public sealed class InGameOverlayBallForm : Form
{
    public const int OrbDiameter = 44;

    private const int WsExToolWindow = 0x00000080;
    private const int WsExLayered = 0x00080000;
    private const int WsExNoActivate = 0x08000000;
    private const int WmMouseActivate = 0x0021;
    private const int MaNoActivate = 3;
    private const byte AcSrcOver = 0x00;
    private const byte AcSrcAlpha = 0x01;
    private const uint UlwAlpha = 0x00000002;
    private const int DragThresholdPixels = 4;

    private static readonly Color OrbFill = Color.FromArgb(228, 10, 32, 44);
    private static readonly Color OrbHoverFill = Color.FromArgb(242, 16, 48, 62);
    private static readonly Color DefaultRing = Color.FromArgb(225, 86, 200, 206);
    private static readonly Color HighlightRing = Color.FromArgb(245, 240, 202, 114);
    private static readonly Color ScanningRing = Color.FromArgb(250, 104, 232, 238);
    private static readonly Color TextColor = Color.FromArgb(240, 246, 248);

    private bool _hover;
    private bool _drawerOpen;
    private bool _scanning;
    private bool _highlightGold;
    private bool _mouseDown;
    private bool _dragging;
    private Point _dragStartScreen;
    private Point _dragStartLocation;
    private Rectangle _dragClampBounds;

    public InGameOverlayBallForm()
    {
        Text = "局内悬浮球";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(OrbDiameter, OrbDiameter);
        Cursor = Cursors.Hand;
    }

    public event EventHandler? ToggleDrawerRequested;

    public event EventHandler? ScanAugmentsRequested;

    public event Action<Rectangle>? PositionCommitted;

    public bool IsDragging => _dragging;

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WsExLayered | WsExNoActivate | WsExToolWindow;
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

    public void UpdateVisualState(bool drawerOpen, bool scanning, bool highlightGold, Rectangle clampBounds)
    {
        _dragClampBounds = clampBounds;
        bool changed = _drawerOpen != drawerOpen || _scanning != scanning || _highlightGold != highlightGold;
        _drawerOpen = drawerOpen;
        _scanning = scanning;
        _highlightGold = highlightGold;
        if (changed && IsHandleCreated)
        {
            RedrawOrb(Location);
        }
    }

    public void PlaceAt(Point screenLocation)
    {
        if (IsDisposed || _dragging)
        {
            return;
        }

        if (!IsHandleCreated)
        {
            CreateHandle();
        }

        if (Location != screenLocation)
        {
            Location = screenLocation;
        }

        RedrawOrb(screenLocation);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RedrawOrb(Location);
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        RedrawOrb(Location);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        RedrawOrb(Location);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button == MouseButtons.Left)
        {
            _mouseDown = true;
            _dragging = false;
            _dragStartScreen = Cursor.Position;
            _dragStartLocation = Location;
            Capture = true;
        }
        else if (e.Button == MouseButtons.Right)
        {
            ScanAugmentsRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_mouseDown)
        {
            return;
        }

        var current = Cursor.Position;
        int dx = current.X - _dragStartScreen.X;
        int dy = current.Y - _dragStartScreen.Y;
        if (!_dragging && Math.Abs(dx) + Math.Abs(dy) >= DragThresholdPixels)
        {
            _dragging = true;
        }

        if (!_dragging)
        {
            return;
        }

        var next = new Point(_dragStartLocation.X + dx, _dragStartLocation.Y + dy);
        if (!_dragClampBounds.IsEmpty)
        {
            int minX = _dragClampBounds.Left + 6;
            int maxX = Math.Max(minX, _dragClampBounds.Right - OrbDiameter - 6);
            int minY = _dragClampBounds.Top + 6;
            int maxY = Math.Max(minY, _dragClampBounds.Bottom - OrbDiameter - 6);
            next = new Point(Math.Clamp(next.X, minX, maxX), Math.Clamp(next.Y, minY, maxY));
        }

        Location = next;
        RedrawOrb(next);
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left || !_mouseDown)
        {
            return;
        }

        _mouseDown = false;
        Capture = false;
        if (_dragging)
        {
            _dragging = false;
            PositionCommitted?.Invoke(new Rectangle(Location, Size));
        }
        else
        {
            ToggleDrawerRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void RedrawOrb(Point screenLocation)
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }

        using var bitmap = new Bitmap(OrbDiameter, OrbDiameter, PixelFormat.Format32bppPArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Transparent);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            var outer = new RectangleF(2f, 2f, OrbDiameter - 4f, OrbDiameter - 4f);
            Color fill = _hover || _drawerOpen ? OrbHoverFill : OrbFill;
            Color ring =
                _scanning ? ScanningRing
                : _highlightGold ? HighlightRing
                : DefaultRing;

            using var fillBrush = new SolidBrush(fill);
            using var ringPen = new Pen(ring, _drawerOpen || _scanning ? 2.4f : 1.8f);
            graphics.FillEllipse(fillBrush, outer);
            graphics.DrawEllipse(ringPen, outer);

            string caption = _scanning ? "扫" : "助";
            using var font = new Font("Microsoft YaHei UI", 14f, FontStyle.Bold, GraphicsUnit.Pixel);
            using var textBrush = new SolidBrush(_highlightGold ? HighlightRing : TextColor);
            using var format = new StringFormat
            {
                Alignment = StringAlignment.Center,
                LineAlignment = StringAlignment.Center,
            };
            graphics.DrawString(caption, font, textBrush, outer, format);
        }

        PresentLayeredBitmap(bitmap, screenLocation);
    }

    private void PresentLayeredBitmap(Bitmap bitmap, Point screenLocation)
    {
        IntPtr screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero)
        {
            return;
        }

        IntPtr memoryDc = CreateCompatibleDC(screenDc);
        IntPtr hBitmap = IntPtr.Zero;
        IntPtr oldBitmap = IntPtr.Zero;
        try
        {
            hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
            oldBitmap = SelectObject(memoryDc, hBitmap);
            var size = new SIZE { Width = bitmap.Width, Height = bitmap.Height };
            var sourcePoint = new POINT { X = 0, Y = 0 };
            var destinationPoint = new POINT { X = screenLocation.X, Y = screenLocation.Y };
            var blend = new BLENDFUNCTION
            {
                BlendOp = AcSrcOver,
                BlendFlags = 0,
                SourceConstantAlpha = 255,
                AlphaFormat = AcSrcAlpha,
            };

            UpdateLayeredWindow(
                Handle,
                screenDc,
                ref destinationPoint,
                ref size,
                memoryDc,
                ref sourcePoint,
                0,
                ref blend,
                UlwAlpha
            );
        }
        finally
        {
            if (oldBitmap != IntPtr.Zero)
            {
                SelectObject(memoryDc, oldBitmap);
            }

            if (hBitmap != IntPtr.Zero)
            {
                DeleteObject(hBitmap);
            }

            if (memoryDc != IntPtr.Zero)
            {
                DeleteDC(memoryDc);
            }

            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int Width;
        public int Height;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct BLENDFUNCTION
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool UpdateLayeredWindow(
        IntPtr hwnd,
        IntPtr hdcDst,
        ref POINT pptDst,
        ref SIZE psize,
        IntPtr hdcSrc,
        ref POINT pptSrc,
        int crKey,
        ref BLENDFUNCTION pblend,
        uint dwFlags
    );

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr hgdiobj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);
}
