using System.Diagnostics;
using League.Clients;
using League.Extensions;
using League.Models;
using Newtonsoft.Json.Linq;
using static League.FormMain;

namespace League.Services
{
    public sealed class GameChatSendEnvironment
    {
        public static GameChatSendEnvironment Default { get; } = new();

        public Func<bool> HasInputPermission { get; init; } = GameInputService.HasInputPermission;

        public Func<(bool IsGame, string Reason)> GetGameForegroundState { get; init; } =
            GameInputService.GetGameForegroundState;

        public Func<bool> ModifiersReleased { get; init; } = GameInputService.ModifiersReleased;

        public Func<CancellationToken, Task<string>>? GetGameflowPhaseAsync { get; init; }

        public Func<string, Func<bool>, Task<(bool Completed, string? FailureReason)>>? TypeInGameMessageAsync { get; init; }

        public ChatSendDiagnostics? Diagnostics { get; init; }

        public TimeSpan ModifierWaitTimeout { get; init; } = TimeSpan.FromSeconds(2);

        public TimeSpan ModifierPollInterval { get; init; } = TimeSpan.FromMilliseconds(30);
    }

    public class GameChatSender
    {
        private readonly IChatSendHost _host;
        private ChatMessageBuilder? _chatMessageBuilder;
        private bool _isSendingMessage = false;
        private readonly LcuSession _lcu;
        private readonly GameChatSendEnvironment _environment;

        private const int MaxWaitMs = 1000;
        private const int RetryIntervalMs = 350;

        public GameChatSender(
            IChatSendHost host,
            ChatMessageBuilder? chatMessageBuilder,
            LcuSession lcu,
            GameChatSendEnvironment? environment = null
        )
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _chatMessageBuilder = chatMessageBuilder;
            _lcu = lcu ?? throw new ArgumentNullException(nameof(lcu));
            _environment = environment ?? GameChatSendEnvironment.Default;
        }

        public void SetChatMessageBuilder(ChatMessageBuilder chatMessageBuilder)
        {
            _chatMessageBuilder = chatMessageBuilder ?? throw new ArgumentNullException(nameof(chatMessageBuilder));
            Debug.WriteLine("[GameChatSender] ChatMessageBuilder 已成功设置");
        }

