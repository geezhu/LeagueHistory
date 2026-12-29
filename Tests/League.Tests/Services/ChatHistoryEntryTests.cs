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

    [Fact]
    public void TryParseJson_SmallModelRepeatsPrefixInTextOrMisclassifiesSystem_NormalizesCleanly()
    {
        string raw = """
            [
              {"kind":"team","sender":"暗夜猎手","champion":"暗夜猎手","text":"暗夜猎手已经选择了位置：下路","masked":false},
              {"kind":"team","sender":"暗夜猎手","champion":"暗夜猎手","text":"[队伍]混学家 (暗夜猎手)：1","masked":false}
            ]
            """;

        IReadOnlyList<ChatHistoryEntry>? parsed = ChatHistoryEntry.TryParseJson(raw);

        Assert.NotNull(parsed);
        Assert.Equal(2, parsed.Count);
        Assert.Equal(ChatMessageKind.System, parsed[0].Kind);
        Assert.Equal(string.Empty, parsed[0].Sender);
        Assert.Equal("暗夜猎手已经选择了位置：下路", parsed[0].Text);

        Assert.Equal(ChatMessageKind.Team, parsed[1].Kind);
        Assert.Equal("混学家", parsed[1].Sender);
        Assert.Equal("暗夜猎手", parsed[1].Champion);
        Assert.Equal("1", parsed[1].Text);
    }

    [Fact]
    public void ParseDeterministic_MissingClosingParenInChampionName_StillExtractsCleanBody()
    {
        ChatHistoryEntry entry = ChatHistoryEntry.ParseDeterministic("[队伍混学家（暗夜猎手：5");

        Assert.Equal(ChatMessageKind.Team, entry.Kind);
        Assert.Equal("混学家", entry.Sender);
        Assert.Equal("暗夜猎手", entry.Champion);
        Assert.Equal("5", entry.Text);
    }

    [Fact]
    public void ParseDeterministic_MissingColonAfterClosingParen_StillClassifiesAsPing()
    {
        ChatHistoryEntry entry = ChatHistoryEntry.ParseDeterministic("混学家(暗夜猎手)不灭狂雷闪现");

        Assert.Equal(ChatMessageKind.Ping, entry.Kind);
        Assert.Equal("混学家", entry.Sender);
        Assert.Equal("暗夜猎手", entry.Champion);
        Assert.Equal("不灭狂雷闪现", entry.Text);
    }

    [Fact]
    public void ParseDeterministic_TrailingBracketAndDashOcrArtifacts_CleansSurvivalPing()
    {
        ChatHistoryEntry entry = ChatHistoryEntry.ParseDeterministic("混学家 (暗夜猎手): 暗夜猎手－存活）");

        Assert.Equal(ChatMessageKind.Ping, entry.Kind);
        Assert.Equal(ChatMessageSubKind.PingSurvival, entry.SubKind);
        Assert.Equal("暗夜猎手 - 存活", entry.Text);
    }

    [Fact]
    public void ParseDeterministic_KnownFixedTemplates_SnapToCanonicalTextAndSubKind()
    {
        ChatHistoryEntry help = ChatHistoryEntry.ParseDeterministic("输入help获取命令列表人A");
        ChatHistoryEntry cooldown = ChatHistoryEntry.ParseDeterministic("一自前暂不可发送信号，请稍后再试，");
        ChatHistoryEntry role = ChatHistoryEntry.ParseDeterministic("暗夜猎手已经选择了位置：下路REE");
        ChatHistoryEntry rune = ChatHistoryEntry.ParseDeterministic("混学家(暗夜猎手):不灭狂雷 不灭之握");

        Assert.Equal(ChatMessageSubKind.SystemHelp, help.SubKind);
        Assert.Equal("输入/help获取命令列表", help.Text);
        Assert.Equal(ChatMessageSubKind.SystemSignalCooldown, cooldown.SubKind);
        Assert.Equal("目前暂不可发送信号，请稍后再试。", cooldown.Text);
        Assert.Equal(ChatMessageSubKind.SystemRoleSelected, role.SubKind);
        Assert.Equal("暗夜猎手已经选择了位置：下路", role.Text);
        Assert.Equal(ChatMessageSubKind.PingRune, rune.SubKind);
    }

    [Fact]
    public void ParseDeterministic_LeadingTimestampAndCooldownPing_ParsesTimestampAndNormalizesDash()
    {
        ChatHistoryEntry respawn = ChatHistoryEntry.ParseDeterministic("25:39混学家(暗夜猎手）:暗夜猎手一9秒内重生");
        ChatHistoryEntry flash = ChatHistoryEntry.ParseDeterministic("混学家（暗夜猎手）：闪现一准备就绪");
        ChatHistoryEntry quest = ChatHistoryEntry.ParseDeterministic("混学家（暗夜猎手）：下路任务未完成一0/1350");

        Assert.Equal("25:39", respawn.Timestamp);
        Assert.Equal(ChatMessageKind.Ping, respawn.Kind);
        Assert.Equal(ChatMessageSubKind.PingSurvival, respawn.SubKind);
        Assert.Equal("暗夜猎手 - 9秒内重生", respawn.Text);
        Assert.Equal("闪现 - 准备就绪", flash.Text);
        Assert.Equal("下路任务未完成 - 0/1350", quest.Text);
    }

    [Fact]
    public void ParseLines_WrappedTwoLineSystemMessage_MergesOrphanContinuationLine()
    {
        IReadOnlyList<ChatHistoryEntry> entries = ChatHistoryEntry.ParseLines([
            "你已经限制了自己对聊天的使用。你队伍中的其他玩家将会收到通",
            "知。",
            "你已解除静音。",
        ]);

        Assert.Equal(2, entries.Count);
        Assert.Equal("你已经限制了自己对聊天的使用。你队伍中的其他玩家将会收到通知。", entries[0].Text);
        Assert.Equal("你已解除静音。", entries[1].Text);
    }

    [Theory]
    [InlineData("玩家A发起了投降投票")]
    [InlineData("玩家B已重新连接。")]
    [InlineData("不灭狂雷（电脑）（不灭狂雷）已经击杀了虚空巢虫!")]
    [InlineData("全军出击！")]
    public void ParseDeterministic_ClassicLolSystemAnnouncements_ClassifiesAsSystem(string line)
    {
        ChatHistoryEntry entry = ChatHistoryEntry.ParseDeterministic(line);

        Assert.Equal(ChatMessageKind.System, entry.Kind);
    }
}
