using Newtonsoft.Json.Linq;

namespace League.Models;

/// <summary>
/// The champions shown in champion select, kept after it ends so the player can still see who was picked once the game
/// has started. Each snapshot replaces the last, because players change their pick until it is locked in.
/// </summary>
public sealed class ChampSelectRecord
{
    private IReadOnlyList<int> _allies = [];
    private IReadOnlyList<int> _enemies = [];

    /// <summary>Raised from whichever thread read the snapshot, only when the picks differ from the last one.</summary>
    public event Action? Changed;

    /// <summary>Our team's champions in seat order; empty seats are left out.</summary>
    public IReadOnlyList<int> Allies => _allies;

    /// <summary>The enemy champions the client has revealed so far, in seat order.</summary>
    public IReadOnlyList<int> Enemies => _enemies;

    public bool IsEmpty => _allies.Count == 0 && _enemies.Count == 0;

    /// <summary>Records the picks of a champion select session; a session without a team is ignored.</summary>
    public void Update(JObject session)
    {
        if (session["myTeam"] is not JArray mine)
        {
            return;
        }

        Replace(Picks(mine), Picks(session["theirTeam"] as JArray));
    }

    public void Reset() => Replace([], []);

    private void Replace(IReadOnlyList<int> allies, IReadOnlyList<int> enemies)
    {
        if (allies.SequenceEqual(_allies) && enemies.SequenceEqual(_enemies))
        {
            return;
        }

        _allies = allies;
        _enemies = enemies;
        Changed?.Invoke();
    }

    private static int[] Picks(JArray? team) =>
        team == null
            ? []
            : team.OfType<JObject>()
                .OrderBy(player => player.Value<int?>("cellId") ?? 0)
                .Select(player => player.Value<int?>("championId") ?? 0)
                .Where(id => id > 0)
                .ToArray();
}
