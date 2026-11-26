using Newtonsoft.Json.Linq;

namespace League.Models;

/// <summary>
/// Our team's champions in champion select, kept after it ends so the player can still see who was picked once the
/// game has started. Each snapshot replaces the last, because players change their pick until it is locked in.
/// </summary>
public sealed class ChampSelectRecord
{
    private IReadOnlyList<int> _champions = [];

    /// <summary>Raised from whichever thread read the snapshot, only when the picks differ from the last one.</summary>
    public event Action? Changed;

    /// <summary>Our team's champions in seat order; empty seats are left out.</summary>
    public IReadOnlyList<int> Champions => _champions;

    public bool IsEmpty => _champions.Count == 0;

    /// <summary>Records the picks of a champion select session; a session without a team is ignored.</summary>
    public void Update(JObject session)
    {
        if (session["myTeam"] is JArray mine)
        {
            Replace(Picks(mine));
        }
    }

    public void Reset() => Replace([]);

    private void Replace(IReadOnlyList<int> champions)
    {
        if (champions.SequenceEqual(_champions))
        {
            return;
        }

        _champions = champions;
        Changed?.Invoke();
    }

    private static int[] Picks(JArray team) =>
        team.OfType<JObject>()
            .OrderBy(player => player.Value<int?>("cellId") ?? 0)
            .Select(player => player.Value<int?>("championId") ?? 0)
            .Where(id => id > 0)
            .ToArray();
}
