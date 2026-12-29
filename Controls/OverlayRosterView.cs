using League.Models;
using League.Services;

namespace League.Controls;

/// <summary>
/// Compact single-column 10-player roster list (我方 5 + 对方 5) for the left master pane
/// of <see cref="InGameFullPanelForm"/>. Empty seats are hidden, and real summoner spell icons are rendered.
/// </summary>
public sealed class OverlayRosterView : UserControl
{
    private static readonly Color Surface = Color.FromArgb(8, 29, 40);
    private static readonly Color CardSurface = Color.FromArgb(14, 42, 54);
    private static readonly Color SelectedSurface = Color.FromArgb(24, 72, 92);
    private static readonly Color MarkedSurface = Color.FromArgb(46, 40, 20);
    private static readonly Color StripeIdle = Color.FromArgb(36, 76, 92);
    private static readonly Color PrimaryText = Color.FromArgb(236, 244, 248);
    private static readonly Color MutedText = Color.FromArgb(146, 174, 186);
    private static readonly Color GoldText = Color.FromArgb(245, 214, 122);
    private static readonly Color AllyAccent = Color.FromArgb(72, 208, 216);
    private static readonly Color EnemyAccent = Color.FromArgb(243, 179, 126);
    private static readonly Color DangerText = Color.FromArgb(255, 138, 122);

