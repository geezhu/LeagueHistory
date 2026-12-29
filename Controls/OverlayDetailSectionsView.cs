using System.Globalization;
using System.Text.RegularExpressions;
using League.Services;
using League.UIHelpers;
using Newtonsoft.Json.Linq;

namespace League.Controls;

/// <summary>
/// Dark-themed scrollable renderer for <c>OverlayChampionDetailService</c> sections.
/// Uses <see cref="DarkScrollContainer"/> (no white native scrollbar), 3-column equipment grids,
/// and 2-column tier-colored augment cards with filter pills and pinyin search.
/// </summary>
public sealed class OverlayDetailSectionsView : UserControl
{
    private static readonly Color Surface = Color.FromArgb(8, 29, 40);
    private static readonly Color CardSurface = Color.FromArgb(14, 42, 54);
    private static readonly Color TileSurface = Color.FromArgb(17, 48, 62);
    private static readonly Color PillIdle = Color.FromArgb(16, 46, 58);
    private static readonly Color PillActive = Color.FromArgb(26, 76, 94);
    private static readonly Color PrimaryText = Color.FromArgb(236, 244, 248);
    private static readonly Color MutedText = Color.FromArgb(146, 174, 186);
    private static readonly Color GoldText = Color.FromArgb(245, 214, 122);
    private static readonly Color PrismaticColor = Color.FromArgb(204, 136, 255);
    private static readonly Color SilverColor = Color.FromArgb(182, 206, 218);
    private static readonly Color AccentText = Color.FromArgb(104, 232, 238);
    private static readonly Color HighWinColor = Color.FromArgb(116, 232, 168);
    private static readonly Color LowWinColor = Color.FromArgb(238, 134, 122);

    private static readonly Regex PercentPattern = new(@"(\d+(?:\.\d+)?)%", RegexOptions.Compiled);

    private readonly Dictionary<string, Image> _iconCache = new(StringComparer.Ordinal);
    private readonly ToolTip _tips = new() { ShowAlways = true };
    private readonly Font _titleFont = new("Microsoft YaHei UI", 9f, FontStyle.Bold);
    private readonly Font _headingFont = new("Microsoft YaHei UI", 9f, FontStyle.Bold);
    private readonly Font _smallFont = new("Microsoft YaHei UI", 7.8f);
    private readonly Font _statBoldFont = new("Microsoft YaHei UI", 8f, FontStyle.Bold);
    private readonly Panel _searchBar = new()
    {
        Dock = DockStyle.Top,
        Height = 34,
        BackColor = Color.FromArgb(11, 35, 46),
        Padding = new Padding(8, 5, 8, 4),
        Visible = false,
    };
    private readonly FlowLayoutPanel _tierPills = new()
    {
        Dock = DockStyle.Left,
        Width = 212,
        WrapContents = false,
        BackColor = Color.Transparent,
        Padding = new Padding(0, 1, 4, 0),
    };
    private readonly Button[] _tierButtons = new Button[4];
    private readonly TextBox _searchBox = new()
    {
        Dock = DockStyle.Fill,
        BackColor = Color.FromArgb(16, 46, 60),
        ForeColor = PrimaryText,
        BorderStyle = BorderStyle.FixedSingle,
        PlaceholderText = "搜海克斯名称 / 拼音首字母 (如 tkyq)…",
    };
    private readonly Button _clearSearchBtn = new()
    {
        Dock = DockStyle.Right,
        Width = 42,
        Text = "清除",
        FlatStyle = FlatStyle.Flat,
        BackColor = PillIdle,
        ForeColor = MutedText,
        Cursor = Cursors.Hand,
        TabStop = false,
    };
    private readonly DarkScrollContainer _scroll = new() { Dock = DockStyle.Fill, BackColor = Surface };

    private List<JObject> _sections = new();
    private string _emptyMessage = "暂无数据。";
    private string _renderedKey = string.Empty;
    private string _pendingKey = string.Empty;
    private string _tierFilter = string.Empty;
    private bool _dirty;
    private bool _augmentMode;

