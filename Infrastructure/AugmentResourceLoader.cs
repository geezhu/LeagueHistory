using System.Diagnostics;
using League.Models;
using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Infrastructure
{
    public class AugmentResourceLoader
    {
        private readonly HttpClient _client;
        private readonly AugmentIconStore _icons;

        private List<AugmentInfo> _augments = new();

        /// <param name="icons">Where the icons are kept on disk; shared between loaders made for each client.</param>
        public AugmentResourceLoader(HttpClient client, AugmentIconStore? icons = null)
        {
            _client = client;
            _icons = icons ?? new AugmentIconStore();
        }

        public async Task LoadAsync()
        {
            try
            {
                var response = await _client.GetAsync("/lol-game-data/assets/v1/cherry-augments.json");
                if (!response.IsSuccessStatusCode)
                {
                    _augments = new();
                    return;
                }

                string json = await response.Content.ReadAsStringAsync();
                var jsonArray = JArray.Parse(json);
                _augments = ParseAugmentsFromJsonArray(jsonArray);
            }
            catch (Exception ex)
            {
                AppLog.Shared.Warn(LogCategory.Data, "海克斯符文加载异常", ex);
                _augments = new();
            }
        }

        private List<AugmentInfo> ParseAugmentsFromJsonArray(JArray jsonArray)
        {
            var augments = new List<AugmentInfo>();
            var descriptionMap = AugmentDescriptionRepository.GetAll();

            // 优先处理 ID >= 1000 的海克斯符文
            foreach (var item in jsonArray.Where(i => (i["id"]?.Value<int>() ?? 0) >= 1000))
            {
                ProcessAugmentItem(item, augments, descriptionMap);
            }

            foreach (var item in jsonArray.Where(i => (i["id"]?.Value<int>() ?? 0) < 1000))
            {
                ProcessAugmentItem(item, augments, descriptionMap);
            }

            return augments;
        }

        private void ProcessAugmentItem(JToken item, List<AugmentInfo> augments, Dictionary<string, string> descMap)
        {
            int id = item["id"]?.Value<int>() ?? 0;
            if (id <= 0)
            {
                return;
            }

            string name = item["nameTRA"]?.ToString() ?? item["name"]?.ToString() ?? $"Augment {id}";
            string description = item["description"]?.ToString() ?? item["desc"]?.ToString() ?? "";

            if (string.IsNullOrEmpty(description) && descMap.TryGetValue(name, out var mapped))
            {
                description = mapped;
            }

            string iconPath = item["augmentSmallIconPath"]?.ToString() ?? "";

            if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(iconPath))
            {
                augments.Add(
                    new AugmentInfo
                    {
                        Id = id,
                        Name = name,
                        Description = description,
                        IconPath = iconPath,
                        Rarity = item["rarity"]?.ToString() ?? "Unknown",
                    }
                );
            }
        }

        public AugmentInfo? GetById(int id) => _augments.FirstOrDefault(a => a.Id == id);

        /// <summary>Every augment the client listed, Mayhem's (ids from 1000) first; empty until loaded.</summary>
        public IReadOnlyList<AugmentInfo> All => _augments;

        /// <summary>
        /// Replaces the hand-written descriptions with the game's own, numbers filled, for every augment the game data
        /// covers; the others keep theirs. Called after <see cref="LoadAsync"/>, in the background: until it finishes,
        /// and if it fails, the hand-written ones stand.
        /// </summary>
        /// <param name="source">
        /// Makes the reader for the client's patch, or for the bundled version file's when the client does not say.
        /// </param>
        /// <param name="refresh">Downloads again even when the patch's texts are cached, for the settings' retry.</param>
        /// <param name="status">Where the settings row and the augment tab read the progress; the shared one by default.</param>
        public async Task LoadTextsAsync(
            Func<string?, AugmentTextData> source,
            CancellationToken token,
            bool refresh = false,
            AugmentTextStatus? status = null
        )
        {
            status ??= AugmentTextStatus.Shared;
            string? patch = null;
            try
            {
                patch = await ClientPatchAsync(token).ConfigureAwait(false);
                var data = source(patch);
                patch = data.Patch;
                // A cached patch loads at once; only a download is worth showing.
                if (refresh || !data.IsCached)
                {
                    status.Downloading(data.Patch, 0);
                }
                var texts = await data.LoadAsync(token, refresh, share => status.Downloading(data.Patch, share))
                    .ConfigureAwait(false);
                foreach (var augment in _augments)
                {
                    if (texts.TryGetValue(augment.Id, out var text) && text.Tooltip.Length > 0)
                    {
                        augment.Description = text.Tooltip;
                    }
                }
                status.Ready(data.Patch, texts.Count);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // The resources were replaced by a newer load; its own call reads the texts.
            }
            catch (Exception ex)
            {
                // Optional enrichment: without network or on a changed format the hand-written texts stay usable.
                AppLog.Shared.Warn(LogCategory.Data, "海克斯说明加载失败", ex);
                status.Failed(patch);
            }
        }

        // The bundled version file follows Data Dragon, which publishes a patch days after the client has it, so the
        // newest augments were missing. The client's own game version ("16.21.723.1234") is asked for instead.
        private async Task<string?> ClientPatchAsync(CancellationToken token)
        {
            try
            {
                using var response = await _client.GetAsync("/lol-patch/v1/game-version", token).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                string version = (await response.Content.ReadAsStringAsync(token).ConfigureAwait(false)).Trim('"', ' ');
                var match = System.Text.RegularExpressions.Regex.Match(version, @"^(\d+\.\d+)\.");
                return match.Success ? match.Groups[1].Value : null;
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException)
            {
                // Without the client the version file decides; the texts may then miss the newest augments.
                AppLog.Shared.Warn(LogCategory.Data, "读取客户端版本失败", ex);
                return null;
            }
        }

        public async Task<(Image? image, string name, string description)> GetInfoAsync(int id)
        {
            var augment = GetById(id);
            if (augment == null)
            {
                return (null, $"Augment {id}", "");
            }

            string rarityCn = RarityToChinese(augment.Rarity);
            string cleanDesc = CleanDescription(augment.Description);
            string fullDesc = $"[{rarityCn}] {cleanDesc}";

            if (string.IsNullOrEmpty(augment.IconPath))
            {
                return (null, augment.Name, fullDesc);
            }

            // The game shows an augment as its full-colour art; the tinted mask is the fallback for one without.
            var art = await _icons.GetArtAsync(augment, _client, CancellationToken.None);
            if (art != null)
            {
                return (art, augment.Name, fullDesc);
            }

            using var image = await _icons.GetSmallAsync(augment, _client, CancellationToken.None);

            var displayImage =
                image == null ? null : League.UIHelpers.AugmentIconRenderer.Render(image, augment.Rarity);
            return (displayImage, augment.Name, fullDesc);
        }

        /// <summary>
        /// Brings every augment's icons onto disk, so pages read them locally. Called after <see cref="LoadAsync"/>, in
        /// the background: until it finishes, a page downloads the icons it shows.
        /// </summary>
        /// <param name="retry">Asks again for art known to be missing and for icons that failed, for the settings' retry.</param>
        /// <param name="status">Where the settings row reads the progress; the shared one by default.</param>
        public async Task LoadIconsAsync(CancellationToken token, bool retry = false, AugmentIconStatus? status = null)
        {
            status ??= AugmentIconStatus.Shared;
            string? patch = null;
            try
            {
                patch = await ClientPatchAsync(token).ConfigureAwait(false);
                var augments = _augments;
                if (augments.Count == 0)
                {
                    status.Failed(patch);
                    return;
                }

                var summary = await _icons
                    .DownloadAllAsync(
                        augments,
                        _client,
                        patch,
                        retry,
                        (done, total) => status.Downloading(patch, done, total),
                        token
                    )
                    .ConfigureAwait(false);
                status.Ready(patch, summary.Total, summary.Failed);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // The resources were replaced by a newer load; its own call downloads the icons.
            }
            catch (Exception ex)
            {
                // Optional: without the cache every page still downloads the icons it shows.
                AppLog.Shared.Warn(LogCategory.Data, "海克斯图标下载失败", ex);
                status.Failed(patch);
            }
        }

        /// <summary>
        /// Where CommunityDragon keeps a file the client serves under /lol-game-data/assets/: the game's own path,
        /// lower-cased. Null for any other path.
        /// </summary>
        public static string? PublicArtUrl(string? clientPath, string host)
        {
            const string prefix = "/lol-game-data/assets/";
            return clientPath?.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) == true
                ? $"{host.TrimEnd('/')}/game/{clientPath[prefix.Length..].ToLowerInvariant()}"
                : null;
        }

        /// <summary>The large art beside a small augment icon, or null when the path does not name a small icon.</summary>
        public static string? LargeArtPath(string? smallIconPath)
        {
            const string small = "_small.";
            int at = smallIconPath?.LastIndexOf(small, StringComparison.OrdinalIgnoreCase) ?? -1;
            return at < 0 ? null : smallIconPath![..at] + "_large." + smallIconPath[(at + small.Length)..];
        }

        private static string CleanDescription(string desc) =>
            string.IsNullOrEmpty(desc) ? "" : desc.Replace("\r\n", " ").Replace("\n", " ").Replace("\r", " ").Trim();

        private static string RarityToChinese(string? rarity) =>
            rarity?.ToLower() switch
            {
                "ksilver" => "白银",
                "kgold" => "黄金",
                "kprismatic" => "棱彩",
                _ => "未知",
            };
    }
}