    private readonly Font _nameFont = new("Microsoft YaHei UI", 9f, FontStyle.Bold);
    private readonly Font _subFont = new("Microsoft YaHei UI", 8f);
    private readonly Font _headerFont = new("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
    private readonly Font _spellFont = new("Microsoft YaHei UI", 8f, FontStyle.Bold);
    private readonly Dictionary<string, Image> _spellIconCache = new(StringComparer.Ordinal);
    private readonly Label _allyHeader;
    private readonly Label _enemyHeader;
    private readonly Label _respawnBanner = new()
    {
        Dock = DockStyle.Top,
        Height = 22,
        ForeColor = DangerText,
        BackColor = Color.FromArgb(28, 20, 26),
        Padding = new Padding(8, 3, 8, 2),
        AutoEllipsis = true,
        Visible = false,
    };
    private readonly DarkScrollContainer _scroll = new() { Dock = DockStyle.Fill, BackColor = Surface };
    private readonly CardSlot[] _slots = new CardSlot[10];
    private readonly ToolTip _tips = new() { ShowAlways = true };
    private readonly Func<int, string> _championName;
    private int _selectedSlot = -1;

    public OverlayRosterView(Func<int, string> championName)
    {
        _championName = championName;
        Dock = DockStyle.Fill;
        BackColor = Surface;
        ForeColor = PrimaryText;
        DoubleBuffered = true;

        _allyHeader = CreateTeamHeader("我方", AllyAccent);
        _enemyHeader = CreateTeamHeader("对方", EnemyAccent);
        _scroll.Content.Padding = new Padding(6, 4, 4, 6);

        _scroll.Content.Controls.Add(_allyHeader);
        for (int i = 0; i < 5; i++)
        {
            _slots[i] = CreateCardSlot(i);
            _scroll.Content.Controls.Add(_slots[i].Root);
        }

        _scroll.Content.Controls.Add(_enemyHeader);
        for (int i = 5; i < 10; i++)
        {
            _slots[i] = CreateCardSlot(i);
            _scroll.Content.Controls.Add(_slots[i].Root);
        }

        Controls.Add(_scroll);
        Controls.Add(_respawnBanner);
    }

    public event Action<int, LoadingPlayer>? PlayerSelected;

    public event Action<string, int>? AllySummonerClicked;

    public event Action<string, int>? AllySummonerRightClicked;

    public void ApplySnapshot(OverlaySharedSnapshot snapshot, double gameTime, int selectedSlot = -1)
    {
        if (IsDisposed)
        {
            return;
        }

        _selectedSlot = selectedSlot;
        var seats = GameBarBridge.Slots(snapshot.Roster);
        UpdateTeamHeaders(snapshot, seats);
        UpdateRespawnBanner(snapshot, seats);

        _scroll.Content.SuspendLayout();
        try
        {
            for (int i = 0; i < 10; i++)
            {
                RenderCard(_slots[i], seats[i], i, snapshot, gameTime);
            }
        }
        finally
        {
            _scroll.Content.ResumeLayout();
        }
    }

    private void UpdateTeamHeaders(OverlaySharedSnapshot snapshot, LoadingPlayer?[] seats)
    {
        bool hasEnemies = seats.Skip(5).Any(p => p != null);
        _enemyHeader.Visible = hasEnemies;

        var insight = snapshot.LiveState?.Insight;
        if (insight == null)
        {
            _allyHeader.Text = "我方";
            _enemyHeader.Text = "对方";
            return;
        }

        int diff = insight.GoldLead;
        string lead = diff == 0 ? "持平" : (diff > 0 ? $"+{diff:N0}" : $"{diff:N0}");
        _allyHeader.Text = $"我方  {insight.Own.Kills}杀 · {insight.Own.ItemGold:N0}金 ({lead})";
        _enemyHeader.Text = $"对方  {insight.Enemy.Kills}杀 · {insight.Enemy.ItemGold:N0}金";
    }

    private void UpdateRespawnBanner(OverlaySharedSnapshot snapshot, LoadingPlayer?[] seats)
    {
        var insight = snapshot.LiveState?.Insight;
        if (insight == null)
        {
            _respawnBanner.Visible = false;
            return;
        }

        var deadEnemies = new List<string>();
        for (int i = 5; i < 10; i++)
        {
            var player = seats[i];
            if (player != null && insight.Players.TryGetValue(player.Key, out var live) && live.Respawn > 0.5)
            {
                deadEnemies.Add($"{_championName(player.ChampionId)} {Math.Ceiling(live.Respawn):0}s");
            }
        }

        _respawnBanner.Visible = deadEnemies.Count > 0;
        if (deadEnemies.Count > 0)
        {
            _respawnBanner.Text = "敌复活：" + string.Join(" · ", deadEnemies);
        }
    }

    private void RenderCard(
        CardSlot slot,
        LoadingPlayer? player,
        int index,
        OverlaySharedSnapshot snapshot,
        double gameTime
    )
    {
        slot.Player = player;
        if (player == null)
        {
            slot.Root.Visible = false;
            return;
        }

        slot.Root.Visible = true;
        bool selected = index == _selectedSlot;
        bool marked = snapshot.RespawnMarkedSlots.Contains(index);
        slot.Root.BackColor =
            selected ? SelectedSurface
            : marked ? MarkedSurface
            : CardSurface;

        var nextIcon = snapshot.Icons.GetValueOrDefault(player.ChampionId);
        if (!ReferenceEquals(slot.Icon.Image, nextIcon))
        {
            slot.Icon.Image = nextIcon;
        }

        var party = snapshot.Parties.GetValueOrDefault(player.Key);
        slot.PartyStripe.BackColor =
            selected ? AllyAccent
            : party != null ? Color.FromArgb((int)(0xFF000000 | party.Color))
            : StripeIdle;

        var tier = snapshot.Ranks.GetValueOrDefault(player.Key);
        string champ = _championName(player.ChampionId);
        string tierTag = tier != null && !string.IsNullOrWhiteSpace(tier.Tier) ? $"  {tier.Tier}" : string.Empty;
        string markTag = marked ? "★ " : string.Empty;
        string partyTag = party != null ? $" [{party.Size}排]" : string.Empty;
        slot.Headline.Text = $"{markTag}{champ}{tierTag}{partyTag}";
        slot.Headline.ForeColor = player.Self ? GoldText : PrimaryText;

        slot.Subline.Text = BuildCompactSubline(player, snapshot);
        slot.Subline.ForeColor = party != null ? Color.FromArgb((int)(0xFF000000 | party.Color)) : MutedText;

        var summoners = snapshot.LiveState?.Summoners.GetValueOrDefault(player.Key);
        var spellIcons = snapshot.LiveState?.SummonerIcons;
        SetSummonerButtons(slot, summoners, spellIcons, index < 5, gameTime);
    }

    private static string BuildCompactSubline(LoadingPlayer player, OverlaySharedSnapshot snapshot)
    {
        var parts = new List<string>(3) { player.Name };
        if (snapshot.LiveState?.Insight.Players.TryGetValue(player.Key, out var live) == true)
        {
            if (live.Respawn > 0.5)
            {
                parts.Add($"复{Math.Ceiling(live.Respawn):0}s");
            }
            else if (live.ItemGold > 0)
            {
                parts.Add($"{live.ItemGold / 1000.0:0.0}k");
            }
        }

        if (snapshot.DeathStreaks.TryGetValue(player.Key, out var streak) && streak.Highest is > 0)
        {
            parts.Add($"连死{streak.Current ?? 0}/{streak.Highest}");
        }

        return string.Join(" · ", parts);
    }

    private void SetSummonerButtons(
        CardSlot slot,
        PlayerSummoner[]? summoners,
        IReadOnlyDictionary<string, string>? iconMap,
        bool isAlly,
        double gameTime
    )
    {
        for (int s = 0; s < 2; s++)
        {
            var btn = slot.Spells[s];
            var spell = summoners != null && s < summoners.Length ? summoners[s] : null;
            if (spell == null)
            {
                btn.Visible = false;
                continue;
            }

            btn.Visible = true;
            btn.Enabled = isAlly;
            Image? icon =
                iconMap != null && iconMap.TryGetValue(spell.Spell.Id, out string? b64)
                    ? DecodeSpellIcon(spell.Spell.Id, b64)
                    : null;
            if (!ReferenceEquals(btn.BackgroundImage, icon))
            {
                btn.BackgroundImage = icon;
                btn.BackgroundImageLayout = ImageLayout.Zoom;
            }

            if (isAlly && spell.ReadyAt is double readyAt && readyAt > gameTime + 0.5)
            {
                btn.Text = $"{Math.Ceiling(readyAt - gameTime):0}";
                btn.BackColor = Color.FromArgb(180, 120, 48, 8);
                btn.ForeColor = Color.White;
            }
            else
            {
                btn.Text = icon != null ? string.Empty : ShortSpellName(spell.Spell.Name);
                btn.BackColor = Color.FromArgb(18, 48, 62);
                btn.ForeColor = isAlly ? AllyAccent : MutedText;
            }

            _tips.SetToolTip(
                btn,
                isAlly ? $"{spell.Spell.Name}（左键计时，右键发聊天）" : $"{spell.Spell.Name}（仅展示）"
            );
        }
    }

    private Image? DecodeSpellIcon(string id, string base64)
    {
        if (string.IsNullOrWhiteSpace(base64))
        {
            return null;
        }

        if (_spellIconCache.TryGetValue(id, out var cached))
        {
            return cached;
        }

        try
        {
            using var ms = new MemoryStream(Convert.FromBase64String(base64));
            using var tmp = Image.FromStream(ms);
            var copy = new Bitmap(tmp);
            _spellIconCache[id] = copy;
            return copy;
        }
        catch
        {
            return null;
        }
    }

    private static string ShortSpellName(string name) =>
        string.IsNullOrWhiteSpace(name) ? "技" : (name.Length > 1 ? name[..1] : name);

    private CardSlot CreateCardSlot(int index)
    {
        var root = new Panel
        {
            Width = 244,
            Height = 42,
            BackColor = CardSurface,
            Margin = new Padding(0, 1, 0, 3),
            Padding = new Padding(0, 3, 4, 3),
            Cursor = Cursors.Hand,
            Visible = false,
        };
        var stripe = new Panel
        {
            Dock = DockStyle.Left,
            Width = 3,
            BackColor = StripeIdle,
        };
        var icon = new PictureBox
        {
            Dock = DockStyle.Left,
            Width = 34,
            SizeMode = PictureBoxSizeMode.Zoom,
            Margin = new Padding(3, 1, 2, 1),
            Cursor = Cursors.Hand,
        };
        var spellHost = CreateSpellHost(index, out var spells);
        var textPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(6, 0, 2, 0),
            Cursor = Cursors.Hand,
        };
        var headline = new Label
        {
            Dock = DockStyle.Top,
            Height = 19,
            Font = _nameFont,
            ForeColor = PrimaryText,
            AutoEllipsis = true,
            Cursor = Cursors.Hand,
        };
        var subline = new Label
        {
            Dock = DockStyle.Fill,
            Font = _subFont,
            ForeColor = MutedText,
            AutoEllipsis = true,
            Cursor = Cursors.Hand,
        };
        textPanel.Controls.Add(subline);
        textPanel.Controls.Add(headline);

        root.Controls.Add(textPanel);
        root.Controls.Add(spellHost);
        root.Controls.Add(icon);
        root.Controls.Add(stripe);

        void Select(object? _, EventArgs __)
        {
            if (_slots[index].Player is { ChampionId: > 0 } p)
            {
                PlayerSelected?.Invoke(index, p);
            }
        }

        root.Click += Select;
        icon.Click += Select;
        textPanel.Click += Select;
        headline.Click += Select;
        subline.Click += Select;
        return new CardSlot(root, stripe, icon, headline, subline, spells);
    }

