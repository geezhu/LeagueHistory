using League.Models;

namespace League.Services;

/// <summary>
/// Matches text read off the screen to the closest augment name. The names are a closed list, so a misread character
/// still lands on the right one; text that is not clearly closer to one name than to every other matches nothing,
/// because showing the wrong augment is worse than showing none.
/// </summary>
public sealed class AugmentNameMatcher
{
    // One character wrong in four still matches; a name of three characters or fewer must be read whole.
    private const double MinimumScore = 0.7;

    // The best name must be this far ahead of the next, or the text could be either.
    private const double MinimumMargin = 0.2;

    private readonly (int Id, string Name, string Key)[] _names;

    /// <param name="names">Ids and client names. Where two ids share a name, the first one given is kept.</param>
    public AugmentNameMatcher(IEnumerable<(int Id, string Name)> names) =>
        _names = names
            .Select(name => (name.Id, name.Name, Key: Normalize(name.Name)))
            .Where(name => name.Key.Length > 0)
            .DistinctBy(name => name.Key)
            .ToArray();

    /// <summary>The augment the text names, or null when it is unlike every name or as close to two.</summary>
    public AugmentNameMatch? Match(string text)
    {
        string key = Normalize(text);
        if (key.Length == 0 || _names.Length == 0)
        {
            return null;
        }

        var ranked = _names
            .Select(name => (name.Id, name.Name, Score: Similarity(key, name.Key)))
            .OrderByDescending(name => name.Score)
            .Take(2)
            .ToArray();
        var best = ranked[0];
        double margin = best.Score - (ranked.Length > 1 ? ranked[1].Score : 0);
        return best.Score >= MinimumScore && margin >= MinimumMargin
            ? new(best.Id, best.Name, best.Score, margin)
            : null;
    }

    // Spaces and punctuation are dropped on both sides: the reader puts spaces between Chinese characters and reads
    // the full-width colons and dashes in some names inconsistently.
    private static string Normalize(string text) => string.Concat(text.Where(char.IsLetterOrDigit));

    private static double Similarity(string read, string name) =>
        1 - (double)EditDistance(read, name) / Math.Max(read.Length, name.Length);

    private static int EditDistance(string a, string b)
    {
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (int j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (int i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (int j = 1; j <= b.Length; j++)
            {
                int substitution = previous[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1);
                current[j] = Math.Min(substitution, Math.Min(previous[j], current[j - 1]) + 1);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }
}
