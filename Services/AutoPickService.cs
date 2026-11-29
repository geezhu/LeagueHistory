using System.Diagnostics;
using League.Clients;
using League.PrimaryElection;
using Newtonsoft.Json.Linq;
using static League.FormMain;

namespace League.Services
{
    /// <summary>
    /// 自动预选 / 抢英雄服务
    /// </summary>
    public class AutoPickService
    {
        private readonly IGameFlowHost _host;
        private CancellationTokenSource? _champSelectCts;

        private bool _hasAutoPreliminated = false;
        private bool _benchSwapSettled = false;
        private TeamCardDisplayService? _cardDisplayService;
        private int _lastSkinChampionId = 0; // 上次处理的英雄
        private int _lastAppliedSkinId = 0; // 上次成功/尝试的皮肤

        private readonly LcuSession _lcu;

        public AutoPickService(IGameFlowHost host, LcuSession lcu)
        {
            _host = host;
            _lcu = lcu;
        }

        /// <summary>
        /// 启动选人阶段监控（同时负责我方卡片更新）
        /// </summary>
        public async Task StartChampSelectMonitoring(TeamCardDisplayService cardDisplayService)
        {
            _cardDisplayService = cardDisplayService;
            if (_champSelectCts != null)
            {
                await _champSelectCts.CancelAsync();
            }

            _champSelectCts = new CancellationTokenSource();
            var token = _champSelectCts.Token;

            _hasAutoPreliminated = false;
            _benchSwapSettled = false;
            // A new champion select: log its outcomes even if they match the previous game's.
            AppLog.Shared.ResetStates("auto-pick", "game-queue");

            await Task.Run(
                async () =>
                {
                    while (!token.IsCancellationRequested)
                    {
                        try
                        {
                            var currentPhase = await _lcu.GetGameflowPhase();
                            if (currentPhase != "ChampSelect")
                            {
                                break;
                            }

                            // 先预选：卡片要查战绩，放在前面会推迟进入选人后的第一次预选（上游 21ed806）
                            bool pickPending = await TryAutoPreliminaryAsync(token);

                            // 自动配置皮肤
                            await TryAutoSkinAsync(token);

                            // 我方队伍卡片显示
                            await _cardDisplayService.ShowMyTeamCards(token);

                            var session = await _lcu.GetChampSelectSession(token);
                            int queueId = session?["queueId"]?.Value<int>() ?? 0;
                            AppLog.Shared.State(LogCategory.Game, "game-queue", $"选人队列 {queueId}");

                            // 预选未成功时 200 毫秒再试；乱斗类 500 毫秒，其它模式 1 秒
                            int delay =
                                pickPending ? 200
                                : PreliminaryLists.IsBenchQueue(queueId) ? 500
                                : 1000;
                            await Task.Delay(delay, token);
                        }
                        catch (OperationCanceledException) when (token.IsCancellationRequested)
                        {
                            break;
                        }
                        catch (OperationCanceledException)
                        {
                            RoomLoadDiagnostics.Shared.Report(0, "selection-timeout");
                        }
                        catch (Exception ex)
                        {
                            AppLog.Shared.Warn(LogCategory.Automation, "[AutoPickService] 异常", ex);
                        }
                    }
                },
                token
            );
        }

        public void Stop()
        {
            _champSelectCts?.Cancel();
            _champSelectCts?.Dispose();
            _champSelectCts = null;
        }

        public void Reset()
        {
            _hasAutoPreliminated = false;
            _benchSwapSettled = false;

            _lastSkinChampionId = 0;
            _lastAppliedSkinId = 0;
        }

