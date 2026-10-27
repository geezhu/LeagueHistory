namespace League.Models;

/// <summary>Which of the assistant's region, tier and lane filters a statistics source uses.</summary>
public sealed record AssistantFilterLayout(bool Region, bool Tier, bool Lane);

/// <summary>
/// The rules behind the champion select assistant's filters: which ones each mode shows, which tier it starts on and
/// how the choice reads in the header. The form only applies the answers to its controls.
/// </summary>
public static class AssistantFilters
{
    public static AssistantFilterLayout LayoutFor(string mode) =>
        new(Region: mode != "mayhem", Tier: mode is not ("arena" or "mayhem"), Lane: mode == "ranked");

    /// <summary>The tier a mode starts on before the player has chosen one for it.</summary>
    public static string DefaultTier(string mode) => mode == "ranked" ? "emerald_plus" : "all";

    /// <param name="regionText">The selected region as shown; left out for modes without regions.</param>
    /// <param name="tierText">The selected tier as shown, e.g. "钻石及以上".</param>
    /// <param name="laneIndex">0 follows the player's own lane; the rest name <paramref name="laneText"/>.</param>
    public static string Summary(string mode, string regionText, string tierText, int laneIndex, string laneText)
    {
        var layout = LayoutFor(mode);
        var parts = new List<string>
        {
            mode switch
            {
                "ranked" => "峡谷",
                "aram" => "大乱斗",
                "mayhem" => "海克斯大乱斗",
                "arena" => "斗魂竞技场",
                "urf" => "无限火力",
                _ => "极限闪击",
            },
        };
        if (layout.Region)
        {
            parts.Add(regionText);
        }

        if (layout.Tier)
        {
            parts.Add(tierText.Replace("及以上", "+").Replace("及以下", "-"));
        }

        if (layout.Lane)
        {
            parts.Add(laneIndex == 0 ? "自动分路" : laneText);
        }

        return string.Join(" · ", parts);
    }
}
