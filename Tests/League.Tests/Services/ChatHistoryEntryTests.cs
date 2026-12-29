using League.Services;

namespace League.Tests.Services;

public sealed class ChatHistoryEntryTests
{
    [Fact]
    public void ParseDeterministic_TeamMessageWithOcrBracketNoise_ClassifiesAsTeam()
    {
        ChatHistoryEntry entry = ChatHistoryEntry.ParseDeterministic("[队伍1混学家(暗夜猎手）:你在干什么？");

        Assert.Equal(ChatMessageKind.Team, entry.Kind);
        Assert.Equal("混学家", entry.Sender);
        Assert.Equal("暗夜猎手", entry.Champion);
        Assert.Equal("你在干什么？", entry.Text);
        Assert.False(entry.Masked);
    }

    [Fact]
    public void ParseDeterministic_AllChatMessage_ClassifiesAsAll()
    {
        ChatHistoryEntry entry = ChatHistoryEntry.ParseDeterministic("[所有人]对手A（亚索）：***别跑");

        Assert.Equal(ChatMessageKind.All, entry.Kind);
        Assert.Equal("对手A", entry.Sender);
        Assert.Equal("亚索", entry.Champion);
        Assert.Equal("***别跑", entry.Text);
        Assert.True(entry.Masked);
    }

    [Fact]
    public void ParseDeterministic_PingWithoutChannelPrefix_ClassifiesAsPing()
    {
        ChatHistoryEntry entry = ChatHistoryEntry.ParseDeterministic("×混学家(暗夜猎手):不灭狂雷闪现");

        Assert.Equal(ChatMessageKind.Ping, entry.Kind);
        Assert.Equal("混学家", entry.Sender);
        Assert.Equal("暗夜猎手", entry.Champion);
        Assert.Equal("不灭狂雷闪现", entry.Text);
    }

    [Fact]
    public void ParseDeterministic_SystemHint_ClassifiesAsSystem()
    {
        ChatHistoryEntry entry = ChatHistoryEntry.ParseDeterministic("目前暂不可发送信号，请稍后再试。");

        Assert.Equal(ChatMessageKind.System, entry.Kind);
        Assert.Equal(string.Empty, entry.Sender);
        Assert.Equal("目前暂不可发送信号，请稍后再试。", entry.Text);
    }

    [Fact]
    public void TryParseJson_MarkdownWrappedJsonArray_ExtractsStructuredEntries()
    {
        string raw = """
            ```json
            [
              {"kind":"team","sender":"混学家","champion":"暗夜猎手","text":"德玛西亚","masked":false},
              {"kind":"ping","sender":"混学家","champion":"暗夜猎手","text":"不灭狂雷 闪现","masked":false}
            ]
            ```
            """;

        IReadOnlyList<ChatHistoryEntry>? parsed = ChatHistoryEntry.TryParseJson(raw);

        Assert.NotNull(parsed);
        Assert.Equal(2, parsed.Count);
        Assert.Equal(ChatMessageKind.Team, parsed[0].Kind);
        Assert.Equal("德玛西亚", parsed[0].Text);
        Assert.Equal(ChatMessageKind.Ping, parsed[1].Kind);
    }
}
