using League.Services;
using Newtonsoft.Json.Linq;

namespace League.Tests.Services;

public sealed class WidgetFilesTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "widget-files-" + Guid.NewGuid().ToString("N")
    );

    public WidgetFilesTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, true);

    [Fact]
    public async Task ReadAsync_ValidFile_ReturnsWhatParseBuilt()
    {
        await File.WriteAllTextAsync(Path.Combine(_directory, "a.json"), """{"value":7}""");
        var files = new WidgetFiles(() => _directory);

        string? result = await files.ReadAsync("a.json", 1024, json => "v" + (int)json["value"]!);

        Assert.Equal("v7", result);
    }

    [Fact]
    public async Task ReadAsync_MissingFile_ReturnsNull()
    {
        var files = new WidgetFiles(() => _directory);

        string? result = await files.ReadAsync("none.json", 1024, _ => "x");

        Assert.Null(result);
    }

    [Fact]
    public async Task ReadAsync_FileLargerThanTheLimit_ReturnsNull()
    {
        await File.WriteAllTextAsync(Path.Combine(_directory, "big.json"), """{"value":"0123456789"}""");
        var files = new WidgetFiles(() => _directory);

        string? result = await files.ReadAsync("big.json", 8, _ => "x");

        Assert.Null(result);
    }

    [Fact]
    public async Task ReadAsync_MalformedJson_ReturnsNull()
    {
        await File.WriteAllTextAsync(Path.Combine(_directory, "bad.json"), "{ not json");
        var files = new WidgetFiles(() => _directory);

        string? result = await files.ReadAsync("bad.json", 1024, _ => "x");

        Assert.Null(result);
    }

    [Fact]
    public async Task ReadAsync_ParseThrowsOnABadField_ReturnsNull()
    {
        await File.WriteAllTextAsync(Path.Combine(_directory, "a.json"), """{"value":"abc"}""");
        var files = new WidgetFiles(() => _directory);

        string? result = await files.ReadAsync("a.json", 1024, json => "v" + (int)json["value"]!);

        Assert.Null(result);
    }

    [Fact]
    public async Task ReadAsync_NoDirectoryYet_ReturnsNullWithoutParsing()
    {
        bool parsed = false;
        var files = new WidgetFiles(() => "");

        string? result = await files.ReadAsync(
            "a.json",
            1024,
            _ =>
            {
                parsed = true;
                return "x";
            }
        );

        Assert.Null(result);
        Assert.False(parsed);
    }

    [Fact]
    public async Task WriteAsync_ExistingFile_IsReplacedWholeAndNoTemporaryRemains()
    {
        await File.WriteAllTextAsync(
            Path.Combine(_directory, "out.json"),
            """{"old":"a much longer previous content"}"""
        );
        var files = new WidgetFiles(() => _directory);

        await files.WriteAsync("out.json", "out.tmp", new JObject { ["n"] = 1 });

        Assert.Equal("""{"n":1}""", await File.ReadAllTextAsync(Path.Combine(_directory, "out.json")));
        Assert.False(File.Exists(Path.Combine(_directory, "out.tmp")));
    }

    [Fact]
    public async Task WriteAsync_DirectoryMissing_CreatesIt()
    {
        string nested = Path.Combine(_directory, "nested");
        var files = new WidgetFiles(() => nested);

        await files.WriteAsync("out.json", "out.tmp", new JObject { ["n"] = 2 });

        Assert.True(File.Exists(Path.Combine(nested, "out.json")));
    }
}
