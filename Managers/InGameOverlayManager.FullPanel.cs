using System.Runtime.InteropServices;
using League.Controls;
using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Managers;

internal sealed partial class InGameOverlayManager
{
    private InGameFullPanelForm? _fullPanel;
    private OverlayChampionDetailView? _detailView;
    private OverlaySkillsStatsView? _skillsStatsView;
    private CancellationTokenSource? _detailCts;
    private int _selectedDetailSlot = -1;
    private LoadingPlayer? _selectedDetailPlayer;
    private bool _fullPanelOpen;

    private void InitializeFullPanel()
    {
        _drawer.ToggleFullPanelRequested += (_, _) => ToggleFullPanel();
    }

    private void ToggleFullPanel()
    {
        if (_fullPanelOpen)
        {
            _fullPanelOpen = false;
            if (_fullPanel is { Visible: true })
            {
                _fullPanel.SetTemporaryActivation(false);
                _fullPanel.Hide();
            }
        }
        else
        {
            _drawerOpen = false;
            if (_drawer.Visible)
            {
                _drawer.Hide();
            }

            _fullPanelOpen = true;
            EnsureDefaultPlayerSelected();
        }

        SyncWindowVisibility();
    }

    private void CollapseFullPanelToDrawer()
    {
        _fullPanelOpen = false;
        if (_fullPanel is { Visible: true })
        {
            _fullPanel.SetTemporaryActivation(false);
            _fullPanel.Hide();
        }

        _drawerOpen = true;
        SyncWindowVisibility();
    }

    private void EnsureDefaultPlayerSelected()
    {
        if (_selectedDetailSlot >= 0 && _selectedDetailPlayer != null)
        {
            return;
        }

        var seats = GameBarBridge.Slots(_sharedSnapshot.Roster);
        int slot = Array.FindIndex(seats, p => p is { Self: true, ChampionId: > 0 });
        if (slot < 0)
        {
            slot = Array.FindIndex(seats, p => p is { ChampionId: > 0 });
        }

        if (slot >= 0 && seats[slot] is { } player)
        {
            EnsureFullPanel();
            OnFullPanelPlayerSelected(slot, player);
        }
    }

    private InGameFullPanelForm EnsureFullPanel()
    {
        if (_fullPanel != null)
        {
            return _fullPanel;
        }

        _fullPanel = new InGameFullPanelForm(ResolveSharedChampionName);
        _detailView = new OverlayChampionDetailView(ResolveSharedChampionName);
        _detailView.RespawnMarkToggled += OnRespawnMarkToggled;
        _detailView.SendChampionRequested += OnSendSingleChampionRequested;
        _detailView.SearchFocusChanged += OnDetailSearchFocusChanged;
        _skillsStatsView = new OverlaySkillsStatsView();
        _skillsStatsView.AugmentUpserted += selection =>
        {
            _loadingOverlay?.UpsertAugmentSelection(selection);
            PublishFullPanelState();
        };
        _skillsStatsView.AugmentRemoved += (playerKey, augment) =>
        {
            _loadingOverlay?.RemoveAugmentSelection(playerKey, augment);
            PublishFullPanelState();
        };
        _skillsStatsView.UltimateHasteChanged += (playerKey, haste) =>
        {
            _loadingOverlay?.SetUltimateHaste(playerKey, haste);
            PublishFullPanelState();
        };
        _detailView.SkillsHost.Controls.Clear();
        _detailView.SkillsHost.Controls.Add(_skillsStatsView);
        _fullPanel.DetailHost.Controls.Add(_detailView);

        _fullPanel.CollapseToDrawerRequested += (_, _) => CollapseFullPanelToDrawer();
        _fullPanel.CloseRequested += (_, _) =>
        {
            _fullPanelOpen = false;
            _fullPanel.SetTemporaryActivation(false);
            _fullPanel.Hide();
        };
        _fullPanel.QuickChatRequested += (kind, scope) => _ = SendQuickChatAsync(kind, scope);
        _fullPanel.SoundSettingChanged += OnSoundSettingChanged;
        _fullPanel.VoiceToggleRequested += (_, _) => ToggleOverlayVoice();
        _fullPanel.VoiceSendRequested += (_, _) => _ = SendRecognizedVoiceAsync();
        _fullPanel.AllySummonerClicked += OnAllySummonerClicked;
        _fullPanel.AllySummonerRightClicked += OnAllySummonerRightClicked;
        _fullPanel.PlayerSelected += OnFullPanelPlayerSelected;
        return _fullPanel;
    }

    private string ResolveSharedChampionName(int championId) =>
        _loadingOverlay?.ResolveChampionName(championId)
        ?? _resources.GetChampionById(championId)?.Name
        ?? (championId > 0 ? $"英雄 {championId}" : "英雄待确认");

    private void OnAllySummonerClicked(string playerKey, int slot)
    {
        _loadingOverlay?.ToggleAllySummonerTimer(playerKey, slot, EstimatedGameTime);
        PublishFullPanelState();
    }

    private void OnAllySummonerRightClicked(string playerKey, int slot)
    {
        if (_loadingOverlay == null)
        {
            return;
        }

        if (!_loadingOverlay.TryBuildAllySummonerChatMessage(playerKey, slot, out string message, out string error))
        {
            UpdateChatStatus(error);
            PublishFullPanelState();
            return;
        }

        _ = SendChatLinesAsync([message], "我方召唤师技能计时");
    }

