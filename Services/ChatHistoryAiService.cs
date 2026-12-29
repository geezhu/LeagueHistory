using System.Drawing;
using System.Drawing.Imaging;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace League.Services;

public sealed record ChatAiRequestOptions(string Endpoint, string Model, string ApiKey, bool UseGpu);

public interface IChatReplyToolProvider
{
    string ExecuteTool(string toolName, string argumentsJson);
}

public sealed record ChatAiMatchContext(
    string SelfChampion,
    string GameTimeText,
    IReadOnlyList<string> AllyChampions,
    IReadOnlyList<string> EnemyChampions
)
{
    public string FormatRosterHint()
    {
        var all = AllyChampions
            .Concat(EnemyChampions)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        return all.Length == 0 ? string.Empty : $"本局英雄名单：{string.Join("、", all)}。";
    }

    public string FormatReplyHint()
    {
        var parts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(SelfChampion))
        {
            parts.Add($"我的英雄：{SelfChampion}");
        }

        if (!string.IsNullOrWhiteSpace(GameTimeText))
        {
            parts.Add($"对局时间：{GameTimeText}");
        }

        string roster = FormatRosterHint();
        if (!string.IsNullOrEmpty(roster))
        {
            parts.Add(roster);
        }

        return string.Join("；", parts);
    }
}

/// <summary>
/// OpenAI-compatible client (works with local llama-server, Ollama, or cloud APIs like DeepSeek/Qwen/OpenAI) for
/// cleaning OCR player chat lines and generating tool-assisted in-game replies.
/// </summary>
public sealed class ChatHistoryAiService
{
    private const int MaxToolCallRounds = 3;
    private readonly HttpClient _http;

