using League.Services;

namespace League.Tests.Services;

public sealed class LocalLlmManagerTests : IDisposable
{
    private readonly string _rootDir;
    private readonly LocalLlmManager _manager;

    public LocalLlmManagerTests()
    {
        _rootDir = Path.Combine(Path.GetTempPath(), $"LocalLlmManagerTests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(_rootDir, "models"));
        _manager = new LocalLlmManager(_rootDir);
    }

    public void Dispose()
    {
        _manager.Dispose();
        if (Directory.Exists(_rootDir))
        {
            Directory.Delete(_rootDir, recursive: true);
        }
    }

    [Fact]
    public void ResolveMmprojPath_Qwen35_4BWithProjectorPresent_ReturnsProjectorPath()
    {
        string mmprojPath = Path.Combine(_manager.ModelsDirectory, "mmproj-Qwen3.5-4B-F16.gguf");
        File.WriteAllBytes(mmprojPath, [1, 2, 3]);

        string resolved = _manager.ResolveMmprojPath("Qwen3.5-4B-Q4_K_M.gguf");

        Assert.Equal(mmprojPath, resolved);
    }

    [Fact]
    public void ModelPresets_ContainsOnlyQwen35_4B()
    {
        LocalLlmModelPreset preset = Assert.Single(LocalLlmManager.ModelPresets);

        Assert.Equal("Qwen3.5-4B-Q4_K_M.gguf", preset.FileName);
        Assert.Equal("mmproj-Qwen3.5-4B-F16.gguf", preset.MmprojFileName);
    }

    [Fact]
    public void ResolveMmprojPath_ModelWithoutPresetProjector_ReturnsEmpty()
    {
        string resolved = _manager.ResolveMmprojPath("custom-model.gguf");

        Assert.Equal(string.Empty, resolved);
    }

    [Fact]
    public void ListInstalledModels_IgnoresMmprojFiles()
    {
        File.WriteAllBytes(Path.Combine(_manager.ModelsDirectory, "Qwen3.5-4B-Q4_K_M.gguf"), [1]);
        File.WriteAllBytes(Path.Combine(_manager.ModelsDirectory, "mmproj-Qwen3.5-4B-F16.gguf"), [1]);

        IReadOnlyList<string> installed = _manager.ListInstalledModels();

        Assert.Single(installed);
        Assert.Equal("Qwen3.5-4B-Q4_K_M.gguf", installed[0]);
    }
}
