using League.Infrastructure;
using League.Services;

namespace League.Controls;

public partial class PlayerCardControl
{
    private const int ChampionBarHeight = 42;
    private readonly Panel _championBar = new()
    {
        Height = ChampionBarHeight,
        Dock = DockStyle.Bottom,
        BackColor = Theme.Canvas,
    };
    private readonly PictureBox _currentHero = new()
    {
        Location = new Point(7, 5),
        Size = new Size(32, 32),
        SizeMode = PictureBoxSizeMode.Zoom,
    };
    private readonly Label _heroName = new()
    {
        Location = new Point(45, 3),
        Height = 19,
        AutoEllipsis = true,
    };
    private readonly Label _heroTier = new()
    {
        Location = new Point(45, 22),
        Height = 18,
        AutoSize = false,
        AutoEllipsis = true,
        ForeColor = Theme.Accent,
    };
    private Func<int, Task<PlayerChampionTier>>? _tierLoader;
    private Action<int, PlayerChampionTier>? _openHero;
    private PlayerChampionTier? _currentTier;
    private int _tierGeneration,
        _iconGeneration,
        _iconHero;
    private IGameResources? _resources;
    private Func<int, Task<Image?>>? _championIconLoader;

    // 未绑定时每次取当前的 Globals.resLoading。
    private IGameResources? Resources => _resources ?? FormMain.Globals.resLoading;

    // 英雄名和图标来自这份资源；不调用则使用全局资源。
    public void BindResources(IGameResources resources)
    {
        _resources = resources;
    }

    public void BindChampionInfo(Func<int, Task<PlayerChampionTier>> load, Action<int, PlayerChampionTier> open)
    {
        _tierLoader = load;
        _openHero = open;
        _ = RefreshChampionAsync();
    }

    private void ConfigureChampionBar()
    {
        _championBar.Controls.AddRange(new Control[] { _currentHero, _heroName, _heroTier });
        SummaryPanel.Controls.Add(_championBar);
        _heroName.Text = "尚未选择";
        var retry = new System.Windows.Forms.Timer(components!) { Interval = 10000 };
        retry.Tick += (_, _) =>
        {
            if (
                Visible
                && CurrentChampionId > 0
                && _tierLoader != null
                && (_currentTier == null || _currentTier.ReferencePosition)
            )
            {
                _ = RefreshChampionAsync();
            }
        };
        retry.Start();
        _championBar.Resize += (_, _) => _heroTier.Width = _heroName.Width = Math.Max(30, _championBar.Width - 52);
        foreach (Control control in _championBar.Controls)
        {
            control.Cursor = Cursors.Hand;
            control.Click += (_, _) =>
            {
                if (CurrentChampionId > 0 && _currentTier is { Queue: > 0 } tier && tier.Rate != "暂无梯队")
                {
                    _openHero?.Invoke(CurrentChampionId, tier);
                }
            };
        }
        Disposed += (_, _) =>
        {
            _tierGeneration++;
            _iconGeneration++;
            _currentHero.Image?.Dispose();
            _currentHero.Image = null;
        };
    }

    private async Task RefreshChampionAsync()
    {
        if (IsDisposed)
        {
            return;
        }

        int id = CurrentChampionId,
            generation = ++_tierGeneration;
        _currentTier = null;
        if (_iconHero != id)
        {
            _iconGeneration++;
            _currentHero.Image?.Dispose();
            _currentHero.Image = null;
            _iconHero = 0;
        }
        _heroName.Text = id > 0 ? Resources?.GetChampionById(id)?.Name ?? $"英雄 {id}" : "尚未选择";
        _heroTier.Text = id > 0 ? "梯队读取中…" : "";
        foreach (Control child in _championBar.Controls)
        {
            _statisticsTips?.SetToolTip(child, "");
        }

        if (id <= 0)
        {
            return;
        }

        if (_iconHero != id)
        {
            _iconHero = id;
            _ = LoadChampionIconAsync(id, ++_iconGeneration);
        }
        if (_tierLoader == null)
        {
            _heroTier.Text = "梯队待加载";
            return;
        }
        try
        {
            var tier = await _tierLoader(id);
            if (IsDisposed || generation != _tierGeneration)
            {
                return;
            }

            _currentTier = tier;
            _heroTier.Text = tier.Tier + " · " + tier.Rate;
            _heroTier.ForeColor = AramMetaView.TierColor(tier.Tier);
            foreach (Control c in _championBar.Controls)
            {
                _statisticsTips?.SetToolTip(c, tier.Note);
            }
        }
        catch (Exception ex)
        {
            // A failed optional recommendation keeps the player card usable and can be retried.
            AppLog.Shared.Warn(LogCategory.Ui, "Champion tier", ex);
            if (!IsDisposed && generation == _tierGeneration)
            {
                _heroTier.Text = "梯队暂不可用";
            }
        }
    }

    private async Task LoadChampionIconAsync(int id, int generation)
    {
        try
        {
            var image = await (_championIconLoader?.Invoke(id) ?? Resources!.GetChampionIconAsync(id));
            if (IsDisposed || CurrentChampionId != id || generation != _iconGeneration)
            {
                image?.Dispose();
                return;
            }
            var previous = _currentHero.Image;
            _currentHero.Image = image;
            if (!ReferenceEquals(previous, image))
            {
                previous?.Dispose();
            }
        }
        catch (Exception ex)
        {
            // The icon is optional; release its active marker so a later refresh can retry.
            AppLog.Shared.Warn(LogCategory.Ui, "Champion icon", ex);
            if (!IsDisposed && CurrentChampionId == id && generation == _iconGeneration)
            {
                _iconHero = 0;
            }
        }
    }
}
