using League.Services;

namespace League.Tests.Services;

public class ChatTextDecomposerTests
{
    [Fact]
    public void Shared_LoadsEmbeddedSafeDictionaryWithExpectedCoverage()
    {
        ChatTextDecomposer decomposer = ChatTextDecomposer.Shared;

        Assert.True(decomposer.EntryCount >= 6000);
        Assert.NotEqual("打", decomposer.Transform("打", ChatDecomposeMode.All, new Random(1)));
        Assert.NotEqual("操", decomposer.Transform("操", ChatDecomposeMode.All, new Random(1)));
        Assert.NotEqual("推", decomposer.Transform("推", ChatDecomposeMode.All, new Random(1)));
        Assert.NotEqual("不", decomposer.Transform("不", ChatDecomposeMode.All, new Random(1)));
    }

    [Fact]
    public void Transform_OffMode_ReturnsOriginalText()
    {
        ChatTextDecomposer decomposer = new(new Dictionary<char, string[]> { ['打'] = ["扌丁"], ['野'] = ["里予"] });

        string actual = decomposer.Transform("打野别急", ChatDecomposeMode.Off, new Random(1));

        Assert.Equal("打野别急", actual);
    }

    [Fact]
    public void Transform_AlternateMode_SplitsEveryOtherDecomposableCharAndResetsAfterPunctuation()
    {
        ChatTextDecomposer decomposer = new(
            new Dictionary<char, string[]>
            {
                ['打'] = ["扌丁"],
                ['野'] = ["里予"],
                ['辅'] = ["车甫"],
                ['助'] = ["且力"],
            }
        );

        string actual = decomposer.Transform("打野，辅助", ChatDecomposeMode.Alternate, new Random(1));

        Assert.Equal("扌丁野，车甫助", actual);
    }

    [Fact]
    public void Transform_AllMode_SplitsAllDecomposableCharsAndPreservesAscii()
    {
        ChatTextDecomposer decomposer = new(new Dictionary<char, string[]> { ['打'] = ["扌丁"], ['野'] = ["里予"] });

        string actual = decomposer.Transform("AD打野123", ChatDecomposeMode.All, new Random(1));

        Assert.Equal("AD扌丁里予123", actual);
    }

    [Fact]
    public void Transform_MultipleOptions_SelectsUsingProvidedRandom()
    {
        ChatTextDecomposer decomposer = new(new Dictionary<char, string[]> { ['打'] = ["手丁", "扌丁", "才丁"] });

        HashSet<string> seen = [];
        Random rng = new(42);
        for (int i = 0; i < 30; i++)
        {
            seen.Add(decomposer.Transform("打", ChatDecomposeMode.All, rng));
        }

        Assert.True(seen.Count >= 2);
        Assert.All(seen, item => Assert.Contains(item, new[] { "手丁", "扌丁", "才丁" }));
    }

    [Fact]
    public void TransformLines_AppliesModeToEachLine()
    {
        ChatTextDecomposer decomposer = new(new Dictionary<char, string[]> { ['打'] = ["扌丁"], ['清'] = ["氵青"] });

        IReadOnlyList<string> result = decomposer.TransformLines(["打", "清"], ChatDecomposeMode.All, new Random(1));

        Assert.Equal(["扌丁", "氵青"], result);
    }

    [Theory]
    [InlineData(null, ChatDecomposeMode.Off)]
    [InlineData("", ChatDecomposeMode.Off)]
    [InlineData("off", ChatDecomposeMode.Off)]
    [InlineData("alternate", ChatDecomposeMode.Alternate)]
    [InlineData("ALL", ChatDecomposeMode.All)]
    [InlineData("unknown", ChatDecomposeMode.Off)]
    public void ParseMode_NormalizesInputStrings(string? raw, ChatDecomposeMode expected)
    {
        ChatDecomposeMode actual = ChatTextDecomposer.ParseMode(raw);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void NextMode_CyclesOffAlternateAllOff()
    {
        ChatDecomposeMode first = ChatTextDecomposer.NextMode(ChatDecomposeMode.Off);
        ChatDecomposeMode second = ChatTextDecomposer.NextMode(first);
        ChatDecomposeMode third = ChatTextDecomposer.NextMode(second);

        Assert.Equal(ChatDecomposeMode.Alternate, first);
        Assert.Equal(ChatDecomposeMode.All, second);
        Assert.Equal(ChatDecomposeMode.Off, third);
    }
}
