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

    // Names of five characters or more may have two wrong (回归基本功 read over snow as 回丿三基本功): long names are
    // far enough apart that the margin still rules out a neighbour.
    private const int LongName = 5;
    private const double LongNameScore = 0.6;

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
            .Select(name => (name.Id, name.Name, name.Key, Score: Similarity(key, name.Key)))
            .OrderByDescending(name => name.Score)
            .Take(2)
            .ToArray();
        var best = ranked[0];
        double margin = best.Score - (ranked.Length > 1 ? ranked[1].Score : 0);
        if (string.Equals(best.Key, key, StringComparison.Ordinal))
        {
            return new(best.Id, best.Name, best.Score, margin);
        }

        double required = best.Key.Length >= LongName ? LongNameScore : MinimumScore;
        return best.Score >= required && margin >= MinimumMargin ? new(best.Id, best.Name, best.Score, margin) : null;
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
