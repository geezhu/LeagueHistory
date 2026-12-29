using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace League.Services;

public enum ChatMessageKind
{
    Team,
    All,
    Ping,
    System,
}

public enum ChatMessageSubKind
{
    None,
    SystemHelp,
    SystemSignalCooldown,
    SystemRoleSelected,
    SystemObjectiveOrKill,
    SystemSurrenderOrConnection,
    PingSurvival,
    PingRune,
    PingSkillOrItem,
    PingMapAlert,
    PingProgressOrCooldown,
}

public sealed record ChatHistoryEntry(
    ChatMessageKind Kind,
    string Sender,
    string Champion,
    string Text,
    bool Masked,
    ChatMessageSubKind SubKind = ChatMessageSubKind.None,
    string Timestamp = ""
)
{
    private static readonly Regex LeadingTimestampRegex = new(
        @"^(?<time>\d{1,2}[:：]\d{2})\s*(?<rest>.+)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant
    );

    private static readonly Regex PlayerMessageRegex = new(
        @"^(?<tag>[\[【\(（]?(?:队伍|所有人|Team|All)[\]】\)）|1]?)?\s*(?<sender>[^:：()（）]{1,24}?)\s*[（(](?<champ>[^:：()（）]{1,16})(?:[）)]\s*[:：]?|[）)]?\s*[:：])\s*(?<body>.+)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant
    );

    private static readonly Regex RoleSelectedRegex = new(
        @"^(?<hero>[^\s:：]{1,16}?)已经?选择了位置[:：]\s*(?<role>上路|打野|中路|下路|辅助)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant
    );

    private static readonly string[] ObjectiveOrKillTokens =
    [
        "已摧毁",
        "摧毁了",
        "已经击杀了",
        "击杀了",
        "第一滴血",
        "大杀特杀",
        "主宰比赛",
        "无人能挡",
        "变态杀戮",
        "如同神一般",
        "超越神了",
        "终结了",
        "召唤了峡谷先锋",
        "元素亚龙",
        "纳什男爵",
        "远古巨龙",
        "虚空巢虫",
        "厄塔汗",
        "全军出击",
        "小兵还有",
    ];

    private static readonly string[] SurrenderOrConnTokens =
    [
        "发起了投降",
        "同意投降",
        "拒绝投降",
        "投降投票",
        "已重新连接",
        "已退出游戏",
        "已断开连接",
    ];

    private static readonly string[] OtherSystemTokens =
    [
        "可用命令",
        "/note",
        "写入MyNotes",
        "错误",
        "用法",
        "你已经限制了自己对聊天的使用",
        "你已解除静音",
        "未知的命令",
    ];

    private static readonly string[] KeystoneRunes =
    [
        "不灭之握",
        "余震",
        "守护者",
        "征服者",
        "致命节奏",
        "强攻",
        "迅捷步法",
        "电刑",
        "黑暗收割",
        "丛刃",
        "召唤：艾黎",
        "艾黎",
        "奥术彗星",
        "相位猛冲",
        "冰川增幅",
        "启封的秘籍",
        "先攻",
        "冥火之触",
    ];

    private static readonly string[] MapAlertTokens =
    [
        "正在路上",
        "正在前往",
        "请求协助",
        "敌方不见踪影",
        "注意撤退",
        "视野",
    ];

    public string FormatPlainText()
    {
        string timePrefix = string.IsNullOrWhiteSpace(Timestamp) ? string.Empty : $"{Timestamp} ";
        if (Kind == ChatMessageKind.System || string.IsNullOrWhiteSpace(Sender))
        {
            return $"{timePrefix}{Text}";
        }

        string tag = Kind switch
        {
            ChatMessageKind.Team => "[队伍] ",
            ChatMessageKind.All => "[所有人] ",
            _ => string.Empty,
        };
        string champ = string.IsNullOrWhiteSpace(Champion) ? string.Empty : $" ({Champion})";
        return $"{timePrefix}{tag}{Sender}{champ}: {Text}";
    }

    public static IReadOnlyList<ChatHistoryEntry> ParseLines(IReadOnlyList<string> rawLines)
    {
        if (rawLines == null || rawLines.Count == 0)
        {
            return [];
        }

        var entries = new List<ChatHistoryEntry>(rawLines.Count);
        foreach (string raw in rawLines)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            ChatHistoryEntry parsed = ParseDeterministic(raw);
            if (entries.Count > 0 && IsWrappedContinuationLine(parsed, entries[^1]))
            {
                ChatHistoryEntry prev = entries[^1];
                entries[^1] = prev with { Text = prev.Text + parsed.Text };
                continue;
            }

            entries.Add(parsed);
        }

        return entries;
    }

    public static ChatHistoryEntry ParseDeterministic(string rawLine)
    {
        string line = (rawLine ?? string.Empty).Trim();
        bool masked = InGameChatHistoryScanner.IsMaskedLine(line);
        if (line.Length == 0)
        {
            return new ChatHistoryEntry(ChatMessageKind.System, string.Empty, string.Empty, string.Empty, false);
        }

        string timestamp = string.Empty;
        Match timeMatch = LeadingTimestampRegex.Match(line);
        if (timeMatch.Success)
        {
            timestamp = timeMatch.Groups["time"].Value.Replace('：', ':');
            line = timeMatch.Groups["rest"].Value.Trim();
        }

        if (TryCanonicalizeSystemLine(line, out string canonicalSystem, out ChatMessageSubKind sysSub))
        {
            return new ChatHistoryEntry(
                ChatMessageKind.System,
                string.Empty,
                string.Empty,
                canonicalSystem,
                masked,
                sysSub,
                timestamp
            );
        }

        Match match = PlayerMessageRegex.Match(line);
        if (!match.Success)
        {
            return new ChatHistoryEntry(
                ChatMessageKind.System,
                string.Empty,
                string.Empty,
                CleanBodyOcrArtifacts(line),
                masked,
                ChatMessageSubKind.None,
                timestamp
            );
        }

        string tag = match.Groups["tag"].Value.Trim();
        string sender = CleanPrefixNoise(match.Groups["sender"].Value);
        string champ = match.Groups["champ"].Value.Trim();
        string body = CleanBodyOcrArtifacts(match.Groups["body"].Value);

        if (tag.Contains("所有人", StringComparison.Ordinal) || tag.Contains("All", StringComparison.OrdinalIgnoreCase))
        {
            return new ChatHistoryEntry(
                ChatMessageKind.All,
                sender,
                champ,
                body,
                masked,
                ChatMessageSubKind.None,
                timestamp
            );
        }

        if (tag.Contains("队伍", StringComparison.Ordinal) || tag.Contains("Team", StringComparison.OrdinalIgnoreCase))
        {
            return new ChatHistoryEntry(
                ChatMessageKind.Team,
                sender,
                champ,
                body,
                masked,
                ChatMessageSubKind.None,
                timestamp
            );
        }

        // In LoL CN chat, ping/status announcements omit the [队伍]/[所有人] prefix.
        ChatMessageSubKind pingSub = ClassifyPingBody(body);
        return new ChatHistoryEntry(ChatMessageKind.Ping, sender, champ, body, masked, pingSub, timestamp);
    }

    public static IReadOnlyList<ChatHistoryEntry>? TryParseJson(string? rawResponse)
    {
        if (string.IsNullOrWhiteSpace(rawResponse))
        {
            return null;
        }

        string json = ExtractJsonArray(rawResponse);
        if (string.IsNullOrEmpty(json))
        {
            return null;
        }

        try
        {
            JArray array = JArray.Parse(json);
            var list = new List<ChatHistoryEntry>(array.Count);
            foreach (JToken token in array)
            {
                if (token is not JObject obj)
                {
                    continue;
                }

                string text = (obj.Value<string>("text") ?? string.Empty).Trim();
                if (string.IsNullOrEmpty(text))
                {
                    continue;
                }

                string kindStr = (obj.Value<string>("kind") ?? "system").Trim().ToLowerInvariant();
                ChatMessageKind kind = kindStr switch
                {
                    "team" => ChatMessageKind.Team,
                    "all" => ChatMessageKind.All,
                    "ping" => ChatMessageKind.Ping,
                    _ => ChatMessageKind.System,
                };
                string sender = (obj.Value<string>("sender") ?? string.Empty).Trim();
                string champion = (obj.Value<string>("champion") ?? string.Empty).Trim();
                bool masked = obj.Value<bool?>("masked") ?? InGameChatHistoryScanner.IsMaskedLine(text);
                list.Add(NormalizeEntry(new ChatHistoryEntry(kind, sender, champion, text, masked)));
            }

            return list.Count > 0 ? list : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static ChatHistoryEntry NormalizeEntry(ChatHistoryEntry entry)
    {
        string text = (entry.Text ?? string.Empty).Trim();
        bool masked = entry.Masked || InGameChatHistoryScanner.IsMaskedLine(text);
        if (TryCanonicalizeSystemLine(text, out string canonicalSystem, out ChatMessageSubKind sysSub))
        {
            return new ChatHistoryEntry(
                ChatMessageKind.System,
                string.Empty,
                string.Empty,
                canonicalSystem,
                masked,
                sysSub
            );
        }

        // Small models (e.g. 0.8B) sometimes copy the full "[队伍] 玩家 (英雄): 正文" line into "text" and hallucinate
        // the sender field; re-parse to keep only the clean body and true sender/champion/kind.
        Match embedded = PlayerMessageRegex.Match(text);
        if (embedded.Success)
        {
            ChatHistoryEntry reparsed = ParseDeterministic(text);
            return reparsed with { Masked = masked || reparsed.Masked };
        }

        string sender = CleanPrefixNoise(entry.Sender ?? string.Empty);
        string champion = (entry.Champion ?? string.Empty).Trim();
        text = CleanBodyOcrArtifacts(text);
        if (entry.Kind == ChatMessageKind.System)
        {
            return new ChatHistoryEntry(
                ChatMessageKind.System,
                string.Empty,
                string.Empty,
                text,
                masked,
                entry.SubKind
            );
        }

        ChatMessageSubKind subKind =
            entry.Kind == ChatMessageKind.Ping ? ClassifyPingBody(text) : ChatMessageSubKind.None;
        return new ChatHistoryEntry(entry.Kind, sender, champion, text, masked, subKind);
    }

    public static string CleanBodyOcrArtifacts(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string cleaned = text.Trim();
        while (cleaned.Length > 1 && IsUnmatchedTrailingClose(cleaned))
        {
            cleaned = cleaned[..^1].TrimEnd();
        }

        cleaned = Regex.Replace(
            cleaned,
            @"\s*[一－—\-]\s*(存活|阵亡|准备就绪|已就绪|\d+秒内重生|\d+\s*/\s*\d+)",
            " - $1",
            RegexOptions.CultureInvariant
        );
        return cleaned;
    }

    private static bool IsWrappedContinuationLine(ChatHistoryEntry current, ChatHistoryEntry previous)
    {
        if (
            current.Kind != ChatMessageKind.System
            || !string.IsNullOrEmpty(current.Timestamp)
            || current.SubKind != ChatMessageSubKind.None
            || current.Text.Length is 0 or > 6
        )
        {
            return false;
        }

        if (previous.Text.Length < 12)
        {
            return false;
        }

        char prevEnd = previous.Text[^1];
        return prevEnd is not ('。' or '！' or '!' or '？' or '?' or ')');
    }

    public static string ExtractJsonArray(string raw)
    {
        int start = raw.IndexOf('[');
        int end = raw.LastIndexOf(']');
        if (start < 0 || end <= start)
        {
            return string.Empty;
        }

        return raw[start..(end + 1)];
    }

    private static bool TryCanonicalizeSystemLine(string line, out string canonical, out ChatMessageSubKind subKind)
    {
        if (
            line.Contains("获取命令列表", StringComparison.Ordinal)
            || line.Contains("/help", StringComparison.OrdinalIgnoreCase)
        )
        {
            if (line.Contains("获取命令列表", StringComparison.Ordinal))
            {
                canonical = "输入/help获取命令列表";
                subKind = ChatMessageSubKind.SystemHelp;
                return true;
            }
        }

        if (line.Contains("暂不可发送信号", StringComparison.Ordinal))
        {
            canonical = "目前暂不可发送信号，请稍后再试。";
            subKind = ChatMessageSubKind.SystemSignalCooldown;
            return true;
        }

        Match roleMatch = RoleSelectedRegex.Match(line);
        if (roleMatch.Success)
        {
            canonical = $"{roleMatch.Groups["hero"].Value}已经选择了位置：{roleMatch.Groups["role"].Value}";
            subKind = ChatMessageSubKind.SystemRoleSelected;
            return true;
        }

        if (ContainsAny(line, ObjectiveOrKillTokens))
        {
            canonical = CleanBodyOcrArtifacts(line);
            subKind = ChatMessageSubKind.SystemObjectiveOrKill;
            return true;
        }

        if (ContainsAny(line, SurrenderOrConnTokens))
        {
            canonical = CleanBodyOcrArtifacts(line);
            subKind = ChatMessageSubKind.SystemSurrenderOrConnection;
            return true;
        }

        if (ContainsAny(line, OtherSystemTokens))
        {
            canonical = CleanBodyOcrArtifacts(line);
            subKind = ChatMessageSubKind.None;
            return true;
        }

        canonical = string.Empty;
        subKind = ChatMessageSubKind.None;
        return false;
    }

    private static ChatMessageSubKind ClassifyPingBody(string body)
    {
        if (
            body.Contains("存活", StringComparison.Ordinal)
            || body.Contains("阵亡", StringComparison.Ordinal)
            || body.Contains("重生", StringComparison.Ordinal)
        )
        {
            return ChatMessageSubKind.PingSurvival;
        }

        if (ContainsAny(body, KeystoneRunes))
        {
            return ChatMessageSubKind.PingRune;
        }

        if (ContainsAny(body, MapAlertTokens))
        {
            return ChatMessageSubKind.PingMapAlert;
        }

        if (
            body.Contains("准备就绪", StringComparison.Ordinal)
            || body.Contains("已就绪", StringComparison.Ordinal)
            || body.Contains("冷却", StringComparison.Ordinal)
            || body.Contains("还有", StringComparison.Ordinal)
            || body.Contains("级", StringComparison.Ordinal)
            || body.Contains('%')
            || body.Contains('/')
        )
        {
            return ChatMessageSubKind.PingProgressOrCooldown;
        }

        return ChatMessageSubKind.PingSkillOrItem;
    }

    private static bool ContainsAny(string text, string[] tokens)
    {
        foreach (string token in tokens)
        {
            if (text.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsUnmatchedTrailingClose(string text)
    {
        char last = text[^1];
        return last switch
        {
            '）' or ')' => CountChars(text, '(', '（') < CountChars(text, ')', '）'),
            '】' or ']' => CountChars(text, '[', '【') < CountChars(text, ']', '】'),
            _ => false,
        };
    }

    private static int CountChars(string text, char a, char b)
    {
        int count = 0;
        foreach (char ch in text)
        {
            if (ch == a || ch == b)
            {
                count++;
            }
        }

        return count;
    }

    private static string CleanPrefixNoise(string sender)
    {
        string trimmed = sender.Trim();
        while (
            trimmed.Length > 1 && trimmed[0] is '×' or '■' or '一' or '二' or '》' or 'Q' or '*' or '-' or '|' or '1'
        )
        {
            trimmed = trimmed[1..].TrimStart();
        }

        return trimmed;
    }
}
