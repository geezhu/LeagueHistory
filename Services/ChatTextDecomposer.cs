using System.Text;

namespace League.Services;

public enum ChatDecomposeMode
{
    Off,
    Remembered,
    All,
}

public sealed record ChatDecomposeToken(
    char Original,
    string Display,
    bool CanDecompose,
    bool IsDecomposed,
    int OptionIndex,
    IReadOnlyList<string> Options,
    IReadOnlyList<string> SimilarOptions,
    char? BaseSimilar = null,
    IReadOnlyList<string>? BaseSimilarOptions = null
)
{
    public bool HasAnyReplacement => CanDecompose || SimilarOptions.Count > 0;
}

/// <summary>
/// Splits Chinese characters into verified CJK component decompositions or visually similar characters to break chat
/// filter matches while staying readable, with optional per-character user memory.
/// </summary>
public sealed class ChatTextDecomposer
{
    private const string EmbeddedResourceName = "League.Chat.chaizi-safe.txt";
    private const string EmbeddedSimilarResourceName = "League.Chat.similar-safe.txt";

    private static readonly Lazy<ChatTextDecomposer> SharedInstance = new(LoadEmbedded);

    private readonly IReadOnlyDictionary<char, string[]> _entries;
    private readonly IReadOnlyDictionary<char, string[]> _similarEntries;

    public ChatTextDecomposer(
        IReadOnlyDictionary<char, string[]> entries,
        IReadOnlyDictionary<char, string[]>? similarEntries = null
    )
    {
        _entries = entries ?? throw new ArgumentNullException(nameof(entries));
        _similarEntries = similarEntries ?? new Dictionary<char, string[]>();
    }

    public static ChatTextDecomposer Shared => SharedInstance.Value;

    public int EntryCount => _entries.Count;

    public int SimilarEntryCount => _similarEntries.Count;

    public IReadOnlyList<string> GetDecompositions(char ch) =>
        _entries.TryGetValue(ch, out string[]? options) ? options : [];

    public static ChatDecomposeMode ParseMode(string? value) =>
        value?.Trim().ToLowerInvariant() switch
        {
            "remembered" or "alternate" => ChatDecomposeMode.Remembered,
            "all" => ChatDecomposeMode.All,
            _ => ChatDecomposeMode.Off,
        };

    public static string FormatMode(ChatDecomposeMode mode) =>
        mode switch
        {
            ChatDecomposeMode.Remembered => "remembered",
            ChatDecomposeMode.All => "all",
            _ => "off",
        };

    public static ChatDecomposeMode NextMode(ChatDecomposeMode mode) =>
        mode switch
        {
            ChatDecomposeMode.Off => ChatDecomposeMode.Remembered,
            ChatDecomposeMode.Remembered => ChatDecomposeMode.All,
            _ => ChatDecomposeMode.Off,
        };

    public List<ChatDecomposeToken> BuildTokens(
        string text,
        ChatDecomposeMode mode,
        ChatDecomposePreferenceStore? preferences = null,
        Random? random = null
    )
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        Random rng = random ?? Random.Shared;
        var tokens = new List<ChatDecomposeToken>(text.Length);

        foreach (char ch in text)
        {
            string[] options = _entries.TryGetValue(ch, out string[]? found) ? found : [];
            string[] similar = _similarEntries.TryGetValue(ch, out string[]? foundSim) ? foundSim : [];
            bool canDecompose = options.Length > 0;

            if (!canDecompose && similar.Length == 0)
            {
                tokens.Add(new ChatDecomposeToken(ch, ch.ToString(), false, false, -1, [], []));
                continue;
            }

            string? preferred = null;
            bool isRemembered = preferences?.TryGetPreferred(ch, out preferred) == true;
            bool shouldReplace =
                mode == ChatDecomposeMode.All || (mode == ChatDecomposeMode.Remembered && isRemembered);

            if (!shouldReplace)
            {
                tokens.Add(new ChatDecomposeToken(ch, ch.ToString(), canDecompose, false, -1, options, similar));
                continue;
            }

            if (!string.IsNullOrEmpty(preferred))
            {
                int preferredIndex = Array.IndexOf(options, preferred);
                char? baseSimilar =
                    preferred.Length == 1 && Array.IndexOf(similar, preferred) >= 0 ? preferred[0] : null;
                IReadOnlyList<string>? baseSimilarOptions =
                    baseSimilar.HasValue ? GetDecompositions(baseSimilar.Value) : null;
                tokens.Add(
                    new ChatDecomposeToken(
                        ch,
                        preferred,
                        canDecompose,
                        true,
                        preferredIndex,
                        options,
                        similar,
                        baseSimilar,
                        baseSimilarOptions
                    )
                );
                continue;
            }

            if (canDecompose)
            {
                int optionIndex = options.Length == 1 ? 0 : rng.Next(options.Length);
                tokens.Add(
                    new ChatDecomposeToken(ch, options[optionIndex], true, true, optionIndex, options, similar)
                );
            }
            else
            {
                int simIndex = similar.Length == 1 ? 0 : rng.Next(similar.Length);
                tokens.Add(new ChatDecomposeToken(ch, similar[simIndex], false, true, -1, options, similar));
            }
        }

