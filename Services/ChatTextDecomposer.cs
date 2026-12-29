using System.Text;

namespace League.Services;

public enum ChatDecomposeMode
{
    Off,
    Alternate,
    All,
}

/// <summary>
/// Splits common simplified Chinese characters into 2-part decompositions (common characters and in-game verified
/// radicals) to break accidental contiguous chat filter matches while staying readable.
/// </summary>
public sealed class ChatTextDecomposer
{
    private const string EmbeddedResourceName = "League.Chat.chaizi-safe.txt";

    private static readonly Lazy<ChatTextDecomposer> SharedInstance = new(LoadEmbedded);

    private readonly IReadOnlyDictionary<char, string[]> _entries;

    public ChatTextDecomposer(IReadOnlyDictionary<char, string[]> entries)
    {
        _entries = entries ?? throw new ArgumentNullException(nameof(entries));
    }

    public static ChatTextDecomposer Shared => SharedInstance.Value;

    public int EntryCount => _entries.Count;

    public static ChatDecomposeMode ParseMode(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "alternate" => ChatDecomposeMode.Alternate,
            "all" => ChatDecomposeMode.All,
            _ => ChatDecomposeMode.Off,
        };

    public static string FormatMode(ChatDecomposeMode mode) =>
        mode switch
        {
            ChatDecomposeMode.Alternate => "alternate",
            ChatDecomposeMode.All => "all",
            _ => "off",
        };

    public static ChatDecomposeMode NextMode(ChatDecomposeMode mode) =>
        mode switch
        {
            ChatDecomposeMode.Off => ChatDecomposeMode.Alternate,
            ChatDecomposeMode.Alternate => ChatDecomposeMode.All,
            _ => ChatDecomposeMode.Off,
        };

    public string Transform(string text, ChatDecomposeMode mode, Random? random = null)
    {
        if (string.IsNullOrEmpty(text) || mode == ChatDecomposeMode.Off || _entries.Count == 0)
        {
            return text;
        }

        Random rng = random ?? Random.Shared;
        var builder = new StringBuilder(text.Length + (text.Length / 2));
        int runIndex = 0;

        foreach (char ch in text)
        {
            if (_entries.TryGetValue(ch, out string[]? options) && options.Length > 0)
            {
                bool shouldSplit = mode == ChatDecomposeMode.All || runIndex % 2 == 0;
                runIndex++;
                if (shouldSplit)
                {
                    builder.Append(options.Length == 1 ? options[0] : options[rng.Next(options.Length)]);
                }
                else
                {
                    builder.Append(ch);
                }
            }
            else
            {
                builder.Append(ch);
                if (!IsCjkUnifiedIdeograph(ch))
                {
                    runIndex = 0;
                }
            }
        }

        return builder.ToString();
    }

    public IReadOnlyList<string> TransformLines(
        IReadOnlyList<string> lines,
        ChatDecomposeMode mode,
        Random? random = null
    )
    {
        if (lines.Count == 0 || mode == ChatDecomposeMode.Off)
        {
            return lines;
        }

        var result = new string[lines.Count];
        for (int i = 0; i < lines.Count; i++)
        {
            result[i] = Transform(lines[i], mode, random);
        }

        return result;
    }

    private static bool IsCjkUnifiedIdeograph(char ch) => ch is >= '\u4E00' and <= '\u9FFF';

    private static ChatTextDecomposer LoadEmbedded()
    {
        var assembly = typeof(ChatTextDecomposer).Assembly;
        using Stream? stream = assembly.GetManifestResourceStream(EmbeddedResourceName);
        if (stream == null)
        {
            AppLog.Shared.Warn(LogCategory.Data, $"未找到内置拆字词典资源：{EmbeddedResourceName}");
            return new ChatTextDecomposer(new Dictionary<char, string[]>());
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return ParseDictionary(reader);
    }

    public static ChatTextDecomposer ParseDictionary(TextReader reader)
    {
        var map = new Dictionary<char, string[]>(2500);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            string[] parts = line.Split('\t', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts[0].Length != 1)
            {
                continue;
            }

            char key = parts[0][0];
            var options = new string[parts.Length - 1];
            Array.Copy(parts, 1, options, 0, options.Length);
            map[key] = options;
        }

        return new ChatTextDecomposer(map);
    }
}
