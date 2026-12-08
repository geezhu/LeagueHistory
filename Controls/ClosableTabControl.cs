using System.Drawing.Drawing2D;
using League.Controls;
using static League.FormMain;

namespace League.Controls
{
    public class ClosableTabControl : TabControl
    {
        // 新增字段：记录“不可关闭的Tab”
        public TabPage? ProtectedTab { get; private set; }

        private const int CloseButtonSize = 12;
        private const int CloseButtonInset = 4;
        private const int TextInset = 10;
        private const int AccentHeight = 2;

        // A person glyph in front of the account's own tab, which has no close button.
        private const string OwnTabGlyph = "";

        private readonly Dictionary<int, Rectangle> _closeButtonBounds = new Dictionary<int, Rectangle>();
        private readonly ContextMenuStrip _tabMenu = new ContextMenuStrip();
        private Rectangle _closeAllBounds;
        private int _hoverTab = -1;
        private bool _hoverClose;
        private bool _hoverCloseAll;

        public ClosableTabControl()
        {
            SetStyle(
                ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer,
                true
            );
            DrawMode = TabDrawMode.OwnerDrawFixed;
            SizeMode = TabSizeMode.Normal;
            Appearance = TabAppearance.Normal;
            Padding = new Point(20, 4); // 标签标题内边距，避免文字与叉重叠

            // 立即触发重绘
            Invalidate();
        }

        // The account's own tab stays open, so it is drawn without a close button and a click there closes nothing.
        private static bool IsClosable(TabPage page) =>
            !(
                page.Tag is string puuid
                && string.Equals(puuid, Globals.CurrentPuuid, StringComparison.OrdinalIgnoreCase)
            );

        private MatchTabContent? FindMatchTabContent()
        {
            var parent = Parent;
            while (parent != null && parent is not MatchTabContent)
            {
                parent = parent.Parent;
            }

            return parent as MatchTabContent;
        }

        private void CloseSingleTab(TabPage page)
        {
            if (!IsClosable(page))
            {
                return;
            }

            if (FindMatchTabContent() is { } matchTabContent)
            {
                matchTabContent.CloseTab(page);
            }
            else
            {
                TabPages.Remove(page);
                page.Dispose();
            }
        }

        private void CloseAllClosableTabs()
        {
            if (FindMatchTabContent() is { } matchTabContent)
            {
                matchTabContent.CloseAllOtherPlayers();
                return;
            }

            foreach (var page in TabPages.Cast<TabPage>().Where(IsClosable).ToList())
            {
                TabPages.Remove(page);
                page.Dispose();
            }
        }

        private void CloseOtherClosableTabs(TabPage keep)
        {
            if (FindMatchTabContent() is { } matchTabContent)
            {
                matchTabContent.CloseOtherTabs(keep);
                return;
            }

            foreach (var page in TabPages.Cast<TabPage>().Where(p => !ReferenceEquals(p, keep) && IsClosable(p)).ToList())
            {
                TabPages.Remove(page);
                page.Dispose();
            }
        }

        private void CloseRightClosableTabs(TabPage anchor)
        {
            if (FindMatchTabContent() is { } matchTabContent)
            {
                matchTabContent.CloseTabsToRight(anchor);
                return;
            }

            int index = TabPages.IndexOf(anchor);
            if (index < 0)
            {
                return;
            }

            foreach (var page in TabPages.Cast<TabPage>().Skip(index + 1).Where(IsClosable).ToList())
            {
                TabPages.Remove(page);
                page.Dispose();
            }
        }

