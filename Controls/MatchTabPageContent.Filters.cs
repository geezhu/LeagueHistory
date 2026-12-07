using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Controls;

public partial class MatchTabPageContent
{
    private readonly ComboBox _outcomeFilter = new() { DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly Button _selfFilter = new()
    {
        Text = "我",
        Dock = DockStyle.Right,
        Width = 38,
        Margin = new Padding(0, 0, 6, 0),
        Visible = false,
    };
    private readonly Label _filterScope = new()
    {
        AutoSize = false,
        Height = 40,
        Dock = DockStyle.Bottom,
    };
    private bool? _selectedWin;
    private bool _onlyWithSelf;
    private readonly OutcomePagerSlot _outcomePagers = new();

    private bool IsFilteredMode => _selectedWin.HasValue || _onlyWithSelf;

    private bool IsViewingOtherPlayer => MatchSelfPresence.IsViewingOtherPlayer(_puuid, FormMain.Globals.CurrentPuuid);

    private sealed record OutcomePageRequest(
        string Player,
        string Queue,
        bool? Win,
        bool OnlyWithSelf,
        string SelfPuuid,
        int Page,
        int Size
    );

    private async Task<JArray> LoadOutcomePage()
    {
        string selfPuuid = FormMain.Globals.CurrentPuuid ?? string.Empty;
        var request = new OutcomePageRequest(
            _puuid,
            _selectedQueueId,
            _selectedWin,
            _onlyWithSelf,
            selfPuuid,
            _currentPage,
            _pageSize
        );
        var pager = _outcomePagers.For(request.Player, request.Queue);
        Task<JArray> Fetch(int offset, int count) => FetchOutcomeRecordsAsync(request, offset, count);
        bool Matches(JObject record) =>
            (!request.Win.HasValue || MatchOutcomeFilter.GetWin(record, request.Player) == request.Win.Value)
            && (!request.OnlyWithSelf || MatchSelfPresence.ContainsPlayer(record, request.SelfPuuid));
        var result = await pager.LoadPage(request.Page, request.Size, Matches, Fetch);
        EnsureCurrentOutcomeRequest(request);
        int loadedPages = Math.Max(1, (int)Math.Ceiling(pager.Matches / (double)request.Size));
        TotalPages = pager.Exhausted ? loadedPages : Math.Max(loadedPages, request.Page + 1);
        if (request.Page > TotalPages)
        {
            _currentPage = TotalPages;
            request = request with { Page = TotalPages };
            result = await pager.LoadPage(request.Page, request.Size, Matches, Fetch);
            EnsureCurrentOutcomeRequest(request);
        }
        SafeInvoke(() =>
        {
            if (IsCurrentOutcomeRequest(request))
            {
                _filterScope.Text =
                    $"已检查 {pager.Scanned} 条，找到 {pager.Matches} 场\n第 {request.Page} 页 · "
                    + (pager.Exhausted ? "已查完可用范围（最多 200 条）" : "下一页继续查找");
            }
        });
        return result;
    }

    private async Task<JArray> FetchOutcomeRecordsAsync(OutcomePageRequest request, int offset, int count)
    {
        EnsureCurrentOutcomeRequest(request);
        var result = await LoadDataRequested(request.Player, offset, count, request.Queue);
        EnsureCurrentOutcomeRequest(request);
        return result;
    }

    private bool IsCurrentOutcomeRequest(OutcomePageRequest request) =>
        !_navigationClosing
        && !IsDisposed
        && !_disposed
        && _puuid == request.Player
        && _selectedQueueId == request.Queue
        && _selectedWin == request.Win
        && _onlyWithSelf == request.OnlyWithSelf
        && _currentPage == request.Page
        && _pageSize == request.Size;

    private void EnsureCurrentOutcomeRequest(OutcomePageRequest request)
    {
        if (!IsCurrentOutcomeRequest(request))
        {
            throw new OperationCanceledException("玩家或筛选条件已改变，丢弃旧的战绩请求。");
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SyncSelfFilterVisibility();
    }

    private void SyncSelfFilterVisibility()
    {
        bool show = IsViewingOtherPlayer;
        if (!show)
        {
            _onlyWithSelf = false;
        }

        // Never touch WinForms controls before the handle exists: InvokeRequired returns false on background
        // threads when IsHandleCreated is false, which would create a child HWND off the UI thread and deadlock.
        if (!IsHandleCreated)
        {
            return;
        }

        SafeInvoke(() =>
        {
            _selfFilter.Visible = show;
            ApplySelfFilterStyle();
        });
    }

    private void ApplySelfFilterStyle()
    {
        if (_onlyWithSelf)
        {
            _selfFilter.FlatStyle = FlatStyle.Flat;
            _selfFilter.BackColor = Theme.Accent;
            _selfFilter.ForeColor = Color.White;
            _selfFilter.FlatAppearance.BorderSize = 1;
            _selfFilter.FlatAppearance.BorderColor = Theme.Accent;
        }
        else
        {
            ButtonStyles.Secondary(_selfFilter);
        }
    }

    private async void OnSelfFilterClicked(object? sender, EventArgs e)
    {
        if (!IsViewingOtherPlayer || _navigationClosing)
        {
            return;
        }

        _onlyWithSelf = !_onlyWithSelf;
        ApplySelfFilterStyle();
        _currentPage = 1;
        if (string.IsNullOrEmpty(_puuid))
        {
            return;
        }

        try
        {
            await UpdateMatchesDisplay();
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Ui, "含我战绩筛选失败", ex);
        }
    }

    private async void OnOutcomeFilterChanged(object? sender, EventArgs e)
    {
        _selectedWin = _outcomeFilter.SelectedIndex switch
        {
            1 => true,
            2 => false,
            _ => null,
        };
        _currentPage = 1;
        if (string.IsNullOrEmpty(_puuid) || _navigationClosing)
        {
            return;
        }
        try
        {
            await UpdateMatchesDisplay();
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Ui, "战绩结果筛选失败", ex);
        }
    }
}
