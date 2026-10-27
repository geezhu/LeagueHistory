using Newtonsoft.Json.Linq;

namespace League.Models;

/// <summary>The local player's own pick in a champion select session, and whether that session is theirs.</summary>
/// <param name="Hero">The champion picked or hovered; 0 when none.</param>
/// <param name="Puuid">The account the session entry belongs to; empty when the client leaves it out.</param>
/// <param name="Present">False when the session has no entry for the local player.</param>
/// <param name="Lane">The assigned position as OP.GG names it (top, jungle, mid, adc, support); null when none.</param>
public sealed record ChampSelectPick(int Hero, string Puuid, bool Present, string? Lane = null)
{
    public static ChampSelectPick From(JObject session)
    {
        var own = (session["myTeam"] as JArray)
            ?.OfType<JObject>()
            .FirstOrDefault(p => (int?)p["cellId"] == (int?)session["localPlayerCellId"]);
        int selected = (int?)own?["championId"] ?? 0;
        if (selected <= 0)
        {
            selected = (session["actions"] as JArray ?? new())
                .OfType<JArray>()
                .SelectMany(a => a.OfType<JObject>())
                .Where(a =>
                    (int?)a["actorCellId"] == (int?)session["localPlayerCellId"] && (string?)a["type"] == "pick"
                )
                .Select(a => (int?)a["championId"] ?? 0)
                .LastOrDefault(id => id > 0);
        }

        string? lane = ((string?)own?["assignedPosition"])?.ToLowerInvariant() switch
        {
            "middle" => "mid",
            "bottom" => "adc",
            "utility" => "support",
            "top" => "top",
            "jungle" => "jungle",
            _ => null,
        };
        return new ChampSelectPick(selected, (string?)own?["puuid"] ?? "", own != null, lane);
    }

    /// <summary>Whether a session identity is the expected account; a blank or all-zero one is treated as a match.</summary>
    public static bool MatchesPuuid(string identity, string expected) =>
        string.IsNullOrWhiteSpace(identity) || identity == Guid.Empty.ToString() || identity == expected;
}