        private void ShowTabContextMenu(TabPage page, Point location)
        {
            _tabMenu.Items.Clear();
            int index = TabPages.IndexOf(page);
            bool canCloseCurrent = IsClosable(page);
            bool hasOtherClosable = TabPages.Cast<TabPage>().Any(p => !ReferenceEquals(p, page) && IsClosable(p));
            bool hasRightClosable = index >= 0 && TabPages.Cast<TabPage>().Skip(index + 1).Any(IsClosable);
            bool hasAnyClosable = TabPages.Cast<TabPage>().Any(IsClosable);

            var closeCurrent = new ToolStripMenuItem("关闭当前标签") { Enabled = canCloseCurrent };
            closeCurrent.Click += (_, _) => CloseSingleTab(page);

            var closeOthers = new ToolStripMenuItem("关闭其他标签") { Enabled = hasOtherClosable };
            closeOthers.Click += (_, _) => CloseOtherClosableTabs(page);

            var closeRight = new ToolStripMenuItem("关闭右侧标签") { Enabled = hasRightClosable };
            closeRight.Click += (_, _) => CloseRightClosableTabs(page);

            var closeAll = new ToolStripMenuItem("关闭全部他人标签") { Enabled = hasAnyClosable };
            closeAll.Click += (_, _) => CloseAllClosableTabs();

            _tabMenu.Items.AddRange([closeCurrent, closeOthers, closeRight, new ToolStripSeparator(), closeAll]);
            _tabMenu.Show(this, location);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);

            if (e.Button == MouseButtons.Left && !_closeAllBounds.IsEmpty && _closeAllBounds.Contains(e.Location))
            {
                CloseAllClosableTabs();
                return;
            }

            if (e.Button == MouseButtons.Middle)
            {
                int hit = Enumerable.Range(0, TabCount).FirstOrDefault(i => GetTabRect(i).Contains(e.Location), -1);
                if (hit >= 0)
                {
                    CloseSingleTab(TabPages[hit]);
                }

                return;
            }

            if (e.Button == MouseButtons.Right)
            {
                int hit = Enumerable.Range(0, TabCount).FirstOrDefault(i => GetTabRect(i).Contains(e.Location), -1);
                if (hit >= 0)
                {
                    ShowTabContextMenu(TabPages[hit], e.Location);
                }

                return;
            }

            if (e.Button != MouseButtons.Left)
            {
                return;
            }

