using League.Services;
using League.Tests.Support;

namespace League.Tests.Services;

public class ChatTextDecomposerTests : IDisposable
{
    private readonly TempFolder _folder = new("chaizi-decomposer");

    public void Dispose() => _folder.Dispose();

    [Fact]
    public void Shared_LoadsEmbeddedSafeDictionaryWithExpectedCoverage()
    {
        ChatTextDecomposer decomposer = ChatTextDecomposer.Shared;

        Assert.True(decomposer.EntryCount >= 6000);
        Assert.True(decomposer.SimilarEntryCount >= 3000);
        Assert.NotEqual("打", decomposer.Transform("打", ChatDecomposeMode.All, random: new Random(1)));
        Assert.NotEqual("操", decomposer.Transform("操", ChatDecomposeMode.All, random: new Random(1)));
        Assert.NotEqual("推", decomposer.Transform("推", ChatDecomposeMode.All, random: new Random(1)));
        Assert.NotEqual("不", decomposer.Transform("不", ChatDecomposeMode.All, random: new Random(1)));
    }

    [Fact]
    public void ApplyReplacement_SimilarCharacter_PersistsAndRestoresInRememberedMode()
    {
        ChatDecomposePreferenceStore store = new(_folder.File("chaizi-user.txt"));
        ChatTextDecomposer decomposer = new(
            new Dictionary<char, string[]> { ['打'] = ["扌丁"] },
            new Dictionary<char, string[]> { ['打'] = ["订", "盯"], ['马'] = ["乌", "鸟"] }
        );
        ChatDecomposeToken token = Assert.Single(decomposer.BuildTokens("打", ChatDecomposeMode.Remembered, store));

        ChatDecomposeToken replaced = ChatTextDecomposer.ApplyReplacement(token, "订");
        store.Remember(replaced.Original, replaced.Display);
        string actual = decomposer.Transform("打马", ChatDecomposeMode.Remembered, store, new Random(1));

        Assert.Equal("订", replaced.Display);
        Assert.True(replaced.IsDecomposed);
        Assert.Equal("订马", actual);
    }

    [Fact]
    public void CycleToken_SimilarOnlyCharacter_CyclesSimilarOptionsThenResets()
    {
        ChatTextDecomposer decomposer = new(
            new Dictionary<char, string[]>(),
            new Dictionary<char, string[]> { ['马'] = ["乌", "鸟"] }
        );
        ChatDecomposeToken initial = Assert.Single(decomposer.BuildTokens("马", ChatDecomposeMode.Remembered));

        ChatDecomposeToken first = ChatTextDecomposer.CycleToken(initial);
        ChatDecomposeToken second = ChatTextDecomposer.CycleToken(first);
        ChatDecomposeToken third = ChatTextDecomposer.CycleToken(second);

        Assert.True(initial.HasAnyReplacement);
        Assert.Equal("乌", first.Display);
        Assert.Equal("鸟", second.Display);
        Assert.Equal("马", third.Display);
        Assert.False(third.IsDecomposed);
    }

    [Fact]
    public void CycleToken_AfterSelectingSimilar_DecomposesSimilarThenResetsToOriginal()
    {
        ChatTextDecomposer decomposer = new(
            new Dictionary<char, string[]> { ['打'] = ["扌丁"], ['订'] = ["言丁", "讠丁"] },
            new Dictionary<char, string[]> { ['打'] = ["订", "盯"] }
        );
        ChatDecomposeToken original = Assert.Single(decomposer.BuildTokens("打", ChatDecomposeMode.Remembered));

        ChatDecomposeToken similar = decomposer.ApplySimilar(original, "订");
        ChatDecomposeToken split1 = ChatTextDecomposer.CycleToken(similar);
        ChatDecomposeToken split2 = ChatTextDecomposer.CycleToken(split1);
        ChatDecomposeToken reset = ChatTextDecomposer.CycleToken(split2);

        Assert.Equal("订", similar.Display);
        Assert.Equal('订', similar.BaseSimilar);
        Assert.Equal("言丁", split1.Display);
        Assert.Equal("讠丁", split2.Display);
        Assert.Equal("打", reset.Display);
        Assert.False(reset.IsDecomposed);
        Assert.Null(reset.BaseSimilar);
    }

