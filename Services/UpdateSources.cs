namespace League.Services;

public enum UpdateSourceKind
{
    None,
    Fork,
    Upstream,
    Custom,
}

/// <summary>
/// Resolves a configured update source into a GitHub Releases API (or custom HTTPS) endpoint.
/// Empty means updates are disabled.
/// </summary>
public static class UpdateSources
{
    public const string None = "";
    public const string ForkRepository = "geezhu/LeagueHistory";
    public const string UpstreamRepository = "mizi6654/LeagueHistory";

    public static UpdateSourceKind Classify(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return UpdateSourceKind.None;
        }

        string trimmed = source.Trim();
        if (string.Equals(trimmed, ForkRepository, StringComparison.OrdinalIgnoreCase))
        {
            return UpdateSourceKind.Fork;
        }

        if (string.Equals(trimmed, UpstreamRepository, StringComparison.OrdinalIgnoreCase))
        {
            return UpdateSourceKind.Upstream;
        }

        return UpdateSourceKind.Custom;
    }

    /// <summary>
    /// Converts a repository shorthand (<c>owner/repo</c>), GitHub repository/releases URL, or direct HTTPS
    /// endpoint into the URL to fetch the latest release JSON from. Returns <see langword="null"/> when updates are
    /// disabled or the input is not a valid update source.
    /// </summary>
    public static string? ResolveLatestReleaseApiUrl(string? source)
    {
        if (string.IsNullOrWhiteSpace(source))
        {
            return null;
        }

        string trimmed = source.Trim();

        if (TryParseOwnerRepo(trimmed, out string owner, out string repo))
        {
            return BuildGitHubLatestReleaseUrl(owner, repo);
        }

        string candidate = trimmed.StartsWith("github.com/", StringComparison.OrdinalIgnoreCase)
            ? "https://" + trimmed
            : trimmed;

        if (!Uri.TryCreate(candidate, UriKind.Absolute, out Uri? uri))
        {
            return null;
        }

        if (
            !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrEmpty(uri.UserInfo)
        )
        {
            return null;
        }

        if (
            string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Host, "www.github.com", StringComparison.OrdinalIgnoreCase)
        )
        {
            return TryResolveGitHubWebUrl(uri);
        }

        if (string.Equals(uri.Host, "api.github.com", StringComparison.OrdinalIgnoreCase))
        {
            return TryResolveGitHubApiUrl(uri);
        }

        return uri.AbsoluteUri;
    }

    private static string? TryResolveGitHubWebUrl(Uri uri)
    {
        string[] segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            return null;
        }

        return TryNormalizeRepo(segments[0], segments[1], out string owner, out string repo)
            ? BuildGitHubLatestReleaseUrl(owner, repo)
            : null;
    }

    private static string? TryResolveGitHubApiUrl(Uri uri)
    {
        string[] segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (
            segments.Length >= 3
            && string.Equals(segments[0], "repos", StringComparison.OrdinalIgnoreCase)
            && TryNormalizeRepo(segments[1], segments[2], out string owner, out string repo)
        )
        {
            return BuildGitHubLatestReleaseUrl(owner, repo);
        }

        return null;
    }

    private static bool TryParseOwnerRepo(string text, out string owner, out string repo)
    {
        owner = "";
        repo = "";
        if (text.Contains("://", StringComparison.Ordinal) || text.Any(char.IsWhiteSpace))
        {
            return false;
        }

        string[] parts = text.Trim('/').Split('/');
        return parts.Length == 2 && TryNormalizeRepo(parts[0], parts[1], out owner, out repo);
    }

    private static bool TryNormalizeRepo(string rawOwner, string rawRepo, out string owner, out string repo)
    {
        owner = rawOwner.Trim();
        repo = rawRepo.Trim();
        if (repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            repo = repo[..^4];
        }

        return IsValidGitHubOwner(owner) && IsValidGitHubRepo(repo);
    }

    private static bool IsValidGitHubOwner(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        foreach (char c in value)
        {
            if (!(char.IsLetterOrDigit(c) || c is '-' or '_'))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsValidGitHubRepo(string value)
    {
        if (string.IsNullOrEmpty(value) || value is "." or "..")
        {
            return false;
        }

        foreach (char c in value)
        {
            if (!(char.IsLetterOrDigit(c) || c is '-' or '_' or '.'))
            {
                return false;
            }
        }

        return true;
    }

    private static string BuildGitHubLatestReleaseUrl(string owner, string repo) =>
        $"https://api.github.com/repos/{owner}/{repo}/releases/latest";
}
