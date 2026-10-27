namespace League.Models;

/// <summary>
/// The arithmetic behind the history list's pages. The client serves at most <see cref="ApiLimit"/> games per player,
/// so the last page may be short or absent whatever the page size.
/// </summary>
public static class HistoryPaging
{
    public const int ApiLimit = 200;

    /// <summary>
    /// The slice of the history that <paramref name="page"/> (one-based) asks for. <c>Count</c> is cut to the games the
    /// client still serves, and is zero or less once the page lies wholly beyond the limit.
    /// </summary>
    public static (int Start, int Count) Window(int page, int pageSize)
    {
        int start = (page - 1) * pageSize;
        return (start, Math.Min(pageSize, ApiLimit - start));
    }

    /// <summary>The most pages the client can serve at this size; the true end shows only when a page comes back short.</summary>
    public static int MaxPages(int pageSize) => (int)Math.Ceiling(ApiLimit / (double)pageSize);

    /// <summary>
    /// Whether a next page is worth offering after a page came back. With an outcome filter the pager decides the page
    /// count (<paramref name="knownPages"/>); otherwise a full page below the limit means more may follow.
    /// </summary>
    public static bool HasNext(
        bool outcomeFiltered,
        int page,
        int knownPages,
        int start,
        int requested,
        int returned
    ) => outcomeFiltered ? page < knownPages : returned >= requested && start + returned < ApiLimit;
}
