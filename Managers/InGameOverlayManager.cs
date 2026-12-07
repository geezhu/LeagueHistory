using System.Diagnostics;
using System.Runtime.InteropServices;
using League.Clients;
using League.Controls;
using League.Infrastructure;
using League.Models;
using League.Services;

namespace League.Managers;

/// <summary>
/// Standalone borderless in-game overlay manager (floating orb, tactical drawer, and
/// click-through Hextech augment win-rate badges). Independent of Game Bar.
/// </summary>
internal sealed class InGameOverlayManager : IDisposable
{
    private const int FirstMayhemAugment = 1000;
    private const int HighGoldThreshold = 1800;

    private readonly FormMain _owner;
    private readonly ResourceLoading _resources;
    private readonly LiveMatchClient _live = new();
    private readonly AramMetaClient _aramMeta;
    private readonly InGameOverlayBallForm _ball = new();
    private readonly InGameOverlayDrawerForm _drawer = new();
    private readonly InGameAugmentOverlayForm _augmentOverlay = new();
    private readonly InGameAugmentWatcher _augmentWatcher = new();
    private readonly System.Windows.Forms.Timer _followTimer = new() { Interval = 300 };
    private readonly System.Windows.Forms.Timer _liveTimer = new() { Interval = 2000 };
    private readonly System.Windows.Forms.Timer _watchTimer = new() { Interval = 650 };
    private readonly CancellationTokenSource _life = new();

    private AugmentCardLayout? _augmentLayout;
    private ITextRecognizer? _recognizer;
    private bool _recognizerChecked;
    private AugmentNameMatcher? _matcher;
    private int _matcherCount;
    private InGameOverlayDrawerState _state = InGameOverlayDrawerState.Empty;
    private Size _activeBadgeFrame;
    private Rectangle _lastGameBounds;
    private bool _drawerOpen;
    private bool _pollingLive;
    private bool _scanning;
    private bool _watching;
    private bool _disposed;
    private int _prefetchedChampionId;

    public InGameOverlayManager(FormMain owner, ResourceLoading resources)
    {
        _owner = owner;
        _resources = resources;
        _aramMeta = new AramMetaClient(cacheLifetime: () =>
            TimeSpan.FromMinutes(Math.Clamp(_owner.GetAppConfig()?.AramMetaCacheMinutes ?? 1440, 1, 10080))
        );

        _ball.ToggleDrawerRequested += (_, _) => ToggleDrawer();
        _ball.ScanAugmentsRequested += (_, _) => _ = ScanAugmentsAsync();
        _ball.PositionCommitted += OnBallPositionCommitted;

        _drawer.ScanAugmentsRequested += (_, _) => _ = ScanAugmentsAsync();
        _drawer.ClearBadgesRequested += (_, _) => ClearActiveBadges();
        _drawer.CloseRequested += (_, _) => CloseDrawer();

        _followTimer.Tick += (_, _) => SyncWindowVisibility();
        _liveTimer.Tick += (_, _) => _ = PollLiveAsync();
        _watchTimer.Tick += (_, _) => _ = WatchAugmentsAsync();
        _followTimer.Start();
        _liveTimer.Start();
        _watchTimer.Start();
    }

    private bool Enabled => _owner.GetAppConfig()?.EnableInGameOverlay ?? true;

    private void ToggleDrawer()
    {
        _drawerOpen = !_drawerOpen;
        SyncWindowVisibility();
    }

    private void CloseDrawer()
    {
        if (!_drawerOpen)
        {
            return;
        }

        _drawerOpen = false;
        if (_drawer.Visible)
        {
            _drawer.Hide();
        }

        SyncWindowVisibility();
    }

    private void ClearActiveBadges(string? statusMessage = null)
    {
        _augmentWatcher.Clear();
        if (_augmentOverlay.Visible)
        {
            _augmentOverlay.Hide();
        }

        if (!string.IsNullOrEmpty(statusMessage))
        {
            _state = _state with { ScanStatus = statusMessage };
        }

        _drawer.ApplyState(_state, hasActiveBadges: false);
    }

    private void OnBallPositionCommitted(Rectangle ballBounds)
    {
        if (_lastGameBounds.IsEmpty)
        {
            return;
        }

        var (relX, relY) = InGameOverlayLayout.RelativeBallPosition(_lastGameBounds, ballBounds);
        var config = _owner.GetAppConfig();
        if (config != null)
        {
            config.InGameOverlayBallX = relX;
            config.InGameOverlayBallY = relY;
            _owner.SaveAppConfig();
        }

        if (_drawerOpen)
        {
            PositionDrawer(_lastGameBounds, ballBounds);
        }
    }

