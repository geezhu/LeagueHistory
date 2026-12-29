using System.Globalization;
using League.Models;
using League.Services;
using League.UIHelpers;

namespace League.Controls;

/// <summary>
/// Full minion-wave forecast view for the tactical overlay panel: upcoming spawns, lane arrivals,
/// structure notes, death respawn cost table, and cannon-wave alert sound toggle.
/// </summary>
public sealed class OverlayWavesView : UserControl
{
    private static readonly Color Surface = Color.FromArgb(8, 29, 40);
    private static readonly Color CardSurface = Color.FromArgb(14, 42, 54);
    private static readonly Color BorderColor = Color.FromArgb(52, 98, 114);
    private static readonly Color PrimaryText = Color.FromArgb(232, 240, 244);
    private static readonly Color MutedText = Color.FromArgb(156, 182, 192);
    private static readonly Color GoldText = Color.FromArgb(245, 214, 122);
    private static readonly Color AccentText = Color.FromArgb(104, 232, 238);
    private static readonly Color DangerText = Color.FromArgb(255, 166, 122);

    private readonly FlowLayoutPanel _toolbar = new()
    {
        Dock = DockStyle.Top,
        Height = 34,
        BackColor = Color.FromArgb(12, 36, 48),
        Padding = new Padding(8, 4, 8, 4),
        WrapContents = false,
    };
    private readonly Button _cannonSoundBtn = CreateButton("炮车提示音：关", 122);
    private readonly DarkScrollContainer _scroll = new() { Dock = DockStyle.Fill, BackColor = Surface };
    private FlowLayoutPanel _body => _scroll.Content;

    private ControlSettings _soundSettings = ControlSettings.Default;
    private bool _respawnSound = true;
    private string _renderedKey = string.Empty;

    public OverlayWavesView()
    {
        Dock = DockStyle.Fill;
        BackColor = Surface;
        ForeColor = PrimaryText;
        DoubleBuffered = true;

        var sendWaveBtn = CreateButton("发炮车兵线", 88);
        var sendDeathBtn = CreateButton("发复活时长", 88);
        sendWaveBtn.Click += (_, _) =>
            QuickChatRequested?.Invoke(InGameQuickChatKind.WaveSpawn, InGameQuickChatScope.Both);
        sendDeathBtn.Click += (_, _) =>
            QuickChatRequested?.Invoke(InGameQuickChatKind.WaveDeaths, InGameQuickChatScope.Both);
        _cannonSoundBtn.Click += (_, _) =>
        {
            string next = _soundSettings.CannonSound switch
            {
                CannonSoundModes.Off => CannonSoundModes.Next,
                CannonSoundModes.Next => CannonSoundModes.Spawn,
                _ => CannonSoundModes.Off,
            };
            SoundSettingChanged?.Invoke(_soundSettings with { CannonSound = next }, _respawnSound);
        };

        _toolbar.Controls.Add(sendWaveBtn);
        _toolbar.Controls.Add(sendDeathBtn);

        Controls.Add(_scroll);
        Controls.Add(_toolbar);
    }

    public event Action<InGameQuickChatKind, InGameQuickChatScope>? QuickChatRequested;

    public event Action<ControlSettings, bool>? SoundSettingChanged;

    public void ApplySnapshot(OverlaySharedSnapshot snapshot, double gameTime)
    {
        if (IsDisposed)
        {
            return;
        }

        _soundSettings = snapshot.SoundSettings;
        _respawnSound = snapshot.RespawnSoundEnabled;
        _cannonSoundBtn.Text = _soundSettings.CannonSound switch
        {
            CannonSoundModes.Next => "炮车音：提前一波",
            CannonSoundModes.Spawn => "炮车音：出兵时",
            _ => "炮车音：关",
        };
        _cannonSoundBtn.ForeColor = _soundSettings.CannonSound == CannonSoundModes.Off ? MutedText : GoldText;

        string key = $"{snapshot.Revision}:{(int)Math.Floor(gameTime)}";
        if (string.Equals(key, _renderedKey, StringComparison.Ordinal))
        {
            return;
        }

        _renderedKey = key;
        RenderBody(snapshot.LiveState?.Waves, gameTime);
    }

