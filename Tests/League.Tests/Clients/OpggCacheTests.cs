using League.Clients;
using League.Tests.Support;
using Newtonsoft.Json.Linq;

namespace League.Tests.Clients;

/// <summary>
/// OP.GG answers kept in memory and on disk. Each test writes to a folder of its own and moves a clock of its own, so
/// nothing touches the user's cache and nothing waits.
/// </summary>
public class OpggCacheTests : IDisposable
{
    private const string Path = "/api/kr/champions/ranked/103/mid?tier=gold_plus";

    private readonly TempFolder _folder = new("opggcache");
    private DateTime _now = new(2026, 10, 26, 12, 0, 0, DateTimeKind.Utc);

    public void Dispose()
    {
        _folder.Dispose();
        GC.SuppressFinalize(this);
    }

    [Fact]
    public void Find_NothingStored_ReturnsNull()
    {
        var cache = Cache();

        Assert.Null(cache.Find(Path));
    }

    [Fact]
    public void Find_StoredByAnotherCache_IsReadFromDisk()
    {
        Cache().Store(Path, Answer("15.1"));

        var entry = Cache().Find(Path);

        Assert.Equal("15.1", (string?)entry?.Data["meta"]?["version"]);
    }

    [Fact]
    public void Find_StoredByAnotherCache_KeepsWhenItWasFetched()
    {
        Cache().Store(Path, Answer("15.1"));

        var entry = Cache().Find(Path);

        Assert.Equal(_now, entry?.FetchedUtc);
    }

    [Fact]
    public void Find_InMemoryOnly_LeavesNothingOnDisk()
    {
        new OpggCache(folder: null, () => _now).Store(Path, Answer("15.1"));

        Assert.Empty(Directory.GetFiles(_folder.Root));
    }

    [Fact]
    public void Find_ADamagedFile_IsNoAnswer()
    {
        Cache().Store(Path, Answer("15.1"));
        File.WriteAllText(Directory.GetFiles(_folder.Root, "*.json").Single(), "{ not json");

        Assert.Null(Cache().Find(Path));
    }

    [Theory]
    [InlineData(23, true)]
    [InlineData(25, false)]
    public void IsFresh_AgainstADayLongLifetime_DependsOnItsAge(int hours, bool fresh)
    {
        var cache = Cache();
        cache.Store(Path, Answer("15.1"));
        var entry = cache.Find(Path)!;

        _now = _now.AddHours(hours);

        Assert.Equal(fresh, cache.IsFresh(entry));
    }

    [Fact]
    public void IsFresh_AShorterLifetime_AppliesAtOnce()
    {
        var cache = Cache();
        cache.Store(Path, Answer("15.1"));
        _now = _now.AddMinutes(45);

        cache.Lifetime = TimeSpan.FromMinutes(30);

        Assert.False(cache.IsFresh(cache.Find(Path)!));
    }

    [Fact]
    public void Store_MoreThanTheLimit_DropsTheOldestFiles()
    {
        var cache = Cache();
        var paths = Enumerable.Range(0, 610).Select(i => $"/api/kr/champions/ranked/{i}/mid?tier=all").ToArray();

        Array.ForEach(paths, path => cache.Store(path, Answer("15.1")));

        Assert.Equal(600, Directory.GetFiles(_folder.Root, "*.json").Length);
    }

    [Fact]
    public async Task LockAsync_TheSamePath_WaitsForTheFirstHolder()
    {
        var cache = Cache();
        var first = await cache.LockAsync(Path, CancellationToken.None);

        var second = cache.LockAsync(Path, CancellationToken.None);
        bool waited = !second.IsCompleted;
        first.Dispose();
        (await second).Dispose();

        Assert.True(waited);
    }

    [Fact]
    public async Task LockAsync_AnotherPath_DoesNotWait()
    {
        var cache = Cache();
        using var first = await cache.LockAsync(Path, CancellationToken.None);

        var other = cache.LockAsync(Path + "&other", CancellationToken.None);

        Assert.True(other.IsCompletedSuccessfully);
        (await other).Dispose();
    }

    private OpggCache Cache() => new(_folder.Root, () => _now);

    private static JObject Answer(string version) => new() { ["meta"] = new JObject { ["version"] = version } };
}
