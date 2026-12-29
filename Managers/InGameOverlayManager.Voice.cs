using League.Models;
using League.Services;

namespace League.Managers;

internal sealed partial class InGameOverlayManager
{
    private readonly InGameOverlayVoiceController _voice = new();
    private readonly InGameChatAugmentLog _chatAugments = new();
    private OverlayVoiceSnapshot _voiceState = OverlayVoiceSnapshot.Empty;

    private void InitializeVoiceAndWaveStrip()
    {
        _voice.StateChanged += OnVoiceStateChanged;
        _waveStrip.CloseRequested += (_, _) => SetWaveStripEnabled(false);
        _waveStrip.CollapsedChanged += OnWaveStripCollapsedChanged;
        _waveStrip.OpacityChanged += OnWaveStripOpacityChanged;
        _waveStrip.PositionCommitted += OnWaveStripPositionCommitted;
        _waveStrip.VoiceToggleRequested += (_, _) => ToggleOverlayVoice();
        _waveStrip.VoiceSendRequested += (_, _) => _ = SendRecognizedVoiceAsync();
        _waveStrip.AugmentScanRequested += (_, _) => _ = ScanAugmentsAsync();
        _waveStrip.ChatAugmentCycleRequested += (_, _) => CycleChatAugment();

        _drawer.ToggleWaveStripRequested += (_, _) => ToggleWaveStrip();
        _drawer.VoiceToggleRequested += (_, _) => ToggleOverlayVoice();
        _drawer.SoundSettingChanged += OnSoundSettingChanged;
        _drawer.ChatAugmentCycleRequested += (_, _) => CycleChatAugment();
        _drawer.ChatAugmentSendRequested += (_, _) => _ = SendChatAugmentsAsync();
    }

    private bool WaveStripEnabled => _owner.GetAppConfig()?.EnableInGameWaveStrip ?? false;

    private void ToggleWaveStrip() => SetWaveStripEnabled(!WaveStripEnabled);

    private void SetWaveStripEnabled(bool enabled)
    {
        var config = _owner.GetAppConfig();
        if (config != null)
        {
            config.EnableInGameWaveStrip = enabled;
            _owner.SaveAppConfig();
        }

        if (!enabled && _waveStrip.Visible)
        {
            _waveStrip.Hide();
        }

        PublishWaveStripState();
        SyncWindowVisibility();
    }

    private void OnWaveStripCollapsedChanged(bool collapsed)
    {
        var config = _owner.GetAppConfig();
        if (config != null)
        {
            config.InGameWaveStripCollapsed = collapsed;
            _owner.SaveAppConfig();
        }
    }

    private void OnWaveStripOpacityChanged(int opacity)
    {
        var config = _owner.GetAppConfig();
        if (config != null)
        {
            config.InGameWaveStripOpacity = opacity;
            _owner.SaveAppConfig();
        }
    }

    private void OnWaveStripPositionCommitted(Rectangle stripBounds)
    {
        if (_lastGameBounds.IsEmpty)
        {
            return;
        }

        var (relX, relY) = InGameOverlayLayout.RelativeStripPosition(_lastGameBounds, stripBounds);
        var config = _owner.GetAppConfig();
        if (config != null)
        {
            config.InGameWaveStripX = relX;
            config.InGameWaveStripY = relY;
            _owner.SaveAppConfig();
        }
    }

    private void SyncWaveStripVisibility(Rectangle gameBounds)
    {
        if (!WaveStripEnabled)
        {
            if (_waveStrip.Visible)
            {
                _waveStrip.Hide();
            }

            return;
        }

        var config = _owner.GetAppConfig();
        bool collapsed = config?.InGameWaveStripCollapsed ?? false;
        int opacity = config?.InGameWaveStripOpacity ?? 82;
        double relX = config?.InGameWaveStripX ?? 0.50;
        double relY = config?.InGameWaveStripY ?? 0.02;

        _waveStrip.Configure(collapsed, opacity, gameBounds);
        var rect = InGameOverlayLayout.WaveStripPlacement(gameBounds, _waveStrip.Size, relX, relY);
        if (!rect.IsEmpty)
        {
            _waveStrip.PlaceAt(rect.Location);
        }

        PublishWaveStripState();
        if (!_waveStrip.Visible)
        {
            _waveStrip.Show();
        }
    }

