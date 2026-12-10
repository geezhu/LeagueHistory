using League.Clients;
using League.Controls;
using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Managers;

public sealed class PlayerCardUIManager
{
    private readonly Form _form;
    private readonly TableLayoutPanel _table;
    private readonly PlayerChampionTierService? _championTiers;
    private readonly Dictionary<string, (BorderPanel Panel, PlayerCardControl Card, long Revision)> _cards = new();
    private readonly CancellationTokenSource _closed = new();
    private readonly int _uiThread = Environment.CurrentManagedThreadId;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _filterCurrentChampion;
    private IReadOnlyList<RoomPlayerState> _lastStates = [];
    public Action<string, long>? RetryRequested { get; set; }

    public bool FilterCurrentChampion => _filterCurrentChampion;

    public void SetFilterCurrentChampion(bool enabled)
    {
        if (_filterCurrentChampion == enabled)
        {
            return;
        }

        _filterCurrentChampion = enabled;
        if (_lastStates.Count == 0 || _table.IsDisposed)
        {
            return;
        }

        _table.SuspendLayout();
        try
        {
            foreach (var state in _lastStates)
            {
                if (_cards.TryGetValue(state.Key, out var item) && !item.Card.IsDisposed)
                {
                    ApplyState(item.Card, state);
                }
            }
        }
        finally
        {
            _table.ResumeLayout(true);
        }
    }

    public PlayerCardUIManager(FormMain form, LcuSession lcu)
        : this(form, form.tableLayoutPanel1)
    {
        _championTiers = new(form, lcu);
        form.Disposed += (_, _) => _championTiers.Dispose();
    }

    // Also accepts an ordinary Form for isolated WinForms regression tests.
    public PlayerCardUIManager(Form form, TableLayoutPanel table)
    {
        _form = form;
        _table = table;
        PlayerTeamsLayout.Attach(table);
        if (form.IsHandleCreated)
        {
            _ready.TrySetResult();
        }

        form.HandleCreated += (_, _) => _ready.TrySetResult();
        form.Disposed += (_, _) => _closed.Cancel();
    }