    public OverlayDetailSectionsView(bool enableSearch = false)
    {
        _augmentMode = enableSearch;
        Dock = DockStyle.Fill;
        BackColor = Surface;
        ForeColor = PrimaryText;
        DoubleBuffered = true;

        _clearSearchBtn.FlatAppearance.BorderSize = 0;
        _clearSearchBtn.Click += (_, _) =>
        {
            _searchBox.Text = string.Empty;
            SearchFocusChanged?.Invoke(false);
        };

        _searchBox.MouseDown += (_, _) => SearchFocusChanged?.Invoke(true);
        _searchBox.Enter += (_, _) => SearchFocusChanged?.Invoke(true);
        _searchBox.Leave += (_, _) => SearchFocusChanged?.Invoke(false);
        _searchBox.KeyDown += (_, e) =>
        {
            if (e.KeyCode is Keys.Escape or Keys.Enter)
            {
                e.SuppressKeyPress = true;
                SearchFocusChanged?.Invoke(false);
            }
        };
        _searchBox.TextChanged += (_, _) =>
        {
            _renderedKey = string.Empty;
            RenderSectionsIfVisible();
        };

        BuildTierPills();
        _searchBar.Visible = _augmentMode;
        _searchBar.Controls.Add(_searchBox);
        _searchBar.Controls.Add(_clearSearchBtn);
        _searchBar.Controls.Add(_tierPills);

        Controls.Add(_scroll);
        Controls.Add(_searchBar);
    }

    public event Action<bool>? SearchFocusChanged;

    public string SearchQuery
    {
        get => _searchBox.Text;
        set => _searchBox.Text = value ?? string.Empty;
    }