    private void PublishWaveStripState()
    {
        if (_disposed || _waveStrip.IsDisposed)
        {
            return;
        }

        _waveStrip.ApplyState(
            _sharedSnapshot.LiveState?.Waves,
            EstimatedGameTime,
            _state.IsDead,
            _state.RespawnSeconds,
            _state.IsMayhem,
            _voiceState,
            _chatAugments.Current
        );
    }

    private void ToggleOverlayVoice()
    {
        if (_disposed || _sendingChat)
        {
            return;
        }

        _voice.StartOrStop();
    }

    private void OnVoiceStateChanged(OverlayVoiceSnapshot snapshot)
    {
        if (_disposed)
        {
            return;
        }

        void Apply()
        {
            if (_disposed)
            {
                return;
            }

            _voiceState = snapshot;
            if (!string.IsNullOrEmpty(snapshot.Status))
            {
                _state = _state with { ChatStatus = snapshot.Status };
            }

            PublishDrawerState();
            PublishWaveStripState();
        }

        if (_owner.InvokeRequired)
        {
            try
            {
                _owner.BeginInvoke(Apply);
            }
            catch (ObjectDisposedException)
            {
                // Shutting down.
            }
        }
        else
        {
            Apply();
        }
    }

    private async Task SendRecognizedVoiceAsync()
    {
        string text = InGameOverlayVoiceController.SanitizeChatText(_voice.Current.Text);
        if (string.IsNullOrEmpty(text))
        {
            UpdateChatStatus("未发送：暂无可发送的语音识别文字。");
            return;
        }

        string outgoing = ChatTextDecomposer.Shared.Transform(
            text,
            ChatDecomposeMode,
            ChatDecomposePreferenceStore.Shared
        );
        await SendChatLinesAsync([outgoing], "语音消息");
        _voice.ClearRecognizedText("语音消息已提交发送。");
    }

    private void OnSoundSettingChanged(ControlSettings settings, bool respawnSound)
    {
        _loadingOverlay?.UpdateSoundSettings(settings, respawnSound);
        PublishDrawerState();
    }

    private void CycleChatAugment()
    {
        if (_chatAugments.CycleNext() != null)
        {
            PublishDrawerState();
            PublishWaveStripState();
        }
    }

    private async Task SendChatAugmentsAsync()
    {
        var current = _chatAugments.Current;
        if (current == null)
        {
            UpdateChatStatus("未发送：暂无聊天区识别到的海克斯。");
            return;
        }

        var toSend = _chatAugments.GetAugmentsToSend(out _);
        if (toSend.Count == 0)
        {
            return;
        }

        try
        {
            var stats = await LoadAugmentStatsAsync(current.ChampionId, _life.Token);
            var badges = toSend
                .Select(item =>
                {
                    stats.TryGetValue(item.Id, out var stat);
                    return new InGameAugmentBadge(
                        item.Id,
                        item.Name,
                        stat?.WinRate,
                        stat?.PickRate,
                        stat?.Games,
                        false,
                        Rectangle.Empty
                    );
                })
                .ToArray();
            string message = InGameOverlayDrawerState.BuildAugmentsChatMessage(badges, current.DisplayPrefix);
            if (!string.IsNullOrWhiteSpace(message))
            {
                await SendChatLinesAsync([message], $"{current.DisplayPrefix}海克斯");
                _chatAugments.MarkSent(current.ChampionId, current.Enemy, toSend.Select(a => a.Id));
                PublishDrawerState();
                PublishWaveStripState();
            }
        }
        catch (OperationCanceledException)
        {
            // Disposing.
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Data, "局内浮窗发送聊天海克斯胜率失败", ex);
            UpdateChatStatus("未发送：读取该英雄海克斯胜率失败。");
        }
    }
}
