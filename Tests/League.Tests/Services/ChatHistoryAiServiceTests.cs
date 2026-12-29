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
    public async Task CleanChatLinesAsync_StringArrayResponse_CleansOnlyPlayerMessagesAndKeepsCanonicalPing()
    {
        string responseJson = """
            {
              "choices": [
                {
                  "message": {
                    "content": "[\"德玛西亚\"]"
                  }
                }
              ]
            }
            """;
        using var handler = new StubHandler(responseJson);
        using var http = new HttpClient(handler);
        var service = new ChatHistoryAiService(http);

        IReadOnlyList<ChatHistoryEntry>? result = await service.CleanChatLinesAsync(
            ["[队伍1混学家(暗夜猎手):德坞西业", "混学家(暗夜猎手):不灭狂雷一存活）"],
            new ChatAiRequestOptions("http://127.0.0.1:11435/v1", "Qwen3.5-0.8B-Q4_K_M.gguf", string.Empty, true),
            CancellationToken.None,
            new ChatAiMatchContext("暗夜猎手", "14:50", ["暗夜猎手"], ["不灭狂雷"])
        );

        Assert.NotNull(result);
        Assert.Equal(2, result.Count);
        Assert.Equal(ChatMessageKind.Team, result[0].Kind);
        Assert.Equal("混学家", result[0].Sender);
        Assert.Equal("德玛西亚", result[0].Text);
        Assert.Equal(ChatMessageKind.Ping, result[1].Kind);
        Assert.Equal(ChatMessageSubKind.PingSurvival, result[1].SubKind);
        Assert.Equal("不灭狂雷 - 存活", result[1].Text);
        Assert.Contains("不灭狂雷", handler.LastRequestBody, StringComparison.Ordinal);
        Assert.DoesNotContain("一存活", handler.LastRequestBody, StringComparison.Ordinal);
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

    [Fact]
    public async Task SuggestRepliesAsync_CloudEndpointWithToolCall_ExecutesToolAndReturnsReplies()
    {
        string round1 = """
            {
              "choices": [
                {
                  "message": {
                    "role": "assistant",
                    "content": null,
                    "tool_calls": [
                      {
                        "id": "call_1",
                        "type": "function",
                        "function": { "name": "get_enemy_status", "arguments": "{}" }
                      }
                    ]
                  }
                }
              ]
            }
            """;
        string round2 = """
            {
              "choices": [
                {
                  "message": {
                    "role": "assistant",
                    "content": "[\"探险家没闪还差115秒\",\"可以来下路抓\",\"我先控线等你\"]"
                  }
                }
              ]
            }
            """;
        using var handler = new QueueStubHandler([round1, round2]);
        using var http = new HttpClient(handler);
        var service = new ChatHistoryAiService(http);
        var toolProvider = new RecordingToolProvider();

        IReadOnlyList<string> replies = await service.SuggestRepliesAsync(
            [new ChatHistoryEntry(ChatMessageKind.Team, "队友A", "盲僧", "对面下路有闪吗？", false)],
            new ChatAiRequestOptions("https://api.deepseek.com/v1", "deepseek-chat", "sk-test", true),
            CancellationToken.None,
            new ChatAiMatchContext("暗夜猎手", "12:30", ["暗夜猎手", "盲僧"], ["探险家"]),
            toolProvider,
            enableTools: true
        );

        Assert.Equal(["探险家没闪还差115秒", "可以来下路抓", "我先控线等你"], replies);
        Assert.Equal(["get_enemy_status"], toolProvider.CalledTools);
        Assert.Equal(2, handler.RequestBodies.Count);
        Assert.Contains("\"tools\"", handler.RequestBodies[0], StringComparison.Ordinal);
        Assert.DoesNotContain("\"num_gpu\"", handler.RequestBodies[0], StringComparison.Ordinal);
        Assert.Contains("\"role\":\"tool\"", handler.RequestBodies[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task FetchModelsAsync_OpenAiModelsPayload_ReturnsSortedModelIds()
    {
        string payload = """{"object":"list","data":[{"id":"deepseek-v3"},{"id":"deepseek-chat"}]}""";
        using var handler = new StubHandler(payload);
        using var http = new HttpClient(handler);
        var service = new ChatHistoryAiService(http);

        IReadOnlyList<string> ids = await service.FetchModelsAsync(
            "https://api.deepseek.com/v1",
            "sk-test",
            CancellationToken.None
        );

        Assert.Equal(["deepseek-chat", "deepseek-v3"], ids);
    }

    [Fact]
    public async Task RecognizeChatImageAsync_ValidVlmResponse_SendsBase64ImageAndReturnsLines()
    {
        string responseJson = """
            {
              "choices": [
                {
                  "message": {
                    "content": "[\"25:39 混学家 (暗夜猎手): 暗夜猎手 - 9秒内重生\",\"[队伍] 混学家 (暗夜猎手): 稳打能赢\"]"
                  }
                }
              ]
            }
            """;
        using var handler = new StubHandler(responseJson);
        using var http = new HttpClient(handler);
        var service = new ChatHistoryAiService(http);
        using var bmp = new System.Drawing.Bitmap(32, 32);

        IReadOnlyList<string> lines = await service.RecognizeChatImageAsync(
            bmp,
            new ChatAiRequestOptions("https://api.deepseek.com/v1", "vision-model", "sk-test", true),
            CancellationToken.None,
            new ChatAiMatchContext("暗夜猎手", "25:40", ["暗夜猎手"], ["不灭狂雷"])
        );

        Assert.Equal(["25:39 混学家 (暗夜猎手): 暗夜猎手 - 9秒内重生", "[队伍] 混学家 (暗夜猎手): 稳打能赢"], lines);
        Assert.Contains("data:image/png;base64,", handler.LastRequestBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SuggestRepliesAsync_WithUserInstructionAndEmptyHistory_IncludesInstructionAndReturnsOptions()
    {
        string responseJson = """
            {
              "choices": [
                {
                  "message": {
                    "content": "[\"稳住发育别吵了\",\"我们后期阵容强\",\"先控小龙慢慢打\"]"
                  }
                }
              ]
            }
            """;
        using var handler = new StubHandler(responseJson);
        using var http = new HttpClient(handler);
        var service = new ChatHistoryAiService(http);

        IReadOnlyList<string> replies = await service.SuggestRepliesAsync(
            [],
            new ChatAiRequestOptions("https://api.deepseek.com/v1", "deepseek-chat", "sk-test", true),
            CancellationToken.None,
            userInstruction: "礼貌劝架，说稳住后期能赢"
        );

        Assert.Equal(["稳住发育别吵了", "我们后期阵容强", "先控小龙慢慢打"], replies);
        Assert.Contains("礼貌劝架，说稳住后期能赢", handler.LastRequestBody, StringComparison.Ordinal);
    }

    private sealed class RecordingToolProvider : IChatReplyToolProvider
    {
        public List<string> CalledTools { get; } = [];

        public string ExecuteTool(string toolName, string argumentsJson)
        {
            CalledTools.Add(toolName);
            return "[{\"champion\":\"探险家\",\"spells\":[{\"name\":\"闪现\",\"remainingSeconds\":115}]}]";
        }
    }

    private sealed class QueueStubHandler(IEnumerable<string> responses) : HttpMessageHandler
    {
        private readonly Queue<string> _responses = new(responses);

        public List<string> RequestBodies { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            if (request.Content != null)
            {
                RequestBodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
            }

            string body = _responses.Count > 0 ? _responses.Dequeue() : "{}";
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
        }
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
