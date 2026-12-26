using System.Diagnostics;
using League.Models;
using League.Services;

namespace League.Managers;

internal sealed partial class InGameOverlayManager
{
    private async Task PrefetchChampionAugmentsAsync(int championId)
    {
        try
        {
            var page = await _aramMeta.GetAsync(championId, false, _life.Token).ConfigureAwait(false);
            if (!_disposed && !_life.IsCancellationRequested)
            {
                _cachedMetaPage = page;
                _cachedMetaChampionId = championId;
            }
        }
        catch (OperationCanceledException)
        {
            // Shutdown.
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Data, "局内浮窗预热海克斯胜率失败", ex);
        }
    }

    private async Task WatchAugmentsAsync()
    {
        if (_disposed || _scanning || _watching || !Enabled)
        {
            return;
        }

        if (!_state.IsMayhem && !_augmentWatcher.HasActiveBadges)
        {
            return;
        }

        IntPtr gameWindow = GameWindowCapture.FindGameWindow();
        if (
            gameWindow == IntPtr.Zero
            || !IsGameOrOverlayForeground(gameWindow)
            || !ClientWindowTracker.TryGetClientArea(gameWindow, out var gameBounds)
        )
        {
            return;
        }

        _watching = true;
        int championId = _state.ChampionId;
        var layout = _augmentLayout;
        try
        {
            var result = await Task.Run(
                () => RunStripWatchAsync(gameBounds, championId, layout, _life.Token),
                _life.Token
            );
            if (_disposed || _life.IsCancellationRequested || _scanning)
            {
                return;
            }

            if (result.Layout != null)
            {
                _augmentLayout = result.Layout;
            }

            var action = _augmentWatcher.Apply(result.Outcome, result.Badges);
            if (action == AugmentWatchAction.ShowOrUpdate)
            {
                _activeBadgeFrame = result.FrameSize;
                _state = _state with
                {
                    ScanStatus = $"已自动识别 {result.Badges.Count} 张强化，选完或刷新后自动更新。",
                    LastAugments = result.Badges,
                };
                PublishDrawerState();
                SyncWindowVisibility();
            }
            else if (action == AugmentWatchAction.Clear)
            {
                ClearActiveBadges("强化卡片已关闭，贴片已自动清除。");
            }
        }
        catch (OperationCanceledException)
        {
            // Disposing.
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Ui, "局内浮窗自动检测海克斯失败", ex);
        }
        finally
        {
            _watching = false;
        }
    }

    private async Task ScanAugmentsAsync()
    {
        if (_disposed || _scanning)
        {
            return;
        }

        _scanning = true;
        _state = _state with { Scanning = true, ScanStatus = "正在识别屏幕上的海克斯强化…" };
        PublishDrawerState();
        SyncWindowVisibility();

        try
        {
            var result = await Task.Run(() => RunAugmentScanAsync(_life.Token), _life.Token);
            if (_disposed || _life.IsCancellationRequested)
            {
                return;
            }

            if (result.Badges.Count > 0)
            {
                _augmentWatcher.Apply(AugmentOfferOutcome.Recognized, result.Badges);
                _activeBadgeFrame = result.FrameSize;
                _state = _state with
                {
                    Scanning = false,
                    ScanStatus = $"已识别 {result.Badges.Count} 张强化，卡片关闭后自动清除。",
                    LastAugments = result.Badges,
                };
            }
            else
            {
                if (_augmentWatcher.HasActiveBadges)
                {
                    _augmentWatcher.Clear();
                }

                _state = _state with { Scanning = false, ScanStatus = result.Message };
            }
        }
        catch (OperationCanceledException)
        {
            // Disposing.
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Ui, "局内浮窗海克斯识别失败", ex);
            _state = _state with { Scanning = false, ScanStatus = "海克斯识别失败，请确认游戏为无边框模式后重试。" };
        }
        finally
        {
            _scanning = false;
            if (!_disposed)
            {
                PublishDrawerState();
                SyncWindowVisibility();
            }
        }
    }

    private async Task<(
        AugmentOfferOutcome Outcome,
        IReadOnlyList<InGameAugmentBadge> Badges,
        Size FrameSize,
        AugmentCardLayout? Layout
    )> RunStripWatchAsync(Rectangle gameBounds, int championId, AugmentCardLayout? layout, CancellationToken token)
    {
        var matcher = GetOrBuildMatcher();
        var recognizer = GetOrCreateRecognizer();
        if (matcher == null || recognizer == null)
        {
            return (AugmentOfferOutcome.NoCards, Array.Empty<InGameAugmentBadge>(), Size.Empty, null);
        }

        using var frame = CaptureBorderlessFrame(gameBounds);
        if (frame == null)
        {
            return (AugmentOfferOutcome.NoCards, Array.Empty<InGameAugmentBadge>(), Size.Empty, null);
        }

        var read = await new AugmentOfferReader(recognizer, matcher).ReadAsync(frame, layout, false, token);
        if (read.Outcome != AugmentOfferOutcome.Recognized || read.Layout == null || read.Cards.Count == 0)
        {
            return (read.Outcome, Array.Empty<InGameAugmentBadge>(), frame.Size, null);
        }

        var stats = await LoadAugmentStatsAsync(championId, token);
        var badges = BuildAugmentBadges(read.Cards, read.Layout, stats);
        return (AugmentOfferOutcome.Recognized, badges, frame.Size, read.Layout);
    }

    private async Task<(IReadOnlyList<InGameAugmentBadge> Badges, Size FrameSize, string Message)> RunAugmentScanAsync(
        CancellationToken token
    )
    {
        var matcher = GetOrBuildMatcher();
        if (matcher == null)
        {
            return (Array.Empty<InGameAugmentBadge>(), Size.Empty, "海克斯名单尚未加载，请稍后重试。");
        }

        var recognizer = GetOrCreateRecognizer();
        if (recognizer == null)
        {
            return (
                Array.Empty<InGameAugmentBadge>(),
                Size.Empty,
                "系统缺少简体中文 OCR 语言包，请在 Windows 设置中添加中文。"
            );
        }

        IntPtr gameWindow = GameWindowCapture.FindGameWindow();
        using var frame =
            (ClientWindowTracker.TryGetClientArea(gameWindow, out var bounds) ? CaptureBorderlessFrame(bounds) : null)
            ?? await GameWindowCapture.CaptureAsync(gameWindow, token);
        if (frame == null)
        {
            return (Array.Empty<InGameAugmentBadge>(), Size.Empty, "未捕获到游戏画面，请确认游戏未最小化。");
        }

        var watch = Stopwatch.StartNew();
        var read = await new AugmentOfferReader(recognizer, matcher).ReadAsync(frame, _augmentLayout, true, token);
        AppLog.Shared.Info(
            LogCategory.Ui,
            $"局内浮窗海克斯识别：{read.Outcome}，{frame.Width}×{frame.Height}，{watch.ElapsedMilliseconds}ms"
        );
        if (read.Outcome != AugmentOfferOutcome.Recognized || read.Layout == null || read.Cards.Count == 0)
        {
            if (read.Outcome == AugmentOfferOutcome.Unreadable)
            {
                _augmentLayout = null;
                return (Array.Empty<InGameAugmentBadge>(), Size.Empty, "未看清海克斯卡片名称，请重试。");
            }

            // Fallback: read teammate / enemy augments shared in the bottom-left chat box.
            var (allies, enemies) = BuildChatAugmentCandidates();
            if (allies.Length > 0 || enemies.Length > 0)
            {
                var picks = await new AugmentChatReader(recognizer, matcher).ReadAsync(frame, allies, enemies, token);
                if (picks.Count > 0)
                {
                    int added = _chatAugments.AddPicks(picks);
                    string summary = added > 0
                        ? $"已从聊天区识别 {picks.Count} 条海克斯（新增 {added} 条），可在浮窗点击发送。"
                        : $"聊天区识别到 {picks.Count} 条海克斯（已在列表中）。";
                    return (Array.Empty<InGameAugmentBadge>(), Size.Empty, summary);
                }
            }

            return (Array.Empty<InGameAugmentBadge>(), Size.Empty, "未检测到海克斯三选一，聊天区也未识别到海克斯。");
        }

        _augmentLayout = read.Layout;
        var stats = await LoadAugmentStatsAsync(_state.ChampionId, token);
        var badges = BuildAugmentBadges(read.Cards, read.Layout, stats);
        return (badges, frame.Size, string.Empty);
    }

    private async Task<Dictionary<int, AramMetaRecommendation>> LoadAugmentStatsAsync(
        int championId,
        CancellationToken token
    )
    {
        var map = new Dictionary<int, AramMetaRecommendation>();
        if (championId <= 0)
        {
            return map;
        }

        try
        {
            var page = await _aramMeta.GetAsync(championId, false, token);
            _cachedMetaPage = page;
            _cachedMetaChampionId = championId;
            foreach (string category in new[] { "kPrismatic", "kGold", "kSilver" })
            {
                foreach (var row in AramMetaRecommendation.Read(page, championId, category))
                {
                    if (row.Ids.Length > 0 && !map.ContainsKey(row.Ids[0]))
                    {
                        map[row.Ids[0]] = row;
                    }
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            AppLog.Shared.Warn(LogCategory.Data, "读取海克斯胜率统计失败", ex);
        }

        return map;
    }

    private static IReadOnlyList<InGameAugmentBadge> BuildAugmentBadges(
        IReadOnlyList<AugmentNameMatch> cards,
        AugmentCardLayout layout,
        IReadOnlyDictionary<int, AramMetaRecommendation> stats
    )
    {
        int count = Math.Min(cards.Count, layout.Names.Length);
        double bestWinRate = -1;
        int bestIndex = -1;
        for (int i = 0; i < count; i++)
        {
            if (stats.TryGetValue(cards[i].Id, out var row) && row.WinRate is double wr && wr > bestWinRate)
            {
                bestWinRate = wr;
                bestIndex = i;
            }
        }

        var result = new List<InGameAugmentBadge>(count);
        for (int i = 0; i < count; i++)
        {
            stats.TryGetValue(cards[i].Id, out var row);
            result.Add(
                new InGameAugmentBadge(
                    cards[i].Id,
                    cards[i].Name,
                    row?.WinRate,
                    row?.PickRate,
                    row?.Games,
                    i == bestIndex && bestWinRate > 0,
                    layout.Names[i]
                )
            );
        }

        return result;
    }

    private ITextRecognizer? GetOrCreateRecognizer()
    {
        if (!_recognizerChecked)
        {
            _recognizer = WindowsTextRecognizer.TryCreate();
            _recognizerChecked = true;
        }

        return _recognizer;
    }

    private AugmentNameMatcher? GetOrBuildMatcher()
    {
        var all = _resources.Augments.All;
        if (all.Count == 0)
        {
            return null;
        }

        if (_matcher != null && _matcherCount == all.Count)
        {
            return _matcher;
        }

        var names = all.Where(augment => augment.Id >= FirstMayhemAugment)
            .Select(augment => (augment.Id, augment.Name))
            .ToArray();
        if (names.Length == 0)
        {
            return null;
        }

        _matcher = new AugmentNameMatcher(names);
        _matcherCount = all.Count;
        return _matcher;
    }

    // BitBlt from the desktop DC works in borderless windowed mode without triggering the Windows 11 yellow border.
    private static Bitmap? CaptureBorderlessFrame(Rectangle bounds)
    {
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return null;
        }

        var bitmap = new Bitmap(bounds.Width, bounds.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        try
        {
            using var graphics = Graphics.FromImage(bitmap);
            graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size, CopyPixelOperation.SourceCopy);
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            return null;
        }
    }

    private (AugmentChatChampion[] Allies, AugmentChatChampion[] Enemies) BuildChatAugmentCandidates()
    {
        var roster = _sharedSnapshot.Roster;
        if (roster == null)
        {
            return ([], []);
        }

        var slots = GameBarBridge.Slots(roster);
        AugmentChatChampion[] SelectRange(int start) =>
            slots
                .Select((player, slot) => (player, slot))
                .Skip(start)
                .Take(5)
                .Where(seat => seat.player?.ChampionId > 0)
                .Select(seat => new AugmentChatChampion(
                    seat.slot,
                    seat.player!.ChampionId,
                    _loadingOverlay?.ResolveChampionName(seat.player.ChampionId)
                        ?? _resources.GetChampionById(seat.player.ChampionId)?.Name
                        ?? $"英雄 {seat.player.ChampionId}"
                ))
                .ToArray();

        return (SelectRange(0), SelectRange(5));
    }
}
