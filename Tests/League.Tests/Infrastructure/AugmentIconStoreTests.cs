using System.Net;
using League.Infrastructure;
using League.Models;

namespace League.Tests.Infrastructure;

/// <summary>
/// Every augment's icons kept on disk. The client stub has the small icons and, like the real client for most
/// augments, none of the large art; the public stub stands for CommunityDragon. Each test keeps its icons in a folder of
/// its own.
/// </summary>
public class AugmentIconStoreTests : IDisposable
{
    private const string SmallIcon = "/lol-game-data/assets/ASSETS/UX/Kiwi/Augments/Icons/Bees_small.png";

    private readonly string _folder = Path.Combine(
        Path.GetTempPath(),
        "league-augment-icons-" + Guid.NewGuid().ToString("N")
    );
    private readonly Host _client = new(small: Png(24), large: null);
    private readonly HttpClient _clientHttp;

    public AugmentIconStoreTests()
    {
        _clientHttp = new HttpClient(_client) { BaseAddress = new Uri("https://lcu.invalid") };
    }

    public void Dispose()
    {
        _clientHttp.Dispose();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
        GC.SuppressFinalize(this);
    }

    [Fact]
    public async Task GetArtAsync_OnlyThePublicCopyHasIt_ReturnsItReduced()
    {
        var store = Store(new Host(small: null, large: Png(256)));

        using var art = await store.GetArtAsync(Augment(1), _clientHttp, CancellationToken.None);

        Assert.Equal(new Size(64, 64), art?.Size);
    }

    [Fact]
    public async Task GetArtAsync_DownloadedOnce_IsReadFromDiskByAnotherStore()
    {
        var first = new Host(small: null, large: Png(256));
        using (await Store(first).GetArtAsync(Augment(1), _clientHttp, CancellationToken.None)) { }
        var second = new Host(small: null, large: Png(256));

        using var art = await Store(second).GetArtAsync(Augment(1), _clientHttp, CancellationToken.None);

        Assert.NotNull(art);
        Assert.Equal(0, second.Requests);
    }

    [Fact]
    public async Task GetSmallAsync_TheClientHasIt_ReturnsItAtItsOwnSize()
    {
        var store = Store(new Host(small: null, large: null));

        using var icon = await store.GetSmallAsync(Augment(1), _clientHttp, CancellationToken.None);

        Assert.Equal(new Size(24, 24), icon?.Size);
    }

    [Fact]
    public async Task GetArtAsync_InTheOldFolderBesideTheProgram_IsCopiedWithoutDownloading()
    {
        string legacy = Path.Combine(_folder, "legacy");
        Directory.CreateDirectory(Path.Combine(legacy, "augments-large"));
        await File.WriteAllBytesAsync(Path.Combine(legacy, "augments-large", "1.png"), Png(256));
        var host = new Host(small: null, large: Png(256));
        var store = new AugmentIconStore(
            Path.Combine(_folder, "icons"),
            legacy,
            new HttpClient(host),
            "https://cdn.invalid"
        );

        using var art = await store.GetArtAsync(Augment(1), _clientHttp, CancellationToken.None);

        Assert.NotNull(art);
        Assert.Equal(0, host.Requests);
    }

    [Fact]
    public async Task DownloadAllAsync_NeitherHostHasIt_IsRememberedForThePatchByAnotherStore()
    {
        await Store(new Host(small: null, large: null)).DownloadAllAsync([Augment(1)], _clientHttp, "16.21");
        var second = new Host(small: null, large: null);

        await Store(second).DownloadAllAsync([Augment(1)], _clientHttp, "16.21");

        Assert.Equal(0, second.Requests);
    }

    [Fact]
    public async Task DownloadAllAsync_TheClientAnswers400ForArtItLacks_IsRememberedAsMissing()
    {
        using var client = new HttpClient(new Host(small: Png(24), large: null, lacking: HttpStatusCode.BadRequest))
        {
            BaseAddress = new Uri("https://lcu.invalid"),
        };
        await Store(new Host(small: null, large: null)).DownloadAllAsync([Augment(1)], client, "16.21");
        var second = new Host(small: null, large: null);

        await Store(second).DownloadAllAsync([Augment(1)], client, "16.21");

        Assert.Equal(0, second.Requests);
    }

    [Fact]
    public async Task DownloadAllAsync_ANewPatch_AsksAgainForArtTheLastOneLacked()
    {
        await Store(new Host(small: null, large: null)).DownloadAllAsync([Augment(1)], _clientHttp, "16.21");
        var second = new Host(small: null, large: Png(256));

        await Store(second).DownloadAllAsync([Augment(1)], _clientHttp, "16.22");

        Assert.Equal(1, second.Requests);
    }

