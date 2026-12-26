using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Controls;

/// <summary>
/// Full champion detail view inside <see cref="InGameFullPanelForm"/>: top 10-player quick switcher,
/// respawn mark toggle, and 5 sub-tabs (本局 / 技能与属性 / 出装与符文 / 海克斯推荐 / 战绩).
/// </summary>
public sealed class OverlayChampionDetailView : UserControl
{
    private static readonly Color Surface = Color.FromArgb(8, 29, 40);
    private static readonly Color HeaderSurface = Color.FromArgb(14, 42, 54);
    private static readonly Color TabActiveSurface = Color.FromArgb(20, 62, 78);
    private static readonly Color BorderColor = Color.FromArgb(52, 98, 114);
    private static readonly Color PrimaryText = Color.FromArgb(232, 240, 244);
    private static readonly Color MutedText = Color.FromArgb(156, 182, 192);
    private static readonly Color GoldText = Color.FromArgb(245, 214, 122);
    private static readonly Color AccentText = Color.FromArgb(104, 232, 238);

    private readonly Func<int, string> _championName;
    private readonly Button[] _switcherButtons = new Button[10];
    private readonly Button _markRespawnBtn = CreateBarButton("☆ 标记复活", 92, HeaderSurface, GoldText);
    private readonly Button _sendHeroBtn = CreateBarButton("发此英雄", 72, HeaderSurface, AccentText);
    private readonly Label _statusBanner = new()
    {
        Dock = DockStyle.Top,
        Height = 22,
        ForeColor = MutedText,
        BackColor = Surface,
        Padding = new Padding(10, 2, 10, 0),
        AutoEllipsis = true,
    };
    private readonly Button[] _subTabButtons = new Button[5];
    private readonly Control[] _subTabPages = new Control[5];
    private readonly OverlayDetailSectionsView _liveSections = new();
    private readonly Panel _skillsHost = new() { Dock = DockStyle.Fill, BackColor = Surface };
    private readonly OverlayDetailSectionsView _fallbackSkills = new();
    private readonly OverlayDetailSectionsView _buildsSections = new();
    private readonly OverlayDetailSectionsView _augmentsSections = new(enableSearch: true);
    private readonly OverlayDetailSectionsView _recordSections = new();

    private LoadingPlayer?[] _seats = new LoadingPlayer?[10];
    private int _selectedSlot = -1;
    private int _activeSubTab;

    public OverlayChampionDetailView(Func<int, string> championName)
    {
        _championName = championName;
        Dock = DockStyle.Fill;
        BackColor = Surface;
        ForeColor = PrimaryText;
        DoubleBuffered = true;

        _augmentsSections.SearchFocusChanged += active => SearchFocusChanged?.Invoke(active);
        _skillsHost.Controls.Add(_fallbackSkills);

        _subTabPages[0] = _liveSections;
        _subTabPages[1] = _skillsHost;
        _subTabPages[2] = _buildsSections;
        _subTabPages[3] = _augmentsSections;
        _subTabPages[4] = _recordSections;

        var body = new Panel { Dock = DockStyle.Fill, BackColor = Surface };
        foreach (var page in _subTabPages)
        {
            page.Dock = DockStyle.Fill;
            body.Controls.Add(page);
        }

        var topBar = BuildTopBar();
        var subTabs = BuildSubTabBar();
        Controls.Add(body);
        Controls.Add(_statusBanner);
        Controls.Add(subTabs);
        Controls.Add(topBar);

        SelectSubTab(0);
    }

    public event EventHandler? BackRequested;

    public event Action<int, LoadingPlayer>? PlayerSwitched;

    public event Action<int>? RespawnMarkToggled;

    public event Action<int, LoadingPlayer>? SendChampionRequested;

    public event Action<bool>? SearchFocusChanged;

    public Panel SkillsHost => _skillsHost;

    public int SelectedSlot => _selectedSlot;

    public int ActiveSubTab => _activeSubTab;

    public void SelectSubTab(int index)
    {
        _activeSubTab = Math.Clamp(index, 0, _subTabPages.Length - 1);
        for (int i = 0; i < _subTabPages.Length; i++)
        {
            bool active = i == _activeSubTab;
            _subTabPages[i].Visible = active;
            _subTabButtons[i].BackColor = active ? TabActiveSurface : HeaderSurface;
            _subTabButtons[i].ForeColor = active ? AccentText : MutedText;
        }
    }

