using System.Collections.Concurrent;
using System.Net;
using League.Models;
using League.Services;
using Newtonsoft.Json;

namespace League.Infrastructure
{
    /// <summary>What a download of one icon came to.</summary>
    public enum IconFetch
    {
        Found,

        /// <summary>The host answered that it has no such file.</summary>
        Missing,

        /// <summary>No answer, a timeout, an error status or a body that is not an image; worth trying again later.</summary>
        Failed,
    }

    /// <summary>How a download of every augment's icons went.</summary>
    public sealed record AugmentIconSummary(int Total, int Failed);

    /// <summary>
    /// Every augment's icons on disk, so a scoreboard or a recommendation reads them locally instead of waiting on the
    /// network. Each augment has the client's small icon, a white mask tinted by rarity, and for most of them the
    /// full-colour large art, which the client ships for only a few dozen and CommunityDragon has for the rest.
    ///
    /// <see cref="DownloadAllAsync"/> fetches the whole catalog in the background once; reading one icon looks on disk
    /// first and downloads only what is still missing. Art that neither host has is remembered per patch, so it is not
    /// asked for on every start; a network failure is only remembered until the process ends.
    /// </summary>
    public sealed class AugmentIconStore
    {
        // Bumped whenever how the files are kept changes, so a list of missing art from older rules is not reused.
        public const string RulesVersion = "1";

        private const int ArtSize = 64;
        private const int Parallelism = 4;
        private const int GiveUpAfter = 12;

        // The client's own HttpClient has no overall timeout, so a busy client would hold a scoreboard for 100 s.
        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

        // The art from CommunityDragon goes through its own client: the LCU one carries the client's credentials,
        // which must not reach another host.
        private static readonly Lazy<HttpClient> PublicHttp = new(() =>
        {
            var client = new HttpClient();
            // CommunityDragon refuses requests without a user agent.
            client.DefaultRequestHeaders.UserAgent.ParseAdd("LeagueHistory");
            return client;
        });

        private readonly string _folder;
        private readonly string? _legacyFolder;
        private readonly HttpClient _public;
        private readonly string _publicHost;
        private readonly SemaphoreSlim[] _locks = Enumerable
            .Range(0, 64)
            .Select(_ => new SemaphoreSlim(1, 1))
            .ToArray();
        private readonly object _missingGate = new();
        private readonly ConcurrentDictionary<int, bool> _missingArt = new();
        private readonly ConcurrentDictionary<(bool Large, int Id), bool> _failed = new();
        private string? _patch;

        /// <param name="folder">Where the icons are kept; the shared cache folder by default.</param>
        /// <param name="legacyFolder">
        /// The folder icons used to be cached in, beside the program; files found there are copied over instead of
        /// downloaded again. Null skips it.
        /// </param>
        public AugmentIconStore(
            string? folder = null,
            string? legacyFolder = "",
            HttpClient? publicHttp = null,
            string publicHost = "https://raw.communitydragon.org/latest"
        )
        {
            _folder =
                folder
                ?? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "League",
                    "Cache",
                    "augment-icons"
                );
            _legacyFolder = legacyFolder == "" ? Path.Combine(Application.StartupPath, "Assets") : legacyFolder;
            _public = publicHttp ?? PublicHttp.Value;
            _publicHost = publicHost.TrimEnd('/');
        }

        /// <summary>
        /// The augment's large art, reduced to the size it is drawn at: from disk, else downloaded. Null when neither
        /// host has it or it could not be fetched; the caller then falls back to the small icon.
        /// </summary>
        public async Task<Image?> GetArtAsync(AugmentInfo augment, HttpClient client, CancellationToken token)
        {
            using var art = await GetFileAsync(augment, large: true, client, retry: false, token).ConfigureAwait(false);
            return art == null ? null : Reduce(art);
        }

        /// <summary>The augment's small icon as the client ships it, untinted: from disk, else downloaded.</summary>
        public Task<Image?> GetSmallAsync(AugmentInfo augment, HttpClient client, CancellationToken token) =>
            GetFileAsync(augment, large: false, client, retry: false, token);