    private void SyncWindowVisibility()
    {
        if (_disposed)
        {
            return;
        }

        if (!Enabled)
        {
            HideAll();
            return;
        }

        IntPtr gameWindow = GameWindowCapture.FindGameWindow();
        if (gameWindow == IntPtr.Zero || !ClientWindowTracker.TryGetClientArea(gameWindow, out var gameBounds))
        {
            HideAll();
            return;
        }

        if (!IsGameOrOverlayForeground(gameWindow))
        {
            HideAll();
            return;
        }

        _lastGameBounds = gameBounds;
        var config = _owner.GetAppConfig();
        double relX = config?.InGameOverlayBallX ?? 0.96;
        double relY = config?.InGameOverlayBallY ?? 0.38;

        var ballRect = InGameOverlayLayout.BallPlacement(
            gameBounds,
            new Size(InGameOverlayBallForm.OrbDiameter, InGameOverlayBallForm.OrbDiameter),
            relX,
            relY
        );
        bool highlightGold = _state.IsDead || _state.CurrentGold >= HighGoldThreshold;
        _ball.UpdateVisualState(_drawerOpen, _scanning, highlightGold, gameBounds);
        if (!_ball.IsDragging)
        {
            _ball.PlaceAt(ballRect.Location);
        }

        if (!_ball.Visible)
        {
            _ball.Show();
        }

        SyncDrawerVisibility(gameBounds, _ball.IsDragging ? _ball.Bounds : ballRect);
        SyncAugmentOverlayVisibility(gameBounds);
    }

    private void SyncDrawerVisibility(Rectangle gameBounds, Rectangle ballRect)
    {
        if (!_drawerOpen)
        {
            if (_drawer.Visible)
            {
                _drawer.Hide();
            }

            return;
        }

        PositionDrawer(gameBounds, ballRect);
        if (!_drawer.Visible)
        {
            _drawer.Show();
        }
    }

    private void PositionDrawer(Rectangle gameBounds, Rectangle ballRect)
    {
        var drawerRect = InGameOverlayLayout.DrawerPlacement(
            gameBounds,
            ballRect,
            new Size(InGameOverlayDrawerForm.DrawerWidth, InGameOverlayDrawerForm.DrawerHeight)
        );
        if (!drawerRect.IsEmpty && _drawer.Bounds != drawerRect)
        {
            _drawer.Bounds = drawerRect;
        }
    }

    private void SyncAugmentOverlayVisibility(Rectangle gameBounds)
    {
        if (!_augmentWatcher.HasActiveBadges)
        {
            if (_augmentOverlay.Visible)
            {
                _augmentOverlay.Hide();
            }

            return;
        }

        _augmentOverlay.ApplyBadges(_augmentWatcher.ActiveBadges, _activeBadgeFrame, gameBounds);
        if (!_augmentOverlay.Visible)
        {
            _augmentOverlay.Show();
        }
    }

    private bool IsGameOrOverlayForeground(IntPtr gameWindow)
    {
        IntPtr foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero)
        {
            return false;
        }

        if (foreground == gameWindow)
        {
            return true;
        }

        if (
            (_ball.IsHandleCreated && foreground == _ball.Handle)
            || (_drawer.IsHandleCreated && foreground == _drawer.Handle)
        )
        {
            return true;
        }