        return tokens;
    }

    public static ChatDecomposeToken CycleToken(ChatDecomposeToken token)
    {
        if (!token.HasAnyReplacement)
        {
            return token;
        }

        // When based on a chosen similar character, cycle through that similar character's decompositions, then reset.
        if (token.BaseSimilar.HasValue)
        {
            IReadOnlyList<string> simParts = token.BaseSimilarOptions ?? [];
            if (simParts.Count == 0)
            {
                return ResetToken(token);
            }

            if (string.Equals(token.Display, token.BaseSimilar.Value.ToString(), StringComparison.Ordinal))
            {
                return token with { Display = simParts[0], IsDecomposed = true, OptionIndex = -1 };
            }

            int partIndex = -1;
            for (int i = 0; i < simParts.Count; i++)
            {
                if (string.Equals(simParts[i], token.Display, StringComparison.Ordinal))
                {
                    partIndex = i;
                    break;
                }
            }

            if (partIndex >= 0 && partIndex + 1 < simParts.Count)
            {
                return token with { Display = simParts[partIndex + 1], IsDecomposed = true, OptionIndex = -1 };
            }

            return ResetToken(token);
        }

        IReadOnlyList<string> pool = token.CanDecompose ? token.Options : token.SimilarOptions;
        if (!token.IsDecomposed)
        {
            return ApplyReplacement(token, pool[0]);
        }

        int currentIndex = -1;
        for (int i = 0; i < pool.Count; i++)
        {
            if (string.Equals(pool[i], token.Display, StringComparison.Ordinal))
            {
                currentIndex = i;
                break;
            }
        }

        if (currentIndex >= 0 && currentIndex + 1 < pool.Count)
        {
            return ApplyReplacement(token, pool[currentIndex + 1]);
        }

        return ResetToken(token);
    }

    public ChatDecomposeToken ApplySimilar(ChatDecomposeToken token, string similarChar)
    {
        if (string.IsNullOrWhiteSpace(similarChar) || similarChar == token.Original.ToString())
        {
            return ResetToken(token);
        }

        char? baseChar = similarChar.Length == 1 ? similarChar[0] : null;
        IReadOnlyList<string>? simParts = baseChar.HasValue ? GetDecompositions(baseChar.Value) : null;
        return token with
        {
            Display = similarChar,
            IsDecomposed = true,
            OptionIndex = -1,
            BaseSimilar = baseChar,
            BaseSimilarOptions = simParts,
        };
    }

    public static ChatDecomposeToken ApplyReplacement(ChatDecomposeToken token, string replacement)
    {
        if (string.IsNullOrWhiteSpace(replacement) || replacement == token.Original.ToString())
        {
            return ResetToken(token);
        }

        int optionIndex = -1;
        for (int i = 0; i < token.Options.Count; i++)
        {
            if (string.Equals(token.Options[i], replacement, StringComparison.Ordinal))
            {
                optionIndex = i;
                break;
            }
        }

        return token with
        {
            Display = replacement,
            IsDecomposed = true,
            OptionIndex = optionIndex,
            BaseSimilar = null,
            BaseSimilarOptions = null,
        };
    }

    public static ChatDecomposeToken ResetToken(ChatDecomposeToken token) =>
        token.IsDecomposed || token.BaseSimilar.HasValue
            ? token with
            {
                Display = token.Original.ToString(),
                IsDecomposed = false,
                OptionIndex = -1,
                BaseSimilar = null,
                BaseSimilarOptions = null,
            }
            : token;

    public static string JoinTokens(IReadOnlyList<ChatDecomposeToken> tokens)
    {
        if (tokens.Count == 0)
        {
            return string.Empty;
        }

        var builder = new StringBuilder(tokens.Count * 2);
        foreach (ChatDecomposeToken token in tokens)
        {
            builder.Append(token.Display);
        }

        return builder.ToString();
    }

    public string Transform(
        string text,
        ChatDecomposeMode mode,
        ChatDecomposePreferenceStore? preferences = null,
        Random? random = null
    )
    {
        if (string.IsNullOrEmpty(text) || mode == ChatDecomposeMode.Off || (_entries.Count == 0 && _similarEntries.Count == 0))
        {
            return text;
        }

        return JoinTokens(BuildTokens(text, mode, preferences, random));
    }

    public IReadOnlyList<string> TransformLines(
        IReadOnlyList<string> lines,
        ChatDecomposeMode mode,
        ChatDecomposePreferenceStore? preferences = null,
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
            result[i] = Transform(lines[i], mode, preferences, random);
        }

        return result;
    }

    private static ChatTextDecomposer LoadEmbedded()
    {
        IReadOnlyDictionary<char, string[]> chaizi = LoadEmbeddedMap(EmbeddedResourceName, 6700);
        IReadOnlyDictionary<char, string[]> similar = LoadEmbeddedMap(EmbeddedSimilarResourceName, 3100);
        return new ChatTextDecomposer(chaizi, similar);
    }

    private static Dictionary<char, string[]> LoadEmbeddedMap(string resourceName, int initialCapacity)
    {
        var assembly = typeof(ChatTextDecomposer).Assembly;
        using Stream? stream = assembly.GetManifestResourceStream(resourceName);
        if (stream == null)
        {
            AppLog.Shared.Warn(LogCategory.Data, $"未找到内置文字替换词典资源：{resourceName}");
            return new Dictionary<char, string[]>();
        }

        using var reader = new StreamReader(stream, Encoding.UTF8);
        return ParseMap(reader, initialCapacity);
    }

    public static ChatTextDecomposer ParseDictionary(TextReader reader) =>
        new(ParseMap(reader, 256));

    private static Dictionary<char, string[]> ParseMap(TextReader reader, int initialCapacity)
    {
        var map = new Dictionary<char, string[]>(initialCapacity);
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

        return map;
    }
}
