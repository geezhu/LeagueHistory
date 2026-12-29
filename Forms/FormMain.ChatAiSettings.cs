using League.Controls;

namespace League;

public partial class FormMain
{
    private ChatAiSettingsController? _chatAiSettingsController;

    private void ConfigureChatAiSettings(FlowLayoutPanel parent)
    {
        _chatAiSettingsController?.Dispose();
        _chatAiSettingsController = new ChatAiSettingsController(() => _appConfig, SaveAppConfig);
        SettingsCard(parent, "AI 聊天清洗与回复（llama-server / Ollama）", _chatAiSettingsController.Content);
        _chatAiSettingsController.Attach();
    }
}
