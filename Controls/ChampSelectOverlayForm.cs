using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using League.Models;
using League.Services;

namespace League.Controls;

/// <summary>
/// Transparent, click-through layered overlay that draws bench tier/win-rate and teammate mastery
/// badges directly over the League client champion-select screen.
/// </summary>
public sealed class ChampSelectOverlayForm : Form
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

    private static readonly Color BadgeFill = Color.FromArgb(242, 7, 18, 26);
    private static readonly Color BadgeBorder = Color.FromArgb(220, 74, 134, 152);
    private static readonly Color SelfBadgeBorder = Color.FromArgb(240, 218, 182, 112);
    private static readonly Color MasteryFill = Color.FromArgb(232, 28, 22, 10);
    private static readonly Color MasteryBorder = Color.FromArgb(220, 212, 174, 96);
    private static readonly Color MasteryTextColor = Color.FromArgb(250, 232, 170);
    private static readonly Color PrimaryText = Color.FromArgb(242, 247, 250);
    private static readonly Color MutedText = Color.FromArgb(204, 220, 228);

    private Rectangle _renderedBounds;
    private string _renderedSignature = string.Empty;

    public ChampSelectOverlayForm()
    {
        Text = "选人界面叠加层";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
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

    public void ApplySnapshot(ChampSelectOverlaySnapshot snapshot, Rectangle clientBounds)
    {
        if (IsDisposed || clientBounds.Width <= 0 || clientBounds.Height <= 0)
        {
            return;
        }

        if (!IsHandleCreated)
        {
            CreateHandle();
        }

        string signature = snapshot.Signature;
        bool boundsChanged = _renderedBounds != clientBounds;
        bool snapshotChanged = !string.Equals(_renderedSignature, signature, StringComparison.Ordinal);
        if (!boundsChanged && !snapshotChanged)
        {
            return;
        }

        _renderedBounds = clientBounds;
        _renderedSignature = signature;

        using var bitmap = new Bitmap(clientBounds.Width, clientBounds.Height, PixelFormat.Format32bppPArgb);
        RenderToBitmap(bitmap, snapshot);
        PresentLayeredBitmap(bitmap, clientBounds.Location);
    }

    public static void RenderToBitmap(Bitmap bitmap, ChampSelectOverlaySnapshot snapshot)
    {
        using var graphics = Graphics.FromImage(bitmap);
        graphics.Clear(Color.Transparent);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

        if (!snapshot.HasAnyBadge)
        {
            return;
        }

        var surface = new Size(bitmap.Width, bitmap.Height);
        float benchFontSize = Math.Clamp(bitmap.Height * 0.0150f, 8.5f, 12.5f);
        float masteryFontSize = Math.Clamp(bitmap.Height * 0.0125f, 7.5f, 10.5f);
        float teamFontSize = Math.Clamp(bitmap.Height * 0.0185f, 10.0f, 15.0f);

        using var benchBoldFont = new Font("Microsoft YaHei UI", benchFontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var benchFont = new Font("Microsoft YaHei UI", benchFontSize, FontStyle.Regular, GraphicsUnit.Pixel);
        using var masteryFont = new Font("Microsoft YaHei UI", masteryFontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var teamBoldFont = new Font("Microsoft YaHei UI", teamFontSize, FontStyle.Bold, GraphicsUnit.Pixel);
        using var teamFont = new Font("Microsoft YaHei UI", teamFontSize, FontStyle.Regular, GraphicsUnit.Pixel);

        if (snapshot.BenchEnabled)
        {
            foreach (var bench in snapshot.Bench)
            {
                if (bench.HasStats)
                {
                    var badgeRect = ChampSelectOverlayLayout.BenchBadgeBounds(surface, bench.SlotIndex);
                    if (!badgeRect.IsEmpty)
                    {
                        DrawBenchBadge(graphics, badgeRect, bench, benchBoldFont, benchFont);
                    }
                }

                if (bench.HasSelfMastery)
                {
                    var masteryRect = ChampSelectOverlayLayout.BenchMasteryBounds(surface, bench.SlotIndex);
                    if (!masteryRect.IsEmpty)
                    {
                        DrawBenchMastery(graphics, masteryRect, bench.SelfMasteryText, masteryFont);
                    }
                }
            }
        }

        int teamCount = snapshot.Team.Count;
        foreach (var member in snapshot.Team)
        {
            if (!member.HasContent)
            {
                continue;
            }

            var teamRect = ChampSelectOverlayLayout.TeamBadgeBounds(surface, member.RowIndex, teamCount);
            if (!teamRect.IsEmpty)
            {
                DrawTeamBadge(graphics, teamRect, member, teamBoldFont, teamFont);
            }
        }
    }

    private static void DrawBenchBadge(
        Graphics graphics,
        Rectangle rect,
        ChampSelectOverlayBenchItem item,
        Font boldFont,
        Font regularFont
    )
    {
        DrawRoundedBadge(graphics, rect, BadgeFill, BadgeBorder, 4f);

        using var format = new StringFormat(StringFormatFlags.NoWrap)
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.None,
        };

        if (item.HasTier && item.WinRate.HasValue)
        {
            int tierWidth = (int)Math.Round(rect.Width * 0.42);
            var tierRect = new Rectangle(rect.Left + 2, rect.Top, Math.Max(14, tierWidth), rect.Height);
            var winRect = new Rectangle(
                tierRect.Right - 1,
                rect.Top,
                Math.Max(14, rect.Right - tierRect.Right),
                rect.Height
            );
            using var tierBrush = new SolidBrush(OverlayTierColor(item.Tier));
            using var winBrush = new SolidBrush(PrimaryText);
            graphics.DrawString(item.Tier, boldFont, tierBrush, tierRect, format);
            graphics.DrawString(item.WinRateText, regularFont, winBrush, winRect, format);
            return;
        }

        string text = item.HasTier ? item.Tier : item.WinRateText;
        Color color = item.HasTier ? OverlayTierColor(item.Tier) : PrimaryText;
        using var brush = new SolidBrush(color);
        graphics.DrawString(text, item.HasTier ? boldFont : regularFont, brush, rect, format);
    }

    private static void DrawBenchMastery(Graphics graphics, Rectangle rect, string text, Font font)
    {
        DrawRoundedBadge(graphics, rect, MasteryFill, MasteryBorder, 3f);
        using var format = new StringFormat(StringFormatFlags.NoWrap)
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Center,
        };
        using var brush = new SolidBrush(MasteryTextColor);
        graphics.DrawString(text, font, brush, rect, format);
    }

    private static void DrawTeamBadge(
        Graphics graphics,
        Rectangle rect,
        ChampSelectOverlayTeamItem item,
        Font boldFont,
        Font regularFont
    )
    {
        DrawRoundedBadge(graphics, rect, BadgeFill, item.IsSelf ? SelfBadgeBorder : BadgeBorder, 4f);

        using var typographicFormat = new StringFormat(StringFormat.GenericTypographic)
        {
            FormatFlags = StringFormatFlags.NoWrap,
            Alignment = StringAlignment.Near,
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
        };

        int cursorX = rect.Left + 7;
        if (item.HasTier)
        {
            var tierSize = graphics.MeasureString(item.Tier, boldFont, rect.Width, typographicFormat);
            int width = (int)Math.Ceiling(tierSize.Width) + 4;
            var tierRect = new Rectangle(cursorX, rect.Top, width, rect.Height);
            using var tierBrush = new SolidBrush(OverlayTierColor(item.Tier));
            graphics.DrawString(item.Tier, boldFont, tierBrush, tierRect, typographicFormat);
            cursorX = tierRect.Right + 4;
        }

        var tailParts = new List<string>(2);
        if (item.WinRate.HasValue)
        {
            tailParts.Add($"{item.WinRate.Value:P0}");
        }

        if (item.HasMastery)
        {
            tailParts.Add(item.MasteryText);
        }

        if (tailParts.Count > 0 && cursorX < rect.Right - 6)
        {
            string tail = string.Join(" · ", tailParts);
            var tailRect = new Rectangle(cursorX, rect.Top, rect.Right - cursorX - 5, rect.Height);
            using var tailBrush = new SolidBrush(item.HasMastery ? PrimaryText : MutedText);
            graphics.DrawString(tail, regularFont, tailBrush, tailRect, typographicFormat);
        }
    }

    private static Color OverlayTierColor(string tier) =>
        tier.Trim().ToUpperInvariant() switch
        {
            "OP" or "T0" or "S+" => Color.FromArgb(255, 132, 132),
            "T1" or "S" => Color.FromArgb(255, 214, 102),
            "T2" or "A" => Color.FromArgb(104, 232, 238),
            "T3" or "B" => Color.FromArgb(146, 230, 146),
            "T4" or "C" => Color.FromArgb(245, 178, 107),
            "T5" or "D" => Color.FromArgb(198, 212, 222),
            _ => PrimaryText,
        };

    private static void DrawRoundedBadge(Graphics graphics, Rectangle rect, Color fill, Color border, float radius)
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
        using var borderPen = new Pen(border, 1f);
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