    private void OnRespawnMarkToggled(int slot)
    {
        _loadingOverlay?.ToggleRespawnMark(slot);
        PublishFullPanelState();
    }

    private void OnDetailSearchFocusChanged(bool active)
    {
        if (_fullPanel == null || _fullPanel.IsDisposed)
        {
            return;
        }

        _fullPanel.SetTemporaryActivation(active);
        if (!active)
        {
            IntPtr gameWindow = GameWindowCapture.FindGameWindow();
            if (gameWindow != IntPtr.Zero)
            {
                SetForegroundWindow(gameWindow);
            }
        }
    }

    private void OnSendSingleChampionRequested(int slot, LoadingPlayer player)
    {
        string champ = ResolveSharedChampionName(player.ChampionId);
        var tier = _sharedSnapshot.Ranks.GetValueOrDefault(player.Key);
        string text =
            tier != null
                ? $"【英雄统计】{champ} {tier.Tier} {tier.Rate}（{tier.Note}）"
                : $"【英雄统计】{champ} 暂无梯队统计。";
        _ = SendChatLinesAsync([text], champ);
    }

    private void OnFullPanelPlayerSelected(int slot, LoadingPlayer player)
    {
        if (_fullPanel == null || _detailView == null)
        {
            return;
        }

        _selectedDetailSlot = slot;
        _selectedDetailPlayer = player;
        _fullPanel.SelectTab(0);
        _detailView.ApplyContext(_sharedSnapshot, slot);
        _skillsStatsView?.ApplyPlayer(_sharedSnapshot, player, EstimatedGameTime);
        _detailView.ApplyDetailPayload(null);
        PublishFullPanelState();
        _ = LoadDetailForPlayerAsync(player);
    }

    private async Task LoadDetailForPlayerAsync(LoadingPlayer player)
    {
        if (_detailCts != null)
        {
            await _detailCts.CancelAsync();
            _detailCts.Dispose();
            _detailCts = null;
        }
        if (_loadingOverlay == null || _disposed)
        {
            return;
        }

        var cts = CancellationTokenSource.CreateLinkedTokenSource(_life.Token);
        cts.CancelAfter(TimeSpan.FromSeconds(45));
        _detailCts = cts;
        try
        {
            void OnProgress(JObject payload) => ApplyDetailOnUi(player, payload, cts.Token);
            var finalData = await _loadingOverlay.LoadChampionDetailForOverlayAsync(player, OnProgress, cts.Token);
            if (finalData != null)
            {
                ApplyDetailOnUi(player, finalData, cts.Token);
            }
        }
        catch (OperationCanceledException)
        {
            // Switched to another champion or shutting down.
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Ui, "局内完整面板读取英雄详情失败", ex);
        }
    }

    private void ApplyDetailOnUi(LoadingPlayer player, JObject payload, CancellationToken token)
    {
        if (_disposed || token.IsCancellationRequested || _detailView == null || _detailView.IsDisposed)
        {
            return;
        }

        void Update()
        {
            if (_disposed || token.IsCancellationRequested || _detailView.IsDisposed)
            {
                return;
            }

            if (_selectedDetailPlayer?.Key == player.Key)
            {
                _detailView.ApplyDetailPayload(payload);
            }
        }

        if (_owner.InvokeRequired)
        {
            try
            {
                _owner.BeginInvoke(Update);
            }
            catch (ObjectDisposedException)
            {
                // Shutting down.
            }
        }
        else
        {
            Update();
        }
    }

    private void SyncFullPanelVisibility(Rectangle gameBounds)
    {
        if (!_fullPanelOpen)
        {
            if (_fullPanel is { Visible: true })
            {
                _fullPanel.Hide();
            }

            return;
        }

        var panel = EnsureFullPanel();
        panel.SetDragBounds(gameBounds);
        if (!panel.Visible)
        {
            if (!panel.IsDragging)
            {
                var placed = InGameOverlayLayout.FullPanelPlacement(gameBounds, panel.Size);
                if (!placed.IsEmpty)
                {
                    panel.Bounds = placed;
                }
            }

            PublishFullPanelState();
            panel.Show();
        }
    }

    private void RefreshFullPanelCountdowns()
    {
        if (_disposed || _fullPanel == null || _fullPanel.IsDisposed || !_fullPanelOpen || !_fullPanel.Visible)
        {
            return;
        }

        _fullPanel.ApplyCountdowns(_sharedSnapshot, EstimatedGameTime, _selectedDetailSlot);
    }

    private void PublishFullPanelState()
    {
        if (_disposed || _fullPanel == null || _fullPanel.IsDisposed || !_fullPanelOpen)
        {
            return;
        }

        EnsureDefaultPlayerSelected();
        _fullPanel.ApplySnapshot(
            _sharedSnapshot,
            EstimatedGameTime,
            _voiceState,
            _state.ChatStatus,
            _selectedDetailSlot
        );
        if (_detailView != null && _selectedDetailSlot >= 0)
        {
            _detailView.ApplyContext(_sharedSnapshot, _selectedDetailSlot);
            _skillsStatsView?.ApplyPlayer(_sharedSnapshot, _selectedDetailPlayer, EstimatedGameTime);
        }
    }

    private void DisposeFullPanelResources()
    {
        _detailCts?.Cancel();
        _detailCts?.Dispose();
        _detailCts = null;
        _fullPanel?.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);
}
