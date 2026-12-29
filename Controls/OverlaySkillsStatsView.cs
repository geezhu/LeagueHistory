using System.Globalization;
using League.Models;
using League.Services;
using League.UIHelpers;
using Newtonsoft.Json.Linq;

namespace League.Controls;

/// <summary>
/// Interactive Skills &amp; Stats tab for the floating overlay champion detail view:
/// game-HUD style stats panel, expandable full stats table, per-player augment stack editor,
/// ultimate haste &amp; hypothetical ability haste simulator, and dynamic spell tooltips.
/// </summary>
public sealed class OverlaySkillsStatsView : UserControl
{
    private static readonly Color Surface = Color.FromArgb(8, 29, 40);
    private static readonly Color CardSurface = Color.FromArgb(14, 42, 54);
    private static readonly Color TileSurface = Color.FromArgb(18, 52, 66);
    private static readonly Color BorderColor = Color.FromArgb(52, 98, 114);
    private static readonly Color PrimaryText = Color.FromArgb(232, 240, 244);
    private static readonly Color MutedText = Color.FromArgb(156, 182, 192);
    private static readonly Color GoldText = Color.FromArgb(245, 214, 122);
    private static readonly Color AccentText = Color.FromArgb(104, 232, 238);
    private static readonly Color HealthGreen = Color.FromArgb(46, 152, 86);
    private static readonly Color ManaBlue = Color.FromArgb(52, 132, 210);

    private static readonly string[] PrimaryStatNames =
    [
        "攻击力",
        "法术强度",
        "护甲",
        "魔法抗性",
        "攻击速度",
        "技能急速",
        "暴击几率",
        "移动速度",
    ];

    private readonly DarkScrollContainer _scroll = new() { Dock = DockStyle.Fill, BackColor = Surface };
    private FlowLayoutPanel _body => _scroll.Content;
    private readonly ContextMenuStrip _augmentMenu = new();
    private readonly ToolTip _tips = new() { ShowAlways = true };
    private readonly Dictionary<string, int> _rankOverrides = new(StringComparer.OrdinalIgnoreCase);

    private OverlaySharedSnapshot _snapshot = OverlaySharedSnapshot.Empty;
    private LoadingPlayer? _player;
    private double _gameTime;
    private double? _hasteOverride;
    private bool _showMoreStats;
    private string _playerKey = string.Empty;
    private string _renderedKey = string.Empty;
    private bool _dirty;

    public OverlaySkillsStatsView()
    {
        Dock = DockStyle.Fill;
        BackColor = Surface;
        ForeColor = PrimaryText;
        DoubleBuffered = true;
        Controls.Add(_scroll);
        BuildAugmentMenu();
    }

    public event Action<AugmentSelection>? AugmentUpserted;

    public event Action<string, TrackedAugment>? AugmentRemoved;

    public event Action<string, double>? UltimateHasteChanged;

