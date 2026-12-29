using System.Diagnostics;
using System.IO.Compression;
using System.Net.Http;

namespace League.Services;

public sealed record LocalLlmModelPreset(
    string DisplayName,
    string FileName,
    string SizeLabel,
    string PrimaryUrl,
    string FallbackUrl,
    string? MmprojFileName = null,
    string? MmprojPrimaryUrl = null,
    string? MmprojFallbackUrl = null
);

public sealed record LocalLlmDownloadProgress(long DownloadedBytes, long TotalBytes, string Status);

public enum LocalLlmRuntimeKind
{
    Vulkan,
    Cuda,
}

/// <summary>
/// Manages local llama-server (Vulkan/CUDA/CPU) runtime and GGUF model downloads plus on-demand server lifecycle.
/// </summary>
public sealed class LocalLlmManager : IDisposable
{
    public const int DefaultPort = 11435;
    public const string DefaultLocalEndpoint = "http://127.0.0.1:11435/v1";

    private const string VulkanArchiveUrl =
        "https://github.com/ggml-org/llama.cpp/releases/download/b13797/llama-b13797-bin-win-vulkan-x64.zip";

    private const string CudaArchiveUrl =
        "https://github.com/ggml-org/llama.cpp/releases/download/b13797/llama-b13797-bin-win-cuda-12.4-x64.zip";

    private const string CudaRuntimeArchiveUrl =
        "https://github.com/ggml-org/llama.cpp/releases/download/b13797/cudart-llama-bin-win-cuda-12.4-x64.zip";

    public static readonly IReadOnlyList<LocalLlmModelPreset> ModelPresets =
    [
        new(
            "Qwen3.5-4B (识图+清洗一体 ~3.25GB)",
            "Qwen3.5-4B-Q4_K_M.gguf",
            "3.25 GB",
            "https://modelscope.cn/models/unsloth/Qwen3.5-4B-GGUF/resolve/master/Qwen3.5-4B-Q4_K_M.gguf",
            "https://huggingface.co/unsloth/Qwen3.5-4B-GGUF/resolve/main/Qwen3.5-4B-Q4_K_M.gguf",
            "mmproj-Qwen3.5-4B-F16.gguf",
            "https://modelscope.cn/models/unsloth/Qwen3.5-4B-GGUF/resolve/master/mmproj-F16.gguf",
            "https://huggingface.co/unsloth/Qwen3.5-4B-GGUF/resolve/main/mmproj-F16.gguf"
        ),
    ];

    public static LocalLlmManager Shared { get; } = new();

    private readonly SemaphoreSlim _serverGate = new(1, 1);
    private readonly HttpClient _http;
    private Process? _serverProcess;
    private string _runningExePath = string.Empty;
    private string _runningModelPath = string.Empty;
    private string _runningMmprojPath = string.Empty;
    private bool _runningUseGpu;
    private bool _disposed;

    public LocalLlmManager(string? rootDirectory = null, HttpClient? httpClient = null)
    {
        RootDirectory = rootDirectory ?? Path.Combine(AppDataPaths.LocalData, "LeagueHistory", "LocalLlm");
        RuntimeDirectory = Path.Combine(RootDirectory, "runtime");
        CudaRuntimeDirectory = Path.Combine(RootDirectory, "runtime-cuda");
        ModelsDirectory = Path.Combine(RootDirectory, "models");
        _http = httpClient ?? new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
    }

    public string RootDirectory { get; }
    public string RuntimeDirectory { get; }
    public string CudaRuntimeDirectory { get; }
    public string ModelsDirectory { get; }

    public string RuntimeExePath => ResolveRuntimeExePath(LocalLlmRuntimeKind.Vulkan);

    public bool IsRuntimeInstalled =>
        IsRuntimeInstalledFor(LocalLlmRuntimeKind.Vulkan) || IsRuntimeInstalledFor(LocalLlmRuntimeKind.Cuda);

