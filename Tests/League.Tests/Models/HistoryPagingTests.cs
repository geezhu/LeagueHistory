using League.Models;

namespace League.Tests.Models;

public class HistoryPagingTests
{
    [Theory]
    [InlineData(1, 20, 0, 20)]
    [InlineData(3, 20, 40, 20)]
    [InlineData(10, 20, 180, 20)]
    [InlineData(4, 50, 150, 50)]
    public void Window_PageWithinTheLimit_IsAFullPage(int page, int size, int start, int count)
    {
        Assert.Equal((start, count), HistoryPaging.Window(page, size));
    }

    [Fact]
    public void Window_PageStraddlingTheLimit_IsCutToWhatIsLeft()
    {
        var (start, count) = HistoryPaging.Window(page: 4, pageSize: 60);

        Assert.Equal((180, 20), (start, count));
    }

    [Fact]
    public void Window_PageBeyondTheLimit_HasNoGames()
    {
        var (_, count) = HistoryPaging.Window(page: 11, pageSize: 20);

        Assert.True(count <= 0);
    }

    [Theory]
    [InlineData(10, 20)]
    [InlineData(20, 10)]
    [InlineData(7, 29)]
    public void MaxPages_PageSize_RoundsUp(int size, int pages)
    {
        Assert.Equal(pages, HistoryPaging.MaxPages(size));
    }

    [Fact]
    public void HasNext_FullPageBelowTheLimit_IsTrue()
    {
        Assert.True(HistoryPaging.HasNext(false, page: 2, knownPages: 10, start: 20, requested: 20, returned: 20));
    }

    [Fact]
    public void HasNext_ShortPage_IsFalse()
    {
        Assert.False(HistoryPaging.HasNext(false, page: 2, knownPages: 10, start: 20, requested: 20, returned: 7));
    }

    [Fact]
    public void HasNext_FullPageThatReachesTheLimit_IsFalse()
    {
        Assert.False(HistoryPaging.HasNext(false, page: 10, knownPages: 10, start: 180, requested: 20, returned: 20));
    }

    [Theory]
    [InlineData(2, 3, true)]
    [InlineData(3, 3, false)]
    public void HasNext_OutcomeFilter_FollowsThePagersKnownPages(int page, int knownPages, bool expected)
    {
        Assert.Equal(expected, HistoryPaging.HasNext(true, page, knownPages, start: 0, requested: 20, returned: 1));
    }
}
