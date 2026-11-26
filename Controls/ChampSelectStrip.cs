using League.Models;
using League.Services;

namespace League.Controls;

/// <summary>
/// A row of champion portraits for a <see cref="ChampSelectRecord"/>: our team first, then a gap, then the enemies the
/// client revealed. It has a fixed size, so it can sit against the right edge of the blank band above the teams.
/// </summary>
public sealed class ChampSelectStrip : Control
{
    public const int IconSize = 32;
    public const int IconGap = 3;
    public const int TeamGap = 14;
    private const int TeamSize = 5;

    private readonly ChampSelectRecord _record;
    private readonly Func<int, Task<Image?>> _iconLoader;
    private readonly Func<int, string?>? _nameOf;
    private readonly ToolTip _tips = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Dictionary<int, Image?> _icons = [];

    public ChampSelectStrip(
        ChampSelectRecord record,
        Func<int, Task<Image?>> iconLoader,
        Func<int, string?>? nameOf = null
    )
    {
        _record = record;
        _iconLoader = iconLoader;
        _nameOf = nameOf;
        SetStyle(ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Size = new Size(TotalWidth, IconSize + 4);
        _record.Changed += OnChanged;
        Rebuild();
    }

    public static int TotalWidth => 2 * TeamSize * (IconSize + IconGap) + TeamGap;

    /// <summary>Where the icon at a seat sits: our seats 0-4 first, the enemy seats continue after the gap.</summary>
    public static Rectangle IconBounds(bool ally, int seat) =>
        new(
            (ally ? 0 : TeamSize * (IconSize + IconGap) + TeamGap) + seat * (IconSize + IconGap),
            2,
            IconSize,
            IconSize
        );

    private void OnChanged()
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            // The record is updated from the champion select loop; dropping the call when the window is closing is fine.
            try
            {
                BeginInvoke(Rebuild);
            }
            catch (InvalidOperationException) { }
        }
        else
        {
            Rebuild();
        }
    }

    private void Rebuild()
    {
        if (IsDisposed)
        {
            return;
        }

        SuspendLayout();
        foreach (var old in Controls.OfType<PickIcon>().ToList())
        {
            Controls.Remove(old);
            old.Dispose();
        }

        AddIcons(_record.Allies, ally: true);
        AddIcons(_record.Enemies, ally: false);
        Visible = !_record.IsEmpty;
        ResumeLayout();
    }

    private void AddIcons(IReadOnlyList<int> champions, bool ally)
    {
        for (int seat = 0; seat < champions.Count && seat < TeamSize; seat++)
        {
            int id = champions[seat];
            var icon = new PickIcon(id, ally ? Theme.BlueTeam : Theme.RedTeam) { Bounds = IconBounds(ally, seat) };
            _icons.TryGetValue(id, out var image);
            icon.Portrait = image;
            _tips.SetToolTip(icon, _nameOf?.Invoke(id) ?? $"#{id}");
            Controls.Add(icon);
            if (!_icons.ContainsKey(id))
            {
                _ = LoadIconAsync(id);
            }
        }
    }

    private async Task LoadIconAsync(int id)
    {
        _icons[id] = null;
        Image? image = null;
        try
        {
            image = await _iconLoader(id).WaitAsync(_lifetime.Token);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Game, $"选人英雄头像加载失败 {id}", ex);
        }

        if (IsDisposed)
        {
            return;
        }

        _icons[id] = image;
        // The icons are shared with the rest of the app and are not ours to dispose.
        foreach (var icon in Controls.OfType<PickIcon>().Where(c => c.ChampionId == id))
        {
            icon.Portrait = image;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _record.Changed -= OnChanged;
            _lifetime.Cancel();
            _lifetime.Dispose();
            _tips.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>One portrait with a border in its team's colour.</summary>
    private sealed class PickIcon : Control
    {
        private readonly Color _team;
        private Image? _portrait;

        public PickIcon(int championId, Color team)
        {
            ChampionId = championId;
            _team = team;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        }

        public int ChampionId { get; }

        public Image? Portrait
        {
            get => _portrait;
            set
            {
                _portrait = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var area = new Rectangle(0, 0, Width, Height);
            using var fill = new SolidBrush(Theme.ControlFill);
            e.Graphics.FillRectangle(fill, area);
            if (_portrait != null)
            {
                e.Graphics.DrawImage(_portrait, area);
            }

            using var border = new Pen(_team, 2f);
            e.Graphics.DrawRectangle(border, 1, 1, Width - 2, Height - 2);
        }
    }
}
