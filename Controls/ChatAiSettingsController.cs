using System.Diagnostics;
using League.Models;
using League.Services;

namespace League.Controls;

/// <summary>
/// Settings card controller under "消息发送" for downloading llama-server (Vulkan), downloading/selecting GGUF models,
/// choosing GPU/CPU or external OpenAI/Ollama endpoints, and testing JSON chat cleaning.
/// </summary>
internal sealed class ChatAiSettingsController : IDisposable
{
    private readonly Func<LeagueConfig?> _getConfig;
    private readonly Action _saveConfig;
    private readonly LocalLlmManager _llm;
    private readonly ChatHistoryAiService _aiService = new();

    private readonly ComboBox _backendCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    private readonly ComboBox _deviceCombo = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
    private readonly ComboBox _modelCombo = new() { DropDownStyle = ComboBoxStyle.DropDown, Width = 240 };
    private readonly TextBox _endpointBox = new() { Width = 240 };
    private readonly TextBox _apiKeyBox = new() { Width = 240, UseSystemPasswordChar = true };
    private readonly CheckBox _autoCleanCheck = new() { AutoSize = true, Text = "" };
    private readonly CheckBox _useLocalVisionOcrCheck = new() { AutoSize = true, Text = "" };

    private readonly TextBox _replyEndpointBox = new() { Width = 260 };
    private readonly TextBox _replyApiKeyBox = new() { Width = 260, UseSystemPasswordChar = true };
    private readonly ComboBox _replyModelCombo = new() { DropDownStyle = ComboBoxStyle.DropDown, Width = 220 };
    private readonly Button _fetchReplyModelsButton = new() { AutoSize = true, Text = "拉取模型" };
    private readonly CheckBox _replyEnableToolsCheck = new() { AutoSize = true, Text = "" };
    private readonly CheckBox _useCloudVisionOcrCheck = new() { AutoSize = true, Text = "" };
    private readonly Button _testReplyButton = new() { AutoSize = true, Text = "测试云端回复" };
    private readonly Label _replyStatus = new() { AutoSize = true };

    private readonly Label _runtimeStatus = new() { AutoSize = true };
    private readonly Button _downloadRuntimeButton = new() { AutoSize = true, Text = "下载 llama-server (~31MB)" };
    private readonly Button _downloadModelButton = new() { AutoSize = true, Text = "下载所选模型" };
    private readonly Button _openFolderButton = new() { AutoSize = true, Text = "打开目录" };
    private readonly Button _testButton = new() { AutoSize = true, Text = "测试清洗" };
    private readonly Button _cancelButton = new()
    {
        AutoSize = true,
        Text = "取消",
        Visible = false,
    };
    private readonly Label _actionStatus = new() { AutoSize = true };

    private CancellationTokenSource? _activeCts;
    private bool _loading;

    public ChatAiSettingsController(Func<LeagueConfig?> getConfig, Action saveConfig, LocalLlmManager? llm = null)
    {
        _getConfig = getConfig;
        _saveConfig = saveConfig;
        _llm = llm ?? LocalLlmManager.Shared;
        Content = BuildControls();
        ReplyContent = BuildReplyControls();
    }

    public Control[] Content { get; }

    public Control[] ReplyContent { get; }

    public void Attach()
    {
        _loading = true;
        try
        {
            LeagueConfig? config = _getConfig();
            SelectBackend(config?.ChatAiBackend ?? "llama-server");
            SelectDevice(config?.ChatAiDevice ?? "gpu");
            PopulateModelCombo(config?.ChatAiModel ?? LocalLlmManager.ModelPresets[0].FileName);
            _endpointBox.Text = config?.ChatAiEndpoint ?? LocalLlmManager.DefaultLocalEndpoint;
            _apiKeyBox.Text = config?.ChatAiApiKey ?? string.Empty;
            _autoCleanCheck.Checked = config?.ChatAiAutoClean ?? false;
            bool useLocalVision = config?.ChatAiUseLocalVisionOcr ?? true;
            bool useCloudVision = config?.ChatAiUseCloudVisionOcr ?? false;
            if (useLocalVision && useCloudVision)
            {
                useCloudVision = false;
            }

            _useLocalVisionOcrCheck.Checked = useLocalVision;

            _replyEndpointBox.Text = config?.ChatReplyEndpoint ?? string.Empty;
            _replyApiKeyBox.Text = config?.ChatReplyApiKey ?? string.Empty;
            _replyModelCombo.Text = config?.ChatReplyModel ?? string.Empty;
            _replyEnableToolsCheck.Checked = config?.ChatReplyEnableTools ?? true;
            _useCloudVisionOcrCheck.Checked = useCloudVision;
            RefreshStatus();
        }
        finally
        {
            _loading = false;
        }
    }

