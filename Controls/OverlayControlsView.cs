using League.Models;
using League.Services;

namespace League.Controls;

/// <summary>
/// Controls &amp; survival view for the full in-game overlay panel: enemy &amp; ally hard CC,
/// ranged heavy slows with coverage, survival items, estimated health/EHP, sound toggles, and quick send.
/// </summary>
public sealed class OverlayControlsView : UserControl
{
    private static readonly Color Surface = Color.FromArgb(8, 29, 40);
    private static readonly Color CardSurface = Color.FromArgb(14, 42, 54);
    private static readonly Color BorderColor = Color.FromArgb(52, 98, 114);
    private static readonly Color PrimaryText = Color.FromArgb(232, 240, 244);
    private static readonly Color MutedText = Color.FromArgb(156, 182, 192);
    private static readonly Color GoldText = Color.FromArgb(245, 214, 122);
    private static readonly Color AccentText = Color.FromArgb(104, 232, 238);
    private static readonly Color DangerText = Color.FromArgb(255, 166, 122);

    private readonly Func<int, string> _championName;
    private readonly FlowLayoutPanel _toolbar = new()
    {
        Dock = DockStyle.Top,
        Height = 34,
        BackColor = Color.FromArgb(12, 36, 48),
        Padding = new Padding(8, 4, 8, 4),
        WrapContents = false,
    };
    private readonly Button _enemySoundBtn = CreateButton("敌方保命音", 88);
    private readonly Button _allySoundBtn = CreateButton("我方保命音", 88);
    private readonly Button _summonerSoundBtn = CreateButton("召唤师提示音", 98);
    private readonly FlowLayoutPanel _list = new()
    {
        Dock = DockStyle.Fill,
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        AutoScroll = true,
        BackColor = Surface,
        Padding = new Padding(8, 6, 8, 6),
    };

    private ControlSettings _soundSettings = ControlSettings.Default;
    private bool _respawnSound = true;
    private string _renderedKey = string.Empty;

    public OverlayControlsView(Func<int, string> championName)
    {
        _championName = championName;
        Dock = DockStyle.Fill;
        BackColor = Surface;
        ForeColor = PrimaryText;
        DoubleBuffered = true;

        var sendEnemyControls = CreateButton("发敌方控制", 86);
        var sendEnemyHard = CreateButton("发敌方硬控", 86);
        var sendAllyControls = CreateButton("发我方控制", 86);
        sendEnemyControls.Click += (_, _) =>
            QuickChatRequested?.Invoke(InGameQuickChatKind.Controls, InGameQuickChatScope.Enemy);
        sendEnemyHard.Click += (_, _) =>
            QuickChatRequested?.Invoke(InGameQuickChatKind.HardControls, InGameQuickChatScope.Enemy);
        sendAllyControls.Click += (_, _) =>
            QuickChatRequested?.Invoke(InGameQuickChatKind.Controls, InGameQuickChatScope.Own);

        _enemySoundBtn.Click += (_, _) =>
            SoundSettingChanged?.Invoke(_soundSettings with { EnemySound = !_soundSettings.EnemySound }, _respawnSound);
        _allySoundBtn.Click += (_, _) =>
            SoundSettingChanged?.Invoke(_soundSettings with { AllySound = !_soundSettings.AllySound }, _respawnSound);
        _summonerSoundBtn.Click += (_, _) =>
            SoundSettingChanged?.Invoke(
                _soundSettings with
                {
                    SummonerSound = !_soundSettings.SummonerSound,
                },
                _respawnSound
            );

        _toolbar.Controls.Add(sendEnemyControls);
        _toolbar.Controls.Add(sendEnemyHard);
        _toolbar.Controls.Add(sendAllyControls);
        _toolbar.Controls.Add(_enemySoundBtn);
        _toolbar.Controls.Add(_allySoundBtn);
        _toolbar.Controls.Add(_summonerSoundBtn);

        Controls.Add(_list);
        Controls.Add(_toolbar);
    }

    public event Action<InGameQuickChatKind, InGameQuickChatScope>? QuickChatRequested;

    public event Action<ControlSettings, bool>? SoundSettingChanged;

