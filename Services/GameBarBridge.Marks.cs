using League.Models;
using Newtonsoft.Json.Linq;

namespace League.Services;

public sealed partial class GameBarBridge
{
    /// <summary>The widget's respawn marks for the current session; null when missing, stale or malformed.</summary>
    public async Task<RespawnMarks?> ReadRespawnMarksAsync()
    {
        var scope = _detailScope;
        if (_disposed || scope.Session.Length == 0)
        {
            return null;
        }

        return await _files.ReadAsync(
            "respawn-marks.json",
            4096,
            json =>
            {
                var marks = RespawnMarks.Parse(json, scope.Session);
                // A mark names a slot and the champion seen there; a changed slot is no longer the marked player.
                return marks == null
                    ? null
                    : marks with
                    {
                        Slots = marks
                            .Slots.Where((slot, i) => scope.Heroes.ElementAtOrDefault(slot) == marks.Heroes[i])
                            .ToArray(),
                    };
            }
        );
    }
}