    public void SetSections(IEnumerable<JObject> sections, string emptyMessage, string? contentKey = null)
    {
        if (IsDisposed)
        {
            return;
        }

        string nextKey = contentKey != null ? $"{contentKey}|{_tierFilter}|{_searchBox.Text}" : string.Empty;
        if (!string.IsNullOrEmpty(nextKey) && string.Equals(nextKey, _renderedKey, StringComparison.Ordinal))
        {
            return;
        }

        _sections = sections.ToList();
        _emptyMessage = emptyMessage;
        _pendingKey = nextKey;
        _dirty = true;
        RenderSectionsIfVisible();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible && _dirty)
        {
            RenderSectionsIfVisible();
        }
    }

    private void BuildTierPills()
    {
        (string Label, string Filter, Color Color)[] pills =
        [
            ("全部", string.Empty, AccentText),
            ("棱彩", "棱彩", PrismaticColor),
            ("黄金", "黄金", GoldText),
            ("白银", "白银", SilverColor),
        ];
        for (int i = 0; i < pills.Length; i++)
        {
            int idx = i;
            string filter = pills[i].Filter;
            Color tint = pills[i].Color;
            var btn = new Button
            {
                Width = 48,
                Height = 22,
                Text = pills[i].Label,
                FlatStyle = FlatStyle.Flat,
                BackColor = i == 0 ? PillActive : PillIdle,
                ForeColor = i == 0 ? tint : MutedText,
                Font = _smallFont,
                Cursor = Cursors.Hand,
                Margin = new Padding(0, 0, 3, 0),
                TabStop = false,
            };
            btn.FlatAppearance.BorderSize = 0;
            btn.Click += (_, _) => SelectTierFilter(idx, filter);
            _tierButtons[i] = btn;
            _tierPills.Controls.Add(btn);
        }
    }

    private void SelectTierFilter(int activeIndex, string filter)
    {
        _tierFilter = filter;
        Color[] tints = [AccentText, PrismaticColor, GoldText, SilverColor];
        for (int i = 0; i < _tierButtons.Length; i++)
        {
            bool active = i == activeIndex;
            _tierButtons[i].BackColor = active ? PillActive : PillIdle;
            _tierButtons[i].ForeColor = active ? tints[i] : MutedText;
        }

        _renderedKey = string.Empty;
        _scroll.ResetScroll();
        RenderSectionsIfVisible();
    }

    private void RenderSectionsIfVisible()
    {
        if (!Visible)
        {
            _dirty = true;
            return;
        }

        _dirty = false;
        _renderedKey = _pendingKey;
        RenderSections(_emptyMessage);
    }

    private void RenderSections(string emptyMessage = "暂无数据。")
    {
        var content = _scroll.Content;
        using var redraw = new RedrawSuspension(_scroll);
        content.SuspendLayout();
        try
        {
            foreach (Control c in content.Controls)
            {
                c.Dispose();
            }

            content.Controls.Clear();
            if (_sections.Count == 0)
            {
                content.Controls.Add(CreateHeading(emptyMessage, MutedText));
                return;
            }

            if (_augmentMode)
            {
                RenderAugmentSections(content);
                return;
            }

            foreach (var section in _sections)
            {
                RenderSingleSection(content, section);
            }
        }
        finally
        {
            content.ResumeLayout();
        }
    }

    private void RenderAugmentSections(FlowLayoutPanel content)
    {
        IEnumerable<JObject> filtered = string.IsNullOrEmpty(_tierFilter)
            ? _sections
            : _sections.Where(s =>
                ((string?)s["title"] ?? string.Empty).Contains(_tierFilter, StringComparison.Ordinal)
            );

        if (!string.IsNullOrWhiteSpace(_searchBox.Text))
        {
            var matches = OverlayAugmentFilter.Filter(filtered, _searchBox.Text);
            if (matches.Count == 0)
            {
                content.Controls.Add(CreateHeading($"未找到匹配「{_searchBox.Text.Trim()}」的海克斯。", MutedText));
                return;
            }

            content.Controls.Add(CreateHeading($"匹配结果 · {matches.Count} 项", GoldText));
            var grid = CreateAugmentGrid();
            foreach (var match in matches)
            {
                grid.Controls.Add(CreateAugmentCard(match.Row, match.TierTitle));
            }

            content.Controls.Add(grid);
            return;
        }

        foreach (var section in filtered)
        {
            string title = (string?)section["title"] ?? string.Empty;
            var rows = (section["rows"] as JArray)?.OfType<JObject>().ToArray() ?? [];
            if (rows.Length == 0)
            {
                continue;
            }

            content.Controls.Add(CreateHeading(title, TierColor(title)));
            var grid = CreateAugmentGrid();
            foreach (var row in rows)
            {
                grid.Controls.Add(CreateAugmentCard(row, title));
            }

            content.Controls.Add(grid);
        }
    }

    private void RenderSingleSection(FlowLayoutPanel content, JObject section)
    {
        string title = (string?)section["title"] ?? string.Empty;
        string note = (string?)section["note"] ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(title))
        {
            content.Controls.Add(CreateHeading(title, AccentText));
        }

        if (!string.IsNullOrWhiteSpace(note))
        {
            content.Controls.Add(CreateSubNote(note));
        }

        var rows = section["rows"] as JArray;
        if (rows == null || rows.Count == 0)
        {
            return;
        }

        if (string.Equals((string?)section["layout"], "equipment", StringComparison.OrdinalIgnoreCase))
        {
            var grid = new FlowLayoutPanel
            {
                Width = 560,
                AutoSize = true,
                WrapContents = true,
                BackColor = Color.Transparent,
                Margin = new Padding(0, 2, 0, 6),
            };
            foreach (var row in rows.OfType<JObject>())
            {
                grid.Controls.Add(CreateEquipmentTile(row));
            }

            content.Controls.Add(grid);
            return;
        }

        foreach (var row in rows.OfType<JObject>())
        {
            content.Controls.Add(CreateStandardRow(row));
        }
    }

    private static FlowLayoutPanel CreateAugmentGrid() =>
        new()
        {
            Width = 560,
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 2, 0, 6),
        };

    private Panel CreateAugmentCard(JObject row, string tierTitle)
    {
        var iconObj = row["icons"]?.First as JObject;
        string name = (string?)row["title"] ?? string.Empty;
        if (string.IsNullOrWhiteSpace(name))
        {
            name = (string?)iconObj?["name"] ?? string.Empty;
        }

        string stats = (string?)row["stats"] ?? string.Empty;
        string desc = (string?)row["description"] ?? (string?)iconObj?["description"] ?? string.Empty;
        var (winText, restText, winColor) = SplitWinRate(stats);

        var card = new Panel
        {
            Width = 272,
            Height = 46,
            BackColor = TileSurface,
            Margin = new Padding(0, 0, 6, 5),
            Padding = new Padding(0, 4, 6, 4),
        };
        var stripe = new Panel
        {
            Dock = DockStyle.Left,
            Width = 3,
            BackColor = TierColor(tierTitle),
        };
        var pic = new PictureBox
        {
            Dock = DockStyle.Left,
            Width = 34,
            SizeMode = PictureBoxSizeMode.Zoom,
            Margin = new Padding(4, 2, 2, 2),
            Image = DecodeIcon((string?)iconObj?["image"]),
        };
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(5, 0, 0, 0) };
        var topRow = new Panel { Dock = DockStyle.Top, Height = 19 };
        var winBadge = new Label
        {
            Dock = DockStyle.Right,
            Width = 54,
            Text = winText,
            Font = _statBoldFont,
            ForeColor = winColor,
            TextAlign = ContentAlignment.MiddleRight,
        };
        var nameLbl = new Label
        {
            Dock = DockStyle.Fill,
            Text = name,
            Font = _titleFont,
            ForeColor = PrimaryText,
            AutoEllipsis = true,
            TextAlign = ContentAlignment.MiddleLeft,
        };
        topRow.Controls.Add(nameLbl);
        topRow.Controls.Add(winBadge);

        var subLbl = new Label
        {
            Dock = DockStyle.Fill,
            Text = string.IsNullOrEmpty(restText) ? tierTitle : restText,
            Font = _smallFont,
            ForeColor = MutedText,
            AutoEllipsis = true,
        };
        body.Controls.Add(subLbl);
        body.Controls.Add(topRow);

        card.Controls.Add(body);
        card.Controls.Add(pic);
        card.Controls.Add(stripe);

        ApplyTip(BuildTooltip(name, desc, stats), card, pic, nameLbl, subLbl, winBadge);
        return card;
    }

    private void ApplyTip(string tip, params Control[] targets)
    {
        if (string.IsNullOrEmpty(tip))
        {
            return;
        }

        foreach (var target in targets)
        {
            _tips.SetToolTip(target, tip);
        }
    }

    private Panel CreateEquipmentTile(JObject row)
    {
        var iconObj = row["icons"]?.First as JObject;
        string name = (string?)iconObj?["name"] ?? (string?)row["title"] ?? string.Empty;
        string win = (string?)row["winRateText"] ?? string.Empty;
        string pick = (string?)row["pickRateText"] ?? string.Empty;
        var (_, _, winColor) = SplitWinRate(win);
        string tip = BuildTooltip(name, (string?)iconObj?["description"], (string?)row["stats"]);

        var tile = new Panel
        {
            Width = 178,
            Height = 52,
            BackColor = TileSurface,
            Margin = new Padding(0, 0, 6, 6),
            Padding = new Padding(6, 5, 5, 5),
        };
        var pic = new PictureBox
        {
            Dock = DockStyle.Left,
            Width = 34,
            SizeMode = PictureBoxSizeMode.Zoom,
            Image = DecodeIcon((string?)iconObj?["image"]),
        };
        var labels = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 0, 0, 0) };
        var nameLbl = new Label
        {
            Dock = DockStyle.Top,
            Height = 17,
            Text = name,
            Font = _titleFont,
            ForeColor = PrimaryText,
            AutoEllipsis = true,
        };
        var winLbl = new Label
        {
            Dock = DockStyle.Top,
            Height = 14,
            Text = string.IsNullOrEmpty(win) ? (string?)row["stats"] ?? string.Empty : win,
            ForeColor = winColor,
            Font = _statBoldFont,
            AutoEllipsis = true,
        };
        var pickLbl = new Label
        {
            Dock = DockStyle.Fill,
            Text = pick,
            ForeColor = MutedText,
            Font = _smallFont,
            AutoEllipsis = true,
        };
        labels.Controls.Add(pickLbl);
        labels.Controls.Add(winLbl);
        labels.Controls.Add(nameLbl);
        tile.Controls.Add(labels);
        tile.Controls.Add(pic);
        if (!string.IsNullOrEmpty(tip))
        {
            _tips.SetToolTip(tile, tip);
            _tips.SetToolTip(pic, tip);
            _tips.SetToolTip(nameLbl, tip);
            _tips.SetToolTip(winLbl, tip);
        }

        return tile;
    }

    private Panel CreateStandardRow(JObject row)
    {
        string title = (string?)row["title"] ?? string.Empty;
        string stats = (string?)row["stats"] ?? string.Empty;
        string desc = (string?)row["description"] ?? string.Empty;
        var icons = (row["icons"] as JArray)?.OfType<JObject>().ToArray() ?? [];

        if (string.IsNullOrWhiteSpace(title) && icons.Length == 1)
        {
            title = (string?)icons[0]["name"] ?? string.Empty;
        }

        int height = string.IsNullOrWhiteSpace(desc) ? 44 : 60;
        var card = new Panel
        {
            Width = 556,
            Height = height,
            BackColor = CardSurface,
            Margin = new Padding(0, 2, 0, 4),
            Padding = new Padding(8, 5, 8, 5),
        };

        if (icons.Length > 0)
        {
            card.Controls.Add(CreateIconStrip(icons));
        }

        var textHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(6, 0, 0, 0) };
        var topLine = new Label
        {
            Dock = DockStyle.Top,
            Height = 20,
            Font = _titleFont,
            ForeColor = PrimaryText,
            AutoEllipsis = true,
            Text = string.IsNullOrWhiteSpace(stats) ? title : $"{title}   {stats}",
        };
        textHost.Controls.Add(topLine);
        if (!string.IsNullOrWhiteSpace(desc))
        {
            var descLine = new Label
            {
                Dock = DockStyle.Fill,
                Font = _smallFont,
                ForeColor = MutedText,
                AutoEllipsis = true,
                Text = desc,
            };
            textHost.Controls.Add(descLine);
            descLine.BringToFront();
            _tips.SetToolTip(descLine, desc);
        }

        card.Controls.Add(textHost);
        textHost.BringToFront();
        return card;
    }

    private FlowLayoutPanel CreateIconStrip(JObject[] icons)
    {
        var iconStrip = new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            Width = Math.Min(icons.Length, 6) * 32 + 4,
            WrapContents = false,
            BackColor = Color.Transparent,
            Padding = new Padding(0, 3, 4, 0),
        };
        foreach (var icon in icons.Take(6))
        {
            var pic = new PictureBox
            {
                Width = 28,
                Height = 28,
                SizeMode = PictureBoxSizeMode.Zoom,
                Image = DecodeIcon((string?)icon["image"]),
                Margin = new Padding(0, 0, 3, 0),
            };
            string iconTip = BuildTooltip((string?)icon["name"], (string?)icon["description"], null);
            if (!string.IsNullOrEmpty(iconTip))
            {
                _tips.SetToolTip(pic, iconTip);
            }

            iconStrip.Controls.Add(pic);
        }

        return iconStrip;
    }

    private static (string WinText, string RestText, Color WinColor) SplitWinRate(string stats)
    {
        var match = PercentPattern.Match(stats);
        if (!match.Success)
        {
            return (string.Empty, stats, GoldText);
        }

        string winText = match.Value;
        double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double pct);
        Color color =
            pct >= 53.0 ? HighWinColor
            : pct >= 50.0 ? GoldText
            : pct >= 47.0 ? AccentText
            : LowWinColor;

        string[] parts = stats.Split('·', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        string rest = parts.Length > 1 ? string.Join(" · ", parts.Skip(1)) : string.Empty;
        return (winText, rest, color);
    }

    private static Color TierColor(string title) =>
        title.Contains("棱彩", StringComparison.Ordinal) ? PrismaticColor
        : title.Contains("黄金", StringComparison.Ordinal) ? GoldText
        : title.Contains("白银", StringComparison.Ordinal) ? SilverColor
        : AccentText;

    private Image? DecodeIcon(string? base64)
    {
        if (string.IsNullOrWhiteSpace(base64))
        {
            return null;
        }

        if (_iconCache.TryGetValue(base64, out var cached))
        {
            return cached;
        }

        try
        {
            byte[] bytes = Convert.FromBase64String(base64);
            using var ms = new MemoryStream(bytes);
            using var tmp = Image.FromStream(ms);
            var copy = new Bitmap(tmp);
            _iconCache[base64] = copy;
            return copy;
        }
        catch
        {
            return null;
        }
    }

    private static string BuildTooltip(string? name, string? description, string? stats)
    {
        var parts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(name))
        {
            parts.Add(name);
        }

        if (!string.IsNullOrWhiteSpace(stats))
        {
            parts.Add(stats);
        }

        if (!string.IsNullOrWhiteSpace(description))
        {
            parts.Add(description);
        }

        return string.Join("\n", parts);
    }

    private Label CreateHeading(string text, Color color) =>
        new()
        {
            Width = 556,
            Height = 22,
            Text = text,
            Font = _headingFont,
            ForeColor = color,
            Margin = new Padding(0, 6, 0, 2),
            AutoEllipsis = true,
        };

    private Label CreateSubNote(string text) =>
        new()
        {
            Width = 556,
            Height = 18,
            Text = text,
            ForeColor = MutedText,
            Font = _smallFont,
            Margin = new Padding(0, 0, 0, 4),
            AutoEllipsis = true,
        };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
            _titleFont.Dispose();
            _headingFont.Dispose();
            _smallFont.Dispose();
            _statBoldFont.Dispose();
            foreach (var image in _iconCache.Values)
            {
                image.Dispose();
            }

            _iconCache.Clear();
        }

        base.Dispose(disposing);
    }
}
