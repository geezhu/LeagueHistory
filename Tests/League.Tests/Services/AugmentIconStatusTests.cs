using League.Services;

namespace League.Tests.Services;

public class AugmentIconStatusTests
{
    [Fact]
    public void Describe_Downloading_ShowsHowManyAreDone()
    {
        var status = new AugmentIconStatus();

        status.Downloading("16.21", 120, 480);

        Assert.Equal("正在下载海克斯图标（120/480），完成前按需下载", status.Describe());
    }

    [Fact]
    public void Describe_Ready_ShowsThePatchAndCount()
    {
        var status = new AugmentIconStatus();

        status.Ready("16.21", 248, 0);

        Assert.Equal("16.21 版 · 248 个 · 已就绪", status.Describe());
    }

    [Fact]
    public void Describe_ReadyWithFailures_OffersARetry()
    {
        var status = new AugmentIconStatus();

        status.Ready("16.21", 248, 3);

        Assert.Equal("16.21 版 · 248 个 · 3 个图标下载失败，可重新下载", status.Describe());
    }

    [Fact]
    public void Describe_ReadyWithoutAPatch_LeavesThePatchOut()
    {
        var status = new AugmentIconStatus();

        status.Ready(null, 248, 0);

        Assert.Equal("248 个 · 已就绪", status.Describe());
    }

    [Fact]
    public void Failed_WithoutAPatch_KeepsTheLastOne()
    {
        var status = new AugmentIconStatus();
        status.Downloading("16.21", 0, 10);

        status.Failed(null);

        Assert.Equal("16.21", status.Patch);
    }

    [Fact]
    public void Downloading_RaisesChanged()
    {
        var status = new AugmentIconStatus();
        int raised = 0;
        status.Changed += () => raised++;

        status.Downloading("16.21", 0, 10);

        Assert.Equal(1, raised);
    }
}
