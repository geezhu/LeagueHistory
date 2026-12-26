using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Controls;

/// <summary>
/// Scrollable renderer for <c>OverlayChampionDetailService</c> sections (live, builds, augments, record),
/// supporting equipment grids, base64 icon caching, hover tooltips, and optional augment pinyin search.
/// </summary>
public sealed class OverlayDetailSectionsView : UserControl
{
    private static readonly Color Surface = Color.FromArgb(8, 29, 40);
    private static readonly Color CardSurface = Color.FromArgb(14, 42, 54);
    private static readonly Color TileSurface = Color.FromArgb(18, 48, 62);
    private static readonly Color BorderColor = Color.FromArgb(52, 98, 114);
    private static readonly Color PrimaryText = Color.FromArgb(232, 240, 244);
    private static readonly Color MutedText = Color.FromArgb(156, 182, 192);
    private static readonly Color GoldText = Color.FromArgb(245, 214, 122);
    private static readonly Color AccentText = Color.FromArgb(104, 232, 238);

    private readonly Dictionary<string, Image> _iconCache = new(StringComparer.Ordinal);
    private readonly ToolTip _tips = new() { ShowAlways = true };
    private readonly Panel _searchBar = new()
    {
        Dock = DockStyle.Top,
        Height = 32,
        BackColor = Color.FromArgb(12, 36, 48),
        Padding = new Padding(8, 4, 8, 4),
        Visible = false,
    };
    private readonly TextBox _searchBox = new()
    {
        Dock = DockStyle.Fill,
        BackColor = Surface,
        ForeColor = PrimaryText,
        BorderStyle = BorderStyle.FixedSingle,
        PlaceholderText = "搜索海克斯名称、效果或拼音首字母（如 tkyq）…",
    };
    private readonly Button _clearSearchBtn = new()
    {
        Dock = DockStyle.Right,
        Width = 46,
        Text = "清除",
        FlatStyle = FlatStyle.Flat,
        BackColor = CardSurface,
        ForeColor = MutedText,
        Cursor = Cursors.Hand,
        TabStop = false,
    };
    private readonly FlowLayoutPanel _content = new()
    {
        Dock = DockStyle.Fill,
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        AutoScroll = true,
        BackColor = Surface,
        Padding = new Padding(8, 6, 8, 8),
    };

    private List<JObject> _sections = new();
    private bool _searchEnabled;

    public OverlayDetailSectionsView(bool enableSearch = false)
    {
        _searchEnabled = enableSearch;
        Dock = DockStyle.Fill;
        BackColor = Surface;
        ForeColor = PrimaryText;
        DoubleBuffered = true;

        _clearSearchBtn.FlatAppearance.BorderColor = BorderColor;
        _clearSearchBtn.FlatAppearance.BorderSize = 1;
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
        _searchBox.TextChanged += (_, _) => RenderSections();

        _searchBar.Visible = _searchEnabled;
        _searchBar.Controls.Add(_searchBox);
        _searchBar.Controls.Add(_clearSearchBtn);

        Controls.Add(_content);
        Controls.Add(_searchBar);
    }

    public event Action<bool>? SearchFocusChanged;

    public string SearchQuery
    {
        get => _searchBox.Text;
        set => _searchBox.Text = value ?? string.Empty;
    }

    public void SetSections(IEnumerable<JObject> sections, string emptyMessage)
    {
        if (IsDisposed)
        {
            return;
        }

        _sections = sections.ToList();
        RenderSections(emptyMessage);
    }

    private void RenderSections(string emptyMessage = "暂无数据。")
    {
        _content.SuspendLayout();
        try
        {
            foreach (Control c in _content.Controls)
            {
                c.Dispose();
            }

            _content.Controls.Clear();
            if (_sections.Count == 0)
            {
                _content.Controls.Add(CreateHeading(emptyMessage, MutedText));
                return;
            }

            if (_searchEnabled && !string.IsNullOrWhiteSpace(_searchBox.Text))
            {
                RenderFilteredAugments();
                return;
            }

            foreach (var section in _sections)
            {
                RenderSingleSection(section);
            }
        }
        finally
        {
            _content.ResumeLayout();
        }
    }

    private void RenderFilteredAugments()
    {
        var matches = OverlayAugmentFilter.Filter(_sections, _searchBox.Text);
        if (matches.Count == 0)
        {
            _content.Controls.Add(CreateHeading($"未找到匹配「{_searchBox.Text.Trim()}」的海克斯。", MutedText));
            return;
        }

        _content.Controls.Add(CreateHeading($"匹配结果（{matches.Count} 项）", GoldText));
        foreach (var match in matches)
        {
            _content.Controls.Add(CreateStandardRow(match.Row, match.TierTitle));
        }
    }

