using League.Infrastructure;
using League.PrimaryElection;

namespace League.Tests.PrimaryElection;

/// <summary>
/// The preselection source that reads the shared resource loader. It needs a running client to answer anything, so
/// the tests here pin the two things that hold without one: an icon request that is already cancelled, and the
/// failure a caller sees when the client was never initialised. The loader is handed in, so no test touches
/// <c>Globals</c>.
/// </summary>
public class LcuPreliminarySourceTests
{
    [Fact]
    public async Task LoadIconAsync_Cancelled_Throws()
    {
        var source = new LcuPreliminarySource(new ResourceLoading());
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.LoadIconAsync(103, cancelled.Token));
    }

    [Fact]
    public async Task LoadChampionsAsync_WithoutAClient_Fails()
    {
        var source = new LcuPreliminarySource(new ResourceLoading());

        await Assert.ThrowsAsync<InvalidOperationException>(() => source.LoadChampionsAsync(CancellationToken.None));
    }
}
