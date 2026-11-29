using League.Models;
using League.Services;
using League.Tests.Support;

namespace League.Tests.Services;

public class AugmentOfferReaderTests
{
    private static readonly int[] ScreenshotCards =
    [
        AugmentFrames.StandsFirm,
        AugmentFrames.BurstOfLife,
        AugmentFrames.CrownsWeight,
    ];

    private readonly AugmentNameMatcher _matcher = AugmentFrames.Matcher();

    [Fact]
    public async Task ReadAsync_FrameWithoutCards_ReadsNoText()
    {
        var recognizer = new ScriptedRecognizer();
        var reader = new AugmentOfferReader(recognizer, _matcher);
        using var cards = AugmentFrames.ThreeCards();
        using var plain = AugmentFrames.Plain(Color.FromArgb(40, 60, 90));
        await reader.ReadAsync(cards, null, false, CancellationToken.None);
        int readOnCards = recognizer.Images.Count;

        var read = await reader.ReadAsync(plain, null, false, CancellationToken.None);

        Assert.NotEqual(0, readOnCards);
        Assert.Equal(readOnCards, recognizer.Images.Count);
        Assert.Equal(AugmentOfferOutcome.NoCards, read.Outcome);
    }

    [Fact]
    public async Task ReadAsync_OneNameUnreadable_ShowsNoCards()
    {
        var recognizer = new ScriptedRecognizer("屹立不倒", "生机迸发", "王");
        var reader = new AugmentOfferReader(recognizer, _matcher);
        using var cards = AugmentFrames.ThreeCards();

        var read = await reader.ReadAsync(cards, null, false, CancellationToken.None);

        Assert.Equal(AugmentOfferOutcome.Unreadable, read.Outcome);
        Assert.Empty(read.Cards);
    }

    [Fact]
    public async Task ReadAsync_StripsUnreadableAndFullFrameNotAllowed_DoesNotReadTheWholeFrame()
    {
        var recognizer = new ScriptedRecognizer("王");
        var reader = new AugmentOfferReader(recognizer, _matcher);
        using var cards = AugmentFrames.ThreeCards();

        await reader.ReadAsync(cards, null, false, CancellationToken.None);

        var read = Assert.Single(recognizer.Images);
        Assert.NotEqual(AugmentFrames.Screenshot, read);
    }

    [Fact]
    public async Task ReadAsync_NamesOnTheFullFrameNotInARow_ShowsNoCards()
    {
        var recognizer = ScriptedRecognizer.FullFrame(
            new RecognizedLine("屹立不倒", new Rectangle(552, 430, 80, 30)),
            new RecognizedLine("生机迸发", new Rectangle(920, 600, 80, 30)),
            new RecognizedLine("王冠之重", new Rectangle(1288, 430, 80, 30))
        );
        var reader = new AugmentOfferReader(recognizer, _matcher);
        using var plain = AugmentFrames.Plain(Color.FromArgb(40, 60, 90));

        var read = await reader.ReadAsync(plain, null, true, CancellationToken.None);

        Assert.Equal(AugmentOfferOutcome.Unreadable, read.Outcome);
    }

    [Fact]
    public async Task ReadAsync_TwoNamesInARowOffAnyCard_ShowsNoCards()
    {
        // Any two names are evenly spaced; without card faces under them they are not a choice.
        var recognizer = ScriptedRecognizer.FullFrame(
            new RecognizedLine("屹立不倒", new Rectangle(552, 430, 80, 30)),
            new RecognizedLine("生机迸发", new Rectangle(920, 430, 80, 30))
        );
        var reader = new AugmentOfferReader(recognizer, _matcher);
        using var plain = AugmentFrames.Plain(Color.FromArgb(40, 60, 90));

        var read = await reader.ReadAsync(plain, null, true, CancellationToken.None);

        Assert.NotEqual(AugmentOfferOutcome.Recognized, read.Outcome);
    }

    [Fact]
    public async Task ReadAsync_RememberedLayoutOfTwoCardsOnAThreeCardChoice_IsNotTakenForTheWholeChoice()
    {
        // A layout learned from a read that missed the first card: it keeps reading the other two.
        var twoCards = AugmentCardLayout.FromNameCentres(
            new Size(1920, 1080),
            [new PointF(960, 445), new PointF(1328, 445)]
        );
        var recognizer = new ScriptedRecognizer("生机迸发", "王冠之重");
        var reader = new AugmentOfferReader(recognizer, _matcher);
        using var cards = AugmentFrames.ThreeCards();

        var read = await reader.ReadAsync(cards, twoCards, false, CancellationToken.None);

        Assert.Equal(AugmentOfferOutcome.Unreadable, read.Outcome);
    }

    [Fact]
    public async Task ReadAsync_FullFrameThatMissedTheFirstCard_IsNotTakenForTheWholeChoice()
    {
        var recognizer = ScriptedRecognizer.FullFrame(
            new RecognizedLine("生机迸发", new Rectangle(920, 430, 80, 30)),
            new RecognizedLine("王冠之重", new Rectangle(1288, 430, 80, 30))
        );
        var reader = new AugmentOfferReader(recognizer, _matcher);
        using var cards = AugmentFrames.ThreeCards();
        var noStrips = new AugmentCardLayout(cards.Size, [new Rectangle(0, 0, 10, 10)]);

        var read = await reader.ReadAsync(cards, noStrips, true, CancellationToken.None);

        Assert.NotEqual(AugmentOfferOutcome.Recognized, read.Outcome);
    }