        public async Task HandleTierAsync(
            Func<CancellationToken, Task<IReadOnlyList<string>>> build,
            Action<string, string>? progress = null,
            Func<bool>? stillCurrent = null,
            CancellationToken cancellationToken = default
        )
        {
            var diagnostics = _environment.Diagnostics ?? ChatSendDiagnostics.Shared;
            void Report(string stage, string message)
            {
                diagnostics.Report(stage, message);
                progress?.Invoke(stage, message);
            }

            if (_host.IsClosing || !CanStartSend(Report, stillCurrent, cancellationToken))
            {
                return;
            }

            _isSendingMessage = true;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(25));
            try
            {
                Report("loading", "正在读取对局和统计数据，最长等待 25 秒。");
                var messages = await build(timeout.Token);
                if (messages.Count == 0 || _host.IsClosing)
                {
                    return;
                }

                string phase = await GetGameflowPhaseSafeAsync(timeout.Token);
                if (phase != "InProgress")
                {
                    Report("phase", $"未发送：数据读取后游戏阶段变为 {phase}。");
                    return;
                }
                if (stillCurrent?.Invoke() == false)
                {
                    Report("cancelled", "未发送：对局或发送请求已变化。");
                    return;
                }
                if (!await WaitForModifiersReleasedAsync(Report, timeout.Token))
                {
                    return;
                }

                await TypeMessagesAsync(messages, Report, stillCurrent, timeout);
            }
            catch (OperationCanceledException)
            {
                Report("timeout", "未完成：请求已取消或数据读取超时，请稍后重试。");
            }
            catch (InvalidOperationException ex)
            {
                Report("unavailable", ex.Message);
            }
            catch (Exception ex)
            {
                Report(
                    "error",
                    "快捷发送失败：" + ex.GetType().Name + $"（HRESULT {ex.HResult:X8}）。请查看失败前的日志阶段。"
                );
            }
            finally
            {
                _isSendingMessage = false;
            }
        }

        /// <summary>
        /// 开始读取数据前的检查：请求仍有效、有输入权限、没有正在发送的消息、游戏窗口在前台。
        /// </summary>
        private bool CanStartSend(
            Action<string, string> report,
            Func<bool>? stillCurrent,
            CancellationToken cancellationToken
        )
        {
            if (cancellationToken.IsCancellationRequested || stillCurrent?.Invoke() == false)
            {
                report("cancelled", "未发送：对局或发送请求已变化。");
                return false;
            }
            if (!_environment.HasInputPermission())
            {
                report("permission", "未发送：请以管理员身份重新启动 League，游戏内快捷键和输入需要相应权限。");
                return false;
            }
            if (_isSendingMessage)
            {
                report("busy", "未发送：上一条消息仍在处理，请稍后重试。");
                return false;
            }
            var foreground = _environment.GetGameForegroundState();
            if (!foreground.IsGame)
            {
                report("foreground", "未发送：" + foreground.Reason + "。");
                return false;
            }
            report("foreground-ok", foreground.Reason + "。");
            return true;
        }

        // Release Ctrl before Enter so the chord cannot change the chat channel.
        private async Task<bool> WaitForModifiersReleasedAsync(
            Action<string, string> report,
            CancellationToken cancellationToken
        )
        {
            var until = DateTime.UtcNow.Add(_environment.ModifierWaitTimeout);
            if (!_environment.ModifiersReleased())
            {
                report("modifiers", "请松开 Ctrl、Shift、Alt、Win，等待发送（最多 2 秒）。");
            }

            while (!_environment.ModifiersReleased() && DateTime.UtcNow < until)
            {
                await Task.Delay(_environment.ModifierPollInterval, cancellationToken);
            }

            if (!_environment.ModifiersReleased())
            {
                report("modifiers", "未发送：Ctrl、Shift、Alt 或 Win 在等待后仍未松开。");
                return false;
            }
            return true;
        }

        /// <summary>
        /// 逐条输入；每一步都确认程序未关闭、未超时、请求仍有效、游戏仍在前台且没有按下修饰键，否则停止。
        /// </summary>
        private async Task TypeMessagesAsync(
            IReadOnlyList<string> messages,
            Action<string, string> report,
            Func<bool>? stillCurrent,
            CancellationTokenSource timeout
        )
        {
            string? stopped = null;
            report("input", $"正在输入 {messages.Count} 条消息，请保持游戏窗口在前台。");
            bool CanContinue()
            {
                var current = _environment.GetGameForegroundState();
                stopped =
                    _host.IsClosing ? "程序正在关闭"
                    : timeout.IsCancellationRequested ? "发送超时"
                    : stillCurrent?.Invoke() == false ? "对局或发送请求已变化"
                    : !current.IsGame ? current.Reason
                    : !_environment.ModifiersReleased() ? "发送时按下了 Ctrl、Shift、Alt 或 Win"
                    : null;
                return stopped == null;
            }

            string payload = string.Join("\n", messages);
            bool completed;
            string? failureReason;
            if (_environment.TypeInGameMessageAsync is not null)
            {
                (completed, failureReason) = await _environment.TypeInGameMessageAsync(payload, CanContinue);
            }
            else
            {
                var input = new GameInputService();
                completed = await input.SendInGameMessageAsync(payload, CanContinue);
                failureReason = input.LastFailureReason;
            }

            if (completed)
            {
                report("input-complete", "键盘输入已完成，请查看游戏聊天（无法确认服务器是否接收）。");
            }
            else
            {
                report(
                    "input-stopped",
                    "发送未完成，可能已输入部分内容：" + (stopped ?? failureReason ?? "输入未完成")
                );
            }
        }

        // Ctrl + F7 - 选人阶段
        public async Task HandleChampSelectF7Async()
        {
            string phase = await GetGameflowPhaseSafeAsync();
            if (phase != "ChampSelect")
            {
                return;
            }

            var (isCustomMode, msg) = await GetUiSendStateAsync();

            if (!isCustomMode)
            {
                var myTeam = _host.CachedMyTeam;
                if (myTeam == null || myTeam.Count == 0)
                {
                    var session = await _lcu.GetChampSelectSession();
                    if (session != null)
                    {
                        _host.CachedMyTeam = session["myTeam"] as JArray;
                    }

                    myTeam = _host.CachedMyTeam;
                }

                if (myTeam == null || myTeam.Count == 0)
                {
                    return;
                }

                // 选人阶段强制使用玩家名称（英雄未锁定）
                msg = _chatMessageBuilder?.BuildMyTeamSummary(myTeam, useChampionName: false) ?? "";
            }

            await SendMessageAsync(msg, isChampSelect: true);
        }

        public async Task HandleMyTeamAsync()
        {
            await SendTeamDataAsync(isFullTeam: false);
        }

        public async Task HandleFullTeamAsync()
        {
            await SendTeamDataAsync(isFullTeam: true);
        }

        private async Task SendTeamDataAsync(bool isFullTeam)
        {
            await HandleTierAsync(
                async cancellationToken =>
                {
                    var (isCustomMode, customContent) = await GetUiSendStateAsync();
                    if (isCustomMode)
                    {
                        string[] customLines = SplitMessageLines(customContent);
                        if (customLines.Length == 0)
                        {
                            throw new InvalidOperationException("未发送：自定义消息内容为空。");
                        }

                        return customLines;
                    }

                    var config = _host.GetAppConfig();
                    bool useChampionName = config?.UseChampionNameWhenSending ?? true;

                    JArray? myTeam = await EnsureTeamDataReadyAsync(_host.CachedMyTeam, true, cancellationToken);
                    JArray? enemyTeam = isFullTeam
                        ? await EnsureTeamDataReadyAsync(_host.CachedEnemyTeam, false, cancellationToken)
                        : null;

                    if (
                        myTeam == null
                        || myTeam.Count == 0
                        || (isFullTeam && (enemyTeam == null || enemyTeam.Count == 0))
                    )
                    {
                        throw new InvalidOperationException("未发送：当前对局队伍数据尚未就绪。");
                    }

                    string msg = isFullTeam
                        ? _chatMessageBuilder?.BuildFullTeamSummary(myTeam, enemyTeam, useChampionName) ?? ""
                        : _chatMessageBuilder?.BuildMyTeamSummary(myTeam, useChampionName) ?? "";

                    string[] summaryLines = SplitMessageLines(msg);
                    if (summaryLines.Length == 0)
                    {
                        throw new InvalidOperationException("未发送：没有可发送的战绩内容。");
                    }

                    return summaryLines;
                }
            );
        }

        private static string[] SplitMessageLines(string? text) =>
            string.IsNullOrWhiteSpace(text)
                ? []
                : text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        private async Task<JArray?> EnsureTeamDataReadyAsync(
            JArray? team,
            bool isMyTeam,
            CancellationToken cancellationToken
        )
        {
            if (team == null || team.Count == 0)
            {
                var session = await _lcu.GetGameSession();
                if (session != null)
                {
                    team = isMyTeam
                        ? session["gameData"]?["teamOne"] as JArray
                        : session["gameData"]?["teamTwo"] as JArray;
                }
            }

            if (team == null || team.Count == 0)
            {
                return null;
            }

            var start = DateTime.Now;
            int attempt = 0;
            int readyCount = 0;

            while ((DateTime.Now - start).TotalMilliseconds < MaxWaitMs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                attempt++;
                var infos = _host.CachedPlayerInfos;

                readyCount = 0;
                foreach (var p in team)
                {
                    long sid = p["summonerId"]?.Value<long>() ?? 0;
                    if (sid != 0 && infos.ContainsKey(sid))
                    {
                        readyCount++;
                    }
                }

                if (readyCount == team.Count)
                {
                    Debug.WriteLine($"[Ensure] {(isMyTeam ? "我方" : "敌方")} 数据完全就绪！");
                    return team;
                }

                if (attempt % 6 == 0)
                {
                    Debug.WriteLine($"[Ensure] {(isMyTeam ? "我方" : "敌方")} 等待中... {readyCount}/{team.Count}");
                }

                await Task.Delay(RetryIntervalMs, cancellationToken);
            }

            Debug.WriteLine($"[Ensure] {(isMyTeam ? "我方" : "敌方")} 等待超时，最终就绪 {readyCount}/{team.Count}");
            return team;
        }

        private async Task<(bool isCustomMode, string msg)> GetUiSendStateAsync()
        {
            var (isCustomMode, content) = await _host.ReadSendSettingsAsync();
            return (isCustomMode, content);
        }

        private async Task SendMessageAsync(string msg, bool isChampSelect)
        {
            if (string.IsNullOrWhiteSpace(msg))
            {
                return;
            }

            bool success = isChampSelect
                ? await _lcu.SendChampSelectMessageAsync(msg)
                : await _lcu.SendInGameMessageAsync(msg);

            Debug.WriteLine($"[消息发送] {(isChampSelect ? "选人阶段" : "游戏内")} 发送 {(success ? "成功" : "失败")}");
        }

        private async Task<string> GetGameflowPhaseSafeAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                if (_environment.GetGameflowPhaseAsync is not null)
                {
                    return await _environment.GetGameflowPhaseAsync(cancellationToken).WaitAsync(TimeSpan.FromSeconds(3), cancellationToken);
                }

                return await Task.Run(async () => await _lcu.GetGameflowPhase(), cancellationToken)
                    .WaitAsync(TimeSpan.FromSeconds(3), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                return "Unknown";
            }
        }
    }
}
