using Newtonsoft.Json.Linq;

namespace League.Services;

public sealed record FilteredAugmentRow(string TierTitle, JObject Row, bool NameMatch);

/// <summary>
/// Filters Mayhem augment recommendation rows by Chinese name, pinyin initials (e.g. "tkyq"),
/// or effect description, ranking name/initials matches ahead of description-only matches.
/// </summary>
public static class OverlayAugmentFilter
{
    public static IReadOnlyList<FilteredAugmentRow> Filter(IEnumerable<JObject> augmentSections, string? query)
    {
        string trimmed = (query ?? string.Empty).Trim();
        var results = new List<FilteredAugmentRow>();
        foreach (var section in augmentSections)
        {
            string tierTitle = (string?)section["title"] ?? string.Empty;
            if (section["rows"] is not JArray rows)
            {
                continue;
            }

            foreach (var row in rows.OfType<JObject>())
            {
                if (trimmed.Length == 0)
                {
                    results.Add(new FilteredAugmentRow(tierTitle, row, true));
                    continue;
                }

                string title = (string?)row["title"] ?? string.Empty;
                string iconName = (string?)row["icons"]?.First?["name"] ?? string.Empty;
                string name = string.IsNullOrWhiteSpace(title) ? iconName : title;
                string initials = (string?)row["initials"] ?? ChineseInitials.Of(name);
                string description = (string?)row["description"] ?? string.Empty;
                string iconDesc = (string?)row["icons"]?.First?["description"] ?? string.Empty;

                bool nameMatch =
                    name.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                    || (
                        !string.IsNullOrEmpty(initials)
                        && initials.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                    );
                bool descMatch =
                    !nameMatch
                    && (
                        description.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                        || iconDesc.Contains(trimmed, StringComparison.OrdinalIgnoreCase)
                    );

                if (nameMatch || descMatch)
                {
                    results.Add(new FilteredAugmentRow(tierTitle, row, nameMatch));
                }
            }
        }

        if (trimmed.Length == 0)
        {
            return results;
        }

        return results.OrderByDescending(r => r.NameMatch).ToArray();
    }
}