    public void Dispose()
    {
        _activeCts?.Cancel();
        _activeCts?.Dispose();
        _activeCts = null;
    }

    private Control[] BuildControls()
    {
        _backendCombo.Items.AddRange(["本机 llama-server", "外部 OpenAI / Ollama 接口", "关闭"]);
        _deviceCombo.Items.AddRange(["GPU (CUDA · N卡满速)", "GPU (Vulkan · 通用轻量)", "仅 CPU"]);

        _backendCombo.SelectedIndexChanged += (_, _) => OnConfigChanged();
        _deviceCombo.SelectedIndexChanged += (_, _) => OnConfigChanged();
        _modelCombo.TextChanged += (_, _) => OnConfigChanged();
        _endpointBox.Leave += (_, _) => OnConfigChanged();
        _apiKeyBox.Leave += (_, _) => OnConfigChanged();
        _autoCleanCheck.CheckedChanged += (_, _) => OnConfigChanged();
        _useLocalVisionOcrCheck.CheckedChanged += (_, _) => OnVisionOcrToggled(localChanged: true);

        _downloadRuntimeButton.Click += async (_, _) => await DownloadRuntimeAsync();
        _downloadModelButton.Click += async (_, _) => await DownloadSelectedModelAsync();
        _openFolderButton.Click += (_, _) => OpenLocalLlmFolder();
        _testButton.Click += async (_, _) => await RunTestCleanAsync();
        _cancelButton.Click += (_, _) => _activeCts?.Cancel();

        var runtimeActions = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = true,
            BackColor = Color.Transparent,
            Margin = Padding.Empty,
        };
        runtimeActions.Controls.Add(_runtimeStatus);
        runtimeActions.Controls.Add(_downloadRuntimeButton);
        runtimeActions.Controls.Add(_downloadModelButton);
        runtimeActions.Controls.Add(_openFolderButton);
        runtimeActions.Controls.Add(_testButton);
        runtimeActions.Controls.Add(_cancelButton);

