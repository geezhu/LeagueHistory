using Newtonsoft.Json.Linq;

namespace League.Models;

/// <summary>
/// The name a hidden player's card shows once the plugin has found their account: the real name marked "(隐藏)", so
/// the card still says the player hid it. Without a usable name the card keeps the plain "隐藏玩家".
/// </summary>
public readonly record struct HiddenPlayerName(string Display, string Full)
{
    public const string Unknown = "隐藏玩家";
    private const string Marker = "(隐藏)";

    public static HiddenPlayerName Fallback { get; } = new(Unknown, Unknown);

    /// <param name="summonerJson">The client's summoner record for the account, as the plugin host returns it.</param>
    public static HiddenPlayerName From(string? summonerJson)
    {
        JObject? row;
        try
        {
            row = string.IsNullOrWhiteSpace(summonerJson) ? null : JToken.Parse(summonerJson) as JObject;
        }
        catch (Newtonsoft.Json.JsonException)
        {
            return Fallback;
        }

        string name = ((string?)row?["gameName"])?.Trim() ?? "";
        string tag = ((string?)row?["tagLine"])?.Trim() ?? "";
        if (name.Length == 0)
        {
            name = ((string?)row?["displayName"])?.Trim() ?? "";
        }

        if (name.Length == 0)
        {
            return Fallback;
        }

        // The full name is what a click copies, so it stays the real Riot ID without the marker.
        return new HiddenPlayerName(name + Marker, tag.Length > 0 ? $"{name}#{tag}" : name);
    }
}
