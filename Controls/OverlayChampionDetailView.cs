using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Controls;

/// <summary>
/// Streamlined right-hand champion detail pane for <see cref="InGameFullPanelForm"/>:
/// clean hero header + dedicated tabs (出装与本局 / 海克斯 / 技能与属性 / 战绩) so builds
/// are never buried under long augment lists.
/// </summary>
public sealed class OverlayChampionDetailView : UserControl
{
    private static readonly Color Surface = Color.FromArgb(8, 29, 40);
    private static readonly Color HeaderSurface = Color.FromArgb(12, 38, 50);
    private static readonly Color PillIdle = Color.FromArgb(16, 46, 58);
    private static readonly Color TabActiveSurface = Color.FromArgb(24, 72, 90);
    private static readonly Color PrimaryText = Color.FromArgb(236, 244, 248);
    private static readonly Color MutedText = Color.FromArgb(146, 174, 186);
    private static readonly Color GoldText = Color.FromArgb(245, 214, 122);
    private static readonly Color AccentText = Color.FromArgb(104, 232, 238);

    private readonly Font _heroFont = new("Microsoft YaHei UI", 10f, FontStyle.Bold);
    private readonly Font _tabFont = new("Microsoft YaHei UI", 8.8f, FontStyle.Bold);
    private readonly Func<int, string> _championName;
    private readonly Label _heroHeader;
    private readonly Button _markRespawnBtn = CreatePillButton("☆ 标记复活", 84, GoldText);
    private readonly Button _sendHeroBtn = CreatePillButton("发此英雄", 68, AccentText);
    private readonly Button[] _subTabButtons = new Button[4];
    private readonly Control[] _subTabPages = new Control[4];
    private readonly OverlayDetailSectionsView _buildsView = new();
    private readonly OverlayDetailSectionsView _augmentsView = new(enableSearch: true);
    private readonly Panel _skillsHost = new() { Dock = DockStyle.Fill, BackColor = Surface };
    private readonly OverlayDetailSectionsView _fallbackSkills = new();
    private readonly OverlayDetailSectionsView _recordView = new();

    private LoadingPlayer? _selectedPlayer;
    private JObject[] _liveSections = [];
    private JObject[] _buildSections = [];
    private string _liveRevision = string.Empty;
    private long _payloadVersion;
    private int _selectedSlot = -1;
    private int _activeSubTab;

    public OverlayChampionDetailView(Func<int, string> championName)
    {
        _championName = championName;
        Dock = DockStyle.Fill;
        BackColor = Surface;
        ForeColor = PrimaryText;
        DoubleBuffered = true;

        _heroHeader = new Label
        {
            Dock = DockStyle.Fill,
            Font = _heroFont,
            ForeColor = PrimaryText,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(8, 0, 4, 0),
            AutoEllipsis = true,
            Text = "点击左侧玩家查看英雄详情",
        };

        _augmentsView.SearchFocusChanged += active => SearchFocusChanged?.Invoke(active);
        _skillsHost.Controls.Add(_fallbackSkills);

        _subTabPages[0] = _buildsView;
        _subTabPages[1] = _augmentsView;
        _subTabPages[2] = _skillsHost;
        _subTabPages[3] = _recordView;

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
            _subTabButtons[i].BackColor = active ? TabActiveSurface : PillIdle;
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
            _heroHeader.Text = $"{champ}  ·  {p.Name}";
            _heroHeader.ForeColor = p.Self ? GoldText : PrimaryText;
        }
        else
        {
            _heroHeader.Text = "点击左侧玩家查看英雄详情";
            _heroHeader.ForeColor = MutedText;
        }

        bool marked = _selectedSlot >= 0 && snapshot.RespawnMarkedSlots.Contains(_selectedSlot);
        _markRespawnBtn.Text = marked ? "★ 已标记复活" : "☆ 标记复活";
        _markRespawnBtn.ForeColor = marked ? GoldText : MutedText;
        _markRespawnBtn.Visible = _selectedPlayer != null;
        _sendHeroBtn.Visible = _selectedPlayer != null;

        _liveSections = snapshot.LiveState?.Sections.OfType<JObject>().ToArray() ?? [];
        _liveRevision = snapshot.LiveState?.Revision ?? string.Empty;
        RefreshBuilds();
    }

    public void ApplyDetailPayload(JObject? data)
    {
        if (IsDisposed)
        {
            return;
        }

        _payloadVersion++;
        if (data == null)
        {
            _buildSections = [];
            RefreshBuilds();
            _augmentsView.SetSections([], "正在读取海克斯强化推荐…", $"aug:loading:{_payloadVersion}");
            return;
        }

        var all = (data["sections"] as JArray)?.OfType<JObject>().ToArray() ?? [];
        _fallbackSkills.SetSections(
            all.Where(s => (string?)s["tab"] == "skills"),
            "正在加载技能数据…",
            $"sk:{_payloadVersion}"
        );
        _buildSections = all.Where(s => (string?)s["tab"] == "builds").ToArray();
        RefreshBuilds();

        var augments = all.Where(s => (string?)s["tab"] == "augments").ToArray();
        _subTabButtons[1].Visible = augments.Length > 0;
        if (augments.Length == 0 && _activeSubTab == 1)
        {
            SelectSubTab(0);
        }

        _augmentsView.SetSections(
            augments,
            "海克斯大乱斗模式下显示强化推荐。",
            $"aug:{_selectedSlot}:{_payloadVersion}"
        );

        var records = all.Where(s => (string?)s["tab"] == OverlayRecordSections.Tab).ToArray();
        _recordView.SetSections(
            records,
            "暂无已缓存的该玩家战绩（隐藏身份或中途启动时不显示）。",
            $"rec:{_selectedSlot}:{_payloadVersion}"
        );
    }

    private void RefreshBuilds()
    {
        var combined = new List<JObject>(_liveSections.Length + _buildSections.Length);
        if (_selectedPlayer?.Self == true)
        {
            combined.AddRange(_liveSections);
        }

        combined.AddRange(_buildSections);
        string key = $"bd:{_selectedSlot}:{_selectedPlayer?.Self}:{_liveRevision}:{_payloadVersion}";
        _buildsView.SetSections(combined, "正在加载本局建议与推荐出装…", key);
    }

    private Panel BuildHeroHeaderBar()
    {
        var bar = new Panel
        {
            Dock = DockStyle.Top,
            Height = 32,
            BackColor = HeaderSurface,
            Padding = new Padding(4, 4, 8, 4),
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
            Height = 30,
            BackColor = HeaderSurface,
            Padding = new Padding(8, 2, 8, 4),
            WrapContents = false,
        };
        string[] labels = ["出装与本局", "海克斯", "技能与属性", "战绩"];
        for (int i = 0; i < labels.Length; i++)
        {
            int idx = i;
            var btn = CreatePillButton(labels[i], 88, MutedText);
            btn.Font = _tabFont;
            btn.Click += (_, _) => SelectSubTab(idx);
            _subTabButtons[i] = btn;
            bar.Controls.Add(btn);
        }

        _subTabButtons[1].Visible = false;
        return bar;
    }

    private static Button CreatePillButton(string text, int width, Color fore)
    {
        var btn = new Button
        {
            Width = width,
            Height = 24,
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = PillIdle,
            ForeColor = fore,
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 5, 0),
            TabStop = false,
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _heroFont.Dispose();
            _tabFont.Dispose();
        }

        base.Dispose(disposing);
    }
}
