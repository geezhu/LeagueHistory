using League.Infrastructure;

namespace League.Tests.Infrastructure;

/// <summary>
/// The scoreboard's icons kept for the whole run. Each test uses a cache of its own and a loader that counts its calls,
/// so nothing reads the disk or the network.
/// </summary>
public class ScoreboardIconCacheTests
{
    private readonly ScoreboardIconCache _cache = new();
    private int _calls;

    [Fact]
    public async Task LoadAsync_TheLoaderHasAnImage_CachesItWithItsTexts()
    {
        await ScoreboardIconCache.LoadAsync(1, _cache.Items, Loader(withImage: true));

        Assert.Equal(("装备", "说明"), (_cache.Items[1].Item2, _cache.Items[1].Item3));
    }

    [Fact]
    public async Task LoadAsync_TheLoaderHasNoImage_LeavesItOut()
    {
        await ScoreboardIconCache.LoadAsync(1, _cache.Items, Loader(withImage: false));

        Assert.False(_cache.Items.ContainsKey(1));
    }

    [Fact]
    public async Task LoadAsync_AlreadyCached_DoesNotAskAgain()
    {
        await ScoreboardIconCache.LoadAsync(1, _cache.Items, Loader(withImage: true));

        await ScoreboardIconCache.LoadAsync(1, _cache.Items, Loader(withImage: true));

        Assert.Equal(1, _calls);
    }

    [Fact]
    public async Task LoadAsync_TheLoaderThrows_LeavesItOutWithoutThrowing()
    {
        await ScoreboardIconCache.LoadAsync(
            1,
            _cache.Items,
            _ => Task.FromException<(Image?, string, string)>(new IOException("磁盘不可读"))
        );

        Assert.False(_cache.Items.ContainsKey(1));
    }

    [Fact]
    public async Task LoadAsync_OneKind_LeavesTheOtherKindsAlone()
    {
        await ScoreboardIconCache.LoadAsync(1, _cache.Items, Loader(withImage: true));

        Assert.Empty(_cache.Champions);
    }

    private Func<int, Task<(Image?, string, string)>> Loader(bool withImage) =>
        _ =>
        {
            _calls++;
            Image? image = withImage ? new Bitmap(4, 4) : null;
            return Task.FromResult((image, "装备", "说明"));
        };
}