    private void RenderSingleSection(JObject section)
    {
        string title = (string?)section["title"] ?? string.Empty;
        string note = (string?)section["note"] ?? string.Empty;
        if (!string.IsNullOrWhiteSpace(title))
        {
            _content.Controls.Add(CreateHeading(title, AccentText));
        }

        if (!string.IsNullOrWhiteSpace(note))
        {
            _content.Controls.Add(CreateSubNote(note));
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
                Width = 776,
                AutoSize = true,
                WrapContents = true,
                BackColor = Surface,
                Margin = new Padding(0, 2, 0, 6),
            };
            foreach (var row in rows.OfType<JObject>())
            {
                grid.Controls.Add(CreateEquipmentTile(row));
            }

            _content.Controls.Add(grid);
            return;
        }

        foreach (var row in rows.OfType<JObject>())
        {
            _content.Controls.Add(CreateStandardRow(row, null));
        }
    }

    private Panel CreateEquipmentTile(JObject row)
    {
        var iconObj = row["icons"]?.First as JObject;
        string name = (string?)iconObj?["name"] ?? (string?)row["title"] ?? string.Empty;
        string win = (string?)row["winRateText"] ?? string.Empty;
        string pick = (string?)row["pickRateText"] ?? string.Empty;
        string tip = BuildTooltip(name, (string?)iconObj?["description"], (string?)row["stats"]);

        var tile = new Panel
        {
            Width = 148,
            Height = 52,
            BackColor = TileSurface,
            Margin = new Padding(0, 0, 6, 6),
            Padding = new Padding(5, 4, 4, 4),
        };
        var pic = new PictureBox
        {
            Dock = DockStyle.Left,
            Width = 34,
            SizeMode = PictureBoxSizeMode.Zoom,
            Image = DecodeIcon((string?)iconObj?["image"]),
        };
        var labels = new Panel { Dock = DockStyle.Fill, Padding = new Padding(5, 0, 0, 0) };
        var nameLbl = new Label
        {
            Dock = DockStyle.Top,
            Height = 16,
            Text = name,
            ForeColor = PrimaryText,
            AutoEllipsis = true,
        };
        var statLbl = new Label
        {
            Dock = DockStyle.Fill,
            Text = string.IsNullOrEmpty(win) ? (string?)row["stats"] ?? string.Empty : $"{win}\n{pick}",
            ForeColor = GoldText,
            Font = new Font("Microsoft YaHei UI", 7.5f),
            AutoEllipsis = true,
        };
        labels.Controls.Add(statLbl);
        labels.Controls.Add(nameLbl);
        tile.Controls.Add(labels);
        tile.Controls.Add(pic);
        if (!string.IsNullOrEmpty(tip))
        {
            _tips.SetToolTip(tile, tip);
            _tips.SetToolTip(pic, tip);
            _tips.SetToolTip(nameLbl, tip);
            _tips.SetToolTip(statLbl, tip);
        }

        return tile;
    }

    private Panel CreateStandardRow(JObject row, string? tierTag)
    {
        string title = (string?)row["title"] ?? string.Empty;
        string stats = (string?)row["stats"] ?? string.Empty;
        string desc = (string?)row["description"] ?? string.Empty;
        var icons = (row["icons"] as JArray)?.OfType<JObject>().ToArray() ?? [];

        if (string.IsNullOrWhiteSpace(title) && icons.Length == 1)
        {
            title = (string?)icons[0]["name"] ?? string.Empty;
        }

        string headingText = string.IsNullOrEmpty(tierTag) ? title : $"[{tierTag}] {title}";
        int height = string.IsNullOrWhiteSpace(desc) ? 44 : 62;
        var card = new Panel
        {
            Width = 776,
            Height = height,
            BackColor = CardSurface,
            Margin = new Padding(0, 2, 0, 3),
            Padding = new Padding(8, 4, 8, 4),
        };

        if (icons.Length > 0)
        {
            card.Controls.Add(CreateIconStrip(icons));
        }

        var textHost = new Panel { Dock = DockStyle.Fill, Padding = new Padding(4, 0, 0, 0) };
        var topLine = new Label
        {
            Dock = DockStyle.Top,
            Height = 20,
            ForeColor = PrimaryText,
            AutoEllipsis = true,
            Text = string.IsNullOrWhiteSpace(stats) ? headingText : $"{headingText}   {stats}",
        };
        textHost.Controls.Add(topLine);
        if (!string.IsNullOrWhiteSpace(desc))
        {
            var descLine = new Label
            {
                Dock = DockStyle.Fill,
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
            Padding = new Padding(0, 4, 4, 0),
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

    private static Label CreateHeading(string text, Color color) =>
        new()
        {
            Width = 776,
            Height = 22,
            Text = text,
            ForeColor = color,
            Margin = new Padding(0, 6, 0, 2),
            AutoEllipsis = true,
        };

    private static Label CreateSubNote(string text) =>
        new()
        {
            Width = 776,
            Height = 18,
            Text = text,
            ForeColor = MutedText,
            Font = new Font("Microsoft YaHei UI", 8f),
            Margin = new Padding(0, 0, 0, 4),
            AutoEllipsis = true,
        };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _tips.Dispose();
            foreach (var image in _iconCache.Values)
            {
                image.Dispose();
            }

            _iconCache.Clear();
        }

        base.Dispose(disposing);
    }
}