        return false;
    }

    private void HideAll()
    {
        if (_ball.Visible)
        {
            _ball.Hide();
        }

        if (_drawer.Visible)
        {
            _drawer.Hide();
        }

        if (_augmentOverlay.Visible)
        {
            _augmentOverlay.Hide();
        }
    }

    private async Task PollLiveAsync()
    {
        if (_disposed || _pollingLive || !Enabled)
        {
            return;
        }

        if (GameWindowCapture.FindGameWindow() == IntPtr.Zero)
        {
            ResetMatchState();
            return;
        }

        _pollingLive = true;
        try
        {
            var snapshot = await _live.GetAsync(_life.Token);
            if (_disposed || _life.IsCancellationRequested)
            {
                return;
            }

            ApplyLiveSnapshot(snapshot);
        }
        catch (OperationCanceledException)
        {
            // Disposing or shutting down.
        }
        catch
        {
            // 127.0.0.1:2999 is unavailable during loading or after game exit.
        }
        finally
        {
            _pollingLive = false;
        }
    }

    private void ApplyLiveSnapshot(LiveMatchSnapshot snapshot)
    {
        var self = snapshot.Players.FirstOrDefault(p => p.Self);
        if (self == null)
        {
            return;
        }

        int championId = ResolveChampionId(self);
        bool isMayhem = snapshot.Mode.Contains("KIWI", StringComparison.OrdinalIgnoreCase);
        if (championId > 0 && championId != _prefetchedChampionId)
        {
            _prefetchedChampionId = championId;
            _ = PrefetchChampionAugmentsAsync(championId);
        }

        double? physicalShare = EstimateEnemyPhysicalShare(snapshot, self.Team);
        var defense = snapshot.Active?.Stats is { } stats ? LiveDefenseAdvice.Calculate(stats, physicalShare) : null;

        string score =
            self.Kills is int k && self.Deaths is int d && self.Assists is int a ? $"{k}/{d}/{a}" : string.Empty;
        int gold = (int)Math.Round(snapshot.Active?.CurrentGold ?? 0);

        _state = _state with
        {
            ChampionName = string.IsNullOrWhiteSpace(self.ChampionName) ? self.ChampionAlias : self.ChampionName,
            ChampionId = championId,
            GameTimeText = InGameOverlayDrawerState.FormatClock(snapshot.Time),
            ScoreText = score,
            CurrentGold = gold,
            IsDead = self.IsDead,
            RespawnSeconds = self.IsDead ? self.RespawnTimer : 0,
            IsMayhem = isMayhem,
            EnemyPhysicalShare = defense?.PhysicalShare ?? physicalShare,
            DefensePriority = defense?.Priority ?? LiveDefensePriority.Unknown,
        };
        _drawer.ApplyState(_state, _augmentWatcher.HasActiveBadges);
    }

    private int ResolveChampionId(LiveMatchPlayer self)
    {
        if (!string.IsNullOrWhiteSpace(self.ChampionAlias))
        {
            var byAlias = _resources.Champions.Champions.FirstOrDefault(c =>
                c.Alias.Equals(self.ChampionAlias, StringComparison.OrdinalIgnoreCase)
            );
            if (byAlias != null)
            {
                return byAlias.Id;
            }
        }

        if (!string.IsNullOrWhiteSpace(self.ChampionName))
        {
            var byName = _resources.Champions.Champions.FirstOrDefault(c =>
                c.Name.Equals(self.ChampionName, StringComparison.OrdinalIgnoreCase)
            );
            if (byName != null)
            {
                return byName.Id;
            }
        }

        return 0;
    }

    private static double? EstimateEnemyPhysicalShare(LiveMatchSnapshot snapshot, string ownTeam)
    {
        int ownTeamId = LiveMatchSnapshot.TeamId(ownTeam);
        if (ownTeamId is not (100 or 200))
        {
            return null;
        }

        int physicalWeight = 0;
        int magicWeight = 0;
        foreach (var enemy in snapshot.Players)
        {
            if (LiveMatchSnapshot.TeamId(enemy.Team) == ownTeamId)
            {
                continue;
            }

            foreach (var item in enemy.Items ?? [])
            {
                int price = Math.Max(300, item.Price) * Math.Max(1, item.Count);
                if (
                    item.Name.Contains("法")
                    || item.Name.Contains("魔")
                    || item.Name.Contains("帽")
                    || item.Name.Contains("杖")
                )
                {
                    magicWeight += price;
                }
                else
                {
                    physicalWeight += price;
                }
            }
        }

        int total = physicalWeight + magicWeight;
        return total > 0 ? (double)physicalWeight / total : null;
    }

    private async Task PrefetchChampionAugmentsAsync(int championId)
    {
        try
        {
            await _aramMeta.GetAsync(championId, false, _life.Token).ConfigureAwait(false);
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
                _drawer.ApplyState(_state, hasActiveBadges: true);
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
        _drawer.ApplyState(_state, _augmentWatcher.HasActiveBadges);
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
                _drawer.ApplyState(_state, _augmentWatcher.HasActiveBadges);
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

            return (Array.Empty<InGameAugmentBadge>(), Size.Empty, "当前画面未检测到海克斯三选一卡片。");
        }

        _augmentLayout = read.Layout;
        var stats = await LoadAugmentStatsAsync(_state.ChampionId, token);
        var badges = BuildAugmentBadges(read.Cards, read.Layout, stats);
        return (badges, frame.Size, string.Empty);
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

        var names = all
            .Where(augment => augment.Id >= FirstMayhemAugment)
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

    private void ResetMatchState()
    {
        if (_state == InGameOverlayDrawerState.Empty && !_augmentWatcher.HasActiveBadges)
        {
            return;
        }

        _prefetchedChampionId = 0;
        _augmentLayout = null;
        _drawerOpen = false;
        _augmentWatcher.Clear();
        _state = InGameOverlayDrawerState.Empty;
        _drawer.ApplyState(_state, hasActiveBadges: false);
        HideAll();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _followTimer.Stop();
        _followTimer.Dispose();
        _liveTimer.Stop();
        _liveTimer.Dispose();
        _watchTimer.Stop();
        _watchTimer.Dispose();
        _life.Cancel();
        _life.Dispose();
        _live.Dispose();
        _aramMeta.Dispose();
        _ball.Dispose();
        _drawer.Dispose();
        _augmentOverlay.Dispose();
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();
}