            for (int i = 0; i < TabCount; i++)
            {
                if (_closeButtonBounds.TryGetValue(i, out var rect) && rect.Contains(e.Location))
                {
                    CloseSingleTab(TabPages[i]);
                    break;
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int tab = Enumerable.Range(0, TabCount).FirstOrDefault(i => GetTabRect(i).Contains(e.Location), -1);
            bool close = tab >= 0 && _closeButtonBounds.TryGetValue(tab, out var rect) && rect.Contains(e.Location);
            bool closeAll = !_closeAllBounds.IsEmpty && _closeAllBounds.Contains(e.Location);
            if (tab != _hoverTab || close != _hoverClose || closeAll != _hoverCloseAll)
            {
                _hoverTab = tab;
                _hoverClose = close;
                _hoverCloseAll = closeAll;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (_hoverTab >= 0 || _hoverCloseAll)
            {
                _hoverTab = -1;
                _hoverClose = false;
                _hoverCloseAll = false;
                Invalidate();
            }
        }

        // 最后防线：不允许 Tab 完全清空（至少留一个）
        protected override void OnControlRemoved(ControlEventArgs e)
        {
            base.OnControlRemoved(e);

            if (TabCount == 0)
            {
                MessageBox.Show("必须至少保留自己的数据页", "提示", MessageBoxButtons.OK, MessageBoxIcon.Asterisk);
                // 如果你能拿到自己 Tab 的引用，可以在这里加回去：
                // 但因为没有引用，这里只能提示，实际不加回
            }
        }

        // The strip takes the page canvas colour and ends in one divider; the pages sit under it without a frame.
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            e.Graphics.Clear(Theme.Canvas);
            _closeButtonBounds.Clear();
            _closeAllBounds = Rectangle.Empty;
            if (TabCount == 0)
            {
                return;
            }

            int stripBottom = Enumerable.Range(0, TabCount).Max(i => GetTabRect(i).Bottom);
            using (var divider = new SolidBrush(Theme.Divider))
            {
                e.Graphics.FillRectangle(divider, 0, stripBottom, Width, 1);
            }

            for (int i = 0; i < TabCount; i++)
            {
                PaintTab(e.Graphics, i, stripBottom);
            }

            PaintCloseAllButton(e.Graphics, stripBottom);
        }

        private void PaintCloseAllButton(Graphics g, int stripBottom)
        {
            int closableCount = TabPages.Cast<TabPage>().Count(IsClosable);
            if (closableCount < 2)
            {
                return;
            }

            const int buttonWidth = 68;
            const int buttonHeight = 20;
            int lastRight = Enumerable.Range(0, TabCount).Max(i => GetTabRect(i).Right);
            int x = Width - buttonWidth - 8;
            if (x < lastRight + 8)
            {
                return;
            }

            int y = Math.Max(2, (stripBottom - buttonHeight) / 2);
            _closeAllBounds = new Rectangle(x, y, buttonWidth, buttonHeight);
            using var fill = new SolidBrush(_hoverCloseAll ? Theme.ControlFill : Theme.Canvas);
            using var border = new Pen(_hoverCloseAll ? Theme.DividerStrong : Theme.Divider);
            g.FillRectangle(fill, _closeAllBounds);
            g.DrawRectangle(border, _closeAllBounds.X, _closeAllBounds.Y, _closeAllBounds.Width - 1, _closeAllBounds.Height - 1);
            TextRenderer.DrawText(
                g,
                "清空他人",
                Font,
                _closeAllBounds,
                _hoverCloseAll ? Theme.Ink : Theme.Muted,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine
            );
        }

        // The selected tab is a white tab with an accent line under it; the others are plain text that lightens on
        // hover. Only a closable tab has a close button, at the right edge.
        private void PaintTab(Graphics g, int index, int stripBottom)
        {
            var page = TabPages[index];
            bool selected = index == SelectedIndex;
            var tabRect = GetTabRect(index);
            var face = new Rectangle(tabRect.X, tabRect.Y, tabRect.Width, stripBottom - tabRect.Y);
            if (selected || index == _hoverTab)
            {
                using var fill = new SolidBrush(selected ? Theme.Surface : Theme.ControlFill);
                g.FillRectangle(fill, face);
            }
            if (selected)
            {
                using var accent = new SolidBrush(Theme.Accent);
                g.FillRectangle(accent, face.X, stripBottom - AccentHeight, face.Width, AccentHeight);
            }

            bool closable = IsClosable(page);
            int textLeft = face.X + TextInset;
            if (!closable)
            {
                using var iconFont = new Font(Theme.IconFontName, 9f);
                var icon = new Rectangle(textLeft - 2, face.Y, 16, face.Height);
                TextRenderer.DrawText(
                    g,
                    OwnTabGlyph,
                    iconFont,
                    icon,
                    selected ? Theme.Accent : Theme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding
                );
                textLeft = icon.Right + 2;
            }

            int textRight = closable ? face.Right - CloseButtonSize - CloseButtonInset - 2 : face.Right - 4;
            TextRenderer.DrawText(
                g,
                page.Text,
                Font,
                new Rectangle(textLeft, face.Y, Math.Max(1, textRight - textLeft), face.Height),
                selected ? Theme.Heading : Theme.Muted,
                TextFormatFlags.Left
                    | TextFormatFlags.VerticalCenter
                    | TextFormatFlags.SingleLine
                    | TextFormatFlags.EndEllipsis
            );

            if (closable)
            {
                PaintCloseButton(g, index, tabRect);
            }
        }

        private void PaintCloseButton(Graphics g, int index, Rectangle tabRect)
        {
            Rectangle closeRect = new Rectangle(
                tabRect.Right - CloseButtonSize - CloseButtonInset,
                tabRect.Top + (tabRect.Height - CloseButtonSize) / 2,
                CloseButtonSize,
                CloseButtonSize
            );
            _closeButtonBounds[index] = closeRect;

            bool hover = index == _hoverTab && _hoverClose;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if (hover)
            {
                using var halo = new SolidBrush(Theme.DividerStrong);
                var circle = Rectangle.Inflate(closeRect, 3, 3);
                g.FillEllipse(halo, circle);
            }

            using Pen pen = new Pen(hover ? Theme.Ink : Theme.Muted, 1.5f);
            g.DrawLine(pen, closeRect.Left + 3, closeRect.Top + 3, closeRect.Right - 3, closeRect.Bottom - 3);
            g.DrawLine(pen, closeRect.Right - 3, closeRect.Top + 3, closeRect.Left + 3, closeRect.Bottom - 3);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _tabMenu.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
