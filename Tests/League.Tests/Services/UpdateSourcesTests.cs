using League.Services;

namespace League.Tests.Services;

public class UpdateSourcesTests
{
    [Theory]
    [InlineData(null, UpdateSourceKind.None)]
    [InlineData("", UpdateSourceKind.None)]
    [InlineData("   ", UpdateSourceKind.None)]
    [InlineData("geezhu/LeagueHistory", UpdateSourceKind.Fork)]
    [InlineData("  GEEZHU/leaguehistory ", UpdateSourceKind.Fork)]
    [InlineData("mizi6654/LeagueHistory", UpdateSourceKind.Upstream)]
    [InlineData("MIZI6654/LeagueHistory", UpdateSourceKind.Upstream)]
    [InlineData("someone/LeagueHistory", UpdateSourceKind.Custom)]
    [InlineData("https://github.com/geezhu/LeagueHistory", UpdateSourceKind.Custom)]
    public void Classify_SourceString_ReturnsExpectedKind(string? source, UpdateSourceKind expected)
    {
        UpdateSourceKind actual = UpdateSources.Classify(source);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ResolveLatestReleaseApiUrl_EmptySource_ReturnsNull(string? source)
    {
        Assert.Null(UpdateSources.ResolveLatestReleaseApiUrl(source));
    }

    [Theory]
    [InlineData("geezhu/LeagueHistory", "https://api.github.com/repos/geezhu/LeagueHistory/releases/latest")]
    [InlineData("mizi6654/LeagueHistory", "https://api.github.com/repos/mizi6654/LeagueHistory/releases/latest")]
    [InlineData("user-1/my.repo.git", "https://api.github.com/repos/user-1/my.repo/releases/latest")]
    [InlineData(
        "https://github.com/geezhu/LeagueHistory",
        "https://api.github.com/repos/geezhu/LeagueHistory/releases/latest"
    )]
    [InlineData(
        "https://github.com/geezhu/LeagueHistory.git",
        "https://api.github.com/repos/geezhu/LeagueHistory/releases/latest"
    )]
    [InlineData(
        "https://github.com/geezhu/LeagueHistory/releases/latest",
        "https://api.github.com/repos/geezhu/LeagueHistory/releases/latest"
    )]
    [InlineData("github.com/geezhu/LeagueHistory", "https://api.github.com/repos/geezhu/LeagueHistory/releases/latest")]
    [InlineData(
        "https://api.github.com/repos/geezhu/LeagueHistory/releases/latest",
        "https://api.github.com/repos/geezhu/LeagueHistory/releases/latest"
    )]
    [InlineData(
        "https://api.github.com/repos/geezhu/LeagueHistory",
        "https://api.github.com/repos/geezhu/LeagueHistory/releases/latest"
    )]
    [InlineData("https://mirror.example.com/league/latest.json", "https://mirror.example.com/league/latest.json")]
    public void ResolveLatestReleaseApiUrl_ValidSource_ReturnsExpectedEndpoint(string source, string expected)
    {
        string? actual = UpdateSources.ResolveLatestReleaseApiUrl(source);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("not-a-repo")]
    [InlineData("github.com/onlyowner")]
    [InlineData("owner/..")]
    [InlineData("owner/repo/extra")]
    [InlineData("http://mirror.example.com/latest.json")]
    [InlineData("file:///C:/update.json")]
    [InlineData("https://user:pass@mirror.example.com/latest.json")]
    [InlineData("https://github.com/onlyowner")]
    [InlineData("https://api.github.com/users/geezhu")]
    public void ResolveLatestReleaseApiUrl_InvalidSource_ReturnsNull(string source)
    {
        Assert.Null(UpdateSources.ResolveLatestReleaseApiUrl(source));
    }
}
