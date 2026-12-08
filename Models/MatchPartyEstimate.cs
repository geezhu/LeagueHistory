using Newtonsoft.Json.Linq;

namespace League.Models;

public sealed record MatchPartyMate(string Puuid, string Name, int SharedGames, bool Adjacent);

/// <summary>
/// Estimated premade party size (2排–5排) inferred from teammates who appear consecutively or repeatedly
/// on the viewed player's team across cached match history.
/// </summary>
public sealed record MatchPartyEstimate(int Size, IReadOnlyList<MatchPartyMate> Mates)
{
    private const long AdjacentWindowMs = 2L * 60 * 60 * 1000;
    private const int MinFrequentSharedGames = 2;

    public static MatchPartyEstimate Solo { get; } = new(1, Array.Empty<MatchPartyMate>());

    public bool IsPremade => Size >= 2;

    public string BadgeText =>
        Size switch
        {
            2 => "2排",
            3 => "3排",
            4 => "4排",
            >= 5 => "5排",
            _ => string.Empty,
        };

    public string TooltipText
    {
        get
        {
            if (!IsPremade)
            {
                return string.Empty;
            }

            if (Mates.Count == 0)
            {
                return $"推断 {Size} 排";
            }

            var details = Mates.Select(m =>
            {
                string label = string.IsNullOrWhiteSpace(m.Name) ? "队友" : m.Name;
                string reason = m.SharedGames >= 2 ? $"同队 {m.SharedGames} 场" : "连续同队";
                return $"{label}（{reason}）";
            });
            return $"推断 {Size} 排 · 同车队友：{string.Join("、", details)}";
        }
    }

    public static Dictionary<string, MatchPartyEstimate> EstimateAll(
        string viewedPuuid,
        IEnumerable<JObject> historyGames
    )
    {
        var result = new Dictionary<string, MatchPartyEstimate>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(viewedPuuid))
        {
            return result;
        }

        var parsed = ExtractGames(viewedPuuid, historyGames);
        if (parsed.Count == 0)
        {
            return result;
        }

        var sharedCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var game in parsed)
        {
            foreach (var mate in game.Teammates)
            {
                sharedCounts[mate.Puuid] = sharedCounts.GetValueOrDefault(mate.Puuid) + 1;
            }
        }

        for (int i = 0; i < parsed.Count; i++)
        {
            var current = parsed[i];
            var premadeMates = new List<MatchPartyMate>(4);
            foreach (var mate in current.Teammates)
            {
                int count = sharedCounts.GetValueOrDefault(mate.Puuid);
                bool adjacent = IsAdjacentTeammate(parsed, i, mate.Puuid);
                if (adjacent || count >= MinFrequentSharedGames)
                {
                    premadeMates.Add(new MatchPartyMate(mate.Puuid, mate.Name, count, adjacent));
                }
            }

            int size = Math.Min(5, 1 + premadeMates.Count);
            if (size >= 2)
            {
                result[current.GameId] = new MatchPartyEstimate(
                    size,
                    premadeMates.OrderByDescending(m => m.SharedGames).ThenByDescending(m => m.Adjacent).ToArray()
                );
            }
        }

        return result;
    }

    private static bool IsAdjacentTeammate(List<ParsedGame> games, int index, string matePuuid)
    {
        var current = games[index];
        return (index > 0 && SharesNearbyGame(current, games[index - 1], matePuuid))
            || (index + 1 < games.Count && SharesNearbyGame(current, games[index + 1], matePuuid));
    }

    private static bool SharesNearbyGame(ParsedGame current, ParsedGame neighbor, string matePuuid)
    {
        if (
            current.TimestampMs > 0
            && neighbor.TimestampMs > 0
            && Math.Abs(current.TimestampMs - neighbor.TimestampMs) > AdjacentWindowMs
        )
        {
            return false;
        }

        return neighbor.TeammateSet.Contains(matePuuid);
    }

    private static List<ParsedGame> ExtractGames(string viewedPuuid, IEnumerable<JObject> historyGames)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<ParsedGame>();
        foreach (var entry in historyGames)
        {
            var game = entry["json"] as JObject ?? entry;
            game = game["info"] as JObject ?? game;
            string gameId = (game["gameId"] ?? entry["gameId"])?.ToString() ?? string.Empty;
            if (string.IsNullOrEmpty(gameId) || !seen.Add(gameId))
            {
                continue;
            }

            if (game["participants"] is not JArray players)
            {
                continue;
            }

            var participants = players.OfType<JObject>().ToArray();
            var viewed = participants.FirstOrDefault(p =>
                string.Equals((string?)p["puuid"], viewedPuuid, StringComparison.OrdinalIgnoreCase)
            );
            int viewedTeam = (int?)viewed?["teamId"] ?? 0;
            if (viewedTeam is not (100 or 200))
            {
                continue;
            }

            var mates = new List<(string Puuid, string Name)>(4);
            var mateSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in participants)
            {
                if (((int?)p["teamId"] ?? 0) != viewedTeam)
                {
                    continue;
                }

                string puuid = (string?)p["puuid"] ?? string.Empty;
                if (
                    string.IsNullOrWhiteSpace(puuid)
                    || string.Equals(puuid, viewedPuuid, StringComparison.OrdinalIgnoreCase)
                    || (Guid.TryParse(puuid, out var guid) && guid == Guid.Empty)
                )
                {
                    continue;
                }

                if (mateSet.Add(puuid))
                {
                    string name =
                        (string?)p["riotIdGameName"]
                        ?? (string?)p["summonerName"]
                        ?? (string?)p["championName"]
                        ?? string.Empty;
                    mates.Add((puuid, name));
                }
            }

            long timestamp =
                (long?)game["gameStartTimestamp"] ?? (long?)game["gameCreation"] ?? (long?)entry["gameCreation"] ?? 0;
            list.Add(new ParsedGame(gameId, timestamp, mates, mateSet));
        }

        list.Sort((a, b) => b.TimestampMs.CompareTo(a.TimestampMs));
        return list;
    }

    private sealed record ParsedGame(
        string GameId,
        long TimestampMs,
        List<(string Puuid, string Name)> Teammates,
        HashSet<string> TeammateSet
    );
}
