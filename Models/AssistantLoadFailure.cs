namespace League.Models;

public static class AssistantLoadFailure
{
    /// <summary>A short Chinese reason for a failed recommendation load; never the raw exception text.</summary>
    public static string Reason(Exception error) =>
        error switch
        {
            InvalidDataException => error.Message,
            HttpRequestException { StatusCode: not null } => "推荐站点暂时无法访问",
            HttpRequestException => "网络连接失败，请检查网络",
            TimeoutException or OperationCanceledException => "推荐加载超时",
            Newtonsoft.Json.JsonException => "推荐数据格式变化，暂时无法读取",
            _ => "推荐暂时无法加载",
        };
}