    [Fact]
    public async Task DownloadAllAsync_ThePublicHostFailed_IsNotRememberedAsMissing()
    {
        await Store(Host.Failing()).DownloadAllAsync([Augment(1)], _clientHttp, "16.21");
        var second = new Host(small: null, large: Png(256));

        await Store(second).DownloadAllAsync([Augment(1)], _clientHttp, "16.21");

        Assert.Equal(1, second.Requests);
    }

    [Fact]
    public async Task GetArtAsync_FailedEarlierInThisRun_IsNotAskedAgainForAPage()
    {
        var host = Host.Failing();
        var store = Store(host);
        await store.GetArtAsync(Augment(1), _clientHttp, CancellationToken.None);

        await store.GetArtAsync(Augment(1), _clientHttp, CancellationToken.None);

        Assert.Equal(1, host.Requests);
    }

    [Fact]
    public async Task DownloadAllAsync_FailedEarlierInThisRun_AsksAgain()
    {
        var host = Host.Failing();
        var store = Store(host);
        await store.GetArtAsync(Augment(1), _clientHttp, CancellationToken.None);

        await store.DownloadAllAsync([Augment(1)], _clientHttp, "16.21");

        Assert.Equal(2, host.Requests);
    }

    [Fact]
    public async Task DownloadAllAsync_Retry_AsksAgainForArtKnownToBeMissing()
    {
        var host = new Host(small: null, large: null);
        var store = Store(host);
        await store.DownloadAllAsync([Augment(1)], _clientHttp, "16.21");

        await store.DownloadAllAsync([Augment(1)], _clientHttp, "16.21", retry: true);

        Assert.Equal(2, host.Requests);
    }

    [Fact]
    public async Task DownloadAllAsync_ABodyThatIsNotAnImage_CountsAsFailed()
    {
        var store = Store(new Host(small: null, large: "<html>代理错误</html>"u8.ToArray()));

        var summary = await store.DownloadAllAsync([Augment(1)], _clientHttp, "16.21");

        Assert.Equal(1, summary.Failed);
    }

    [Fact]
    public async Task DownloadAllAsync_EverythingOnDisk_ReportsNoProgress()
    {
        var store = Store(new Host(small: null, large: Png(256)));
        await store.DownloadAllAsync([Augment(1)], _clientHttp, "16.21");
        int reports = 0;

        await store.DownloadAllAsync([Augment(1)], _clientHttp, "16.21", progress: (_, _) => reports++);

        Assert.Equal(0, reports);
    }

    [Fact]
    public async Task DownloadAllAsync_TheFirstOnesAllFail_LeavesTheRestForLater()
    {
        var host = Host.Failing();
        using var offlineClient = new HttpClient(Host.Failing()) { BaseAddress = new Uri("https://lcu.invalid") };
        var augments = Enumerable.Range(1, 100).Select(Augment).ToArray();

        var summary = await Store(host).DownloadAllAsync(augments, offlineClient, "16.21");

        // A hundred augments are two hundred icons; only the first few are asked for.
        Assert.InRange(host.Requests, 1, 50);
        Assert.Equal(200, summary.Failed);
    }

    [Fact]
    public async Task DownloadAllAsync_Cancelled_Throws()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Store(new Host(small: null, large: Png(256)))
                .DownloadAllAsync([Augment(1)], _clientHttp, "16.21", token: cancelled.Token)
        );
    }

    private AugmentIconStore Store(Host publicHost) =>
        new(Path.Combine(_folder, "icons"), legacyFolder: null, new HttpClient(publicHost), "https://cdn.invalid");

    private static AugmentInfo Augment(int id) =>
        new()
        {
            Id = id,
            Name = $"强化 {id}",
            Description = "",
            IconPath = SmallIcon,
            Rarity = "kGold",
        };

    private static byte[] Png(int size)
    {
        using var bitmap = new Bitmap(size, size);
        using var stream = new MemoryStream();
        bitmap.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
        return stream.ToArray();
    }

    // Answers a small icon and large art with what it has, a 404 (or the given status) for what it lacks, or a 503 for
    // everything.
    private sealed class Host(
        byte[]? small,
        byte[]? large,
        bool fail = false,
        HttpStatusCode lacking = HttpStatusCode.NotFound
    ) : HttpMessageHandler
    {
        private int _requests;

        public int Requests => _requests;

        public static Host Failing() => new(small: null, large: null, fail: true);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Interlocked.Increment(ref _requests);
            byte[]? body = request.RequestUri!.AbsolutePath.EndsWith("_large.png", StringComparison.OrdinalIgnoreCase)
                ? large
                : small;
            var response =
                fail ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : body == null ? new HttpResponseMessage(lacking)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
            return Task.FromResult(response);
        }
    }
}