    public ChatHistoryAiService(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(45) };
    }

    public async Task<IReadOnlyList<ChatHistoryEntry>?> CleanChatLinesAsync(
        IReadOnlyList<string> rawLines,
        ChatAiRequestOptions options,
        CancellationToken token,
        ChatAiMatchContext? matchContext = null
    )
    {
        if (rawLines == null || rawLines.Count == 0)
        {
            return [];
        }

        IReadOnlyList<ChatHistoryEntry> baseline = ChatHistoryEntry.ParseLines(rawLines);
        if (baseline.Count == 0)
        {
            return [];
        }

        var playerIndices = new List<int>();
        for (int i = 0; i < baseline.Count; i++)
        {
            if (baseline[i].Kind is ChatMessageKind.Team or ChatMessageKind.All)
            {
                playerIndices.Add(i);
            }
        }

        if (playerIndices.Count == 0)
        {
            return baseline;
        }

        string rosterHint = matchContext?.FormatRosterHint() ?? string.Empty;
        string systemPrompt = $"""
            你是英雄联盟国服玩家聊天 OCR 错别字纠错器。输入是一个 JSON 字符串数组（每项是玩家发的一句纯聊天正文）。
            {rosterHint}
            请只修复明显的 OCR 错别字和尾部多余乱码（例如"德坞西业"->"德玛西亚"），严禁增删条目、严禁合并拆分、严禁添加玩家名或[队伍]前缀。
            输出长度与输入完全相同的合法 JSON 字符串数组，不要输出任何解释或代码块标记。
            """;

        const int batchSize = 12;
        var merged = baseline.ToList();
        int aiUpdatedBatches = 0;

        for (int offset = 0; offset < playerIndices.Count; offset += batchSize)
        {
            int count = Math.Min(batchSize, playerIndices.Count - offset);
            List<int> sliceIndices = playerIndices.Skip(offset).Take(count).ToList();
            string inputJson = JsonConvert.SerializeObject(sliceIndices.Select(idx => merged[idx].Text).ToArray());

            var messages = new JArray
            {
                new JObject { ["role"] = "system", ["content"] = systemPrompt },
                new JObject { ["role"] = "user", ["content"] = inputJson },
            };

            JObject? message = await SendChatCompletionMessageAsync(
                options,
                messages,
                tools: null,
                temperature: 0.1,
                maxTokens: Math.Clamp(count * 40, 256, 1024),
                token
            );
            string? content = message?["content"]?.Value<string>();

            IReadOnlyList<string> cleanedBodies = ParseStringArray(content, maxCount: count + 2);
            if (cleanedBodies.Count == count)
            {
                aiUpdatedBatches++;
                for (int i = 0; i < count; i++)
                {
                    int targetIdx = sliceIndices[i];
                    string body = string.IsNullOrWhiteSpace(cleanedBodies[i])
                        ? merged[targetIdx].Text
                        : cleanedBodies[i];
                    merged[targetIdx] = ChatHistoryEntry.NormalizeEntry(merged[targetIdx] with { Text = body });
                }
            }
            else
            {
                IReadOnlyList<ChatHistoryEntry>? structured = ChatHistoryEntry.TryParseJson(content);
                if (structured != null && structured.Count == count)
                {
                    aiUpdatedBatches++;
                    for (int i = 0; i < count; i++)
                    {
                        merged[sliceIndices[i]] = structured[i];
                    }
                }
            }
        }

        return aiUpdatedBatches > 0 ? merged : null;
    }

    public async Task<IReadOnlyList<string>> SuggestRepliesAsync(
        IReadOnlyList<ChatHistoryEntry> entries,
        ChatAiRequestOptions options,
        CancellationToken token,
        ChatAiMatchContext? matchContext = null,
        IChatReplyToolProvider? toolProvider = null,
        bool enableTools = true,
        string? userInstruction = null
    )
    {
        string instruction = (userInstruction ?? string.Empty).Trim();
        if ((entries == null || entries.Count == 0) && string.IsNullOrEmpty(instruction))
        {
            return [];
        }

        List<ChatHistoryEntry> playerEntries = (entries ?? [])
            .Where(e => e.Kind is ChatMessageKind.Team or ChatMessageKind.All)
            .TakeLast(10)
            .ToList();
        if (playerEntries.Count == 0 && entries != null && entries.Count > 0)
        {
            playerEntries = entries.TakeLast(8).ToList();
        }

        string context = string.Join("\n", playerEntries.Select(e => e.FormatPlainText()));
        string latestLine = playerEntries.Count > 0 ? playerEntries[^1].Text : string.Empty;
        string matchHint = matchContext?.FormatReplyHint() ?? string.Empty;
        bool useTools = enableTools && toolProvider != null;
        string toolHint = useTools
            ? "如果需要了解当前战况、全场 10 人 KDA/出装、双方 Tier/熟练度/开黑情报、敌方闪现冷却或近期信号，可先调用工具查询，再给出更贴合战局的回复。"
            : string.Empty;

        string systemPrompt = $"""
            你是英雄联盟玩家聊天回复助手。{matchHint}
            {toolHint}
            请给出 3 条自然口语化的中文聊天选项供玩家点选发送（一般 10–35 字，若玩家有明确长度或风格要求则按要求）。
            最终只输出包含 3 个字符串的合法 JSON 数组（格式：["选项1","选项2","选项3"]），不要输出任何其他文字。
            """;

        string userPrompt;
        if (!string.IsNullOrEmpty(instruction))
        {
            string historyBlock = string.IsNullOrEmpty(context) ? "（暂无提取聊天记录）" : context;
            userPrompt =
                $"最近聊天记录：\n{historyBlock}\n\n玩家要求：{instruction}\n请严格按玩家要求生成 3 条不同表达的中文聊天选项：";
        }
        else
        {
            userPrompt =
                $"最近聊天记录：\n{context}\n\n请针对最后一句「{latestLine}」生成 3 条不同语气的直接回复（1.直接回应/配合 2.轻松幽默 3.战术建议）：";
        }

        var messages = new JArray
        {
            new JObject { ["role"] = "system", ["content"] = systemPrompt },
            new JObject { ["role"] = "user", ["content"] = userPrompt },
        };

        JArray? tools = useTools ? BuildReplyToolsSchema() : null;
        string? finalContent = null;

        for (int round = 0; round <= MaxToolCallRounds; round++)
        {
            JObject? assistantMsg;
            try
            {
                assistantMsg = await SendChatCompletionMessageAsync(
                    options,
                    messages,
                    round < MaxToolCallRounds ? tools : null,
                    temperature: 0.72,
                    maxTokens: 1024,
                    token
                );
            }
            catch (HttpRequestException ex)
                when (tools != null && ex.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity)
            {
                // Some endpoints reject the "tools" parameter; retry once cleanly without tools.
                tools = null;
                assistantMsg = await SendChatCompletionMessageAsync(
                    options,
                    messages,
                    tools: null,
                    temperature: 0.72,
                    maxTokens: 1024,
                    token
                );
            }

            if (assistantMsg == null)
            {
                break;
            }

            JArray? toolCalls = assistantMsg["tool_calls"] as JArray;
            if (toolCalls != null && toolCalls.Count > 0 && toolProvider != null && round < MaxToolCallRounds)
            {
                messages.Add(assistantMsg.DeepClone());
                foreach (JToken callToken in toolCalls)
                {
                    if (callToken is not JObject call)
                    {
                        continue;
                    }

                    string callId = call.Value<string>("id") ?? $"call_{round}";
                    string fnName = call["function"]?.Value<string>("name") ?? string.Empty;
                    string fnArgs = call["function"]?.Value<string>("arguments") ?? "{}";
                    string toolOutput = ExecuteToolSafely(toolProvider, fnName, fnArgs);
                    messages.Add(
                        new JObject
                        {
                            ["role"] = "tool",
                            ["tool_call_id"] = callId,
                            ["content"] = toolOutput,
                        }
                    );
                }

                continue;
            }

            finalContent = assistantMsg["content"]?.Value<string>();
            break;
        }

        return ParseStringArray(finalContent);
    }

    public async Task<IReadOnlyList<string>> RecognizeChatImageAsync(
        Bitmap image,
        ChatAiRequestOptions options,
        CancellationToken token,
        ChatAiMatchContext? matchContext = null
    )
    {
        if (image == null || image.Width <= 0 || image.Height <= 0)
        {
            return [];
        }

        string base64Png = EncodeBitmapAsPngBase64(image);
        string rosterHint = matchContext?.FormatRosterHint() ?? string.Empty;
        string prompt = $"""
            请逐行准确提取这张英雄联盟国服游戏聊天框截图中的全部文字。{rosterHint}
            要求：
            1. 严格按从上到下顺序，每条聊天占数组一项，不要遗漏任何一行，也不要编造不存在的内容；
            2. 保留完整前缀（如时间戳 25:39、[队伍]、[所有人]、玩家名 (英雄): 正文），自动修复明显截断的括号或标点；
            3. 忽略左侧训练模式图标栏和地图背景图案；
            4. 只输出合法 JSON 字符串数组，不要输出任何解释或代码块标记。
            """;

        var messages = new JArray
        {
            new JObject
            {
                ["role"] = "user",
                ["content"] = new JArray
                {
                    new JObject { ["type"] = "text", ["text"] = prompt },
                    new JObject
                    {
                        ["type"] = "image_url",
                        ["image_url"] = new JObject { ["url"] = $"data:image/png;base64,{base64Png}" },
                    },
                },
            },
        };

        JObject? assistantMsg = await SendChatCompletionMessageAsync(
            options,
            messages,
            tools: null,
            temperature: 0.1,
            maxTokens: 2048,
            token
        );
        string? content = assistantMsg?["content"]?.Value<string>();
        IReadOnlyList<string> parsed = ParseStringArray(content, maxCount: 60);
        if (parsed.Count > 0)
        {
            return parsed;
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            return [];
        }

        return content
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.Length >= 2 && !line.StartsWith("```", StringComparison.Ordinal))
            .ToArray();
    }

    private static string EncodeBitmapAsPngBase64(Bitmap image)
    {
        using var ms = new MemoryStream();
        image.Save(ms, ImageFormat.Png);
        return Convert.ToBase64String(ms.ToArray());
    }

    public async Task<IReadOnlyList<string>> FetchModelsAsync(string endpoint, string apiKey, CancellationToken token)
    {
        string baseUrl = (endpoint ?? string.Empty).Trim().TrimEnd('/');
        if (string.IsNullOrEmpty(baseUrl))
        {
            return [];
        }

        string url = baseUrl.EndsWith("/models", StringComparison.OrdinalIgnoreCase) ? baseUrl : $"{baseUrl}/models";
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
        }

        using HttpResponseMessage response = await _http.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        string body = await response.Content.ReadAsStringAsync(token);
        return ParseModelIds(body);
    }

    public static IReadOnlyList<string> ParseModelIds(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return [];
        }

        try
        {
            JToken root = JToken.Parse(rawJson);
            JArray? list = root as JArray ?? root["data"] as JArray ?? root["models"] as JArray;
            if (list == null)
            {
                return [];
            }

            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (JToken item in list)
            {
                string? id =
                    item.Type == JTokenType.String
                        ? item.Value<string>()
                        : (item["id"]?.Value<string>() ?? item["name"]?.Value<string>());
                if (!string.IsNullOrWhiteSpace(id))
                {
                    ids.Add(id.Trim());
                }
            }

            return ids.OrderBy(id => id, StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static IReadOnlyList<string> ParseStringArray(string? rawResponse, int maxCount = 4)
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
                .Where(item => item.Type == JTokenType.String)
                .Select(item => (item.Value<string>() ?? string.Empty).Trim())
                .Take(maxCount)
                .ToArray();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string ExecuteToolSafely(IChatReplyToolProvider provider, string toolName, string argsJson)
    {
        try
        {
            return provider.ExecuteTool(toolName, argsJson);
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Data, $"回复工具 {toolName} 执行失败", ex);
            return $"{{\"error\":\"tool_failed\"}}";
        }
    }

    private static JArray BuildReplyToolsSchema() =>
        new()
        {
            CreateToolDef("get_match_overview", "获取当前对局时间、我的英雄、KDA、经济、复活倒计时和兵线/出装概览。"),
            CreateToolDef(
                "get_scoreboard",
                "获取全场 10 名英雄的实时 KDA、参团率、等级、存活/复活秒数、核心装备与双方总人头。"
            ),
            CreateToolDef(
                "get_match_intel",
                "获取双方 10 人的英雄 Tier 梯队、熟练度成就、开黑组队（几排）、连死赏金、敌方物法伤害占比与当前海克斯胜率。"
            ),
            CreateToolDef(
                "get_enemy_status",
                "获取敌方 5 名英雄的等级、存活/复活倒计时及已记录的闪现/召唤师技能冷却剩余秒数。"
            ),
            CreateToolDef("get_recent_pings", "获取聊天中最近 10 条队友信号、技能冷却播报与击杀/推塔系统消息。"),
            CreateToolDef("get_team_roster", "获取本局友方和敌方所有英雄名称列表。"),
        };

    private static JObject CreateToolDef(string name, string description) =>
        new()
        {
            ["type"] = "function",
            ["function"] = new JObject
            {
                ["name"] = name,
                ["description"] = description,
                ["parameters"] = new JObject { ["type"] = "object", ["properties"] = new JObject() },
            },
        };

    private async Task<JObject?> SendChatCompletionMessageAsync(
        ChatAiRequestOptions options,
        JArray messages,
        JArray? tools,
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
            ["messages"] = messages,
        };

        if (IsLocalEndpoint(url))
        {
            payload["think"] = false;
            payload["chat_template_kwargs"] = new JObject { ["enable_thinking"] = false };
            payload["options"] = new JObject { ["num_gpu"] = options.UseGpu ? -1 : 0 };
        }

        if (tools != null && tools.Count > 0)
        {
            payload["tools"] = tools;
            payload["tool_choice"] = "auto";
        }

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
        return root["choices"]?[0]?["message"] as JObject;
    }

    private static bool IsLocalEndpoint(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)
        && (
            string.Equals(uri.Host, "127.0.0.1", StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Host, "localhost", StringComparison.OrdinalIgnoreCase)
        );
}
