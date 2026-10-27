using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Services;

public sealed partial class GameBarBridge
{
    /// <summary>The ally summoner timers the widget's player started this session; null when missing or malformed.</summary>
    public async Task<SummonerTimer[]?> ReadSummonerTimersAsync()
    {
        string session = _detailScope.Session;
        if (_disposed || session.Length == 0)
        {
            return null;
        }

        return await _files.ReadAsync("summoner-timers.json", 8192, json => SummonerSpells.ParseTimers(json, session));
    }

    // Enemies' spells carry no cooldown or start, so the widget has nothing to time them with.
    private static void AddSummonerFields(JObject row, string key, OverlayLiveState live)
    {
        if (live.Summoners.GetValueOrDefault(key) is not { Length: > 0 } summoners)
        {
            return;
        }

        row["summoners"] = new JArray(
            summoners.Select(summoner =>
            {
                bool timed = summoner.Cooldown > 0;
                var value = new JObject
                {
                    ["slot"] = summoner.Slot,
                    ["spell"] = summoner.Spell.Id,
                    ["name"] = summoner.Spell.Name,
                    ["timed"] = timed,
                };
                if (timed)
                {
                    value["cooldown"] = Math.Round(summoner.Cooldown, 1);
                    value["started"] = summoner.Started;
                }

                return value;
            })
        );
    }

    // The icons once per snapshot by spell, rather than on every card that has the spell.
    private static JObject SummonerIconsJson(OverlayLiveState? live) =>
        new(
            (live?.SummonerIcons ?? new Dictionary<string, string>())
                .Where(icon =>
                    live!.Summoners.Values.Any(summoners => summoners.Any(summoner => summoner.Spell.Id == icon.Key))
                )
                .Select(icon => new JProperty(icon.Key, icon.Value))
        );
}
