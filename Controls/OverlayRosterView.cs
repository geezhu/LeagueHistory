using System.Globalization;
using League.Models;
using League.Services;

namespace League.Controls;

/// <summary>
/// 5v5 tactical roster view for the full in-game overlay panel, displaying team summaries,
/// enemy respawn countdowns, player cards, party markers, mastery, death streaks, and ally summoner timers.
/// </summary>
public sealed class OverlayRosterView : UserControl
{
    private static readonly Color Surface = Color.FromArgb(8, 29, 40);
    private static readonly Color CardSurface = Color.FromArgb(14, 42, 54);
    private static readonly Color MarkedCardSurface = Color.FromArgb(46, 40, 20);
    private static readonly Color BorderColor = Color.FromArgb(52, 98, 114);
    private static readonly Color PrimaryText = Color.FromArgb(232, 240, 244);
    private static readonly Color MutedText = Color.FromArgb(156, 182, 192);
    private static readonly Color GoldText = Color.FromArgb(245, 214, 122);
    private static readonly Color AllyAccent = Color.FromArgb(72, 198, 206);
    private static readonly Color EnemyAccent = Color.FromArgb(243, 179, 126);
    private static readonly Color DangerText = Color.FromArgb(255, 138, 122);

    private readonly Label _allyHeader = CreateHeaderLabel("我方", AllyAccent);
    private readonly Label _enemyHeader = CreateHeaderLabel("对方", EnemyAccent);
    private readonly Label _respawnBanner = new()
    {
        Dock = DockStyle.Top,
        Height = 22,
        ForeColor = DangerText,
        BackColor = Surface,
        Padding = new Padding(8, 2, 8, 0),
        AutoEllipsis = true,
        Visible = false,
    };
    private readonly TableLayoutPanel _grid = new()
    {
        Dock = DockStyle.Fill,
        ColumnCount = 2,
        RowCount = 5,
        BackColor = Surface,
        Padding = new Padding(6, 2, 6, 4),
    };
    private readonly CardSlot[] _slots = new CardSlot[10];
    private readonly ToolTip _tips = new() { ShowAlways = true };
    private readonly Func<int, string> _championName;

