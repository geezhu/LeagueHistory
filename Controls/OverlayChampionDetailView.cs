using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Controls;

/// <summary>
/// Streamlined right-hand champion detail pane for <see cref="InGameFullPanelForm"/>:
/// single compact hero header + 3 merged sub-tabs (出装与强化 / 技能与属性 / 战绩).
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
    private readonly Label _heroHeader = new()
    {
        Dock = DockStyle.Fill,
        ForeColor = PrimaryText,
        TextAlign = ContentAlignment.MiddleLeft,
        Padding = new Padding(8, 0, 4, 0),
        AutoEllipsis = true,
        Text = "点击左侧玩家查看英雄详情",
    };
    private readonly Button _markRespawnBtn = CreateBarButton("☆ 标记复活", 86, HeaderSurface, GoldText);
    private readonly Button _sendHeroBtn = CreateBarButton("发此英雄", 68, HeaderSurface, AccentText);
    private readonly Button[] _subTabButtons = new Button[3];
    private readonly Control[] _subTabPages = new Control[3];
    private readonly OverlayDetailSectionsView _buildsAndAugments = new(enableSearch: true);
    private readonly Panel _skillsHost = new() { Dock = DockStyle.Fill, BackColor = Surface };
    private readonly OverlayDetailSectionsView _fallbackSkills = new();
    private readonly OverlayDetailSectionsView _recordSections = new();

    private LoadingPlayer? _selectedPlayer;
    private JObject[] _liveSections = [];
    private JObject[] _buildSections = [];
    private JObject[] _augmentSections = [];
    private int _selectedSlot = -1;
    private int _activeSubTab;

    public OverlayChampionDetailView(Func<int, string> championName)
    {
        _championName = championName;
        Dock = DockStyle.Fill;
        BackColor = Surface;
        ForeColor = PrimaryText;
        DoubleBuffered = true;

        _buildsAndAugments.SearchFocusChanged += active => SearchFocusChanged?.Invoke(active);
        _skillsHost.Controls.Add(_fallbackSkills);

        _subTabPages[0] = _buildsAndAugments;
        _subTabPages[1] = _skillsHost;
        _subTabPages[2] = _recordSections;

        var body = new Panel { Dock = DockStyle.Fill, BackColor = Surface };
        foreach (var page in _subTabPages)
        {
            page.Dock = DockStyle.Fill;
            body.Controls.Add(page);
        }

        var topBar = BuildHeroHeaderBar();
        var subTabs = BuildSubTabBar();
        Controls.Add(body);
        Controls.Add(subTabs);
        Controls.Add(topBar);

        SelectSubTab(0);
    }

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
        var seats = GameBarBridge.Slots(snapshot.Roster);
        _selectedPlayer = selectedSlot is >= 0 and < 10 ? seats[selectedSlot] : null;
        if (_selectedPlayer is { ChampionId: > 0 } p)
        {
            string champ = _championName(p.ChampionId);
            _heroHeader.Text = $"{champ} · {p.Name}";
        }
        else
        {
            _heroHeader.Text = "点击左侧玩家查看英雄详情";
        }

        bool marked = _selectedSlot >= 0 && snapshot.RespawnMarkedSlots.Contains(_selectedSlot);
        _markRespawnBtn.Text = marked ? "★ 已标记复活" : "☆ 标记复活";
        _markRespawnBtn.ForeColor = marked ? GoldText : MutedText;
        _markRespawnBtn.Visible = _selectedPlayer != null;
        _sendHeroBtn.Visible = _selectedPlayer != null;

        _liveSections = snapshot.LiveState?.Sections.OfType<JObject>().ToArray() ?? [];
        RefreshBuildsAndAugments();
    }

    public void ApplyDetailPayload(JObject? data)
    {
        if (IsDisposed)
        {
            return;
        }

        if (data == null)
        {
            _buildSections = [];
            _augmentSections = [];
            RefreshBuildsAndAugments();
            return;
        }

        var all = (data["sections"] as JArray)?.OfType<JObject>().ToArray() ?? [];
        _fallbackSkills.SetSections(all.Where(s => (string?)s["tab"] == "skills"), "正在加载技能数据…");
        _buildSections = all.Where(s => (string?)s["tab"] == "builds").ToArray();
        _augmentSections = all.Where(s => (string?)s["tab"] == "augments").ToArray();
        RefreshBuildsAndAugments();

        var records = all.Where(s => (string?)s["tab"] == OverlayRecordSections.Tab).ToArray();
        _recordSections.SetSections(records, "暂无已缓存的该玩家战绩（隐藏身份或中途启动时不显示）。");
    }

    private void RefreshBuildsAndAugments()
    {
        var combined = new List<JObject>(_liveSections.Length + _augmentSections.Length + _buildSections.Length);
        if (_selectedPlayer?.Self == true)
        {
            combined.AddRange(_liveSections);
        }

        combined.AddRange(_augmentSections);
        combined.AddRange(_buildSections);
        _buildsAndAugments.SetSections(combined, "正在加载推荐出装、符文与强化数据…");
    }

    private Panel BuildHeroHeaderBar()
    {
        var bar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 30,
            BackColor = HeaderSurface,
            Padding = new Padding(2, 3, 6, 3),
        };
        _markRespawnBtn.Dock = DockStyle.Right;
        _sendHeroBtn.Dock = DockStyle.Right;
        _markRespawnBtn.Click += (_, _) =>
        {
            if (_selectedSlot >= 0)
            {
                RespawnMarkToggled?.Invoke(_selectedSlot);
            }
        };
        _sendHeroBtn.Click += (_, _) =>
        {
            if (_selectedSlot >= 0 && _selectedPlayer is { ChampionId: > 0 } p)
            {
                SendChampionRequested?.Invoke(_selectedSlot, p);
            }
        };
        bar.Controls.Add(_heroHeader);
        bar.Controls.Add(_sendHeroBtn);
        bar.Controls.Add(_markRespawnBtn);
        return bar;
    }

    private FlowLayoutPanel BuildSubTabBar()
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 28,
            BackColor = Color.FromArgb(12, 36, 48),
            Padding = new Padding(6, 2, 6, 2),
            WrapContents = false,
        };
        string[] labels = ["出装与强化", "技能与属性", "战绩"];
        for (int i = 0; i < labels.Length; i++)
        {
            int idx = i;
            var btn = CreateBarButton(labels[i], 96, HeaderSurface, MutedText);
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
            Margin = new Padding(0, 0, 4, 0),
            TabStop = false,
        };
        btn.FlatAppearance.BorderColor = BorderColor;
        btn.FlatAppearance.BorderSize = 1;
        return btn;
    }
}
