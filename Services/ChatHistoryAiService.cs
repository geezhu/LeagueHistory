using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace League.Services;

public sealed record ChatAiRequestOptions(string Endpoint, string Model, string ApiKey, bool UseGpu);

/// <summary>
/// OpenAI-compatible client (works with local llama-server, Ollama, LM Studio, or cloud APIs) for cleaning OCR chat
/// lines into structured JSON entries and suggesting concise in-game replies.
/// </summary>
public sealed class ChatHistoryAiService
{
    private readonly HttpClient _http;

    public ChatHistoryAiService(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
    }

    public async Task<IReadOnlyList<ChatHistoryEntry>?> CleanChatLinesAsync(
        IReadOnlyList<string> rawLines,
        ChatAiRequestOptions options,
        CancellationToken token
    )
    {
        if (rawLines == null || rawLines.Count == 0)
        {
            return [];
        }

        string numbered = string.Join("\n", rawLines.Select((line, i) => $"{i + 1}. {line}"));
        string systemPrompt =
            "你是英雄联盟国服聊天记录清洗器。把 OCR 识别出的原始行清洗并修复明显错别字（如[队伍1->[队伍]、德坞西业->德玛西亚、一存活->存活），去除行首图标噪点，严禁编造不存在的聊天内容。只输出合法 JSON 数组，不要输出任何解释或代码块标记。每项格式：{\"kind\":\"team|all|ping|system\",\"sender\":\"玩家名或空\",\"champion\":\"英雄名或空\",\"text\":\"正文\",\"masked\":false}。规则：带[队伍]用team，带[所有人]用all，无频道前缀的队友信号/技能/存活播报用ping，系统提示/击杀/推塔/帮助命令用system。";

        string? content = await SendChatCompletionAsync(
            options,
            systemPrompt,
            $"请清洗以下 {rawLines.Count} 行聊天记录：\n{numbered}",
            temperature: 0.1,
            maxTokens: Math.Clamp(rawLines.Count * 70, 512, 3072),
            token
        );

        return ChatHistoryEntry.TryParseJson(content);
    }

    public async Task<IReadOnlyList<string>> SuggestRepliesAsync(
        IReadOnlyList<ChatHistoryEntry> entries,
        ChatAiRequestOptions options,
        CancellationToken token
    )
    {
        if (entries == null || entries.Count == 0)
        {
            return [];
        }

        IEnumerable<ChatHistoryEntry> recent = entries
            .Where(e => e.Kind is ChatMessageKind.Team or ChatMessageKind.All)
            .TakeLast(10);
        string context = string.Join("\n", recent.Select(e => e.FormatPlainText()));
        if (string.IsNullOrWhiteSpace(context))
        {
            context = string.Join("\n", entries.TakeLast(8).Select(e => e.FormatPlainText()));
        }

        string systemPrompt =
            "你是英雄联盟玩家聊天助手。根据最近几条对局聊天，给出 3 条简短、自然、不超过 18 个字的中文回复建议（覆盖：1.稳健沟通/配合 2.轻松幽默 3.简短战术提醒），不含脏话。只输出 JSON 字符串数组，例如 [\"稳住打团能赢\",\"别急发育一下\",\"这波先看龙\"]，不要输出任何多余文字。";

        string? content = await SendChatCompletionAsync(
            options,
            systemPrompt,
            $"最近聊天：\n{context}",
            temperature: 0.65,
            maxTokens: 220,
            token
        );

        return ParseStringArray(content);
    }

    public static IReadOnlyList<string> ParseStringArray(string? rawResponse)
    {
        if (string.IsNullOrWhiteSpace(rawResponse))
        {
            return [];
        }

        string json = ChatHistoryEntry.ExtractJsonArray(rawResponse);
        if (string.IsNullOrEmpty(json))
        {
            return [];
        }

        try
        {
            JArray array = JArray.Parse(json);
            return array
                .Select(item => (item.Value<string>() ?? string.Empty).Trim())
                .Where(text => text.Length > 0)
                .Take(4)
                .ToArray();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private async Task<string?> SendChatCompletionAsync(
        ChatAiRequestOptions options,
        string systemPrompt,
        string userPrompt,
        double temperature,
        int maxTokens,
        CancellationToken token
    )
    {
        string baseUrl = (options.Endpoint ?? string.Empty).Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(baseUrl))
        {
            return null;
        }

        string url = baseUrl.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? baseUrl
            : $"{baseUrl}/chat/completions";

        var payload = new JObject
        {
            ["model"] = string.IsNullOrWhiteSpace(options.Model) ? "local-model" : options.Model.Trim(),
            ["temperature"] = temperature,
            ["max_tokens"] = maxTokens,
            ["stream"] = false,
            ["think"] = false,
            ["chat_template_kwargs"] = new JObject { ["enable_thinking"] = false },
            ["options"] = new JObject { ["num_gpu"] = options.UseGpu ? -1 : 0 },
            ["messages"] = new JArray
            {
                new JObject { ["role"] = "system", ["content"] = systemPrompt },
                new JObject { ["role"] = "user", ["content"] = userPrompt },
            },
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(payload.ToString(Formatting.None), Encoding.UTF8, "application/json"),
        };
        if (!string.IsNullOrWhiteSpace(options.ApiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.ApiKey.Trim());
        }

        using HttpResponseMessage response = await _http.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        string body = await response.Content.ReadAsStringAsync(token);
        JObject root = JObject.Parse(body);
        return root["choices"]?[0]?["message"]?["content"]?.Value<string>();
    }
}