    public bool IsRuntimeInstalledFor(LocalLlmRuntimeKind kind) => !string.IsNullOrEmpty(ResolveRuntimeExePath(kind));

    public bool IsServerRunning => _serverProcess != null && !_serverProcess.HasExited;

    public string ResolveModelPath(string modelFileName)
    {
        if (string.IsNullOrWhiteSpace(modelFileName))
        {
            return string.Empty;
        }

        if (Path.IsPathRooted(modelFileName) && File.Exists(modelFileName))
        {
            return modelFileName;
        }

        string userPath = Path.Combine(ModelsDirectory, modelFileName);
        if (File.Exists(userPath))
        {
            return userPath;
        }

        string appPath = Path.Combine(AppContext.BaseDirectory, "LocalLlm", "models", modelFileName);
        return File.Exists(appPath) ? appPath : string.Empty;
    }

    public string ResolveMmprojPath(string modelFileName)
    {
        if (string.IsNullOrWhiteSpace(modelFileName))
        {
            return string.Empty;
        }

        string fileName = Path.GetFileName(modelFileName);
        LocalLlmModelPreset? preset = ModelPresets.FirstOrDefault(p =>
            string.Equals(p.FileName, fileName, StringComparison.OrdinalIgnoreCase)
        );
        if (preset == null || string.IsNullOrWhiteSpace(preset.MmprojFileName))
        {
            return string.Empty;
        }

        return ResolveModelPath(preset.MmprojFileName);
    }

    public IReadOnlyList<string> ListInstalledModels()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectGgufNames(ModelsDirectory, names);
        CollectGgufNames(Path.Combine(AppContext.BaseDirectory, "LocalLlm", "models"), names);
        return names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public Task DownloadRuntimeAsync(IProgress<LocalLlmDownloadProgress>? progress, CancellationToken token) =>
        DownloadRuntimeAsync(LocalLlmRuntimeKind.Vulkan, progress, token);

    public async Task DownloadRuntimeAsync(
        LocalLlmRuntimeKind kind,
        IProgress<LocalLlmDownloadProgress>? progress,
        CancellationToken token
    )
    {
        string targetDir = kind == LocalLlmRuntimeKind.Cuda ? CudaRuntimeDirectory : RuntimeDirectory;
        Directory.CreateDirectory(targetDir);
        string archivePath = Path.Combine(RootDirectory, $"llama-server-{kind}.zip.tmp");
        string cudartPath = Path.Combine(RootDirectory, "llama-cudart.zip.tmp");
        try
        {
            string mainUrl = kind == LocalLlmRuntimeKind.Cuda ? CudaArchiveUrl : VulkanArchiveUrl;
            string label =
                kind == LocalLlmRuntimeKind.Cuda ? "下载 llama-server (CUDA 12.4)" : "下载 llama-server (Vulkan)";
            await DownloadFileAsync(mainUrl, archivePath, label, progress, token);

            if (kind == LocalLlmRuntimeKind.Cuda)
            {
                await DownloadFileAsync(CudaRuntimeArchiveUrl, cudartPath, "下载 CUDA 12.4 运行库", progress, token);
            }

            progress?.Report(new LocalLlmDownloadProgress(0, 0, $"正在解压 llama-server ({kind})…"));
            StopServer();
            ExtractArchiveInto(archivePath, targetDir, requireServerExe: true);
            if (kind == LocalLlmRuntimeKind.Cuda)
            {
                ExtractArchiveInto(cudartPath, targetDir, requireServerExe: false);
            }

            AppLog.Shared.Info(LogCategory.Data, $"已安装本地 llama-server ({kind})");
            progress?.Report(new LocalLlmDownloadProgress(1, 1, $"llama-server ({kind}) 已就绪"));
        }
        finally
        {
            TryDeleteFile(archivePath);
            TryDeleteFile(cudartPath);
        }
    }

