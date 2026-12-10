using League.Models;

namespace League.Controls;

internal static class PlayerTeamsLayout
{
    public static void Show(TableLayoutPanel table, Control parent)
    {
        Control surface = table.Parent is Panel panel && panel.Name == "PlayerTeamsSurface" ? panel : table;
        if (surface.Parent != parent)
        {
            parent.Controls.Add(surface);
        }

        surface.Dock = DockStyle.Fill;
        surface.Visible = true;
        table.Visible = true;
        surface.BringToFront();
    }

    public static void Hide(TableLayoutPanel table)
    {
        if (table.Parent is Panel panel && panel.Name == "PlayerTeamsSurface")
        {
            panel.Visible = false;
        }

        table.Visible = false;
    }

    /// <summary>
    /// Puts the game timer in the blank band above the teams, which the table leaves free by sitting 51 pixels down.
    /// </summary>
    public static GameTimerLabel? AttachTimer(TableLayoutPanel table, GameClock clock)
    {
        if (table.Parent is not Panel { Name: "PlayerTeamsSurface" } host)
        {
            return null;
        }

        var label = new GameTimerLabel(clock) { Location = new Point(table.Left + 8, 10), Size = new Size(320, 32) };
        host.Controls.Add(label);
        label.BringToFront();
        return label;
    }

    /// <summary>
    /// Puts a toggle button next to the game timer so every player card can switch between full and current-champion
    /// statistics without refetching.
    /// </summary>
    public static CheckBox? AttachChampionFilter(TableLayoutPanel table, Action<bool> onChanged)
    {
        if (table.Parent is not Panel { Name: "PlayerTeamsSurface" } host)
        {
            return null;
        }

        var font = new Font("Microsoft YaHei UI", 9f);
        var toggle = new CheckBox
        {
            Name = "RoomChampionFilterToggle",
            Appearance = Appearance.Button,
            Text = "仅看当前英雄",
            TextAlign = ContentAlignment.MiddleCenter,
            FlatStyle = FlatStyle.Flat,
            Cursor = Cursors.Hand,
            Location = new Point(table.Left + 336, 11),
            Size = new Size(124, 28),
            Font = font,
        };
        toggle.Disposed += (_, _) => font.Dispose();
        toggle.FlatAppearance.BorderSize = 1;

        void ApplyStyle()
        {
            toggle.BackColor = toggle.Checked ? AccentColors.Fill : Color.White;
            toggle.ForeColor = toggle.Checked ? Color.White : Theme.Ink;
            toggle.FlatAppearance.BorderColor = toggle.Checked ? AccentColors.Fill : Color.FromArgb(203, 213, 225);
        }

        ApplyStyle();
        toggle.CheckedChanged += (_, _) =>
        {
            ApplyStyle();
            onChanged(toggle.Checked);
        };
        host.Controls.Add(toggle);
        toggle.BringToFront();
        return toggle;
    }

    /// <summary>
    /// Puts a manual refresh button beside the champion filter so the user can force-reload all loaded room cards.
    /// </summary>
    public static Button? AttachRefreshButton(TableLayoutPanel table, Func<Task> onRefresh)
    {
        if (table.Parent is not Panel { Name: "PlayerTeamsSurface" } host)
        {
            return null;
        }

        var font = new Font("Microsoft YaHei UI", 9f);
        var button = new Button
        {
            Name = "RoomRefreshButton",
            Text = "刷新战绩",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Theme.Ink,
            Cursor = Cursors.Hand,
            Location = new Point(table.Left + 468, 11),
            Size = new Size(92, 28),
            Font = font,
        };
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
        button.Disposed += (_, _) => font.Dispose();
        button.Click += async (_, _) =>
        {
            if (button.IsDisposed || !button.Enabled)
            {
                return;
            }

            button.Enabled = false;
            button.Text = "刷新中…";
            try
            {
                await onRefresh();
            }
            finally
            {
                if (!button.IsDisposed)
                {
                    button.Text = "刷新战绩";
                    button.Enabled = true;
                }
            }
        };
        host.Controls.Add(button);
        button.BringToFront();
        return button;
    }

    /// <summary>Puts the champion select portraits against the right edge of the same band as the timer.</summary>
    public static ChampSelectStrip? AttachChampSelect(
        TableLayoutPanel table,
        ChampSelectRecord record,
        Func<int, Task<Image?>> iconLoader,
        Func<int, string?>? nameOf = null
    )
    {
        if (table.Parent is not Panel { Name: "PlayerTeamsSurface" } host)
        {
            return null;
        }

        var strip = new ChampSelectStrip(record, iconLoader, nameOf)
        {
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            Location = new Point(host.ClientSize.Width - ChampSelectStrip.TotalWidth - 16, 7),
        };
        host.Controls.Add(strip);
        strip.BringToFront();
        return strip;
    }

    public static void Attach(TableLayoutPanel table)
    {
        var parent = table.Parent;
        if (parent == null)
        {
            return;
        }

        var host = new Panel
        {
            Name = "PlayerTeamsSurface",
            Dock = DockStyle.Fill,
            AutoScroll = true,
            BackColor = Color.FromArgb(245, 247, 250),
        };
        parent.Controls.Add(host);
        host.Controls.Add(table);
        table.Dock = DockStyle.None;
        table.AutoScroll = false;
        table.ColumnCount = 5;
        table.RowCount = 2;
        table.GrowStyle = TableLayoutPanelGrowStyle.FixedSize;
        table.ColumnStyles.Clear();
        table.RowStyles.Clear();
        for (int i = 0; i < 5; i++)
        {
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 20));
        }

        for (int i = 0; i < 2; i++)
        {
            table.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        }

        void ResizeGrid()
        {
            if (table.IsDisposed)
            {
                return;
            }

            var size = new Size(Math.Max(1100, host.ClientSize.Width), Math.Max(600, host.ClientSize.Height));
            if (table.Size != size)
            {
                table.Size = size;
            }
        }
        host.SizeChanged += (_, _) => ResizeGrid();
        table.ControlAdded += (_, _) => table.Invalidate();
        table.ControlRemoved += (_, _) => table.Invalidate();
        table.CellPaint += (_, e) =>
        {
            if (table.GetControlFromPosition(e.Column, e.Row) != null)
            {
                return;
            }

            var bounds = Rectangle.Inflate(e.CellBounds, -5, -5);
            using var fill = new SolidBrush(Color.FromArgb(249, 251, 253));
            using var border = new Pen(Color.FromArgb(226, 233, 241));
            e.Graphics.FillRectangle(fill, bounds);
            e.Graphics.DrawRectangle(border, bounds);
            TextRenderer.DrawText(
                e.Graphics,
                "等待玩家",
                table.Font,
                bounds,
                Color.FromArgb(157, 169, 183),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
            );
        };
        ResizeGrid();
        host.BringToFront();
    }
}