    public void ApplyContext(OverlaySharedSnapshot snapshot, int selectedSlot)
    {
        if (IsDisposed)
        {
            return;
        }

        _selectedSlot = selectedSlot;
        _seats = GameBarBridge.Slots(snapshot.Roster);
        for (int i = 0; i < 10; i++)
        {
            var btn = _switcherButtons[i];
            var p = _seats[i];
            btn.Visible = p is { ChampionId: > 0 };
            if (p is { ChampionId: > 0 })
            {
                bool isSelected = i == _selectedSlot;
                bool marked = snapshot.RespawnMarkedSlots.Contains(i);
                string name = _championName(p.ChampionId);
                btn.Text = (marked ? "★" : "") + (name.Length > 3 ? name[..3] : name);
                btn.BackColor = isSelected ? TabActiveSurface : HeaderSurface;
                btn.ForeColor = isSelected ? GoldText : (i < 5 ? AccentText : Color.FromArgb(243, 179, 126));
            }
        }

        bool currentMarked = _selectedSlot >= 0 && snapshot.RespawnMarkedSlots.Contains(_selectedSlot);
        _markRespawnBtn.Text = currentMarked ? "★ 已标记复活" : "☆ 标记复活";
        _markRespawnBtn.ForeColor = currentMarked ? GoldText : MutedText;

        var liveList = snapshot.LiveState?.Sections.OfType<JObject>().ToArray() ?? [];
        _liveSections.SetSections(liveList, "进入对局后显示本局实时战况、防装建议与出装进度。");
    }

    public void ApplyDetailPayload(JObject? data)
    {
        if (IsDisposed)
        {
            return;
        }

        if (data == null)
        {
            _statusBanner.Text = "正在读取英雄技能、出装、推荐与战绩…";
            return;
        }

        string source = (string?)data["source"] ?? string.Empty;
        string mode = (string?)data["mode"] ?? string.Empty;
        _statusBanner.Text = string.IsNullOrWhiteSpace(mode) ? source : $"{mode} · {source}";

        var all = (data["sections"] as JArray)?.OfType<JObject>().ToArray() ?? [];
        _fallbackSkills.SetSections(all.Where(s => (string?)s["tab"] == "skills"), "正在加载技能数据…");
        _buildsSections.SetSections(all.Where(s => (string?)s["tab"] == "builds"), "暂无该模式的出装与符文推荐。");

        var augments = all.Where(s => (string?)s["tab"] == "augments").ToArray();
        _subTabButtons[3].Visible = augments.Length > 0;
        _augmentsSections.SetSections(augments, "海克斯大乱斗模式下显示强化推荐。");

        var records = all.Where(s => (string?)s["tab"] == OverlayRecordSections.Tab).ToArray();
        _recordSections.SetSections(records, "暂无已缓存的该玩家战绩（隐藏身份或中途启动时不显示）。");
    }

    private FlowLayoutPanel BuildTopBar()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 34,
            BackColor = HeaderSurface,
            Padding = new Padding(6, 4, 6, 4),
            WrapContents = false,
        };
        var backBtn = CreateBarButton("← 返回", 62, Surface, PrimaryText);
        backBtn.Click += (_, _) => BackRequested?.Invoke(this, EventArgs.Empty);
        bar.Controls.Add(backBtn);

        for (int i = 0; i < 10; i++)
        {
            int slot = i;
            var btn = CreateBarButton(string.Empty, 48, HeaderSurface, MutedText);
            btn.Font = new Font("Microsoft YaHei UI", 7.5f);
            btn.Visible = false;
            btn.Click += (_, _) =>
            {
                if (_seats[slot] is { ChampionId: > 0 } p)
                {
                    PlayerSwitched?.Invoke(slot, p);
                }
            };
            _switcherButtons[i] = btn;
            bar.Controls.Add(btn);
        }

        _markRespawnBtn.Click += (_, _) =>
        {
            if (_selectedSlot >= 0)
            {
                RespawnMarkToggled?.Invoke(_selectedSlot);
            }
        };
        _sendHeroBtn.Click += (_, _) =>
        {
            if (_selectedSlot >= 0 && _seats[_selectedSlot] is { ChampionId: > 0 } p)
            {
                SendChampionRequested?.Invoke(_selectedSlot, p);
            }
        };
        bar.Controls.Add(_markRespawnBtn);
        bar.Controls.Add(_sendHeroBtn);
        return bar;
    }

    private FlowLayoutPanel BuildSubTabBar()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 30,
            BackColor = Color.FromArgb(12, 36, 48),
            Padding = new Padding(8, 3, 8, 3),
            WrapContents = false,
        };
        string[] labels = ["本局", "技能与属性", "出装与符文", "海克斯推荐", "战绩"];
        for (int i = 0; i < labels.Length; i++)
        {
            int idx = i;
            var btn = CreateBarButton(labels[i], 88, HeaderSurface, MutedText);
            btn.Height = 23;
            btn.FlatAppearance.BorderSize = 0;
            btn.Click += (_, _) => SelectSubTab(idx);
            _subTabButtons[i] = btn;
            bar.Controls.Add(btn);
        }

        return bar;
    }

    private static Button CreateBarButton(string text, int width, Color back, Color fore)
    {
        var btn = new Button
        {
            Width = width,
            Height = 24,
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = back,
            ForeColor = fore,
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 3, 0),
            TabStop = false,
        };
        btn.FlatAppearance.BorderColor = BorderColor;
        btn.FlatAppearance.BorderSize = 1;
        return btn;
    }
}
