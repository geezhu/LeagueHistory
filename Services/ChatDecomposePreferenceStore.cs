using System.Text;

namespace League.Services;

/// <summary>
/// Persists the user's manually picked characters for automatic chat decomposition under the local app data directory.
/// Each line stores either "<char>" or "<char>\t<preferred-decomposition>".
/// </summary>
public sealed class ChatDecomposePreferenceStore
{
    private static readonly Lazy<ChatDecomposePreferenceStore> SharedInstance = new(() =>
        new ChatDecomposePreferenceStore()
    );

    private readonly string _path;
    private readonly object _sync = new();
    private readonly Dictionary<char, string?> _entries = new();

    public ChatDecomposePreferenceStore(string? path = null)
    {
        _path = path ?? Path.Combine(AppDataPaths.LocalData, "LeagueHistory", "chaizi-user.txt");
        Load();
    }

    public static ChatDecomposePreferenceStore Shared => SharedInstance.Value;

    public string FilePath => _path;

    public int Count
    {
        get
        {
            lock (_sync)
            {
                return _entries.Count;
            }
        }
    }

    public bool Contains(char ch)
    {
        lock (_sync)
        {
            return _entries.ContainsKey(ch);
        }
    }

    public bool TryGetPreferred(char ch, out string? preferred)
    {
        lock (_sync)
        {
            return _entries.TryGetValue(ch, out preferred);
        }
    }

    public void Remember(char ch, string? preferred = null)
    {
        string? normalized = string.IsNullOrWhiteSpace(preferred) ? null : preferred.Trim();
        lock (_sync)
        {
            if (
                _entries.TryGetValue(ch, out string? existing)
                && string.Equals(existing, normalized, StringComparison.Ordinal)
            )
            {
                return;
            }

            _entries[ch] = normalized;
            SaveLocked();
        }
    }

    public bool Forget(char ch)
    {
        lock (_sync)
        {
            if (!_entries.Remove(ch))
            {
                return false;
            }

            SaveLocked();
            return true;
        }
    }

    private void Load()
    {
        if (!File.Exists(_path))
        {
            return;
        }

        try
        {
            foreach (string line in File.ReadLines(_path, Encoding.UTF8))
            {
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                string[] parts = line.Split('\t');
                if (parts.Length == 0 || parts[0].Length != 1)
                {
                    continue;
                }

                char key = parts[0][0];
                string? preferred = parts.Length >= 2 && !string.IsNullOrWhiteSpace(parts[1]) ? parts[1].Trim() : null;
                _entries[key] = preferred;
            }
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Data, "读取本地拆字记忆字典失败", ex);
        }
    }

    private void SaveLocked()
    {
        try
        {
            string? directory = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var lines = new List<string>(_entries.Count);
            foreach (var (key, preferred) in _entries.OrderBy(pair => pair.Key))
            {
                lines.Add(string.IsNullOrEmpty(preferred) ? key.ToString() : $"{key}\t{preferred}");
            }

            string tempPath = _path + ".tmp";
            File.WriteAllLines(tempPath, lines, new UTF8Encoding(false));
            File.Move(tempPath, _path, overwrite: true);
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Data, "保存本地拆字记忆字典失败", ex);
        }
    }
}
