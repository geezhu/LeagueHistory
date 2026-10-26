using Newtonsoft.Json.Linq;

namespace League.Plugins;

/// <summary>One player of the live match in list order; <paramref name="Hidden"/> is true when the card hides them.</summary>
public sealed record AnonymousSlot(int ChampionId, bool Hidden);

/// <summary>The game session as the client reports it, the accounts the roster already shows, and the live players.</summary>
public sealed record AnonymousRoster(
    string MatchId,
    JObject Session,
    IReadOnlyList<string> KnownPuuids,
    IReadOnlyList<AnonymousSlot> Slots
);

/// <summary>The display name the plugin found for the player at <paramref name="Index"/> of the roster's slots.</summary>
public sealed record AnonymousName(int Index, string Name);

/// <summary>The match list the plugin found, with the account it belongs to.</summary>
public sealed record AnonymousMatches(string Puuid, string MatchesJson);

/// <summary>What the app lets the plugin read. Every call returns null when the data is unavailable.</summary>
public interface IAnonymousPlayerHost
{
    /// <summary>False once the client connection or account has changed; late results must then be dropped.</summary>
    bool IsCurrent { get; }

    /// <summary>Identifies the account and region the data belongs to, for keying caches.</summary>
    string Scope { get; }

    Task<string?> GetMatchesAsync(string puuid, string queueFilter, int count, CancellationToken cancellationToken);

    Task<string?> GetSummonerAsync(string puuid, CancellationToken cancellationToken);

    Task<string?> GetMasteryAsync(string puuid, CancellationToken cancellationToken);
}
