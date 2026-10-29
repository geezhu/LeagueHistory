using League.Models;
using League.Services;
using League.Tests.Support;
using Newtonsoft.Json.Linq;

namespace League.Tests.Services;

public sealed class GameBarAugmentScanTests : IDisposable
{
    private const string Session = "instance:game";
    private const string Id = "0123456789abcdef0123456789abcdef";
    private const long Now = 1_800_000_000_000;

    private static readonly AugmentNameMatch[] Cards =
    [
        new(AugmentFrames.StandsFirm, "屹立不倒", 1, 1),
        new(AugmentFrames.BurstOfLife, "生机迸发", 1, 1),
        new(AugmentFrames.CrownsWeight, "王冠之重", 1, 1),
    ];

    private readonly TempFolder _folder = new("augment-scan");
    private readonly GameBarAugmentScan _scan;
    private int _scans;

    public GameBarAugmentScanTests() => _scan = new GameBarAugmentScan(new WidgetFiles(() => _folder.Root));

    [Fact]
    public async Task PollAsync_NewRequest_AnswersWithTheCardsLeftToRight()
    {
        await StartGameAsync();
        WriteRequest();

        await PollAsync(Found);
        await _scan.Running;

        var status = Status();
        Assert.Equal("done", (string?)status["state"]);
        Assert.True((bool?)status["complete"]);
        Assert.Equal(Id, (string?)status["id"]);
        Assert.Equal(Cards.Select(card => card.Id), ((JArray)status["cards"]!).Select(card => (int)card["id"]!));
    }

    [Fact]
    public async Task PollAsync_AugmentsFoundInChat_AnswersWithEachTeammatesSlot()
    {
        var rell = AugmentFrames.Teammates[0];
        await StartGameAsync();
        WriteRequest();

        await PollAsync(_ =>
            Task.FromResult(AugmentScanResult.FoundInChat([new(rell, new(AugmentFrames.DualWield, "双刀流", 1, 1))]))
        );
        await _scan.Running;

        var status = Status();
        var pick = Assert.Single((JArray)status["picks"]!);
        Assert.Equal("chat", (string?)status["kind"]);
        Assert.Equal(rell.Slot, (int)pick["slot"]!);
        Assert.Equal(rell.ChampionId, (int)pick["championId"]!);
        Assert.Equal(AugmentFrames.DualWield, (int)pick["id"]!);
    }

    [Fact]
    public async Task PollAsync_ScanFindsNothing_AnswersWithTheReason()
    {
        await StartGameAsync();
        WriteRequest();

        await PollAsync(_ => Task.FromResult(AugmentScanResult.Failed("画面上没有海克斯三选一")));
        await _scan.Running;

        var status = Status();
        Assert.Equal("failed", (string?)status["state"]);
        Assert.Equal("画面上没有海克斯三选一", (string?)status["message"]);
        Assert.Empty((JArray)status["cards"]!);
    }

    [Fact]
    public async Task PollAsync_SameRequestReadTwice_ScansOnce()
    {
        await StartGameAsync();
        WriteRequest();

        await PollAsync(Found);
        await _scan.Running;
        await PollAsync(Found);
        await _scan.Running;

        Assert.Equal(1, _scans);
    }

    [Fact]
    public async Task PollAsync_GameChangesWhileScanning_DoesNotAnswerLate()
    {
        var release = new TaskCompletionSource();
        await StartGameAsync();
        WriteRequest();
        await PollAsync(async token =>
        {
            await release.Task.WaitAsync(token);
            return AugmentScanResult.Found(Cards);
        });

        await _scan.PollAsync("instance:next-game", true, Found, Now, CancellationToken.None);
        release.SetResult();
        await _scan.Running;

        Assert.False(File.Exists(_folder.File(GameBarAugmentScan.StatusFile)));
    }

    [Fact]
    public async Task PollAsync_ScanningNotOffered_LeavesTheRequestUnanswered()
    {
        await _scan.PollAsync(Session, false, Found, Now, CancellationToken.None);
        WriteRequest();

        await _scan.PollAsync(Session, false, Found, Now, CancellationToken.None);
        await _scan.Running;
        bool answeredWhileOff = File.Exists(_folder.File(GameBarAugmentScan.StatusFile));
        await StartGameAsync();
        WriteRequest();
        await PollAsync(Found);
        await _scan.Running;

        Assert.False(answeredWhileOff);
        Assert.Equal(1, _scans);
    }

    public void Dispose()
    {
        _scan.Dispose();
        _folder.Dispose();
    }

    private Task<AugmentScanResult> Found(CancellationToken token)
    {
        Interlocked.Increment(ref _scans);
        return Task.FromResult(AugmentScanResult.Found(Cards));
    }

    // The first poll for a game only takes it up and clears what an earlier game left; requests are read afterwards.
    private Task StartGameAsync() => _scan.PollAsync(Session, true, Found, Now, CancellationToken.None);

    private Task PollAsync(Func<CancellationToken, Task<AugmentScanResult>> scan) =>
        _scan.PollAsync(Session, true, scan, Now, CancellationToken.None);

    private void WriteRequest() =>
        File.WriteAllText(
            _folder.File(GameBarAugmentScan.RequestFile),
            new JObject
            {
                ["protocol"] = 1,
                ["id"] = Id,
                ["session"] = Session,
                ["createdAt"] = Now - 500,
            }.ToString()
        );

    private JObject Status() => JObject.Parse(File.ReadAllText(_folder.File(GameBarAugmentScan.StatusFile)));
}
