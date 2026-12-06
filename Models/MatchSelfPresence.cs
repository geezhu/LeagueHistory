using Newtonsoft.Json.Linq;

namespace League.Models;

public enum MatchSelfRelation
{
    None,
    Teammate,
    Opponent,
}

/// <summary>
/// Describes whether the currently signed-in player participated in another player's historical match.
/// </summary>
public sealed record MatchSelfPresence(
    MatchSelfRelation Relation,
    string ChampionName,
    int Kills,
    int Deaths,
    int Assists
)
{
    public static MatchSelfPresence Absent { get; } = new(MatchSelfRelation.None, string.Empty, 0, 0, 0);

    public bool Present => Relation != MatchSelfRelation.None;

    public string BadgeText => "我";

    public string TooltipText
    {
        get
        {
            if (!Present)
            {
                return string.Empty;
            }

            string relation = Relation == MatchSelfRelation.Teammate ? "本局与你同队" : "本局与你对位";
            string hero = string.IsNullOrWhiteSpace(ChampionName) ? string.Empty : $" · {ChampionName}";
            return $"{relation}{hero} {Kills}/{Deaths}/{Assists}";
        }
    }

    public static bool IsViewingOtherPlayer(string? viewedPuuid, string? selfPuuid) =>
        !string.IsNullOrWhiteSpace(viewedPuuid)
        && !string.IsNullOrWhiteSpace(selfPuuid)
        && !string.Equals(viewedPuuid.Trim(), selfPuuid.Trim(), StringComparison.OrdinalIgnoreCase);

    public static bool ContainsPlayer(JObject? entry, string? selfPuuid)
    {
        if (entry == null || string.IsNullOrWhiteSpace(selfPuuid))
        {
            return false;
        }

        return FindParticipant(entry, selfPuuid) != null;
    }

    public static MatchSelfPresence Evaluate(MatchInfo? match, string? selfPuuid)
    {
        if (match == null || !IsViewingOtherPlayer(match.CurrPuuid, selfPuuid))
        {
            return Absent;
        }

        var selfParticipant = FindParticipantInMatch(match, selfPuuid!);
        if (selfParticipant == null)
        {
            return Absent;
        }

        var viewedParticipant = FindParticipantInMatch(match, match.CurrPuuid);
        int selfTeam = ReadTeamId(selfParticipant);
        int viewedTeam = viewedParticipant != null ? ReadTeamId(viewedParticipant) : 0;
        var relation =
            selfTeam > 0 && viewedTeam > 0 && selfTeam == viewedTeam
                ? MatchSelfRelation.Teammate
                : MatchSelfRelation.Opponent;

        var stats = selfParticipant["stats"] as JObject ?? selfParticipant;
        int kills = (int?)stats["kills"] ?? 0;
        int deaths = (int?)stats["deaths"] ?? 0;
        int assists = (int?)stats["assists"] ?? 0;
        string championName = (string?)selfParticipant["championName"] ?? string.Empty;
        return new MatchSelfPresence(relation, championName, kills, deaths, assists);
    }

    private static JObject? FindParticipantInMatch(MatchInfo match, string puuid)
    {
        if (match.AllParticipants != null)
        {
            var direct = match.AllParticipants.FirstOrDefault(p =>
                string.Equals((string?)p["puuid"], puuid, StringComparison.OrdinalIgnoreCase)
            );
            if (direct != null)
            {
                return direct;
            }
        }

        return match.RawGameData != null ? FindParticipant(match.RawGameData, puuid) : null;
    }

    private static JObject? FindParticipant(JObject entry, string puuid)
    {
        var game = entry["json"] as JObject ?? entry;
        game = game["info"] as JObject ?? game;
        if (game["participants"] is not JArray players)
        {
            return null;
        }

        var direct = players
            .OfType<JObject>()
            .FirstOrDefault(p => string.Equals((string?)p["puuid"], puuid, StringComparison.OrdinalIgnoreCase));
        if (direct != null)
        {
            return direct;
        }

        var identity = (game["participantIdentities"] as JArray)
            ?.OfType<JObject>()
            .FirstOrDefault(p =>
                string.Equals((string?)p["player"]?["puuid"], puuid, StringComparison.OrdinalIgnoreCase)
            );
        if (identity == null)
        {
            return null;
        }

        return players
            .OfType<JObject>()
            .FirstOrDefault(p => JToken.DeepEquals(p["participantId"], identity["participantId"]));
    }

    private static int ReadTeamId(JObject participant) => (int?)participant["teamId"] ?? 0;
}
