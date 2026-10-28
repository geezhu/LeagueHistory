using League.Clients;
using League.Models;

namespace League.Services;

/// <summary>
/// Joins roster seats to the main window's cached player history. A seat gets a history only when its account is
/// unique in the roster and matches exactly one cache entry, so a history is never shown for the wrong player.
/// </summary>
public static class OverlayPlayerRecords
{
    public static PlayerMatchInfo? Find(LoadingRoster roster, LoadingPlayer player, IEnumerable<PlayerMatchInfo> cached)
    {
        string identity = Identity(player);
        if (player.IdentityHidden || identity.Length == 0 || roster.Players.Count(p => Identity(p) == identity) != 1)
        {
            return null;
        }

        var matches = cached
            .Where(c =>
                c?.Player != null
                && (
                    LoadingRosterIdentityService.HasPuuid(player.Puuid)
                        ? c.Player.Puuid == player.Puuid
                        : c.Player.SummonerId == player.SummonerId
                )
            )
            .Take(2)
            .ToArray();
        if (matches.Length != 1)
        {
            return null;
        }

        // A PUUID entry and a summoner-ID-only entry must not count the same account twice.
        var info = matches[0];
        int owners = roster.Players.Count(q =>
            !q.IdentityHidden
            && (
                LoadingRosterIdentityService.HasPuuid(q.Puuid)
                    ? info.Player.Puuid == q.Puuid
                    : q.SummonerId > 0 && info.Player.SummonerId == q.SummonerId
            )
        );
        return owners == 1 ? info : null;
    }

    /// <summary>
    /// <see cref="Find"/> for premade detection. A hidden seat has no account in the roster, so it takes the history
    /// the cards loaded for its champion, provided exactly one hidden seat and one such history use that champion.
    /// </summary>
    public static PlayerMatchInfo? FindForParty(
        LoadingRoster roster,
        LoadingPlayer player,
        IEnumerable<PlayerMatchInfo> cached
    )
    {
        if (!player.IdentityHidden)
        {
            return Find(roster, player, cached);
        }

        if (
            player.ChampionId <= 0
            || roster.Players.Count(p => p.IdentityHidden && p.ChampionId == player.ChampionId) != 1
        )
        {
            return null;
        }

        var matches = cached
            .Where(c =>
                c?.Player != null
                && c.Player.SummonerId == 0
                && LoadingRosterIdentityService.HasPuuid(c.Player.Puuid)
                && c.Player.ChampionId == player.ChampionId
            )
            .Take(2)
            .ToArray();
        // An account the roster already lists is not a hidden one.
        return matches.Length == 1 && roster.Players.All(p => p.IdentityHidden || p.Puuid != matches[0].Player.Puuid)
            ? matches[0]
            : null;
    }

    private static string Identity(LoadingPlayer p) =>
        LoadingRosterIdentityService.HasPuuid(p.Puuid) ? "p:" + p.Puuid
        : p.SummonerId > 0 ? "s:" + p.SummonerId
        : "";
}
