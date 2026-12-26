using League.Controls;
using League.Models;
using League.Services;

namespace League.Managers;

internal sealed partial class InGameOverlayManager
{
    private InGameFullPanelForm? _fullPanel;
    private bool _fullPanelOpen;

    private void InitializeFullPanel()
    {
        _drawer.ToggleFullPanelRequested += (_, _) => ToggleFullPanel();
    }

    private void ToggleFullPanel()
    {
        _fullPanelOpen = !_fullPanelOpen;
        if (!_fullPanelOpen && _fullPanel is { Visible: true })
        {
            _fullPanel.Hide();
        }

        SyncWindowVisibility();
    }

    private InGameFullPanelForm EnsureFullPanel()
    {
        if (_fullPanel != null)
        {
            return _fullPanel;
        }

        _fullPanel = new InGameFullPanelForm(ResolveSharedChampionName);
        _fullPanel.CloseRequested += (_, _) =>
        {
            _fullPanelOpen = false;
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

    private void OnFullPanelPlayerSelected(int slot, LoadingPlayer player)
    {
        if (_fullPanel == null)
        {
            return;
        }

        _fullPanel.SetDetailTabVisible(true, ResolveSharedChampionName(player.ChampionId));
        _fullPanel.SelectTab(4);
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
        if (!panel.Visible && !panel.IsDragging)
        {
            var placed = InGameOverlayLayout.FullPanelPlacement(gameBounds, panel.Size);
            if (!placed.IsEmpty)
            {
                panel.Bounds = placed;
            }
        }

        PublishFullPanelState();
        if (!panel.Visible)
        {
            panel.Show();
        }
    }

    private void PublishFullPanelState()
    {
        if (_disposed || _fullPanel == null || _fullPanel.IsDisposed || !_fullPanelOpen)
        {
            return;
        }

        _fullPanel.ApplySnapshot(_sharedSnapshot, EstimatedGameTime, _voiceState, _state.ChatStatus);
    }
}