    [Fact]
    public async Task ReadAsync_CancelledWhileReading_ThrowsInsteadOfReturningTheCards()
    {
        using var cancel = new CancellationTokenSource();
        var recognizer = new ScriptedRecognizer("屹立不倒", "生机迸发", "王冠之重") { OnRead = cancel.Cancel };
        var reader = new AugmentOfferReader(recognizer, _matcher);
        using var cards = AugmentFrames.ThreeCards();

        var read = reader.ReadAsync(cards, null, false, cancel.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);
    }

    // The tests below use Windows' own recognizer, which needs the Simplified Chinese language features installed.

    [Fact]
    [Trait("Category", "UI")]
    public async Task ReadAsync_1080pScreenshot_ReadsTheThreeCardsFromStrips()
    {
        var reader = WindowsReader();
        using var cards = AugmentFrames.ThreeCards();

        var read = await reader.ReadAsync(cards, null, false, CancellationToken.None);

        Assert.Equal(ScreenshotCards, read.Cards.Select(card => card.Id));
        Assert.False(read.FullFrame);
    }

    [Theory]
    [Trait("Category", "UI")]
    [InlineData(1024, 768)]
    [InlineData(1280, 720)]
    [InlineData(1280, 1024)]
    [InlineData(1366, 768)]
    [InlineData(1600, 900)]
    [InlineData(1920, 1200)]
    [InlineData(2560, 1080)]
    [InlineData(2560, 1440)]
    [InlineData(3440, 1440)]
    [InlineData(3840, 2160)]
    public async Task ReadAsync_OtherFrameSize_ReadsTheThreeCardsFromStrips(int width, int height)
    {
        var reader = WindowsReader();
        using var cards = AugmentFrames.Resized(new Size(width, height));

        var read = await reader.ReadAsync(cards, null, false, CancellationToken.None);

        Assert.Equal(ScreenshotCards, read.Cards.Select(card => card.Id));
    }

    [Fact]
    [Trait("Category", "UI")]
    public async Task ReadAsync_CardsAwayFromTheDefault_FindsThemOnTheFullFrame()
    {
        var reader = WindowsReader();
        using var cards = AugmentFrames.Shifted(160, 90);

        var read = await reader.ReadAsync(cards, null, true, CancellationToken.None);

        Assert.Equal(ScreenshotCards, read.Cards.Select(card => card.Id));
        Assert.True(read.FullFrame);
    }

    [Theory]
    [Trait("Category", "UI")]
    [InlineData(2, new[] { AugmentFrames.StandsFirm, AugmentFrames.BurstOfLife })]
    [InlineData(
        4,
        new[]
        {
            AugmentFrames.StandsFirm,
            AugmentFrames.BurstOfLife,
            AugmentFrames.CrownsWeight,
            AugmentFrames.StandsFirm,
        }
    )]
    public async Task ReadAsync_ChoiceOfTwoOrFourCards_FindsThemOnTheFullFrame(int count, int[] expected)
    {
        var reader = WindowsReader();
        using var cards = AugmentFrames.Rearranged(count);

        var read = await reader.ReadAsync(cards, null, true, CancellationToken.None);

        Assert.Equal(expected, read.Cards.Select(card => card.Id));
    }

    [Fact]
    [Trait("Category", "UI")]
    public async Task ReadAsync_CardsAwayFromTheDefaultAndFullFrameNotAllowed_ShowsNoCards()
    {
        var reader = WindowsReader();
        using var cards = AugmentFrames.Shifted(160, 90);

        var read = await reader.ReadAsync(cards, null, false, CancellationToken.None);

        Assert.NotEqual(AugmentOfferOutcome.Recognized, read.Outcome);
    }

    [Fact]
    [Trait("Category", "UI")]
    public async Task ReadAsync_LayoutFoundOnTheFullFrame_ReadsTheNextFrameFromStrips()
    {
        var reader = WindowsReader();
        using var cards = AugmentFrames.Shifted(160, 90);
        var found = await reader.ReadAsync(cards, null, true, CancellationToken.None);

        var read = await reader.ReadAsync(cards, found.Layout, false, CancellationToken.None);

        Assert.Equal(ScreenshotCards, read.Cards.Select(card => card.Id));
        Assert.False(read.FullFrame);
    }

    private AugmentOfferReader WindowsReader()
    {
        var recognizer = WindowsTextRecognizer.TryCreate();
        Assert.NotNull(recognizer);
        return new AugmentOfferReader(recognizer, _matcher);
    }

    /// <summary>Answers each read with the next scripted line, then with nothing; keeps the size of every image read.</summary>
    private sealed class ScriptedRecognizer : ITextRecognizer
    {
        private readonly Queue<RecognizedLine[]> _answers;

        public ScriptedRecognizer(params string[] answers) =>
            _answers = new(answers.Select(text => new[] { new RecognizedLine(text, Rectangle.Empty) }));

        private ScriptedRecognizer(RecognizedLine[] fullFrame) => _answers = new([fullFrame]);

        /// <summary>Answers the first read, the whole frame, with these lines.</summary>
        public static ScriptedRecognizer FullFrame(params RecognizedLine[] lines) => new(lines);

        public List<Size> Images { get; } = [];

        public Action OnRead { get; init; } = () => { };

        public Task<IReadOnlyList<RecognizedLine>> RecognizeAsync(Bitmap image, CancellationToken token)
        {
            Images.Add(image.Size);
            OnRead();
            return Task.FromResult<IReadOnlyList<RecognizedLine>>(_answers.TryDequeue(out var lines) ? lines : []);
        }
    }
}