    public async Task DownloadModelAsync(
        LocalLlmModelPreset preset,
        IProgress<LocalLlmDownloadProgress>? progress,
        CancellationToken token
    )
    {
        Directory.CreateDirectory(ModelsDirectory);
        string targetPath = Path.Combine(ModelsDirectory, preset.FileName);
        string tmpPath = targetPath + ".tmp";
        try
        {
            try
            {
                await DownloadFileAsync(preset.PrimaryUrl, tmpPath, $"下载 {preset.FileName}", progress, token);
            }
            catch (Exception ex)
                when (ex is not OperationCanceledException && !string.IsNullOrEmpty(preset.FallbackUrl))
            {
                AppLog.Shared.Warn(LogCategory.Data, $"主镜像下载 {preset.FileName} 失败，尝试备用源", ex);
                await DownloadFileAsync(preset.FallbackUrl, tmpPath, $"备用源下载 {preset.FileName}", progress, token);
            }

            File.Move(tmpPath, targetPath, overwrite: true);
            AppLog.Shared.Info(LogCategory.Data, $"已下载本地小模型 {preset.FileName}");

            if (
                !string.IsNullOrWhiteSpace(preset.MmprojFileName) && !string.IsNullOrWhiteSpace(preset.MmprojPrimaryUrl)
            )
            {
                string mmprojPath = Path.Combine(ModelsDirectory, preset.MmprojFileName);
                string mmprojTmp = mmprojPath + ".tmp";
                try
                {
                    try
                    {
                        await DownloadFileAsync(
                            preset.MmprojPrimaryUrl,
                            mmprojTmp,
                            $"下载视觉组件 {preset.MmprojFileName}",
                            progress,
                            token
                        );
                    }
                    catch (Exception ex)
                        when (ex is not OperationCanceledException && !string.IsNullOrEmpty(preset.MmprojFallbackUrl))
                    {
                        AppLog.Shared.Warn(
                            LogCategory.Data,
                            $"主镜像下载 {preset.MmprojFileName} 失败，尝试备用源",
                            ex
                        );
                        await DownloadFileAsync(
                            preset.MmprojFallbackUrl,
                            mmprojTmp,
                            $"备用源下载视觉组件 {preset.MmprojFileName}",
                            progress,
                            token
                        );
                    }

                    File.Move(mmprojTmp, mmprojPath, overwrite: true);
                    AppLog.Shared.Info(LogCategory.Data, $"已下载视觉组件 {preset.MmprojFileName}");
                }
                finally
                {
                    TryDeleteFile(mmprojTmp);
                }
            }

            progress?.Report(new LocalLlmDownloadProgress(1, 1, $"模型已就绪：{preset.FileName}"));
        }
        finally
        {
            TryDeleteFile(tmpPath);
        }
    }

    public Task<string> EnsureServerRunningAsync(string modelFileName, bool useGpu, CancellationToken token) =>
        EnsureServerRunningAsync(modelFileName, useGpu ? "gpu" : "cpu", token);

