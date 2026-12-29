using League.Services;

namespace League.Tests.Services;

public sealed class PaddleOcrTextRecognizerTests : IDisposable
{
    private readonly string _tempDir;

    public PaddleOcrTextRecognizerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"league-paddle-ocr-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void TryCreate_MissingModelFiles_ReturnsNull()
    {
        string det = Path.Combine(_tempDir, "det.onnx");
        string rec = Path.Combine(_tempDir, "rec.onnx");
        string dict = Path.Combine(_tempDir, "dict.txt");

        using PaddleOcrTextRecognizer? recognizer = PaddleOcrTextRecognizer.TryCreate(det, rec, dict);

        Assert.Null(recognizer);
    }

    [Fact]
    public void TryCreate_CorruptModelFiles_ReturnsNullWithoutThrowing()
    {
        string det = Path.Combine(_tempDir, "det.onnx");
        string rec = Path.Combine(_tempDir, "rec.onnx");
        string dict = Path.Combine(_tempDir, "dict.txt");
        File.WriteAllText(det, "not-an-onnx-model");
        File.WriteAllText(rec, "not-an-onnx-model");
        File.WriteAllText(dict, "a\nb\n");

        using PaddleOcrTextRecognizer? recognizer = PaddleOcrTextRecognizer.TryCreate(det, rec, dict);

        Assert.Null(recognizer);
    }

    [Theory]
    [InlineData("[队伍]混学家(暗夜猎手):你在干什么？", 0.91f, true)]
    [InlineData("666", 0.85f, true)]
    [InlineData("EA", 0.55f, false)]
    [InlineData("EENXLCA", 0.70f, false)]
    [InlineData("@@##$$", 0.90f, false)]
    [InlineData("低置信度噪点", 0.30f, false)]
    public void IsPlausibleChatText_FiltersLowConfidenceAndBackgroundNoise(string text, float confidence, bool expected)
    {
        Assert.Equal(expected, PaddleOcrTextRecognizer.IsPlausibleChatText(text, confidence));
    }
}
