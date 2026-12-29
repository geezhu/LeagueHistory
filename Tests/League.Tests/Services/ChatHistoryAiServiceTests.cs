using System.Net;
using System.Net.Http;
using System.Text;
using League.Services;

namespace League.Tests.Services;

public sealed class ChatHistoryAiServiceTests
{
    [Fact]
    public async Task CleanChatLinesAsync_ValidOpenAiResponse_ReturnsStructuredEntries()
    {
        string responseJson = """
            {
              "choices": [
                {
                  "message": {
                    "content": "[{\"kind\":\"team\",\"sender\":\"混学家\",\"champion\":\"暗夜猎手\",\"text\":\"德玛西亚\",\"masked\":false}]"
                  }
                }
              ]
            }
            """;
        using var handler = new StubHandler(responseJson);
        using var http = new HttpClient(handler);
        var service = new ChatHistoryAiService(http);

        IReadOnlyList<ChatHistoryEntry>? result = await service.CleanChatLinesAsync(
            ["[队伍1混学家(暗夜猎手):德坞西业"],
            new ChatAiRequestOptions("http://127.0.0.1:11435/v1", "Qwen3.5-0.8B-Q4_K_M.gguf", string.Empty, true),
            CancellationToken.None
        );

        Assert.NotNull(result);
        Assert.Single(result);
        Assert.Equal(ChatMessageKind.Team, result[0].Kind);
        Assert.Equal("德玛西亚", result[0].Text);
        Assert.Contains("\"enable_thinking\":false", handler.LastRequestBody, StringComparison.Ordinal);
        Assert.Contains("\"num_gpu\":-1", handler.LastRequestBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SuggestRepliesAsync_CpuMode_SendsZeroGpuAndParsesReplyList()
    {
        string responseJson = """
            {
              "choices": [
                {
                  "message": {
                    "content": "[\"稳住发育能翻\",\"先看小龙\",\"别急我来帮\"]"
                  }
                }
              ]
            }
            """;
        using var handler = new StubHandler(responseJson);
        using var http = new HttpClient(handler);
        var service = new ChatHistoryAiService(http);

        IReadOnlyList<string> replies = await service.SuggestRepliesAsync(
            [new ChatHistoryEntry(ChatMessageKind.Team, "混学家", "暗夜猎手", "你在干什么？", false)],
            new ChatAiRequestOptions("http://127.0.0.1:11435/v1", "qwen3.5:0.8b", string.Empty, false),
            CancellationToken.None
        );

        Assert.Equal(["稳住发育能翻", "先看小龙", "别急我来帮"], replies);
        Assert.Contains("\"num_gpu\":0", handler.LastRequestBody, StringComparison.Ordinal);
    }

    private sealed class StubHandler(string responseBody) : HttpMessageHandler
    {
        public string LastRequestBody { get; private set; } = string.Empty;

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            if (request.Content != null)
            {
                LastRequestBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(responseBody, Encoding.UTF8, "application/json"),
            };
        }
    }
}
