using Newtonsoft.Json.Linq;

namespace League.Models;

/// <summary>
/// The champions left on the bench in an ARAM-style champion select, kept after it ends so the player can still see
/// what was available. Each snapshot replaces the last, because the bench changes with every swap and reroll.
/// </summary>
public sealed class ChampSelectRecord
{
    private IReadOnlyList<int> _champions = [];

    /// <summary>Raised from whichever thread read the snapshot, only when the bench differs from the last one.</summary>
    public event Action? Changed;

    /// <summary>The bench champions in the order the client lists them.</summary>
    public IReadOnlyList<int> Champions => _champions;

    public bool IsEmpty => _champions.Count == 0;

    /// <summary>Records the bench of a champion select session; a session without a bench list is ignored.</summary>
    public void Update(JObject session)
    {
        if (session["benchChampions"] is JArray bench)
        {
            Replace(Ids(bench));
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

    private static int[] Ids(JArray bench) =>
        bench.OfType<JObject>().Select(item => item.Value<int?>("championId") ?? 0).Where(id => id > 0).ToArray();
}
