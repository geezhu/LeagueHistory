using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using League.Services;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace League.Clients;

/// <summary>An OP.GG answer and when it was fetched.</summary>
public sealed record OpggCacheEntry(DateTime FetchedUtc, JObject Data);

/// <summary>
/// OP.GG answers kept in memory and on disk, by request path, so the OP.GG page, the champion select assistant, the
/// in-game detail and the player tiers share one copy and a restart does not ask again. An answer younger than
/// <see cref="Lifetime"/> is used as it is; an older one is kept to stand in when the site cannot be reached.
///
/// One request per path runs at a time: a second caller waits for the first and then finds its answer here.
/// </summary>
public sealed class OpggCache
{
    // The site's statistics change about once a day; this is the default of the setting on the data cache page.
    public static readonly TimeSpan DefaultLifetime = TimeSpan.FromDays(1);

    private const int MaxFiles = 600;
    private const int MaxInMemory = 128;

    private readonly string? _folder;
    private readonly ConcurrentDictionary<string, OpggCacheEntry> _memory = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _gates = new(StringComparer.Ordinal);
    private readonly Func<DateTime> _now;

    /// <summary>The one the application uses, kept under the shared cache folder.</summary>
    public static OpggCache Shared { get; } =
        new(
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "League",
                "Cache",
                "opgg"
            )
        );

    /// <param name="folder">Where answers are written; null keeps them in memory only.</param>
    /// <param name="now">The clock, for tests; the system's UTC time by default.</param>
    public OpggCache(string? folder = null, Func<DateTime>? now = null)
    {
        _folder = folder;
        _now = now ?? (() => DateTime.UtcNow);
    }

    /// <summary>How long an answer is used without asking again; set from the data cache page.</summary>
    public TimeSpan Lifetime { get; set; } = DefaultLifetime;

    /// <summary>The answer for the path, however old, or null when there is none.</summary>
    public OpggCacheEntry? Find(string path)
    {
        if (_memory.TryGetValue(path, out var entry))
        {
            return entry;
        }

        var stored = Read(path);
        if (stored != null)
        {
            Remember(path, stored);
        }
        return stored;
    }

    public bool IsFresh(OpggCacheEntry entry) => _now() - entry.FetchedUtc < Lifetime;

    public void Store(string path, JObject data)
    {
        var entry = new OpggCacheEntry(_now(), data);
        Remember(path, entry);
        Write(path, entry);
    }

    // The disk keeps every answer; memory only the recent ones, since a build is a few hundred kilobytes.
    private void Remember(string path, OpggCacheEntry entry)
    {
        _memory[path] = entry;
        while (_memory.Count > MaxInMemory)
        {
            var oldest = _memory.MinBy(e => e.Value.FetchedUtc).Key;
            _memory.TryRemove(oldest, out _);
        }
    }

    /// <summary>Holds the path's request slot, so a second caller for the same path waits for the first.</summary>
    public async Task<IDisposable> LockAsync(string path, CancellationToken token)
    {
        var gate = _gates.GetOrAdd(path, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(token).ConfigureAwait(false);
        return new Release(gate);
    }

    private sealed class Release(SemaphoreSlim gate) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                gate.Release();
            }
        }
    }

    #region 磁盘

    private sealed record StoredEntry(string Path, DateTime FetchedUtc, JObject Data);

    // The path carries the region, mode, champion, lane and tier; a hash of it makes a safe file name.
    private string? FilePath(string path) =>
        _folder == null
            ? null
            : System.IO.Path.Combine(
                _folder,
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path)))[..32].ToLowerInvariant() + ".json"
            );

    private OpggCacheEntry? Read(string path)
    {
        string? file = FilePath(path);
        if (file == null || !File.Exists(file))
        {
            return null;
        }

        try
        {
            var stored = JsonConvert.DeserializeObject<StoredEntry>(File.ReadAllText(file));
            // A hash collision or a damaged file is treated as no answer.
            return stored?.Data == null || stored.Path != path
                ? null
                : new OpggCacheEntry(stored.FetchedUtc, stored.Data);
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            AppLog.Shared.Warn(LogCategory.Data, "OP.GG 缓存读取失败", ex);
            return null;
        }
    }

    private void Write(string path, OpggCacheEntry entry)
    {
        string? file = FilePath(path);
        if (file == null)
        {
            return;
        }

        string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Directory.CreateDirectory(_folder!);
            File.WriteAllText(
                temporary,
                JsonConvert.SerializeObject(new StoredEntry(path, entry.FetchedUtc, entry.Data))
            );
            File.Move(temporary, file, overwrite: true);
            Trim();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The answer is still used from memory; it is asked for again after a restart.
            AppLog.Shared.Warn(LogCategory.Data, "OP.GG 缓存写入失败", ex);
            TryDelete(temporary);
        }
    }

    // Every champion in every lane, mode and tier would be thousands of files; the oldest go first.
    private void Trim()
    {
        var files = new DirectoryInfo(_folder!).GetFiles("*.json");
        if (files.Length <= MaxFiles)
        {
            return;
        }

        foreach (var file in files.OrderBy(f => f.LastWriteTimeUtc).Take(files.Length - MaxFiles))
        {
            TryDelete(file.FullName);
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Another instance may be reading it; it is trimmed the next time.
            AppLog.Shared.Warn(LogCategory.Data, "OP.GG 缓存删除失败", ex);
        }
    }

    #endregion
}
