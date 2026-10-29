using Newtonsoft.Json.Linq;

namespace League.Models;

/// <summary>
/// The mini wave widget asking for the augments on screen to be read, as it writes <c>augment-scan-request.json</c>.
/// A request is read once; one older than a few seconds or from another game is ignored, so a request left behind by
/// a closed widget is never answered later.
/// </summary>
public sealed record AugmentScanRequest(string Id, string Session, long CreatedAt)
{
    private const long MaxAgeMilliseconds = 5000;

    /// <summary>Null unless the request belongs to <paramref name="session"/> and is fresh at <paramref name="now"/>.</summary>
    public static AugmentScanRequest? Parse(JObject value, string session, long now)
    {
        if (
            value["protocol"]?.Type != JTokenType.Integer
            || (long)value["protocol"]! != 1
            || value["id"]?.Type != JTokenType.String
            || !Guid.TryParse((string?)value["id"], out var id)
            || value["session"]?.Type != JTokenType.String
            || session.Length == 0
            || (string?)value["session"] != session
            || value["createdAt"]?.Type != JTokenType.Integer
        )
        {
            return null;
        }

        long created = (long)value["createdAt"]!;
        return created <= now && now - created <= MaxAgeMilliseconds ? new(id.ToString("N"), session, created) : null;
    }
}