        return
        [
            new SettingRow(
                "AI 后端模式",
                "支持本机绿色 llama-server（免装 Ollama）或外部 OpenAI/Ollama 接口",
                _backendCombo
            ),
            new SettingRow("推理设备", "RTX 独显建议 GPU (Vulkan)；不占显存可选仅 CPU", _deviceCombo),
            new SettingRow(
                "模型选择 / 名称",
                "本机模式选择 GGUF 文件，外部接口填写模型名（如 qwen3.5:0.8b）",
                _modelCombo
            ),
            new SettingRow("外部接口地址", "仅外部接口模式生效，例如 http://127.0.0.1:11434/v1", _endpointBox),
            new SettingRow("API Key（可选）", "本地 Ollama / llama-server 留空即可", _apiKeyBox),
            new SettingRow("提取后自动 AI 清洗", "关闭时可在游戏内抽屉手动点「AI清洗」或「生成回复」", _autoCleanCheck),
            new SettingRow(
                "本机视觉模型直接识图",
                "开启后「提取 / 增量」直接用本机多模态模型（如 Qwen3.5-4B）识图，零错字且免二次清洗",
                _useLocalVisionOcrCheck
            ),
            new SettingRow("运行环境与操作", null, runtimeActions),
            _actionStatus,
        ];
    }

    private Control[] BuildReplyControls()
    {
        _replyEndpointBox.PlaceholderText = "例如 https://api.deepseek.com/v1（留空则复用清洗模型）";
        _replyEndpointBox.Leave += (_, _) => OnConfigChanged();
        _replyApiKeyBox.Leave += (_, _) => OnConfigChanged();
        _replyModelCombo.TextChanged += (_, _) => OnConfigChanged();
        _replyEnableToolsCheck.CheckedChanged += (_, _) => OnConfigChanged();
        _useCloudVisionOcrCheck.CheckedChanged += (_, _) => OnVisionOcrToggled(localChanged: false);
        _fetchReplyModelsButton.Click += async (_, _) => await FetchReplyModelsAsync();
        _testReplyButton.Click += async (_, _) => await RunTestReplyAsync();

        var modelRow = new FlowLayoutPanel
        {
            AutoSize = true,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = Padding.Empty,
        };
        modelRow.Controls.Add(_replyModelCombo);
        modelRow.Controls.Add(_fetchReplyModelsButton);

        return
        [
            new SettingRow("云端接口地址", "OpenAI 兼容地址；留空时自动回退使用上方本地清洗模型", _replyEndpointBox),
            new SettingRow("云端 API Key", "仅保存在本机配置，不会写入诊断日志", _replyApiKeyBox),
            new SettingRow("回复模型名称", "点「拉取模型」自动查询 /v1/models 或手动填写", modelRow),
            new SettingRow(
                "启用对局工具调用",
                "允许回复模型按需查询实时战况、敌方闪现冷却、近期信号与阵容",
                _replyEnableToolsCheck
            ),
            new SettingRow(
                "云端视觉模型直接识图",
                "开启后点「提取」直接把聊天截图发给云端视觉模型识别（需所选模型支持图片输入）",
                _useCloudVisionOcrCheck
            ),
            new SettingRow("连接测试", null, _testReplyButton),
            _replyStatus,
        ];
    }

    private void OnVisionOcrToggled(bool localChanged)
    {
        if (_loading)
        {
            return;
        }

        _loading = true;
        try
        {
            if (localChanged && _useLocalVisionOcrCheck.Checked)
            {
                _useCloudVisionOcrCheck.Checked = false;
            }
            else if (!localChanged && _useCloudVisionOcrCheck.Checked)
            {
                _useLocalVisionOcrCheck.Checked = false;
            }
        }
        finally
        {
            _loading = false;
        }

        OnConfigChanged();
    }

    private void OnConfigChanged()
    {
        if (_loading)
        {
            return;
        }

        LeagueConfig? config = _getConfig();
        if (config == null)
        {
            return;
        }

        config.ChatAiBackend = GetSelectedBackendKey();
        config.ChatAiDevice = GetSelectedDeviceKey();
        config.ChatAiModel = GetSelectedModelFileName();
        config.ChatAiEndpoint = _endpointBox.Text.Trim();
        config.ChatAiApiKey = _apiKeyBox.Text.Trim();
        config.ChatAiAutoClean = _autoCleanCheck.Checked;
        config.ChatAiUseLocalVisionOcr = _useLocalVisionOcrCheck.Checked;

        config.ChatReplyEndpoint = _replyEndpointBox.Text.Trim();
        config.ChatReplyApiKey = _replyApiKeyBox.Text.Trim();
        config.ChatReplyModel = _replyModelCombo.Text.Trim();
        config.ChatReplyEnableTools = _replyEnableToolsCheck.Checked;
        config.ChatAiUseCloudVisionOcr = _useCloudVisionOcrCheck.Checked;
        _saveConfig();
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        bool isLocal = string.Equals(GetSelectedBackendKey(), "llama-server", StringComparison.Ordinal);
        bool isExternal = string.Equals(GetSelectedBackendKey(), "openai", StringComparison.Ordinal);
        LocalLlmRuntimeKind runtimeKind = GetSelectedRuntimeKind();

        _deviceCombo.Enabled = isLocal || isExternal;
        _endpointBox.Enabled = isExternal;
        _apiKeyBox.Enabled = isExternal;
        _downloadRuntimeButton.Text =
            runtimeKind == LocalLlmRuntimeKind.Cuda
                ? "下载 llama-server (CUDA ~750MB)"
                : "下载 llama-server (Vulkan ~31MB)";
        _downloadRuntimeButton.Enabled = isLocal && _activeCts == null;
        _downloadModelButton.Enabled = isLocal && _activeCts == null && FindMatchingPreset() != null;
        _testButton.Enabled = (isLocal || isExternal) && _activeCts == null;
        _fetchReplyModelsButton.Enabled = _activeCts == null && !string.IsNullOrWhiteSpace(_replyEndpointBox.Text);
        _testReplyButton.Enabled =
            _activeCts == null && (!string.IsNullOrWhiteSpace(_replyEndpointBox.Text) || isLocal || isExternal);

        string runtimeLabel = runtimeKind == LocalLlmRuntimeKind.Cuda ? "CUDA" : "Vulkan";
        string runtimeState = _llm.IsRuntimeInstalledFor(runtimeKind)
            ? $"llama-server ({runtimeLabel}) 已就绪"
            : $"未下载 llama-server ({runtimeLabel})";
        string modelFile = GetSelectedModelFileName();
        bool hasModel = !string.IsNullOrEmpty(_llm.ResolveModelPath(modelFile));
        bool hasMmproj = !string.IsNullOrEmpty(_llm.ResolveMmprojPath(modelFile));
        string modelState = !isLocal
            ? "外部模型"
            : (!hasModel ? "模型未下载" : (hasMmproj ? "模型已就绪（含视觉）" : "模型已就绪"));
        _useLocalVisionOcrCheck.Enabled = isLocal;
        _runtimeStatus.Text = $"{runtimeState} · {modelState}";
    }

    private async Task DownloadRuntimeAsync()
    {
        LocalLlmRuntimeKind kind = GetSelectedRuntimeKind();
        await RunBusyAsync(async token =>
        {
            var progress = new Progress<LocalLlmDownloadProgress>(p => _actionStatus.Text = p.Status);
            await _llm.DownloadRuntimeAsync(kind, progress, token);
            _actionStatus.Text = $"llama-server ({kind}) 下载并解压完成。";
        });
    }

    private async Task DownloadSelectedModelAsync()
    {
        LocalLlmModelPreset? preset = FindMatchingPreset();
        if (preset == null)
        {
            _actionStatus.Text = "当前选择不是内置预置模型，请直接将 .gguf 放入模型目录。";
            return;
        }

        await RunBusyAsync(async token =>
        {
            var progress = new Progress<LocalLlmDownloadProgress>(p => _actionStatus.Text = p.Status);
            await _llm.DownloadModelAsync(preset, progress, token);
            PopulateModelCombo(preset.FileName);
            _actionStatus.Text = $"模型 {preset.FileName} 下载完成。";
        });
    }

    private async Task RunTestCleanAsync()
    {
        string backend = GetSelectedBackendKey();
        if (string.Equals(backend, "off", StringComparison.Ordinal))
        {
            _actionStatus.Text = "AI 模式已关闭。";
            return;
        }

        await RunBusyAsync(async token =>
        {
            string device = GetSelectedDeviceKey();
            bool useGpu = !string.Equals(device, "cpu", StringComparison.Ordinal);
            string model = GetSelectedModelFileName();
            string endpoint;
            string apiKey = string.Empty;
            if (string.Equals(backend, "llama-server", StringComparison.Ordinal))
            {
                _actionStatus.Text = $"正在启动 llama-server ({device})…";
                endpoint = await _llm.EnsureServerRunningAsync(model, device, token);
            }
            else
            {
                endpoint = _endpointBox.Text.Trim();
                apiKey = _apiKeyBox.Text.Trim();
            }

            _actionStatus.Text = "正在测试 JSON 清洗…";
            var sw = Stopwatch.StartNew();
            IReadOnlyList<ChatHistoryEntry>? cleaned = await _aiService.CleanChatLinesAsync(
                [
                    "[队伍1混学家(暗夜猎手):德坞西业",
                    "混学家(暗夜猎手):不灭狂雷一存活",
                    "目前暂不可发送信号，请稍后再试。",
                ],
                new ChatAiRequestOptions(endpoint, model, apiKey, useGpu),
                token
            );
            sw.Stop();

            _actionStatus.Text =
                cleaned != null && cleaned.Count > 0
                    ? $"测试成功（{sw.ElapsedMilliseconds}ms，解析 {cleaned.Count} 条）：{cleaned[0].FormatPlainText()}"
                    : "接口有响应但未返回有效 JSON，请检查模型或接口配置。";
        });
    }

    private async Task FetchReplyModelsAsync()
    {
        string endpoint = _replyEndpointBox.Text.Trim();
        if (string.IsNullOrEmpty(endpoint))
        {
            _replyStatus.Text = "请先填写云端接口地址。";
            return;
        }

        await RunBusyAsync(async token =>
        {
            _replyStatus.Text = "正在拉取模型列表…";
            IReadOnlyList<string> models = await _aiService.FetchModelsAsync(
                endpoint,
                _replyApiKeyBox.Text.Trim(),
                token
            );
            if (models.Count == 0)
            {
                _replyStatus.Text = "接口已响应，但未返回可用模型列表（可手动填写模型名）。";
                return;
            }

            bool prevLoading = _loading;
            _loading = true;
            try
            {
                string current = _replyModelCombo.Text.Trim();
                _replyModelCombo.Items.Clear();
                foreach (string id in models)
                {
                    _replyModelCombo.Items.Add(id);
                }

                _replyModelCombo.Text = string.IsNullOrEmpty(current) ? models[0] : current;
            }
            finally
            {
                _loading = prevLoading;
            }

            OnConfigChanged();
            _replyStatus.Text = $"已拉取 {models.Count} 个模型，可在下拉框选择。";
        });
    }

    private async Task RunTestReplyAsync()
    {
        await RunBusyAsync(async token =>
        {
            string replyEndpoint = _replyEndpointBox.Text.Trim();
            ChatAiRequestOptions options;
            if (!string.IsNullOrEmpty(replyEndpoint))
            {
                options = new ChatAiRequestOptions(
                    replyEndpoint,
                    _replyModelCombo.Text.Trim(),
                    _replyApiKeyBox.Text.Trim(),
                    UseGpu: true
                );
            }
            else
            {
                string device = GetSelectedDeviceKey();
                string model = GetSelectedModelFileName();
                string endpoint = string.Equals(GetSelectedBackendKey(), "llama-server", StringComparison.Ordinal)
                    ? await _llm.EnsureServerRunningAsync(model, device, token)
                    : _endpointBox.Text.Trim();
                options = new ChatAiRequestOptions(
                    endpoint,
                    model,
                    _apiKeyBox.Text.Trim(),
                    !string.Equals(device, "cpu", StringComparison.Ordinal)
                );
            }

            _replyStatus.Text = "正在测试回复生成与工具调用…";
            var sw = Stopwatch.StartNew();
            IReadOnlyList<string> replies = await _aiService.SuggestRepliesAsync(
                [new ChatHistoryEntry(ChatMessageKind.Team, "队友A", "盲僧", "对面下路有闪吗，能来抓不？", false)],
                options,
                token,
                new ChatAiMatchContext("暗夜猎手", "12:30", ["暗夜猎手", "盲僧"], ["不灭狂雷", "探险家"]),
                new SampleReplyToolProvider(),
                _replyEnableToolsCheck.Checked
            );
            sw.Stop();
            _replyStatus.Text =
                replies.Count > 0
                    ? $"测试成功（{sw.ElapsedMilliseconds}ms）：{string.Join(" | ", replies)}"
                    : "接口有响应但未返回有效回复数组，请检查模型名与 API Key。";
        });
    }

    private sealed class SampleReplyToolProvider : IChatReplyToolProvider
    {
        public string ExecuteTool(string toolName, string argumentsJson) =>
            toolName switch
            {
                "get_enemy_status" =>
                    "[{\"champion\":\"探险家\",\"level\":9,\"isDead\":false,\"spells\":[{\"name\":\"闪现\",\"remainingSeconds\":115}]}]",
                "get_scoreboard" =>
                    "{\"allyTotalKills\":8,\"enemyTotalKills\":6,\"players\":[{\"side\":\"ally\",\"self\":true,\"champion\":\"暗夜猎手\",\"level\":9,\"kda\":\"2/1/3\",\"kp\":\"63%\"}]}",
                "get_match_intel" =>
                    "{\"defenseSummary\":\"物 60% / 法 40% · 建议优先护甲\",\"players\":[{\"side\":\"enemy\",\"champion\":\"探险家\",\"tier\":\"T1\",\"mastery\":\"7级·12.4万\",\"party\":\"2排\"}]}",
                "get_match_overview" => "{\"gameTime\":\"12:30\",\"selfChampion\":\"暗夜猎手\",\"score\":\"2/1/3\"}",
                _ => "{}",
            };
    }

    private async Task RunBusyAsync(Func<CancellationToken, Task> work)
    {
        if (_activeCts != null)
        {
            return;
        }

        _activeCts = new CancellationTokenSource();
        _cancelButton.Visible = true;
        RefreshStatus();
        try
        {
            await work(_activeCts.Token);
        }
        catch (OperationCanceledException)
        {
            _actionStatus.Text = "已取消操作。";
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Data, "本地 AI 设置操作失败", ex);
            _actionStatus.Text = $"失败：{ex.Message}";
        }
        finally
        {
            _activeCts.Dispose();
            _activeCts = null;
            _cancelButton.Visible = false;
            RefreshStatus();
        }
    }

    private void OpenLocalLlmFolder()
    {
        try
        {
            Directory.CreateDirectory(_llm.ModelsDirectory);
            Process.Start(new ProcessStartInfo { FileName = _llm.RootDirectory, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Data, "打开 LocalLlm 目录失败", ex);
        }
    }

    private void PopulateModelCombo(string currentModel)
    {
        bool prevLoading = _loading;
        _loading = true;
        try
        {
            _modelCombo.Items.Clear();
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (LocalLlmModelPreset preset in LocalLlmManager.ModelPresets)
            {
                _modelCombo.Items.Add(preset.DisplayName);
                added.Add(preset.FileName);
            }

            foreach (string installed in _llm.ListInstalledModels())
            {
                if (added.Add(installed))
                {
                    _modelCombo.Items.Add(installed);
                }
            }

            LocalLlmModelPreset? matched = LocalLlmManager.ModelPresets.FirstOrDefault(p =>
                string.Equals(p.FileName, currentModel, StringComparison.OrdinalIgnoreCase)
            );
            _modelCombo.Text = matched != null ? matched.DisplayName : currentModel;
        }
        finally
        {
            _loading = prevLoading;
        }
    }

    private LocalLlmModelPreset? FindMatchingPreset()
    {
        string text = _modelCombo.Text.Trim();
        return LocalLlmManager.ModelPresets.FirstOrDefault(p =>
            string.Equals(p.DisplayName, text, StringComparison.OrdinalIgnoreCase)
            || string.Equals(p.FileName, text, StringComparison.OrdinalIgnoreCase)
        );
    }

    private string GetSelectedModelFileName()
    {
        LocalLlmModelPreset? preset = FindMatchingPreset();
        return preset != null ? preset.FileName : _modelCombo.Text.Trim();
    }

    private string GetSelectedBackendKey() =>
        _backendCombo.SelectedIndex switch
        {
            1 => "openai",
            2 => "off",
            _ => "llama-server",
        };

    private void SelectBackend(string backend)
    {
        _backendCombo.SelectedIndex = backend switch
        {
            "openai" => 1,
            "off" => 2,
            _ => 0,
        };
    }

    private string GetSelectedDeviceKey() =>
        _deviceCombo.SelectedIndex switch
        {
            0 => "cuda",
            2 => "cpu",
            _ => "gpu",
        };

    private LocalLlmRuntimeKind GetSelectedRuntimeKind() =>
        _deviceCombo.SelectedIndex == 0 ? LocalLlmRuntimeKind.Cuda : LocalLlmRuntimeKind.Vulkan;

    private void SelectDevice(string device)
    {
        _deviceCombo.SelectedIndex = device switch
        {
            "cuda" => 0,
            "cpu" => 2,
            _ => 1,
        };
    }
}
