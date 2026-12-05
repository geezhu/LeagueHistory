using System.Diagnostics;
using League.Models;
using League.Services;

namespace League.Managers;

internal sealed partial class LoadingOverlayManager
{
    // Mayhem's augments have ids from 1000; Arena's below share some names and have no Mayhem statistics.
    private const int FirstMayhemAugment = 1000;

    // Where the last scan found the names, tried first on frames of the same size.
    private AugmentCardLayout? _augmentLayout;
    private bool _readingAugmentScan;

    private async Task ReadAugmentScanCommand()
    {
        if (_disposed || _readingAugmentScan)
        {
            return;
        }

        bool enabled =
            UseGameBar
            && (_owner.GetAppConfig()?.EnableLoadingOverlay ?? true)
            && _phase == "InProgress"
            && Environment.TickCount64 - _lastPhaseRead < 15000
            && _roster?.Queue is 2400 or 3270;
        _readingAugmentScan = true;
        try
        {
            await _gameBar.PollAugmentScanAsync(enabled, ScanAugmentsAsync, _life.Token);
        }
        catch (OperationCanceledException)
        {
            // Stopping the manager ends polling; the widget times its request out by itself.
        }
        finally
        {
            _readingAugmentScan = false;
        }
    }

    // Runs on the thread pool for one widget request. Every failure becomes a short reason the widget shows.
    private async Task<AugmentScanResult> ScanAugmentsAsync(CancellationToken token)
    {
        var names = (Resources?.Augments.All ?? [])
            .Where(augment => augment.Id >= FirstMayhemAugment)
            .Select(augment => (augment.Id, augment.Name))
            .ToArray();
        if (names.Length == 0)
        {
            return AugmentScanResult.Failed("海克斯名单尚未加载，请稍后重试。");
        }

        var recognizer = WindowsTextRecognizer.TryCreate();
        if (recognizer == null)
        {
            return AugmentScanResult.Failed(
                "系统缺少简体中文文字识别：请在 Windows「设置 → 时间和语言 → 语言」添加中文。"
            );
        }

        var watch = Stopwatch.StartNew();
        try
        {
            using var frame = await GameWindowCapture.CaptureAsync(GameWindowCapture.FindGameWindow(), token);
            if (frame == null)
            {
                return AugmentScanResult.Failed("没有找到游戏窗口，或游戏已最小化。");
            }

            var matcher = new AugmentNameMatcher(names);
            var read = await new AugmentOfferReader(recognizer, matcher).ReadAsync(frame, _augmentLayout, true, token);
            AppLog.Shared.Info(
                LogCategory.Ui,
                $"海克斯识别：{read.Outcome}，{(read.FullFrame ? "整屏" : "名字条")}，"
                    + $"{frame.Width}×{frame.Height}，{watch.ElapsedMilliseconds} 毫秒"
            );
            if (read.Outcome == AugmentOfferOutcome.Recognized)
            {
                _augmentLayout = read.Layout;
                int selfChampion = _roster?.Players.FirstOrDefault(p => p.Self)?.ChampionId ?? 0;
                if (selfChampion > 0)
                {
                    PrefetchAugments([selfChampion]);
                }

                return AugmentScanResult.Found(read.Cards);
            }

            if (read.Outcome == AugmentOfferOutcome.Unreadable)
            {
                // Cards were on screen but not all read: forget the layout, so the next scan starts from the default.
                _augmentLayout = null;
                return AugmentScanResult.Failed("没有看清三张海克斯，请重新识别。");
            }

            // No choice on screen: the augments shown in chat instead, teammates' own and enemies' pointed at.
            var picks = await new AugmentChatReader(recognizer, matcher).ReadAsync(
                frame,
                Teammates(),
                Enemies(),
                token
            );
            AppLog.Shared.Info(
                LogCategory.Ui,
                $"海克斯识别（聊天）：{picks.Count} 条，{watch.ElapsedMilliseconds} 毫秒"
            );
            if (picks.Count > 0)
            {
                PrefetchAugments(picks.Select(pick => pick.Champion.ChampionId).Where(id => id > 0).Distinct());
                return AugmentScanResult.FoundInChat(picks);
            }

            return AugmentScanResult.Failed("没有海克斯三选一，聊天里也没有认出展示海克斯的消息。");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            AppLog.Shared.Warn(LogCategory.Ui, "海克斯识别截图或识别失败", e);
            return AugmentScanResult.Failed("截图或识别失败，请重试。");
        }
    }

    // Warms the arammeta detail cache in display order right after recognition so clicking send hits memory.
    private void PrefetchAugments(IEnumerable<int> championIds)
    {
        int[] ids = championIds.ToArray();
        if (ids.Length == 0 || _disposed || _life.IsCancellationRequested)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            foreach (int id in ids)
            {
                if (_disposed || _life.IsCancellationRequested)
                {
                    return;
                }

                try
                {
                    await _championDetails.PrefetchAugmentsAsync(id, _life.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (Exception e)
                {
                    AppLog.Shared.Warn(LogCategory.Data, "后台预热海克斯胜率失败", e);
                }
            }
        });
    }

    // The own team holds the widget's first five slots and the other team the last five; the chat names champions as
    // the client does.
    private AugmentChatChampion[] Teammates() => Seats(0);

    private AugmentChatChampion[] Enemies() => Seats(5);

    private AugmentChatChampion[] Seats(int first) =>
        GameBarBridge
            .Slots(_roster)
            .Select((player, slot) => (player, slot))
            .Skip(first)
            .Take(5)
            .Where(seat => seat.player?.ChampionId > 0)
            .Select(seat => new AugmentChatChampion(
                seat.slot,
                seat.player!.ChampionId,
                Champion(seat.player.ChampionId)
            ))
            .ToArray();
}
