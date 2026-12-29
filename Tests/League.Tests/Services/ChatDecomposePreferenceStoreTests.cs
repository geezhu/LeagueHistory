using League.Services;
using League.Tests.Support;

namespace League.Tests.Services;

public class ChatDecomposePreferenceStoreTests : IDisposable
{
    private readonly TempFolder _folder = new("chaizi-prefs");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Remember_PersistsCharacterAndPreferredOptionAcrossReload()
    {
        string path = _folder.File("chaizi-user.txt");
        ChatDecomposePreferenceStore writer = new(path);

        writer.Remember('操', "扌喿");
        writer.Remember('打', "扌丁");
        ChatDecomposePreferenceStore reader = new(path);

        Assert.Equal(2, reader.Count);
        Assert.True(reader.TryGetPreferred('操', out string? cao));
        Assert.Equal("扌喿", cao);
        Assert.True(reader.TryGetPreferred('打', out string? da));
        Assert.Equal("扌丁", da);
    }

    [Fact]
    public void Forget_RemovesCharacterAndPersistsRemoval()
    {
        string path = _folder.File("chaizi-user.txt");
        ChatDecomposePreferenceStore store = new(path);
        store.Remember('操', "扌喿");
        store.Remember('打', "扌丁");

        bool removed = store.Forget('操');
        ChatDecomposePreferenceStore reloaded = new(path);

        Assert.True(removed);
        Assert.False(reloaded.Contains('操'));
        Assert.True(reloaded.Contains('打'));
    }

    [Fact]
    public void Forget_UnknownCharacter_ReturnsFalse()
    {
        ChatDecomposePreferenceStore store = new(_folder.File("chaizi-user.txt"));

        Assert.False(store.Forget('操'));
    }
}
