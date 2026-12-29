using League.PrimaryElection;

namespace League.Models
{
    public class LeagueConfig
    {
        public bool EnableChampionSelectAssistant { get; set; } = true;
        public bool EnableChampSelectClientOverlay { get; set; } = true;
        public bool EnableInGameOverlay { get; set; } = true;
        public double InGameOverlayBallX { get; set; } = 0.96;
        public double InGameOverlayBallY { get; set; } = 0.38;
        public bool EnableInGameWaveStrip { get; set; } = false;
        public double InGameWaveStripX { get; set; } = 0.50;
        public double InGameWaveStripY { get; set; } = 0.02;
        public bool InGameWaveStripCollapsed { get; set; } = false;
        public int InGameWaveStripOpacity { get; set; } = 82;
        public bool OverlayEnemySurvivalSound { get; set; } = true;
        public bool OverlayAllySurvivalSound { get; set; } = false;
        public bool OverlaySummonerSound { get; set; } = true;
        public string OverlayCannonSound { get; set; } = "off";
        public bool OverlayRespawnMarkSound { get; set; } = true;
        public string OverlayChatDecomposeMode { get; set; } = "off";
        public bool SaveChatHistoryDebugCaptures { get; set; } = false;
        public string ChatAiBackend { get; set; } = "llama-server";
        public string ChatAiDevice { get; set; } = "gpu";
        public string ChatAiModel { get; set; } = "Qwen3.5-4B-Q4_K_M.gguf";
        public string ChatAiEndpoint { get; set; } = "http://127.0.0.1:11435/v1";
        public string ChatAiApiKey { get; set; } = string.Empty;
        public bool ChatAiAutoClean { get; set; } = false;
        public string ChatReplyEndpoint { get; set; } = string.Empty;
        public string ChatReplyApiKey { get; set; } = string.Empty;
        public string ChatReplyModel { get; set; } = string.Empty;
        public bool ChatReplyEnableTools { get; set; } = true;
        public bool ChatAiUseLocalVisionOcr { get; set; } = true;
        public bool ChatAiUseCloudVisionOcr { get; set; } = false;
        public bool EnableLoadingOverlay { get; set; } = true;
        public string LoadingOverlayBackend { get; set; } = "Desktop";

        /// <summary>
        /// Game Bar「League 兵线」组件的背景不透明度（百分比，20–100）
        /// </summary>
        public int GameBarWaveOpacity { get; set; } = DefaultGameBarWaveOpacity;

        public const int DefaultGameBarWaveOpacity = 20,
            MinGameBarWaveOpacity = 20,
            MaxGameBarWaveOpacity = 100;
        public int AramMetaCacheMinutes { get; set; } = 1440;
        public int AramBalanceCacheMinutes { get; set; } = 1440;
        public int ChampionAnalysisCacheMinutes { get; set; } = 1440;
        public int ChampionMasteryCacheMinutes { get; set; } = 30;
        public int OpggCacheMinutes { get; set; } = 1440;
        public string VoiceMicrophoneId { get; set; } = string.Empty;

        /// <summary>
        /// 首次启动时已自动打开过「准备情况」页；之后只在设置里查看
        /// </summary>
        public bool SetupChecklistShown { get; set; } = false;

        /// <summary>
        /// 游戏结束后自动退出并返回客户端
        /// </summary>
        public bool AutoExitGameAfterEnd { get; set; } = false;

        /// <summary>
        /// 是否过滤游戏模式战绩
        /// </summary>
        public bool FilterByGameMode { get; set; } = false; // 默认查询所有

        /// <summary>
        /// 选人卡片查询的近期战绩场数（仅允许 10/20/30/50）
        /// </summary>
        public int CardMatchHistoryCount { get; set; } = 20;

        /// <summary>
        /// 预选相关配置
        /// </summary>
        public PreliminaryConfig Preliminary { get; set; } = new PreliminaryConfig();

