using League.Models;
using League.Services;

namespace League.Tests.Services;

public class OverlayChatPreparationTests
{
    [Fact]
    public async Task PrepareAsync_SlowBuildWhileWaitingForGame_RunsInParallelAndSendsWhenBothReady()
    {
        var buildGate = new TaskCompletionSource<IReadOnlyList<string>>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var readyObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var states = new List<string>();

        Task<(OverlayChatReadiness Readiness, IReadOnlyList<string>? Messages)> preparing =
            OverlayChatPreparation.PrepareAsync(
                _ => buildGate.Task,
                _ =>
                {
                    readyObserved.TrySetResult();
                    return Task.FromResult(OverlayChatReadiness.Ready);
                },
                () => true,
                (state, _) => states.Add(state),
                CancellationToken.None,
                pollDelayMilliseconds: 10
            );
        await readyObserved.Task.WaitAsync(TimeSpan.FromSeconds(5));
        buildGate.SetResult(["拉克丝：双刀流 55.0%"]);
        var (readiness, messages) = await preparing.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(OverlayChatReadiness.Ready, readiness);
        Assert.Equal(["拉克丝：双刀流 55.0%"], messages);
        Assert.Contains("waiting", states);
    }

    [Fact]
    public async Task PrepareAsync_CancelledDuringSlowBuild_CancelsTheBuildImmediately()
    {
        var buildCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var (readiness, messages) = await OverlayChatPreparation
            .PrepareAsync(
                async token =>
                {
                    try
                    {
                        await Task.Delay(Timeout.Infinite, token);
                        return [];
                    }
                    catch (OperationCanceledException)
                    {
                        buildCancelled.TrySetResult();
                        throw;
                    }
                },
                _ => Task.FromResult(OverlayChatReadiness.Cancelled),
                () => true,
                (_, _) => { },
                CancellationToken.None,
                pollDelayMilliseconds: 10
            )
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(buildCancelled.Task.IsCompletedSuccessfully);
        Assert.Equal(OverlayChatReadiness.Cancelled, readiness);
        Assert.Null(messages);
    }

    [Fact]
    public async Task PrepareAsync_TimedOutDuringSlowBuild_CancelsTheBuildImmediately()
    {
        var buildCancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var (readiness, messages) = await OverlayChatPreparation
            .PrepareAsync(
                async token =>
                {
                    try
                    {
                        await Task.Delay(Timeout.Infinite, token);
                        return [];
                    }
                    catch (OperationCanceledException)
                    {
                        buildCancelled.TrySetResult();
                        throw;
                    }
                },
                _ => Task.FromResult(OverlayChatReadiness.TimedOut),
                () => true,
                (_, _) => { },
                CancellationToken.None,
                pollDelayMilliseconds: 10
            )
            .WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(buildCancelled.Task.IsCompletedSuccessfully);
        Assert.Equal(OverlayChatReadiness.TimedOut, readiness);
        Assert.Null(messages);
    }

    [Fact]
    public async Task PrepareAsync_BuildFailsWhileWaiting_PropagatesErrorImmediately()
    {
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OverlayChatPreparation
                .PrepareAsync(
                    _ => Task.FromException<IReadOnlyList<string>>(new InvalidOperationException("未发送：统计缺失")),
                    _ => Task.FromResult(OverlayChatReadiness.Waiting),
                    () => true,
                    (_, _) => { },
                    CancellationToken.None,
                    pollDelayMilliseconds: 10
                )
                .WaitAsync(TimeSpan.FromSeconds(5))
        );

        Assert.Equal("未发送：统计缺失", failure.Message);
    }

    [Fact]
    public async Task PrepareAsync_SlowBuild_ReportsLoadingBeforeWaiting()
    {
        var buildGate = new TaskCompletionSource<IReadOnlyList<string>>(
            TaskCreationOptions.RunContinuationsAsynchronously
        );
        var loadingReported = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var states = new List<string>();

        Task<(OverlayChatReadiness Readiness, IReadOnlyList<string>? Messages)> preparing =
            OverlayChatPreparation.PrepareAsync(
                _ => buildGate.Task,
                _ => Task.FromResult(OverlayChatReadiness.Ready),
                () => true,
                (state, _) =>
                {
                    states.Add(state);
                    if (state == "loading")
                    {
                        loadingReported.TrySetResult();
                    }
                },
                CancellationToken.None,
                pollDelayMilliseconds: 10
            );
        await loadingReported.Task.WaitAsync(TimeSpan.FromSeconds(5));
        buildGate.SetResult(["msg"]);
        await preparing.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(["loading", "waiting"], states);
    }
}
