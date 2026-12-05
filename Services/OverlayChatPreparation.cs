using League.Models;

namespace League.Services;

/// <summary>
/// Coordinates building an overlay chat message with waiting for the player to return to the game.
/// While a message needs an asynchronous read (such as arammeta augment rates), both run together:
/// cancelling or timing out aborts the read immediately, and a read failure ends the wait immediately.
/// </summary>
public static class OverlayChatPreparation
{
    public const string LoadingMessage = "正在读取海克斯胜率，同时等待返回游戏…";
    public const string WaitingMessage = "请在 20 秒内按 Win＋G 返回游戏，保持聊天输入框关闭；返回后发送到游戏聊天。";

    public static async Task<(OverlayChatReadiness Readiness, IReadOnlyList<string>? Messages)> PrepareAsync(
        Func<CancellationToken, Task<IReadOnlyList<string>>> buildMessages,
        Func<CancellationToken, Task<OverlayChatReadiness>> observeReadiness,
        Func<bool> current,
        Action<string, string> report,
        CancellationToken token,
        int pollDelayMilliseconds = 200
    )
    {
        using var buildCancel = CancellationTokenSource.CreateLinkedTokenSource(token);
        Task<IReadOnlyList<string>> buildTask = buildMessages(buildCancel.Token);
        bool loadingReported = false;
        bool waitingReported = false;

        try
        {
            while (current())
            {
                if (buildTask.IsFaulted || buildTask.IsCanceled)
                {
                    await buildTask;
                }

                if (buildTask.IsCompletedSuccessfully && !waitingReported)
                {
                    waitingReported = true;
                    report("waiting", WaitingMessage);
                }

                var readiness = await observeReadiness(token);
                if (readiness is OverlayChatReadiness.Cancelled or OverlayChatReadiness.TimedOut)
                {
                    await CancelAndDrainAsync(buildCancel, buildTask);
                    return (readiness, null);
                }

                if (readiness == OverlayChatReadiness.Ready && buildTask.IsCompletedSuccessfully)
                {
                    return (OverlayChatReadiness.Ready, await buildTask);
                }

                if (!buildTask.IsCompleted)
                {
                    await Task.WhenAny(buildTask, Task.Delay(pollDelayMilliseconds, token));
                    token.ThrowIfCancellationRequested();
                    if (!buildTask.IsCompleted && !loadingReported)
                    {
                        loadingReported = true;
                        report("loading", LoadingMessage);
                    }
                }
                else
                {
                    await Task.Delay(pollDelayMilliseconds, token);
                }
            }

            await CancelAndDrainAsync(buildCancel, buildTask);
            return (OverlayChatReadiness.Cancelled, null);
        }
        catch
        {
            await CancelAndDrainAsync(buildCancel, buildTask);
            throw;
        }
    }

    private static async Task CancelAndDrainAsync(CancellationTokenSource cancellation, Task buildTask)
    {
        try
        {
            await cancellation.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
            // Already disposed during unwind.
        }

        try
        {
            await buildTask;
        }
        catch
        {
            // The caller is already leaving on cancellation, timeout, or another failure.
        }
    }
}