    public async Task<string> EnsureServerRunningAsync(string modelFileName, string deviceMode, CancellationToken token)
    {
        bool useGpu = !string.Equals(deviceMode, "cpu", StringComparison.OrdinalIgnoreCase);
        bool preferCuda = string.Equals(deviceMode, "cuda", StringComparison.OrdinalIgnoreCase);
        string exePath = ResolvePreferredRuntimeExePath(preferCuda);
        if (string.IsNullOrEmpty(exePath))
        {
            string needed = preferCuda ? "llama-server (CUDA)" : "llama-server";
            throw new InvalidOperationException($"尚未下载 {needed}，请先在「消息发送 → AI 聊天清洗与回复」中下载。");
        }

        string modelPath = ResolveModelPath(modelFileName);
        if (string.IsNullOrEmpty(modelPath))
        {
            throw new InvalidOperationException($"尚未下载模型 {modelFileName}，请先在设置中下载。");
        }

        string mmprojPath = ResolveMmprojPath(modelFileName);

        await _serverGate.WaitAsync(token);
        try
        {
            if (
                _serverProcess != null
                && !_serverProcess.HasExited
                && string.Equals(_runningExePath, exePath, StringComparison.OrdinalIgnoreCase)
                && string.Equals(_runningModelPath, modelPath, StringComparison.OrdinalIgnoreCase)
                && string.Equals(_runningMmprojPath, mmprojPath, StringComparison.OrdinalIgnoreCase)
                && _runningUseGpu == useGpu
                && await IsHealthyAsync(token)
            )
            {
                return DefaultLocalEndpoint;
            }

            StopServerUnlocked();
            int ngl = useGpu ? 99 : 0;
            string mmprojArg = !string.IsNullOrEmpty(mmprojPath) ? $" --mmproj \"{mmprojPath}\"" : string.Empty;
            var startInfo = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments =
                    $"-m \"{modelPath}\"{mmprojArg} --host 127.0.0.1 --port {DefaultPort} -ngl {ngl} --ctx-size 4096 --cache-reuse 256 --reasoning-budget 0",
                WorkingDirectory = Path.GetDirectoryName(exePath)!,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = false,
                RedirectStandardError = false,
            };

            _serverProcess = Process.Start(startInfo) ?? throw new InvalidOperationException("启动 llama-server 失败");
            _runningExePath = exePath;
            _runningModelPath = modelPath;
            _runningMmprojPath = mmprojPath;
            _runningUseGpu = useGpu;
            AppLog.Shared.Info(
                LogCategory.Data,
                $"已启动本地 llama-server (device={deviceMode}, vision={!string.IsNullOrEmpty(mmprojPath)}, port={DefaultPort})"
            );

            await WaitUntilHealthyAsync(token);
            return DefaultLocalEndpoint;
        }
        finally
        {
            _serverGate.Release();
        }
    }

    public void StopServer()
    {
        _serverGate.Wait();
        try
        {
            StopServerUnlocked();
        }
        finally
        {
            _serverGate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        StopServer();
        _serverGate.Dispose();
    }

    private string ResolvePreferredRuntimeExePath(bool preferCuda)
    {
        if (preferCuda)
        {
            return ResolveRuntimeExePath(LocalLlmRuntimeKind.Cuda);
        }

        string vulkan = ResolveRuntimeExePath(LocalLlmRuntimeKind.Vulkan);
        return !string.IsNullOrEmpty(vulkan) ? vulkan : ResolveRuntimeExePath(LocalLlmRuntimeKind.Cuda);
    }

    private string ResolveRuntimeExePath(LocalLlmRuntimeKind kind)
    {
        string folderName = kind == LocalLlmRuntimeKind.Cuda ? "runtime-cuda" : "runtime";
        string userDir = kind == LocalLlmRuntimeKind.Cuda ? CudaRuntimeDirectory : RuntimeDirectory;
        string userExe = Path.Combine(userDir, "llama-server.exe");
        if (File.Exists(userExe))
        {
            return userExe;
        }

        string appExe = Path.Combine(AppContext.BaseDirectory, "LocalLlm", folderName, "llama-server.exe");
        return File.Exists(appExe) ? appExe : string.Empty;
    }

    private void ExtractArchiveInto(string archivePath, string targetDir, bool requireServerExe)
    {
        string extractDir = Path.Combine(RootDirectory, $"extract-{Guid.NewGuid():N}.tmp");
        try
        {
            ZipFile.ExtractToDirectory(archivePath, extractDir, overwriteFiles: true);
            string? exeFound = Directory
                .EnumerateFiles(extractDir, "llama-server.exe", SearchOption.AllDirectories)
                .FirstOrDefault();
            if (requireServerExe && string.IsNullOrEmpty(exeFound))
            {
                throw new InvalidOperationException("压缩包中未找到 llama-server.exe");
            }

            string sourceDir = !string.IsNullOrEmpty(exeFound)
                ? Path.GetDirectoryName(exeFound)!
                : (
                    Directory
                        .EnumerateFiles(extractDir, "*.dll", SearchOption.AllDirectories)
                        .Select(Path.GetDirectoryName)
                        .FirstOrDefault()
                    ?? extractDir
                );
            CopyDirectoryFiles(sourceDir, targetDir);
        }
        finally
        {
            if (Directory.Exists(extractDir))
            {
                Directory.Delete(extractDir, recursive: true);
            }
        }
    }

    private async Task WaitUntilHealthyAsync(CancellationToken token)
    {
        var deadline = DateTime.UtcNow.AddSeconds(35);
        while (DateTime.UtcNow < deadline)
        {
            token.ThrowIfCancellationRequested();
            if (_serverProcess == null || _serverProcess.HasExited)
            {
                throw new InvalidOperationException("llama-server 启动后意外退出，可尝试切换为 CPU 模式重试。");
            }

            if (await IsHealthyAsync(token))
            {
                return;
            }

            await Task.Delay(350, token);
        }

        StopServerUnlocked();
        throw new TimeoutException("等待 llama-server 就绪超时。");
    }

    private async Task<bool> IsHealthyAsync(CancellationToken token)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            cts.CancelAfter(TimeSpan.FromSeconds(2));
            using HttpResponseMessage resp = await _http.GetAsync($"http://127.0.0.1:{DefaultPort}/health", cts.Token);
            return resp.IsSuccessStatusCode;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return false;
        }
        catch (HttpRequestException)
        {
            return false;
        }
    }

    private void StopServerUnlocked()
    {
        if (_serverProcess == null)
        {
            return;
        }

        try
        {
            if (!_serverProcess.HasExited)
            {
                _serverProcess.Kill(entireProcessTree: true);
                _serverProcess.WaitForExit(1500);
            }
        }
        catch (Exception ex)
        {
            AppLog.Shared.Warn(LogCategory.Data, "停止本地 llama-server 失败", ex);
        }
        finally
        {
            _serverProcess.Dispose();
            _serverProcess = null;
            _runningModelPath = string.Empty;
            _runningMmprojPath = string.Empty;
        }
    }

    private async Task DownloadFileAsync(
        string url,
        string destinationPath,
        string label,
        IProgress<LocalLlmDownloadProgress>? progress,
        CancellationToken token
    )
    {
        using HttpResponseMessage response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, token);
        response.EnsureSuccessStatusCode();
        long total = response.Content.Headers.ContentLength ?? 0;

        await using Stream input = await response.Content.ReadAsStreamAsync(token);
        await using var output = new FileStream(
            destinationPath,
            FileMode.Create,
            FileAccess.Write,
            FileShare.None,
            81920,
            true
        );
        byte[] buffer = new byte[81920];
        long downloaded = 0;
        var lastReport = Stopwatch.StartNew();

        while (true)
        {
            int read = await input.ReadAsync(buffer, token);
            if (read == 0)
            {
                break;
            }

            await output.WriteAsync(buffer.AsMemory(0, read), token);
            downloaded += read;
            if (lastReport.ElapsedMilliseconds >= 150)
            {
                string pct = total > 0 ? $" {(downloaded * 100.0 / total):F0}%" : string.Empty;
                progress?.Report(new LocalLlmDownloadProgress(downloaded, total, $"{label}{pct}"));
                lastReport.Restart();
            }
        }

        progress?.Report(new LocalLlmDownloadProgress(downloaded, Math.Max(total, downloaded), $"{label} 100%"));
    }

    private static void CollectGgufNames(string directory, HashSet<string> names)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (string file in Directory.EnumerateFiles(directory, "*.gguf", SearchOption.TopDirectoryOnly))
        {
            string name = Path.GetFileName(file);
            if (name.Contains("mmproj", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            names.Add(name);
        }
    }

    private static void CopyDirectoryFiles(string sourceDir, string destDir)
    {
        Directory.CreateDirectory(destDir);
        foreach (string file in Directory.EnumerateFiles(sourceDir))
        {
            string name = Path.GetFileName(file);
            File.Copy(file, Path.Combine(destDir, name), overwrite: true);
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
            // Ignore temp cleanup races.
        }
    }
}