    private FlowLayoutPanel CreateSpellHost(int index, out Button[] spells)
    {
        var spellHost = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            Width = 56,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 4, 0, 0),
        };
        spells = new Button[2];
        for (int s = 0; s < 2; s++)
        {
            int spellSlot = s;
            var btn = new Button
            {
                Width = 26,
                Height = 26,
                FlatStyle = FlatStyle.Flat,
                Font = _spellFont,
                Cursor = Cursors.Hand,
                Margin = new Padding(1, 0, 1, 0),
                Visible = false,
                TabStop = false,
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.MouseUp += (_, e) => HandleSpellMouseUp(index, spellSlot, e.Button);
            spells[s] = btn;
            spellHost.Controls.Add(btn);
        }

        return spellHost;
    }

    private void HandleSpellMouseUp(int index, int spellSlot, MouseButtons button)
    {
        var player = _slots[index].Player;
        if (player == null || index >= 5)
        {
            return;
        }

        if (button == MouseButtons.Right)
        {
            AllySummonerRightClicked?.Invoke(player.Key, spellSlot);
        }
        else if (button == MouseButtons.Left)
        {
            AllySummonerClicked?.Invoke(player.Key, spellSlot);
        }
    }

    private Label CreateTeamHeader(string text, Color color) =>
        new()
        {
            Width = 244,
            Height = 22,
            Text = text,
            Font = _headerFont,
            ForeColor = color,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
            Margin = new Padding(2, 4, 0, 2),
        };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
            _nameFont.Dispose();
            _subFont.Dispose();
            _headerFont.Dispose();
            _spellFont.Dispose();
            foreach (var img in _spellIconCache.Values)
            {
                img.Dispose();
            }

            _spellIconCache.Clear();
        }

        base.Dispose(disposing);
    }

    private sealed class CardSlot(
        Panel root,
        Panel partyStripe,
        PictureBox icon,
        Label headline,
        Label subline,
        Button[] spells
    )
    {
        public Panel Root { get; } = root;

        public Panel PartyStripe { get; } = partyStripe;

        public PictureBox Icon { get; } = icon;

        public Label Headline { get; } = headline;

        public Label Subline { get; } = subline;

        public Button[] Spells { get; } = spells;

        public LoadingPlayer? Player { get; set; }
    }
}