    public Task DispatchAsync(Action action)
    {
        if (_form.IsDisposed || _closed.IsCancellationRequested)
        {
            return Task.CompletedTask;
        }

        if (Environment.CurrentManagedThreadId == _uiThread)
        {
            action();
            return Task.CompletedTask;
        }
        if (!_form.IsHandleCreated)
        {
            return DispatchWhenReadyAsync(action);
        }

        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            _form.BeginInvoke(
                new Action(() =>
                {
                    try
                    {
                        if (!_form.IsDisposed)
                        {
                            action();
                        }

                        completion.TrySetResult();
                    }
                    catch (Exception ex)
                    {
                        completion.TrySetException(ex);
                    }
                })
            );
        }
        catch (InvalidOperationException)
        {
            return Task.CompletedTask;
        }
        return completion.Task.WaitAsync(_closed.Token);
    }

    private async Task DispatchWhenReadyAsync(Action action)
    {
        await _ready.Task.WaitAsync(_closed.Token);
        await DispatchAsync(action);
    }

    public void Render(IReadOnlyList<RoomPlayerState> states)
    {
        _lastStates = states.ToArray();
        _table.SuspendLayout();
        try
        {
            RemoveStaleCards(states);
            DetachMovedCards(states);

            foreach (var state in states)
            {
                bool created = !_cards.TryGetValue(state.Key, out var item);
                if (created)
                {
                    item = CreateCardSlot(state);
                }
                if (item.Revision != state.Revision)
                {
                    ApplyState(item.Card, state);
                    item.Revision = state.Revision;
                }
                if (item.Panel.Parent != _table)
                {
                    _table.Controls.Add(item.Panel, state.Column, state.Ally ? 0 : 1);
                }

                _cards[state.Key] = item;
                if (state.Info?.Player is { } player)
                {
                    item.Card.lblPlayerName.LinkColor = player.NameColor;
                    item.Card.lblPlayerName.VisitedLinkColor = player.NameColor;
                    item.Card.lblPlayerName.ActiveLinkColor = player.NameColor;
                }
                if (created && _form is FormMain main && _championTiers != null)
                {
                    var card = item.Card;
                    card.BindChampionInfo(
                        id => _championTiers.GetAsync(id, card.CurrentPuuId),
                        (id, tier) => main.OpenAssistantGuide(id, tier.Queue, tier.Position)
                    );
                    _ = card.LoadSummonerProfileAsync();
                }
            }
        }
        finally
        {
            _table.ResumeLayout(true);
        }
    }

    // 释放已离开房间或已销毁的卡片，以及表格里不属于任何卡片的控件（如等待提示）。
    private void RemoveStaleCards(IReadOnlyList<RoomPlayerState> states)
    {
        var wanted = states.Select(s => s.Key).ToHashSet();
        foreach (var pair in _cards.Where(p => !wanted.Contains(p.Key) || p.Value.Card.IsDisposed).ToArray())
        {
            pair.Value.Panel.Dispose();
            _cards.Remove(pair.Key);
        }
        var owned = _cards.Values.Select(c => (Control)c.Panel).ToHashSet();
        foreach (Control control in _table.Controls.Cast<Control>().ToArray())
        {
            if (!owned.Contains(control))
            {
                control.Dispose();
            }
        }
    }

    // Detach moved cards first so swapping slots never overflows the fixed 5x2 grid.
    private void DetachMovedCards(IReadOnlyList<RoomPlayerState> states)
    {
        foreach (var state in states)
        {
            if (
                _cards.TryGetValue(state.Key, out var item)
                && item.Panel.Parent == _table
                && (_table.GetRow(item.Panel) != (state.Ally ? 0 : 1) || _table.GetColumn(item.Panel) != state.Column)
            )
            {
                _table.Controls.Remove(item.Panel);
            }
        }
    }

    private static (BorderPanel Panel, PlayerCardControl Card, long Revision) CreateCardSlot(RoomPlayerState state)
    {
        var panel = new BorderPanel
        {
            Tag = state.Ally,
            BorderColor = Color.FromArgb(221, 230, 240),
            BorderWidth = 1,
            Padding = new Padding(2),
            Dock = DockStyle.Fill,
            Margin = new Padding(5),
        };
        var card = new PlayerCardControl { Dock = DockStyle.Fill, Margin = Padding.Empty };
        panel.Controls.Add(card);
        return (panel, card, -1);
    }

    private void ApplyState(PlayerCardControl card, RoomPlayerState state)
    {
        long sid = state.Player.Value<long?>("summonerId") ?? 0;
        int champion = state.Player.Value<int?>("championId") ?? 0;
        string puuid = state.Player.Value<string>("puuid") ?? "";
        var player = state.Info?.Player;
        var displayInfo =
            _filterCurrentChampion && state.Info != null ? state.Info.FilterByChampion(champion) : state.Info;
        string name = player?.GameName ?? (state.CanRetry ? "战绩读取失败" : "加载中…");
        card.SetPlayerInfo(
            name,
            player?.SoloRank ?? "",
            player?.FlexRank ?? "",
            player?.Avatar!,
            player?.IsPublic ?? "",
            displayInfo?.MatchItems ?? new(),
            player?.NameColor ?? Theme.Heading,
            sid,
            champion,
            puuid,
            player?.FullName
        );
        if (displayInfo != null)
        {
            card.SetRecentStatistics(displayInfo, _filterCurrentChampion);
            card.ListViewControl.SmallImageList = displayInfo.HeroIcons;
        }
        else
        {
            card.ClearRecentStatistics();
            card.ListViewControl.SmallImageList = null;
        }
        string status = state.Status;
        if (displayInfo != null && displayInfo.MatchItems.Count == 0 && status.Length == 0)
        {
            if (_filterCurrentChampion && state.Info!.MatchItems.Count > 0)
            {
                status = champion > 0 ? "近期战绩中未玩过当前英雄" : "尚未选择英雄，暂无法按当前英雄筛选";
            }
            else
            {
                status =
                    state.Player.Value<bool?>("__roomSelectionOnly") == true ? "客户端未提供玩家资料，战绩不可用"
                    : player?.GameName?.Contains("隐藏") == true ? "该玩家未公开战绩"
                    : "当前模式暂无战绩";
            }
        }

        card.SetHistoryLoadStatus(
            status,
            state.Info == null && !state.CanRetry,
            state.CanRetry,
            () => RetryRequested?.Invoke(state.Key, state.Generation)
        );
    }
}
