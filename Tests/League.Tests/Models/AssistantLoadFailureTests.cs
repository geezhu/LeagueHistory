using League.Models;

namespace League.Tests.Models;

public class AssistantLoadFailureTests
{
    [Fact]
    public void Reason_NetworkErrorWithAHostName_DoesNotLeakTheHost()
    {
        string reason = AssistantLoadFailure.Reason(new HttpRequestException("No such host is known. (api.op.gg:443)"));

        Assert.DoesNotContain("api.op.gg", reason);
    }

    [Fact]
    public void Reason_InvalidData_ShowsItsOwnMessage()
    {
        string reason = AssistantLoadFailure.Reason(new InvalidDataException("该英雄暂无海克斯推荐。"));

        Assert.Equal("该英雄暂无海克斯推荐。", reason);
    }

    [Fact]
    public void Reason_UnexpectedException_ShowsTheGenericReason()
    {
        string reason = AssistantLoadFailure.Reason(new NullReferenceException());

        Assert.Equal("推荐暂时无法加载", reason);
    }

    [Fact]
    public void Reason_HttpStatusFailure_SaysTheSiteIsUnreachable()
    {
        var error = new HttpRequestException("bad", null, System.Net.HttpStatusCode.BadGateway);

        Assert.Equal("推荐站点暂时无法访问", AssistantLoadFailure.Reason(error));
    }

    [Theory]
    [InlineData(typeof(TimeoutException))]
    [InlineData(typeof(OperationCanceledException))]
    public void Reason_TimeoutOrCancellation_SaysTimedOut(Type type)
    {
        var error = (Exception)Activator.CreateInstance(type)!;

        Assert.Equal("推荐加载超时", AssistantLoadFailure.Reason(error));
    }
}
