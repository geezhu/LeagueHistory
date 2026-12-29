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
    }

    public Control[] Content { get; }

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
            new SettingRow("运行环境与操作", null, runtimeActions),
            _actionStatus,
        ];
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

        string runtimeLabel = runtimeKind == LocalLlmRuntimeKind.Cuda ? "CUDA" : "Vulkan";
        string runtimeState = _llm.IsRuntimeInstalledFor(runtimeKind)
            ? $"llama-server ({runtimeLabel}) 已就绪"
            : $"未下载 llama-server ({runtimeLabel})";
        string modelFile = GetSelectedModelFileName();
        string modelState = !isLocal
            ? "外部模型"
            : (!string.IsNullOrEmpty(_llm.ResolveModelPath(modelFile)) ? "模型已就绪" : "模型未下载");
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
