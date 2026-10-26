using League.Services;
using Cache = System.Collections.Concurrent.ConcurrentDictionary<int, (System.Drawing.Image, string, string)>;
using Loader = System.Func<int, System.Threading.Tasks.Task<(System.Drawing.Image?, string, string)>>;

namespace League.Infrastructure
{
    /// <summary>
    /// The champion, summoner spell, item and rune icons a scoreboard row draws, with their names and descriptions,
    /// kept for the whole run. A scoreboard reads them from here; <see cref="WarmUpAsync"/> fills them in the background
    /// once the client's catalogs are loaded, so the first match opened after starting does not wait for some two
    /// hundred icons to be read from disk. A page draws a copy of each image, so the cached ones are never disposed.
    /// </summary>
    public sealed class ScoreboardIconCache
    {
        private const int Parallelism = 4;

        public static ScoreboardIconCache Shared { get; } = new();

        public Cache Champions { get; } = new();

        public Cache Spells { get; } = new();

        public Cache Items { get; } = new();

        public Cache Runes { get; } = new();

        /// <summary>Loads one resource into the cache unless it is there; a resource without an image is left out.</summary>
        public static async Task LoadAsync(int id, Cache cache, Loader loader)
        {
            if (cache.ContainsKey(id))
            {
                return;
            }

            try
            {
                var (image, name, description) = await loader(id).ConfigureAwait(false);
                if (image != null && !cache.TryAdd(id, (image, name, description)))
                {
                    // Another load of the same id won the race; this copy is not referenced anywhere.
                    image.Dispose();
                }
            }
            catch (Exception ex)
            {
                // The row then draws an empty slot with a hint; the next scoreboard asks again.
                AppLog.Shared.Warn(LogCategory.Data, $"计分板图标 {id} 加载失败", ex);
            }
        }

        /// <summary>
        /// Reads every champion, summoner spell, item and rune icon the catalogs name, a few at a time, off the UI
        /// thread. Icons already cached are skipped.
        /// </summary>
        public async Task WarmUpAsync(ResourceLoading resources, CancellationToken token)
        {
            var work = new List<(int Id, Cache Cache, Loader Loader)>();
            // The catalogs are lists filled by the loaders; a copy is taken so a reload cannot change them mid-way.
            void Add<T>(List<T> catalog, Func<T, long> id, Cache cache, Loader loader) =>
                work.AddRange(catalog.ToArray().Select(entry => ((int)id(entry), cache, loader)));
            Add(resources.Champions.Champions, c => c.Id, Champions, resources.GetChampionInfoAsync);
            Add(resources.SummonerSpells.SummonerSpells, s => s.Id, Spells, resources.GetSpellInfoAsync);
            Add(resources.Items.Items, i => i.Id, Items, resources.GetItemInfoAsync);
            Add(resources.Runes.Runes, r => r.id, Runes, resources.GetRuneInfoAsync);

            var pending = work.Where(item => item.Id > 0 && !item.Cache.ContainsKey(item.Id)).ToList();
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            await Parallel
                .ForEachAsync(
                    pending,
                    new ParallelOptions { MaxDegreeOfParallelism = Parallelism, CancellationToken = token },
                    async (item, _) => await LoadAsync(item.Id, item.Cache, item.Loader).ConfigureAwait(false)
                )
                .ConfigureAwait(false);
            AppLog.Shared.Info(
                LogCategory.Data,
                $"计分板图标预读完成：{pending.Count} 个，用时 {elapsed.ElapsedMilliseconds} ms"
            );
        }
    }
}
