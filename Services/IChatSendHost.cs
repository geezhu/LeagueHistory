using League.Models;

namespace League.Services;

/// <summary>
/// <see cref="GameChatSender"/> 向主窗口要的东西：窗口是否在关闭、两队名单、已缓存的玩家战绩，以及界面上的发送设置。
/// 生产实现是 <see cref="FormMain"/>。
/// </summary>
public interface IChatSendHost : ITeamBoard
{
    /// <summary>窗口已释放或正在关闭；此后不再发送。</summary>
    bool IsClosing { get; }

    /// <summary>选人阶段卡片已经查到的玩家战绩，按召唤师 ID 索引；还没有卡片时为空。</summary>
    IReadOnlyDictionary<long, PlayerMatchInfo> CachedPlayerInfos { get; }

    /// <summary>读取「自定义发送」开关和内容；控件只能在界面线程上读。</summary>
    Task<(bool isCustomMode, string content)> ReadSendSettingsAsync();
}