        // 默认全开，确保升级后旧用户行为不变
        public bool EnablePreliminaryInNormal { get; set; } = false; // 匹配（盲选/征召）
        public bool EnablePreliminaryInRanked { get; set; } = false; // 排位（单双/灵活）
        public bool EnablePreliminaryInAram { get; set; } = false; // 大乱斗
        public bool EnablePreliminaryInNexusBlitz { get; set; } = false; // 海克斯大乱斗（2400）
        public bool EnablePreliminaryInUrf { get; set; } = false; // 无限乱斗（900，随机）
        public bool EnablePreliminaryInPickUrf { get; set; } = false; // 无限火力（1900，自选）
        public bool EnablePreliminaryInClassic { get; set; } = false; // 经典峡谷（4310）与经典人机（4320）
        public bool EnablePreliminaryInBot { get; set; } = false; // 普通人机（830/840/850/870/880/890）

        /// <summary>
        /// 快捷键：选人阶段发送，默认 Ctrl+F7（格式见 GameHotkeys）
        /// </summary>
        public string HotkeyChampSelect { get; set; } = "Ctrl+F7";

        /// <summary>
        /// 快捷键：游戏内发送我方，默认 F9
        /// </summary>
        public string HotkeyMyTeam { get; set; } = "F9";

        /// <summary>
        /// 快捷键：游戏内发送双方，默认 F11
        /// </summary>
        public string HotkeyFullTeam { get; set; } = "F11";

        /// <summary>
        /// 发送信息模式：1 = 自动发送战绩，2 = 发送自定义文本
        /// </summary>
        public int SendMode { get; set; } = 1;

        /// <summary>
        /// 存储自定义发送的文本内容（支持多行诗词/歌词）
        /// </summary>
        public string CustomSendContent { get; set; } = string.Empty;

        /// <summary>
        /// 是否启用自动接受对局（Ready Check）
        /// </summary>
        public bool EnableAutoAcceptQueue { get; set; } = false;

        /// <summary>
        /// 自动接受对局的延迟秒数（0=立即，5，10）
        /// </summary>
        public int AutoAcceptDelaySeconds { get; set; } = 0;

        /// <summary>
        /// 发送战绩时是否隐藏自己
        /// </summary>
        public bool HideSelfWhenSending { get; set; } = false; // 默认隐藏自己

        /// <summary>
        /// 发送战绩时是否使用英雄名称代替玩家名称
        /// </summary>
        public bool UseChampionNameWhenSending { get; set; } = false; // 默认使用英雄名

        /// <summary>
        /// 自动跳过点赞界面
        /// </summary>
        public bool EnableSkipHonor { get; set; } = false;

        /// <summary>
        /// 自动跳过结算统计界面
        /// </summary>
        public bool EnableSkipEndOfGameStats { get; set; } = false;

        /// <summary>
        /// 游戏结束后显示本局总结面板（点赞 / 拉黑文案）
        /// </summary>
        public bool EnableEndOfGamePanel { get; set; } = true;

        /// <summary>
        /// 英雄偏好皮肤：key=championId, value=skinId
        /// </summary>
        public Dictionary<int, int> PreferredChampionSkins { get; set; } = new();

        /// <summary>
        /// 是否仅显示账号已有英雄
        /// </summary>
        public bool SkinBrowserOwnedOnly { get; set; } = true;

        /// <summary>
        /// 是否仅显示已有皮肤的英雄
        /// </summary>
        public bool SkinBrowserHasSkinOnly { get; set; } = true;

        /// <summary>
        /// 选人阶段是否按 PreferredChampionSkins 自动切皮肤
        /// </summary>
        public bool EnableAutoSkinSelect { get; set; } = false;

        /// <summary>
        /// 游戏开始时敌方出现这些英雄就发出提示音；为空即关闭。设置页整体替换列表而不原地修改，后台读取不会读到改了一半的列表。
        /// </summary>
        public List<int> AlertChampionIds { get; set; } = new();

        /// <summary>
        /// 自动更新源；为空表示不检查更新（默认）。支持预设仓库名（owner/repo）、GitHub 链接或 Releases API 地址。
        /// </summary>
        public string UpdateSource { get; set; } = string.Empty;
    }
}
