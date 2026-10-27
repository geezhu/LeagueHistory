namespace League.Models;

/// <summary>
/// Keeps each player's champion fixed for the length of a game. The in-game list names a disguised Neeko after the
/// champion she copies, so a roster rebuilt from it every poll would swap her icon again and again, and anything keyed
/// on the champion in a slot (the Game Bar's respawn marks, its detail pages) would be dropped as "a different player".
/// The first champion seen for a slot, read while the game was loading, is the one that holds.
/// </summary>
public sealed class RosterChampionLock
{
    private readonly Dictionary<string, int> _held = new();
    private string _match = "";

    /// <summary>
    /// Returns <paramref name="roster"/> with every player on the champion held for them. A slot is held from the first
    /// roster read from the live game that names a champion for it, so a client session left over from an earlier game
    /// never fixes one; a new <paramref name="match"/> forgets the old holds.
    /// </summary>
    public LoadingRoster Apply(string match, LoadingRoster roster, bool fromLiveGame)
    {
        if (match != _match)
        {
            _match = match;
            _held.Clear();
        }

        bool changed = false;
        var players = roster
            .Players.Select(player =>
            {
                if (_held.TryGetValue(player.Key, out int held))
                {
                    if (held == player.ChampionId)
                    {
                        return player;
                    }

                    changed = true;
                    return player with { ChampionId = held };
                }

                if (fromLiveGame && player.ChampionId > 0)
                {
                    _held[player.Key] = player.ChampionId;
                }

                return player;
            })
            .ToArray();
        return changed ? roster with { Players = players } : roster;
    }
}
