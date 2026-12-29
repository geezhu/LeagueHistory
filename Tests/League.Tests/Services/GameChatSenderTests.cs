using League.Clients;
using League.Models;
using League.Services;
using League.Tests.Support;
using Newtonsoft.Json.Linq;

namespace League.Tests.Services;

public class GameChatSenderTests : IAsyncLifetime
{
    private readonly TempFolder _folder = new("game-chat-sender");
    private readonly List<ChatSendDiagnostics> _diagnostics = [];
    private readonly List<LcuSession> _sessions = [];

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (ChatSendDiagnostics diagnostics in _diagnostics)
        {
            await diagnostics.FlushAsync();
        }

        foreach (LcuSession session in _sessions)
        {
            session.Dispose();
        }

        _folder.Dispose();
    }

    private ChatSendDiagnostics CreateDiagnostics()
    {
        ChatSendDiagnostics diagnostics = new(_folder.File($"tier-chat-{_diagnostics.Count}.log"));
        _diagnostics.Add(diagnostics);
        return diagnostics;
    }

    private LcuSession CreateSession()
    {
        LcuSession session = new();
        _sessions.Add(session);
        return session;
    }

    [Fact]
    public async Task HandleMyTeamAsync_CustomMessageWithMultipleLines_TypesTrimmedLinesAndReportsComplete()
    {
        ChatSendDiagnostics diagnostics = CreateDiagnostics();
        FakeChatSendHost host = new() { IsCustomMode = true, CustomContent = "  第一行  \r\n\r\n第二行\n  " };
        string? typedPayload = null;
        GameChatSender sender = new(
            host,
            chatMessageBuilder: null,
            CreateSession(),
            new GameChatSendEnvironment
            {
                HasInputPermission = () => true,
                GetGameForegroundState = () => (true, "已匹配游戏窗口"),
                ModifiersReleased = () => true,
                GetGameflowPhaseAsync = _ => Task.FromResult("InProgress"),
                TypeInGameMessageAsync = (payload, canContinue) =>
                {
                    typedPayload = payload;
                    return Task.FromResult((canContinue(), (string?)null));
                },
                Diagnostics = diagnostics,
            }
        );

        await sender.HandleMyTeamAsync();
        await diagnostics.FlushAsync();
        string logText = await File.ReadAllTextAsync(diagnostics.LogPath);

        Assert.Equal("第一行\n第二行", typedPayload);
        Assert.Equal("input-complete", diagnostics.Current.Stage);
        Assert.Contains("[input] 正在输入 2 条消息", logText, StringComparison.Ordinal);
        Assert.DoesNotContain("第一行", logText, StringComparison.Ordinal);
        Assert.DoesNotContain("第二行", logText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HandleMyTeamAsync_CustomMessageWaitsForModifiers_SendsOnceReleased()
    {
        ChatSendDiagnostics diagnostics = CreateDiagnostics();
        FakeChatSendHost host = new() { IsCustomMode = true, CustomContent = "组合键测试" };
        int checks = 0;
        string? typedPayload = null;
        GameChatSender sender = new(
            host,
            chatMessageBuilder: null,
            CreateSession(),
            new GameChatSendEnvironment
            {
                HasInputPermission = () => true,
                GetGameForegroundState = () => (true, "已匹配游戏窗口"),
                ModifiersReleased = () => ++checks >= 3,
                GetGameflowPhaseAsync = _ => Task.FromResult("InProgress"),
                TypeInGameMessageAsync = (payload, canContinue) =>
                {
                    typedPayload = payload;
                    return Task.FromResult((canContinue(), (string?)null));
                },
                Diagnostics = diagnostics,
                ModifierWaitTimeout = TimeSpan.FromSeconds(1),
                ModifierPollInterval = TimeSpan.FromMilliseconds(5),
            }
        );

        await sender.HandleMyTeamAsync();
        await diagnostics.FlushAsync();
        string logText = await File.ReadAllTextAsync(diagnostics.LogPath);

        Assert.Equal("组合键测试", typedPayload);
        Assert.Equal("input-complete", diagnostics.Current.Stage);
        Assert.Contains("[modifiers] 请松开 Ctrl、Shift、Alt、Win", logText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HandleMyTeamAsync_ModifiersStayPressed_AbortsWithModifiersDiagnostic()
    {
        ChatSendDiagnostics diagnostics = CreateDiagnostics();
        FakeChatSendHost host = new() { IsCustomMode = true, CustomContent = "不会发送" };
        bool typed = false;
        GameChatSender sender = new(
            host,
            chatMessageBuilder: null,
            CreateSession(),
            new GameChatSendEnvironment
            {
                HasInputPermission = () => true,
                GetGameForegroundState = () => (true, "已匹配游戏窗口"),
                ModifiersReleased = () => false,
                GetGameflowPhaseAsync = _ => Task.FromResult("InProgress"),
                TypeInGameMessageAsync = (_, _) =>
                {
                    typed = true;
                    return Task.FromResult((true, (string?)null));
                },
                Diagnostics = diagnostics,
                ModifierWaitTimeout = TimeSpan.FromMilliseconds(40),
                ModifierPollInterval = TimeSpan.FromMilliseconds(5),
            }
        );

        await sender.HandleMyTeamAsync();

        Assert.False(typed);
        Assert.Equal("modifiers", diagnostics.Current.Stage);
        Assert.Contains("仍未松开", diagnostics.Current.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HandleMyTeamAsync_CustomMessageEmpty_ReportsUnavailableWithoutTyping()
    {
        ChatSendDiagnostics diagnostics = CreateDiagnostics();
        FakeChatSendHost host = new() { IsCustomMode = true, CustomContent = "   \r\n  " };
        bool typed = false;
        GameChatSender sender = new(
            host,
            chatMessageBuilder: null,
            CreateSession(),
            new GameChatSendEnvironment
            {
                HasInputPermission = () => true,
                GetGameForegroundState = () => (true, "已匹配游戏窗口"),
                ModifiersReleased = () => true,
                GetGameflowPhaseAsync = _ => Task.FromResult("InProgress"),
                TypeInGameMessageAsync = (_, _) =>
                {
                    typed = true;
                    return Task.FromResult((true, (string?)null));
                },
                Diagnostics = diagnostics,
            }
        );

        await sender.HandleMyTeamAsync();

        Assert.False(typed);
        Assert.Equal("unavailable", diagnostics.Current.Stage);
        Assert.Contains("自定义消息内容为空", diagnostics.Current.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HandleFullTeamAsync_GameNotForeground_ReportsForegroundWithoutTyping()
    {
        ChatSendDiagnostics diagnostics = CreateDiagnostics();
        FakeChatSendHost host = new() { IsCustomMode = true, CustomContent = "前台检查" };
        bool typed = false;
        GameChatSender sender = new(
            host,
            chatMessageBuilder: null,
            CreateSession(),
            new GameChatSendEnvironment
            {
                HasInputPermission = () => true,
                GetGameForegroundState = () => (false, "当前前台不是游戏窗口"),
                ModifiersReleased = () => true,
                GetGameflowPhaseAsync = _ => Task.FromResult("InProgress"),
                TypeInGameMessageAsync = (_, _) =>
                {
                    typed = true;
                    return Task.FromResult((true, (string?)null));
                },
                Diagnostics = diagnostics,
            }
        );

        await sender.HandleFullTeamAsync();

        Assert.False(typed);
        Assert.Equal("foreground", diagnostics.Current.Stage);
        Assert.Contains("当前前台不是游戏窗口", diagnostics.Current.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HandleMyTeamAsync_AlreadySending_ReportsBusyAndReleasesGateAfterFirstCompletes()
    {
        ChatSendDiagnostics diagnostics = CreateDiagnostics();
        FakeChatSendHost host = new() { IsCustomMode = true, CustomContent = "并发测试" };
        TaskCompletionSource<bool> firstEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource<bool> releaseFirst = new(TaskCreationOptions.RunContinuationsAsynchronously);
        int typeCalls = 0;
        GameChatSender sender = new(
            host,
            chatMessageBuilder: null,
            CreateSession(),
            new GameChatSendEnvironment
            {
                HasInputPermission = () => true,
                GetGameForegroundState = () => (true, "已匹配游戏窗口"),
                ModifiersReleased = () => true,
                GetGameflowPhaseAsync = _ => Task.FromResult("InProgress"),
                TypeInGameMessageAsync = async (_, _) =>
                {
                    int call = Interlocked.Increment(ref typeCalls);
                    if (call == 1)
                    {
                        firstEntered.TrySetResult(true);
                        await releaseFirst.Task;
                    }

                    return (true, null);
                },
                Diagnostics = diagnostics,
            }
        );

        Task first = sender.HandleMyTeamAsync();
        await firstEntered.Task;
        await sender.HandleMyTeamAsync();
        string stageWhileBusy = diagnostics.Current.Stage;
        releaseFirst.TrySetResult(true);
        await first;
        await sender.HandleMyTeamAsync();

        Assert.Equal("busy", stageWhileBusy);
        Assert.Equal(2, typeCalls);
        Assert.Equal("input-complete", diagnostics.Current.Stage);
    }

    private sealed class FakeChatSendHost : IChatSendHost
    {
        public bool IsClosing { get; set; }

        public bool IsCustomMode { get; set; }

        public string CustomContent { get; set; } = string.Empty;

        public IReadOnlyDictionary<long, PlayerMatchInfo> CachedPlayerInfos { get; } =
            new Dictionary<long, PlayerMatchInfo>();

        public JArray? CachedMyTeam { get; set; }

        public JArray? CachedEnemyTeam { get; set; }

        public string? GameMode { get; set; }

        public LeagueConfig? GetAppConfig() => new();

        public Task<(bool isCustomMode, string content)> ReadSendSettingsAsync() =>
            Task.FromResult((IsCustomMode, CustomContent));

        public void ShowTeamsLayout() { }

        public void ResetChampSelectSnapshot() { }
    }
}