        /// <summary>
        /// Brings every augment's icons onto disk. Icons already there are kept. Runs off the UI thread, a few
        /// downloads at a time.
        /// </summary>
        /// <param name="patch">The client's patch, which the list of art that does not exist is kept for.</param>
        /// <param name="retry">Asks again for art known to be missing and for what failed earlier in this run.</param>
        /// <param name="progress">How many of the icons still to fetch are done, out of how many; not called when none are.</param>
        public async Task<AugmentIconSummary> DownloadAllAsync(
            IReadOnlyList<AugmentInfo> augments,
            HttpClient client,
            string? patch,
            bool retry = false,
            Action<int, int>? progress = null,
            CancellationToken token = default
        )
        {
            UsePatch(patch);
            if (retry)
            {
                _failed.Clear();
                ForgetMissingArt();
            }

            var pending = augments
                .SelectMany(augment => new[] { (augment, large: true), (augment, large: false) })
                .Where(item => NeedsDownload(item.augment, item.large))
                .ToList();
            if (pending.Count == 0)
            {
                return new AugmentIconSummary(augments.Count, 0);
            }

            int done = 0;
            int failed = 0;
            progress?.Invoke(0, pending.Count);
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
            try
            {
                await Parallel
                    .ForEachAsync(
                        pending,
                        new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = stop.Token },
                        async (item, itemToken) =>
                        {
                            using var image = await GetFileAsync(
                                    item.augment,
                                    item.large,
                                    client,
                                    retry: true,
                                    itemToken
                                )
                                .ConfigureAwait(false);
                            bool itemFailed = _failed.ContainsKey((item.large, item.augment.Id));
                            int failures = itemFailed ? Interlocked.Increment(ref failed) : Volatile.Read(ref failed);
                            int finished = Interlocked.Increment(ref done);
                            // Without a network every icon would wait for its timeout and log a line; once the first
                            // ones have all failed, the rest is left for the next start or a retry.
                            if (failures >= GiveUpAfter && failures == finished)
                            {
                                await stop.CancelAsync().ConfigureAwait(false);
                            }
                            progress?.Invoke(finished, pending.Count);
                        }
                    )
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                AppLog.Shared.Warn(LogCategory.Data, $"海克斯图标连续 {GiveUpAfter} 个下载失败，本次不再下载");
                return new AugmentIconSummary(augments.Count, pending.Count - (done - failed));
            }
            return new AugmentIconSummary(augments.Count, failed);
        }

        private bool NeedsDownload(AugmentInfo augment, bool large)
        {
            if (string.IsNullOrEmpty(augment.IconPath) || File.Exists(FilePath(large, augment.Id)))
            {
                return false;
            }

            return !large
                || AugmentResourceLoader.LargeArtPath(augment.IconPath) != null && !_missingArt.ContainsKey(augment.Id);
        }

        // One icon: on disk, copied from the old folder beside the program, or downloaded. A read for a page does not
        // ask again for what failed earlier in this run, so a host that is down costs one timeout rather than one per
        // icon; the background download does ask again.
        private async Task<Image?> GetFileAsync(
            AugmentInfo augment,
            bool large,
            HttpClient client,
            bool retry,
            CancellationToken token
        )
        {
            string? clientPath = large ? AugmentResourceLoader.LargeArtPath(augment.IconPath) : augment.IconPath;
            if (string.IsNullOrEmpty(clientPath))
            {
                return null;
            }

            string path = FilePath(large, augment.Id);
            var gate = _locks[(int)((uint)HashCode.Combine(large, augment.Id) % (uint)_locks.Length)];
            await gate.WaitAsync(token).ConfigureAwait(false);
            try
            {
                if (ReadImage(path) is { } cached)
                {
                    return cached;
                }

                if (CopyLegacy(large, augment.Id, path) && ReadImage(path) is { } copied)
                {
                    return copied;
                }

                if (large && _missingArt.ContainsKey(augment.Id) || !retry && _failed.ContainsKey((large, augment.Id)))
                {
                    return null;
                }

                var (result, bytes) = await FetchAsync(client, clientPath, token).ConfigureAwait(false);
                string? publicUrl = large ? AugmentResourceLoader.PublicArtUrl(clientPath, _publicHost) : null;
                if (result != IconFetch.Found && publicUrl != null)
                {
                    var (publicResult, publicBytes) = await FetchAsync(_public, publicUrl, token).ConfigureAwait(false);
                    bytes = publicBytes;
                    // Art counts as missing only when both hosts said so; one that did not answer is asked again.
                    result =
                        publicResult == IconFetch.Missing && result == IconFetch.Missing ? IconFetch.Missing
                        : publicResult == IconFetch.Found ? IconFetch.Found
                        : IconFetch.Failed;
                }

                switch (result)
                {
                    case IconFetch.Found:
                        _failed.TryRemove((large, augment.Id), out _);
                        Save(path, bytes!);
                        return ReadImage(path);
                    case IconFetch.Missing when large:
                        RememberMissingArt(augment.Id);
                        return null;
                    default:
                        _failed[(large, augment.Id)] = true;
                        return null;
                }
            }
            finally
            {
                gate.Release();
            }
        }

        private static async Task<(IconFetch, byte[]?)> FetchAsync(
            HttpClient client,
            string url,
            CancellationToken token
        )
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(RequestTimeout);
            try
            {
                using var response = await client.GetAsync(url, timeout.Token).ConfigureAwait(false);
                // The client answers 400 rather than 404 for an asset path it does not have.
                if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.BadRequest)
                {
                    return (IconFetch.Missing, null);
                }

                if (!response.IsSuccessStatusCode)
                {
                    AppLog.Shared.Warn(LogCategory.Data, $"海克斯图标下载失败 {url} | HTTP {(int)response.StatusCode}");
                    return (IconFetch.Failed, null);
                }

                byte[] bytes = await response.Content.ReadAsByteArrayAsync(timeout.Token).ConfigureAwait(false);
                // A proxy's error page or a cut-off body must not be kept as an icon.
                using (var stream = new MemoryStream(bytes))
                using (Image.FromStream(stream)) { }
                return (IconFetch.Found, bytes);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested)
            {
                AppLog.Shared.Warn(LogCategory.Data, $"海克斯图标下载超时 {url}");
                return (IconFetch.Failed, null);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or ArgumentException)
            {
                // ArgumentException is what Image.FromStream throws for a body that is not an image.
                AppLog.Shared.Warn(LogCategory.Data, $"海克斯图标下载失败 {url}", ex);
                return (IconFetch.Failed, null);
            }
        }

        private string FilePath(bool large, int id) => Path.Combine(_folder, large ? "large" : "small", $"{id}.png");

        private static Image? ReadImage(string path)
        {
            if (!File.Exists(path))
            {
                return null;
            }

            try
            {
                using var stream = new MemoryStream(File.ReadAllBytes(path));
                using var source = Image.FromStream(stream);
                return new Bitmap(source);
            }
            catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
            {
                // A damaged file is downloaded again.
                AppLog.Shared.Warn(LogCategory.Data, $"海克斯图标缓存不可读 {path}", ex);
                TryDelete(path);
                return null;
            }
        }

        // The old cache kept the large art as augments-large/{id}.png and the small icon as augments/{id}.png.
        private bool CopyLegacy(bool large, int id, string path)
        {
            if (_legacyFolder == null)
            {
                return false;
            }

            string legacy = Path.Combine(_legacyFolder, large ? "augments-large" : "augments", $"{id}.png");
            if (!File.Exists(legacy))
            {
                return false;
            }

            try
            {
                Save(path, File.ReadAllBytes(legacy));
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLog.Shared.Warn(LogCategory.Data, $"旧海克斯图标缓存复制失败 {legacy}", ex);
                return false;
            }
        }

        private static void Save(string path, byte[] bytes)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temporary, bytes);
                File.Move(temporary, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The icon is still shown from memory; it is downloaded again next time.
                AppLog.Shared.Warn(LogCategory.Data, $"海克斯图标缓存写入失败 {path}", ex);
                TryDelete(temporary);
            }
        }

        // The art is 256 pixels and is drawn at 32 to 48, so it is reduced once on reading rather than kept at full
        // size in every page's cache.
        private static Bitmap Reduce(Image art)
        {
            var reduced = new Bitmap(ArtSize, ArtSize, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using var graphics = Graphics.FromImage(reduced);
            graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
            graphics.DrawImage(art, new Rectangle(0, 0, ArtSize, ArtSize));
            return reduced;
        }

        #region 缺少大图的记录

        private string? MissingPath =>
            _patch == null ? null : Path.Combine(_folder, $"missing-large-{_patch}-r{RulesVersion}.json");

        // A new patch may bring art the last one lacked, so the list is kept per patch and an older one is dropped.
        private void UsePatch(string? patch)
        {
            lock (_missingGate)
            {
                if (patch == _patch)
                {
                    return;
                }

                _patch = patch;
                _missingArt.Clear();
                string? path = MissingPath;
                if (path == null || !File.Exists(path))
                {
                    return;
                }

                try
                {
                    foreach (int id in JsonConvert.DeserializeObject<int[]>(File.ReadAllText(path)) ?? [])
                    {
                        _missingArt[id] = true;
                    }
                }
                catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
                {
                    // The art is asked for again and the list rewritten.
                    AppLog.Shared.Warn(LogCategory.Data, "海克斯缺图记录读取失败", ex);
                }
            }
        }

        private void RememberMissingArt(int id)
        {
            lock (_missingGate)
            {
                if (!_missingArt.TryAdd(id, true))
                {
                    return;
                }

                WriteMissingArt();
            }
        }

        private void ForgetMissingArt()
        {
            lock (_missingGate)
            {
                _missingArt.Clear();
                WriteMissingArt();
            }
        }

        private void WriteMissingArt()
        {
            string? path = MissingPath;
            if (path == null)
            {
                // Without the client's patch the list stays in memory for this run.
                return;
            }

            Save(path, System.Text.Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(_missingArt.Keys.Order())));
            foreach (string file in Directory.EnumerateFiles(_folder, "missing-large-*.json"))
            {
                if (!string.Equals(file, path, StringComparison.OrdinalIgnoreCase))
                {
                    TryDelete(file);
                }
            }
        }

        #endregion

        private static void TryDelete(string path)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Another instance may hold it; it is replaced or removed the next time.
                AppLog.Shared.Warn(LogCategory.Data, $"海克斯图标缓存删除失败 {path}", ex);
            }
        }
    }
}
