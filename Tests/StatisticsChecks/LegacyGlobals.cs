using League.Clients;
using League.Infrastructure;

/// <summary>
/// The session and resources the old checks swap in before they build the objects under test. The application no
/// longer has a global for them; this holder goes away with the old suite.
/// </summary>
internal static class LegacyGlobals
{
    public static LcuSession lcuClient = new();
    public static SgpSession sgpClient = new();
    public static ResourceLoading resLoading = new();
}
