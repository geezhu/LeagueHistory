using League.Controls;

namespace League;

public partial class FormMain
{
    private ChatAiSettingsController? _chatAiSettingsController;

    private void ConfigureChatAiSettings(FlowLayoutPanel parent)
    {
        _chatAiSettingsController?.Dispose();
        _chatAiSettingsController = new ChatAiSettingsController(() => _appConfig, SaveAppConfig);
        SettingsCard(parent, "AI 聊天清洗（本地 llama-server / 小模型）", _chatAiSettingsController.Content);
        SettingsCard(parent, "AI 快捷回复（云端大模型 + 对局工具调用）", _chatAiSettingsController.ReplyContent);
        _chatAiSettingsController.Attach();
    }
}