    public void ApplyPlayer(OverlaySharedSnapshot snapshot, LoadingPlayer? player, double gameTime)
    {
        if (IsDisposed)
        {
            return;
        }

        string nextKey = player?.Key ?? string.Empty;
        if (!string.Equals(nextKey, _playerKey, StringComparison.Ordinal))
        {
            _playerKey = nextKey;
            _hasteOverride = null;
            _rankOverrides.Clear();
            _renderedKey = string.Empty;
        }

        _snapshot = snapshot;
        _player = player;
        _gameTime = gameTime;

        string stateKey = BuildRenderKey();
        if (string.Equals(stateKey, _renderedKey, StringComparison.Ordinal))
        {
            return;
        }

        _dirty = true;
        if (Visible)
        {
            RenderAll();
        }
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && _dirty)
        {
            RenderAll();
        }
    }

    private string BuildRenderKey()
    {
        string ranks = string.Join(",", _rankOverrides.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}={kv.Value}"));
        return $"{_playerKey}|{_snapshot.Revision}|{_hasteOverride}|{_showMoreStats}|{ranks}";
    }

    private void RenderAll()
    {
        _dirty = false;
        _renderedKey = BuildRenderKey();
        using var redraw = new RedrawSuspension(_body);
        _body.SuspendLayout();
        try
        {
            foreach (Control c in _body.Controls)
            {
                c.Dispose();
            }

            _body.Controls.Clear();
            if (_player == null || _player.ChampionId <= 0)
            {
                _body.Controls.Add(CreateHeading("请选择一名英雄查看技能与属性。", MutedText));
                return;
            }

            var sheetJson = BuildStatSheetJson(_player);
            if (sheetJson != null)
            {
                AddHudStatsSection(sheetJson);
            }

            AddAugmentAndHasteSection(_player);
            AddSpellsSection(_player, sheetJson);
        }
        finally
        {
            _body.ResumeLayout();
        }
    }

    private JObject? BuildStatSheetJson(LoadingPlayer player)
    {
        var pages = _snapshot.StatPages;
        if (pages?.Sources.GetValueOrDefault(player.ChampionId) is not { } source)
        {
            return null;
        }

        var sheet =
            _snapshot.LiveState?.Sheets.GetValueOrDefault(player.Key)
            ?? (
                source.BaseStats is { } stats
                    ? ChampionStatSheet.Estimate(stats, source.Facts.Record, 1, ItemStats.None, AugmentEffects.None, 0)
                    : null
            );
        return ChampionStatPage.Build(source, sheet, pages.Texts, pages.Mode);
    }

    private void AddHudStatsSection(JObject sheet)
    {
        int level = (int?)sheet["level"] ?? 1;
        bool estimated = (bool?)sheet["estimated"] ?? true;
        var stats = (sheet["stats"] as JArray)?.OfType<JObject>().ToArray() ?? [];

        var header = new FlowLayoutPanel
        {
            Width = 548,
            Height = 28,
            WrapContents = false,
            BackColor = CardSurface,
            Padding = new Padding(8, 3, 8, 2),
            Margin = new Padding(0, 0, 0, 4),
        };
        header.Controls.Add(CreateChip($"Lv {level}", GoldText, 48));
        var healthRow = stats.FirstOrDefault(r => (string?)r["bar"] == "health");
        if (healthRow != null)
        {
            header.Controls.Add(CreateBarBadge("生命 " + (string?)healthRow["value"], HealthGreen, 130));
        }

        var resRow = stats.FirstOrDefault(r => (string?)r["bar"] is { Length: > 0 } b && b != "health");
        if (resRow != null)
        {
            header.Controls.Add(CreateBarBadge($"{(string?)resRow["name"]} {(string?)resRow["value"]}", ManaBlue, 130));
        }

        if (estimated)
        {
            var est = CreateChip("估算 ⚠", GoldText, 64);
            _tips.SetToolTip(est, (string?)sheet["source"] ?? string.Empty);
            header.Controls.Add(est);
        }

        var moreBtn = CreateSmallButton(_showMoreStats ? "收起数据 ▴" : "更多数据 ▾", 82);
        moreBtn.Click += (_, _) =>
        {
            _showMoreStats = !_showMoreStats;
            RenderAll();
        };
        header.Controls.Add(moreBtn);
        _body.Controls.Add(header);

        AddPrimaryStatsGrid(stats);
        if (_showMoreStats)
        {
            AddExpandedStatsTable(stats, (sheet["extras"] as JArray)?.OfType<JObject>().ToArray() ?? []);
        }
    }

    private void AddPrimaryStatsGrid(JObject[] stats)
    {
        var grid = new TableLayoutPanel
        {
            Width = 548,
            Height = 56,
            ColumnCount = 4,
            RowCount = 2,
            BackColor = CardSurface,
            Padding = new Padding(6, 4, 6, 4),
            Margin = new Padding(0, 0, 0, 6),
        };
        for (int c = 0; c < 4; c++)
        {
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25f));
        }

        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        for (int i = 0; i < PrimaryStatNames.Length; i++)
        {
            string name = PrimaryStatNames[i];
            var row = stats.FirstOrDefault(s => (string?)s["name"] == name);
            string val = (string?)row?["value"] ?? "—";
            string bonus = (string?)row?["bonus"] ?? string.Empty;
            var lbl = new Label
            {
                Dock = DockStyle.Fill,
                ForeColor = val is "0" or "0%" ? MutedText : PrimaryText,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Text = string.IsNullOrEmpty(bonus) ? $"{name} {val}" : $"{name} {val} ({bonus})",
            };
            grid.Controls.Add(lbl, i % 4, i / 4);
        }

        _body.Controls.Add(grid);
    }

    private void AddExpandedStatsTable(JObject[] stats, JObject[] extras)
    {
        var panel = new FlowLayoutPanel
        {
            Width = 548,
            AutoSize = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            BackColor = TileSurface,
            Padding = new Padding(8, 4, 8, 6),
            Margin = new Padding(0, 0, 0, 6),
        };
        foreach (var row in stats)
        {
            string line = $"{row["name"]}：{row["value"]}";
            if (!string.IsNullOrWhiteSpace((string?)row["base"]))
            {
                line += $"（基础 {row["base"]} {row["growth"]}）";
            }

            if (!string.IsNullOrWhiteSpace((string?)row["bonus"]))
            {
                line += $" 额外 {row["bonus"]}";
            }

            panel.Controls.Add(CreateCompactLine(line, PrimaryText));
        }

        foreach (var extra in extras)
        {
            panel.Controls.Add(CreateCompactLine($"{extra["name"]}：{extra["value"]}", MutedText));
        }

        _body.Controls.Add(panel);
    }

    private void AddAugmentAndHasteSection(LoadingPlayer player)
    {
        var bar = new FlowLayoutPanel
        {
            Width = 548,
            AutoSize = true,
            WrapContents = true,
            BackColor = CardSurface,
            Padding = new Padding(8, 4, 8, 4),
            Margin = new Padding(0, 0, 0, 6),
        };

        var addBtn = CreateSmallButton("+ 海克斯", 72);
        addBtn.ForeColor = GoldText;
        addBtn.Click += (_, _) => _augmentMenu.Show(addBtn, new Point(0, addBtn.Height));
        bar.Controls.Add(addBtn);

        var playerStacks = (_snapshot.LiveState?.AugmentStacks ?? [])
            .Where(s => string.Equals(s.Selection.Player, player.Key, StringComparison.Ordinal))
            .ToArray();
        foreach (var stack in playerStacks)
        {
            bar.Controls.Add(CreateAugmentPill(player.Key, stack));
        }

        double ultHaste = _snapshot.LiveState?.UltimateHaste.GetValueOrDefault(player.Key) ?? 0;
        bar.Controls.Add(CreateChip($"大招急速 {ultHaste:0}", AccentText, 86));
        var ultMinus = CreateSmallButton("-10", 34);
        var ultPlus = CreateSmallButton("+10", 34);
        ultMinus.Click += (_, _) => UltimateHasteChanged?.Invoke(player.Key, Math.Max(0, ultHaste - 10));
        ultPlus.Click += (_, _) => UltimateHasteChanged?.Invoke(player.Key, ultHaste + 10);
        bar.Controls.Add(ultMinus);
        bar.Controls.Add(ultPlus);

        _body.Controls.Add(bar);
        AddHasteSimulatorBar(player);
    }

    private Panel CreateAugmentPill(string playerKey, LiveAugmentStack stack)
    {
        var info = AugmentCatalog.Get(stack.Selection.Augment);
        var pill = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            BackColor = TileSurface,
            Padding = new Padding(4, 2, 4, 2),
            Margin = new Padding(0, 0, 6, 2),
        };
        pill.Controls.Add(
            CreateChip(info.Kind == AugmentKind.Fixed ? info.Name : $"{info.Name} {stack.State.Stacks}层", GoldText, 0)
        );
        if (info.Kind != AugmentKind.Fixed)
        {
            var minus = CreateSmallButton("-", 22);
            var plus = CreateSmallButton("+", 22);
            minus.Click += (_, _) =>
                AugmentUpserted?.Invoke(
                    stack.Selection with
                    {
                        Anchor = new AugmentStackAnchor(_gameTime, Math.Max(0, stack.State.Stacks - 1)),
                    }
                );
            plus.Click += (_, _) =>
                AugmentUpserted?.Invoke(
                    stack.Selection with
                    {
                        Anchor = new AugmentStackAnchor(_gameTime, stack.State.Stacks + 1),
                    }
                );
            pill.Controls.Add(minus);
            pill.Controls.Add(plus);
        }

        var remove = CreateSmallButton("×", 22);
        remove.Click += (_, _) => AugmentRemoved?.Invoke(playerKey, stack.Selection.Augment);
        pill.Controls.Add(remove);
        return pill;
    }

    private void AddHasteSimulatorBar(LoadingPlayer player)
    {
        double baseHaste = _snapshot.LiveState?.Haste.GetValueOrDefault(player.Key)?.Value ?? 0;
        double activeHaste = _hasteOverride ?? baseHaste;

        var bar = new FlowLayoutPanel
        {
            Width = 548,
            Height = 30,
            WrapContents = false,
            BackColor = CardSurface,
            Padding = new Padding(8, 3, 8, 3),
            Margin = new Padding(0, 0, 0, 6),
        };
        bar.Controls.Add(
            CreateChip($"技能急速推演：{activeHaste:0}" + (_hasteOverride.HasValue ? "（假设）" : ""), AccentText, 160)
        );
        foreach (int delta in new[] { -10, -1, 1, 10 })
        {
            int d = delta;
            var btn = CreateSmallButton(d > 0 ? $"+{d}" : d.ToString(CultureInfo.InvariantCulture), 38);
            btn.Click += (_, _) =>
            {
                _hasteOverride = Math.Max(0, (_hasteOverride ?? baseHaste) + d);
                RenderAll();
            };
            bar.Controls.Add(btn);
        }

        var reset = CreateSmallButton("恢复默认", 72);
        reset.Click += (_, _) =>
        {
            _hasteOverride = null;
            _rankOverrides.Clear();
            RenderAll();
        };
        bar.Controls.Add(reset);
        _body.Controls.Add(bar);
    }

    private void AddSpellsSection(LoadingPlayer player, JObject? sheetJson)
    {
        var spells = (sheetJson?["spells"] as JArray)?.OfType<JObject>().ToArray() ?? [];
        var cooldowns = _snapshot.Cooldowns.GetValueOrDefault(player.ChampionId) ?? [];
        if (spells.Length == 0 && cooldowns.Length == 0)
        {
            _body.Controls.Add(CreateHeading("正在读取该英雄的游戏技能与冷却数据…", MutedText));
            return;
        }

        var hasteInfo = _snapshot.LiveState?.Haste.GetValueOrDefault(player.Key);
        double haste = _hasteOverride ?? hasteInfo?.Value ?? 0;
        bool estimatedHaste = !_hasteOverride.HasValue && (hasteInfo?.Estimated ?? true);
        var options = _snapshot.LiveState?.Effects.GetValueOrDefault(player.Key)?.Cooldown;

        foreach (var spellObj in spells)
        {
            string key = (string?)spellObj["key"] ?? string.Empty;
            var cd = cooldowns.FirstOrDefault(c => string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));
            _body.Controls.Add(CreateSpellCard(player, spellObj, cd, haste, estimatedHaste, options));
        }
    }

    private Panel CreateSpellCard(
        LoadingPlayer player,
        JObject spellObj,
        SpellCooldown? cooldown,
        double haste,
        bool estimatedHaste,
        CooldownOptions? options
    )
    {
        string key = (string?)spellObj["key"] ?? string.Empty;
        string name = (string?)spellObj["name"] ?? key;
        int maxRanks = Math.Max(1, (int?)spellObj["ranks"] ?? 1);
        int defaultRank = ResolveDefaultRank(player, key, maxRanks);
        int rank = _rankOverrides.TryGetValue(key, out int overridden)
            ? Math.Clamp(overridden, 1, maxRanks)
            : defaultRank;

        string cdText = OverlaySpellCooldownCalculator.FormatCooldown(cooldown, rank, haste, estimatedHaste, options);
        string costText =
            spellObj["costs"] is JArray costs && costs.Count > 0
                ? $"消耗 {costs[Math.Clamp(rank - 1, 0, costs.Count - 1)]}"
                : string.Empty;
        string tooltipText = OverlaySpellCooldownCalculator.RenderTooltipSegments(spellObj["segments"] as JArray, rank);

        var card = new Panel
        {
            Width = 548,
            AutoSize = true,
            MinimumSize = new Size(548, 54),
            BackColor = CardSurface,
            Padding = new Padding(8, 5, 8, 6),
            Margin = new Padding(0, 0, 0, 5),
        };
        var header = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 24,
            WrapContents = false,
            BackColor = Color.Transparent,
        };
        header.Controls.Add(CreateChip($"[{key}] {name}", GoldText, 0));
        if (!string.IsNullOrEmpty(cdText))
        {
            header.Controls.Add(CreateChip($"冷却 {cdText}", AccentText, 0));
        }

        if (!string.IsNullOrEmpty(costText))
        {
            header.Controls.Add(CreateChip(costText, MutedText, 0));
        }

        if (maxRanks > 1)
        {
            header.Controls.Add(CreateChip($"Lv {rank}/{maxRanks}", PrimaryText, 0));
            var minus = CreateSmallButton("-", 22);
            var plus = CreateSmallButton("+", 22);
            minus.Click += (_, _) =>
            {
                _rankOverrides[key] = Math.Max(1, rank - 1);
                RenderAll();
            };
            plus.Click += (_, _) =>
            {
                _rankOverrides[key] = Math.Min(maxRanks, rank + 1);
                RenderAll();
            };
            header.Controls.Add(minus);
            header.Controls.Add(plus);
        }

        var desc = new Label
        {
            Dock = DockStyle.Top,
            MaximumSize = new Size(530, 0),
            AutoSize = true,
            ForeColor = PrimaryText,
            Padding = new Padding(0, 3, 0, 0),
            Text = string.IsNullOrEmpty(tooltipText) ? "技能说明加载中…" : tooltipText,
        };

        card.Controls.Add(desc);
        card.Controls.Add(header);
        return card;
    }

    private int ResolveDefaultRank(LoadingPlayer player, string key, int maxRanks)
    {
        if (player.Self && _snapshot.LiveState?.AbilityRanks.TryGetValue(key, out int selfRank) == true && selfRank > 0)
        {
            return Math.Clamp(selfRank, 1, maxRanks);
        }

        int level = _snapshot.LiveState?.Insight.Players.GetValueOrDefault(player.Key)?.Level ?? 1;
        if (string.Equals(key, "R", StringComparison.OrdinalIgnoreCase))
        {
            return level >= 16 ? Math.Min(3, maxRanks) : (level >= 11 ? Math.Min(2, maxRanks) : 1);
        }

        return Math.Clamp((level + 1) / 2, 1, maxRanks);
    }

    private void BuildAugmentMenu()
    {
        foreach (var info in AugmentCatalog.All)
        {
            var augment = info.Augment;
            var item = new ToolStripMenuItem(info.Name);
            item.Click += (_, _) =>
            {
                if (_player == null)
                {
                    return;
                }

                AugmentUpserted?.Invoke(
                    new AugmentSelection(_player.Key, augment, new AugmentStackAnchor(_gameTime, 0))
                );
            };
            _augmentMenu.Items.Add(item);
        }
    }

    private static Label CreateHeading(string text, Color color) =>
        new()
        {
            Width = 548,
            Height = 22,
            Text = text,
            ForeColor = color,
            Margin = new Padding(0, 4, 0, 2),
        };

    private static Label CreateCompactLine(string text, Color color) =>
        new()
        {
            Width = 530,
            Height = 18,
            Text = text,
            ForeColor = color,
            AutoEllipsis = true,
        };

    private static Label CreateChip(string text, Color color, int width) =>
        new()
        {
            AutoSize = width <= 0,
            Width = width,
            Height = 22,
            Text = text,
            ForeColor = color,
            TextAlign = ContentAlignment.MiddleLeft,
            Margin = new Padding(0, 0, 8, 0),
        };

    private static Label CreateBarBadge(string text, Color back, int width) =>
        new()
        {
            Width = width,
            Height = 20,
            Text = text,
            ForeColor = Color.White,
            BackColor = back,
            TextAlign = ContentAlignment.MiddleCenter,
            Margin = new Padding(0, 1, 6, 0),
        };

    private static Button CreateSmallButton(string text, int width)
    {
        var btn = new Button
        {
            Width = width,
            Height = 22,
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = TileSurface,
            ForeColor = PrimaryText,
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 4, 0),
            TabStop = false,
        };
        btn.FlatAppearance.BorderColor = BorderColor;
        btn.FlatAppearance.BorderSize = 1;
        return btn;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _augmentMenu.Dispose();
            _tips.Dispose();
        }

        base.Dispose(disposing);
    }
}
