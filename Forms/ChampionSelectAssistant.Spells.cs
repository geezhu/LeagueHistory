using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League;

internal sealed partial class ChampionSelectAssistant
{
    internal static (JObject? Popular, JObject? Winning) SelectSpellRecommendations(JArray options)
    {
        var valid = options
            .OfType<JObject>()
            .Where(o => o["ids"] is JArray ids && ids.Count == 2 && ids.Values<int>().All(id => id > 0))
            .ToArray();
        double? Win(JObject row) => AramMetaIndex.Rate(row["win_rate"]) ?? OpggBuild.Ratio(row["win"], row["play"]);
        var popular = valid
            .Where(o => AramMetaIndex.Rate(o["pick_rate"]) != null)
            .OrderByDescending(o => AramMetaIndex.Rate(o["pick_rate"]))
            .ThenByDescending(o => (long?)o["play"] ?? 0)
            .FirstOrDefault();
        var winning = valid
            .Where(o => Win(o) is >= 0 and <= 1)
            .OrderByDescending(Win)
            .ThenByDescending(o => (long?)o["play"] ?? 0)
            .FirstOrDefault();
        return (popular, winning);
    }

    private async Task AddSpellRecommendations(JArray options, CancellationToken token)
    {
        var selected = SelectSpellRecommendations(options);
        var columns = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MaximumSize = new Size(ContentWidth, 0),
            Margin = DipPadding(0, 0, 0, 12),
        };
        _body.Controls.Add(columns);
        // One card when the most used pair is also the best winning pair.
        bool same = SameSpells(selected.Popular, selected.Winning);
        var cards = same
            ? new[] { ("使用率 · 胜率最高", selected.Popular, (bool?)null) }
            : new[] { ("使用率最高", selected.Popular, (bool?)true), ("胜率最高", selected.Winning, (bool?)false) };
        foreach (var (title, option, pick) in cards)
        {
            token.ThrowIfCancellationRequested();
            var card = CreateSpellCard(title, same ? ContentWidth - Dip(5) : Dip(134));
            columns.Controls.Add(card);
            if (option == null)
            {
                card.Controls.Add(new Label { Text = "暂无数据", AutoSize = true });
                continue;
            }
            await IconRow(((JArray)option["ids"]!).Values<int>(), "spell", token, card);
            var label = new Label
            {
                Text = SpellRates(option, pick),
                AutoSize = true,
                ForeColor = Color.FromArgb(195, 213, 219),
                Margin = DipPadding(0, 3, 0, 0),
            };
            card.Controls.Add(label);
            _tips.SetToolTip(
                label,
                $"点击应用这组召唤师技能，保留已有技能的按键位置。\n样本：{((long?)option["play"])?.ToString("N0") ?? "未知"} 场。\n小样本胜率可能波动较大。"
            );
            int[] spells = ((JArray)option["ids"]!).Values<int>().ToArray();
            int hero = _hero;
            void MakeClickable(Control control)
            {
                control.Cursor = Cursors.Hand;
                control.Click += async (_, _) => await ApplySpellsAsync(spells, hero, token);
                foreach (Control child in control.Controls)
                {
                    MakeClickable(child);
                }
            }
            MakeClickable(card);
            _tips.SetToolTip(card, "点击应用这组召唤师技能");
        }
        // FlowLayoutPanel can exclude trailing padding/margins from its scroll extent.
        // A real final control keeps the last rate clear of the fixed action bar.
        _body.Controls.Add(new Panel { Size = new Size(1, Dip(8)), Margin = Padding.Empty });
    }

    private FlowLayoutPanel CreateSpellCard(string title, int width)
    {
        var card = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            MinimumSize = new Size(width, 0),
            MaximumSize = new Size(width, 0),
            Padding = DipPadding(5, 5, 5, 8),
            Margin = DipPadding(0, 0, 5, 0),
            BackColor = Color.FromArgb(13, 38, 50),
        };
        card.Controls.Add(
            new Label
            {
                Text = title,
                AutoSize = true,
                ForeColor = MutedHeading,
                Margin = DipPadding(0, 0, 0, 4),
            }
        );
        return card;
    }

    // pick: true shows usage, false shows wins, null (one shared card) shows both.
    private static string SpellRates(JObject option, bool? pick)
    {
        double? pickRate = AramMetaIndex.Rate(option["pick_rate"]),
            winRate = AramMetaIndex.Rate(option["win_rate"]) ?? OpggBuild.Ratio(option["win"], option["play"]);
        return pick switch
        {
            true => $"使用率 {pickRate:P2}",
            false => $"胜率 {winRate:P2}",
            null => $"使用率 {pickRate:P2} · 胜率 {winRate:P2}",
        };
    }

    internal static bool SameSpells(JObject? first, JObject? second) =>
        first != null
        && second != null
        && ((JArray)first["ids"]!)
            .Values<int>()
            .OrderBy(id => id)
            .SequenceEqual(((JArray)second["ids"]!).Values<int>().OrderBy(id => id));

    private bool _applyingSpells;

    private async Task ApplySpellsAsync(int[] spells, int hero, CancellationToken token)
    {
        if (_applyingSpells || token.IsCancellationRequested || hero <= 0)
        {
            return;
        }

        _applyingSpells = true;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            _status.Text = "正在配置召唤师技能…";
            var client = FormMain.Globals.lcuClient?.Client ?? throw new InvalidOperationException("客户端已断开。");
            await Services.ChampionSelectSpellService.ApplyAsync(client, spells, hero, timeout.Token);
            if (!IsDisposed && !token.IsCancellationRequested)
            {
                _status.Text = "召唤师技能已配置并校验成功。";
            }
        }
        catch (Exception ex)
        {
            if (!(ex is OperationCanceledException && token.IsCancellationRequested))
            {
                AssistantDiagnostics.Shared.Report("spells", ex);
            }
            if (!IsDisposed && !token.IsCancellationRequested)
            {
                _status.Text = ex is OperationCanceledException ? "召唤师技能配置超时，请检查客户端。" : ex.Message;
                _tips.SetToolTip(_status, _status.Text);
            }
        }
        finally
        {
            _applyingSpells = false;
        }
    }
}
