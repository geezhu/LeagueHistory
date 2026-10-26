using League.Clients;
using Newtonsoft.Json;
using static League.FormMain;

namespace League.Plugins;

/// <summary>Gives the plugin read access to one client connection; it goes stale when the connection or account changes.</summary>
internal sealed class LeagueAnonymousPlayerHost : IAnonymousPlayerHost
{
    private readonly Func<HttpClient?> _client;
    private readonly HttpClient? _connection;
    private readonly SgpSession? _sgp;

    public LeagueAnonymousPlayerHost(Func<HttpClient?> client)
    {
        _client = client;
        _connection = client();
        _sgp = Globals.sgpClient;
        Scope = CurrentScope();
    }

    public string Scope { get; }

    public bool IsCurrent =>
        ReferenceEquals(_connection, _client()) && ReferenceEquals(_sgp, Globals.sgpClient) && Scope == CurrentScope();

    public async Task<string?> GetMatchesAsync(
        string puuid,
        string queueFilter,
        int count,
        CancellationToken cancellationToken
    )
    {
        if (_sgp == null || !IsCurrent)
        {
            return null;
        }

        var matches = await _sgp.SgpFetchLatestMatches(puuid, 0, count, queueFilter, cancellationToken)
            .ConfigureAwait(false);
        return matches?.ToString(Formatting.None);
    }

    public Task<string?> GetSummonerAsync(string puuid, CancellationToken cancellationToken) =>
        GetLcuAsync("/lol-summoner/v2/summoners/puuid/" + Uri.EscapeDataString(puuid), cancellationToken);

    public Task<string?> GetMasteryAsync(string puuid, CancellationToken cancellationToken) =>
        GetLcuAsync("/lol-champion-mastery/v1/" + Uri.EscapeDataString(puuid) + "/champion-mastery", cancellationToken);

    private async Task<string?> GetLcuAsync(string path, CancellationToken cancellationToken)
    {
        if (!IsCurrent)
        {
            return null;
        }

        var response = await new PlayerStatisticsService(() => _connection)
            .GetAsync(path, cancellationToken)
            .ConfigureAwait(false);
        return response.Data?.ToString(Formatting.None);
    }

    private static string CurrentScope() => (Globals.sgpClient?.DataScope ?? "") + "|" + Globals.CurrentPuuid;
}
