using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using League.Models;
using League.Services;

namespace League.Controls;

/// <summary>
/// Click-through layered overlay that pins Hextech augment win-rate and tier badges directly
/// above the recognized augment cards in borderless in-game mode.
/// </summary>
public sealed class InGameAugmentOverlayForm : Form
{
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExLayered = 0x00080000;
    private const int WsExNoActivate = 0x08000000;
    private const int WmNcHitTest = 0x0084;
    private const int HtTransparent = -1;
    private const byte AcSrcOver = 0x00;
    private const byte AcSrcAlpha = 0x01;
    private const uint UlwAlpha = 0x00000002;

    private static readonly Color CardFill = Color.FromArgb(242, 7, 19, 28);
    private static readonly Color CardBorder = Color.FromArgb(225, 76, 138, 156);
    private static readonly Color BestBorder = Color.FromArgb(245, 240, 202, 112);
    private static readonly Color PrimaryText = Color.FromArgb(242, 247, 250);
    private static readonly Color MutedText = Color.FromArgb(186, 208, 218);
    private static readonly Color BestTagColor = Color.FromArgb(255, 214, 102);

    public InGameAugmentOverlayForm()
    {
        Text = "海克斯强化叠加层";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Enabled = false;
        Size = new Size(1, 1);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= WsExLayered | WsExTransparent | WsExNoActivate | WsExToolWindow;
            return parameters;
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmNcHitTest)
        {
            m.Result = new IntPtr(HtTransparent);
            return;
        }

        base.WndProc(ref m);
    }

    public void ApplyBadges(IReadOnlyList<InGameAugmentBadge> badges, Size frameSize, Rectangle gameBounds)
    {
        if (IsDisposed || gameBounds.Width <= 0 || gameBounds.Height <= 0)
        {
            return;
        }

        if (!IsHandleCreated)
        {
            CreateHandle();
        }

        using var bitmap = new Bitmap(gameBounds.Width, gameBounds.Height, PixelFormat.Format32bppPArgb);
        RenderToBitmap(bitmap, badges, frameSize);
        PresentLayeredBitmap(bitmap, gameBounds.Location);
    }

    public static void RenderToBitmap(Bitmap bitmap, IReadOnlyList<InGameAugmentBadge> badges, Size frameSize)
    {
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Transparent);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        if (badges.Count == 0 || frameSize.Width <= 0 || frameSize.Height <= 0)
        {
            return;
        }

        var surface = new Size(bitmap.Width, bitmap.Height);
        float headlineSize = Math.Clamp(bitmap.Height * 0.0165f, 11.5f, 17f);
        float subSize = Math.Clamp(bitmap.Height * 0.0125f, 9.5f, 13f);
        using var headlineFont = new Font("Microsoft YaHei UI", headlineSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var subFont = new Font("Microsoft YaHei UI", subSize, FontStyle.Regular, GraphicsUnit.Pixel);

        foreach (var badge in badges)
        {
            var rect = InGameOverlayLayout.AugmentBadgeBounds(badge.NameStrip, frameSize, surface);
            if (rect.IsEmpty)
            {
                continue;
            }

            DrawBadgeCard(graphics, rect, badge, headlineFont, subFont);
        }
    }

    private static void DrawBadgeCard(
        Graphics graphics,
        Rectangle rect,
        InGameAugmentBadge badge,
        Font headlineFont,
        Font subFont
    )
    {
        DrawRoundedRect(
            graphics,
            rect,
            CardFill,
            badge.IsBest ? BestBorder : CardBorder,
            6f,
            badge.IsBest ? 1.8f : 1.1f
        );

        int topHeight = (int)Math.Round(rect.Height * 0.56);
        var topRect = new Rectangle(rect.Left + 8, rect.Top + 2, rect.Width - 16, topHeight);
        var bottomRect = new Rectangle(
            rect.Left + 8,
            rect.Top + topHeight - 1,
            rect.Width - 16,
            rect.Height - topHeight - 1
        );

        using var centerFormat = new StringFormat(StringFormatFlags.NoWrap)
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
        };

        string headline = badge.IsBest ? $"★ {badge.Headline}" : badge.Headline;
        using var headlineBrush = new SolidBrush(badge.IsBest ? BestTagColor : TierColor(badge.Tier));
        graphics.DrawString(headline, headlineFont, headlineBrush, topRect, centerFormat);

        string sub = string.IsNullOrEmpty(badge.PickRateText) ? badge.Name : $"{badge.Name} · {badge.PickRateText}";
        using var subBrush = new SolidBrush(badge.WinRate.HasValue ? PrimaryText : MutedText);
        graphics.DrawString(sub, subFont, subBrush, bottomRect, centerFormat);
    }

    private static Color TierColor(string tier) =>
        tier switch
        {
            "OP" => Color.FromArgb(255, 132, 132),
            "T1" => Color.FromArgb(255, 214, 102),
            "T2" => Color.FromArgb(104, 232, 238),
            "T3" => Color.FromArgb(146, 230, 146),
            "T4" => Color.FromArgb(245, 178, 107),
            "T5" => Color.FromArgb(198, 212, 222),
            _ => MutedText,
        };

    private static void DrawRoundedRect(
        Graphics graphics,
        Rectangle rect,
        Color fill,
        Color border,
        float radius,
        float borderWidth
    )
    {
        var bounds = new RectangleF(
            rect.Left + 0.5f,
            rect.Top + 0.5f,
            Math.Max(1f, rect.Width - 1f),
            Math.Max(1f, rect.Height - 1f)
        );
        float diameter = Math.Min(radius * 2f, Math.Min(bounds.Width, bounds.Height));
        using var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();

        using var fillBrush = new SolidBrush(fill);
        using var borderPen = new Pen(border, borderWidth);
        graphics.FillPath(fillBrush, path);
        graphics.DrawPath(borderPen, path);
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