    [Fact]
    public void Transform_OffMode_ReturnsOriginalText()
    {
        ChatTextDecomposer decomposer = new(new Dictionary<char, string[]> { ['打'] = ["扌丁"], ['野'] = ["里予"] });

        string actual = decomposer.Transform("打野别急", ChatDecomposeMode.Off, random: new Random(1));

        Assert.Equal("打野别急", actual);
    }

    [Fact]
    public void Transform_RememberedMode_SplitsOnlyRememberedCharactersWithPreferredOption()
    {
        ChatDecomposePreferenceStore store = new(_folder.File("chaizi-user.txt"));
        store.Remember('打', "扌丁");
        ChatTextDecomposer decomposer = new(
            new Dictionary<char, string[]>
            {
                ['打'] = ["手丁", "扌丁", "才丁"],
                ['野'] = ["里予"],
            }
        );

        string actual = decomposer.Transform("打野", ChatDecomposeMode.Remembered, store, new Random(1));

        Assert.Equal("扌丁野", actual);
    }

    [Fact]
    public void Transform_AllMode_SplitsAllDecomposableCharsAndPreservesAscii()
    {
        ChatTextDecomposer decomposer = new(new Dictionary<char, string[]> { ['打'] = ["扌丁"], ['野'] = ["里予"] });

        string actual = decomposer.Transform("AD打野123", ChatDecomposeMode.All, random: new Random(1));

        Assert.Equal("AD扌丁里予123", actual);
    }

    [Fact]
    public void CycleToken_CyclesThroughOptionsThenResetsToOriginal()
    {
        ChatTextDecomposer decomposer = new(new Dictionary<char, string[]> { ['打'] = ["手丁", "扌丁"] });
        ChatDecomposeToken initial = Assert.Single(decomposer.BuildTokens("打", ChatDecomposeMode.Remembered));

        ChatDecomposeToken first = ChatTextDecomposer.CycleToken(initial);
        ChatDecomposeToken second = ChatTextDecomposer.CycleToken(first);
        ChatDecomposeToken third = ChatTextDecomposer.CycleToken(second);

        Assert.False(initial.IsDecomposed);
        Assert.Equal("手丁", first.Display);
        Assert.True(first.IsDecomposed);
        Assert.Equal("扌丁", second.Display);
        Assert.True(second.IsDecomposed);
        Assert.Equal("打", third.Display);
        Assert.False(third.IsDecomposed);
    }

    [Fact]
    public void ResetToken_RestoresOriginalCharacter()
    {
        ChatTextDecomposer decomposer = new(new Dictionary<char, string[]> { ['操'] = ["扌喿"] });
        ChatDecomposeToken split = Assert.Single(decomposer.BuildTokens("操", ChatDecomposeMode.All));

        ChatDecomposeToken reset = ChatTextDecomposer.ResetToken(split);

        Assert.Equal("操", reset.Display);
        Assert.False(reset.IsDecomposed);
    }

    [Fact]
    public void TransformLines_AppliesModeToEachLine()
    {
        ChatTextDecomposer decomposer = new(new Dictionary<char, string[]> { ['打'] = ["扌丁"], ['清'] = ["氵青"] });

        IReadOnlyList<string> result = decomposer.TransformLines(
            ["打", "清"],
            ChatDecomposeMode.All,
            random: new Random(1)
        );

        Assert.Equal(["扌丁", "氵青"], result);
    }

    [Theory]
    [InlineData(null, ChatDecomposeMode.Off)]
    [InlineData("", ChatDecomposeMode.Off)]
    [InlineData("off", ChatDecomposeMode.Off)]
    [InlineData("remembered", ChatDecomposeMode.Remembered)]
    [InlineData("alternate", ChatDecomposeMode.Remembered)]
    [InlineData("ALL", ChatDecomposeMode.All)]
    [InlineData("unknown", ChatDecomposeMode.Off)]
    public void ParseMode_NormalizesInputStrings(string? raw, ChatDecomposeMode expected)
    {
        ChatDecomposeMode actual = ChatTextDecomposer.ParseMode(raw);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void NextMode_CyclesOffRememberedAllOff()
    {
        ChatDecomposeMode first = ChatTextDecomposer.NextMode(ChatDecomposeMode.Off);
        ChatDecomposeMode second = ChatTextDecomposer.NextMode(first);
        ChatDecomposeMode third = ChatTextDecomposer.NextMode(second);

        Assert.Equal(ChatDecomposeMode.Remembered, first);
        Assert.Equal(ChatDecomposeMode.All, second);
        Assert.Equal(ChatDecomposeMode.Off, third);
    }
}
