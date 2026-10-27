using League.Models;

namespace League;

internal sealed partial class ChampionSelectAssistant
{
    private sealed record FilterChoice(string Text, string Value)
    {
        public override string ToString() => Text;
    }

    private static ComboBox Filter(int width, params string[] choices)
    {
        var box = new Controls.DarkFilterComboBox
        {
            Width = Dip(width),
            DropDownWidth = Dip(170),
            Margin = DipPadding(2),
        };
        box.Items.AddRange(
            choices
                .Select(c =>
                {
                    var parts = c.Split('|');
                    return new FilterChoice(parts[0], parts[1]);
                })
                .ToArray()
        );
        box.SelectedIndex = 0;
        return box;
    }

    private readonly ComboBox _mode = Filter(
        112,
        "跟随模式|auto",
        "召唤师峡谷|ranked",
        "极地大乱斗|aram",
        "海克斯大乱斗|mayhem",
        "斗魂竞技场|arena",
        "无限火力|urf",
        "极限闪击|nexus_blitz"
    );
    private readonly ComboBox _region = Filter(70, "全球|global", "韩服|kr", "北美|na", "西欧|euw");
    private readonly ComboBox _tier = Filter(
        104,
        "翡翠及以上|emerald_plus",
        "全部段位|all",
        "黄金及以下|ibsg",
        "黄金及以上|gold_plus",
        "铂金及以上|platinum_plus",
        "钻石及以上|diamond_plus",
        "大师|master",
        "大师及以上|master_plus",
        "宗师|grandmaster",
        "王者|challenger"
    );
    private string _filterMode = "ranked";
    private readonly Button _filterSummary = new() { Name = "assistantFilterSummary" };

    // The dropdowns hold the selection; the header menu is the only place they are shown.
    private readonly ContextMenuStrip _filterMenu = new();
    private readonly AssistantTierMemory _tierMemory = new();

    private static string FilterValue(ComboBox box) => ((FilterChoice)box.SelectedItem!).Value;

    private string SelectedMode =>
        FilterValue(_mode) == "auto"
            ? (_queue == 2400 ? "mayhem" : OpggQuery.ModeForFollowing(_queue))
            : FilterValue(_mode);
    private OpggQuery SelectedQuery =>
        new OpggQuery(
            FilterValue(_region),
            SelectedMode,
            FilterValue(_tier),
            new string?[] { null, "top", "jungle", "mid", "adc", "support" }[_lane.SelectedIndex] ?? _position ?? "mid",
            _hero
        ).Normalize();

    private string FilterSummary(string mode) =>
        AssistantFilters.Summary(mode, _region.Text, _tier.Text, _lane.SelectedIndex, _lane.Text);

    /// <summary>Modes at the top level; region, tier and lane only where the selected source uses them.</summary>
    private void BuildFilterMenu()
    {
        foreach (var item in _filterMenu.Items.Cast<ToolStripItem>().ToArray())
        {
            item.Dispose();
        }

        AddFilterChoices(_filterMenu.Items, _mode);
        var filters = new (ComboBox Box, string Title)[] { (_region, "统计地区"), (_tier, "段位"), (_lane, "分路") };
        foreach (var (box, title) in filters.Where(filter => filter.Box.Visible))
        {
            if (_filterMenu.Items.Count == _mode.Items.Count)
            {
                _filterMenu.Items.Add(new ToolStripSeparator());
            }

            var submenu = new ToolStripMenuItem($"{title} · {box.Text}");
            AddFilterChoices(submenu.DropDownItems, box);
            _filterMenu.Items.Add(submenu);
        }
    }

    private static void AddFilterChoices(ToolStripItemCollection items, ComboBox box)
    {
        for (int i = 0; i < box.Items.Count; i++)
        {
            int index = i;
            var item = new ToolStripMenuItem(box.Items[i]!.ToString()) { Checked = i == box.SelectedIndex };
            item.Click += (_, _) => box.SelectedIndex = index;
            items.Add(item);
        }
    }

    private void SyncFilters()
    {
        string mode = SelectedMode;
        _syncing = true;
        try
        {
            if (mode != _filterMode)
            {
                string tier = _tierMemory.SwitchMode(_filterMode, FilterValue(_tier), mode);
                _tier.SelectedItem = _tier.Items.Cast<FilterChoice>().First(c => c.Value == tier);
                _filterMode = mode;
            }
            var layout = AssistantFilters.LayoutFor(mode);
            _lane.Enabled = _lane.Visible = layout.Lane;
            _tier.Enabled = _tier.Visible = layout.Tier;
            _region.Enabled = _region.Visible = layout.Region;
            _apply.Visible = true;
            _filterSummary.Text = FilterSummary(mode) + "  ▾";
        }
        finally
        {
            _syncing = false;
        }
    }
}