    private void RenderBody(MinionWaveForecast? waves, double gameTime)
    {
        using var redraw = new RedrawSuspension(_body);
        _body.SuspendLayout();
        try
        {
            foreach (Control c in _body.Controls)
            {
                c.Dispose();
            }

            _body.Controls.Clear();
            if (waves == null)
            {
                _body.Controls.Add(CreateLine("当前模式暂无兵线预测数据。", MutedText));
                return;
            }

            _body.Controls.Add(CreateLine($"地图：{waves.Map}  ·  {waves.Value}", AccentText));
            AddSpawnsSection(waves, gameTime);
            AddLanesSection(waves, gameTime);
            AddDeathsSection(waves);
        }
        finally
        {
            _body.ResumeLayout();
        }
    }

    private void AddSpawnsSection(MinionWaveForecast waves, double gameTime)
    {
        _body.Controls.Add(CreateLine("即将出兵：", GoldText));
        foreach (var spawn in waves.Spawns.Take(5))
        {
            int sec = Math.Max(0, (int)Math.Ceiling(spawn.Time - gameTime));
            string tag = spawn.Siege > 0 ? "★ 炮车波" : "普通波";
            Color color = spawn.Siege > 0 ? GoldText : PrimaryText;
            _body.Controls.Add(
                CreateCardLine(
                    $"第 {spawn.Number} 波 · {tag} · {sec}s 后出兵（{MinionWaveForecaster.Clock(spawn.Time)}） · 价值 {spawn.Gold:0} 金 / {spawn.Experience:0} 经验",
                    color
                )
            );
        }
    }

    private void AddLanesSection(MinionWaveForecast waves, double gameTime)
    {
        _body.Controls.Add(CreateLine("各路推进与到达估计：", AccentText));
        foreach (var lane in waves.Lanes)
        {
            int allyEta = Math.Max(0, (int)Math.Ceiling(lane.Ally.From - gameTime));
            int enemyEta = Math.Max(0, (int)Math.Ceiling(lane.Enemy.From - gameTime));
            string hint = lane.Progress?.Hint ?? lane.Structures;
            _body.Controls.Add(
                CreateCardLine(
                    $"{lane.Name}：我方约 {allyEta}s 达 {lane.Ally.Target} · 敌方约 {enemyEta}s 达 {lane.Enemy.Target} · {hint}",
                    PrimaryText
                )
            );
        }
    }

    private void AddDeathsSection(MinionWaveForecast waves)
    {
        if (waves.Deaths.Length == 0)
        {
            return;
        }

        _body.Controls.Add(CreateLine($"现在阵亡需等待（时间系数 {waves.DeathFactor:0.#}%）：", DangerText));
        if (waves.DeathAdvice is { } advice)
        {
            _body.Controls.Add(
                CreateCardLine(
                    $"送死建议：{advice.Verdict} — {string.Join("；", advice.Factors.Select(DeathTimingAdvice.Describe))}",
                    GoldText
                )
            );
        }

        string allies = string.Join(
            "  ",
            waves
                .Deaths.Where(d => d.Ally)
                .Select(d =>
                    $"{d.Champion}({d.Level}) {Math.Ceiling(d.Seconds).ToString("0", CultureInfo.InvariantCulture)}s"
                )
        );
        string enemies = string.Join(
            "  ",
            waves
                .Deaths.Where(d => !d.Ally)
                .Select(d =>
                    $"{d.Champion}({d.Level}) {Math.Ceiling(d.Seconds).ToString("0", CultureInfo.InvariantCulture)}s"
                )
        );
        if (!string.IsNullOrEmpty(allies))
        {
            _body.Controls.Add(CreateCardLine("我方：" + allies, AccentText));
        }

        if (!string.IsNullOrEmpty(enemies))
        {
            _body.Controls.Add(CreateCardLine("敌方：" + enemies, DangerText));
        }
    }

    private static Label CreateLine(string text, Color color) =>
        new()
        {
            Width = 776,
            Height = 22,
            Text = text,
            ForeColor = color,
            Margin = new Padding(0, 6, 0, 2),
            AutoEllipsis = true,
        };

    private static Label CreateCardLine(string text, Color color) =>
        new()
        {
            Width = 776,
            Height = 26,
            Text = text,
            ForeColor = color,
            BackColor = CardSurface,
            Padding = new Padding(8, 4, 8, 4),
            Margin = new Padding(0, 2, 0, 2),
            AutoEllipsis = true,
        };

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
