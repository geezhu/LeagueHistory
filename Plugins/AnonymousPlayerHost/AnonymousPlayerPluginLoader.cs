using League.Clients;
using League.Services;

namespace League.Plugins;

/// <summary>
/// Finds the optional anonymous player plugin. Without the DLL, or when it cannot be used, <see cref="Current"/> is
/// null and every caller keeps the built-in behavior.
/// </summary>
internal static class AnonymousPlayerPluginLoader
{
    private const string PluginFile = "League.AnonymousPlayer.Plugin.dll";

    private static readonly Lazy<NativeAnonymousPlayerPlugin?> Instance = new(Load);

    public static NativeAnonymousPlayerPlugin? Current => Instance.Value;

    public static IAnonymousPlayerHost CreateHost(Func<HttpClient?> client, SgpSession? sgp = null) =>
        new LeagueAnonymousPlayerHost(client, sgp);

    private static NativeAnonymousPlayerPlugin? Load()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Plugins", PluginFile);
        if (!File.Exists(path))
        {
            AppLog.Shared.Info(LogCategory.Data, "[匿名玩家插件] 未找到插件，匿名玩家保持隐藏。");
            return null;
        }

        try
        {
            var plugin = NativeAnonymousPlayerPlugin.Load(path);
            AppLog.Shared.Info(LogCategory.Data, "[匿名玩家插件] 已加载。");
            return plugin;
        }
        catch (Exception error)
        {
            // A missing export, a wrong file or another interface version must never take the app down.
            AppLog.Shared.Warn(LogCategory.Data, "[匿名玩家插件] 加载失败，匿名玩家保持隐藏。", error);
            return null;
        }
    }
}