    public OverlayRosterView(Func<int, string> championName)
    {
        _championName = championName;
        Dock = DockStyle.Fill;
        BackColor = Surface;
        ForeColor = PrimaryText;
        DoubleBuffered = true;

        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 26,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Surface,
            Padding = new Padding(6, 2, 6, 0),
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        header.Controls.Add(_allyHeader, 0, 0);
        header.Controls.Add(_enemyHeader, 1, 0);

        _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        _grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50f));
        for (int r = 0; r < 5; r++)
        {
            _grid.RowStyles.Add(new RowStyle(SizeType.Percent, 20f));
        }

        for (int i = 0; i < 10; i++)
        {
            var card = CreateCardSlot(i);
            _slots[i] = card;
            _grid.Controls.Add(card.Root, i / 5, i % 5);
        }

        Controls.Add(_grid);
        Controls.Add(_respawnBanner);
        Controls.Add(header);
    }

    public event Action<int, LoadingPlayer>? PlayerSelected;

    public event Action<string, int>? AllySummonerClicked;

    public event Action<string, int>? AllySummonerRightClicked;

    public void ApplySnapshot(OverlaySharedSnapshot snapshot, double gameTime)
    {
        if (IsDisposed)
        {
            return;
        }

        var roster = snapshot.Roster;
        var seats = GameBarBridge.Slots(roster);
        UpdateTeamHeaders(snapshot);
        UpdateRespawnBanner(snapshot, seats);

        SuspendLayout();
        try
        {
            for (int i = 0; i < 10; i++)
            {
                RenderCard(_slots[i], seats[i], i, snapshot, gameTime);
            }
        }
        finally
        {
            ResumeLayout();
        }
    }

    private void UpdateTeamHeaders(OverlaySharedSnapshot snapshot)
    {
        var insight = snapshot.LiveState?.Insight;
        if (insight == null)
        {
            _allyHeader.Text = "我方";
            _enemyHeader.Text = "对方";
            return;
        }

        int diff = insight.GoldLead;
        string lead = diff == 0 ? "经济持平" : (diff > 0 ? $"领先 +{diff:N0}" : $"落后 {diff:N0}");
        _allyHeader.Text = $"我方  击杀 {insight.Own.Kills} · 装备 {insight.Own.ItemGold:N0} · {lead}";
        _enemyHeader.Text = $"对方  击杀 {insight.Enemy.Kills} · 装备 {insight.Enemy.ItemGold:N0}";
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
            _respawnBanner.Text = "敌方阵亡复活：" + string.Join(" · ", deadEnemies);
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
            slot.Root.BackColor = CardSurface;
            slot.PartyStripe.BackColor = BorderColor;
            slot.Icon.Image = null;
            slot.Headline.Text = "空缺位置";
            slot.Subline.Text = string.Empty;
            slot.Metrics.Text = string.Empty;
            SetSummonerButtons(slot, null, false, gameTime);
            return;
        }

        bool marked = snapshot.RespawnMarkedSlots.Contains(index);
        slot.Root.BackColor = marked ? MarkedCardSurface : CardSurface;
        slot.Icon.Image = snapshot.Icons.GetValueOrDefault(player.ChampionId);

        var party = snapshot.Parties.GetValueOrDefault(player.Key);
        slot.PartyStripe.BackColor = party != null ? Color.FromArgb((int)(0xFF000000 | party.Color)) : BorderColor;

        var tier = snapshot.Ranks.GetValueOrDefault(player.Key);
        string champ = _championName(player.ChampionId);
        string tierText = tier != null && !string.IsNullOrWhiteSpace(tier.Tier) ? $" [{tier.Tier}]" : string.Empty;
        string markText = marked ? "★ " : string.Empty;
        slot.Headline.Text = $"{markText}{champ}{tierText}";
        slot.Headline.ForeColor = player.Self ? GoldText : PrimaryText;

        string partyBadge = party != null ? $"[{party.Size}排] " : string.Empty;
        var mastery = snapshot.Masteries.GetValueOrDefault(player.Key);
        string masteryText = mastery is { Level: > 0 } ? $" · 熟Lv{mastery.Level}" : string.Empty;
        slot.Subline.Text = $"{partyBadge}{player.Name}{masteryText}";
        slot.Subline.ForeColor = party != null ? Color.FromArgb((int)(0xFF000000 | party.Color)) : MutedText;

        slot.Metrics.Text = BuildMetricsLine(player, tier, snapshot);
        var summoners = snapshot.LiveState?.Summoners.GetValueOrDefault(player.Key);
        SetSummonerButtons(slot, summoners, index < 5, gameTime);
    }

    private string BuildMetricsLine(LoadingPlayer player, PlayerChampionTier? tier, OverlaySharedSnapshot snapshot)
    {
        var parts = new List<string>(4);
        if (tier != null && !string.IsNullOrWhiteSpace(tier.Rate))
        {
            parts.Add(tier.Rate);
        }

        if (snapshot.LiveState?.Insight.Players.TryGetValue(player.Key, out var live) == true)
        {
            if (live.Respawn > 0.5)
            {
                parts.Add($"复活{Math.Ceiling(live.Respawn):0}s");
            }
            else if (live.KillParticipation is double kp)
            {
                parts.Add($"参团{kp:P0}");
            }

            if (live.ItemGold > 0)
            {
                parts.Add($"{live.ItemGold:N0}金");
            }
        }

        if (snapshot.DeathStreaks.TryGetValue(player.Key, out var streak) && streak.Highest is > 0)
        {
            parts.Add($"连死{streak.Current ?? 0}/{streak.Highest}");
        }

        return parts.Count > 0 ? string.Join(" · ", parts) : "点击查看英雄详情与战绩";
    }

    private void SetSummonerButtons(CardSlot slot, PlayerSummoner[]? summoners, bool isAlly, double gameTime)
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
            string shortName = ShortSpellName(spell.Spell.Name);
            if (isAlly && spell.ReadyAt is double readyAt && readyAt > gameTime + 0.5)
            {
                int rem = (int)Math.Ceiling(readyAt - gameTime);
                btn.Text = $"{shortName}\n{rem}s";
                btn.BackColor = Color.FromArgb(148, 86, 16);
                btn.ForeColor = Color.White;
            }
            else
            {
                btn.Text = shortName;
                btn.BackColor = Color.FromArgb(20, 56, 70);
                btn.ForeColor = isAlly ? AllyAccent : MutedText;
            }

            _tips.SetToolTip(
                btn,
                isAlly
                    ? $"{spell.Spell.Name}（左键计时/取消，右键发送到聊天）"
                    : $"{spell.Spell.Name}（敌方技能仅展示）"
            );
        }
    }

    private static string ShortSpellName(string name) =>
        string.IsNullOrWhiteSpace(name) ? "技能" : (name.Length > 2 ? name[..2] : name);

    private CardSlot CreateCardSlot(int index)
    {
        var root = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = CardSurface,
            Margin = new Padding(3),
            Padding = new Padding(0, 3, 4, 3),
            Cursor = Cursors.Hand,
        };
        var stripe = new Panel
        {
            Dock = DockStyle.Left,
            Width = 4,
            BackColor = BorderColor,
        };
        var icon = new PictureBox
        {
            Dock = DockStyle.Left,
            Width = 42,
            SizeMode = PictureBoxSizeMode.Zoom,
            Margin = new Padding(4),
            Cursor = Cursors.Hand,
        };
        var spellHost = CreateSpellHost(index, out var spells);
        var textPanel = new Panel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(6, 1, 2, 1),
            Cursor = Cursors.Hand,
        };
        var headline = CreateCardLabel(19, PrimaryText, DockStyle.Top);
        var subline = CreateCardLabel(17, MutedText, DockStyle.Top);
        var metrics = CreateCardLabel(0, Color.FromArgb(124, 178, 186), DockStyle.Fill);
        textPanel.Controls.Add(metrics);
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
        metrics.Click += Select;
        return new CardSlot(root, stripe, icon, headline, subline, metrics, spells);
    }

    private FlowLayoutPanel CreateSpellHost(int index, out Button[] spells)
    {
        var spellHost = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            Width = 82,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(2, 6, 0, 0),
        };
        spells = new Button[2];
        for (int s = 0; s < 2; s++)
        {
            int spellSlot = s;
            var btn = new Button
            {
                Width = 36,
                Height = 36,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Microsoft YaHei UI", 7.5f),
                Cursor = Cursors.Hand,
                Margin = new Padding(2, 0, 2, 0),
                Visible = false,
                TabStop = false,
            };
            btn.FlatAppearance.BorderColor = BorderColor;
            btn.FlatAppearance.BorderSize = 1;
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

    private static Label CreateCardLabel(int height, Color color, DockStyle dock) =>
        new()
        {
            Dock = dock,
            Height = height,
            ForeColor = color,
            AutoEllipsis = true,
            Cursor = Cursors.Hand,
        };

    private static Label CreateHeaderLabel(string text, Color color) =>
        new()
        {
            Dock = DockStyle.Fill,
            Text = text,
            ForeColor = color,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true,
        };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
        }

        base.Dispose(disposing);
    }

    private sealed class CardSlot(
        Panel root,
        Panel partyStripe,
        PictureBox icon,
        Label headline,
        Label subline,
        Label metrics,
        Button[] spells
    )
    {
        public Panel Root { get; } = root;

        public Panel PartyStripe { get; } = partyStripe;

        public PictureBox Icon { get; } = icon;

        public Label Headline { get; } = headline;

        public Label Subline { get; } = subline;

        public Label Metrics { get; } = metrics;

        public Button[] Spells { get; } = spells;

        public LoadingPlayer? Player { get; set; }
    }
}