    public void ApplySnapshot(OverlaySharedSnapshot snapshot)
    {
        if (IsDisposed)
        {
            return;
        }

        _soundSettings = snapshot.SoundSettings;
        _respawnSound = snapshot.RespawnSoundEnabled;
        _enemySoundBtn.ForeColor = _soundSettings.EnemySound ? AccentText : MutedText;
        _allySoundBtn.ForeColor = _soundSettings.AllySound ? AccentText : MutedText;
        _summonerSoundBtn.ForeColor = _soundSettings.SummonerSound ? AccentText : MutedText;

        string key = $"{snapshot.Revision}:{snapshot.Controls.Count}";
        if (string.Equals(key, _renderedKey, StringComparison.Ordinal))
        {
            return;
        }

        _renderedKey = key;
        RenderList(snapshot);
    }

    private void RenderList(OverlaySharedSnapshot snapshot)
    {
        var seats = GameBarBridge.Slots(snapshot.Roster);
        _list.SuspendLayout();
        try
        {
            foreach (Control c in _list.Controls)
            {
                c.Dispose();
            }

            _list.Controls.Clear();
            AddTeamSection("敌方控制与保命", seats.Skip(5).Take(5), snapshot, DangerText);
            AddTeamSection("我方控制与保命", seats.Take(5), snapshot, AccentText);
        }
        finally
        {
            _list.ResumeLayout();
        }
    }

    private void AddTeamSection(
        string title,
        IEnumerable<LoadingPlayer?> players,
        OverlaySharedSnapshot snapshot,
        Color titleColor
    )
    {
        _list.Controls.Add(
            new Label
            {
                Width = 780,
                Height = 22,
                Text = title,
                ForeColor = titleColor,
                Margin = new Padding(0, 4, 0, 2),
            }
        );

        foreach (var player in players)
        {
            if (player == null || player.ChampionId <= 0)
            {
                continue;
            }

            _list.Controls.Add(BuildPlayerRow(player, snapshot));
        }
    }

    private Panel BuildPlayerRow(LoadingPlayer player, OverlaySharedSnapshot snapshot)
    {
        var row = new Panel
        {
            Width = 780,
            Height = 56,
            BackColor = CardSurface,
            Margin = new Padding(0, 2, 0, 3),
            Padding = new Padding(8, 4, 8, 4),
        };

        var controls = snapshot.Controls.GetValueOrDefault(player.ChampionId) ?? [];
        string ccText =
            controls.Length == 0
                ? "无显著硬控/强减速"
                : string.Join("  ", controls.Select(c => $"{c.Key}({string.Join("/", c.Effects)})"));

        var live = snapshot.LiveState?.Insight.Players.GetValueOrDefault(player.Key);
        string survivalText =
            live != null
                ? string.Join(" / ", SurvivalItems.Find(live.Items).Select(item => item.Effect).Distinct())
                : string.Empty;
        string healthText =
            snapshot.LiveState?.Health.TryGetValue(player.Key, out var health) == true ? health.Text : string.Empty;

        var topLine = new Label
        {
            Dock = DockStyle.Top,
            Height = 22,
            ForeColor = PrimaryText,
            AutoEllipsis = true,
            Text = $"{_championName(player.ChampionId)}  |  {ccText}",
        };
        var bottomLine = new Label
        {
            Dock = DockStyle.Fill,
            ForeColor = string.IsNullOrEmpty(survivalText) ? MutedText : GoldText,
            AutoEllipsis = true,
            Text =
                (string.IsNullOrEmpty(survivalText) ? "保命装：无" : $"保命装：{survivalText}")
                + (string.IsNullOrEmpty(healthText) ? string.Empty : $"  ·  {healthText}"),
        };

        row.Controls.Add(bottomLine);
        row.Controls.Add(topLine);
        return row;
    }

    private static Button CreateButton(string text, int width)
    {
        var btn = new Button
        {
            Width = width,
            Height = 24,
            Text = text,
            FlatStyle = FlatStyle.Flat,
            BackColor = CardSurface,
            ForeColor = PrimaryText,
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 6, 0),
            TabStop = false,
        };
        btn.FlatAppearance.BorderColor = BorderColor;
        btn.FlatAppearance.BorderSize = 1;
        return btn;
    }
}