        /// <summary>
        /// 自动预选功能核心方法，新增根据勾选的模式进行过滤；返回本局是否还在等待预选成功
        /// </summary>
        private async Task<bool> TryAutoPreliminaryAsync(CancellationToken cancellationToken)
        {
            var preConfig = _host.GetAppConfig()?.Preliminary;
            if (preConfig == null || !preConfig.EnableAutoPreliminary)
            {
                LogPickState("自动预选：未开启");
                return false;
            }

            var lists = await _host.GetPreliminaryConfigAsync();
            if (!PreliminaryLists.AnyHeroes(lists))
            {
                LogPickState("自动预选：预选列表为空");
                return false;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var (session, _) = await _lcu.GetPickSessionAsync();
            if (session == null)
            {
                return false;
            }

            int queueId = session["queueId"]?.Value<int>() ?? 0;
            if (!IsEnabledFor(_host.GetAppConfig(), queueId))
            {
                LogPickState($"自动预选：队列 {queueId} 未启用或不支持");
                return false;
            }

            var (listKey, preList) = PreliminaryLists.Resolve(lists, queueId, AssignedPosition(session));
            if (preList.Count == 0)
            {
                LogPickState($"自动预选：「{PreliminaryLists.NameOf(listKey)}」列表为空");
                return false;
            }

            // 有板凳席的乱斗类模式：大乱斗、海克斯、无限乱斗 → 抢英雄
            if (PreliminaryLists.IsBenchQueue(queueId))
            {
                LogPickState(
                    $"自动预选：队列 {queueId} 按「{PreliminaryLists.NameOf(listKey)}」列表从板凳席换优先英雄"
                );
                // 拿到当前可选里优先级最高的英雄就不再换，之后玩家手动换别的也不会被换回去
                if (!_benchSwapSettled)
                {
                    _benchSwapSettled = await _lcu.AutoSwapToHighestPriorityAsync(preList);
                    if (_benchSwapSettled)
                    {
                        LogPickState("自动预选：已拿到板凳席可选里优先级最高的英雄，本局不再更换");
                    }
                }

                return false;
            }

            // 普通自选模式：匹配、排位、经典峡谷、人机、无限火力 → 只预选一次
            if (_hasAutoPreliminated)
            {
                return false;
            }

            LogPickState($"自动预选：队列 {queueId} 使用「{PreliminaryLists.NameOf(listKey)}」列表");
            _hasAutoPreliminated = await _lcu.AutoDeclareIntentAsync(preList);
            return !_hasAutoPreliminated;
        }

        /// <summary>The modes the settings switch auto pick on for, by queue.</summary>
        public static bool IsEnabledFor(Models.LeagueConfig config, int queueId) =>
            queueId switch
            {
                400 or 430 => config.EnablePreliminaryInNormal, // 匹配
                420 or 440 => config.EnablePreliminaryInRanked, // 排位
                450 => config.EnablePreliminaryInAram, // 大乱斗
                2400 => config.EnablePreliminaryInNexusBlitz, // 海克斯
                900 => config.EnablePreliminaryInUrf, // 无限乱斗（随机）
                1900 => config.EnablePreliminaryInPickUrf, // 无限火力（自选）
                4310 or 4320 => config.EnablePreliminaryInClassic, // 经典峡谷、经典人机
                830 or 840 or 850 or 870 or 880 or 890 => config.EnablePreliminaryInBot, // 普通人机
                _ => false,
            };

        // The local player's assigned lane (top, jungle, middle, bottom, utility); empty in blind pick.
        private static string? AssignedPosition(JObject session)
        {
            var cell = session["localPlayerCellId"]?.Value<int>();
            var self = (session["myTeam"] as JArray)?.FirstOrDefault(p => p["cellId"]?.Value<int>() == cell);
            return self?["assignedPosition"]?.ToString().ToLowerInvariant();
        }

        // Same key as ChampionSelectService, so the log reads as one sequence of auto-pick outcomes.
        private static void LogPickState(string message) =>
            AppLog.Shared.State(LogCategory.Automation, "auto-pick", message);

        /// <summary>
        /// 选人阶段：若开启自动皮肤，且当前英雄在 PreferredChampionSkins 中有非默认皮，则 PATCH。
        /// </summary>
        private async Task TryAutoSkinAsync(CancellationToken cancellationToken)
        {
            var cfg = _host.GetAppConfig();
            if (cfg == null || !cfg.EnableAutoSkinSelect)
            {
                return;
            }

            if (cfg.PreferredChampionSkins == null || cfg.PreferredChampionSkins.Count == 0)
            {
                return;
            }

            try
            {
                var session = await _lcu.GetChampSelectSession(cancellationToken);
                if (session == null)
                {
                    return;
                }

                var me = FindMySelection(session);
                int championId = me == null ? 0 : GetSelectedChampionId(me);
                if (championId <= 0)
                {
                    return;
                }

                // 换英雄了：允许再切一次皮
                if (championId != _lastSkinChampionId)
                {
                    _lastSkinChampionId = championId;
                    _lastAppliedSkinId = 0;
                }

                if (
                    !cfg.PreferredChampionSkins.TryGetValue(championId, out int wantSkin)
                    || wantSkin <= 0
                    || wantSkin % 1000 == 0
                )
                {
                    return;
                }

                int currentSkin = me["selectedSkinId"]?.Value<int>() ?? 0;
                if (currentSkin == wantSkin)
                {
                    _lastAppliedSkinId = wantSkin;
                    return;
                }

                if (_lastAppliedSkinId == wantSkin)
                {
                    return;
                }

                bool ok = await _lcu.TryApplyPreferredSkinAsync(championId, wantSkin, _lastAppliedSkinId);

                // 无论成功与否先记下，避免失败时每秒刷屏；若要失败重试可只在 ok 时赋值
                _lastAppliedSkinId = wantSkin;

                if (ok)
                {
                    Debug.WriteLine($"[自动皮肤] 已请求切换 champ={championId} skin={wantSkin}");
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                AppLog.Shared.Warn(LogCategory.Automation, "[自动皮肤] TryAutoSkinAsync", ex);
            }
        }

        // 选人会话里自己的那一格。
        private static JToken? FindMySelection(JObject session)
        {
            int cellId = session["localPlayerCellId"]?.Value<int>() ?? -1;
            if (cellId < 0)
            {
                return null;
            }

            var myTeam = session["myTeam"] as JArray;
            return myTeam?.FirstOrDefault(p => p["cellId"]?.Value<int>() == cellId);
        }

        // 已锁定/已选 > 悬停意图
        private static int GetSelectedChampionId(JToken me)
        {
            int championId = me["championId"]?.Value<int>() ?? 0;
            return championId > 0 ? championId : me["championPickIntent"]?.Value<int>() ?? 0;
        }
    }
}
