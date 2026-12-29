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

public sealed record ChatHistoryEntry(ChatMessageKind Kind, string Sender, string Champion, string Text, bool Masked)
{
    private static readonly Regex PlayerMessageRegex = new(
        @"^(?<tag>[\[【\(（]?(?:队伍|所有人|Team|All)[\]】\)）|1]?)?\s*(?<sender>[^:：()（）]{1,24}?)\s*[（(](?<champ>[^()（）]{1,16})[）)]\s*[:：]\s*(?<body>.+)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant
    );

    private static readonly string[] SystemPrefixes =
    [
        "输入/help",
        "可用命令",
        "目前暂不可发送信号",
        "/note",
        "写入MyNotes",
        "错误",
        "用法",
        "已经选择了位置",
        "已摧毁",
        "已经击杀了",
    ];

    public string FormatPlainText()
    {
        if (Kind == ChatMessageKind.System || string.IsNullOrWhiteSpace(Sender))
        {
            return Text;
        }

        string tag = Kind switch
        {
            ChatMessageKind.Team => "[队伍] ",
            ChatMessageKind.All => "[所有人] ",
            _ => string.Empty,
        };
        string champ = string.IsNullOrWhiteSpace(Champion) ? string.Empty : $" ({Champion})";
        return $"{tag}{Sender}{champ}: {Text}";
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

            entries.Add(ParseDeterministic(raw));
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

        if (IsLikelySystemLine(line))
        {
            return new ChatHistoryEntry(ChatMessageKind.System, string.Empty, string.Empty, line, masked);
        }

        Match match = PlayerMessageRegex.Match(line);
        if (!match.Success)
        {
            return new ChatHistoryEntry(ChatMessageKind.System, string.Empty, string.Empty, line, masked);
        }

        string tag = match.Groups["tag"].Value.Trim();
        string sender = CleanPrefixNoise(match.Groups["sender"].Value);
        string champ = match.Groups["champ"].Value.Trim();
        string body = match.Groups["body"].Value.Trim();

        ChatMessageKind kind;
        if (tag.Contains("所有人", StringComparison.Ordinal) || tag.Contains("All", StringComparison.OrdinalIgnoreCase))
        {
            kind = ChatMessageKind.All;
        }
        else if (
            tag.Contains("队伍", StringComparison.Ordinal) || tag.Contains("Team", StringComparison.OrdinalIgnoreCase)
        )
        {
            kind = ChatMessageKind.Team;
        }
        else
        {
            // In LoL CN chat, ping/status announcements omit the [队伍]/[所有人] prefix.
            kind = ChatMessageKind.Ping;
        }

        return new ChatHistoryEntry(kind, sender, champ, body, masked);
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
                list.Add(new ChatHistoryEntry(kind, sender, champion, text, masked));
            }

            return list.Count > 0 ? list : null;
        }
        catch (JsonException)
        {
            return null;
        }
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

    private static bool IsLikelySystemLine(string line)
    {
        foreach (string prefix in SystemPrefixes)
        {
            if (line.Contains(prefix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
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
